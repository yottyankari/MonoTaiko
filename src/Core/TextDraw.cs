using System;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>文字の描画の共通部品。縁取りは、すべて 16 点縁取り (文字を 16 方向にずらして縁の色で描き、その上に本体を描く)。</summary>
public static class TextDraw
{
    public const int OutlinePoints = 16;
    private static readonly Vector2[] Dirs = MakeDirs();

    private static Vector2[] MakeDirs()
    {
        var d = new Vector2[OutlinePoints];
        for (int i = 0; i < OutlinePoints; i++)
        {
            double a = Math.PI * 2 * i / OutlinePoints;
            d[i] = new Vector2((float)Math.Cos(a), (float)Math.Sin(a));
        }
        return d;
    }

    /// <summary>文字の間隔 (1 = ふつう)。カタカナ・ひらがなを詰める。</summary>
    public const float KatakanaSpacing = 0.85f, HiraganaSpacing = 0.95f;

    /// <summary>文字の間隔。Sub / En のフォントは、いつも 1 (詰めない)。詰めるのは Main のフォントだけ。</summary>
    public static float Spacing(char c, FontRole role)
        => role != FontRole.Main ? 1f
         : c >= 0x30A0 && c <= 0x30FF || c >= 0xFF66 && c <= 0xFF9F || c == '〆' ? KatakanaSpacing   // カタカナ (ー・ を含む)。〆も、字の幅がカタカナなみ
         : c >= 0x3040 && c <= 0x309F ? HiraganaSpacing                               // ひらがな
         : 1f;

    /// <summary>間隔をつけた文字列の大きさ (1 文字ずつの幅 × 間隔)。</summary>
    /// <param name="tight">【】の、文字のない側の半分を詰める (どんメダルショップ)。</param>
    public static Vector2 MeasureSpaced(SpriteFontBase font, string text, FontRole role, bool tight = false)
    {
        float w = 0;
        foreach (char c in text) w += font.MeasureString(c.ToString()).X * (tight && (c is '【' or '】') ? 0.5f : Spacing(c, role));
        return new Vector2(w, font.MeasureString(text).Y);
    }

    /// <summary>縁取りなしで、間隔 (Spacing) をつけて描く。</summary>
    public static void Spaced(SpriteBatch sb, SpriteFontBase font, FontRole role, string text, Vector2 pos, Color color)
    {
        foreach (char c in text)
        {
            string s = c.ToString();
            font.DrawText(sb, s, pos, color);
            pos.X += font.MeasureString(s).X * Spacing(c, role);
        }
    }

    /// <summary>16 点縁取りで、間隔 (Spacing) をつけて 1 文字ずつ描く。</summary>
    public static void OutlinedSpaced(SpriteBatch sb, SpriteFontBase font, FontRole role, string text, Vector2 pos, Color fill, Color outline, float radius, bool tight = false)
    {
        // 縁は、全部の文字の縁を先に描いて、本体はそのあと (隣の文字の縁が、本体に重ならないように)
        for (int pass = 0; pass < 2; pass++)
        {
            var p = pos;
            foreach (char c in text)
            {
                string s = c.ToString(); float w = font.MeasureString(s).X; bool half = tight && (c is '【' or '】');
                var at = half && c == '【' ? p - new Vector2(w / 2, 0) : p;
                if (pass == 0) foreach (var d in Dirs) font.DrawText(sb, s, at + d * radius, outline);
                else font.DrawText(sb, s, at, fill);
                p.X += w * (half ? 0.5f : Spacing(c, role));
            }
        }
    }

    /// <summary>16 点縁取りの文字。sb は通常のアルファ (BlendState.AlphaBlend) で Begin 済みであること。</summary>
    /// <param name="radius">縁の太さ (px)。</param>
    /// <param name="embolden">本体を太らせる量 (px。0 = そのまま)。</param>
    public static void Outlined(SpriteBatch sb, SpriteFontBase font, string text, Vector2 pos, Color fill, Color outline, float radius, float embolden = 0)
    {
        foreach (var d in Dirs) font.DrawText(sb, text, pos + d * radius, outline);
        if (embolden > 0)   // 細い文字を、少し太らせる (本体を左右にずらして重ね描き)
        {
            font.DrawText(sb, text, pos + new Vector2(-embolden, 0), fill);
            font.DrawText(sb, text, pos + new Vector2(embolden, 0), fill);
        }
        font.DrawText(sb, text, pos, fill);
    }
}
