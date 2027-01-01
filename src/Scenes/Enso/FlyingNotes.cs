using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 叩いた音符が、魂ゲージへ飛んでいく。3 次ベジェ曲線の上を、加速・減速なしで 30 コマ。大音符は、通ったところにキラキラを残す。
/// 曲線は、参考の連番の、音符の中心に当てはめたもの (ずれは平均 1P 1.6px / 2P 0.9px)。2 人プレイの下の段は、下の魂ゲージへ飛ぶ。
/// </summary>
public sealed class FlyingNotes
{
    private const double Frames = 30;
    private const int SparkEvery = 3, SparkFirst = 4, SparkFrames = 13;     // キラキラ: 4 コマ目から 3 コマごと。1 枚 1 コマ
    private const double SparkLag = 2.2;                                    // 音符が通ってから、出るまで (コマ)

    /// <summary>3 次ベジェ曲線。場所は、道のりの割合 (0〜1) で決める (加速・減速なし)。</summary>
    private sealed class Curve
    {
        private const int Steps = 256;
        private readonly Vector2[] _pts = new Vector2[Steps + 1]; private readonly float[] _len = new float[Steps + 1];
        public Curve(params Vector2[] p)
        {
            for (int i = 0; i <= Steps; i++)
            {
                float u = i / (float)Steps, v = 1 - u;
                _pts[i] = v * v * v * p[0] + 3 * v * v * u * p[1] + 3 * v * u * u * p[2] + u * u * u * p[3];
                if (i > 0) _len[i] = _len[i - 1] + Vector2.Distance(_pts[i], _pts[i - 1]);
            }
        }
        public Vector2 At(double part)
        {
            float s = (float)Math.Clamp(part, 0, 1) * _len[Steps];
            int k = Array.BinarySearch(_len, s); if (k >= 0) return _pts[k];
            k = Math.Clamp(~k, 1, Steps);
            return Vector2.Lerp(_pts[k - 1], _pts[k], (s - _len[k - 1]) / (_len[k] - _len[k - 1]));
        }
    }
    private static readonly Curve Upper = new(new(617.5f, 384.5f), new(854, -97), new(1489, -184), new(1834, 247)),       // 1P
                                  Lower = new(new(617.5f, 648.5f), new(840, 1166), new(1502, 1236), new(1834, 833));      // 2P
    // AIバトル演奏: 魂ゲージへは行かず、ななめに飛んで、画面の外へ出ていく。1 コマごとの場所 (参考の動画の音符を測ったもの。下の段は、上下を反対にした形)
    private static readonly Vector2[] AiPath = { new(617.5f, 384.5f), new(649, 352), new(680, 318), new(713, 287), new(745, 256), new(780, 225), new(815, 196), new(850, 167), new(887, 140), new(924, 113), new(961, 88), new(1001, 64), new(1041, 42), new(1081, 20), new(1121, 0), new(1163, -18), new(1206, -36), new(1250, -53), new(1293, -67), new(1336, -81), new(1380, -94) };

    private readonly List<(double At, bool Don, bool Big, bool Rainbow)> _list = new();
    private readonly bool _is2P, _lower, _ai;       // _is2P: 花の色 (2P 側)、_lower: 2 人プレイの下の段
    /// <param name="lower">2 人プレイの下の段。</param>
    public FlyingNotes(bool is2P, bool lower, bool ai) { _is2P = is2P; _lower = lower; _ai = ai; }

    private double Length => _ai ? AiPath.Length - 1 : Frames;
    private Vector2 Pos(double frame)
    {
        if (!_ai) return (_lower ? Lower : Upper).At((frame + 1) / Frames);
        float u = (float)Math.Clamp(frame + 1, 0, AiPath.Length - 1); int i = Math.Min((int)u, AiPath.Length - 2); var p = Vector2.Lerp(AiPath[i], AiPath[i + 1], u - i);
        return _lower ? new Vector2(p.X, 1033 - p.Y) : p;
    }

    // 同時に飛べるのは 16 個まで。それより多いと、一番古い音符が、着かずに消える (参考の画面から数えた。着いたあとの花びらは数えない・1 人ずつ数える = 仮)
    private const int MaxFlying = 16;
    /// <param name="rainbow">風船が割れたとき: 後ろに虹。</param>
    public void Add(bool don, bool big, double now, bool rainbow = false)
    {
        _list.Add((now, don, big, rainbow));
        bool Flying((double At, bool, bool, bool) n) => (now - n.At) * 60 < Math.Min(Length, Frames) - 1;
        while (_list.Count(Flying) > MaxFlying) _list.RemoveAt(_list.FindIndex(n => Flying(n)));
    }

    // 虹: 弧の絵を、音符の通り道に重ねる (場所は、弧の円と、上の曲線を当てはめたもの。ずれは平均 0.9px)。音符のところまで見せて、尾は RainbowLag コマ遅れて消える (仮)
    private const float RainbowX = 451, RainbowY = -134; private const int RainbowLag = 20;
    private void DrawRainbow(SpriteBatch sb, Texture2D t, double f)
    {
        int Cut(double frame) => frame <= 0 ? 0 : frame >= Frames ? t.Width : (int)Math.Clamp(Pos(frame).X - RainbowX, 0, t.Width);
        int a = Cut(f - RainbowLag), b = Cut(f); if (b <= a) return;
        sb.Draw(t, new Vector2(RainbowX + a, _lower ? Gfx.H - RainbowY - t.Height : RainbowY), new Rectangle(a, 0, b - a, t.Height), Color.White, 0, Vector2.Zero, 1, _lower ? SpriteEffects.FlipVertically : SpriteEffects.None, 0);
    }

    /// <summary>音符。爆発・とげ・判定の文字より後ろ。</summary>
    public void DrawNotes(SpriteBatch sb, EnsoAssets a, double now)
    {
        _list.RemoveAll(n => (now - n.At) * 60 > Frames + Math.Max(ArriveFrames, RainbowLag));
        if (a.Rainbow is { } rainbow) if (!_ai) foreach (var n in _list) if (n.Rainbow) DrawRainbow(sb, rainbow, (now - n.At) * 60);
        foreach (var n in _list)
        {
            double f = (now - n.At) * 60; if (f < -0.5) continue;        // まだ飛びはじめていない
            if (_ai && f >= Length - 1) continue;        // 画面の外
            if (f + 1e-6 >= Frames - 1) { DrawArrive(sb, a, n.Don, n.Big, (int)(f + 1e-6) - (int)Frames + 1); continue; }
            if (a.Flying[(n.Big ? 2 : 0) + (n.Don ? 0 : 1)] is not { } tex) continue;
            sb.Draw(tex, Pos(f) - (n.Big ? new Vector2(96, 95) : new Vector2(97.5f, 94.5f)), Color.White);
        }
    }

    // 着いたあと (参考の連番から): 音符の後ろに花びらが広がり、音符は白い丸に変わって、薄くなって消える
    private const int ArriveFrames = 19;
    private void DrawArrive(SpriteBatch sb, EnsoAssets a, bool don, bool big, int n)
    {
        if (n is < 0 or >= ArriveFrames) return;
        var c = Pos(Frames);
        // 花びら: 0 コマ目 小 → 1,2 中 (1P 白 / 2P 黄) → 3〜 大 (1P 黄 → 赤 / 2P 橙 → 緑 → 青緑、回りながら広がる) → 14〜17 で大きく広がって消える
        if (n < 18 && a.Petal[n == 0 ? 0 : n < 3 ? 1 : 2] is { } petal)
        {
            float scale = n < 3 ? 1 : n <= 13 ? 0.78f + 0.02f * (n - 3) : 0.98f + 0.1f * (n - 13), deg = n < 3 ? 0 : n <= 13 ? 15 + 4.5f * (n - 3) : 60 + 9 * (n - 13);
            float k = Math.Clamp((n - 3) / 10f, 0, 1);
            var color = _is2P ? n < 3 ? new Color(252, 228, 3) : Color.Lerp(new Color(253, 190, 3), new Color(4, 230, 178), k)
                               : n < 3 ? Color.White : Color.Lerp(new Color(255, 254, 0), new Color(255, 54, 0), k);
            sb.Draw(petal, c, null, color * (n <= 13 ? 1 : (18 - n) / 5f), MathHelper.ToRadians(deg), new Vector2(petal.Width / 2f, petal.Height / 2f), scale, SpriteEffects.None, 0);
        }
        if (n < 10 && a.Flying[(big ? 2 : 0) + (don ? 0 : 1)] is { } tex) sb.Draw(tex, c - (big ? new Vector2(96, 95) : new Vector2(97.5f, 94.5f)), Color.White);
        // 丸: 10 コマ目までだんだん濃く (途中は黄色っぽい)、そのあと 9 コマで消える
        if (n > 0 && a.Disc[big ? 1 : 0] is { } disc)
        {
            float alpha = n <= 10 ? n / 10f : (19 - n) / 9f; int blue = Math.Min(255, Math.Abs(n - 5) * 51);
            sb.Draw(disc, c, null, new Color(255, 255, blue) * alpha, 0, new Vector2(disc.Width / 2f, disc.Height / 2f), 1, SpriteEffects.None, 0);
        }
    }

    /// <summary>着いた音符の丸が、魂の上に出ている間か (この間は、魂の文字が白くなる)。</summary>
    public bool Arriving(double now) => !_ai && _list.Exists(n => (int)((now - n.At) * 60 + 1e-6) - (int)Frames + 1 is > 0 and < ArriveFrames);

    /// <summary>キラキラ (加算)。</summary>
    public void DrawSparks(SpriteBatch sb, EnsoAssets a, double now)
    {
        foreach (var n in _list)
        {
            if (!n.Big) continue;
            double f = (now - n.At) * 60;
            for (int k = SparkFirst; k <= f && k < Length; k += SparkEvery)
            {
                int i = (int)(f - k);
                if (i < SparkFrames && a.Spark[i] is { } t) sb.Draw(t, Pos(k - SparkLag) - new Vector2(t.Width / 2f, t.Height / 2f), Color.White);
            }
        }
    }
}
