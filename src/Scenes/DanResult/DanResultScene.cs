using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// 段位道場のリザルト: 1 枚め (曲ごとの成績) → 2 枚め (合計と、条件の判定、合格・不合格) → 合格なら「○段 合格」の画面 → おしまい。
/// 場所と時刻は、録画 (2026 の初段・達人、2022 の名人) を、1 コマずつ測ったもの。
/// </summary>
public sealed class DanResultScene : IScene
{
    public string DevName => "danresult"; public double DevTime => _t0 < 0 ? -1 : Env.Now - _t0;
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";

    // ---- 1 枚め (画面が明けはじめてからの秒) ----
    private const double FadeIn = 19 / 60.0, BgmAt = 0.25, PlateAt = 0.483, StripAt = 1.03, StripStep = 0.417, Page1Ready = 2.3, Page1Auto = 31;
    private static readonly float[] PlateDrop = { -900, -472, -338, -259, -81, 20, 1, -5, -10, -10, -6, -4, 0 };          // 1/40 秒ごと、止まる場所からの距離
    private static readonly float[] StripX = { 1428, 1186, 549, 326, 72, 40, 30, 26, 18, 14, 9, 6, 3, 2, 0 };
    // ---- 2 枚め (ドンを叩いてからの秒) ----
    private static readonly float[] Slide = { 1560, 1300, 1070, 841, 639, 460, 316, 195, 100, 29, -8, -21, -13, -6, -1, 3, 6, 8, 8, 6, 4, 2, 1, 0 };       // 1/60 秒ごと
    private const double InfoAt = 0.98, InfoSec = 0.24, GaugeAt = 1.56, CellsPerSec = 20.6, RowWait = 1.1, RowFade = 0.27, FillSec = 1.65, SongStep = 0.67, RevealSec = 0.17, StampWait = 1.24, SkipStamp = 0.54;
    private const double ReactAt = 1.35, StampToShoudan = 8.52, FailAuto = 15 /* 仮 */, LeaveOk = 2;                      // 合格・不合格の字が出てから
    // ---- 合格の画面 ----
    private const double CrossSec = 0.2, Word1 = 0.6, Word2 = 1.05, WordSec = 0.1, WordGlow = 0.2, SweepAt = 1.85, ConfettiAt = 1.3, ShoudanAuto = 12 /* 仮 */, ShoudanVoice = 2.2 /* 仮 */;
    // 着がえ (光が立ちはじめてからの秒) と、達人のお祝いの文字 (合格の画面の秒)。録画 (2026 達人 銀枠赤合格) から
    private const double DressAt = 3.13, DressVoice = 0.30, DressSwap = 0.43, DressEnd = 0.8, WordOut = 13.3, WordOutSec = 0.27, CongratsAt = 13.8, CongratsSec = 0.3, CongratsAuto = 30 /* 仮 */;
    public const int Tatsujin = 18; private readonly CharaAnim? _costume; private readonly Texture2D? _soft; private readonly bool _congrats;
    private bool Dressed(double h) => _costume is { Loaded: true } && h >= DressAt + DressSwap;
    private const double FadeOutSec = 0.6;

    private static readonly string[] Names = { "五級", "四級", "三級", "二級", "一級", "初段", "二段", "三段", "四段", "五段", "六段", "七段", "八段", "九段", "十段", "玄人", "名人", "超人", "達人" };
    private const string Glyphs = "一二三四五六七八九十初級段玄名超達人合格";       // text_gold と text_silver の、番号の順
    private static readonly Pad[] Don = { Pad.DonL, Pad.DonR, Pad.DonL2, Pad.DonR2 };

    private readonly DanRun _run; private readonly double _points; private readonly int _side, _rank, _ring, _gauge; private readonly DanRun.Stat _total; private readonly CharaSet _chara; private readonly NamePlate _plate; private readonly IScene _back;
    private readonly DanResultArt _a; private readonly EnsoAssets _soul; private readonly LoopBgm? _bgm; private readonly CoinPrompt _coin; private readonly Ending? _ending; private readonly bool _newBest;
    private readonly (string Title, int Course, int Level)[] _songs; private readonly int[] _word = Array.Empty<int>(); private readonly bool _hasShoudan;
    private double _t0 = -1, _p2 = -1, _stamp = -1, _shou = -1, _leave = -1; private bool _bgmOn, _ended;

    /// <summary>条件 1 つ分の、判定と時刻 (2 枚めの秒)。</summary>
    private sealed class Row { public DanCourse.Condition C = null!; public double At, Fill; public int[] Number = null!, Rank = null!; public float[] Part = null!; public double[] Reveal = null!; }
    private readonly List<Row> _rows = new(); private double _gaugeEnd;

    /// <param name="newBest">これまででいちばん上の段位に、はじめて合格したか。</param>
    /// <param name="back">段位をえらぶ画面 (もう使わないので、この画面が片づける)。</param>
    public DanResultScene(GameContext ctx, DanRun run, double points, int side, CharaSet chara, NamePlate plate, bool newBest, IScene back)
    {
        double w = Env.Now; _run = run; _points = points; _side = side; _chara = chara; _plate = plate; _back = back; _newBest = newBest;
        _total = run.Total; int mark = run.Mark(points); _rank = mark == 0 ? 0 : (mark + 2) / 3; _ring = mark == 0 ? 0 : (mark - 1) % 3; _gauge = (int)(points / 100);
        _chara.NeedDan(_rank > 0); _chara.NeedResult();
        var c = run.Course; _songs = c.Songs.Select(s => { try { var i = SongLibrary.LoadSong(s.Tja); return (i.Title, s.Course, i.Levels[s.Course]); } catch { return ("", s.Course, 0); } }).ToArray();
        if (_rank > 0 && c.Plate < Names.Length) _word = (Names[c.Plate] + "合格").Select(x => Glyphs.IndexOf(x)).ToArray();       // 創作と外伝は字がないので、合格の画面は出さない (仮)
        _soul = EnsoAssets.GaugeOnly(ctx.Gd); _a = new DanResultArt(ctx.Gd, c.Plate, _rank, _ring,
            _word.Length == 0 ? null : _ring switch { 0 => "bg_w", 1 => "bg_g", _ => "bg_r" }, _rank == 2 ? "text_gold" : "text_silver", _word);       // 背景は輪の色、字は合格の色 (虹と金のほかは仮)
        _hasShoudan = _word.Length > 0 && _a["shoudan/" + (_ring switch { 0 => "bg_w", 1 => "bg_g", _ => "bg_r" })] != null;
        _congrats = _hasShoudan && newBest && c.Plate == Tatsujin && _a["congrats/text_02/0"] != null;
        if (_hasShoudan && newBest && CharaFolder.Costume(c.Plate) is { } dress) { _costume = new CharaAnim(ctx.Gd, dress); _soft = Soft(ctx.Gd); if (Log) Console.WriteLine($"[danresult] 着がえ {_costume.Count} コマ"); }
        Schedule();
        _bgm = LoopBgm.Prepare("dan_result"); _coin = new CoinPrompt(ctx, creditOnly: true); _coin.PrepareCreditOnly(Credits.Coins);
        _ending = new Ending(ctx); if (!_ending.Ready) { _ending.Dispose(); _ending = null; }
        Load("announce", "clear_upper", "clear_normal", "failure", "shoudan", "shoudan_costume", "Gauge_count_up", "count_stop", "TamahiiGauge_Full"); _dong = Sound(Path.Combine("Taiko", "0", "dong.ogg"));
        if (Log) Console.WriteLine($"[danresult] 用意 {(Env.Now - w) * 1000:0}ms 判定 {_rank} 輪 {_ring}");
    }

    private void Schedule()
    {
        _gaugeEnd = GaugeAt + _points / 200 / CellsPerSec; double at = _gaugeEnd + RowWait + 0.04, last = _gaugeEnd;
        foreach (var c in _run.Course.Conditions.Take(3))
        {
            int n = c.PerSong ? Math.Min(3, _songs.Length) : 1; var r = new Row { C = c, At = at, Fill = at + RowFade, Number = new int[n], Rank = new int[n], Part = new float[n], Reveal = new double[n] }; double fill = 0;
            for (int i = 0; i < n; i++)
            {
                var b = c.Of(i); int v = _run.Value(c, i); bool played = !c.PerSong || i <= _run.Index; r.Rank[i] = played ? DanRun.Rank(c, b, v) : 0;
                r.Number[i] = c.Less ? played ? Math.Max(0, b.Red - v) : 0 : v;
                r.Part[i] = r.Rank[i] == 2 && c.Less ? 1 : b.Red <= 0 ? 1 : Math.Clamp((float)r.Number[i] / b.Red, 0, 1);
                if (!c.Less) fill = Math.Max(fill, FillSec * r.Part[i]);        // 「未満」は、はじめからたまっている
            }
            for (int i = 0; i < n; i++) r.Reveal[i] = r.Fill + fill + SongStep * i;
            last = r.Reveal[^1]; at = last + RowWait; _rows.Add(r);
        }
        _stampPlan = last + StampWait;
    }
    private double _stampPlan;

    // ---- 音 ----
    private readonly Dictionary<string, float[]?> _snd = new(); private readonly float[]? _dong; private readonly HashSet<string> _said = new(); private object? _count;
    private static float[]? Sound(string f) { var p = Path.Combine(Env.Default, "sounds", f); try { return Skin.Exists(p) ? Sfx.Load(p) : null; } catch (Exception e) { Console.WriteLine($"[danresult] {f} を読めませんでした ({e.Message})"); return null; } }
    private void Load(params string[] names) { System.Threading.Tasks.Parallel.ForEach(names, n => { var s = Sound(Path.Combine("dan", n + ".wav")) ?? Sound(Path.Combine("dan", n + ".ogg")); lock (_snd) _snd[n] = s; }); }
    /// <summary>key ごとに 1 回だけ鳴らす。</summary>
    private void Say(string name, string key, double t)
    {
        if (!_said.Add(key)) return; var s = _snd.GetValueOrDefault(name); if (Log) Console.WriteLine($"[danresult] 音 {name} {(s == null ? "なし" : "鳴る")} {t:0.000}");
        if (s == null) return; if (name == "Gauge_count_up") _count = Sfx.PlayStoppable(s); else Sfx.Play(s);
    }

    // ---- 進める ----
    private static readonly List<double> DevKeys = (Environment.GetEnvironmentVariable("MT_RESULTKEYS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(double.Parse).ToList();       // 開発用: この秒にドン
    private bool Hit(GameContext ctx, double t)
    {
        if (DevKeys.Count > 0 && t >= DevKeys[0]) { DevKeys.RemoveAt(0); return true; }
        return Don.Where((k, n) => n / 2 == _side).Any(p => ctx.Input.Pressed(p));
    }

    public void Update(GameContext ctx)
    {
        double now = Env.Now; if (_t0 < 0) _t0 = now; double t = now - _t0;
        _chara.Pump(); if (_costume is { Loaded: false } && (_shou >= 0 || _chara.Get("entry_ss_loop") != null)) _costume.Pump(); if (ctx.Input.Pressed(Keys.Insert)) Credits.Insert(); _coin.PrepareCreditOnly(Credits.Coins);
        if (!_bgmOn && t >= BgmAt) { _bgmOn = true; _bgm?.Start(); Say("announce", "announce", t); }
        if (_leave >= 0) { Leave(ctx, now); return; }
        bool hit = Hit(ctx, t);
        if (_p2 < 0)
        {
            if (hit && t >= Page1Ready || t >= Page1Auto) { if (hit) Sfx.Play(_dong); _p2 = t; if (Log) Console.WriteLine($"[danresult] 2 枚め {t:0.000}"); }
            return;
        }
        double u = t - _p2;
        if (_stamp < 0)
        {
            if (u >= GaugeAt && u < _gaugeEnd) Say("Gauge_count_up", "count", t); else if (u >= _gaugeEnd) StopCount();
            if (u >= _gaugeEnd && _points >= 10000) Say("TamahiiGauge_Full", "full", t);
            for (int i = 0; i < _rows.Count; i++) for (int k = 0; k < _rows[i].Reveal.Length; k++) if (u >= _rows[i].Reveal[k]) Say("count_stop", _skipped ? "skip" : $"stop{i}.{k}", t);
            if (hit && !_skipped && u >= GaugeAt && u < _stampPlan - StampWait) Skip(u);         // ドンで、結果まで飛ばす
            if (u >= _stampPlan) { _stamp = _p2 + _stampPlan; if (Log) Console.WriteLine($"[danresult] {(_rank > 0 ? "合格" : "不合格")} {t:0.000}"); }
            return;
        }
        double s = t - _stamp; if (s >= ReactAt) Say(_rank switch { 0 => "failure", 1 => "clear_normal", _ => "clear_upper" }, "verdict", t);
        if (_shou < 0)
        {
            bool go = hit && s >= LeaveOk + ReactAt; if (!go && s < (_hasShoudan ? StampToShoudan : FailAuto)) return;
            if (go) Sfx.Play(_dong);
            if (_hasShoudan) { _shou = t; if (Log) Console.WriteLine($"[danresult] 合格の画面 {t:0.000}"); } else StartLeave(now, t);
            return;
        }
        double h = t - _shou; if (_costume is { Loaded: true } ? h >= DressAt + DressVoice : _newBest && h >= ShoudanVoice) Say(_costume != null ? "shoudan_costume" : "shoudan", "shoudan", t);
        if (hit && h >= SweepAt + 0.5 || h >= (_congrats ? CongratsAuto : ShoudanAuto)) { if (hit) Sfx.Play(_dong); StartLeave(now, t); }
    }
    private void StopCount() { if (_count != null) { Sfx.Stop(_count); _count = null; } }

    private bool _skipped;
    private void Skip(double u)
    {
        _skipped = true; Sfx.Play(_dong); _gaugeEnd = Math.Min(_gaugeEnd, u);
        foreach (var r in _rows) { r.At = Math.Min(r.At, u - RowFade); r.Fill = Math.Min(r.Fill, u - 10); for (int i = 0; i < r.Reveal.Length; i++) r.Reveal[i] = Math.Min(r.Reveal[i], u); }
        _stampPlan = u + SkipStamp;
    }

    private void StartLeave(double now, double t) { _leave = now; if (Log) Console.WriteLine($"[danresult] おしまいへ {t:0.000}"); }
    private void Leave(GameContext ctx, double now)
    {
        if (_bgm != null) _bgm.Volume = (float)(1 - (now - _leave) / FadeOutSec);
        if (_ended) return;
        if (_ending != null) { _ended = true; _ending.Start(ctx); } else if (now - _leave >= FadeOutSec) { _ended = true; ctx.Scenes.Change(new TitleScreen(ctx)); }
    }

    // ---- 描く ----
    private static float Step(float[] a, double t, double perSec) { double f = t * perSec; if (f <= 0) return a[0]; int i = (int)f; return i + 1 >= a.Length ? a[^1] : MathHelper.Lerp(a[i], a[i + 1], (float)(f - i)); }
    private static float Ramp(double t, double sec) => (float)Math.Clamp(t / sec, 0, 1);

    private const float BoardX = 340, BoardY = 93, RowX = 381, RowPitch = 276, Board2X = 320, Board2Y = 68, EmblemX = 64, EmblemY = 56;
    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; double t = _t0 < 0 ? 0 : Env.Now - _t0, u = _p2 < 0 ? -1 : t - _p2, s = _stamp < 0 ? -1 : t - _stamp, h = _shou < 0 ? -1 : t - _shou;
        if (h < CrossSec)
        {
            Gfx.Begin(sb); _a.Draw(sb, "background/background", 0, 0);
            float x2 = u < 0 ? 9999 : Step(Slide, u, 60);
            if (x2 != 0) _a.Draw(sb, "background/result_board_0", BoardX, BoardY);
            sb.End();
            if (x2 != 0) for (int i = 0; i < 3 && i < _songs.Length; i++)
                {
                    double q = t - StripAt - StripStep * i; if (q < 0) continue;
                    Gfx.BeginClip(sb, new Rectangle(386, 0, 1428, Gfx.H)); DrawSong(ctx, i, RowX + Step(StripX, q, 40), 149 + RowPitch * i); sb.End();
                }
            Gfx.Begin(sb);
            if (u >= 0) DrawPage2(ctx, x2, u, t);
            if (t >= PlateAt) _a.Draw(sb, $"@info/plate/{_run.Course.Plate}", EmblemX, EmblemY + Step(PlateDrop, t - PlateAt, 40));
            DrawChara(sb, t, s, 0); _plate.Draw(sb, new Vector2(53, 933));
            if (s >= 0) { if (_rank > 0) DrawMedal(sb, s); else DrawFail(sb, s); }
            Gfx.FillBlack(sb, 1 - Ramp(t, FadeIn));
            sb.End();
        }
        if (h >= 0) DrawShoudan(ctx, h, t);
        if (_leave >= 0 && _ending == null) { Gfx.Begin(sb); Gfx.FillBlack(sb, Ramp(Env.Now - _leave, FadeOutSec)); sb.End(); }
        _coin.Draw(ctx);
    }

    /// <summary>right = いちばん右の数字の画像の左。</summary>
    private void Number(SpriteBatch sb, string dir, int v, float right, float y, float step, Color c) { var s = v.ToString(); for (int i = 0; i < s.Length; i++) if (_a[$"{dir}/{s[i]}"] is { } d) sb.Draw(d, new Vector2(right - (s.Length - 1 - i) * step, y), c); }

    private void DrawSong(GameContext ctx, int i, float x, float y)
    {
        var sb = ctx.Sb; var (title, course, level) = _songs[i]; var st = _run.Of(i); bool played = i <= _run.Index;
        _a.Draw(sb, "background/strip", x, y); _a.Draw(sb, $"result_info/song_num/{i}", x + 43, y + 42);
        if (_a[$"@select/board/diff/{course}"] is { } d) sb.Draw(d, new Vector2(x + 185 - d.Width / 2, y + 45), Color.White);
        _a.Draw(sb, "@select/board/difficulty_star", x + 146, y + 90);
        var f = ctx.Fonts.Get(FontRole.Main, 29); var m = f.MeasureString(level.ToString()); f.DrawText(sb, level.ToString(), new Vector2(x + 200 - m.X / 2, y + 108 - m.Y / 2), Color.Black);
        if (!played && _run.Course.Songs[i].Hidden) title = "？？？"; float size = 38, w = TextDraw.MeasureSpaced(ctx.Fonts.Get(FontRole.Main, 38), title, FontRole.Main).X; if (w > 1120) size = (int)(size * 1120 / w);
        DanBoard.Text(ctx, size, title, x + 251, y + 86, 0, Color.White, Color.Black, 4 * size / 38);
        string[] kind = { "good", "ok", "bad", "drumroll" }; int[] v = { st.Good, st.Ok, st.Bad, st.Roll };
        for (int k = 0; k < 4; k++) { _a.Draw(sb, $"result_info/{kind[k]}", x + 135 + 317 * k, y + 154); if (played) Number(sb, "result_info/counter", v[k], x + 408 + 317 * k, y + 162, 28, Color.White); }
        if (played) return;          // とちゅうで落ちて、演奏しなかった曲: 数はなしで、行の全体を半分の暗さにして、右上に「未到達」
        sb.Draw(Gfx.Pixel, new Rectangle((int)x + 5, (int)y, 1434, 255), Color.Black * 0.5f);
        if (_a["result_info/unreached_ja"] is { } n) sb.Draw(n, new Vector2(x + 1232 - n.Width / 2, y + 86 - n.Height / 2), Color.White);
    }

    // ---- 2 枚め ----
    private static readonly Color HeadEdge = new(96, 72, 56), FailNumber = new(128, 128, 128);
    private void DrawPage2(GameContext ctx, float x2, double u, double t)
    {
        var sb = ctx.Sb; float info = Ramp(u - InfoAt, InfoSec);
        if (_a.Blank is { } b) sb.Draw(b, new Vector2(Board2X + x2, Board2Y), Color.White);
        if (info <= 0) return;
        if (_a["background/result_board_1"] is { } full) sb.Draw(full, new Vector2(Board2X, Board2Y + DanResultArt.BoxTop), new Rectangle(0, DanResultArt.BoxTop, full.Width, DanResultArt.BoxBottom - DanResultArt.BoxTop), Color.White * info);
        DanBoard.Text(ctx, 27, "スコア", 680, 165, 0.5f, Color.White * info, Color.Transparent, 0);       // 縁はない
        string sc = _total.Score.ToString(); float sx = 680 - 36 - (sc.Length - 1) * 22.75f;       // 間がせまいので、黒い縁を全部描いてから、中の白を全部描く (となりの縁で、中が欠けないように)
        if (_a.Score is { } num) for (int pass = 0; pass < 2; pass++) for (int i = 0; i < sc.Length; i++) sb.Draw(num, new Vector2(sx + i * 45.5f + 1, 186), new Rectangle((sc[i] - '0') * 70, pass * 85, 70, 85), Color.White * info);
        int[] l = { _total.Good, _total.Ok, _total.Bad }, r = { _total.Roll, _total.MaxCombo, _total.Good + _total.Ok + _total.Roll };
        for (int i = 0; i < 3; i++) { Number(sb, "result_info/counter", l[i], 1229, 155 + 62 * i, 28, Color.White * info); Number(sb, "result_info/counter", r[i], 1683, 155 + 62 * i, 28, Color.White * info); }
        DrawGauge(ctx, u, info, t);
        for (int i = 0; i < _rows.Count; i++) if (u >= _rows[i].At) DrawRow(ctx, _rows[i], 498 + 154 * i, u, t);
    }

    private const float CellX = 564, CellW = 21, CellY = 421;
    private void DrawGauge(GameContext ctx, double u, float a, double t)
    {
        var sb = ctx.Sb; var w = Color.White * a; int border = Math.Clamp(_run.Course.Gauge.Red / 2, 1, 50), rank = _run.GaugeRank(_points); bool done = u >= _gaugeEnd, full = _points >= 10000;
        _a.Draw(sb, "exam_info/exam_bg", 396, 344, a); _a.Draw(sb, "@info/badge/0", 422, 412, a);
        DanBoard.Text(ctx, 27, "魂ゲージ", 587, 373, 0.5f, w, HeadEdge * (a * a * a), 3);
        _a.Draw(sb, "tamashii/gauge_base_normal", 514, 373, a);        // 合格の線から先は、黄色い土台
        int gx = (int)CellX - 514 + border * (int)CellW; if (border < 50 && _a["tamashii/gauge_base_clear"] is { } cb) sb.Draw(cb, new Vector2(514 + gx, 373), new Rectangle(gx, 0, cb.Width - gx, cb.Height), w);
        void Bar(bool yellow, int from, int to) => DanView.Lamp(sb, _soul, yellow, (int)CellX + from * (int)CellW, (int)CellX + to * (int)CellW, (int)CellY, w);
        int lit = (int)Math.Clamp(done ? _points / 200 : Math.Max(0, (u - GaugeAt) * CellsPerSec), 0, 50);
        bool clear = done && rank > 0; Bar(clear, 0, Math.Min(lit, border)); Bar(true, border, lit);       // 届くと、全部が黄色に
        float rb = done && full ? Ramp(u - _gaugeEnd, 0.3) : 0;
        if (rb > 0 && _a["@gauge/rainbow"] is { } q) sb.Draw(q, new Vector2(CellX - 18, CellY), new Rectangle(0, (int)(t * 12 % 8) * (q.Height / 8), q.Width, q.Height / 8), Color.White * rb);
        if (_a["tamashii/gauge_overlay"] is { } o) sb.Draw(o, new Vector2(CellX - 18, CellY), w);
        float mx = CellX + (border - 1) * CellW; _a.Draw(sb, "@info/gauge_border_cell", mx - 5, 411, a);
        if (rb > 0 && _soul.SoulFlame is { } fl) { int fw = fl.Width / 8; sb.Draw(fl, new Vector2(1586, 275), new Rectangle((int)(t * 15 % 8) * fw, 0, fw, fl.Height), Color.White * rb); }        // 炎と魂の字は、演奏画面のゲージのもの
        if (_soul.SoulText is { } st) { int sh = st.Height / 3; sb.Draw(st, new Vector2(1619, 387), new Rectangle(0, clear ? sh : 0, st.Width, sh), w); }
        DanBoard.Text(ctx, 26.5f, $"{_run.Course.Gauge.Red} 以上", mx + 7.5f, 472, 0.5f, w, Color.Black * (a * a * a), 3);
        if (!done) return;
        float n = Ramp(u - _gaugeEnd, RevealSec); string kind = full ? "max" : rank > 0 ? "clear" : "noclear", s = _gauge.ToString();
        for (int i = 0; i < s.Length; i++) _a.Draw(sb, $"tamashii/num_{kind}/{s[i]}", 765 + 36 * i, 354, n); _a.Draw(sb, "tamashii/pct_" + kind, 772 + 36 * s.Length, 354, n);
    }

    private static readonly Color BarLow = new(251, 124, 77);
    private void DrawRow(GameContext ctx, Row r, float y, double u, double t)
    {
        var sb = ctx.Sb; float a = Ramp(u - r.At, RowFade); var w = Color.White * a; bool per = r.C.PerSong;
        _a.Draw(sb, "exam_info/exam_bg", 396, y, a); DanBoard.Text(ctx, 27, r.C.Name, 587, y + 29, 0.5f, w, HeadEdge * (a * a * a), 3);
        string word = r.C.Less ? "未満" : "以上";
        if (!per) { _a.Draw(sb, "@info/badge/0", 422, y + 68, a); DanBoard.Text(ctx, 35.5f, $"{r.C.Of(0).Red} {word}", 766, y + 99, 1, w, Color.Black * (a * a * a), 4); }
        for (int i = 0; i < r.Number.Length; i++)
        {
            float x = per ? 514 + 465 * i : 783, fx = x + (per ? 10 : 18), fy = per ? y + 79 : y + 43; int fw = per ? 324 : 972; string p = per ? "exam_info/exam_sub_" : "exam_info/exam_";
            if (per) _a.Draw(sb, $"@info/badge/{i + 1}", 422 + 465 * i, y + 68, a);
            _a.Draw(sb, per ? p + "bg" : "@info/exam_frame_back_all", x, per ? y + 68 : y + 22, a);
            bool shown = u >= r.Reveal[i]; float full = r.Part[i], part = r.C.Less ? full : full * Ramp(u - r.Fill, Math.Max(1e-3, FillSec * full)), n = shown ? Ramp(u - r.Reveal[i], RevealSec) : 0;
            if (r.Rank[i] == 0 && shown) part = 0;           // 届かなかったら、棒は消えて、数字は灰色
            if (part > 0)
            {
                var c = part >= 1 ? DanView.BarMax : r.C.Less && part <= 0.25f && !per ? BarLow : part >= 0.5f ? DanView.BarGold : DanView.BarRed; int pw = (int)MathF.Round(fw * part);
                sb.Draw(Gfx.Pixel, new Rectangle((int)fx, (int)fy, pw, per ? 42 : 86), c * a);
                if (r.Rank[i] == 2 && n > 0 && _a[p + "rainbow"] is { } rb) { int half = rb.Width / 2; sb.Draw(rb, new Vector2(fx, fy), new Rectangle((int)(half * (1 - t / (4 / 3.0) % 1)), 0, Math.Min(fw, half), rb.Height), Color.White * n); }
            }
            _a.Draw(sb, per ? p + "front" : "@info/exam_frame_front_all", x, per ? y + 68 : y + 22, a);
            if (per) DanBoard.Text(ctx, 26.5f, $"{r.C.Of(i).Red} {word}", 846 + 465 * i, y + 127, 1, w, Color.Black * (a * a * a), 3);
            if (n <= 0) continue;
            float up = per ? -10 * (1 - Ramp(u - r.Reveal[i] - 0.1, 0.07)) : -30 * (1 - Ramp(u - r.Reveal[i] - 0.1, 0.07));       // 少し上に出て、おりる
            string dir = (per ? "exam_info/exam_sub_counter" : "exam_info/value_counter") + (r.Rank[i] == 2 ? "_max" : ""), s = r.Number[i].ToString(); float step = per ? 27 : 52;
            for (int k = 0; k < s.Length; k++) if (_a[$"{dir}/{s[k]}"] is { } d) sb.Draw(d, new Vector2((per ? 522 + 465 * i : 808) + step * k, (per ? y + 68 : y + 26) + up), (r.Rank[i] == 0 ? FailNumber : Color.White) * n);
        }
    }

    // ---- 合格・不合格の字 ----
    // 初段の録画 (虹・金) を 1 コマずつ測ったもの。白い「合格」が縮んで着く → 光のすじと一緒に、全体が白く光る → 色がもどる。そのあとは、筆の光ときらきらを、98 コマごとにくり返す。赤と銀と金も、同じ動き (仮)
    private static readonly Vector2 MedalAt = new(199, 560), DiscAt = new(4, 373), TextAt = new(28, 413), RayAt = new(204, 553), FailAt = new(9, 476);       // MedalAt: 縮むときの真ん中 / DiscAt と TextAt: 着いたときの左上
    private const int Loop = 98; private const double LoopFrom = 47.5;       // s = 0 のときの、くり返しのコマ
    /// <summary>筆の光 (1 コマに 1 枚ずつ) の、字の画像の中での場所。</summary>
    private static readonly Vector2[] ShineAt = { new(12, 46), new(12, 46), new(12, 25), new(12, 25), new(12, 29), new(18, 29), new(34, 37), new(48, 48), new(96, 69), new(165, 100), new(167, 100), new(180, 105), new(225, 107), new(233, 155), new(257, 163), new(277, 194), new(277, 194) };
    /// <summary>きらきら: 真ん中の場所・いちばん大きいコマ・そのときの高さ。</summary>
    private static readonly (int X, int Y, float Peak, int H)[] Sparks = { (285, 655, 3.5f, 50), (100, 613, 20, 38), (334, 548, 30, 65), (201, 661, 34, 31), (149, 435, 42.5f, 62), (341, 616, 46, 96), (179, 550, 54, 77), (97, 443, 69.5f, 77), (275, 449, 78, 86), (185, 620, 82, 70), (59, 568, 90, 86), (363, 534, 94, 87) };
    private void DrawMedal(SpriteBatch sb, double s)
    {
        double f = s * 60; float k = 1 + 14 * (float)Math.Max(0, 10 / 60.0 - s), a = Ramp(s + 1 / 60.0, 9 / 60.0); string text = _rank == 2 ? "text_gold" : "text_red";
        void Put(string name, Vector2 at, float alpha) { if (alpha > 0 && _a["mark/" + name] is { } m) sb.Draw(m, MedalAt + (at - MedalAt) * k, null, Color.White * alpha, 0, Vector2.Zero, k, SpriteEffects.None, 0); }
        float light = f < 11 ? 0 : f < 13 ? 0.5f : 1 - Ramp(f - 26, 22), ray = f < 11 ? 0 : (float)Math.Min(4, Math.Pow(Math.Max(0, 55.7 - f) / 21.1, 2)), copy = f < 11 ? 0 : 0.7f * (1 - Ramp(f - 22, 36));
        if (copy > 0)
        {
            sb.End(); Gfx.Begin(sb, additive: true);
            if (_a[$"mark/ray_{_ring}"] is { } r) for (float m = ray; m > 0; m--) sb.Draw(r, RayAt, null, Color.White * Math.Min(1, m), 0, new Vector2(r.Width, r.Height) / 2, f < 13 ? 0.7f : 1, SpriteEffects.None, 0);       // 1 より明るいので、重ねて足す
            k = 1.05f + 0.13f * Ramp(f - 12, 3); Put($"disc_{_ring}", DiscAt, copy); Put(text, TextAt, copy); k = 1;       // 丸と字の写しが、広がって消える
            sb.End(); Gfx.Begin(sb);
        }
        Put($"disc_{_ring}", DiscAt, a);
        Put("disc_white", DiscAt, light); Put($"glow_{_ring}", DiscAt - new Vector2(20, 0), light);
        Put(f < 13 ? "text_white" : text, TextAt, a); Put(text + "_glow", TextAt - new Vector2(12, 4), light);
        if (copy > 0 && _rank == 2) { sb.End(); Gfx.Begin(sb, additive: true); Put($"disc_{_ring}", DiscAt, copy / 2); Put(text, TextAt, copy / 2); Put(text + "_glow", TextAt - new Vector2(12, 4), copy / 2); sb.End(); Gfx.Begin(sb); }       // 赤い字の光は白いので、足すと字がつぶれる
        if (f < 13) return; double p = (f + LoopFrom) % Loop;
        int i = (int)((p + 2) % Loop); if (i < ShineAt.Length && _a[$"mark/shine/{i}"] is { } sh) sb.Draw(sh, TextAt + ShineAt[i], Color.White);
        if (_a["mark/star"] is { } star) foreach (var q in Sparks)
            {
                double d = p - q.Peak; if (d > Loop / 2) d -= Loop; else if (d < -Loop / 2) d += Loop; if (Math.Abs(d) >= 9) continue;       // 18 コマで、大きくなって消える
                sb.Draw(star, new Vector2(q.X, q.Y), null, Color.White, 0, new Vector2(star.Width, star.Height) / 2, q.H / 98f * (float)Math.Cos(d / 9 * Math.PI / 2), SpriteEffects.None, 0);
            }
    }

    private static float Rnd(int a, int b) { uint h = (uint)(a * 73856093 ^ b * 19349663); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return (h & 0xffff) / 65536f; }
    /// <summary>きらきら: every 秒に 1 つ、life 秒で、大きくなって消える (場所は、くじ)。</summary>
    private void Stars(SpriteBatch sb, double s, double every, double life, Rectangle area, float size, int seed)
    {
        if (_a["shoudan/star"] is not { } t) return; int n = (int)(s / every);
        for (int i = Math.Max(0, n - (int)(life / every) - 1); i <= n; i++)
        {
            float p = (float)((s - i * every) / life); if (p is <= 0 or >= 1) continue; float v = MathF.Sin(p * MathF.PI);
            sb.Draw(t, new Vector2(area.X + area.Width * Rnd(i, seed), area.Y + area.Height * Rnd(i, seed + 1)), null, Color.White * v, 0, new Vector2(t.Width, t.Height) / 2, size * (0.5f + 0.5f * Rnd(i, seed + 2)) * v, SpriteEffects.None, 0);
        }
    }

    // 不合格: 名人の録画 (2022) を 1 コマずつ測ったもの。1 字ずつ、10 コマおくれで、うすく上から降りてきて、10 コマで濃くなる。少し行きすぎて、ゆっくり戻る
    private static readonly Vector2[] FailPos = { new(-3, -3), new(106, 77), new(224, 59) };
    private static readonly float[][] FailDrop =
    {
        new float[] { -250, -222, -195, -168, -144, -120, -100, -81, -63, -47, -33, -21, -10, -1, 7, 12, 17, 19, 20, 18, 16, 14, 13, 11, 10, 8, 7, 6, 5, 4, 3, 2, 2, 1, 1, 0 },
        new float[] { -196, -179, -161, -143, -126, -108, -92, -78, -64, -51, -39, -29, -20, -12, -5, 0, 5, 8, 9, 10, 9, 8, 7, 6, 6, 5, 4, 4, 3, 3, 2, 2, 1, 1, 1, 0 },
        new float[] { -126, -115, -104, -94, -84, -73, -63, -53, -44, -35, -28, -21, -15, -9, -5, -1, 1, 3, 5, 5, 4, 4, 4, 3, 3, 2, 2, 2, 1, 1, 1, 1, 1, 0 },
    };
    private void DrawFail(SpriteBatch sb, double s)
    {
        foreach (var part in new[] { "edge", "white", "black", "fill" })       // 縁がつながって見えるように、3 字の同じ部品を、まとめて重ねる
            for (int i = 0; i < 3; i++)
            {
                double f = s * 60 - 10 * i; if (f < 0 || _a[$"mark/fail/{i}_{part}"] is not { } t) continue;
                sb.Draw(t, FailAt + FailPos[i] + new Vector2(0, Step(FailDrop[i], f, 1)), Color.White * Ramp(f + 1, 10));
            }
    }

    // ---- キャラ ----
    private const float CharaScale = 0.778f; private static readonly Vector2 CharaPos = new(-55, 532);       // 段位をえらぶ画面と同じ場所・同じ動き
    private void DrawChara(SpriteBatch sb, double t, double s, float dy, float dx = 0)
    {
        CharaAnim? a = null; double sec = 0; bool loop = true;
        if (s >= ReactAt)
        {
            sec = s - ReactAt;
            if (_rank > 0)       // 1 回まわって、あとは跳びつづける。1 回転は dan_gold (なければ 10combo_full)
            {
                var flip = _chara.Get("dan_gold") ?? _chara.Get("10combo_full");
                if (flip != null && sec < flip.Duration) { a = flip; loop = false; } else if (_chara.Get("entry_ss_loop") is { } jump) { a = jump; sec -= flip?.Duration ?? 0; }
            }
            else if (_chara.Get("result/failure_in") is { } fall && sec < fall.Duration) { a = fall; loop = false; }
            else if (_chara.Get("result/failure_loop") is { } down) { a = down; sec -= _chara.Get("result/failure_in")?.Duration ?? 0; }
        }
        if (a == null) { a = Idle; sec = t; loop = true; }
        a?.Draw(sb, CharaPos + new Vector2(dx, dy), sec, loop, 1, CharaScale);
    }

    // ---- 合格の画面 ----
    private static readonly int[] RayOrder = { 2, 0, 1 }; private const double RaySec = 1.9; private const float RayLight = 0.22f;
    private void DrawShoudan(GameContext ctx, double h, double t)
    {
        var sb = ctx.Sb; float a = Ramp(h, CrossSec); string bg = _ring switch { 0 => "bg_w", 1 => "bg_g", _ => "bg_r" }, ray = _ring == 1 ? "g" : "w";
        Gfx.Begin(sb); _a.Draw(sb, "shoudan/" + bg, 0, 0, a);
        sb.End(); Gfx.Begin(sb, additive: true);
        for (int i = 0; i < 3; i++) _a.Draw(sb, $"shoudan/ray/{ray}{RayOrder[i]}", 0, 0, a * RayLight * (float)Math.Pow(Math.Max(0, Math.Cos(2 * Math.PI * ((h - 4.35) / RaySec - i / 3.0))), 0.7));       // 光は、3 枚が順に、うすく光る
        if (h >= ConfettiAt) Confetti(sb, h - ConfettiAt);
        sb.End(); Gfx.Begin(sb);
        // キャラは下から跳んできて、真ん中に着く
        double q = h - 19 / 60.0, y = q < 0 ? -80 + 7150 * q * q : h < 0.4625 ? -80 + 3780 * q * q : 0;
        if (Dressed(h)) _costume!.Draw(sb, CenterPos, t, true, 1, CharaScale); else DrawCharaCenter(sb, t, (float)y);
        if (Ramp(h - 0.36, 0.12) is > 0 and var pa) DrawPlateFade(sb, pa);
        if (_costume is { Loaded: true } && h >= DressAt && h < DressAt + DressEnd) DressLight(sb, h - DressAt);
        float left = _congrats ? 1 - Ramp(h - WordOut, WordOutSec) : 1; if (left > 0) { Word(sb, 0, 2, h - Word1, h, left); Word(sb, 2, 2, h - Word2, h, left); }
        if (_congrats && h >= CongratsAt) { _a.Draw(sb, "congrats/text_bg", 0, 198, Ramp(h - CongratsAt, CongratsSec)); _a.Draw(sb, "congrats/text_02/0", 288, 246, Ramp(h - CongratsAt - 0.1, CongratsSec)); }
        if (h > SweepAt) Stars(sb, h - SweepAt, 0.35, 0.6, new Rectangle(250, 80, 1420, 700), 0.4f, 31);
        sb.End();
    }
    private CharaAnim? Idle => _chara.Get("songselect/select_loop") ?? _chara.Get("normal");
    private static readonly Vector2 CenterPos = CharaPos + new Vector2(740, -11);
    private void DrawCharaCenter(SpriteBatch sb, double t, float dy) => Idle?.Draw(sb, CenterPos + new Vector2(0, dy), t, true, 1, CharaScale);

    // 着がえの光: 白い柱が左から右へ順に立って、金色の光がキャラをかくしているあいだに、姿が入れかわる (時刻は録画、形は似せた仮)
    private static readonly (float X, float W, double In, double Out)[] Beams = { (840, 120, 0, 0.40), (760, 110, 0.18, 0.46), (930, 90, 0.24, 0.52), (1000, 90, 0.30, 0.58), (1080, 110, 0.42, 0.72) };
    private void DressLight(SpriteBatch sb, double p)
    {
        if (_soft == null) return; var full = new Rectangle(0, 0, _soft.Width, _soft.Height);
        void Oval(float x, float y, float w, float h, Color c) => sb.Draw(_soft, new Rectangle((int)(x - w / 2), (int)(y - h / 2), (int)w, (int)h), full, c);
        float veil = Ramp(p - 0.16, 0.19) * (1 - Ramp(p - 0.51, 0.2)), core = Ramp(p - 0.28, 0.07) * (1 - Ramp(p - 0.53, 0.1));
        for (int i = 0; i < 2; i++) Oval(960, 800, 900, 760, Color.White * veil);
        for (int i = 0; i < 2; i++) Oval(960, 800, 520, 440, new Color(255, 205, 70) * core);
        for (int i = 0; i < 3; i++) Oval(960, 800, 400, 330, Color.White * core);
        foreach (var b in Beams)
        {
            float a = Ramp(p - b.In, 0.06) * (1 - Ramp(p - b.Out, 0.1)); if (a <= 0) continue; int top = (int)MathHelper.Lerp(1000, 430, Ramp(p - b.In, 0.14)), cx = _soft.Width / 2, cy = _soft.Height / 2;
            sb.Draw(_soft, new Rectangle((int)b.X, top, (int)b.W, 160), new Rectangle(cx, 0, 1, cy), Color.White * a); sb.Draw(_soft, new Rectangle((int)b.X, top + 160, (int)b.W, 1080 - top - 160), new Rectangle(cx, cy, 1, 1), Color.White * a);       // 上の端は、ぼかす
        }
    }
    private static Texture2D Soft(GraphicsDevice gd)       // まん中が白く、外へ消えていく丸
    {
        const int n = 128; var c = new Color[n * n];
        for (int i = 0; i < c.Length; i++) { float x = (i % n - n / 2) / (n / 2f), y = (i / n - n / 2) / (n / 2f), a = Math.Clamp((1 - MathF.Sqrt(x * x + y * y)) * 1.8f, 0, 1); c[i] = Color.White * (a * a * (3 - 2 * a)); }
        var t = new Texture2D(gd, n, n); t.SetData(c); return t;
    }
    private void DrawPlateFade(SpriteBatch sb, float a)
    {
        if (a >= 1) { _plate.Draw(sb, new Vector2(791, 923)); return; }
        sb.End(); var m = new BlendState { ColorSourceBlend = Blend.BlendFactor, AlphaSourceBlend = Blend.BlendFactor, ColorDestinationBlend = Blend.InverseSourceAlpha, AlphaDestinationBlend = Blend.InverseSourceAlpha, BlendFactor = Color.White * a };
        using (m) { sb.Begin(SpriteSortMode.Deferred, m); _plate.Draw(sb, new Vector2(791, 923)); sb.End(); }
        Gfx.Begin(sb);
    }

    private const float WordX = 297, WordY = 242, WordW = 331.5f;
    private void Word(SpriteBatch sb, int from, int count, double p, double h, float alpha = 1)
    {
        if (p < 0) return; string dir = _rank == 2 ? "text_gold" : "text_silver"; float k = 1.25f - 0.25f * Ramp(p, WordSec); var c = new Vector2(WordX + WordW * (from + count / 2f), WordY + 180);
        void All(float scale, Color col, bool own) { for (int i = from; i < from + count; i++) if (_a[$"shoudan/{dir}/{_word[i]}"] is { } g) { var at = new Vector2(WordX + WordW * (i + 0.5f), WordY + 180); sb.Draw(g, own ? at : c + (at - c) * scale, null, col, 0, new Vector2(168, 180), scale, SpriteEffects.None, 0); } }
        All(k, Color.White * alpha, false);
        float glow = p >= WordSec ? 1 - Ramp(p - WordSec, WordGlow) : 0, sweep = h >= SweepAt ? 1 - Ramp(h - SweepAt, 0.35) : 0, add = Math.Max(glow, sweep); if (add <= 0) return;
        sb.End(); Gfx.Begin(sb, additive: true); All(1, Color.White * add, true); if (sweep > 0) { All(1, Color.White * (0.5f * sweep), true); All(1 + 0.18f * (1 - sweep), Color.White * (0.35f * sweep), true); }       // 光って、写しが広がって消える
        sb.End(); Gfx.Begin(sb);
    }

    private void Confetti(SpriteBatch sb, double s)          // 紙ふぶき (数と速さは、録画に似せた仮)
    {
        if (_a["shoudan/piece"] is not { } p) return; float a = Ramp(s, 0.25);
        for (int i = 0; i < 130; i++)
        {
            float v = 150 + 170 * Rnd(i, 1), y = (float)((1200 * Rnd(i, 2) + s * v) % 1200) - 60;
            float x = (1980 * Rnd(i, 3) + (float)s * 22) % 1980 - 30 + 12 * MathF.Sin((float)s * (1 + Rnd(i, 4)) + i), turn = MathF.Cos((float)s * (3 + 4 * Rnd(i, 5)) + i);
            sb.Draw(p, new Vector2(x, y), null, new Color(255, 255, 235) * a, i + (float)s * (Rnd(i, 6) - 0.5f) * 3, new Vector2(44, 36), new Vector2(0.45f + 0.25f * Rnd(i, 8), (0.45f + 0.25f * Rnd(i, 8)) * (0.35f + 0.65f * Math.Abs(turn))), SpriteEffects.None, 0);
        }
    }

    public void Dispose()
    {
        StopCount(); _a.Dispose(); _costume?.Dispose(); _soft?.Dispose(); _soul.Dispose(); _bgm?.Dispose(); _coin.Dispose(); _plate.Dispose(); _chara.Dispose(); _back.Dispose(); if (!_ended) _ending?.Dispose();
    }
}
