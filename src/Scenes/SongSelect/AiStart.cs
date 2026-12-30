using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>AIバトル演奏で曲を決めたあと、選曲画面の上に出る「START!」の板。終わると真っ暗になって、曲の読み込み (<see cref="AiLoading"/>) に移る。素材は 08.ai/songselect/start。場所と時間は、参考の動画を 1/60 秒ずつ測ったもの (f は、暗くなりはじめてからのコマ数)。</summary>
public sealed class AiStart : IDisposable
{
    public const double Black = 172.5 / 60, Sec = 3.0;       // 真っ暗になる / 終わり (曲の読み込みの画面が出はじめる)
    private const float Dim = 0.74f, OpenAt = 23, RingAt = 33, BoxAt = 38, LineAt = 41, LightAt = 71, StartAt = 75, CloseAt = 154;
    private static readonly Vector2 Mid = new(960, 540);
    private readonly Texture2D?[] _all; private readonly Texture2D? _panel, _ring, _boxLoading, _boxStart, _gauge, _textLoading, _textStart, _light, _flash, _beam; private readonly GraphicsDevice _gd; private readonly CharaAnim _ai; private CharaAnim? _me; private int _meNo; private bool _flip;
    public Texture2D? Ring => _ring;

    // コマ → 値。間は、まっすぐつなぐ
    private static readonly (float F, float V)[] LineY = [(42, 731), (45, 724), (48, 699), (51, 671), (54, 628), (57, 572), (59, 533), (61, 495), (63, 457), (65, 394), (66, 360)];       // 光の線の高さ
    private static readonly (float F, float V)[] GaugeW = [(41, 0), (42, .02f), (47, .08f), (51, .1f), (55, .15f), (59, .19f), (61, .2f), (63, .48f), (65, .72f), (67, 1)];
    private static readonly (float F, float V)[] BandH = [(75, 0), (77, .2f), (84, 1f), (87, 1.1f), (147, .25f), (151, .24f), (154, .16f), (155, .09f), (157, 0)];       // 白い帯の太さ
    private static readonly (float F, float V)[] BandA = [(75, 0), (76, .5f), (78, .55f), (82, .45f), (87, 0), (147, 0), (148, .95f), (150, .85f), (152, .6f), (154, .35f), (157, 0)];
    private static readonly (float F, float V)[] WhiteA = [(75, 0), (76, .5f), (80, .35f), (86, 0), (144, 0), (145, .25f), (146, .5f), (147, 1), (148, .85f), (149, .65f), (150, .5f), (152, .3f), (154, 0)];       // 箱の上の白
    private static readonly (float F, float V)[] RingS = [(33, 0), (34, .13f), (39, 1), (147, 1), (148, 1.12f), (149, 1.27f), (150, 1.4f), (151, 1.56f), (152, 1.67f), (153, 1.77f)];
    private static readonly (float F, float V)[] RingA = [(150, 1), (151, .8f), (152, .5f), (153, .25f), (154, 0)];

    // 絵が大きいので、選曲画面に入るときに読んでおく (決めてから読むと、出るところで止まる)
    public AiStart(GameContext ctx)
    {
        _gd = ctx.Gd; _ai = Loop(CharaFolder.AiDon);
        Texture2D? T(string n) { string p = Path.Combine(Env.Default, "graphics", AiView.Dir, "songselect", "start", n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
        _all = [_panel = T("Panel"), _ring = T("Ring"), _boxLoading = T("Box_Loading"), _boxStart = T("Box_Start"), _gauge = T("Gauge"), _textLoading = T("Text_Loading"), _textStart = T("Text_Start"), _light = T("Light"), _flash = T("Flash"), _beam = T("Beam")];
    }

    private CharaAnim Loop(int no) => new(_gd, Path.Combine(CharaFolder.Get(no), "Balloon", "loop"));
    /// <summary>キャラの絵の読み込みを進める。描画の外で、毎フレーム呼ぶ。</summary>
    /// <param name="me">人のキャラの番号 (途中で変わったら、読み直す)。</param>
    /// <param name="flip">人が右側にいる。</param>
    public void Update(int me, bool flip) { _flip = flip; if (_me == null || _meNo != me) { _me?.Dispose(); _me = Loop(_meNo = me); } _me.Pump(); _ai.Pump(); }

    private static float U(double v) => (float)Math.Clamp(v, 0, 1);
    private static float At((float F, float V)[] keys, float f)
    {
        if (f <= keys[0].F) return keys[0].V;
        for (int i = 1; i < keys.Length; i++) if (f < keys[i].F) return MathHelper.Lerp(keys[i - 1].V, keys[i].V, (f - keys[i - 1].F) / (keys[i].F - keys[i - 1].F));
        return keys[^1].V;
    }
    private static void Put(SpriteBatch sb, Texture2D? t, float alpha, float sx = 1, float sy = 1, float turn = 0)
    {
        if (t != null && alpha > 0) sb.Draw(t, Mid, null, Color.White * alpha, turn, new Vector2(t.Width / 2f, t.Height / 2f), new Vector2(sx, sy), SpriteEffects.None, 0);
    }

    /// <param name="t">曲を決めてからの秒数。</param>
    public void Draw(SpriteBatch sb, double t)
    {
        float f = (float)(t * 60); Gfx.FillBlack(sb, Dim * U(f / 19));
        if (f >= OpenAt && f < CloseAt + 9)
        {
            float shut = Math.Max(0, f - CloseAt), panelA = 1 - U((shut - 0.5) / 8.5);
            Put(sb, _panel, panelA, Math.Max(0.004f, U((f - OpenAt - 1) / 10)), 1 - 0.107f * shut);       // 縦の線 → 横に開く。最後は上下につぶれる
            if (f < CloseAt) Put(sb, _light, U((f - LightAt) / 4) * (1 - 0.6f * U((f - 151) / 2)));
            Put(sb, _flash, At(BandA, f), 1.2f, At(BandH, f));
            if (f >= RingAt && f < CloseAt) Put(sb, _ring, At(RingA, f), 0.93f * At(RingS, f), 0.93f * At(RingS, f), (float)(-0.26 * t));
            if (f >= LineAt && f < CloseAt) DrawCharas(sb, t, f);
            DrawBox(sb, f);
            if (f >= LineAt && f < 67) DrawLine(sb, At(LineY, f), U((f - LineAt) / 3) * (1 - U(f - 66)));
        }
        Gfx.FillBlack(sb, U((f - CloseAt) / (Black * 60 - CloseAt)));
    }

    /// <summary>キャラ。光の線が通ったところ (線より下) だけ見える。</summary>
    private void DrawCharas(SpriteBatch sb, double t, float f)
    {
        bool cut = f < 66; int y = (int)At(LineY, f);
        if (cut) { sb.End(); Gfx.BeginClip(sb, new Rectangle(0, y, Gfx.W, Gfx.H - y)); }
        Chara(_flip ? _ai : _me, 385, false); Chara(_flip ? _me : _ai, 1538, true);
        void Chara(CharaAnim? c, float cx, bool flip) => c?.Draw(sb, new Vector2(cx, 740) - new Vector2(flip ? CharaAnim.FrameW - 354 : 354, 524), t, true, 1, 1, flip);
        if (cut) { sb.End(); Gfx.Begin(sb); }
    }

    private void DrawBox(SpriteBatch sb, float f)
    {
        if (f < StartAt)
        {
            float s = U((f - BoxAt) / 3); Put(sb, _boxLoading, s, s, s); Put(sb, _boxLoading, s * 0.6f, s, s); if (s < 1) return;       // 動画の箱は素材より濃いので、重ねる
            if (_gauge != null) { int w = (int)(_gauge.Width * At(GaugeW, f)); sb.Draw(_gauge, new Vector2(960 - _gauge.Width / 2f, 573), new Rectangle(0, 0, w, _gauge.Height), Color.White); }
            Put(sb, _textLoading, 1); return;
        }
        Put(sb, _boxStart, 1 - U((f - 154) / 4.5)); if (f >= CloseAt) return;
        Put(sb, _textStart, 1); float white = At(WhiteA, f); if (white > 0) sb.Draw(Gfx.Pixel, new Rectangle(674, 442, 573, 196), Color.White * white);
    }

    private void DrawLine(SpriteBatch sb, float y, float alpha)
    {
        if (_beam == null) return; var o = new Vector2(329, 35);
        sb.Draw(_beam, new Vector2(417, y), null, Color.White * alpha, 0, o, 1, SpriteEffects.None, 0);
        sb.Draw(_beam, new Vector2(1503, y), null, Color.White * alpha, 0, new Vector2(_beam.Width - o.X, o.Y), 1, SpriteEffects.FlipHorizontally, 0);
    }

    public void Dispose() { foreach (var t in _all) t?.Dispose(); _me?.Dispose(); _ai.Dispose(); }
}
