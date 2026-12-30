using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>連打の打数の扇。叩いてすぐ開き、最後に叩いてから 1 秒で、0.1 秒かけて閉じる。閉じる前に次の連打を叩くと、数字だけが新しくなる。</summary>
public sealed class RollPopup
{
    private const float X = 618, Y = 136, NumberY = -24, TextY = 51, Step = 81, MaxWidth = 300;      // 扇の中心と、そこからの数字・文字の中心。参考の画面に素材を重ねて測ったもの。Step (2 桁からの間隔) は仮
    private const float TextSize = 30, TextOutline = 3.5f;
    private const double OpenAt = 4 / 60.0, Open = 2.5 / 60, Close = 0.1, Wait = 1.0;      // 叩いて 4 コマ待ってから、2.5 コマで開く (参考の 2 コマから)
    private readonly bool _lower; private int _count; private double _open = -99, _last = -99;
    private readonly AiView? _ai;        // AIバトル演奏: 青緑の、ひとまわり小さい扇 (場所・間隔・時間は、参考の動画から)
    private readonly double _openAt = OpenAt, _openSec = Open, _close = Close, _wait = Wait;
    public RollPopup(bool lower, AiView? ai = null) { _lower = lower; _ai = ai; if (ai != null) { _openAt = 2 / 60.0; _openSec = _close = 10 / 60.0; _wait = 1.5; } }

    /// <summary>どれだけ開いているか (0 閉じている 〜 1)。</summary>
    private float Part(double now) => (float)Math.Clamp(now < _last + _wait ? (now - _open - _openAt) / _openSec : 1 - (now - _last - _wait) / _close, 0, 1);

    /// <param name="count">その連打での打数。</param>
    public void Hit(int count, double now)
    {
        if (now >= _last + _wait) { float q = Part(now); _open = q > 0 ? now - _openAt - q * _openSec : now; }       // 閉じている・閉じかけなら、そこから開く
        _count = count; _last = now;
    }

    public bool Visible(double now) => now - _last < _wait + _close && Part(now) > 0;

    public void Draw(GameContext ctx, EnsoAssets a, double now)
    {
        if (!Visible(now)) return;
        bool ai = _ai != null; float p = Part(now); var sb = ctx.Sb; var c = ai ? new Vector2(844, _lower ? 929 : 190) : new Vector2(X, _lower ? Gfx.H - Y : Y); int part = Math.Min(4, (int)(p * 5));
        if ((ai ? _ai!.RollFan(part) : a.Fan[part]) is { } fan) sb.Draw(fan, c - new Vector2(fan.Width / 2, fan.Height / 2), Color.White);
        if (p < 0.6f) return;        // 数字と文字は、4 枚目の扇から、いっぺんに出る
        var font = ctx.Fonts.Get(FontRole.Main, ai ? 24 : TextSize); var m = TextDraw.MeasureSpaced(font, "連打!!", FontRole.Main);
        TextDraw.OutlinedSpaced(sb, font, FontRole.Main, "連打!!", c + new Vector2(0, ai ? 38 : TextY) - m / 2, Color.White, Color.Black, ai ? 2.8f : TextOutline);
        string s = _count.ToString();
        Texture2D? Num(int n) => ai ? _ai!.RollNumber(n) : a.RollNumber[n]; if (Num(0) is not { } zero) return;
        float step = ai ? 64 : Step, w = step * (s.Length - 1) + zero.Width, k = Math.Min(1, (ai ? 240 : MaxWidth) / w), bottom = c.Y + NumberY + zero.Height * k / 2;
        for (int i = 0; i < s.Length; i++)
            if (Num(s[i] - '0') is { } d)
                sb.Draw(d, new Vector2(c.X + (i - (s.Length - 1) / 2f) * step * k, bottom), null, Color.White, 0, new Vector2(d.Width / 2f, d.Height), new Vector2(k, k * Bump(now - _last)), SpriteEffects.None, 0);
    }

    /// <summary>数が変わったとき、0.1 秒で上に伸びて戻る (いちばん高いとき 1.1 倍)。</summary>
    public static float Bump(double age) => age is >= 0 and < 0.1 ? 1 + 0.1f * MathF.Sin(MathF.PI * (float)(age / 0.1)) : 1;
}
