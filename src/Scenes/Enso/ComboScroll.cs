using System;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>50 コンボと、100 コンボごとに出る巻物。開く (0.1 秒) → 止まる (1.5 秒) → 閉じる (0.17 秒) → 消える (0.01 秒)。</summary>
public sealed class ComboScroll
{
    private const float X = 432, Y = 9;                          // 巻物のコマの左上 (1P)。2 人プレイの下の段は、画面の真ん中で上下に反対の場所
    private const int BaseW = 540, BaseH = 230, CellW = 76, CellH = 90;
    private const double Open = 0.1, Hold = 1.5, Close = 0.17, FadeOut = 0.01;       // 参考の録画 (50 と 300 コンボ) から: 1.6 秒で数字が消え、1.78 秒で全部消える
    // 数字と「コンボ!」は、参考の画像 (500 と 1000) から測ったもの。x は巻物の真ん中から
    private const float NumberX = -85, NumberY = -4, Step = 64;                                        // 数字の並びの中心と、間隔
    private const float WideW = 0.87f, WideH = 0.99f, WideFirst = -155, WideStep = 53.9f;              // 1000 から: 横だけ細くする。WideFirst は、左端の数字の中心
    private const float TextX = 22, WideTextX = 40, TextY = 23, TextSize = 32, TextOutline = 4.5f, WideTextW = 0.85f;       // 「コンボ!」の左端と、縦の中心。1000 からは、横だけ細くする
    private static readonly float[] TextAt = { 0, 29, 60, 95 };                                        // 「コ・ン・ボ・!」それぞれの左端
    private static readonly Color TextFill = new(0xED, 0xC2, 0x19);

    private readonly int _side; private readonly bool _lower; private int _combo; private double _at = -99;
    public ComboScroll(int side, bool lower) { _side = side; _lower = lower; }

    /// <summary>コンボが増えた。節目なら、巻物を出す (出ている間なら、新しい数で、はじめから)。</summary>
    public void Bump(int combo, double now) { if (combo == 50 || combo > 0 && combo % 100 == 0) { _combo = combo; _at = now; } }

    public bool Visible(double now) => now - _at is >= 0 and < Open + Hold + Close + FadeOut;

    public void Draw(GameContext ctx, EnsoAssets a, double now)
    {
        double t = now - _at; if (t < 0 || t >= Open + Hold + Close + FadeOut || a.ScrollBase is not { } paper) return;
        int row = 2; float alpha = 1;
        if (t < Open) { row = Math.Min(2, (int)(t / Open * 3)); alpha = (float)(t / Open); }
        else if (t >= Open + Hold + Close) { row = 0; alpha = 1 - (float)((t - Open - Hold - Close) / FadeOut); }
        else if (t >= Open + Hold) row = 2 - Math.Min(2, (int)((t - Open - Hold) / Close * 3));
        var sb = ctx.Sb; var pos = new Vector2(X, _lower ? Gfx.H - Y - BaseH : Y);
        sb.Draw(paper, pos, new Rectangle(_side * BaseW, row * BaseH, BaseW, BaseH), Color.White * alpha);
        if (t >= Open + Hold) return;           // 閉じはじめたら、数字と文字は消す

        var c = pos + new Vector2(BaseW / 2f, BaseH / 2f); string s = _combo.ToString(); bool wide = s.Length > 3;
        float narrow = s.Length > 4 ? 4f / s.Length : 1;        // 10000 からは、4 桁の幅に収める (仮)
        float sx = wide ? WideW * narrow : 1, sy = wide ? WideH : 1, step = wide ? WideStep * narrow : Step;
        float first = wide ? c.X + WideFirst - (1 - narrow) * WideStep / 2 : c.X + NumberX - (s.Length - 1) * Step / 2;       // 左端の数字の中心
        if (a.ScrollNumber is { } tex)
            for (int i = 0; i < s.Length; i++)
                sb.Draw(tex, new Vector2(first + i * step, c.Y + NumberY), new Rectangle((s[i] - '0') * CellW, _side * CellH, CellW, CellH), Color.White * alpha, 0, new Vector2(CellW / 2f, CellH / 2f), new Vector2(sx, sy), SpriteEffects.None, 0);
        var font = ctx.Fonts.Get(FontRole.Main, TextSize); const string text = "コンボ!"; float tw = wide ? WideTextW : 1;
        var at = new Vector2(c.X + (wide ? WideTextX : TextX), c.Y + TextY - font.MeasureString(text).Y / 2);
        for (int pass = 0; pass < 2; pass++)          // 縁を全部描いてから、本体
            for (int i = 0; i < text.Length; i++)
                for (int k = 0; k < (pass == 0 ? 16 : 1); k++)
                {
                    float r = k * MathHelper.TwoPi / 16; var d = pass == 0 ? new Vector2(MathF.Cos(r), MathF.Sin(r)) * TextOutline : Vector2.Zero;
                    font.DrawText(sb, text[i].ToString(), at + new Vector2(TextAt[i] * tw, 0) + d, (pass == 0 ? Color.Black : TextFill) * alpha, 0, Vector2.Zero, new Vector2(tw, 1));
                }
    }
}
