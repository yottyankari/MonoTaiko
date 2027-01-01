using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>1 人分の成績。</summary>
/// <param name="Best">これまでのベスト (記録がなければ 0)。</param>
public sealed record ResultInfo(int Side, int Course, SoulGauge Gauge, int Score, int Best, int Good, int Ok, int Bad, int Rolls, int MaxCombo, CharaSet Chara, NamePlate? Plate)
{
    public bool Cleared => Gauge.Cleared;
    /// <summary>演奏スキップで終わったか。王冠と、ベスト更新は、出さない (仮)。</summary>
    public bool Skipped { get; init; }
    /// <summary>AIバトル演奏の成績 (ふつうの演奏は null)。</summary>
    public AiResult? Ai { get; init; }
    /// <summary>この演奏のオプション。Auto = 自動演奏。</summary>
    public PlayOptions Options { get; init; } = new(); public bool Auto { get; init; }
    /// <summary>もらった称号とどんメダル (なければ null)。</summary>
    public RewardInfo? Reward { get; init; }
    /// <summary>王冠の色: 0 銀 (クリア) / 1 金 (フルコンボ) / 2 虹 (ドンダフルコンボ)。なければ -1。</summary>
    public int Crown => !Cleared || Skipped ? -1 : Bad > 0 ? 0 : Ok > 0 ? 1 : 2;
    /// <summary>ベスト更新で増えた点数。記録がなければ 0 (仮: 初めての曲は、更新の帯を出さない。演奏中と同じ)。</summary>
    public int Gain => Best > 0 && !Skipped ? Math.Max(0, Score - Best) : 0;
}

/// <summary>
/// リザルトの、1 人分の板: ゲージ・点数・良可不可・スコアランク・王冠・キャラと吹き出し。
/// 場所と動きは、参考の連番 (60fps) に、素材を 1 コマずつ当てはめて測ったもの。コマの番号 f も、その連番のもの。
/// 2P の板は右半分。名札が右下に来るので、キャラと吹き出しは左右反対の場所 (仮)。
/// </summary>
public sealed class ResultPlayer : IDisposable
{
    public const int React = 224;                 // 吹き出しが出て、クリアの背景に変わりはじめるコマ
    private const int Show = 72, RankAt = 134, CrownAt = 149, Land = 12;            // 数字 / ランク / 王冠が出はじめるコマ。Land コマ後に、板に着く
    public const int ShowSound = Show, BestSound = Show + 13, RankSound = RankAt, CrownSound = CrownAt;     // ランク・王冠の音: 出はじめるコマ。音は 0.25 秒めがいちばん大きいので、板に着くころに合う
    private const int CharaAt = 222;                                             // クリアの動きの、最初のコマ

    // 数字の大きさ (1 コマごと)
    private static readonly float[] ScorePop = { 0.895f, 1.043f, 1.159f, 1.256f, 1.331f, 1.381f, 1.391f, 1.381f, 1.32f, 1.239f, 1.121f, 1, 1, 0.97f, 0.94f, 0.895f, 0.94f, 0.97f };
    private static readonly float[] JudgePop = { 1.3f, 1.225f, 1.15f, 1.07f };
    // ベスト更新の帯の、真ん中の高さ (Show + 1 コマめから)
    private static readonly float[] BandY = { 305, 294, 284, 280, 279, 280, 284, 291, 298, 300, 301, 302, 303, 301, 300, 300, 299 };
    // ランクと王冠: 板に着くまでの大きさと、着いてからの大きさ
    private static readonly float[] Zoom = { 3.03f, 2.98f, 2.91f, 2.81f, 2.68f, 2.53f, 2.36f, 2.165f, 1.944f, 1.698f, 1.425f, 1.125f }, Settle = { 0.8f, 0.85f, 0.9f, 0.95f };
    private static readonly float[] BalloonPop = { 0.814f, 1.038f, 1.165f, 1.209f, 1.201f, 1.179f, 1.136f, 1.082f }, BalloonAlpha = { 0.35f, 0.75f, 0.95f };
    // 花びらの帯の大きさ (236 コマから 2 コマごと)
    private static readonly float[] FlowerPop = { 0.82f, 0.975f, 1.107f, 1.174f, 1.15f, 1.11f, 1.09f, 1 }, FlowerAlpha = { 0.25f, 0.7f, 0.95f };

    private static readonly string[] CourseNames = { "かんたん", "ふつう", "むずかしい", "おに", "おに" };
    private const int CharaW = CharaAnim.FrameW; private const float CharaScale = 0.695f; private static readonly Vector2 CharaPos = new(-9, 547);

    private static readonly Vector2 OptionPos = new(286, 189);        // 演奏オプションのアイコンの左上
    public readonly ResultInfo Info; private readonly ResultAssets _a; private readonly SoulGauge _gauge;
    /// <summary>称号とどんメダルの演出 (もらったものがなければ null)。</summary>
    public readonly RewardView? Reward; private const int SpeechOut = RewardView.From + 3;      // 吹き出しが消えはじめるコマ (動画から。もらったものがなくても、2 秒で消える)
    private readonly float _dx; private readonly bool _right; private readonly RenderTarget2D _course, _scoreText, _bestText, _speech; private readonly int _mood;

    /// <param name="random">吹き出しのことばを選ぶ。</param>
    public ResultPlayer(GameContext ctx, ResultAssets a, ResultInfo info, Random random)
    {
        Info = info; _a = a; _right = info.Side == 1; _dx = _right ? 960 : 0; _gauge = info.Gauge.Upright();
        _course = Text(ctx, FontRole.Main, CourseNames[Math.Clamp(info.Course, 0, 4)], 26, 3);
        _scoreText = Text(ctx, FontRole.Main, "スコア", 27, 0);
        _bestText = Text(ctx, FontRole.Main, "ベストスコア更新!", 27, 3.5f);
        // 仮: 0 = フルコンボ以上 / 1 = クリア / 2 = クリアまであと少し (クリアの 8 割から) / 3 = それより下
        _mood = info.Crown >= 1 ? 0 : info.Cleared ? 1 : info.Gauge.Points >= info.Gauge.ClearBars * SoulGauge.BarPoints * 0.8 ? 2 : 3;
        if (info.Reward is { } got && info.Ai == null) Reward = new RewardView(ctx, a, got, info.Side);
        var words = a.Words(_mood); _speech = Text(ctx, FontRole.Main, words.Length > 0 ? words[random.Next(words.Length)] : "", 43, 5);
    }

    /// <summary>縁つきの文字を、1 枚の画像にする (薄くしても、縁が透けない)。描画の外で呼ぶこと。</summary>
    public static RenderTarget2D Text(GameContext ctx, FontRole role, string text, float size, float edge, Color? edgeColor = null, Color? fill = null) => Lines(ctx, role, new[] { text }, size, edge, 0, edgeColor, fill);
    /// <summary>何行かを、真ん中にそろえて。pitch = 行の間隔。</summary>
    public static RenderTarget2D Lines(GameContext ctx, FontRole role, string[] lines, float size, float edge, float pitch, Color? edgeColor = null, Color? fill = null)
    {
        var font = ctx.Fonts.Get(role, size); var m = Vector2.Zero; bool tight = Array.Exists(lines, l => l.Contains('【')); foreach (var l in lines) m = Vector2.Max(m, TextDraw.MeasureSpaced(font, l, role, tight)); /* tight: 「【夏】」の前後を、つめる */ int pad = (int)Math.Ceiling(edge) + 6;
        var rt = new RenderTarget2D(ctx.Gd, Math.Clamp((int)Math.Ceiling(m.X) + pad * 2, 1, 4096), (int)Math.Ceiling(m.Y + pitch * (lines.Length - 1)) + pad * 2);
        ctx.Gd.SetRenderTarget(rt); ctx.Gd.Clear(Color.Transparent); Gfx.Begin(ctx.Sb);
        for (int i = 0; i < lines.Length; i++)
        {
            var at = new Vector2(pad + (m.X - TextDraw.MeasureSpaced(font, lines[i], role, tight).X) / 2, pad + pitch * i);
            if (edge > 0) TextDraw.OutlinedSpaced(ctx.Sb, font, role, lines[i], at, fill ?? Color.White, edgeColor ?? Color.Black, edge, tight);
            else TextDraw.Spaced(ctx.Sb, font, role, lines[i], at, fill ?? Color.White);
        }
        ctx.Sb.End(); ctx.Gd.SetRenderTarget(null); return rt;
    }

    private float MirrorX(float x) => _right ? 1922 - x : x;       // キャラの側にあるもの
    private static void Center(SpriteBatch sb, Texture2D? t, float x, float y, float scale, float alpha = 1, Rectangle? src = null, float turn = 0)
    {
        if (t == null || alpha <= 0) return;
        var r = src ?? t.Bounds; sb.Draw(t, new Vector2(x, y), r, Color.White * Math.Min(1, alpha), turn, new Vector2(r.Width / 2f, r.Height / 2f), scale, SpriteEffects.None, 0);
    }
    private static float At(float[] a, float f, float after) { int i = (int)f; return i < 0 ? a[0] : i < a.Length ? a[i] : after; }
    private static float Ramp(float f, float from, float len) => Math.Clamp((f - from) / len, 0, 1);

    /// <summary>f = 画面が出てからのコマ (60fps)。Gfx.Begin していない状態で呼ぶ。</summary>
    public void Draw(GameContext ctx, float f, double now)
    {
        var sb = ctx.Sb; int half = _right ? 960 : 0;
        Gfx.Begin(sb);
        if (_a.Panel is { } p) sb.Draw(p, new Vector2(half, 0), new Rectangle(half, 0, 960, p.Height), Color.White);
        int icons = OptionIcons.Count(Info.Options, Info.Auto);
        if (icons > 0 && _a.OptionBack is { } ob)       // 黒い板: 右の端を、最後のアイコンに合わせる。左は、コース名の下まで
        {
            float right = _dx + OptionPos.X + OptionIcons.Pitch * (icons - 1) + 50.5f, from = _dx + 254; int body = ob.Width - 13;       // 13 = 絵の右の影
            if (right - body > from) sb.Draw(ob, new Rectangle((int)from, 178, (int)(right - body - from) + 1, ob.Height), new Rectangle(0, 0, 1, ob.Height), Color.White);
            sb.Draw(ob, new Vector2((int)(right - body), 178), Color.White);
        }
        if (_a.CourseSymbol is { } cs) sb.Draw(cs, new Vector2(_dx + 31, 153), new Rectangle(Math.Clamp(Info.Course, 0, 4) * 272, 0, 272, 96), Color.White);
        if (_course != null) sb.Draw(_course, new Vector2(_dx + 126 - 9, 210 - _course.Height / 2f), Color.White);       // 左の端をそろえる (仮: 参考にあるのは「おに」だけ)
        OptionIcons.Draw(sb, Info.Options, new Vector2(_dx, 0) + OptionPos, Info.Auto);
        sb.End();
        DrawGauge(ctx, f, now);

        Gfx.Begin(sb); DrawChara(sb, f, now); sb.End();
        int rank = ScoreRankView.RankOf(Info.Score);
        if (rank >= 0) DrawPrize(sb, _a.Rank, new Rectangle(rank * 326, 0, 326, 276), new Vector2(_dx + 212.8f, 510.2f), f, RankAt, true);
        if (Info.Crown >= 0) DrawPrize(sb, _a.Crown, new Rectangle(Info.Crown * 170, 0, 170, 160), new Vector2(_dx + 392.1f, 505), f, CrownAt, false);

        Gfx.Begin(sb);
        if (_a.PanelText is { } pt) sb.Draw(pt, new Vector2(half, 0), new Rectangle(half, 0, 960, pt.Height), Color.White);
        DrawScore(sb, f);
        if (f >= Show)
        {
            int[] n = { Info.Good, Info.Ok, Info.Bad, Info.Rolls, Info.MaxCombo };
            for (int i = 0; i < n.Length; i++) Digits(sb, _a.JudgeNumber, 39, 50, n[i], _dx + 862, 312.3f + 62 * i, 31.8f, At(JudgePop, f - Show, 1));
        }
        sb.End();
        if (rank >= 0) DrawSparkles(sb, RankStars, 23, RankAt + Land + 14, 235, f);
        if (Info.Crown >= 0) DrawSparkles(sb, CrownStars, 27, CrownAt + Land + 8, 245, f);

        Gfx.Begin(sb);
        if (Info.Cleared && Info.Ai == null) DrawFlowers(sb, f);       // AIバトル演奏では、花と吹き出しは出ない (動画から)
        DrawSpeech(sb, f);
        Info.Plate?.Draw(sb, new Vector2(_right ? 1920 - 38 - 338 : 38, 931));
        sb.End();
        Reward?.Draw(sb, f);
    }

    // 右の桁の真ん中を x にそろえる
    private static void Digits(SpriteBatch sb, Texture2D? t, int w, int h, int value, float x, float y, float step, float scale)
    {
        if (t == null) return;
        string s = value.ToString();
        for (int i = 0; i < s.Length; i++) Center(sb, t, x - (s.Length - 1 - i) * step, y, scale, 1, new Rectangle((s[i] - '0') * w, 0, w, h));
    }

    // 演奏画面のゲージを、縮めて描く。数字が出るときに、いっぺんにたまる
    private static readonly Vector2 GaugeScale = new(0.694f, 0.7f), GaugePos = new(78.2f, 207.7f), SoulAt = new(853.9f, 239.1f);
    private void DrawGauge(GameContext ctx, float f, double now)
    {
        var from = SoulGauge.Origin; var m = Matrix.CreateTranslation(-from.X, -from.Y, 0) * Matrix.CreateScale(GaugeScale.X, GaugeScale.Y, 1) * Matrix.CreateTranslation(GaugePos.X + _dx, GaugePos.Y, 0);
        ctx.Sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, null, null, m);
        _gauge.DrawResult(ctx, _a.Gauge, now, f >= Show, Ramp(f, Show, 6), (SoulAt - GaugePos) / GaugeScale + from);
        ctx.Sb.End();
    }

    /// <summary>「まだ遊べる」の声が鳴りはじめたコマ (まだなら -1)。</summary>
    public float StillAt { get; set; } = -1;
    private const float JumpDelay = 120;       // 声が、いちど切れて、また始まるところ (2 秒め) でジャンプする (仮)

    private double _charaFrom = -1;            // 画面が出た時刻。ドンで飛ばしても、動きが飛ばないように

    private void DrawChara(SpriteBatch sb, float f, double now)
    {
        var set = Info.Chara; CharaAnim? a = null; double sec = 0; bool loop = true; if (_charaFrom < 0) _charaFrom = now;
        if (Info.Ai != null) { a = set.Get("result/clear"); sec = now - _charaFrom; }        // AIバトル演奏では、黒から晴れるときから、勝っても負けても、クリア失敗でも、よろこぶ (動画から)
        else if (f >= CharaAt)
        {
            sec = (f - CharaAt) / 60.0;
            if (Info.Cleared) a = set.Get("result/clear");
            else if (StillAt >= 0 && f >= StillAt + JumpDelay && set.Get("entry_ss_loop") is { } jump) { a = jump; sec = (f - StillAt - JumpDelay) / 60.0; loop = false; }      // 1 回だけ跳んで、最後のコマで止まる
            else if (set.Get("result/failure_in") is { } fall && sec < fall.Duration) { a = fall; loop = false; }
            else if (set.Get("result/failure_loop") is { } down) { a = down; sec -= set.Get("result/failure_in")?.Duration ?? 0; }
        }
        if (a == null) { a = set.Get("normal"); sec = Math.Floor(f) % Math.Min(EntryScene.NormalFrames, a?.Count ?? 1) / 60.0 + 1e-4; }        // エントリーと同じで、はじめの 26 コマだけをくり返す
        a?.Draw(sb, new Vector2(_right ? 1922 - CharaPos.X - CharaW * CharaScale : CharaPos.X, CharaPos.Y), sec, loop, 1, CharaScale, _right);
    }

    private void DrawScore(SpriteBatch sb, float f)
    {
        Center(sb, _scoreText, _dx + 285, 299, 1);
        if (f < Show) return;
        float band = Info.Gain > 0 ? Ramp(f, Show, 2.5f) : 0, y = At(BandY, f - Show - 1, 299), text = Ramp(f, Show + 13, 3);
        if (band > 0)
        {
            Center(sb, _a.BestBand, _dx + 290.9f, y, 1, band);
            if (f < Show + 13) Gain(1); else { Gain(text); Center(sb, _bestText, _dx + 220, 294, 1, text); }
        }
        if (band > 0 && f >= 90 && f < 101) { sb.End(); Gfx.Begin(sb, additive: true); Center(sb, _a.BestGlow, _dx + 290.9f, 299, 1, 1 - (f - 90) / 11); sb.End(); Gfx.Begin(sb); }          // 黄色く光って
        if (band > 0 && f >= 101 && f < 101 + _a.BestSlash.Length) Center(sb, _a.BestSlash[(int)f - 101], _dx + 290.9f, 299, 1);       // 白い光が通る

        // 点数: 縁を全部描いてから、数字
        if (_a.ScoreNumber is { } t)
        {
            string s = Info.Score.ToString(); float k = At(ScorePop, f - Show, 1);
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < s.Length; i++) Center(sb, t, _dx + 424 - (s.Length - 1 - i) * 46, 362.3f, k, 1, new Rectangle((s[i] - '0') * 70, row * 85, 70, 85));
        }
        void Gain(float alpha)
        {
            if (_a.BestNumber is not { } n) return;
            string g = Info.Gain.ToString();
            for (int i = 0; i < g.Length; i++) Center(sb, n, _dx + 457.5f - (g.Length - 1 - i) * 14, 295, 1, alpha, new Rectangle((g[i] - '0') * 15, 0, 15, 18));
        }
    }

    // スコアランク・王冠: 大きいところから縮んで着き、後ろに光が広がる。ランクは、着くまで 4 つに重なって見えて、着くと、光る写しが広がって消える
    private void DrawPrize(SpriteBatch sb, Texture2D? t, Rectangle src, Vector2 at, float f, int from, bool rank)
    {
        float k = f - from; if (t == null || k < 0) return;
        if (k < Land)
        {
            float s = At(Zoom, k, 1), alpha = k * k / 121; Gfx.Begin(sb);
            if (rank)
            {
                float u = s - 1.125f, x0 = at.X - 12.8f - 30.6f * u, x1 = at.X + 46.2f + 151 * u, y0 = at.Y - 14.8f - 41 * u, y1 = at.Y + 29.9f + 95 * u;
                Center(sb, t, x0, y0, s, alpha, src); Center(sb, t, x1, y0, s, alpha, src); Center(sb, t, x1, y1, s, alpha, src); Center(sb, t, x0, y1, s, alpha, src);
            }
            else Center(sb, t, at.X, at.Y, s, alpha, src);
            sb.End(); return;
        }
        float l = k - Land, size = At(Settle, l, 1);
        if (l < 36)          // 光: 近くまでの濃い光と、板いっぱいに広がる、とても薄い光
        {
            float v = Ramp(l, 2, 8) * (1 - Ramp(l, 24, 12)); Gfx.Begin(sb, additive: true);
            Center(sb, _a.CrownRays, at.X, at.Y, 0.62f + 0.017f * l, 0.7f * v, null, l * 0.008f); Center(sb, _a.CrownRays, at.X, at.Y, 0.7f + 0.09f * l, 0.05f * v, null, l * 0.008f); sb.End();
        }
        Gfx.Begin(sb); Center(sb, t, at.X, at.Y, size, 1, src); sb.End();
        if (rank && l < 30) { Gfx.Begin(sb, additive: true); Center(sb, t, at.X, at.Y, size * (1.05f + 0.025f * l), 1 - l / 30, src); Center(sb, t, at.X, at.Y, size * 1.04f, 0.7f * (1 - l / 14), src); sb.End(); }
    }

    // ランクと王冠のキラキラ: (x, y, 大きさ, 1 回目に光りはじめるコマ)。1 回目は小さい。last より後は、もう光りはじめない
    private static readonly (float X, float Y, float S, int At)[] RankStars = { (155.5f, 440, 0.45f, 157), (283, 498, 0.42f, 157), (126, 545, 0.48f, 157), (264, 571, 0.42f, 153), (195, 586, 0.28f, 157), (278, 432, 0.28f, 157), (121, 486, 0.2f, 157), (137, 458, 0.2f, 160), (211, 433, 0.26f, 163) };
    private static readonly (float X, float Y, float S, int At)[] CrownStars = { (437.5f, 469, 0.42f, 186), (323, 466, 0.4f, 173), (451, 571, 0.42f, 174), (345, 591, 0.27f, 173), (321, 548, 0.25f, 190) };
    private void DrawSparkles(SpriteBatch sb, (float X, float Y, float S, int At)[] stars, int period, int first, int last, float f)
    {
        const float Life = 15; Gfx.Begin(sb);
        foreach (var (x, y, s, at) in stars)
        {
            float k = f - at; if (k < 0 || f < first) continue;
            bool small = k < period && at < first + 14; if ((k %= period) >= Life || f - k > last) continue;
            float grow = k < 6 ? (k + 1) / 6 : 1, v = Math.Min(Math.Min(1, (k + 1) / 3), (Life - k) / 5);
            Center(sb, _a.Star, _dx + x, y, s * grow * (small ? 0.5f : 1), v);
        }
        sb.End();
    }

    // クリア: 足もとに花が咲く
    private void DrawFlowers(SpriteBatch sb, float f)
    {
        float k = (f - 236) / 2; if (k < 0) return;
        Center(sb, _a.FlowerBand, MirrorX(267), 895, At(FlowerPop, k, 1), At(FlowerAlpha, k, 1));
        Bloom(_a.Flowers[2], 243, 908, 0.68f, 251); Bloom(_a.Flowers[0], 143, 873, 0.97f, 259); Bloom(_a.Flowers[1], 441, 783, 0.75f, 267);
        foreach (var (x, y, s, at) in FootStars) if (f >= Math.Max(at, 250)) Center(sb, _a.Star, MirrorX(x), y, s, ResultBackground.Twinkle(f, at));
        void Bloom(Texture2D? t, float x, float y, float size, int at)       // ふくらんで、少しもどる。29 コマ咲いて、14 コマで消える。120 コマごとにくり返す (仮)
        {
            float g = f - at; if (g < 0 || (g %= 120) >= 43) return;
            Center(sb, t, MirrorX(x), y, size * (g < 4 ? g / 4 * 1.15f : 1.15f - 0.15f * Ramp(g, 4, 3)), 1 - Ramp(g, 29, 14));
        }
    }
    // 足もとの小さい星: (x, y, 大きさ, 光りはじめるコマ)
    private static readonly (float X, float Y, float S, int At)[] FootStars = { (82, 826, 0.32f, 225), (423, 797, 0.28f, 225), (395, 902, 0.22f, 225), (137, 912, 0.3f, 256), (137, 697, 0.27f, 256), (362, 668, 0.3f, 256) };

    private void DrawSpeech(SpriteBatch sb, float f)
    {
        float k = f - React; if (k < 0 || Info.Ai != null || _a.Balloon is not { } t) return;
        float left = 1 - Ramp(f, SpeechOut, 10); if (left <= 0) return;
        float s = At(BalloonPop, k, 1), x = MirrorX(652); var src = new Rectangle(0, _mood * 350, t.Width, 350);
        sb.Draw(t, new Vector2(x, 790.8f), src, Color.White * (At(BalloonAlpha, k, 1) * left), 0, new Vector2(src.Width / 2f, 175), s, _right ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
        Center(sb, _speech, x + (_right ? -25 : 25), 795, s * Math.Min(1, 330f / _speech.Width), Ramp(k, 4.5f, 3.5f) * left);
    }

    public void Dispose() { _course.Dispose(); _scoreText.Dispose(); _bestText.Dispose(); _speech.Dispose(); Reward?.Dispose(); Info.Plate?.Dispose(); }
}
