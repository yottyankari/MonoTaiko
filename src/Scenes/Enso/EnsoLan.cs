using System;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// 演奏画面の、LAN 対戦の部分。上のレーンが自分、下のレーンが相手。
/// 相手が叩いた時刻と「ここまで進んだ」を、来た順に、相手のレーンに入れる。順番も時刻も相手の PC と同じなので、判定も同じになる。
/// 届くのが遅れても、不可にはならず、少し遅れて出るだけ。
/// </summary>
public sealed partial class EnsoScene
{
    private readonly LanMatch? _lan; private readonly bool _borrowed;       // _borrowed: 相手から借りた曲 (songs にないので、記録しない)
    private const double RivalWaitSec = 10;       // 自分が終わってから、相手の成績を待つ、いちばん長い時間 (仮)
    private PauseMenu? _lanMenu; private bool _finalSent; private double _lanOverAt = -1;

    /// <summary>始まるのを待つ・やめる窓。true なら、このフレームは、ここまで。</summary>
    private bool UpdateLan(GameContext ctx)
    {
        bool on = LanMatch.Current == _lan && !_lan!.Dead;
        if (on) _lan!.SendLoaded();
        if (_leaveAt >= 0) { if (Env.Now - _leaveAt >= LeaveSec + 0.05 && _out == Out.No) { LanMatch.Close(); Leave(ctx); } return true; }
        if (_openAt < 0) return on && !_lan!.PeerLoaded;
        if (_fadeAt >= 0 || Clock() < _openAt || ctx.Input.Taken) return false;
        if (_lanMenu == null) { if (ctx.Input.Pressed(Keys.Escape)) { _lanMenu = new PauseMenu(PauseMenu.Lan); _keys.Paused = true; } return false; }       // 相手がいるので、曲は止めない
        var c = _lanMenu.Update(ctx.Input, true, true, don => Sfx.Play(HitSound(don, false)));
        if (c == PauseMenu.Choice.Resume) { _lanMenu = null; while (_keys.TryNext(out _, out _)) { } _keys.Paused = false; }
        else if (c == PauseMenu.Choice.Quit) { _lanMenu = null; _leave = c; _leaveAt = Env.Now; _song.Pause(); return true; }
        return false;
    }

    private void LanRival(double t, double now)
    {
        var l = _lanes[1];
        while (_lan!.Plays.TryPeek(out var p) && (p.T <= t || t >= _length))       // 相手のほうが先に進んでいたら、その時刻になるまで待つ
        {
            _lan.Plays.Dequeue();
            if (p.Kind == 0) { l.Miss(p.T, now); continue; }
            if (p.Kind > 4) continue;
            bool don = p.Kind <= 2; l.Press(don, p.Kind % 2 == 1, p.T, now); Sfx.PlayAt(HitSound(don, true), 0, _seVol);
        }
    }

    // 自分の成績を送って、相手の成績が来るのを待つ (切れたら、待たない)
    private bool LanOver(double now)
    {
        var l = _lanes[0]; if (_lanOverAt < 0) _lanOverAt = now;
        if (!_finalSent) { _finalSent = true; _lan!.SendFinal(new LanFinal { Score = l.Score.Score, Good = l.Judge.Count[0], Ok = l.Judge.Count[1], Bad = l.Judge.Count[2], Roll = l.Long.Total, Combo = l.Judge.MaxCombo }); }
        bool all = _lan!.PeerFinal != null && _lan.Plays.Count == 0;
        if (!all && !_lan.Dead && now - _lanOverAt < RivalWaitSec) return false;
        var r = _lanes[1]; Console.WriteLine($"[lan] 自分 {l.Score.Score} 良{l.Judge.Count[0]} 可{l.Judge.Count[1]} 不可{l.Judge.Count[2]} / 相手 (この PC) {r.Score.Score} 良{r.Judge.Count[0]} 可{r.Judge.Count[1]} 不可{r.Judge.Count[2]} / 相手 (相手の PC) {(_lan.PeerFinal is { } f ? $"{f.Score} 良{f.Good} 可{f.Ok} 不可{f.Bad}" : "なし")} 待った {now - _lanOverAt:0.000}");
        return true;
    }
}
