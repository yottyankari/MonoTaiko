using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// リザルトの、1 人分の背景: 模様・富士山・流れる雲。クリアなら、途中で明るい色に変わり、花火が上がって、山が伸びる。
/// 場所と動きは、参考の連番 (60fps) に、素材を 1 コマずつ当てはめて測ったもの。2P 側は、左右反対の場所 (仮)。
/// </summary>
/// <param name="two">2 人プレイ: いちばん後ろの絵だけを描く。</param>
public sealed class ResultBackground(ResultAssets a, int side, bool cleared, bool two)
{
    private const int React = ResultPlayer.React - 1, FadeFrames = 9;

    // 雲: 絵の番号、左上、1 コマに進む距離、出てくるまでのコマ (0 = はじめから出ている)、大きさ、山より後ろか、左右反対か
    private static readonly (int No, float X, float Y, float V, int In, float Scale, bool Behind, bool Flip)[] Clouds =
    {
        (6, 768, 214, -0.48f, 0, 1, true, false), (0, 1706, 165, -0.11f, 38, 1, true, false), (6, 1650, -5, -0.12f, 0, 1, true, false), (7, -208, 401, -0.3f, 63, 1, true, false), (2, -223, 79, -0.48f, 0, 0.55f, true, false),
        (5, 470, 595, -0.395f, 89, 1, false, false), (1, 1241, 911, -0.435f, 60, 1, false, false), (1, 132, 902, -0.775f, 60, 1, false, true), (3, -320, 874, -0.295f, 0, 1, false, false), (4, 669, 873, -0.777f, 68, 1, false, false), (2, 1383, 622, -0.28f, 0, 1, false, false),
    };
    private const int CloudLoop = 900, CloudOut = 60;                      // 仮: 15 秒で消えて、はじめの場所からくり返す (連番は、流れて出てくるところまで)

    // 花火: 絵の番号、真ん中、開ききったときの大きさ、開くはやさ、そのあとのふくらみ
    private static readonly (int No, float X, float Y, float Open, float Speed, float Grow)[] Works = { (0, 1760, 430.4f, 1, 0.1f, 0.0076f), (1, 1260.3f, 310, 0.8f, 0.083f, 0.008f), (2, 1100.1f, 629.6f, 1, 0.107f, 0.0095f) };
    // 花火: はじめだけ 3 つ同時。そのあとは、NextWork コマめから WorkEvery コマごとに、1 つずつ (仮: 間かくと順番。連番にあるのは、最初の 1 つ = 右の黄色まで)
    private const int NextWork = 58, WorkEvery = 60;
    // 星: 場所、大きさ、光りはじめるコマ (React から)
    private static readonly (float X, float Y, float S, int At)[] Stars = { (1620, 883, 1.5f, 47), (962, 969, 1.4f, 47), (1283, 589, 0.9f, 47), (1602, 187, 0.8f, 47), (1771, 652, 1.3f, 17), (1283, 985, 1, 17), (125, 1030, 0.7f, 17) };
    /// <summary>星の明るさ: 12 コマで光り、15 コマそのまま、15 コマで消える。60 コマごとにくり返す。from = どれかの回の、光りはじめるコマ。</summary>
    public static float Twinkle(float f, float from) { float k = ((f - from) % 60 + 60) % 60; return k < 12 ? k / 12 : k < 27 ? 1 : k < 42 ? 1 - (k - 27) / 15 : 0; }

    /// <param name="f">画面が出てからのコマ。</param>
    public void Draw(SpriteBatch sb, float f)
    {
        float c = cleared ? Math.Clamp((f - React) / FadeFrames, 0, 1) : 0;
        if (c < 1) Layer(sb, f, false, 1);
        if (c > 0) Layer(sb, f - React, true, c);
    }

    private void Layer(SpriteBatch sb, float f, bool bright, float alpha)
    {
        if (a.Bg[bright ? 1 : 0] is { } bg) sb.Draw(bg, Vector2.Zero, new Rectangle(0, bright ? 0 : side * 1080, 1920, 1080), Color.White * alpha);
        if (two) return;
        DrawClouds(sb, f, bright, alpha, true);
        if (a.Mountain[side, bright ? 1 : 0] is { } m)            // 下の端はそのままで、上に伸びる
            sb.Draw(m, new Vector2(side == 0 ? 1920 - m.Width : 0, 1080), null, Color.White * alpha, 0, new Vector2(0, m.Height), new Vector2(1, bright ? Stretch(f) : 1), SpriteEffects.None, 0);
        DrawClouds(sb, f, bright, alpha, false);
        if (bright)
        {
            foreach (var (no, x, y, open, speed, grow) in Works)
            {
                float k = f - 9; Work(no, x, y, k < 0 ? Math.Max(0, open + speed * k) : open + grow * k, 1 - Math.Clamp((f - 24) / 11, 0, 1));
            }
            if (f > NextWork)
            {
                int n = (int)((f - NextWork) / WorkEvery); float g = f - NextWork - n * WorkEvery, k = g - 7; var (no, x, y, open, _, _) = Works[n % Works.Length];
                Work(no, x, y, open * (k < 0 ? Math.Max(0, 1 + 0.15f * k) : 1 + 0.0064f * k), 1 - Math.Clamp((g - 26) / 10, 0, 1));
            }
        }
        void Work(int no, float x, float y, float s, float v)
        {
            if (a.Fireworks[no] is { } t && v > 0 && s > 0) sb.Draw(t, new Vector2(Mirror(x), y), null, Color.White * (alpha * v), 0, new Vector2(t.Width / 2f, t.Height / 2f), s, SpriteEffects.None, 0);
        }
        if (bright && a.Star is { } star)
            foreach (var (x, y, s, at) in Stars)
            {
                float v = Twinkle(f, at); if (v <= 0) continue;
                sb.Draw(star, new Vector2(Mirror(x), y), null, Color.White * (alpha * v), 0, new Vector2(star.Width / 2f, star.Height / 2f), s, SpriteEffects.None, 0);
            }
    }

    private float Mirror(float x) => side == 0 ? x : 1920 - x;

    // 山の高さ: 沈む → 1.2 倍 → 1.3 倍 → 0.9 倍 → 1.1 倍 → 0.9 倍で、止まる
    private static float Stretch(float f)
    {
        if (f <= 22) return In(1, 0.792f, f / 22);
        if (f <= 35) return Out(0.792f, 1.2f, (f - 22) / 13);
        if (f <= 50) return Out(1.2f, 1.3f, (f - 35) / 16);
        if (f <= 60) return In(1.3f, 0.9f, (f - 50) / 10);
        if (f <= 74) return Out(0.9f, 1.1f, (f - 60) / 14);
        return f <= 89 ? In(1.1f, 0.9f, (f - 74) / 15) : 0.9f;
        static float In(float a, float b, float t) => a + (b - a) * t * t;
        static float Out(float a, float b, float t) => b + (a - b) * (1 - t) * (1 - t);
    }

    private void DrawClouds(SpriteBatch sb, float f, bool bright, float alpha, bool behind)
    {
        f = Math.Max(0, f); bool first = f < CloudLoop; f %= CloudLoop;
        foreach (var (no, x, y, v, fade, scale, back, flip) in Clouds)
        {
            if (back != behind || a.Clouds[bright ? 2 : side][no] is not { } t) continue;
            int rise = fade > 0 ? fade : first ? 0 : CloudOut; float w = Math.Min(rise > 0 ? Math.Min(1, f / rise) : 1, Math.Min(1, (CloudLoop - f) / CloudOut)), left = x + v * f;
            sb.Draw(t, new Vector2(side == 0 ? left : 1920 - left - t.Width * scale, y), null, Color.White * (alpha * w), 0, Vector2.Zero, scale, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
        }
    }
}
