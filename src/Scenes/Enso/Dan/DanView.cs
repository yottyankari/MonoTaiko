using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 段位道場の演奏画面の、ふつうの演奏と違うところ: 上の背景・下の条件・魂ゲージ・曲の間の襖。
/// 場所・色・動きは、段位道場 2026 の録画 (初段と六段) を、1 コマずつ測ったもの。画像は 07.dan。
/// </summary>
public sealed class DanView : IDisposable
{
    private readonly GraphicsDevice _gd; private readonly Dictionary<string, Texture2D?> _tex = new();
    public DanView(GraphicsDevice gd)
    {
        _gd = gd;
        string root = Path.Combine(Env.Default, "graphics", "07.dan");        // 演奏中に読んで止まらないように、先に全部 (段位の板だけは、使う 1 枚)
        if (Skin.DirExists(root)) foreach (var f in Skin.GetFiles(root, "*.png", SearchOption.AllDirectories)) { var n = Path.GetRelativePath(root, f)[..^4].Replace('\\', '/'); if (!n.StartsWith("info/plate/") && !n.StartsWith("change/") && !n.StartsWith("result/") && !n.StartsWith("select/")) T(n); }
        _open = Load("fusuma_open.ogg"); _close = Load("fusuma_close.ogg");
        static float[]? Load(string f) { var p = Path.Combine(Env.Default, "sounds", "dan", f); try { return Skin.Exists(p) ? Sfx.Load(p) : null; } catch (Exception e) { Console.WriteLine($"[dan] {f} を読めませんでした ({e.Message})"); return null; } }
    }
    private Texture2D? T(string name)
    {
        if (_tex.TryGetValue(name, out var t)) return t;
        var p = Path.Combine(Env.Default, "graphics", "07.dan", name + ".png"); return _tex[name] = Skin.Exists(p) ? Gfx.LoadTexture(_gd, p) : null;
    }
    public Texture2D? MiniBg => T("minitaiko_bg");
    public Texture2D? EndText => T("end_text");
    private readonly float[]? _open, _close;
    public void PlayOpen() => Sfx.Play(_open);
    public void PlayClose() => Sfx.Play(_close);
    public void Dispose() { foreach (var t in _tex.Values) t?.Dispose(); _tex.Clear(); }

    // ---- 上の背景 ----
    private const float SpeedA = 45, SpeedB = 72.1f, SpeedC = 65.5f, SpeedD = 45, StartB = -279, StartC = -266, StartD = 768;       // 左へ流れる速さ (px / 秒) と、始まりの位置
    private const double PetalFirst = 1.73, PetalCycle = 5.35; private const float PetalX = 675, PetalVx = -260, PetalVy = 142;    // 花びら: 1 回めと、くり返し (秒)、出てくる x、速さ
    private double _from = double.NaN;
    public void DrawBack(SpriteBatch sb, double now)
    {
        if (double.IsNaN(_from)) _from = now; double sec = now - _from;
        if (T("background/background") is { } b) sb.Draw(b, Vector2.Zero, Color.White);
        Flow("background/layer_a", 0, SpeedA); Flow("background/layer_b", StartB, SpeedB); Flow("background/layer_c", StartC, SpeedC); Flow("background/layer_d", StartD, SpeedD);
        double p = sec - PetalFirst;
        if (p >= 0 && T("background/petal") is { } petal)
        {
            float s = (float)(p % PetalCycle), y = -petal.Height + PetalVy * s, x = PetalX + PetalVx * s;
            if (y < 276) for (int i = -1; i <= 1; i++) sb.Draw(petal, new Vector2(x + i * 960, y), Color.White);
        }
        void Flow(string name, float start, float speed)
        {
            if (T(name) is not { } t) return;
            double x = (start - speed * sec) % t.Width; if (x > 0) x -= t.Width;
            for (; x < Gfx.W; x += t.Width) sb.Draw(t, new Vector2((float)x, 0), Color.White);
        }
    }

    // ---- 曲の間の襖。左右から閉まって、待って、開く ----
    public const double CloseAfter = 1.95, ShutSec = 1.03, WaitSec = 5.65, OpenSec = 0.25;       // 最後の音符から閉まりはじめるまで / 閉まりきるまで / 閉まりはじめから、次に開くまで / 開ききるまで
    public const double SwapSec = 1.3;                                                         // 仮: 閉まってから、中で次の曲に替わるまで (閉まりはじめから)
    private const float DoorX = 1208.5f, DoorTravel = 711; private const int LaneTop = 288, LaneBottom = 484;
    // 閉まるときの、すきまの半分 (1/30 秒ごと)。すっと来て、少しずつになり、最後にもう 1 度閉まる
    private static readonly float[] Shut = { 711, 521, 394, 312, 249, 199, 157, 123, 96, 77, 75, 73, 71, 70, 69, 67, 65, 64, 63, 61, 59, 58, 55, 53, 50, 44, 35, 27, 20, 14, 6, 0 };
    /// <summary>襖のすきまの半分 (0 = 閉まっている)。</summary>
    private static float Gap(DanRun run, double now)
    {
        if (run.CloseAt >= 0)
        {
            double f = (now - run.CloseAt) * 30; int i = (int)f; if (f < 0) return DoorTravel;
            return i + 1 >= Shut.Length ? 0 : MathHelper.Lerp(Shut[i], Shut[i + 1], (float)(f - i));
        }
        double u = Math.Clamp((now - run.OpenAt) / OpenSec, 0, 1); return DoorTravel * (float)(1 - (1 - u) * (1 - u));
    }
    /// <summary>レーンの音符の前、左の太鼓の後ろに描く。</summary>
    public void DrawDoors(SpriteBatch sb, DanRun run, double now)
    {
        if (run.CloseAt >= 0 ? run.NextMovie != null : run.Movie != null) return;           // 映像が流れるところは、襖なし
        float g = Gap(run, now); if (g >= DoorTravel || T("fusuma") is not { } t) return;
        int y = (LaneTop + LaneBottom - t.Height) / 2, cut = LaneTop - y; var src = new Rectangle(0, cut, t.Width, LaneBottom - LaneTop);
        sb.Draw(t, new Vector2(DoorX + g, LaneTop), src, Color.White);
        sb.Draw(t, new Vector2(DoorX - g - t.Width, LaneTop), src, Color.White, 0, Vector2.Zero, 1, SpriteEffects.FlipHorizontally, 0);
    }
    /// <summary>右上の曲名: 襖が閉まる途中で消えて、開くときに、次の曲のものが出る。</summary>
    public static bool ShowHeader(DanRun run, double now) => Cracked(run) && run.CloseAt < 0 ? now >= run.OpenAt + CrackHeader : run.CloseAt >= 0 ? (run.NextMovie is { } m ? !m.Overlay || now < run.CloseAt + m.OldTitleSec : now < run.CloseAt + 0.45) : now >= run.OpenAt || run.Index == 0;

    // ---- 画面が割れて次の曲になったとき (十段): 右上の曲名は、あとから、いちどに出る。1 曲ごとの条件は、しばらく前の曲のまま。消えて、次の曲のものに替わる ----
    private const double CrackHeader = 2.93, RowSwap = 0.175, RowGone = 0.24, RowIn = 0.49;       // OpenAt から / あとは、条件が替わりはじめてから
    private static bool Cracked(DanRun run) => run.Index > 0 && run.Movie is { Overlay: true };

    // ---- レーンの真ん中の曲名 ----
    private const float TitleX = 1208, TitleY = 386, SubY = 444, SubSize = 29, SubEdge = 4; private const double TitleOut = 2.25, TitleFade = 0.45;
    public void DrawTitle(GameContext ctx, DanRun run, Texture2D title, string sub, double now)
    {
        float a = Cracked(run) && run.CloseAt < 0 ? run.Movie!.TitleAlpha(now, TitleFade) : 1 - (float)Math.Clamp((now - run.OpenAt - TitleOut) / TitleFade, 0, 1); if (a <= 0) return;
        var sb = ctx.Sb; float w = Math.Min(1, 1300f / title.Width);
        sb.Draw(title, new Vector2(TitleX, TitleY), null, Color.White * a, 0, new Vector2(title.Width, title.Height) / 2, w, SpriteEffects.None, 0);
        if (sub.Length > 0) Center(ctx, FontRole.Main, SubSize, sub, new Vector2(TitleX, SubY), Color.White * a, Color.Black * (a * a * a), SubEdge);
    }

    private static void Center(GameContext ctx, FontRole role, float size, string s, Vector2 at, Color fill, Color edge, float r)
    { var f = ctx.Fonts.Get(role, size); TextDraw.OutlinedSpaced(ctx.Sb, f, role, s, at - TextDraw.MeasureSpaced(f, s, role) / 2, fill, edge, r); }
    private static void Right(GameContext ctx, float size, string s, Vector2 at, float r, float a = 1)
    { var f = ctx.Fonts.Get(FontRole.Main, size); var m = TextDraw.MeasureSpaced(f, s, FontRole.Main); TextDraw.OutlinedSpaced(ctx.Sb, f, FontRole.Main, s, at - new Vector2(m.X, m.Y / 2), Color.White * a, Color.Black * (a * a * a), r); }

    // ---- 魂ゲージ ----
    private const int GaugeX = 720, GaugeY = 202, CellX = 738, CellW = 21, LampY = 242, Cells = 50, GaugeEnd = 1062;       // GaugeEnd: 目盛りの右の端 (GaugeX から)。そこから先は、魂の板
    private const double RainbowSec = 5 / 60.0, RainbowFade = 0.3; private const float LineAlpha = 0.3f;
    private double _fullAt = -1;
    /// <summary>左 l から右 r まで、ゲージの色でうめる (演奏画面のゲージの、赤と黄色の目盛りの絵から)。</summary>
    public static void Lamp(SpriteBatch sb, EnsoAssets a, bool yellow, int l, int r, int y, Color c) { if (r > l && a.GaugeLight is { } t) sb.Draw(t, new Rectangle(l, y, r - l, 40), new Rectangle((yellow ? 2 : 0) * CellW + 4, 26, 12, 40), c); }
    public void DrawGauge(GameContext ctx, DanRun run, SoulGauge g, EnsoAssets a, double now)
    {
        var sb = ctx.Sb; int border = Math.Clamp(run.Course.Gauge.Red / 2, 1, Cells), lit = g.Points / SoulGauge.BarPoints, x1 = CellX + border * CellW, end = GaugeX + GaugeEnd;
        if (!g.Full) _fullAt = -1; else if (_fullAt < 0) _fullAt = now;
        if (T("info/gauge_border_plate") is { } plate) sb.Draw(plate, new Vector2(1161, 168), Color.White);
        Center(ctx, FontRole.Main, 28, "魂ゲージ", new Vector2(1315, 196), Color.White, HeadEdge, HeadR);
        Right(ctx, LimitSize, $"{run.Course.Gauge.Red} %以上", new Vector2(1698, 207), LimitR);
        if (T("gauge/1p_unfilled") is { } b) sb.Draw(b, new Vector2(GaugeX, GaugeY), Color.White);
        if (T("gauge/border") is { } y && x1 < end) sb.Draw(y, new Vector2(x1, GaugeY), new Rectangle(x1 - GaugeX, 0, y.Width - (x1 - GaugeX), y.Height), Color.White);
        void Bar(bool yellow, int from, int to) => Lamp(sb, a, yellow, CellX + from * CellW, Math.Min(end, CellX + to * CellW), LampY, Color.White);
        Bar(g.Cleared, 0, Math.Min(lit, border)); Bar(true, border, lit);
        if (_fullAt >= 0 && T("gauge/rainbow") is { } rb) sb.Draw(rb, new Vector2(GaugeX, LampY), new Rectangle(0, (int)(now / RainbowSec % 8) * (rb.Height / 8), rb.Width, rb.Height / 8), Color.White * (float)Math.Min(1, (now - _fullAt) / RainbowFade));
        if (T("gauge/overlay") is { } line) sb.Draw(line, new Vector2(GaugeX, LampY), Color.White * LineAlpha);
        if (T("info/gauge_border_cell") is { } cell) sb.Draw(cell, new Vector2(CellX + (border - 1) * CellW - 7, 232), Color.White);
    }

    // ---- 下の、条件 ----
    private const int RowY = 571, RowStep = 159, InX = 512, InW = 966, InSongW = 642, SubInX = 1247, SubInW = 232, SubStep = 50;
    private const float HeadSize = 27, HeadR = 2.5f, LimitSize = 35.5f, LimitR = 4; private static readonly Color HeadEdge = new(96, 72, 56);
    private const double PulseSec = 1, FlowSec = 4 / 3.0;          // 白く光るのは 1 秒に 1 回、虹は 4/3 秒で 1 まわり (右へ)
    private const double LastSec = 10;                          // 仮: 「未満」の条件が光りはじめるのは、終わりの 10 秒前
    private static readonly float[] Stretch = { 1.09f, 1.18f, 1.15f, 1.12f, 1.09f, 1.06f, 1.03f };       // 数が変わると、上に伸びて戻る (スコアと同じ)
    private readonly int[] _shown = { -1, -1, -1, -1 }; private readonly double[] _changed = { -9, -9, -9, -9 };

    private const float FailSize = 63.5f, FailR = 6; private const double FailFade = 10 / 60.0; private readonly double[] _failAt = { -1, -1, -1 };       // 「達成失敗」の字と、濃くなる時間
    /// <summary>条件の棒の色: 半分まで・半分から・達成。</summary>
    public static readonly Color BarRed = new(250, 205, 35), BarGold = new(250, 255, 54), BarMax = new(255, 162, 183);
    private static readonly Color DangerColor = new(236, 87, 37), FailNumber = new(70, 70, 70);
    private enum Bar { None, Red, Gold, Max, Danger, Rainbow, Fail }
    private readonly record struct Look(int Number, float Fill, Bar Bar, bool Pulse, bool Gray);
    /// <param name="over">もう数は変わらない (曲が終わった)。</param>
    private const double RollPace = 6.1;       // 仮: 1 曲ごとの連打は、残りの連打 (いま叩いているものは入れない) で、1 秒にこれより多く叩かないと届かないとき、点滅する (達人の録画では、6.0 は黄色、6.3 は点滅)
    private static Look Judge(DanCourse.Condition c, DanCourse.Border b, int v, bool over, bool soon, double rolls = 999)
    {
        if (c.Less)
        {
            int left = Math.Max(0, b.Red - v), p = b.Red > 0 ? left * 100 / b.Red : 0;
            if (left == 0) return new(0, 0, Bar.Fail, false, true);
            if (over && v < b.Gold) return new(left, 1, Bar.Rainbow, false, false);
            if (left <= 2 && left < b.Red || p <= 25) return new(left, p / 100f, Bar.Danger, !over, false);         // 境目は仮 (録画では、30 のうち 6・8 のうち 2・5 のうち 2 が点滅、30 のうち 9 は黄色)
            return new(left, p / 100f, v < b.Gold ? Bar.Max : Bar.Gold, soon && !over, false);         // 金をのがすと、黄色
        }
        if (v >= b.Gold) return new(v, v == 0 && !over ? 0 : 1, Bar.Rainbow, false, false);
        if (v >= b.Red) return new(v, 1, Bar.Max, !over && b.Gold - v <= Math.Max(15, b.Gold * 0.037), v == 0);      // 仮: 金まであと少しのとき
        if (over) return new(v, 0, Bar.Fail, false, true);          // 仮: 届かないまま終わったら、すぐ「達成失敗」
        int q = (int)(v * 100L / b.Red); if (c.PerSong && c.Kind == DanCourse.Kind.Roll && v > 0 && b.Red - v > rolls * RollPace) return new(v, q / 100f, Bar.Danger, true, false);
        return new(v, q / 100f, q >= 50 ? Bar.Gold : Bar.Red, q >= 95 && !over, v == 0);
    }

    public void DrawInfo(GameContext ctx, DanRun run, double now)
    {
        var sb = ctx.Sb; if (T("info/total_notes") is { } back) sb.Draw(back, new Vector2(0, 540), Color.White);
        var list = run.Course.Conditions; int shown = run.Index; float fade = 1;
        if (run.Index > 0 && (run.Movie is { Overlay: true } m ? m.PanelAt : run.Extra?.DoorPanelAt) is { } panel)
        {
            double u = now - panel; if (u < RowSwap) shown--;
            fade = u < RowGone ? 1 - (float)Math.Clamp(u / RowGone, 0, 1) : (float)Math.Clamp((u - RowGone) / (RowIn - RowGone), 0, 1);
        }
        for (int i = 0; i < list.Count && i < 3; i++)
        {
            var c = list[i]; float y = RowY + i * RowStep; int song = c.PerSong ? shown : run.Index; float a = c.PerSong ? fade : 1; var border = c.Of(song); int v = run.Value(c, song); bool past = song < run.Index;
            if (T("info/exam_bg") is { } bg) sb.Draw(bg, new Vector2(104, y), Color.White);
            Center(ctx, FontRole.Main, HeadSize, c.Name, new Vector2(308, y + 27), Color.White, HeadEdge, HeadR);
            if (T($"info/badge/{(c.PerSong ? song + 1 : 0)}") is { } badge) sb.Draw(badge, new Vector2(134, y + 62), Color.White * a);
            Right(ctx, LimitSize, $"{border.Red} {(c.Less ? "未満" : "以上")}", new Vector2(476, y + 92), LimitR, a);

            var look = Judge(c, border, v, past || (c.PerSong ? run.SongOver : run.Over), !past && run.Last && run.Left < LastSec, run.RollsLeft); int w = c.PerSong ? InSongW : InW; float fx = c.PerSong ? 493 : 491;
            if (T(c.PerSong ? "info/exam_overlay_1" : "info/exam_frame_back_all") is { } fb) sb.Draw(fb, new Vector2(fx, y + 16), Color.White);
            Fill(sb, look, c.PerSong ? "exam_rainbow" : "exam_rainbow_all", InX, y + 37, w, 6, now, a);
            if (T(c.PerSong ? "info/exam_overlay_2" : "info/exam_frame_front_all") is { } ff) sb.Draw(ff, new Vector2(fx, y + 16), Color.White);
            if (_shown[i] != look.Number) { if (_shown[i] >= 0 && a >= 1) _changed[i] = now; _shown[i] = look.Number; }
            int f = (int)((now - _changed[i]) * 60 + 1e-6); Number(sb, "info/Large_Gauge_Number", look, new Vector2(515, y + 20), 55.5f, f >= 0 && f < Stretch.Length ? Stretch[f] : 1, a);

            if (look.Bar != Bar.Fail) _failAt[i] = -1; else if (_failAt[i] < 0) _failAt[i] = now;
            if (_failAt[i] >= 0) { float d = (float)Math.Min(1, (now - _failAt[i]) / FailFade); Center(ctx, FontRole.Main, FailSize, "達成失敗", new Vector2(InX + w / 2f, y + 81), new Color(255, 0, 0) * d, Color.Black * (d * d * d), FailR); }

            if (!c.PerSong) continue;
            for (int k = 0; k < 2; k++)            // 終わった曲の分は、右に小さく
            {
                float sy = y + 27 + k * SubStep;
                if (T("info/exam_sub_bg") is { } none) sb.Draw(none, new Vector2(1199, sy), Color.White);
                if (k >= song) continue;
                float q = k == run.Index - 1 ? fade : 1;
                var s = Judge(c, c.Of(k), run.Value(c, k), true, false);
                if (T($"info/chip/{k}") is { } chip) sb.Draw(chip, new Vector2(1199, sy + 8), Color.White * q);
                if (T("info/exam_sub_track") is { } tr) sb.Draw(tr, new Vector2(1235, sy), Color.White * q);
                Fill(sb, s, "exam_sub_rainbow", SubInX, sy + 12, SubInW, 2, now, q);
                if (T("info/exam_sub_front") is { } fr) sb.Draw(fr, new Vector2(1235, sy), Color.White * q);
                Number(sb, "info/Mini_Gauge_Number", s, new Vector2(1246.5f, sy + 5), 20, 1, q);
            }
        }
        if (T($"info/plate/{run.Course.Plate}") is { } rank) sb.Draw(rank, new Vector2(1535, 524), Color.White);
    }

    private void Fill(SpriteBatch sb, Look look, string rainbow, int x, float y, int w, int soft, double now, float a)
    {
        int n = (int)Math.Round(w * Math.Clamp(look.Fill, 0, 1)); if (n <= 0 || look.Bar is Bar.None or Bar.Fail) return;
        if (look.Bar == Bar.Danger) { float d = look.Pulse ? 1 - Math.Abs((float)(now / PulseSec % 1) * 2 - 1) : 1; sb.Draw(Gfx.Pixel, new Rectangle(x, (int)y + soft / 2, n, (soft == 6 ? 86 : 32) - soft), DangerColor * (d * a)); return; }        // あと少しで落とす: だいだいが、暗くなって戻る
        if (look.Bar == Bar.Rainbow)
        {
            if (T("info/" + rainbow) is not { } r) return;
            int half = r.Width / 2, at = soft == 2 ? 0 : (int)(half * (1 - now / FlowSec % 1));       // 終わった曲の小さい棒は、流れない
             sb.Draw(r, new Vector2(x, y), new Rectangle(Math.Clamp(at, 0, r.Width - n), 0, n, r.Height), Color.White * a); return;       // 2 まわり分の絵なので、半分ずらすと元にもどる
        }
        int h = soft == 6 ? 86 : 32; sb.Draw(Gfx.Pixel, new Rectangle(x, (int)y, n, h), look.Bar switch { Bar.Red => BarRed, Bar.Gold => BarGold, _ => BarMax } * a);
        if (look.Pulse) { float p = 1 - Math.Abs((float)(now / PulseSec % 1) * 2 - 1); sb.Draw(Gfx.Pixel, new Rectangle(x, (int)y + soft / 2, n, h - soft), Color.White * (p * a)); }
    }

    private void Number(SpriteBatch sb, string name, Look look, Vector2 at, float step, float stretch, float a)
    {
        if (T(name) is not { } t) return;
        int w = t.Width / 10, h = t.Height / 2, row = look.Bar == Bar.Rainbow ? 1 : 0; float feet = h * 0.76f;       // feet: 伸びるときに動かないところ (数字の下のふち)
        foreach (char c in look.Number.ToString())
        {
            sb.Draw(t, at + new Vector2(0, feet), new Rectangle((c - '0') * w, row * h, w, h), (look.Bar == Bar.Fail ? FailNumber : look.Gray ? new Color(128, 128, 128) : Color.White) * a, 0, new Vector2(0, feet), new Vector2(1, stretch), SpriteEffects.None, 0);
            at.X += step;
        }
    }
}
