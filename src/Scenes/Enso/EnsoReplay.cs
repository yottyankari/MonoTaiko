using System;
using System.Collections.Generic;
using System.Linq;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// 演奏画面の、リプレイの部分。遊んでいる間は、叩いた分を書きとめて、最後までやったら保存する。
/// 見るときは、書きとめた時刻のとおりに、もう一度レーンに入れる (Replay)。一時停止・速さ・5 秒ずつ・不可の所へ、動ける。
/// 自分のいちばんいいリプレイとの、点数の差も出せる (設定の「ベストとの差」)。
/// </summary>
public sealed partial class EnsoScene
{
    private readonly Replay? _replay; private readonly int?[] _seed = new int?[2]; private float _songVol = 1;
    /// <summary>この演奏のオプション。リプレイなら、そのときのもの (音符位置調整だけは、いまの設定)。</summary>
    private PlayOptions Opt(int side)
    {
        if (_replay == null) return Options(side);
        var o = _replay.Info.Options(); o.NoteAdjust = Options(side).NoteAdjust; o.AdjustOn = Options(side).AdjustOn; return o;
    }

    // ---------------------------------------------------------------- 書きとめる
    // カードの人だけ。段位道場・LAN 対戦・オート・演奏スキップと、2 人で割るくすだまのある 2 人プレイは、残さない (仮)
    private void StartRecording(bool pair)
    {
        if (_replay != null || _dan != null || _lan != null || DevPlayed) return;
        bool shared = _lanes.Count == 2 && _lanes.Exists(l => l.Chart.Notes.Exists(n => n.Type == 9));
        for (int i = 0; i < _lanes.Count; i++)
        {
            var l = _lanes[i]; int s = _sides[i], card = CardNo(s);
            if (card <= 0 || l.IsAuto && !DevAuto || BestScores.Key(_tja) is not { } key) continue;
            string hash = Replay.HashOf(_tja); var o = l.Options;
            if (Settings.Current.ShowGhost && Replay.Best(Replay.Of(card, key, l.Course).FindAll(r => r.Info.Hash == hash)) is { } best && best.LoadBody()) { _ghosts.Add((l, best)); if (Log) Console.WriteLine($"[replay] くらべる相手 {best.Info.Score} 点 {best.Info.Date:yyyy-MM-dd HH:mm}"); }
            if (shared) continue;
            l.Record = new Replay { Info = new Replay.Head { Song = key, Title = _titleText, Hash = hash, Course = l.Course, Part = pair ? s : _foe?.Info.Part ?? -1, Seed = _seed[s], Speed = o.SpeedNo, Random = o.Random, Tone = o.Tone, Doron = o.Doron, Abekobe = o.Abekobe, Even = o.Even, NoVoice = o.NoVoice } };
        }
    }

    private void SaveReplays(List<ResultInfo> infos)
    {
        for (int i = 0; i < _lanes.Count; i++)
        {
            if (_lanes[i].Record is not { } r || infos[i].Auto && !DevAuto) continue;
            var (h, x) = (r.Info, infos[i]); h.Score = x.Score; h.Good = _lanes[i].Judge.Count[0]; h.Ok = _lanes[i].Judge.Count[1]; h.Bad = _lanes[i].Judge.Count[2]; h.Roll = _lanes[i].Long.Total; h.Combo = _lanes[i].Judge.MaxCombo; h.Crown = x.Crown + 1; h.Date = DateTime.Now;
            _lanes[i].Record = null; r.Save(CardNo(_sides[i]));
        }
    }

    // ---------------------------------------------------------------- くらべる: 自分のいちばんいいリプレイの、同じ所までの点数との差
    private readonly List<(EnsoLane Lane, Replay Best)> _ghosts = new(); private readonly int[] _ghostAt = new int[2];
    private static readonly Color Ahead = new(255, 226, 90), Behind = new(150, 200, 255);
    private void DrawGhost(GameContext ctx, double t)       // AIバトル演奏は、その場所に陣地の表示があるので、出さない (仮)
    {
        if (_ghosts.Count == 0 || _ai != null || _fadeAt >= 0 || Clock() < _openAt || _skip is { Used: true }) return;
        Gfx.Begin(ctx.Sb); var font = ctx.Fonts.Get(FontRole.Main, 26);
        for (int i = 0; i < _ghosts.Count; i++)
        {
            var (l, best) = _ghosts[i]; int d = l.Score.Score - best.ScoreAt(t, ref _ghostAt[i]); string s = d == 0 ? "±0" : d.ToString("+#,0;-#,0");
            var m = TextDraw.MeasureSpaced(font, s, FontRole.Main); bool lower = l == _lanes[^1] && _lanes.Count == 2;
            TextDraw.OutlinedSpaced(ctx.Sb, font, FontRole.Main, s, new Vector2(GhostRight - m.X, lower ? 276 + EnsoLane.Height + GhostLowerY : 276 + GhostY), d >= 0 ? Ahead : Behind, Color.Black, 4);
        }
        ctx.Sb.End();
    }
    private const float GhostRight = 484, GhostY = 10, GhostLowerY = 230;       // 仮: 点数の右、太鼓の上 (2 人プレイの下の段は、太鼓の下)

    // ---------------------------------------------------------------- ゴースト対戦: AIバトル演奏の画面で、下のレーンを、自分のリプレイが叩く
    private readonly Replay? _foe; private int _foeFeed; private bool _foeChecked; private const float GhostFade = 0.6f;       // GhostFade: ゴーストのキャラの濃さ (仮)
    /// <summary>ゴーストと同じ並べかたのオプションなら、ランダムの並びも同じにする。</summary>
    private int? SameSeed(PlayOptions o) => _foe is { } f && f.Info.Random == o.Random && f.Info.Abekobe == o.Abekobe ? f.Info.Seed : null;
    private void StartGhost(string tja)
    {
        var me = _lanes[0]; var h = _foe!.Info; Chart c;
        try { c = Chart.Load(tja, me.Course, h.Part) ?? new Chart(); } catch { c = new Chart(); }
        h.Options().Apply(c, h.Seed is { } seed ? new Random(seed) : null);
        foreach (var n in c.Notes) if (n.Type == 9) { n.Type = 7; n.Se = SeNotes.Balloon; }       // くすだまは、上のレーンと同じで、風船になる
        int no = _charaNo[_sides[0]]; _aiLane = new EnsoLane(_assets, c, me.Course, 1, 276 + EnsoLane.Height, _charas[no], null, 0, me.Options, null, _aiView, me, ghost: true); _aiLane.Chara.Fade = GhostFade;
        _ai = new AiBattle(me, _aiLane, me.Course, _offset) { Ghost = true, GhostChara = no };
    }
    // 見るとき (Feed) と同じ順番で入れるので、そのときと同じ判定になる
    private void FeedRival(double t, double now)
    {
        var hits = _foe!.Hits; var l = _aiLane!;
        for (; _foeFeed < hits.Count && hits[_foeFeed] is var h && h.T <= t && h.Seen <= t; _foeFeed++) { l.Miss(h.Seen, now); l.Press(h.Don, h.Left, h.T, now); }
        double seen = _foeFeed < hits.Count ? Math.Min(t, hits[_foeFeed].Seen) : t; l.Miss(seen, now);
        if (!Log || _foeChecked || t <= l.LastNote + 1) return;
        _foeChecked = true; var i = _foe.Info; Console.WriteLine($"[ghost] いま {l.Score.Score} 良{l.Judge.Count[0]} 可{l.Judge.Count[1]} 不可{l.Judge.Count[2]} 連打{l.Long.Total} / 記録 {i.Score} 良{i.Good} 可{i.Ok} 不可{i.Bad} 連打{i.Roll}");
    }

    // ---------------------------------------------------------------- 見る
    private static readonly double[] Rates = { 0.25, 0.5, 0.75, 1, 1.5, 2, 4 }; private const int Normal = 3;
    private const double StepSec = 5, BadLead = 2, HintSec = 3, FirstHintSec = 6;       // 仮: ← → で動く秒 / 不可の、何秒前に飛ぶか / 操作してから、下の帯が出ている時間 / はじめに出ている時間
    private double _rate = 1, _rateAt, _rateSong, _shownUntil = -1; private int _rateNo = Normal, _feed, _tapped; private bool _held, _simulating;
    /// <summary>声などを鳴らさない: 飛ばしている途中と、ふつうの速さでないとき。</summary>
    private bool Quiet => _simulating || _rate != 1;
    private double SongEnd => _length + 0.5 - _offset;

    private readonly bool _export; private bool _exporting;       // 動画にする: 下の帯を出さず、Esc のほかの操作も効かない
    /// <summary>操作。true なら、このフレームは、ここまで (止まっている・もどる途中)。</summary>
    private bool UpdateReplay(GameContext ctx, double real, double zero)
    {
        if (_leaveAt >= 0) { if (Env.Now - _leaveAt >= LeaveSec + 0.05 && _out == Out.No) Leave(ctx); return true; }
        var k = ctx.Input;
        if (_export && !_exporting) { _exporting = true; ctx.Record?.Start(ctx, oneSong: true); }       // 幕が開くところから録る
        if (_openAt < 0 || Clock() < _openAt || _fadeAt >= 0) return false;
        if (_shownUntil < 0) _shownUntil = Env.Now + FirstHintSec;
        if (!k.Taken)
        {
            if (k.Pressed(Keys.Escape)) { _leave = PauseMenu.Choice.Quit; _leaveAt = Env.Now; _song.Pause(); Sfx.DropSong(); if (!_held) { _pauseAt = Env.Now; _held = true; } return true; }
            if (!_export && _songT >= 0 && _songT < SongEnd) Control(k, real, zero);
        }
        if (_held) foreach (var c in _charas.Values) c.Pump();
        return _held;
    }

    private void Control(InputState k, double real, double zero)
    {
        bool P(Pad a, Pad b) => k.Pressed(a) || k.Pressed(b); bool pad = k.PadPressed;
        bool don = P(Pad.DonL, Pad.DonR) || P(Pad.DonL2, Pad.DonR2); int bad = P(Pad.KaL, Pad.KaL2) ? -1 : P(Pad.KaR, Pad.KaR2) ? 1 : 0;
        int step = pad ? 0 : k.Pressed(Keys.Left) ? -1 : k.Pressed(Keys.Right) ? 1 : 0, rate = pad ? 0 : k.Pressed(Keys.Down) ? -1 : k.Pressed(Keys.Up) ? 1 : 0;
        if (don || !pad && k.Pressed(Keys.Space))
        {
            double was = _songT; if (!_held) { _pauseAt = real; _held = true; _song.Pause(); Sfx.DropSong(); } else { _slept += real - _pauseAt; _held = false; Anchor(was, real, zero); }
        }
        else if (rate != 0) { _rateNo = Math.Clamp(_rateNo + rate, 0, Rates.Length - 1); _rate = Rates[_rateNo]; if (!_held) Anchor(_songT, real, zero); }
        else if (step != 0) Seek(_songT + step * StepSec, real, zero);
        else if (bad != 0) { if (BadAt(bad) is { } at) Seek(at, real, zero); else Sfx.Play(HitSound(false, false)); }
        else return;
        _shownUntil = Env.Now + HintSec;
        if (Log) Console.WriteLine($"[replay] 曲 {_songT:0.000} {(_held ? "止まっている" : "流れている")} 速さ {_rate}");
    }

    // 前・次の不可の、BadLead 秒前 (曲の秒)
    private double? BadAt(int dir)
    {
        double at = _songT; var l = _replay!.Marks.Where(m => m.Result >= 2).Select(m => m.Time - _offset - BadLead).OrderBy(x => x).ToList();
        if (dir > 0) { foreach (double x in l) if (x > at + 0.1) return x; } else for (int i = l.Count - 1; i >= 0; i--) if (l[i] < at - 1) return l[i];
        return null;
    }

    // 曲の song 秒から、いまの速さで流しなおす。曲の音は、ふつうの速さのときだけ (仮)
    private void Anchor(double song, double real, double zero)
    {
        double now = Clock(); _t0 = now - song; _rateAt = now; _rateSong = song; Sfx.DropSong(); _cued.Clear();
        _tapped = _feed;
        if (_rate != 1) { _song.Pause(); return; }
        if (double.IsNaN(zero)) return;
        _zeroFrame = (long)Math.Round((real - zero - song) * AudioUtil.OutRate);
        if (_song.MoveTo(_zeroFrame)) return;
        _song.Dispose(); _song = new SongPlayer(_wave, _songVol); _song.Start(_zeroFrame);       // もう最後まで流れていたら、開きなおす
    }

    // はじめから、その所までを、いっぺんに叩きなおす (判定も点数も、その所のものになる)
    private void Seek(double song, double real, double zero)
    {
        song = Math.Clamp(song, 0, SongEnd - 0.05); double now = Clock(), t = song + _offset; var old = _lanes[0]; int s = _sides[0];
        var l = new EnsoLane(_assets, old.Chart, old.Course, s, 276, _charas[_charaNo[s]], old.Plate, old.Best, Opt(s)) { Sound = PlayCue };
        _lanes[0] = l; if (_lyricLane == old) _lyricLane = l;
        _simulating = true; _feed = 0; Feed(l, t, x => now - (t - x)); l.UpdateChara(t, now); _simulating = false;
        _songT = song; _bg?.Jump(_lanes, t); _kusudama?.Jump(t); _kusudama?.Update(t, now);
        if (!_held) Anchor(song, real, zero);
        if (Log) Console.WriteLine($"[replay] {song:0.00} 秒へ 点 {l.Score.Score} 良{l.Judge.Count[0]} 可{l.Judge.Count[1]} 不可{l.Judge.Count[2]} ({(Env.Now - real) * 1000:0.0}ms)");
    }

    // t までに叩いた分を、順番どおりに入れる。見逃しを調べた時刻も同じにするので、遊んだときと、まったく同じ判定になる
    private void Feed(EnsoLane l, double t, Func<double, double> at)
    {
        var hits = _replay!.Hits;
        for (; _feed < hits.Count && hits[_feed] is var h && h.T <= t && h.Seen <= t; _feed++)
        {
            if (_simulating) l.UpdateChara(h.T, at(h.T));
            l.Miss(h.Seen, at(h.Seen)); l.Press(h.Don, h.Left, h.T, at(h.T));
            if (!_simulating && _rate != 1) Sfx.PlayAt(HitSound(h.Don, _sides[0] == 1), 0, _seVol);
        }
        double seen = _feed < hits.Count ? Math.Min(t, hits[_feed].Seen) : t; l.Miss(seen, at(seen));
    }

    private void FeedReplay(double t, double now)
    {
        var hits = _replay!.Hits;
        if (_rate == 1)          // 打音は、少し先の分まで、鳴る時刻を決めて頼んでおく
            for (; _tapped < hits.Count && hits[_tapped].T < t + 0.25; _tapped++)
                if (hits[_tapped].T >= t - 0.1 && _zeroFrame != long.MinValue) Sfx.PlayAt(HitSound(hits[_tapped].Don, _sides[0] == 1), _zeroFrame + (long)Math.Round((hits[_tapped].T - _offset) * AudioUtil.OutRate), _seVol);
        Feed(_lanes[0], t, _ => now);
        if (Log && _feed == hits.Count && !_checked && t > _lanes[0].LastNote + 1)
        {
            _checked = true; var (l, h) = (_lanes[0], _replay.Info); bool same = l.Score.Score == h.Score && l.Judge.Count[0] == h.Good && l.Judge.Count[1] == h.Ok && l.Judge.Count[2] == h.Bad && l.Long.Total == h.Roll && l.Judge.MaxCombo == h.Combo;
            Console.WriteLine($"[replay] {(same ? "同じ" : "ちがう")} いま {l.Score.Score} 良{l.Judge.Count[0]} 可{l.Judge.Count[1]} 不可{l.Judge.Count[2]} 連打{l.Long.Total} コンボ{l.Judge.MaxCombo} / 記録 {h.Score} 良{h.Good} 可{h.Ok} 不可{h.Bad} 連打{h.Roll} コンボ{h.Combo}");
        }
    }
    private bool _checked;

    // 下の帯: 止まっている間と、操作してから少しの間だけ
    private void DrawReplay(GameContext ctx)
    {
        if (_replay == null || _export || _shownUntil < 0 || _fadeAt >= 0) return;
        float a = _held ? 1 : (float)Math.Clamp((_shownUntil - Env.Now) / 0.3, 0, 1); if (a <= 0) return;
        var sb = ctx.Sb; Gfx.Begin(sb); const int x = 60, w = 1800, y = 1000;
        sb.Draw(Gfx.Pixel, new Rectangle(0, 940, Gfx.W, 140), Color.Black * (0.75f * a));
        double all = Math.Max(1, SongEnd); float at = (float)Math.Clamp(_songT / all, 0, 1);
        sb.Draw(Gfx.Pixel, new Rectangle(x, y, w, 10), Color.White * (0.25f * a)); sb.Draw(Gfx.Pixel, new Rectangle(x, y, (int)(w * at), 10), Color.White * a);
        foreach (var m in _replay.Marks) if (m.Result >= 2) sb.Draw(Gfx.Pixel, new Rectangle(x + (int)(w * Math.Clamp((m.Time - _offset) / all, 0, 1)) - 1, y - 8, 3, 26), new Color(110, 160, 255) * a);
        sb.Draw(Gfx.Pixel, new Rectangle(x + (int)(w * at) - 4, y - 12, 8, 34), new Color(255, 214, 64) * a);
        var f = ctx.Fonts.Get(FontRole.Sub, 30); static string T(double v) => $"{(int)v / 60}:{(int)v % 60:00}";
        f.DrawText(sb, $"{(_held ? "一時停止" : "リプレイ")}   {T(Math.Max(0, _songT))} / {T(all)}   {_rate:0.##} 倍", new Vector2(x, 950), Color.White * a);
        const string help = "面 / Space 止める・流す    フチ 前・次の不可    ← → 5 秒    ↑↓ 速さ    Esc もどる"; var g = ctx.Fonts.Get(FontRole.Sub, 26);
        g.DrawText(sb, help, new Vector2(x + w - 60 - g.MeasureString(help).X, 1032), new Color(200, 200, 200) * a);
        sb.End();
    }
}
