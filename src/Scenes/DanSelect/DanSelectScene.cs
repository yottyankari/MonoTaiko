using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// 段位道場の、段位をえらぶ画面。襖に「段位道場」→ 襖が開いて道場 → 小さい札がならぶ → 大きい板が出て、えらべる → 「このお題に挑戦するのカッ？」→ 演奏。
/// 場所・長さは、参考の録画 (60fps) を 1 コマずつ測ったもの。録画で分からなかったものは (仮)。
/// </summary>
public sealed class DanSelectScene : IScene
{
    // ---- 時間 (襖が見えはじめてからの秒) ----
    private const double Black = 1.0;                         // 画面ができてから、襖が見えはじめるまで (仮)
    private const double DoorIn = 7 / 60.0, CharAt = 0.166, CharStep = 26 / 60.0, CharSec = 10 / 60.0, DoorOut = 2.11, TextOutSec = 3 / 60.0;
    private const double ZoomAt = 2.40, ZoomEnd = 3.17, PlatesAt = 3.216, PlateStep = 2 / 60.0, PlateFade = 9 / 60.0, BoardAt = 5.10, Ready = BoardAt + MoveSec, PlayerAt = 5.12;
    private const double PlayerFade = 10 / 60.0, SeenSec = 0.5;
    // ---- 板の動き: 7 コマ等速、残り 160px を 12 コマで減速 ----
    private const double MoveSec = 19 / 60.0; private const float Fast = 251.43f, Rest = 160;
    private static float MoveX(double t) { double f = t * 60; return f <= 7 ? Fast * (float)Math.Max(0, f) : f < 19 ? Gfx.W - Rest * (float)Math.Pow(1 - (f - 7) / 12, 2) : Gfx.W; }
    // 小さい札が落ちてくる動き (1 コマごとの、止まる場所からの距離)
    private static readonly float[] Drop = { -181, -128, -85, -51, -27, -13, -8, -6, -5, -3, -2, -1, -1, 0 };
    private static float DropY(double t) { double f = t * 60; if (f < 0) return -400; int i = (int)f; return i + 1 >= Drop.Length ? 0 : MathHelper.Lerp(Drop[i], Drop[i + 1], (float)(f - i)); }
    // ---- 確認の窓 ----
    private const double DimSec = 19 / 60.0, BoxSec = 11 / 60.0, ItemSec = 14 / 60.0, CloseSec = 0.2 /* 仮 */, BackSec = 0.5 /* 演奏からもどって、黒から晴れる (仮) */, FlashSec = 0.5, StartWait = 3.0, OutSec = 0.5; private const float Dim = 0.4f, FlashMax = 0.6f;
    // ---- 段位カット (select/cut.png があれば) ----
    private const double CutBlack = 0.75, CutIn = 0.47, CutAt = 4.5, CutOut = 0.48;

    private const float PlateX = 177, PlateY = 16, PlatePitch = 68, Selected = 20;
    private const int TimerRed = 9; private static readonly int TimerSec = int.TryParse(Environment.GetEnvironmentVariable("MT_TIMER"), out int ts) ? ts : 100;       // MT_TIMER は開発用
    private static readonly string[] Names = { "五級", "四級", "三級", "二級", "一級", "初段", "二段", "三段", "四段", "五段", "六段", "七段", "八段", "九段", "十段", "玄人", "名人", "超人", "達人", "", "外伝" };
    private static int Folder(int p) => p switch { < 5 => 0, < 10 => 2, < 15 => 3, < 18 => 4, 18 => 5, _ => 6 };
    private static int _last = -1;          // 前にえらんでいた段位 (ゲームを閉じるまで)

    private sealed record Slot(int Plate, DanBoard? Board);
    private DanRecords _records;
    private readonly List<Slot> _slots = new(); private readonly RenderTarget2D?[] _pool = new RenderTarget2D?[4];
    private readonly DanSelectArt _art; private readonly AupAnimation? _room; private LoopBgm? _bgm; private bool _bgmOn, _opened;
    private readonly TimerDisplay _timer; private readonly ReaderStatus _reader; private readonly CoinPrompt _coin; private readonly Texture2D? _white;
    private readonly NamePlate? _name; private readonly CharaAnim?[] _don = new CharaAnim?[4]; private readonly string? _donDir; private readonly int _side; private readonly OptionAssets _optArt; private readonly OptionPanel _option;
    private readonly float[]? _ka = Sound("Taiko/0/ka.ogg"), _dong = Sound("Taiko/0/dong.ogg"), _open = Sound("dan/fusuma_open.ogg");
    private readonly float[]? _voiceChoose = Voice("choose"), _voiceAsk = Voice("select"), _voiceGo = Voice("confirm");      // 板が出るとき・確認の窓が開くとき・「挑戦する」に決めたとき (録画の音と突き合わせた)
    private bool _saidChoose;
    private static float[]? Sound(string f) { var p = Path.Combine(Env.Default, "sounds", f); return Skin.Exists(p) ? Sfx.Load(p) : null; }
    private static float[]? Voice(string n) => Sound($"dan/{n}.ogg") ?? Sound($"dan/{n}.wav");
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";

    private readonly double _made = Env.Now; private double _t0 = -1, _backAt = -10; private int _sel, _from = -1, _dir; private double _moveAt = -10;
    private bool _ask; private int _item = 2; private double _askAt = -10, _closeAt = -10, _decidedAt = -1; private bool _started; private double _cutAt = -1, _timerStop = -1;
    private int CardNo => PlayerSession.Sides[_side] is { Card: true } p ? p.CardNo : 0;
    private double T(double now) => _t0 < 0 ? -1 : now - _t0;

    public string? DevName => "danselect"; public double DevTime => Env.Now - _dev; private readonly double _dev;

    public DanSelectScene(GameContext ctx)
    {
        foreach (var o in PlayerSession.Options) o.ResetSpecial();       // 段位道場では、使えない
        double w = Env.Now;
        _side = PlayerSession.Sides[0] == null && PlayerSession.Sides[1] != null ? 1 : 0;
        _records = new DanRecords(CardNo);
        var root = SongLibrary.FindSongsDir(); var found = new List<DanCourse>();
        if (root != null) foreach (var f in Skin.GetFiles(root, "dan.json", SearchOption.AllDirectories)) try { found.Add(DanCourse.Load(f)); } catch (Exception e) { Console.WriteLine($"[dan] {f} を読めませんでした ({e.Message})"); }
        for (int p = 0; p < Names.Length; p++)
        {
            var c = found.Find(x => x.Plate == p); if (found.Count(x => x.Plate == p) > 1) Console.WriteLine($"[dan] {Names[p]} が 2 つ以上あります (1 つめを使う)");
            if (p == 19) continue;                                               // 19 は欠番
            _slots.Add(new Slot(p, c == null ? null : new DanBoard(c, _pool)));       // ないものは、暗い札だけ
        }
        if (Environment.GetEnvironmentVariable("MT_DANSELECT") is { } dev && Array.IndexOf(Names, dev) is var di and >= 0) _last = di;       // 開発用: はじめにえらんでいる段位
        _sel = _slots.FindIndex(s => s.Board != null && s.Plate == _last); if (_sel < 0) _sel = Math.Max(0, _slots.FindIndex(s => s.Board != null));
        double w1 = Env.Now;
        _art = new DanSelectArt(ctx.Gd); _art.Preload(); double w2 = Env.Now;
        _room = AupAnimation.Load(ctx.Gd, Path.Combine(DanSelectArt.Dir, "room", "Anim.aup2")); double w3 = Env.Now;
        _bgm = LoopBgm.Prepare("dan_select"); _timer = new TimerDisplay(ctx.Gd); _reader = new ReaderStatus(ctx.Gd); _coin = new CoinPrompt(ctx, creditOnly: true);
        if (_art[DanSelectArt.Button] is { } bt) { var px = new Color[bt.Width * bt.Height]; bt.GetData(px); for (int i = 0; i < px.Length; i++) { int a = px[i].R > 128 ? px[i].A : 0; px[i] = new Color(a, a, a, a); } _white = new Texture2D(ctx.Gd, bt.Width, bt.Height); _white.SetData(px); }       // ボタンの、黒い縁の中だけ
        if (PlayerSession.Sides[_side] is { } me) { _name = new NamePlate(ctx, me, _side, false); _donDir = CharaFolder.Get(me.Chara); _don[0] = new CharaAnim(ctx.Gd, Path.Combine(_donDir, DonNames[0])); }
        OptionIcons.Load(ctx.Gd); _optArt = new OptionAssets(ctx.Gd, Path.Combine(Env.Default, "graphics", "02.songselect", "option")); _option = new OptionPanel(_side, _optArt, PlayerSession.Options[_side], Sfx.Play, _dong, _ka);
        double w4 = Env.Now;
        EnsoDev.KeyAt(); _dev = Env.Now;
        if (Log) Console.WriteLine($"[danselect] {found.Count} 個の段位、用意 {(Env.Now - w) * 1000:0}ms (json {(w1 - w) * 1000:0} 絵 {(w2 - w1) * 1000:0} 部屋 {(w3 - w2) * 1000:0} ほか {(w4 - w3) * 1000:0})");
    }

    // ---- 進める ----
    private bool Hit(GameContext ctx, Pad left, Pad right) => PlayerSession.Uses(0) && ctx.Input.Pressed(left) || PlayerSession.Uses(1) && ctx.Input.Pressed(right);
    private int TimeLeft(double now) => Math.Max(0, TimerSec - (int)Math.Max(0, (_timerStop >= 0 ? _timerStop : T(now)) - Ready));

    public void Update(GameContext ctx)
    {
        double now = Env.Now; PumpDon(ctx);
        if (Credits.Coins >= 1) _coin.PrepareCreditOnly(Credits.Coins);
        if (_t0 < 0) { if (_slots.All(s => s.Board == null)) return; Show(ctx, _sel); if (now - _made >= Black) _t0 = now; return; }
        double t = T(now);
        if (!_bgmOn && t >= DoorOut) { _bgmOn = true; if (_bgm != null) { _bgm.Volume = 1; _bgm.Start(); } }       // BGM は、襖が開くときから (仮)
        if (!_opened && t >= DoorOut) { _opened = true; Sfx.Play(_open); }
        if (!_saidChoose && t >= BoardAt) { _saidChoose = true; Say(_voiceChoose, "choose", t); }
        if (t < Ready) return;
        if (_started) { Leave(ctx, now); return; }
        if (_decidedAt >= 0) { if (now >= _decidedAt + StartWait) { _started = true; _cutAt = now; if (Log) Console.WriteLine($"[danselect] {Names[_slots[_sel].Plate]} 黒へ {t:0.000}"); } return; }
        bool prev = Hit(ctx, Pad.KaL, Pad.KaL2), next = Hit(ctx, Pad.KaR, Pad.KaR2), don = Hit(ctx, Pad.DonL, Pad.DonL2) || Hit(ctx, Pad.DonR, Pad.DonR2);
        if (TimeLeft(now) <= 0) { _option.Close(now); if (!_ask) Ask(now); _item = 1; Go(now); return; }      // 時間切れ: いまの段位で始める (仮)
        if (_option.Open) { if (prev) _option.Change(-1, now); if (next) _option.Change(+1, now); if (don) _option.Next(now); _option.Update(now); return; }
        if (_ask)
        {
            if (now < _askAt + DimSec + BoxSec + ItemSec) return;
            if (prev && _item > 0) { _item--; Sfx.Play(_ka); } else if (next && _item < 2) { _item++; Sfx.Play(_ka); }
            else if (don) { Sfx.Play(_dong); if (_item == 0) _option.Show(now); else if (_item == 1) Go(now); else { _ask = false; _closeAt = now; } }
            return;
        }
        if (prev) Move(ctx, -1, now); else if (next) Move(ctx, +1, now); else if (don && now >= _closeAt + CloseSec) { Sfx.Play(_dong); Ask(now); }
    }

    private void Ask(double now) { _ask = true; _item = 2; _askAt = now; _moveAt = -10; Say(_voiceAsk, "select", T(now)); }       // はじめは「挑戦しない」
    private void Go(double now) { _decidedAt = now; _timerStop = T(now); _last = _slots[_sel].Plate; Say(_voiceGo, "confirm", _timerStop); }
    private static void Say(float[]? v, string name, double t) { Sfx.Play(v); if (Log) Console.WriteLine($"[danselect] 声 {name} {(v == null ? "なし" : "鳴る")} {t:0.000}"); }

    // 端では止まる (仮)。段位のファイルがない札は、とばす
    private void Move(GameContext ctx, int dir, double now)
    {
        int n = _sel + dir; while (n >= 0 && n < _slots.Count && _slots[n].Board == null) n += dir;
        if (n < 0 || n >= _slots.Count) return;
        Sfx.Play(_ka); _from = _sel; _sel = n; _dir = dir; _moveAt = now; Show(ctx, n);
        if (Log) Console.WriteLine($"[danselect] {Names[_slots[n].Plate]} {T(now):0.000}");
    }

    private void Show(GameContext ctx, int i)
    {
        var b = _slots[i].Board; var r = b == null ? null : _records.Get(b.Course); var rt = b?.Prepare(ctx, _art, s => r != null && s < r.Seen, r);        // 演奏したことのある曲は、曲名が見える
        if (rt != null) foreach (var s in _slots) if (s != _slots[i]) s.Board?.Drop(rt);
    }

    // 黒くなってから、段位カット (画像があれば) をはさんで、演奏へ
    private void Leave(GameContext ctx, double now)
    {
        double t = now - _cutAt; if (_bgm != null && t < OutSec + 0.1) _bgm.Volume = 1 - (float)Math.Clamp(t / OutSec, 0, 1);
        if (t < OutSec + (_art["cut"] == null ? 0.1 : CutAt + CutOut)) return;
        _cutAt = 1e9; _bgm?.Dispose(); _bgm = null;
        ctx.Scenes.Change(EnsoScene.Dan(ctx, _slots[_sel].Board!.Course, _side, this, Back), keep: true);
    }

    // 演奏からもどってきた: 襖は出さずに、札がならぶところから (仮)
    private void Back()
    {
        _records = new DanRecords(CardNo);
        _bgm = LoopBgm.Prepare("dan_select"); _backAt = Env.Now; _t0 = _backAt - ZoomEnd; _started = _ask = false; _cutAt = _decidedAt = _timerStop = -1; _askAt = _closeAt = _moveAt = -10; _bgmOn = false; _opened = true; _saidChoose = false;
    }

    // ---- 描く ----
    public void Draw(GameContext ctx)
    {
        double now = Env.Now, t = T(now); var sb = ctx.Sb;
        if (_t0 < 0) { Gfx.Begin(sb); Gfx.FillBlack(sb, 1); sb.End(); return; }
        Gfx.Begin(sb);
        if (t >= DoorOut) DrawRoom(sb, t);
        if (t >= PlatesAt) DrawPlates(ctx, now, t);
        if (t >= BoardAt) DrawBoards(sb, now, t);
        DrawPlayer(sb, now, t);
        float dim = _ask ? (float)Math.Clamp((now - _askAt) / DimSec, 0, 1) : 1 - (float)Math.Clamp((now - _closeAt) / CloseSec, 0, 1);
        Gfx.FillBlack(sb, dim * Dim);
        if (_ask || now < _closeAt + CloseSec) DrawAsk(ctx, now, dim);
        if (t < ZoomAt) DrawDoor(sb, t);
        if (t >= PlatesAt)
        {
            int left = TimeLeft(now); double tk = Math.Max(0, t - Ready) % 1;
            _timer.Draw(sb, left, false, left <= TimerRed, (float)Math.Clamp((t - PlatesAt) / PlateFade, 0, 1));
            _timer.DrawLight(sb, left > 0 && left <= TimerRed && _timerStop < 0 ? (float)(tk / 0.5) : -1f);
        }
        _option.Draw(ctx, now);
        Gfx.FillBlack(sb, 1 - (float)Math.Clamp((now - _backAt) / BackSec, 0, 1));
        sb.End();
        if (t >= Ready) _reader.Draw(ctx, ic: false, plate: false);
        if (Credits.Coins >= 1) _coin.Draw(ctx);
        if (_started) { Gfx.Begin(sb); DrawOut(sb, _cutAt > 1e8 ? OutSec + CutAt + CutOut : now - _cutAt); sb.End(); }
    }

    private void DrawRoom(SpriteBatch sb, double t)
    {
        double u = Math.Clamp((ZoomEnd - t) / (ZoomEnd - ZoomAt), 0, 1); float k = Math.Max(1 / OpenWide, 1 - 0.12f * (float)(u * u));       // 少し引いた絵から、寄っていく
        if (k < 0.9995f && _art["room/open"] is { } o) { sb.Draw(o, ZoomCenter, null, Color.White, 0, ZoomCenter, k * OpenWide, SpriteEffects.None, 0); return; }
        if (_room != null) { _room.DrawFrame(sb, Vector2.Zero, (int)((t - ZoomEnd) * _room.Rate) % _room.Frames); return; }      // aup2 には、4 人も入っている
        _art.Draw(sb, "room/room_light", 0, 0);
    }
    private static readonly Vector2 ZoomCenter = new(960, 463); private const float OpenWide = 1.093f;       // open.png は、止まったときの 1 / 1.093 の大きさで描いてある

    private void DrawPlates(GameContext ctx, double now, double t)
    {
        var sb = ctx.Sb; var font = ctx.Fonts.Get(FontRole.Main, 40); float alpha = (float)Math.Clamp((t - PlatesAt) / PlateFade, 0, 1);
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < _slots.Count; i++)
            {
                bool cur = i == _sel && t >= Ready; if (cur != (pass == 1)) continue;       // えらんでいる札は、ほかの札より前
                var s = _slots[i]; float x = PlateX + PlatePitch * i, y = PlateY + DropY(t - PlatesAt - PlateStep * i) + (cur ? Selected : 0); if (y < -190) continue;
                var c = (s.Board != null ? Color.White : new Color(85, 85, 85)) * alpha;
                _art.Draw(sb, $"plate/{Folder(s.Plate)}", x, y, c);
                for (int j = 0; j < 2; j++) { string ch = Names[s.Plate][j].ToString(); var m = font.MeasureString(ch); font.DrawText(sb, ch, new Vector2(x + 44 - m.X / 2, y + 95 + 43 * j - m.Y / 2), Color.Black * alpha); }
                if (s.Board != null && _records.Get(s.Board.Course) is { Mark: > 0 } rec) _art.Draw(sb, $"mark/small/{rec.Mark - 1}", x + 6, y + 9, Color.White * alpha);
                if (!cur) continue;
                double u = (now + 0.15) % 1.0;       // 1 秒で、明るくなって、もどる
                _art.Draw(sb, "plate/cursor", x, y, Color.White * (0.565f + 0.385f * (float)Math.Cos(2 * Math.PI * (u - 0.15))));
                float go = 7.5f * (float)u, a = (float)Math.Clamp((0.95 - u) / 0.45, 0, 1);       // 矢印は、外へ動きながら消える
                _art.Draw(sb, "plate/arrow_l", x - 50 - go, 80, Color.White * a); _art.Draw(sb, "plate/arrow_r", x + 58 + go, 80, Color.White * a);
            }
    }

    private void DrawBoards(SpriteBatch sb, double now, double t)
    {
        var img = _slots[_sel].Board?.Image; if (img == null) return;
        if (t < Ready) { sb.Draw(img, new Vector2(Gfx.W - MoveX(t - BoardAt), 0), Color.White); return; }       // はじめは、右から
        double m = now - _moveAt;
        if (m >= MoveSec || _from < 0) { sb.Draw(img, Vector2.Zero, Color.White); return; }
        float d = MoveX(m); if (_slots[_from].Board?.Image is { } old) sb.Draw(old, new Vector2(-_dir * d, 0), Color.White);
        sb.Draw(img, new Vector2(_dir * (Gfx.W - d), 0), Color.White);
    }

    // ---- キャラ: えらんでいるあいだ → 確認の窓が開くと 1 回まわる → 風船を割ろうとしている顔 → 決めると跳んで、最後のコマで止まる ----
    private static readonly string[] DonNames = { Path.Combine("songselect", "select_loop"), "10combo_full", Path.Combine("Balloon", "loop"), Path.Combine("songselect", "select_start") };
    private static readonly Vector2 DonPos = new(-55, 532); private const float DonScale = 0.778f;
    // 入ってくる動き (1 コマごとの、止まる場所からの距離)。Entry と同じく、右へまっすぐ → 斜めに落ちる。だんだん遅くなる
    private static readonly float[] InX = { -324, -299, -274, -249, -224, -200, -176, -154, -133, -115, -100, -87, -72, -59, -46, -35, -27, -20, -15, -10, -7, -3, 0 };
    private static readonly float[] InY = { -125, -125, -125, -125, -125, -125, -125, -125, -121, -116, -106, -88, -67, -49, -40, -31, -24, -16, -10, -5, -2, -1, 0 };
    private void PumpDon(GameContext ctx)       // 1 本ずつ、順に読む
    {
        for (int i = 0; i < _don.Length && _donDir != null; i++) { var d = _don[i] ??= new CharaAnim(ctx.Gd, Path.Combine(_donDir, DonNames[i])); if (d.Loaded) continue; d.Pump(); return; }
    }
    private void DrawPlayer(SpriteBatch sb, double now, double t)
    {
        double u = t - PlayerAt; if (u < 0) return;
        int n = (int)(u * 60); var off = Vector2.Zero; if (n + 1 < InX.Length) { float k = (float)(u * 60 - n); off = new Vector2(MathHelper.Lerp(InX[n], InX[n + 1], k), MathHelper.Lerp(InY[n], InY[n + 1], k)); }
        int a = 0; double sec = t;
        if (_decidedAt >= 0) { a = 3; sec = now - _decidedAt; }
        else if (_ask) { a = 1; sec = now - _askAt; double flip = Has(1) ? _don[1]!.Duration : 0; if (sec >= flip) { a = 2; sec -= flip; } }
        if (!Has(a)) { a = 0; sec = t; }
        _don[a]?.Draw(sb, DonPos + off, sec, loop: a is 0 or 2, alpha: (float)Math.Clamp(u / PlayerFade, 0, 1), scale: DonScale);
        bool Has(int i) => _don[i] is { Loaded: true, Count: > 0 };
        if (t >= Ready) { _name?.Draw(sb, new Vector2(53, 933)); if (_name != null) OptionIcons.Draw(sb, PlayerSession.Options[_side], new Vector2(116, 1016)); }       // アイコンは、選曲画面と同じく、ネームプレートの下

    }

    private void DrawAsk(GameContext ctx, double now, float close)
    {
        var sb = ctx.Sb; double t = now - _askAt - DimSec; float box = _ask ? (float)Math.Clamp(t / BoxSec, 0, 1) : close, a = _ask ? (float)Math.Clamp((t - BoxSec) / ItemSec, 0, 1) : close;
        if (box <= 0) return;
        var w = Color.White * a;
        _art.Draw(sb, "confirm/bg", 264, 284, Color.White * box); if (a <= 0) return;
        DanBoard.Text(ctx, 52.4f, "このお題に挑戦するのカッ？", 957.5f, 465, 0.5f, w, Color.Black * a, 5);
        float flash = _decidedAt >= 0 && now - _decidedAt < FlashSec ? FlashMax * (0.5f - 0.5f * MathF.Cos((float)((now - _decidedAt) / FlashSec * 3 * 2 * Math.PI))) : 0;       // 決めると、3 回光る
        if (_item == 0) _art.Draw(sb, "confirm/option_highlight", 543, 510, w);
        _art.Draw(sb, "confirm/option", 565, 533, w);
        for (int i = 1; i <= 2; i++)
        {
            float x = i == 1 ? 683 : 1021, y = 511; bool cur = _item == i;
            if (cur) _art.Draw(sb, DanSelectArt.ButtonCursor, x, y, w);
            _art.Draw(sb, DanSelectArt.Button, x, y, w);
            if (_art[i == 1 ? "confirm/yes" : "confirm/no"] is { } l) sb.Draw(l, new Vector2(x + 172 - l.Width / 2, y + 68 - l.Height / 2), w);
            if (cur && flash > 0 && _white != null) sb.Draw(_white, new Vector2(x, y), Color.White * flash);
        }
    }

    private static readonly Vector2[] CharPos = { new(455, 254), new(1420, 254), new(455, 764), new(1420, 765) };       // 段・位・道・場
    private static readonly string[] DoorText = { "door/text_dan", "door/text_i", "door/text_dou", "door/text_jou" };
    // 字が着いた瞬間から 3 コマ、襖が上下に揺れる。着いた字だけ、襖とは別に揺れる (px)
    private static readonly float[] DoorShake = { 10, -10, 6 }; private static readonly float[][] CharShake = { new float[] { 10, 0, 0 }, new float[] { 10, 0, 0 }, new float[] { 0, 10, -10 }, new float[] { 0, -10, 10 } };
    private static int ShakeFrame(double t, int i) { double f = (t - CharAt - CharStep * i - CharSec) * 60 + 0.01; return f >= 0 && f < 3 ? (int)f : -1; }
    private void DrawDoor(SpriteBatch sb, double t)
    {
        if (_art["door/door"] is not { } d) return;
        float a = (float)Math.Clamp(t / DoorIn, 0, 1), x = 0; if (a < 1) Gfx.FillBlack(sb, 1);
        double f = (t - DoorOut) * 60; if (f > 0) x = f < 5 ? -16.4f * (float)f : -82 + 80.5f * (float)(f - 5);       // いちど内側へ寄ってから、開く
        float y = 0; for (int i = 0; i < 4; i++) if (ShakeFrame(t, i) is >= 0 and var k) y = DoorShake[k];
        if (y != 0) Gfx.FillBlack(sb, 1);       // ずれて空いたところは、黒
        var c = new Color(a, a, a, 1f);
        sb.Draw(d, new Vector2(960 - d.Width - x, y), null, c, 0, Vector2.Zero, 1, SpriteEffects.FlipHorizontally, 0); sb.Draw(d, new Vector2(960 + x, y), c);
        float outA = f > 0 ? 1 - (float)Math.Clamp((t - DoorOut) / TextOutSec, 0, 1) : 1;
        for (int i = 0; i < 4 && outA > 0; i++)
        {
            float p = (float)Math.Clamp((t - CharAt - CharStep * i) / CharSec, 0, 1); if (p <= 0 || _art[DoorText[i]] is not { } ch) continue;
            sb.Draw(ch, CharPos[i] + new Vector2(i % 2 == 0 ? -x : x, ShakeFrame(t, i) is >= 0 and var k ? CharShake[i][k] : 0), null, Color.White * (p * outA), 0, new Vector2(ch.Width / 2f, ch.Height / 2f), 1.8f - 0.8f * p, SpriteEffects.None, 0);
        }
    }

    private void DrawOut(SpriteBatch sb, double t)
    {
        if (t < OutSec) { Gfx.FillBlack(sb, (float)(t / OutSec)); return; }
        Gfx.FillBlack(sb, 1); if (_art["cut"] is not { } cut) return;
        float a = (float)(Math.Clamp((t - OutSec - CutBlack) / CutIn, 0, 1) * Math.Clamp((OutSec + CutAt + CutOut - t) / CutOut, 0, 1));
        sb.Draw(cut, Vector2.Zero, Color.White * a); _art.Draw(sb, DanSelectArt.Plate + _slots[_sel].Plate, 1557, 39, Color.White * a);
    }

    public void Dispose()
    {
        foreach (var r in _pool) r?.Dispose(); _art.Dispose(); _room?.Dispose(); _bgm?.Dispose(); _timer.Dispose(); _reader.Dispose(); _coin.Dispose(); _white?.Dispose(); _name?.Dispose(); foreach (var d in _don) d?.Dispose(); _optArt.Dispose();
    }
}
