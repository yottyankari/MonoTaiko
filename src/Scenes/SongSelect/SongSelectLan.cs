using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// 選曲画面の、LAN 対戦の部分。F6 で窓を開き、つながると、対戦用の選曲画面を、もう 1 つ作って、そちらに移る (終わると、もとの選曲にもどる)。
/// 動かすのは、いつもホスト。ゲストの太鼓はホストに送り、ホストは、実際に動かしたことを送り返す。ゲストは、それを順になぞるので、2 台がずれない。
/// </summary>
public sealed partial class SongSelectScene
{
    private readonly LanMatch? _lan; private readonly SongSelectScene? _home; private bool _wentHome, _lanFirst = true; private double _lanEndAt = -1; private PauseMenu? _lanMenu; private bool _failSent;
    private LanView? _lanView; private double _lanViewLast; private static bool _devLan; private Random _rollRandom = Random.Shared;
    private const double NoticeSec = 4;       // 知らせを出しておく時間 (仮)
    private bool Muted(GameContext ctx) => _lanMenu != null || ctx.Input.Taken || !_lan!.PeerInBars;

    // ---- もとの選曲画面: 窓 ----
    private bool UpdateLanView(GameContext ctx, double now)
    {
        if (_lanView == null)
        {
            string? dev = _devLan ? null : Environment.GetEnvironmentVariable("MT_LAN");       // 開発用: MT_LAN=host / find / join:アドレス
            if (_phase != Phase.Idle || _dress != null || _search != null || _back != null || _joinAt >= 0 || _timerAt < 0 || TimerValue(now) <= 0 || ctx.Input.Taken || dev == null && !ctx.Input.Pressed(Keys.F6)) return false;
            if (_ai != null || PlayerSession.Sides[0] == null == (PlayerSession.Sides[1] == null)) { LanMatch.Notice = "LAN対戦は、1人で演奏しているときに始められます"; LanMatch.NoticeAt = now; return false; }
            _devLan = true; _lanView = new LanView((PlayerSession.Sides[0] ?? PlayerSession.Sides[1])!, dev); _lanViewLast = now; Sfx.Play(_dong); return true;
        }
        if (_timerStop < 0) _timerAt += now - _lanViewLast;       // 開いている間は、タイマーを止めておく
        _lanViewLast = now;
        while (_edgeKeys != null && _edgeKeys.TryNext(out _, out _)) { }
        _hud.Update(); EnsureText(ctx, _cur); UpdateDemo(now);
        var r = _lanView.Update(ctx.Input, don => Sfx.Play(don ? _dong : _ka));
        if (r == LanView.Result.None) return true;
        if (r == LanView.Result.Start)
        {
            var m = _lanView.Take(); m.Begin(); Sfx.Stop(_voicePlaying); _voicePlaying = null; _demo.Stop(); _demoItem = null; _bgmGain = 0; if (_bgm != null) _bgm.Volume = 0;
            _edgeKeys?.Dispose(); _edgeKeys = null; ctx.Scenes.Change(new SongSelectScene(ctx, this), keep: true);
        }
        _lanView.Dispose(); _lanView = null; _skipAt = _edgeAt[0] = _edgeAt[1] = -10; return true;
    }
    // 対戦が終わって、もどってきた
    private void ComeHome(GameContext ctx) { if (_cur.IsFolders) _openIdx = _cur.Sel; BackToBars(); _hud.RefreshPlates(ctx); }

    // ---- 対戦用の選曲画面 ----
    private static SongLibrary.SongInfo LanInfo(LanSong s) => LanMatch.Mine(s.H) is { } m ? m with { Title = s.T, Sub = s.S, Levels = s.L, Branch = s.B } : new SongLibrary.SongInfo(s.T, s.S, s.L, null, 0, "", s.B);
    private void LanSend(LanOp op) { if (_lan is { IsHost: true }) _lan.SendOp(op); }
    // 決定を送る。ランダムにえらぶの曲は、種を送って、同じ曲にする
    private void LanSeed() { if (_lan == null) return; int seed = Random.Shared.Next(); _rollRandom = new Random(seed); LanSend(new LanOp { K = "dec", Seed = seed, Sel = _cur.Sel }); }

    private bool UpdateLan(GameContext ctx, double now)
    {
        if (_lanFirst) { _lanFirst = false; _lan!.SendBack(); }
        if (_lanEndAt < 0 && _phase != Phase.Leaving && (LanMatch.Current != _lan || _lan!.Dead)) EndLan(now, "相手との接続が切れました");
        if (_lanEndAt >= 0)
        {
            if (_bgm != null) _bgm.Volume = _bgmGain * (float)Math.Clamp(1 - (now - _lanEndAt) / JoinFadeSec, 0, 1);
            _hud.Update(); if (_wentHome || now - _lanEndAt < JoinFadeSec) return true;
            _wentHome = true; if (LanMatch.Current == _lan) LanMatch.Close(_lanNotice); _home!.ComeHome(ctx); ctx.Scenes.Change(_home); return true;
        }
        if (!_lan!.PeerInBars && _timerAt >= 0) _timerAt = now;       // 相手がリザルトなどからもどるまでは、数えない
        if (_lanMenu == null) { if (_phase != Phase.Leaving && !ctx.Input.Taken && ctx.Input.Pressed(Keys.Escape)) _lanMenu = new PauseMenu(PauseMenu.Lan); }       // 相手がいるので、窓を出しても、止めない
        else if (_phase == Phase.Leaving) _lanMenu = null;
        else if (!ctx.Input.Taken)
        {
            var c = _lanMenu.Update(ctx.Input, true, true, don => Sfx.Play(don ? _dong : _ka)); if (c != PauseMenu.Choice.None) { _lanMenu = null; _edges.Clear(); _lanSwallow = true; }
            if (c == PauseMenu.Choice.Quit) { EndLan(now, null); return true; }
        }
        if (_lan.IsHost) { if (_phase is not (Phase.Idle or Phase.Diff)) _lan.Pads.Clear(); } else ApplyOps(now);
        return false;
    }
    private bool _lanSwallow;       // 窓を閉じたドンで、そのまま曲が決まらないように
    private string? _lanNotice;
    private void EndLan(double now, string? notice)
    {
        _lanNotice = notice; _lanEndAt = now; _lanMenu = null; Sfx.Stop(_voicePlaying); _voicePlaying = null; StopRollSound(); _demo.Stop();
    }

    // バーの画面での操作
    private void LanBars(GameContext ctx, double now, bool timeUp)
    {
        bool mute = Muted(ctx) || _lanSwallow; _lanSwallow = false; bool P(Pad p) => !mute && ctx.Input.Pressed(p);
        bool decide = P(Pad.DonL) || P(Pad.DonR) || P(Pad.DonL2) || P(Pad.DonR2) || DevKey('F');
        if (!_lan!.IsHost)
        {
            if (!mute) foreach (var (_, dir, at) in _edges) _lan.SendPad(dir < 0 ? 'L' : 'R', at);
            if (decide) _lan.SendPad('D', now); return;
        }
        if (!_lan.PeerInBars) { _lan.Pads.Clear(); return; }
        if (timeUp) { _lan.Pads.Clear(); AutoBars(now); return; }
        if (!mute) foreach (var (side, dir, at) in _edges) Edge(side, dir, at, now);
        if (decide) { LanSeed(); Decide(now); }
        while (_phase == Phase.Idle && _lan.Pads.TryDequeue(out var p))
            if (p.Key is 'L' or 'R') Edge(1, p.Key == 'L' ? -1 : 1, p.At, now); else if (p.Key == 'D') { LanSeed(); Decide(now); }
    }

    // 難易度の画面での操作
    private void LanDiff(GameContext ctx, double now, bool timeUp)
    {
        bool mute = Muted(ctx) || _lanSwallow || timeUp; _lanSwallow = false; bool P(Pad a, Pad b) => !mute && (ctx.Input.Pressed(a) || ctx.Input.Pressed(b));
        void Mine(char k) { if (_lan!.IsHost) Act(0, k, now); else _lan.SendPad(k, now); }
        if (P(Pad.KaL, Pad.KaL2) || DevKey('D')) Mine('L');
        if (P(Pad.KaR, Pad.KaR2) || DevKey('K')) Mine('R');
        if (P(Pad.DonL, Pad.DonL2) || P(Pad.DonR, Pad.DonR2) || DevKey('F')) Mine('D');
        if (!mute && ctx.Input.Pressed(Keys.Tab) && !ctx.Input.IsDown(Keys.LeftAlt) && !ctx.Input.IsDown(Keys.RightAlt) || DevKey('T')) Mine('T');
        while (_lan!.IsHost && _phase == Phase.Diff && _lan.Pads.TryDequeue(out var p))
            if (p.Key == 'X') { if (_diff!.AllDecided) { LanSend(new LanOp { K = "ab" }); AbortSong(now); } } else if (!timeUp) Act(1, p.Key, now);
        for (int s = 0; s < 2; s++) { if (_special[s].Open) _special[s].Update(now); else if (_option[s].Open) _option[s].Update(now); }
    }
    // 1 回の操作 (L 左のフチ / R 右のフチ / D ドン / T Tab)。ホストは、効いたものだけを送る
    private void Act(int s, char k, double now)
    {
        if (_phase != Phase.Diff || _diff == null) return;
        void Send() => LanSend(new LanOp { K = "k", S = s, Key = k.ToString() });
        if (k == 'T') { if (_option[0].Open || _option[1].Open || _special[0].Open || _special[1].Open || !_diff.Toggle(s)) return; Send(); Sfx.Play(_ka); return; }
        var panel = _special[s].Open ? _special[s] : _option[s];
        if (panel.Open) { Send(); if (k == 'L') panel.Change(-1, now); else if (k == 'R') panel.Change(+1, now); else if (k == 'D') panel.Next(now); return; }
        var r = k switch { 'L' => _diff.Move(s, -1), 'R' => _diff.Move(s, +1), 'D' => _diff.Decide(s), _ => DiffSelect.Result.None };
        if (r == DiffSelect.Result.None) return;
        Send(); React(r, s, now);
    }

    // ゲスト: ホストが動かしたことを、同じ画面になってから、順になぞる
    private void ApplyOps(double now)
    {
        while (_lan!.Ops.TryPeek(out var op))
        {
            int s = 1 - Math.Clamp(op.S, 0, 1);
            if (op.K is "mv" or "dec")
            {
                if (_phase != Phase.Idle) return; _lan.Ops.Dequeue();
                if (op.K == "mv") { int d = Math.Clamp(op.N, -SkipBars - 1, SkipBars + 1); if (d == 0) continue; if (op.Skip) _cur.Skip(d, now); else _cur.Move(d, now); }
                if (_cur.Sel != op.Sel && op.Sel >= 0 && op.Sel < _cur.N) { Console.WriteLine($"[lan] バーがずれていたので、ホストに合わせた {_cur.Sel} → {op.Sel}"); _cur.Sel = op.Sel; }
                if (op.K == "mv") { Moved(now, op.Skip ? _skip : _ka); if (op.Skip) _hud.Skip(s); } else { _rollRandom = new Random(op.Seed); Decide(now); }
            }
            else if (op.K is "k" or "tu" or "ab")
            {
                if (_phase != Phase.Diff || _diff == null || _diff.Busy) return; _lan.Ops.Dequeue();
                if (op.K == "ab") AbortSong(now);
                else if (op.K == "tu") { foreach (var o in _option) o.Close(now); foreach (var o in _special) o.Close(now); React(_diff.TimeUp(s), s, now); }
                else if (op.Key.Length == 1) Act(s, op.Key[0], now);
            }
            else return;       // df は、UpdateDiff で使う
        }
    }

    // 2 人とも決めたあと: 曲がなければ、もらう。2 人ともそろったら true
    private bool LanReady(double now)
    {
        var it = _cur.Items[_cur.Sel];
        if (_lan!.Find(it.Hash!) != null) { _lan.SendReady(); return _lan.BothReady; }
        if (_lan.Failed) { if (_lan.IsHost) { LanSend(new LanOp { K = "ab" }); AbortSong(now); } else if (!_failSent) { _failSent = true; _lan.SendPad('X', now); } }
        else if (_lan.Progress == null) _lan.Want(it.Hash!);
        return false;
    }
    private void AbortSong(double now)
    {
        LanMatch.Notice = "曲を送れなかったので、選曲にもどりました"; LanMatch.NoticeAt = now; _failSent = false;
        foreach (var o in _option) o.Close(now); foreach (var o in _special) o.Close(now);
        _hud.Reset(); EndRoll(); _phase = Phase.ToBars; _phaseAt = _timerAt = now; _timerFrom = TimerSec; _timerStop = _autoAt = -1; _shortUsed = false; _lan!.NextRound();
    }

    private void DrawLan(GameContext ctx)
    {
        _lanMenu?.Draw(ctx); double now = Env.Now; string? s = null; float? bar = null;
        if (_lan != null && _lanEndAt < 0 && LanMatch.Current == _lan)
        {
            if (!_lan.PeerInBars) s = "相手を待っています";
            else if (_phase == Phase.Diff && _diff is { AllDecided: true } && now - _diff.LastDecidedAt > 0.5 && !_lan.BothReady) { bar = _lan.Progress; s = bar != null ? $"曲をもらっています {bar * 100:0}%" : _lan.ReadySent ? "相手に曲を送っています" : null; }
        }
        if (s == null && LanMatch.Notice != null && now - LanMatch.NoticeAt < NoticeSec) s = LanMatch.Notice;
        if (s == null) return;
        var sb = ctx.Sb; Gfx.Begin(sb); var f = ctx.Fonts.Get(FontRole.Sub, 40); float w = f.MeasureString(s).X, x = 960 - w / 2;       // 場所と大きさは仮
        sb.Draw(Gfx.Pixel, new Rectangle((int)x - 50, 500, (int)w + 100, 90), Color.Black * 0.8f); f.DrawText(sb, s, new Vector2(x, 520), Color.White);
        if (bar is { } b) sb.Draw(Gfx.Pixel, new Rectangle((int)x - 50, 582, (int)((w + 100) * b), 8), new Color(255, 214, 64));
        sb.End();
    }
}
