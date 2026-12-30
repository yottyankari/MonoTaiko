using System;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 譜面分岐の見た目: 帯の色・レーンの右の譜面名・「レベルアップ」「レベルダウン」の表示。
/// レベルアップの動き・大きさ・濃さは、参考の連番 (60fps) から測ったもの。レベルダウンの動きと、表示が消えるときは仮。
/// </summary>
public sealed class BranchView
{
    private const int Delay = 2;                       // 分岐が決まってから、動き出すまでのコマ
    private const int LaneFade = 18; private const float LaneAlpha = 0.89f;      // 帯の色が変わる長さ (コマ) と、濃さ
    // 譜面名: 上下に NameGap ずつ離れた文字が、つながって動く。NameMove = コマごとの、いまの名前の y (＋ = 下)。最後は -NameGap で、次の名前が真ん中に来る
    private static readonly string[] Names = { "普通譜面", "玄人譜面", "達人譜面" };
    private static readonly float[] NameMove = { 3, 9.5f, 14, 17.5f, 18.5f, 17.5f, 14.5f, 8.5f, 1.5f, -8.5f, -20.5f, -33.5f, -48, -66, -64, -62, -60, -59 };
    private const float NameGap = 58, NameX = 1741, NameY = 107, NameSize = 62.8f, NameOutline = 5.5f; private const int NameFadeAt = 6; private const float NameFade = 7.5f;
    private static readonly Color[] NameColor = { new(205, 204, 203), new(149, 208, 220), new(243, 153, 232) };
    private const float OutlineAlpha = 4.01f / 255;        // 縁は 16 回重ねるので、1 回分は薄い (色は 1/255 きざみ)。参考の画像で、縁がまわりより 14 くらい明るいのに合わせた
    // 表示: 中心の場所と、コマごとの大きさ・濃さ
    private const float PopX = 424, PopY = 252, PopTextX = -33.5f, PopTextY = 1, PopTextSize = 31, PopTextStep = 1.01f, PopTextOutline = 3;       // PopTextStep: 文字の間隔
    private static readonly float[] PopScale = { 1.04f, 1.11f, 1.15f, 1.18f, 1.19f, 1.19f, 1.19f, 1.18f, 1.17f, 1.13f, 1.1f, 1.05f, 1 }, PopAlpha = { 0.12f, 0.37f, 0.61f, 0.85f, 1 };
    private const int PopHold = 60, PopOut = 5;        // 仮: 消え始めるコマと、消える長さ
    private static readonly Color UpOutline = new(197, 79, 0), DownOutline = new(0, 52, 76);

    private readonly float _top; private int _now, _old; private double _at = -99;
    public BranchView(float top) => _top = top;

    public void Change(int branch, double now) { _old = _now; _now = branch; _at = now; }
    private int Frame(double now) => (int)Math.Clamp(Math.Floor((now - _at) * 60 + 1e-6) - Delay, -1, 9999);

    /// <summary>帯の色と、譜面名。レーンの絵のすぐ上 (叩いた色・ゴーゴーの色より下) に描く。</summary>
    public void DrawLane(GameContext ctx, EnsoAssets a, float laneX, double now)
    {
        var sb = ctx.Sb; int f = Frame(now); float p = Math.Clamp((f + 1) / (float)LaneFade, 0, 1); var at = new Vector2(laneX, _top);
        if (p < 1 && a.LaneBranch[_old] is { } o) sb.Draw(o, at, Color.White * (LaneAlpha * (1 - p)));
        if (a.LaneBranch[_now] is { } b) sb.Draw(b, at, Color.White * (LaneAlpha * p));

        float y = _top + NameY, q = Math.Clamp((f - NameFadeAt) / NameFade, 0, 1), dir = _now >= _old ? 1 : -1;       // レベルダウンは、上下を反対にして動かす (仮)
        if (f >= NameMove.Length) { Name(_now, y, 1); return; }
        float move = f < 0 ? 0 : NameMove[f];
        Name(_old, y + move * dir, 1 - q); Name(_now, y + (move + NameGap) * dir, q);

        void Name(int n, float cy, float alpha)
        {
            if (alpha <= 0) return;
            var font = ctx.Fonts.Get(FontRole.Main, NameSize); var size = TextDraw.MeasureSpaced(font, Names[n], FontRole.Main);
            TextDraw.OutlinedSpaced(sb, font, FontRole.Main, Names[n], new Vector2(NameX, cy) - size / 2, NameColor[n] * alpha, Color.White * (OutlineAlpha * alpha), NameOutline);
        }
    }

    /// <summary>「レベルアップ」「レベルダウン」。どんちゃん・点数より前。</summary>
    public void DrawPopup(GameContext ctx, EnsoAssets a, double now)
    {
        int f = Frame(now); if (f < 0 || f >= PopHold + PopOut || _now == _old) return;
        bool up = _now > _old; if ((up ? a.LevelUp : a.LevelDown) is not { } t) return;
        float s = f < PopScale.Length ? PopScale[f] : 1, alpha = f < PopAlpha.Length ? PopAlpha[f] : Math.Clamp(1 - (f - PopHold + 1) / (float)(PopOut + 1), 0, 1);
        var at = new Vector2(PopX, _top > 276 ? Gfx.H - PopY : PopY);       // 2P は、上下を反対にした場所 (仮)
        var sb = ctx.Sb; sb.Draw(t, at, null, Color.White * alpha, 0, new Vector2(t.Width, t.Height) / 2, s, SpriteEffects.None, 0);

        string text = up ? "レベルアップ" : "レベルダウン"; var font = ctx.Fonts.Get(FontRole.Main, PopTextSize * s);
        float w = font.MeasureString("ア").X, x0 = PopTextX * s - w * (1 + PopTextStep * (text.Length - 1)) / 2, y0 = PopTextY * s - font.MeasureString(text).Y / 2;
        for (int pass = 0; pass < 2; pass++)        // 縁を全部描いてから、文字
            for (int i = 0; i < text.Length; i++)
            {
                var pos = at + new Vector2(x0 + w * PopTextStep * i, y0); string c = text[i].ToString();
                if (pass == 0) TextDraw.Outlined(sb, font, c, pos, Color.Transparent, (up ? UpOutline : DownOutline) * alpha, PopTextOutline * s); else font.DrawText(sb, c, pos, Color.White * alpha);
            }
    }
}
