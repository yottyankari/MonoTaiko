using System;
using System.Collections.Generic;
using System.IO;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// 特訓モードの演奏。1 人で、2 つの太鼓を使う: 演奏中は、反対側の太鼓をたたくと一時停止。
/// 止まっている間は、左の太鼓 = フチで 1 小節ずつ早戻し・早送り (一度通った所まで)、面で再生。右の太鼓 = フチで曲のテンポ (0.5 〜 1.0 倍)、面でメニュー。
/// フチを連打すると、その向きの、次のジャンプポイントまで飛ぶ。1.0 倍以外では、曲の音は流れない。記録は残さず、曲数も進まない。
/// 画像は 04.ensogame/training (なければ、その部品は描かない)。場所は、参考の映像 (1280x720) から測って 1.5 倍した。
/// </summary>
public sealed class TrainingScene : IScene
{
    private enum Mode { Play, Paused, Menu, Auto, Jump }
    private const double CurtainSec = 50 / 60.0, LeadSec = 1.0, StartWait = 0.1;       // 幕が開ききるまで / 幕が開いてから (仮) / 「再生」をたたいてから動きだすまで (仮)
    private const double ScrollSec = 0.2, EndSec = 1.0;                                // 小節を移るときに流れる時間 / 譜面が終わってから、自動で止まるまで (仮)
    private const int LeadMeasures = 2, JumpMax = 5, RollCount = 5; private const double RollGap = 0.2;       // 再生は、えらんだ小節の 2 小節前から / ジャンプポイントの数 / 連打とみなす打数と間かく (間かくは仮)
    private const double OpenSec = 5 / 60.0, FlashHold = 0.08, FlashFade = 0.2, PopSec = 0.12, CloudSec = 1.0, CloudFade = 0.3, NoticeSec = 2.0, LeaveSec = 0.25;       // メニューの窓が横に開く時間 (映像から)。ほかは仮
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";
    private static readonly string[] Items = { "ゲーム終了", "ほかの曲を演奏", "最初から演奏", "オート演奏設定", "ジャンプポイント設定", "メニューをとじる" };

    /// <summary>特訓モードで遊ぶ側 (0 / 1)。1 人で、オプションを「する」にしているときだけ。ほかは -1。</summary>
    public static int On(int?[] courses)
    {
        if (courses[0] != null == (courses[1] != null) || PlayerSession.Ai || LanMatch.Current != null) return -1;
        int s = courses[0] != null ? 0 : 1; return Of(s).Training ? s : -1;
    }
    private static PlayOptions Of(int s) => PlayOptions.Dev(s) ?? PlayerSession.Options[s];

    public string DevName => _mode switch { Mode.Play => "train", Mode.Paused => "trainpause", Mode.Menu => "trainmenu", Mode.Auto => "trainauto", _ => "trainjump" };
    public double DevTime => _mode == Mode.Play ? _t : Env.Now - _modeAt;

    private readonly EnsoAssets _assets; private readonly EnsoLane _lane; private readonly Chart _chart; private readonly CharaSet _chara; private readonly NamePlate? _plate; private readonly EnsoSounds _sounds;
    private readonly string? _wave; private readonly int _side; private readonly IScene _back; private readonly Action _onBack; private readonly KeyWatcher _keys;
    private readonly AupAnimation[] _scroll;       // うしろの背景: training/background/番号/Anime.aup2。流れる速さも、その中
    private readonly (float[]? Dong, float[]? Ka) _tone; private readonly Dictionary<string, Texture2D> _tex = new(); private readonly float _vol, _seVol; private readonly List<double> _bars; private readonly double _length;

    private Mode _mode = Mode.Play; private double _modeAt, _t; private volatile bool _muteMine;
    private SongPlayer? _song; private double _from, _anchor = -1; private long _zero = long.MinValue; private bool _started;       // 再生: 譜面の時刻 _from が、時刻 _anchor (機器の _zero 番めのサンプル) に来る
    private int _tempo = 10, _sel; private double _reached, _scrollFrom, _scrollAt = -9;       // _tempo: 10 倍した値 / _reached: 通ったことのある、いちばん先の時刻
    private readonly List<int> _jumps = new(); private double _tempoAt = -9, _noticeAt = -9;
    private int _rollDir, _rollN, _rollStart; private double _rollAt = -9;
    private int _item, _auto; private double _closeAt = -9;
    private readonly double[] _hitAt = { -9, -9, -9, -9, -9, -9, -9, -9 };                       // キーごとの、最後に叩いた時刻 (Pads の順)
    private double _logAt; private double _leaveAt = -1; private int _leave; private bool _left;
    private double Tempo => _tempo / 10.0;

    public TrainingScene(GameContext ctx, string tja, string? wave, int course, int side, IScene back, Action onBack)
    {
        _wave = wave; _side = side; _back = back; _onBack = onBack; OptionIcons.Load(ctx.Gd); _assets = new EnsoAssets(ctx.Gd);
        Chart? c = null; try { c = Chart.Load(tja, course); } catch (Exception e) { Console.WriteLine($"[training] {tja} を読めませんでした ({e.Message})"); }
        _chart = c ?? new Chart(); var opt = Of(side); opt.Apply(_chart); _tone = TaikoTone.Get(opt.Tone);
        foreach (var n in _chart.Notes) if (n.Type == 9) { n.Type = 7; n.Se = SeNotes.Balloon; }       // 仮: くすだまは、風船にする
        _chara = CharaSet.Take(ctx.Gd, PlayerSession.Sides[side]?.Chara ?? 0); CharaSet.DropPrepared();
        _chara.Need(_chart.Notes.Exists(n => n.Type == 7), false, _chart.Gogo.Count > 0);
        if (PlayerSession.Sides[side] is { } info) _plate = new NamePlate(ctx, info, side, two: false);
        _lane = new EnsoLane(_assets, _chart, course, side, 276, _chara, _plate, 0, opt, training: true) { Sound = (_, file) => Sfx.PlayAt(_sounds!.Get(file), 0) };
        _sounds = new EnsoSounds(new[] { side }, _chart.Notes.Count);
        _bars = _chart.Measures.Count > 0 ? _chart.Measures : new List<double> { 0 }; _length = Math.Max(_chart.Length, 0.001); _vol = _chart.SongVol; _seVol = _chart.SeVol;
        string dir = Path.Combine(Env.Default, "graphics", "04.ensogame", "training");
        _scroll = AupLayers.Load(ctx.Gd, Path.Combine(dir, "background"));
        if (Skin.DirExists(dir)) foreach (var f in Skin.GetFiles(dir, "*.png")) _tex[Path.GetFileNameWithoutExtension(f)] = Gfx.LoadTexture(ctx.Gd, f);
        foreach (var g in _chart.Gogo) if (!_gogo.Exists(x => Math.Abs(x - g.Start) < 0.01)) _gogo.Add(g.Start);
        EnsoDev.KeyAt();
        _keys = new KeyWatcher(Pads, k => { int p = Array.IndexOf(Pads, k); if (!_muteMine || p / 4 != _side) Sfx.PlayAt(p % 4 < 2 ? _tone.Dong : _tone.Ka, 0, _seVol); });
        if (Log) Console.WriteLine($"[training] {Path.GetFileName(tja)} コース{course} 小節 {_bars.Count} 長さ {_length:0.00} 分岐 {_chart.Branches.Count}");
    }
    private readonly List<double> _gogo = new();
    private static readonly Pad[] Pads = { Pad.DonL, Pad.DonR, Pad.KaL, Pad.KaR, Pad.DonL2, Pad.DonR2, Pad.KaL2, Pad.KaR2 };

    // ---- 再生と停止 ----
    private void Start(double from, double at, double now)
    {
        _from = from; _t = from; _anchor = at; _zero = long.MinValue; _started = false; SetMode(Mode.Play, now); DropSong();
        if (Log) Console.WriteLine($"[training] 再生 小節 {_sel + 1} 譜面 {from:0.000} から {Tempo:0.0}倍");
    }
    private void DropSong() { _song?.Dispose(); _song = null; Sfx.DropSong(); }
    private void SetMode(Mode m, double now) { _mode = m; _modeAt = now; }

    private void Play(double now)
    {
        double sel = _bars[_sel], bar = _bars.Count > 1 ? _bars[1] - _bars[0] : 2;
        _lane.Restart(sel, now); Start(_sel >= LeadMeasures ? _bars[_sel - LeadMeasures] : _bars[0] - bar * (LeadMeasures - _sel), now + StartWait, now);
    }

    private void Pause(double now)
    {
        DropSong(); _reached = Math.Clamp(Math.Max(_reached, _t), 0, _length); _sel = BarAt(_t); _scrollFrom = _t; _scrollAt = now; _rollN = 0;
        SetMode(Mode.Paused, now); _tempoAt = now; _lane.Freeze(now);
        if (Log) Console.WriteLine($"[training] 停止 {_t:0.000} 小節 {_sel + 1}/{_bars.Count} 良{_lane.Judge.Count[0]} 可{_lane.Judge.Count[1]} 不可{_lane.Judge.Count[2]} 連打{_lane.Long.Total}");
    }
    private int BarAt(double t) { int i = _bars.BinarySearch(t + 0.001); return Math.Clamp(i < 0 ? ~i - 1 : i, 0, _bars.Count - 1); }

    private void Seek(int to, double now)
    {
        to = Math.Clamp(to, 0, BarAt(_reached)); if (to == _sel) return;
        _scrollFrom = View(now); _scrollAt = now; _sel = to; if (Log) Console.WriteLine($"[training] 小節 {_sel + 1}");
    }
    private double View(double now) { double k = Math.Clamp((now - _scrollAt) / ScrollSec, 0, 1); return MathHelper.Lerp((float)_scrollFrom, (float)_bars[_sel], (float)(1 - (1 - k) * (1 - k))); }

    // 早戻し・早送り。はやく 5 回つづけると、その向きの、次のジャンプポイントへ (たたきはじめた小節から数える)
    private void Rim(int dir, double now)
    {
        _rollN = dir == _rollDir && now - _rollAt <= RollGap ? _rollN + 1 : 1; if (_rollN == 1) _rollStart = _sel; _rollDir = dir; _rollAt = now;
        if (_rollN >= RollCount && _mode == Mode.Paused)
        {
            int best = -1; foreach (int j in _jumps) if ((j - _rollStart) * dir > 0 && (best < 0 || (j - best) * dir < 0)) best = j;
            if (best >= 0) { _rollN = 0; Seek(best, now); return; }
        }
        Seek(_sel + dir, now);
    }

    public void Update(GameContext ctx)
    {
        double now = Env.Now, zero = Sfx.StreamZero(); _chara.Pump();
        if (_leaveAt >= 0) { if (now - _leaveAt >= LeaveSec + 0.05 && !_left) Leave(ctx); return; }
        if (_anchor < 0) Start(Math.Min(0, _chart.Offset) - LeadSec, now + CurtainSec, now);
        _muteMine = _mode == Mode.Play && _lane.IsAuto;
        if (_mode == Mode.Play)
        {
            if (!_started && !double.IsNaN(zero))
            {
                _started = true; _zero = (long)Math.Round((_anchor - zero) * AudioUtil.OutRate);
                if (_tempo == 10) { _song = new SongPlayer(_wave, _vol); _song.Start(_zero - (long)Math.Round((_from - _chart.Offset) * AudioUtil.OutRate)); }
            }
            _t = _from + (_started && !double.IsNaN(zero) ? now - zero - _zero / (double)AudioUtil.OutRate : now - _anchor) * Tempo;
            if (_lane.IsAuto && _started) _lane.Auto(_t, now, (at, don) => { if (at >= _t - 0.1) Sfx.PlayAt(don ? _tone.Dong : _tone.Ka, _zero + (long)Math.Round((at - _from) / Tempo * AudioUtil.OutRate), _seVol); });
        }
        if (!ctx.Input.Taken && ctx.Input.Pressed(Keys.Escape)) { if (_mode == Mode.Play) Pause(now); else if (_mode == Mode.Paused) OpenMenu(now); else CloseMenu(now); }       // Esc: 止める → メニュー → とじる (仮)
        while (_keys.TryNext(out var k, out double at))
        {
            int p = Array.IndexOf(Pads, k); bool left = p < 4, don = p % 4 < 2; int dir = p % 4 == 2 ? -1 : 1; _hitAt[p] = now;
            switch (_mode)
            {
                case Mode.Play when p / 4 == _side: if (!_lane.IsAuto) _lane.Press(don, p % 2 == 0, _t - (now - at) * Tempo, now); break;
                case Mode.Play: Pause(now); break;
                case Mode.Paused when left: if (don) Play(now); else Rim(dir, now); break;
                case Mode.Paused: if (don) OpenMenu(now); else SetTempo(_tempo + dir, now); break;
                case Mode.Menu: if (!don) _item = (_item + dir + Items.Length) % Items.Length; else Decide(now); break;
                case Mode.Auto: if (!don) _auto = dir < 0 ? 1 : 0; else { _lane.Options.Auto = _auto == 1; BackToMenu(now); } break;       // 左 = ON、右 = OFF
                case Mode.Jump when left: if (!don) Rim(dir, now); else if (!_jumps.Remove(_sel) && _jumps.Count < JumpMax) _jumps.Add(_sel); break;
                case Mode.Jump: if (don) BackToMenu(now); break;
            }
            if (_leaveAt >= 0) return;
        }
        if (_mode != Mode.Play) return;
        if (Log && now - _logAt > 1) { _logAt = now; Console.WriteLine($"[training] 譜面 {_t:0.000} {Tempo:0.0}倍 曲の音 {(_song?.TakePeak() ?? 0):0.00} 時計との差 {(_t - _from - (now - _anchor) * Tempo) * 1000:0.0}ms 良{_lane.Judge.Count[0]} 可{_lane.Judge.Count[1]} 不可{_lane.Judge.Count[2]}"); }
        _lane.UpdateChara(_t, now); _lane.Miss(_t, now); _reached = Math.Clamp(Math.Max(_reached, _t), 0, _length);
        if (_t >= _length + EndSec) Pause(now);       // 最後まで行ったら、止まる (仮)
    }

    private void SetTempo(int v, double now) { v = Math.Clamp(v, 5, 10); _tempoAt = now; if (v == _tempo) return; if (v != 10) _noticeAt = now; _tempo = v; }
    private void OpenMenu(double now) { _item = Items.Length - 1; SetMode(Mode.Menu, now); }
    private void BackToMenu(double now) { _item = Items.Length - 1; SetMode(Mode.Menu, now - OpenSec); }
    private void CloseMenu(double now) { if (_mode != Mode.Jump) _closeAt = now; SetMode(Mode.Paused, now); _tempoAt = now; }
    private void Decide(double now)
    {
        if (Log) Console.WriteLine($"[training] メニュー {Items[_item]}");
        switch (_item)
        {
            case 0: case 1: _leave = _item; _leaveAt = now; break;
            case 2: _sel = 0; _closeAt = now; _lane.Restart(double.NegativeInfinity, now); Start(Math.Min(0, _chart.Offset) - LeadSec, now + StartWait, now); break;
            case 3: _auto = _lane.Options.Auto ? 1 : 0; SetMode(Mode.Auto, now); break;
            case 4: SetMode(Mode.Jump, now); _rollN = 0; break;
            default: CloseMenu(now); break;
        }
    }
    private void Leave(GameContext ctx)
    {
        _left = true;
        if (_leave == 1) { _onBack(); ctx.Scenes.Change(_back); return; }
        for (int i = 0; i < 2; i++) PlayerSession.Sides[i] = null;       // ゲーム終了: Entry へ
        _back.Dispose(); ctx.Scenes.Change(new EntryScene(ctx));
    }

    // ---- 絵 ----
    private const float DrumY = 669, BarX = 502, BarY = 555, BarW = 1364, BarH = 27; private static readonly float[] DrumX = { 600, 1305 };
    private static readonly Color Orange = new(232, 165, 40), Dot = new(255, 140, 115);
    private void Img(SpriteBatch sb, string n, float x, float y, Color? c = null) { if (_tex.TryGetValue(n, out var t)) sb.Draw(t, new Vector2(x, y), c ?? Color.White); }
    private void ImgC(SpriteBatch sb, string n, float cx, float cy, float scale = 1, float a = 1, SpriteEffects fx = 0) { if (_tex.TryGetValue(n, out var t)) sb.Draw(t, new Vector2(cx, cy), null, Color.White * a, 0, new Vector2(t.Width / 2f, t.Height / 2f), scale, fx, 0); }
    // ax: 0 = x が左の端、0.5 = 真ん中、1 = 右の端
    private static void Text(GameContext ctx, string s, float x, float cy, float ax, float px, Color c, float edge = 4, Color? ec = null, float max = 0)
    {
        var f = ctx.Fonts.Get(FontRole.Main, px); var m = TextDraw.MeasureSpaced(f, s, FontRole.Main);
        if (max > 0 && m.X > max) { f = ctx.Fonts.Get(FontRole.Main, px * max / m.X); m = TextDraw.MeasureSpaced(f, s, FontRole.Main); }
        var b = f.TextBounds(s, Vector2.Zero);       // 高さは、字の見えているところの真ん中に合わせる (フォントが変わっても、ずれないように)
        TextDraw.OutlinedSpaced(ctx.Sb, f, FontRole.Main, s, new Vector2(MathF.Round(x - m.X * ax), MathF.Round(cy - (b.Y + b.Y2) / 2f)), c, ec ?? Color.Black, edge);
    }
    private float Flash(int pad, double now) => (float)Math.Clamp(1 - (now - _hitAt[pad] - FlashHold) / FlashFade, 0, 1);
    private float Pop(int a, int b, double now) { double d = now - Math.Max(_hitAt[a], _hitAt[b]); return d is >= 0 and < PopSec ? 1 + 0.14f * MathF.Sin(MathF.PI * (float)(d / PopSec)) : 1; }       // 叩いた札が、少しふくらむ (大きさは映像から、時間は仮)

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; double now = Env.Now, t = _mode == Mode.Play ? _t : View(now);
        Gfx.Begin(sb);
        sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), new Color(30, 30, 40));
        AupLayers.Draw(_scroll, sb, Vector2.Zero, now, 1);
        _lane.DrawBehind(sb, false, now);
        DrawPanel(ctx, t, now);
        _lane.Draw(ctx, t, now);
        sb.End();
        _lane.DrawFront(ctx, now);
        Gfx.Begin(sb); DrawFront(ctx, now); sb.End();
        DrawMenu(ctx, now);
        if (_leaveAt >= 0) { Gfx.Begin(sb); Gfx.FillBlack(sb, (float)((now - _leaveAt) / LeaveSec)); sb.End(); }
    }

    private void DrawPanel(GameContext ctx, double t, double now)
    {
        var sb = ctx.Sb; Img(sb, "panel", 0, 528);
        int[] n = _lane.Judge.Count; int all = n[0] + n[1] + n[2], ok = all == 0 ? 0 : n[1] * 100 / all, bad = all == 0 ? 0 : n[2] * 100 / all, good = n[0] == 0 ? 0 : 100 - ok - bad;       // 端数は、良に足す (映像の数字から)
        Text(ctx, Tempo.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), 146, 570, 0, 42, Color.White, 3, null, 52); Text(ctx, "倍", 200, 572, 0, 30, Color.White, 3);
        Text(ctx, (BarAt(t) + 1).ToString(), 407, 570, 1, 42, Color.White, 3); Text(ctx, _bars.Count.ToString(), 431, 572, 0, 31, Color.White, 3);
        Text(ctx, (all == 0 ? 0 : (n[0] + n[1]) * 100 / all).ToString(), 430, 683, 1, 72, Orange, 3, null, 112);
        int[] pc = { good, ok, bad };
        for (int i = 0; i < 3; i++) { Text(ctx, n[i].ToString(), 293, 768 + 57 * i, 1, 50, Color.White, 5); Text(ctx, pc[i].ToString(), 415, 768 + 57 * i, 1, 50, Orange, 5); }
        Text(ctx, _lane.Long.Total.ToString(), 293, 967, 1, 50, Color.White, 5);
        // 進み具合: 赤 = いまの所、白 = 通った所
        void Bar(double to, Color a, Color b) { int w = (int)Math.Round(Math.Clamp(to / _length, 0, 1) * BarW); if (w <= 0) return; sb.Draw(Gfx.Pixel, new Rectangle((int)BarX, (int)BarY, w, (int)BarH), a); sb.Draw(Gfx.Pixel, new Rectangle((int)BarX, (int)BarY + 6, w, 8), b); }
        Bar(_reached, new Color(196, 196, 196), new Color(226, 226, 226)); Bar(t, new Color(196, 10, 18), new Color(240, 70, 70));
        foreach (double g in _gogo) Img(sb, "mark_gogo", MathF.Round(BarX + (float)(g / _length) * BarW - 16), 562);
        foreach (int j in _jumps) Img(sb, "mark_jump", MathF.Round(BarX + (float)(_bars[j] / _length) * BarW - 31), BarY);
        DrawDrums(ctx, now);
    }

    private void DrawDrums(GameContext ctx, double now)
    {
        var sb = ctx.Sb; bool menu = _mode is Mode.Menu or Mode.Auto;
        for (int d = 0; d < 2; d++)
        {
            float x = DrumX[d], cx = x + 248; bool mine = _mode == Mode.Play && d == _side; int p = d * 4; Img(sb, "drum", x, DrumY);
            float don = Math.Max(Flash(p, now), Flash(p + 1, now)), kl = Flash(p + 2, now), kr = Flash(p + 3, now);
            if (mine && _lane.IsAuto) don = kl = kr = 0;
            if (don > 0) Img(sb, "drum_don", x, DrumY, Color.White * don);
            if (kl > 0) Img(sb, "drum_ka_l", x, DrumY, Color.White * kl); if (kr > 0) Img(sb, "drum_ka_r", x, DrumY, Color.White * kr);
            if (mine) { Img(sb, "playing", x, DrumY, Color.Lerp(Color.White, Dot, don)); continue; }
            if (menu) { Text(ctx, "決定", cx, 889, 0.5f, 78, Color.White, 6); float a = 0.6f + 0.4f * MathF.Cos((float)(now * Math.PI * 2 / 1.0)); ImgC(sb, "arrow", x + 11, 886, 1, a); ImgC(sb, "arrow", x + 494, 886, 1, a, SpriteEffects.FlipHorizontally); continue; }
            string l = "card_pause_ka", r = "card_pause_ka", c = "card_pause_don";
            if (_mode is Mode.Paused or Mode.Jump) (l, r, c) = d == 0 ? ("card_back", "card_forward", "card_play") : ("card_slow", "card_fast", "card_menu");
            if (d == 1 && _mode == Mode.Paused)
            {
                Img(sb, "tempo_dots", x, DrumY); var q = DotAt[_tempo - 5]; ImgC(sb, "tempo_now", x + q.X, DrumY + q.Y, 1, 0.65f + 0.35f * MathF.Sin((float)(now * Math.PI * 2)));       // 点滅の速さは仮
            }
            if (_mode != Mode.Jump || d == 0) { ImgC(sb, l, x + 9, 765, Pop(p + 2, p + 2, now)); ImgC(sb, r, x + 489, 765, Pop(p + 3, p + 3, now)); }
            float pop = Pop(p, p + 1, now);
            if (_mode == Mode.Jump && d == 0) { ImgC(sb, "card_decide", cx, 886, pop); Text(ctx, _jumps.Contains(_sel) ? "削除" : "決定", cx, 886, 0.5f, 74, Color.Black, 2, Color.White); DrawLeft(ctx, cx); }
            else if (_mode == Mode.Jump) { ImgC(sb, "card_end", cx, 885, pop); Text(ctx, "終了", cx, 828, 0.5f, 32, Color.Black, 0); Text(ctx, "完", cx, 903, 0.5f, 84, Color.Black, 0); }
            else ImgC(sb, c, cx, 885, pop);
        }
    }
    private void DrawLeft(GameContext ctx, float cx)
    {
        var y = new Color(255, 236, 0); Text(ctx, "あと", cx - 76, 675, 0.5f, 34, y); Text(ctx, (JumpMax - _jumps.Count).ToString(), cx, 700, 0.5f, 100, y, 7); Text(ctx, $"/{JumpMax}つ", cx + 68, 747, 0.5f, 40, Color.White);
    }
    // テンポの点 (0.5 〜 1.0 倍。太鼓の絵の左上から)
    private static readonly Vector2[] DotAt = { new(100, 94), new(152, 58), new(212, 37), new(286, 37), new(346, 58), new(396, 94) };

    private void DrawFront(GameContext ctx, double now)
    {
        var sb = ctx.Sb;
        if (_mode == Mode.Play) { if (now - _closeAt >= OpenSec) Title(ctx); return; }
        ImgC(sb, "pause_mark", 1168, 396);
        double at = _bars[_sel]; bool still = now - _scrollAt >= ScrollSec;
        if (still && _jumps.Contains(_sel)) ImgC(sb, "jump_here", 617, 168);
        if (still && _lane.RollAt(at) is >= 0 and var hits) { ImgC(sb, "roll_count", 617, 246); Text(ctx, hits.ToString(), 617, 228, 0.5f, 42, Color.White, 4); }
        if (_mode == Mode.Paused)
        {
            double c = now - _tempoAt; float a = (float)Math.Clamp(1 - (c - CloudSec) / CloudFade, 0, 1);
            if (a > 0) { ImgC(sb, "cloud", 1554, 660, 1, a); Text(ctx, $"{_tempo / 10}.{_tempo % 10}倍", 1554, 660, 0.5f, 48, new Color(111, 202, 189) * a, 3, Color.White * (a * 0.25f)); }
            if (now - _noticeAt < NoticeSec) ImgC(sb, "notice", 1183, 389);
        }
        if (_mode == Mode.Jump) { ImgC(sb, "title_bar", 1195, 174); Text(ctx, "ジャンプポイントを設定", 1195, 172, 0.5f, 72, Color.White, 6, null, 860); }
        Title(ctx);
    }
    private static void Title(GameContext ctx)
    {
        var f = ctx.Fonts.Get(FontRole.Main, 52); float x = 1518, y = 48; var red = new Color(200, 16, 46);       // 右へ、少しずつ上がる
        for (int pass = 0; pass < 3; pass++)
        {
            float px = x; foreach (char c in "特訓モード") { string s = c.ToString(); TextDraw.Outlined(ctx.Sb, f, s, new Vector2(px, y), pass == 2 ? Color.White : pass == 1 ? red : Color.White, pass == 0 ? Color.White : pass == 1 ? red : Color.Transparent, pass == 0 ? 10 : 7); px += f.MeasureString(s).X * TextDraw.Spacing(c, FontRole.Main); }
        }
    }

    // メニューの窓: 真ん中から、横に開く。閉じるときは、その逆
    private void DrawMenu(GameContext ctx, double now)
    {
        bool open = _mode is Mode.Menu or Mode.Auto; float w = open ? (float)Math.Clamp((now - _modeAt) / OpenSec, 0, 1) : (float)Math.Clamp(1 - (now - _closeAt) / OpenSec, 0, 1);
        if (_mode == Mode.Auto) w = 1; if (_mode == Mode.Jump || w <= 0.01f) return;
        var sb = ctx.Sb; const float Cx = 961;
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, RasterizerState.CullNone, null, Matrix.CreateTranslation(-Cx, 0, 0) * Matrix.CreateScale(w, 1, 1) * Matrix.CreateTranslation(Cx, 0, 0));
        ImgC(sb, "menu_window", Cx, 384);
        if (_mode == Mode.Auto)
        {
            Text(ctx, "オート演奏を設定するドン！", Cx, 154, 0.5f, 66, Color.White, 6);
            sb.Draw(Gfx.Pixel, new Rectangle(750, 246, 424, 100), Color.Black); sb.Draw(Gfx.Pixel, new Rectangle(756, 252, 412, 88), _auto == 1 ? new Color(150, 245, 240) : new Color(111, 202, 189)); Text(ctx, "オート", Cx, 296, 0.5f, 56, Color.Black, 3, Color.White);
            ImgC(sb, _auto == 1 ? "button_on" : "button", 604, 500); ImgC(sb, _auto == 1 ? "button" : "button_on", 1318, 500); Text(ctx, "ON", 604, 500, 0.5f, 70, Color.White, 6); Text(ctx, "OFF", 1318, 500, 0.5f, 70, Color.White, 6);
            ImgC(sb, "lever_base", Cx, 500); ImgC(sb, "lever", Cx + (_auto == 1 ? -72 : 72), 496, 1, 1, _auto == 1 ? 0 : SpriteEffects.FlipHorizontally);
        }
        else for (int i = 0; i < Items.Length; i++) { float x = 480 + 192 * i; ImgC(sb, i == _item ? "plate_on" : "plate", x, 385.5f); Vertical(ctx, Items[i], x, 148); }
        sb.End();
        Gfx.Begin(sb); Title(ctx); sb.End();       // 「特訓モード」は、窓より前
    }
    private static void Vertical(GameContext ctx, string s, float cx, float top)
    {
        const float Px = 54; var f = ctx.Fonts.Get(FontRole.Main, Px); var sb = ctx.Sb;
        for (int pass = 0; pass < 2; pass++)
        {
            float y = top;
            foreach (char c in s)
            {
                string one = c.ToString(); var m = f.MeasureString(one); float step = Px * (c is >= 'ァ' and <= 'ヶ' ? 0.86f : c is >= 'ぁ' and <= 'ん' ? 0.9f : 0.98f); bool small = c is 'ャ' or 'ュ' or 'ョ' or 'ッ' or 'ァ' or 'ィ' or 'ゥ' or 'ェ' or 'ォ';
                var at = new Vector2(cx + (small ? 5 : 0), y + step / 2); var color = pass == 0 ? Color.Black : Color.White; float rot = c == 'ー' ? MathF.PI / 2 : 0;
                for (int i = 0; i < (pass == 0 ? 16 : 1); i++) { var d = pass == 0 ? new Vector2(MathF.Cos(i * MathF.Tau / 16), MathF.Sin(i * MathF.Tau / 16)) * 5.5f : Vector2.Zero; f.DrawText(sb, one, at + d, color, rot, m / 2); }
                y += step;
            }
        }
    }

    public void Dispose()
    {
        _keys.Dispose(); DropSong(); _assets.Dispose(); _plate?.Dispose(); _chara.Dispose(); foreach (var t in _tex.Values) t.Dispose(); foreach (var a in _scroll) a.Dispose();
        if (!_left) _back.Dispose();
    }
}
