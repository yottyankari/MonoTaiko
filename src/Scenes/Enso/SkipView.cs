using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 演奏スキップ。使っていない側の太鼓のフチを、左右交互に叩くと、板が出て 9 から減り、0 になると演奏が終わる。使っている側の太鼓を叩くと、板は消えて、次は 9 からやりなおし。画像は 04.ensogame/skip。
/// 場所・大きさ・動きは、参考の連番 (60fps) に、素材を当てはめて測ったもの。
/// </summary>
public sealed class SkipView : IDisposable
{
    private const int First = 9;                                     // 1 回目のフチで、板と一緒に出る数字
    private const double InFrames = 5, OutFrames = 4;                // 板が出る長さ / 消える長さ (録画から)
    private static readonly float[] Stretch = { 1, 1.007f, 1.025f, 1.055f, 1.1f, 1.055f, 1.025f, 1.007f };       // 叩くと、数字が上に伸びて、もどってから、次の数字になる
    private const float DigitFoot = 310;                             // 伸びるときに、動かない高さ (画像の中)
    private static readonly Vector2 Board = new(456, 540), Digit = new(788, 632), Text = new(260, 322), DogL = new(26, 268), DogR = new(1595, 268);
    // 0 になってから: 3 コマで暗くなり、4 コマ目から、文字と犬が縦に開く
    private const float Dim = 0.75f, PivotY = 418; private const int DimFrames = 3, OpenFrames = 12;
    private static readonly float[] Alpha = { 0.3f, 0.5f, 0.63f, 0.77f, 0.84f, 0.86f, 0.98f, 1 };
    private const double HoldSec = 1.5;                              // 仮: 文字が開ききってから、画面が暗くなりはじめるまで

    private readonly Texture2D? _board, _text, _dogL, _dogR; private readonly Texture2D?[] _num = new Texture2D?[10];
    private int _side = -1, _shown = -1, _next; private double _inAt, _popAt = -1, _endAt = -1, _outAt = -1; private int _outShown;

    public SkipView(GraphicsDevice gd)
    {
        Texture2D? T(string n) { var p = Path.Combine(Env.Default, "graphics", "04.ensogame", "skip", n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(gd, p) : null; }
        _board = T("board"); _text = T("text"); _dogL = T("chara_0"); _dogR = T("chara_1");
        for (int i = 0; i < 10; i++) _num[i] = T(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>0 になったか (演奏は、ここで止まる)。</summary>
    public bool Used => _endAt >= 0;
    /// <summary>文字を見せおわったか。</summary>
    public bool Over(double now) => Used && now - _endAt >= (DimFrames + OpenFrames) / 60.0 + HoldSec;

    /// <summary>使っていない側のフチを叩いた。同じ側の続きは、数えない (仮)。</summary>
    public void Hit(int side, double now)
    {
        if (Used || side == _side) return;
        _side = side;
        if (Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1") Console.WriteLine($"[skip] hit {side} {now:0.000} next {(_shown < 0 ? First : _next - 1)}");
        if (_shown < 0) { _shown = _next = First; _inAt = now; return; }
        if (_next == 0) return;
        _shown = _next; _next--; _popAt = now;                       // 動いている間に叩いたら、すぐ、次の数字から (仮)
    }

    /// <summary>使っている側の太鼓を叩いた: 板が消えて、数えなおしになる。</summary>
    public void Cancel(double now)
    {
        if (Used || _shown < 0) return;
        _outShown = _shown; _outAt = now; _side = _shown = -1; _popAt = -1;
    }

    public void Update(double now)
    {
        if (_popAt < 0 || (now - _popAt) * 60 < Stretch.Length) return;
        _popAt = -1; _shown = _next; if (_shown == 0) _endAt = now;
    }

    public void Draw(SpriteBatch sb, double now)
    {
        if (_shown < 0)
        {
            float left0 = _outAt < 0 ? 0 : 1 - (float)((now - _outAt) * 60 / OutFrames); if (left0 <= 0) return;
            if (_board != null) sb.Draw(_board, Board, Color.White * left0); if (_num[_outShown] is { } m) sb.Draw(m, Digit, Color.White * left0);
            return;
        }
        var tint = Color.White * (float)Math.Clamp((now - _inAt) * 60 / InFrames, 0, 1);
        if (_board != null) sb.Draw(_board, Board, tint);
        float s = _popAt < 0 ? 1 : Stretch[Math.Clamp((int)((now - _popAt) * 60), 0, Stretch.Length - 1)];
        if (_num[_shown] is { } n) sb.Draw(n, Digit + new Vector2(0, DigitFoot), null, tint, 0, new Vector2(0, DigitFoot), new Vector2(1, s), SpriteEffects.None, 0);
        if (!Used) return;
        double f = (now - _endAt) * 60;
        Gfx.FillBlack(sb, Dim * (float)Math.Clamp(f / DimFrames, 0, 1));
        int k = (int)(f - DimFrames); if (k <= 0) return;             // 1 コマ目から
        float left = 1 - Math.Min(1, k / (float)OpenFrames), open = 1 - left * left; var c = Color.White * Alpha[Math.Min(k, Alpha.Length) - 1];
        foreach (var (t, at) in new[] { (_text, Text), (_dogL, DogL), (_dogR, DogR) })
            if (t != null) sb.Draw(t, new Vector2(at.X, PivotY), null, c, 0, new Vector2(0, PivotY - at.Y), new Vector2(1, open), SpriteEffects.None, 0);
    }

    public void Dispose() { _board?.Dispose(); _text?.Dispose(); _dogL?.Dispose(); _dogR?.Dispose(); foreach (var t in _num) t?.Dispose(); }
}
