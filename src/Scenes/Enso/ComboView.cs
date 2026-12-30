using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>太鼓の上のコンボ数と「コンボ」の文字。位置と動きは、参考の連番 (60fps) から測ったもの。</summary>
public sealed class ComboView
{
    private const float CenterX = 400, Bottom = 134;             // 数字の並びの中心と、数字のコマの下端 (レーンの上端から)
    private const int CellW = 66, CellH = 78;
    private const float Step = 52, WideStep = 43.8f, WideWidth = 0.87f;         // 数字の間隔。1000 からは、横だけ細くする
    private const float TextSize = 29.8f, TextOutline = 4.5f, TextX = 396, TextY = 152;      // 「コンボ」の文字 (中心)
    // 増えたとき、下端はそのままで、上に伸びて戻る (1 コマごとの高さ)
    private static readonly float[] Stretch = { 1.1f, 1.2f, 1.171f, 1.143f, 1.114f, 1.086f, 1.057f, 1.029f };
    // キラキラ: 数字 1 つごとに 3 か所 (数字の下端の中心から)。順番に光る。1 コマに 1px ずつ上がり、終わりの 7 コマで消える
    private static readonly Vector2[] GleamPos = { new(0, -62), new(16, -48), new(-12, -52) };
    private const int GleamSlot = 9, GleamCycle = 36, GleamFrames = 15;

    private readonly int _course; private double _at = -9;
    public ComboView(int course) => _course = course;

    /// <summary>コンボが増えた。</summary>
    public void Bump(double now) => _at = now;

    /// <summary>コンボ数の段: -1 出さない / 0 白 / 1 銀 / 2 金。</summary>
    public int Row(int combo)
    {
        var (a, b, c) = _course switch { <= 1 => (5, 10, 30), 2 => (10, 30, 50), _ => (10, 50, 100) };
        return combo < a ? -1 : combo < b ? 0 : combo < c ? 1 : 2;
    }

    /// <summary>音符の口パクの絵 (notes/Normal の 0 / 1 / 2)。白は 10 コマ、銀・金は 5 コマごとに切りかえる (測ったのは銀だけ。白と金は仮)。</summary>
    public int Mouth(int combo, double now)
    {
        int row = Row(combo); if (row < 0) return 0;
        return (long)Math.Floor(now * 60 / (row == 0 ? 10 : 5)) % 2 == 0 ? 0 : row == 2 ? 2 : 1;
    }

    public void Draw(GameContext ctx, EnsoAssets a, float top, int combo, double now)
    {
        int row = Row(combo); if (row < 0) return;
        var sb = ctx.Sb; string s = combo.ToString();
        float w = combo >= 1000 ? WideWidth : 1, step = combo >= 1000 ? WideStep : Step, bottom = top + Bottom;
        int f = (int)Math.Floor((now - _at) * 60 + 1e-6); float h = f >= 0 && f < Stretch.Length ? Stretch[f] : 1;
        float X(int i) => CenterX + (i - (s.Length - 1) / 2f) * step;
        if (a.ComboNumber is { } tex)
            for (int i = 0; i < s.Length; i++)
                sb.Draw(tex, new Vector2(X(i), bottom), new Rectangle((s[i] - '0') * CellW, row * CellH, CellW, CellH), Color.White, 0, new Vector2(CellW / 2f, CellH), new Vector2(w, h), SpriteEffects.None, 0);
        if (row >= 1 && a.Gleam is { } gleam)
            for (int k = 0; k < GleamPos.Length; k++)
            {
                int n = (int)(((long)Math.Floor(now * 60) - k * GleamSlot) % GleamCycle); if (n < 0) n += GleamCycle;
                if (n >= GleamFrames) continue;
                float alpha = Math.Min(n == 0 ? 0.85f : 1, (GleamFrames - n) * 0.145f);
                for (int i = 0; i < s.Length; i++)
                    sb.Draw(gleam, new Vector2(X(i) + GleamPos[k].X * w, bottom + GleamPos[k].Y - n), null, Color.White * alpha, 0, new Vector2(gleam.Width / 2f, gleam.Height / 2f), 1, SpriteEffects.None, 0);
            }
        var font = ctx.Fonts.Get(FontRole.Main, TextSize); var size = TextDraw.MeasureSpaced(font, "コンボ", FontRole.Main);
        TextDraw.OutlinedSpaced(sb, font, FontRole.Main, "コンボ", new Vector2(TextX, top + TextY) - size / 2f, Color.White, Color.Black, TextOutline);
    }
}
