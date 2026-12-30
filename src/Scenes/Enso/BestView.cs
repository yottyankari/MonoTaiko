using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 自己ベスト。あと少しになると、スコアの数字が点滅し、超えると「ベストスコア更新」の帯と、スコアの後ろの光・キラキラが出る。
/// 場所・大きさ・明るさは、参考の連番 (60fps) に、素材を 1 コマずつ当てはめて測ったもの。
/// </summary>
public sealed class BestView
{
    private const int NearPoints = 50_000;                                       // 残りがこの点数未満で光る
    private const int ShowFrames = 300, OutFrames = 10;                          // 帯は 5 秒くらいで消える (薄くなるのは仮)。スコアの光とキラキラは、曲の終わりまで残る
    private const int Blink = 30; private const float BlinkMin = 0.19f, BlinkMax = 0.8f;      // 数字の光: 30 コマで 1 往復、一定の速さ。テンポには合わせない

    // 帯の真ん中 (y はレーンの上から)。広がった形から縮みながら濃くなり、少し小さくなって、もどる
    private const float BandX = 158.5f, BandY = 102.5f, BandLowerShift = 26;      // BandLowerShift (仮): 2 人プレイの下の段は、コースシンボルと同じだけずらす
    private static readonly float[] BandScale = { 1.14f, 1.12f, 1.10f, 1.08f, 1.06f, 1.04f, 1.01f, 0.98f, 0.955f, 0.96f, 0.97f, 0.98f, 0.99f },
        BandAlpha = { 0.10f, 0.19f, 0.30f, 0.42f, 0.54f, 0.65f, 0.77f, 0.90f, 0.98f };
    private const string Text = "ベストスコア更新"; private const float TextX = 155, TextSize = 26.4f, TextEdge = 3; private const int TextFrom = 4, TextFrames = 11;
    private static readonly int[] White = { 13, 17, 20, 23, 27 };                // 白い光 (0〜3.png) が、左から順に光るコマ
    private const int LightFrom = 8; private const float LightMax = 0.48f;                                             // 帯のまわりの、黄色い光 (加算)
    private static readonly float[] Light = { 0.2f, 0.36f, 0.55f, 0.75f, 0.92f, 1, 1, 1, 1, 0.92f, 0.88f, 0.87f, 0.82f, 0.78f, 0.71f, 0.56f, 0.40f, 0.40f, 0.20f, 0.07f };

    // スコアの後ろの、横長の光 (bestscore_effect.png の 1 段目。加算ではない): 左右に伸びて、少し縮んで止まる
    private const float WideX = 170, WideY = 38, WideAlpha = 0.9f; private const int WideFrom = 1, WideH = 70;
    private static readonly float[] WideScale = { 0.6f, 0.75f, 1, 1.15f, 1.35f, 1.35f, 1.35f, 1.3f, 1.2f, 1.1f };

    // キラキラ (加算。数字の後ろ): 場所と、出るコマ。30 コマでくり返す。だんだん小さくなって消え、8 コマあとに、もう一度だけ 2 コマ光る
    private static readonly (float X, float Y, int At)[] Gleams = { (181, 23, 2), (274.5f, 24, 15), (181, 23, 15), (238, 44, 18), (69, 45.5f, 19), (120, 44, 19), (275, 44, 26), (105, 30, 27) };
    private static readonly float[] GleamScale = { 1, 0.91f, 0.78f, 0.67f, 0.53f, 0.39f, 0.18f, 0, 1, 0.9f };
    private const int GleamLoop = 30, GleamStart = 2;

    private readonly bool _lower; private readonly int _best; private double _nearAt = -1, _at = -1;
    /// <param name="best">これまでの自己ベスト。0 = 記録なし (仮: 何も出さない)。</param>
    public BestView(int best, bool lower) { _best = best; _lower = lower; }

    public void Check(int score, double now)
    {
        if (_best <= 0) return;
        if (_at < 0 && score > _best) { _at = now; if (Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1") Console.WriteLine($"[best] 更新 {_best} → {score}"); } else if (_nearAt < 0 && _best - score < NearPoints) _nearAt = now;
    }

    private static int Frame(double now, double at) => (int)Math.Floor((now - at) * 60 + 1e-6);
    private static float At(float[] table, int n, float rest) => n < 0 ? 0 : n < table.Length ? table[n] : rest;
    // 開発用: MT_BESTAT="3,9,16" 更新してから 0.8 秒ごとに、この番号のコマで止める
    private static readonly int[]? DevFrames = Environment.GetEnvironmentVariable("MT_BESTAT") is { Length: > 0 } s ? Array.ConvertAll(s.Split(','), int.Parse) : null;
    private int Since(double now) => DevFrames != null ? DevFrames[Math.Clamp((int)((now - _at) / 0.8), 0, DevFrames.Length - 1)] : Frame(now, _at);
    private bool Updated => _at >= 0;
    private float Fade(int n) => n < ShowFrames ? 1 : Math.Max(0, 1 - (n - ShowFrames + 1) / (float)OutFrames);

    /// <summary>スコアの数字の後ろの光。y は、数字の段の上端に合わせて top から。</summary>
    public void DrawBehind(SpriteBatch sb, EnsoAssets a, float top, double now)
    {
        int n = Since(now); if (!Updated) return;
        if (a.BestGlow is { } wide && n >= WideFrom)
            sb.Draw(wide, new Vector2(WideX, top + WideY), new Rectangle(0, 0, wide.Width, WideH), Color.White * WideAlpha, 0, new Vector2(wide.Width / 2f, 37), new Vector2(At(WideScale, n - WideFrom, 1), 1), SpriteEffects.None, 0);
        if (a.BestGleam is not { } gleam) return;
        sb.End(); Gfx.Begin(sb, additive: true);
        foreach (var (x, y, at) in Gleams)
        {
            int f = ((n - at) % GleamLoop + GleamLoop) % GleamLoop; if (n < GleamStart || n - f < -8 || f >= GleamScale.Length || GleamScale[f] <= 0) continue;
            sb.Draw(gleam, new Vector2(x, top + y), null, Color.White, 0, new Vector2(gleam.Width, gleam.Height) / 2, GleamScale[f], SpriteEffects.None, 0);
        }
        sb.End(); Gfx.Begin(sb);
    }

    /// <summary>数字に重ねる光の濃さ。</summary>
    public float DigitGlow(double now)
    {
        double from = Updated ? _at : _nearAt; if (from < 0) return 0;
        int f = Updated ? Since(now) : Frame(now, from); float k = 1 - Math.Abs(1 - f % Blink / (Blink / 2f));
        return BlinkMin + (BlinkMax - BlinkMin) * k;
    }

    /// <summary>「ベストスコア更新」の帯。コースシンボルの前。</summary>
    public void DrawBand(GameContext ctx, EnsoAssets a, float top, double now)
    {
        int n = Since(now); if (!Updated || Fade(n) is not (> 0 and var fade)) return;
        var sb = ctx.Sb; var c = new Vector2(BandX, top + BandY + (_lower ? BandLowerShift : 0)); float scale = At(BandScale, n, 1), alpha = At(BandAlpha, n, 1) * fade;
        void Put(Texture2D? tex, float k) { if (tex != null && k > 0) sb.Draw(tex, c, null, Color.White * k, 0, new Vector2(tex.Width, tex.Height) / 2, scale, SpriteEffects.None, 0); }
        Put(a.BestBand, alpha);
        for (int i = 0; i < 4; i++) if (n >= White[i] && n < White[i + 1]) Put(a.BestWhite[i], alpha);
        float ink = Math.Clamp((n - TextFrom + 1) / (float)TextFrames, 0, 1) * fade;
        if (ink > 0)
        {
            var font = ctx.Fonts.Get(FontRole.Main, TextSize); var size = TextDraw.MeasureSpaced(font, Text, FontRole.Main);
            TextDraw.OutlinedSpaced(sb, font, FontRole.Main, Text, new Vector2(TextX, c.Y) - size / 2, Color.Black * ink, Color.White * ink, TextEdge);
        }
        if (n < LightFrom || n >= LightFrom + Light.Length) return;
        sb.End(); Gfx.Begin(sb, additive: true); Put(a.BestLight, LightMax * Light[n - LightFrom] * fade); sb.End(); Gfx.Begin(sb);
    }
}
