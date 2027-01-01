using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 魂ゲージ。10000 点満点で、200 点ごとに 1 目盛り (全部で 50)。
/// 伸び率は、譜面 Wiki の表から: 良 = 10000 ÷ (魂に必要な良の割合 × コンボ数)、可・不可は、良に対する倍率。
/// 位置は、参考の連番から測ったもの。
/// </summary>
public sealed class SoulGauge
{
    public const int Max = 10000, BarPoints = 200, Bars = 50;
    private readonly int _course; private readonly bool _is2P; private bool _lower;       // _is2P: 青いゲージ (2P 側)、_lower: 2 人プレイの下の段 (上下が反対)
    public readonly int Good, Ok, Bad, ClearBars;
    public int Points { get; private set; }
    public bool Cleared => Points >= (_dan != null ? _dan.Course.Gauge.Red * 100 : ClearBars * BarPoints);
    // 段位道場: 3 曲で 1 つのゲージ。伸び率は、ふつうの 3 分の 1 (初段の録画で、目盛りが増える音符の番号が、これで全部合う)
    private readonly DanRun? _dan; private double _fine;
    public bool Full => Points >= Max;

    /// <summary>AIバトル演奏の画面か。</summary>
    public bool InAi;
    /// <param name="level">★の数。</param>
    /// <param name="combo">この譜面の、音符 (ドン・カッ) の数。</param>
    public SoulGauge(int course, int level, int combo, bool is2P, bool lower, DanRun? dan = null)
    {
        _dan = dan;
        _course = course; _is2P = is2P; _lower = lower; ClearBars = course switch { <= 0 => 30, 1 or 2 => 35, _ => 40 };
        // 魂に必要な良の割合・可の倍率・不可の倍率
        var (soul, ok, bad) = course switch
        {
            <= 0 => level <= 1 ? (0.6, 0.75, 0.5) : level <= 3 ? (0.63333, 0.75, 0.5) : (0.73333, 0.75, 0.5),
            1 => level <= 2 ? (0.65628, 0.75, 0.5) : level == 3 ? (0.69538, 0.75, 0.5) : level == 4 ? (0.70331, 0.75, 0.75) : (0.75, 0.75, 1.0),
            2 => level <= 2 ? (0.77607, 0.75, 0.75) : level == 3 ? (0.72534, 0.75, 1.0) : level == 4 ? (0.69156, 0.75, 1.17) : level == 5 ? (0.67494, 0.75, 1.25) : (0.68743, 0.75, 1.25),
            _ => level <= 7 ? (0.70753, 0.5, 1.6) : level == 8 ? (0.7, 0.5, 2.0) : (0.76249, 0.5, 2.0),
        };
        Good = Math.Max(1, (int)Math.Round(Max / (soul * Math.Max(1, combo)), MidpointRounding.AwayFromZero));
        Ok = Math.Max(1, (int)(Good * ok + 1e-6)); Bad = Math.Max(1, (int)(Good * bad + 1e-6));
        Points = DevStart;
        if (dan != null) { _fine = dan.Index == 0 ? DevStart : dan.Points; Points = (int)(_fine + 1e-6); }
    }

    /// <summary>段位道場: 次の曲へ引きつぐ、端数つきの点数。</summary>
    public double Fine => _dan != null ? _fine : Points;
    public void Add(Judge.Result r)
    {
        if (_dan == null) { AddWhole(r); return; }
        _fine = Math.Clamp(_fine + (r == Judge.Result.Good ? Good : r == Judge.Result.Ok ? Ok : -Bad) / 3.0, 0, Max); Points = (int)(_fine + 1e-6);
    }
    private void AddWhole(Judge.Result r) => Points = Math.Clamp(Points + (r == Judge.Result.Good ? Good : r == Judge.Result.Ok ? Ok : -Bad), 0, Max);

    // ---- 表示 ----
    private const float X = 725, Y = 204; private const int W = 1195, H = 84;      // 土台の左上と、1 コマの大きさ
    private const int CellX = 13, CellY = 12, CellW = 21, CellH = 66;              // 目盛り: 土台の左上から
    private const int RainbowX = 8, RainbowY = 6, RainbowH = 77; private const double RainbowSec = 5 / 60.0;       // 虹のコマの長さは仮
    private const float LineAlpha = 0.28f;                                         // 区切る線の濃さ
    // クリア中の黄色い光: 30 コマ (0.5 秒) に 1 回、このコマごとの濃さで光る。参考の連番 (60fps) から測ったもの
    private static readonly float[] Glow = { 0, 0.24f, 0.52f, 0.8f, 1, 0.85f, 0.61f, 0.42f, 0.21f, 0 }; private const double GlowFrames = 30;
    private const float ClearTextX = 37.5f, ClearTextY = 29, ClearTextY2P = 32, ClearTextAiUp = 3.5f /* AIバトル演奏の画面では、少し高い (動画と、ユーザーの画像から) */, ClearTextSize = 24.7f, ClearTextOutline = 4;      // 「クリア」の中心: クリア台の左端・土台の上端から
    private static readonly Color ClearTextDark = new(0x80, 0x7F, 0x7E);
    private const double SoulBlinkSec = 0.6; private const float FlameScale = 1; private const double FlameFps = 15;       // 仮
    /// <summary>魂の中心 (1P)。飛んできた音符も、ここに着く。</summary>
    public static readonly Vector2 Soul = new(1834, 247);
    /// <summary>2P は、画面の真ん中 (y = 540) で、上下を反対にした場所。</summary>
    public static Vector2 SoulOf(bool is2P) => is2P ? new Vector2(Soul.X, Gfx.H - Soul.Y) : Soul;

    /// <summary>リザルト用: 同じ点数の、上下が反対でないゲージ。</summary>
    public SoulGauge Upright() { var g = (SoulGauge)MemberwiseClone(); g._lower = false; g.InAi = false; return g; }
    /// <summary>土台の左上。</summary>
    public static readonly Vector2 Origin = new(X, Y);
    /// <summary>リザルト用: filled = たまっているか、full = 虹の濃さ、soulAt = 魂の場所。</summary>
    public void DrawResult(GameContext ctx, EnsoAssets a, double now, bool filled, float full, Vector2 soulAt)
    {
        int points = Points; if (!filled) Points = 0;
        Draw(ctx, a, now, false, full, soulAt); Points = points;
    }

    /// <param name="lit">音符が着いたところ (魂の文字を白く)。</param>
    public void Draw(GameContext ctx, EnsoAssets a, double now, bool lit, float full = 1, Vector2? soulAt = null)
    {
        var sb = ctx.Sb; int group = _course <= 0 ? 2 : _course <= 2 ? 1 : 0, filled = Points / BarPoints, stage = ClearBars - 1;
        float top = _lower ? Gfx.H - Y - H : Y;
        // 土台の左上から (x, y)、高さ h のところに描く。2P は上下を反対に
        void Put(Texture2D t, float x, float y, Rectangle src, float alpha) =>
            sb.Draw(t, new Vector2(X + x, top + (_lower ? H - y - src.Height : y)), src, Color.White * alpha, 0, Vector2.Zero, 1, _lower ? SpriteEffects.FlipVertically : SpriteEffects.None, 0);

        if (a.GaugeBase is { } b) Put(b, 0, 0, new Rectangle(0, (group + (_is2P ? 3 : 0)) * H, W, H), 1);
        if (a.GaugeLight is { } l && !(Full && full >= 1))
        {
            void Cell(int i, int kind, float alpha) => Put(l, CellX + i * CellW, CellY, new Rectangle(kind * CellW, 0, CellW, CellH), alpha);
            for (int i = 0; i < filled; i++) Cell(i, i < stage ? _is2P ? 1 : 0 : i == stage ? 3 : 4, 1);
            double g = now * 60 % GlowFrames; int gi = (int)g; float glow = gi + 1 < Glow.Length ? MathHelper.Lerp(Glow[gi], Glow[gi + 1], (float)(g - gi)) : 0;
            if (Cleared && glow > 0) for (int i = 0; i < stage; i++) Cell(i, 2, glow);
        }
        if (Full && a.GaugeRainbow is { } r) Put(r, RainbowX, RainbowY, new Rectangle(0, (group * 8 + (int)(now / RainbowSec % 7)) * RainbowH, r.Width, RainbowH), full);
        if (a.GaugeBase is { } lines) Put(lines, 0, 0, new Rectangle(0, (6 + group) * H, W, H), LineAlpha);

        DrawClearText(ctx, stage, top);
        DrawSoul(sb, a, now, lit, full, soulAt);
    }

    private void DrawClearText(GameContext ctx, int stage, float top)
    {
        var sb = ctx.Sb; var font = ctx.Fonts.Get(FontRole.Main, ClearTextSize); var size = TextDraw.MeasureSpaced(font, "クリア", FontRole.Main);
        var at = new Vector2(X + CellX + stage * CellW + ClearTextX, top + (_lower ? H - ClearTextY2P : ClearTextY) - (InAi ? ClearTextAiUp : 0));
        TextDraw.OutlinedSpaced(sb, font, FontRole.Main, "クリア", at - size / 2, Cleared ? Color.White : ClearTextDark, Color.Black, ClearTextOutline);

    }

    /// <summary>魂の文字と、満タンの炎。</summary>
    public void DrawSoul(SpriteBatch sb, EnsoAssets a, double now, bool lit, float full = 1, Vector2? soulAt = null)
    {
        var soul = soulAt ?? SoulOf(_lower);
        if (Full && a.SoulFlame is { } f)
        {
            int fw = f.Width / 8; var src = new Rectangle((int)(now * FlameFps % 8) * fw, 0, fw, f.Height);
            sb.Draw(f, soul, src, Color.White * full, 0, new Vector2(fw * 0.35f, f.Height * 0.68f), FlameScale, SpriteEffects.None, 0);
        }
        if (a.SoulText is { } s)
        {
            int h = s.Height / 3; var o = new Vector2(s.Width / 2f, h / 2f);
            sb.Draw(s, soul, new Rectangle(0, lit || Cleared ? h : 0, s.Width, h), Color.White, 0, o, 1, SpriteEffects.None, 0);
            if (Cleared) sb.Draw(s, soul, new Rectangle(0, h * 2, s.Width, h), Color.White * (float)(0.5 - 0.5 * Math.Cos(now / SoulBlinkSec * Math.PI * 2)), 0, o, 1, SpriteEffects.None, 0);
        }
    }

    /// <summary>開発用: 点数を決めたゲージ。</summary>
    public static SoulGauge Of(int course, int points, bool is2P) => new(course, 8, 500, is2P, false) { Points = points };
    private static readonly int DevStart = int.TryParse(Environment.GetEnvironmentVariable("MT_GAUGE"), out var v) ? v : 0;      // 開発用: この点数から始める

    /// <summary>開発用: Wiki に載っている例と、計算が合うか。</summary>
    public static void Check()
    {
        foreach (var (name, level, combo, clear, soul) in new[] { ("きたさいたま2000", 10, 802, 500, 625), ("十露盤2000", 10, 765, 471, 589), ("バチお先生(ロング)", 8, 999, 572, 715), ("Punishment", 9, 999, 616, 770),
            ("Blue Rose Ruin", 8, 765, 422, 527), ("スクロール・ミカ", 7, 765, 445, 556), ("ドドンガド～ン", 8, 727, 400, 500), ("初音ミクの消失", 10, 1257, 800, 1000), ("気焔万丈神楽", 10, 1141, 728, 910), ("Irregular Clock", 9, 905, 572, 715), ("真・画竜点睛(普通)", 9, 512, 308, 385), ("Many wow bang!(双打)", 9, 326, 200, 250) })
        {
            var g = new SoulGauge(3, level, combo, false, false); int c = (int)Math.Ceiling(8000.0 / g.Good), s = (int)Math.Ceiling(10000.0 / g.Good);
            Console.WriteLine($"[gauge] {(c == clear && s == soul ? "OK" : "NG")} {name} ★{level} {combo}: 良{g.Good} 可{g.Ok} 不可-{g.Bad} クリア{c}/{clear} 魂{s}/{soul}");
        }
    }
}
