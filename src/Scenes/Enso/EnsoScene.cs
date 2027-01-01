using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// 演奏画面。譜面が曲に合わせて流れ、叩いた時刻で判定する。
/// 時計は、音の機器の再生位置から作るので、曲・打音・音符がずれない。
/// </summary>
public sealed partial class EnsoScene : IScene
{
    private const double CurtainSec = 50 / 60.0;     // songloading の幕が開ききるまで
    private const double LeadSec = 1.0;              // 仮: 幕が開いてから、曲 (か譜面) が始まるまで
    private const double TailSec = 2.0, FadeSec = 1.8, AiFadeSec = 1.65, AiBlackSec = 0.9; private double FadeOut => _ai != null && _skip is not { Used: true } ? AiFadeSec : FadeSec;      // AIバトル演奏: 暗くなって、真っ黒のまま少し待って、リザルト (動画から)
        // 譜面が終わってから、暗くなりはじめるまで (仮。終わりの演出があれば、それが終わるまで) / 暗くなる時間 (動画から)

    public string DevName => _pause != null ? "pause" : _ai != null ? "ai" : _dan != null ? "dan" + _songNo : "enso";
    public double DevTime => _pause != null ? Env.Now - _pauseAt : _froze >= 0 ? _songT + Clock() - _froze : _songT;

    private readonly EnsoAssets _assets; private readonly List<EnsoLane> _lanes = new(); private readonly List<int> _sides = new();
    private readonly EnsoBackground? _bg; private readonly DanRun? _dan;       // _dan: 段位道場 (ふつうの演奏は null)。背景は、段位道場のものになる
    private readonly List<NamePlate> _plates = new(); private readonly SongHeader _header; private SongPlayer _song; private readonly IScene _back; private readonly Action _onBack; private readonly Action? _onQuit;
    private const float Cents2P = -20;               // 2P の打音の高さ (セント。100 = 半音)
    private readonly (float[]? Dong, float[]? Ka)[] _tone = new (float[]?, float[]?)[2];       // 打音 [左右の人]。2P の太鼓で遊ぶ人が「太鼓」なら、Cents2P だけ低い (1 人でも。AIバトル演奏で 1P に移った人も)
    private float[]? HitSound(bool don, bool side2) => don ? _tone[side2 ? 1 : 0].Dong : _tone[side2 ? 1 : 0].Ka;
    private static PlayOptions Options(int side) => DevOpt[side] ?? PlayerSession.Options[side];
    private static readonly PlayOptions?[] DevOpt = { PlayOptions.Dev(0), PlayOptions.Dev(1) };
    /// <summary>演奏スキップが使えるか: 1 人で、オプションを「する」にしている。</summary>
    public static bool CanSkip(int?[] courses) => (courses[0] == null) != (courses[1] == null) && Options(courses[0] != null ? 0 : 1).Skip;
    private readonly SkipView? _skip;
    private readonly double _offset, _length; private readonly float _seVol = 1;
    private readonly int[] _charaNo = new int[2];       // 左と右の、この曲のキャラの番号 (演奏中に F2 で変えても、リザルトまでは、始めたときのキャラ)
    private readonly Dictionary<int, CharaSet> _charas = new();       // キャラの番号ごと (2 人が同じキャラなら、同じものを使う)
    private double _t0 = double.NaN, _songT = -99, _openAt = -1, _fadeAt = -1, _logAt; private long _zeroFrame = long.MinValue;       // _t0: 曲の 0 秒の時刻、_zeroFrame: そのときの、機器のサンプルの番号
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";
    private static readonly double[] DevSkips = (Environment.GetEnvironmentVariable("MT_ENSOSKIP") ?? "").Split(',').Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0).ToArray();      // 開発用: 曲の途中から (マイナスなら、最後の音符の何秒前から)。段位道場は、「,」で 1 曲ずつ
    private readonly double _devSkip;

    /// <param name="courses">[左, 右] のコース。いない側は null。</param>
    /// <param name="songNo">このプレイの、何曲目か (songs 曲のうち)。</param>
    /// <param name="back">終わったら、もどる画面 (その前に onBack を呼ぶ)。</param>
    /// <param name="onQuit">ポーズから「選曲画面にもどる」を選んだとき、back にもどる前に呼ぶ (なければ onBack)。</param>
    /// <param name="replay">リプレイを見るとき (中身まで読んだもの)。</param>
    /// <param name="foe">ゴースト対戦: 相手のリプレイ (中身まで読んだもの)。1 人のときだけ。</param>
    /// <param name="export">リプレイを、録画しながら見る (操作はできない)。</param>
    /// <param name="from">最初からやりなおすとき: 前の演奏。読んであるキャラと背景を、そのまま使う。</param>
    public EnsoScene(GameContext ctx, string tja, string? wave, int?[] courses, IScene back, Action onBack, int songNo = 1, int songs = 3, Action? onQuit = null, EnsoScene? from = null, DanRun? dan = null, Replay? replay = null, Replay? foe = null, bool export = false)
    {
        _replay = replay; _foe = foe; _export = export; _dan = dan; _lan = dan == null && replay == null && courses[0] != null && courses[1] != null ? LanMatch.Current : null; _borrowed = _lan != null && !LanMatch.IsMine(tja);
        _back = back; _onBack = onBack; _onQuit = onQuit; _wave = wave; _retry = from != null;
        if (from != null) foreach (var (n, set) in from._charas) _charas[n] = set; _tja = tja; _courses = (int?[])courses.Clone();
        OptionIcons.Load(ctx.Gd); _assets = dan != null && from != null ? from._assets : new EnsoAssets(ctx.Gd); if (dan != null) _slept = dan.Slept;
        float vol = 1; var charts = new Chart?[2];
        bool pair = courses[0] is { } a && courses[1] == a;       // 双打譜面は、2 人が同じコースを選んだときだけ (仮)
        for (int s = 0; s < 2; s++)
        {
            if (courses[s] is not { } course) continue;
            Chart? c = null;
            try { c = Chart.Load(tja, course, pair ? _lan is { IsHost: false } ? 1 - s : s : replay?.Info.Part ?? foe?.Info.Part ?? -1); } catch (Exception e) { Console.WriteLine($"[enso] {tja} を読めませんでした ({e.Message})"); }
            charts[s] = c ?? new Chart(); _seed[s] = Opt(s).Random == 0 ? null : replay?.Info.Seed ?? SameSeed(Opt(s)) ?? Random.Shared.Next(); Opt(s).Apply(charts[s]!, _lan?.RandomOf(s) ?? (_seed[s] is { } seed ? new Random(seed) : null)); _tone[s] = TaikoTone.Get(Opt(s).Tone);
        }
        if (charts[0] is { } left && charts[1] is { } right) LoneKusudama(left, right);
        for (int s = 0; s < 2; s++)
        {
            if (courses[s] is not { } course || charts[s] is not { } c) continue;
            int no = PlayerSession.Sides[s]?.Chara ?? (int.TryParse(Environment.GetEnvironmentVariable("MT_CHARA"), out var dc) ? dc : 0);       // MT_CHARA=番号: 開発用
            _charaNo[s] = no;
            if (!_charas.TryGetValue(no, out var chara)) _charas[no] = chara = CharaSet.Take(ctx.Gd, no);
            chara.Need(c.Notes.Exists(n => n.Type == 7), c.Notes.Exists(n => n.Type == 9), c.Gogo.Count > 0); if (dan == null) chara.NeedResult(); else chara.NeedDan(false);
            NamePlate? plate = null;
            if (dan != null && from != null) _plates.AddRange(from._plates.FindAll(x => { plate = x; return true; }));
            else if (PlayerSession.Sides[s] is { } info) _plates.Add(plate = new NamePlate(ctx, info, s, two: courses[0] != null));
            if ((PlayerSession.Ai || foe != null) && dan == null && charts.Count(x => x != null) == 1) { foreach (var n in c.Notes) if (n.Type == 9) { n.Type = 7; n.Se = SeNotes.Balloon; } _aiView = new AiView(ctx, foe != null ? AiBattle.GhostName : PlayerNames.Ai); }      // AIバトル演奏: くすだまは、風船になる
            _lanes.Add(new EnsoLane(_assets, c, course, s, 276 + EnsoLane.Height * _lanes.Count, chara, plate, DevBest ?? (Options(s).Auto && dan == null && _aiView == null ? 0 : BestScores.Get(_borrowed ? 0 : CardNo(s), tja, course)), Opt(s), dan, _aiView)); _sides.Add(s);
            _offset = c.Offset; vol = c.SongVol; _seVol = c.SeVol; _length = Math.Max(_length, c.Length);
            if (Log) Console.WriteLine($"[enso] {Path.GetFileName(tja)} コース{course}{(c.Double ? $" 双打P{s + 1}" : "")} 音符 {c.Notes.Count} 小節線 {c.Bars.Count} 長さ {c.Length:0.00} OFFSET {c.Offset} 分岐 {c.HasBranch} ゴーゴー {string.Join(" ", c.Gogo)} long " + string.Join(" ", c.Notes.FindAll(n => !n.IsHit).ConvertAll(n => $"{n.Type}:{n.Time:0.00}-{n.End:0.00}x{n.Hits}")));
        }
        if (foe != null && _lanes.Count == 1) StartGhost(tja); else if (PlayerSession.Ai && dan == null && _lanes.Count == 1) StartAi(ctx, tja, charts[_sides[0]]!);
        if (_lanes.Count == 2) ShareKusudama(_lanes[0], _lanes[1]);
        if (_lanes.Exists(l => l.Chart.Notes.Exists(n => n.Type == 9))) _kusudama = new KusudamaView(ctx.Gd, _lanes) { Popped = () => PlayCue(null, EnsoSounds.Kusudama) };
        if (replay == null && CanSkip(courses)) _skip = new SkipView(ctx.Gd);
        CharaSet.DropPrepared();
        if (dan != null || _ai != null) { } else if (from != null) { _bg = from._bg; _bg?.Reset(); } else _bg = EnsoBackground.Take(ctx.Gd, _sides);
        string title = ""; _songNo = songNo; _songs = songs; try { var info = SongLibrary.LoadSong(tja); title = info.Title; _sub = info.Sub; } catch (Exception e) { Console.WriteLine($"[enso] 曲名を読めませんでした ({e.Message})"); }
        _titleText = title;
        var folder = SongLibrary.FolderOf(tja); _header = new SongHeader(ctx, title, dan != null ? dan.Course.Songs[dan.Index].Genre : _lan != null ? _lan.Genre : folder is { Genre.Length: > 0 } ? folder.Genre : folder?.Title ?? SongLibrary.DanSongs(_ => true).Find(x => x.File.Equals(System.IO.Path.GetFullPath(tja), System.StringComparison.OrdinalIgnoreCase)).Genre ?? "", songNo, songs);
        if (dan != null) _lanes[0].InLane = () => { dan.View.DrawTitle(_drawing!, dan, _header.Title, _sub, Clock()); dan.View.DrawDoors(_drawing!.Sb, dan, Clock()); };
        if (dan == null) foreach (var l in _lanes) if (Lyrics.For(tja, wave, l.Chart) is { Count: > 0 } words) { _lyric = new LyricView(words, _ai != null); _lyricLane = l; if (Log) Console.WriteLine($"[lyric] {words.Count} 行"); break; }       // 段位道場は、下に条件が出ているので、出さない (仮)
        _song = new SongPlayer(wave, vol); _songVol = vol;
        double skip = DevSkips[Math.Min(dan?.Index ?? 0, DevSkips.Length - 1)]; _devSkip = skip >= 0 ? skip : Math.Max(0, _lanes[0].LastNote - _offset + skip);
        int most = 0; foreach (var l in _lanes) { most = Math.Max(most, l.Chart.Notes.Count); l.Sound = PlayCue; }
        _sounds = new EnsoSounds(_sides.ToArray(), most);
        EnsoDev.KeyTest(); EnsoDev.KeyAt();
        if (!DevPlayed && dan == null && replay == null) foreach (int s in _sides) if (DevAuto || !_lanes[_sides.IndexOf(s)].IsAuto) RecentSongs.Add(_borrowed ? 0 : CardNo(s), tja);       // 始めた曲は、とちゅうでやめても入れる
        int low = PadKeys.Swap ? 0 : 1;
        if ((PadKeys.Swap || _sides.Contains(1)) && Options(low).Tone == 0) { float rate = MathF.Pow(2, Cents2P / 1200); _tone[low] = (Sfx.Repitch(_tone[low].Dong, rate), Sfx.Repitch(_tone[low].Ka, rate)); if (Log) Console.WriteLine($"[tone] {low + 1}P の打音を {Cents2P} セント"); }
        if (_lan != null) _lanes[0].Pressed = (don, left, t) => _lan.SendPlay((byte)((don ? 1 : 3) + (left ? 0 : 1)), t);       // 自分が叩いた分を、相手に送る
        StartRecording(pair);
        _keys = new KeyWatcher(Array.FindAll(PlayKeys, k => replay != null ? false : _lan != null ? DevAuto || !_lanes[0].IsAuto : _sides.IndexOf(Array.IndexOf(PlayKeys, k) / 4) is >= 0 and var at && (DevAuto || !_lanes[at].IsAuto)), k => { int p = Array.IndexOf(PlayKeys, k); Sfx.PlayAt(HitSound(p % 4 < 2, p >= 4 && _lan == null), 0, _seVol); });        // 打音は、判定を待たずに、すぐ鳴らす
    }

    // 自己ベスト: 曲を最後までやったら、カードの人だけ記録する (仮: クリアできなくても記録する)。開発用の機能を使ったときは、記録しない
    private readonly int _songNo, _songs; private readonly string _titleText; private readonly string _sub = ""; private GameContext? _drawing;

    // ---- AIバトル演奏: 上のレーンが人、下のレーンがAIどん ----
    private AiBattle? _ai; private AiView? _aiView; private EnsoLane? _aiLane; private double _aiEndAt = -1, _aiComboAt = -1, _aiDoneAt = double.MaxValue; private EndingView.Kind _aiCombo;
    private void StartAi(GameContext ctx, string tja, Chart mine)
    {
        var me = _lanes[0]; int course = me.Course; Chart c;
        try { c = Chart.Load(tja, course) ?? new Chart(); } catch { c = new Chart(); }
        for (int i = 0; i < c.Notes.Count && i < mine.Notes.Count; i++) { c.Notes[i].Type = mine.Notes[i].Type; c.Notes[i].Se = mine.Notes[i].Se; }       // あべこべ・ランダムも、人と同じ並び (仮)
        if (!_charas.TryGetValue(CharaFolder.AiDon, out var set)) _charas[CharaFolder.AiDon] = set = CharaSet.Take(ctx.Gd, CharaFolder.AiDon);
        set.Need(c.Notes.Exists(n => n.Type == 7), false, c.Gogo.Count > 0);
        _aiLane = new EnsoLane(_assets, c, course, 1, 276 + EnsoLane.Height, set, null, 0, me.Options, null, _aiView, me);
        me.LongHit = (don, left, t) => _aiLane.Press(don, left, t, Clock());
        _ai = new AiBattle(me, _aiLane, course, _offset);
    }
    // 最後の区間 → バトルの勝ち負け → (フルコンボ) → リザルト
    private void UpdateAi(double t, double now)
    {
        _ai!.Update(t, now); if (!_ai.Over) return;
        if (_aiEndAt < 0) { _aiEndAt = _ai.EndedAt + AiBattle.SectionSec; if (Log) Console.WriteLine($"[ai] バトル{(_ai.Result.Won ? "勝利" : "敗北")}"); }
        if (now < _aiEndAt) return;
        if (_aiComboAt < 0) { _aiComboAt = _aiEndAt + (_ai.Result.Won ? AiBattle.WinSec : AiBattle.LoseSec); }
        if (_aiDoneAt < double.MaxValue || now < _aiComboAt) return;
        _aiCombo = _lanes[0].StartCombo(); _aiDoneAt = now + (_aiCombo != EndingView.Kind.None ? AiBattle.ComboSec : 0);
    }

    // ---- 段位道場 ----
    /// <summary>段位道場を始める。3 曲を、1 曲ずつ、この画面でつないでいく (画像・キャラ・名札は、そのまま渡す)。</summary>
    public static EnsoScene Dan(GameContext ctx, DanCourse course, int side, IScene back, Action onBack) => Dan(ctx, new DanRun(course, new DanView(ctx.Gd)), side, back, onBack, null);
    private static EnsoScene Dan(GameContext ctx, DanRun run, int side, IScene back, Action onBack, EnsoScene? from)
    {
        var list = run.Course.Songs; double w = Env.Now;
        if (run.Movies.Length == 0) run.Movies = DanMovie.LoadAll(ctx.Gd, run.Course);
        if (Log) Console.WriteLine($"[dan] 映像を読む {(Env.Now - w) * 1000:0}ms");
        var s = list[run.Index]; var courses = new int?[2]; courses[side] = s.Course; string? wave = null;
        try { wave = SongLibrary.LoadSong(s.Tja).Wave; } catch (Exception e) { Console.WriteLine($"[dan] {s.Tja} を読めませんでした ({e.Message})"); }
        return new EnsoScene(ctx, s.Tja, wave, courses, back, onBack, run.Index + 1, run.Course.Songs.Count, null, from, run);
    }
    private const double DanInSec = 0.5, DanFirstDoor = 1.7, DanFirstSong = 3.7, DanSong = 2.2, DanMusicOut = 1.0;       // 黒から晴れる / 始まりから襖が開くまで / 襖が開いてから曲が始まるまで (1 曲め / あと) / 曲の余りを消す (仮)
    private double _danFrom = -1; private bool _danOpened, _danQuiet;
    private void UpdateDan(GameContext ctx, double t, double now)
    {
        var d = _dan!; var l = _lanes[0];
        d.Now = new DanRun.Stat(l.Judge.Count[0], l.Judge.Count[1], l.Judge.Count[2], l.Long.Total, l.Judge.MaxCombo, l.Score.Score - (d.Index > 0 ? d.Score : 0));
        d.Left = l.LastNote - t; if (t > l.LastNote + 0.15) { d.SongOver = true; if (d.Last) d.Over = true; }
        if (!_danOpened && now >= d.OpenAt) { _danOpened = true; if (d.Movie == null) d.View.PlayOpen(); }
        d.RollsLeft = 0; foreach (var n in l.Chart.Notes) if (n.Type is 5 or 6 && n.Time > t) d.RollsLeft += n.End - n.Time;
        if (d.CloseAt < 0 && d.Final) return;           // とちゅうで条件を落としたら、襖は閉まらず、この曲で終わる
        if (d.CloseAt < 0 && t >= l.LastNote + (d.NextMovie?.CloseAfter ?? DanView.CloseAfter)) { d.CloseAt = now; if (d.NextMovie is { } m) m.Begin(now + m.CoverSec); else { d.View.PlayClose(); d.NextExtra?.Begin(now); } if (Log) Console.WriteLine($"[dan] {d.Index + 1} 曲め 閉まる ゲージ {l.Gauge.Fine:0.0} スコア {l.Score.Score} コンボ {l.Judge.Combo} {d.Total}"); }
        if (d.CloseAt >= 0 && !_danQuiet && now >= d.CloseAt + (d.NextMovie?.MusicOutAfter ?? 0)) { _danQuiet = true; _song.FadeOut(DanMusicOut); }
        if (d.CloseAt < 0 || now < d.CloseAt + (d.NextMovie?.SwapAfter ?? Math.Min(DanView.SwapSec, d.NextExtra?.DoorOpenSec ?? 99)) || _out != Out.No) return;
        d.Points = l.Gauge.Fine; d.Score = l.Score.Score; d.Combo = l.Judge.Combo; d.MaxCombo = l.Judge.MaxCombo; d.Slept = _slept;
        double wait = d.NextMovie != null ? d.NextMovie.OpensAt : d.CloseAt + (d.NextExtra?.DoorOpenSec ?? DanView.WaitSec); d.Index++; d.CloseAt = -1; d.OpenAt = wait; d.Left = 999; d.SongOver = false;
        double w = Env.Now; _out = Out.Next; ctx.Scenes.Change(Dan(ctx, d, _sides[0], _back, _onBack, this));
        if (Log) Console.WriteLine($"[dan] {d.Index + 1} 曲めの用意 {(Env.Now - w) * 1000:0}ms");
    }
    private List<ResultInfo> Infos()
    {
        var r = new List<ResultInfo>();
        for (int i = 0; i < _lanes.Count; i++)
        {
            var l = _lanes[i]; int s = _sides[i];
            if (_lan?.PeerFinal is { } f && i == 1) { r.Add(new ResultInfo(s, _courses[s] ?? 0, l.Gauge, f.Score, 0, f.Good, f.Ok, f.Bad, f.Roll, f.Combo, _charas[_charaNo[s]], l.Plate) { Options = l.Options, Auto = l.IsAuto }); continue; }       // 相手の成績は、相手の PC の数字
            r.Add(new ResultInfo(s, _courses[s] ?? 0, l.Gauge, l.Score.Score, l.Best, l.Judge.Count[0], l.Judge.Count[1], l.Judge.Count[2], l.Long.Total, l.Judge.MaxCombo, _charas[_charaNo[s]], l.Plate) { Skipped = _skip is { Used: true }, Options = l.Options, Auto = l.IsAuto, Ai = _ai?.Result });
        }
        return r;
    }
    private readonly string _tja; private readonly int?[] _courses;
    private static readonly int? DevBest = int.TryParse(Environment.GetEnvironmentVariable("MT_BEST"), out var b) ? b : null;       // 開発用: ベストの点数を、これにする
    private static readonly bool DevPlayed = Environment.GetEnvironmentVariable("MT_SAVE") != "1" && new[] { "MT_AUTO", "MT_ENSO", "MT_ENSOPLAY", "MT_ENSOSKIP", "MT_SCORE", "MT_BEST", "MT_BRANCH" }.Any(x => Environment.GetEnvironmentVariable(x) != null);
    private static int CardNo(int side) => PlayerSession.Sides[side] is { Card: true } i ? i.CardNo : 0;
    private void SaveBest(List<ResultInfo> infos)
    {
        // どんメダルは、プレイの最後の曲 (3 曲設定なら 3 曲目) でだけ、いつも 5 枚。最後の曲がない LAN 対戦では、もらえない (仮)。称号は、.tja に書いてあって、はじめて取ったときだけ。演奏スキップと自動演奏では、もらえない (仮)
        if (!DevPlayed && _skip is not { Used: true }) for (int i = 0; i < infos.Count; i++) if (!infos[i].Auto || DevAuto) infos[i] = infos[i] with { Reward = Rewards.Award(_sides[i], _tja, _courses[_sides[i]] ?? 0, infos[i].Crown, !_borrowed && _ai == null, _songNo >= _songs) };
        if (DevPlayed && infos[0].Ai is { } dev && int.TryParse(Environment.GetEnvironmentVariable("MT_AITOTAL"), out int dt)) dev.Total = dt;        // 開発用: 勝利数の板を出す (記録はしない)
        if (!DevPlayed && infos[0].Ai is { Ghost: false } ai) ai.Total = AiRecords.Put(CardNo(_sides[0]), _tja, _courses[_sides[0]] ?? 0, ai);        // 演奏スキップなら、全部の区間が負け
        if (DevPlayed || _skip is { Used: true }) return;            // 演奏スキップで終わったら、記録しない
        for (int i = 0; i < _lanes.Count; i++) if (!infos[i].Auto || DevAuto) BestScores.Put(_borrowed ? 0 : CardNo(_sides[i]), _tja, _courses[_sides[i]] ?? 0, infos[i].Score, infos[i].Crown + 1);
        SaveReplays(infos);
    }

    // くすだまは 2 人で割るもの。相手の譜面の同じところに、くすだまがなければ、風船に置きかえる
    private static void LoneKusudama(Chart a, Chart b)
    {
        var x = a.Notes.FindAll(n => n.Type == 9); var y = b.Notes.FindAll(n => n.Type == 9);
        Swap(x, y); Swap(y, x);

        static void Swap(List<Note> mine, List<Note> other)
        {
            var lone = mine.FindAll(n => !other.Exists(o => o.Time < n.End && n.Time < o.End));
            foreach (var n in lone) { n.Type = 7; n.Se = SeNotes.Balloon; }
            mine.RemoveAll(lone.Contains);
        }
    }

    // 2 人で 1 つのくすだま。仮: 割れるまでの打数は、2 人の分を足したもの
    private static void ShareKusudama(EnsoLane a, EnsoLane b)
    {
        foreach (var n in a.Chart.Notes)
        {
            if (n.Type != 9) continue;
            var s = a.Long.Of(n); bool first = true;
            foreach (var o in b.Chart.Notes)
                if (o.Type == 9 && o.Time < n.End && n.Time < o.End) { if (first) s.Need += Math.Max(1, o.Hits); first = false; b.Long.Share(o, s); }
        }
    }
    private readonly KusudamaView? _kusudama; private readonly LyricView? _lyric; private EnsoLane? _lyricLane;

    // 声と、終わりの音。2 人が同じ終わり方なら、同じ音は 1 回だけ
    private readonly EnsoSounds _sounds; private readonly HashSet<(double, string)> _cued = new();
    private void PlayCue(double? at, string file)
    {
        if (at is { } when && !_cued.Add((Math.Round(when, 2), file))) return;
        if (Quiet) return;
        if (at == null && _devSkip > 0 && _songT < _devSkip) return;          // 開発用: 飛ばした分は鳴らさない
        var s = _sounds.Get(file);
        if (Log) Console.WriteLine($"[cue] {file} {(at is { } w ? w.ToString("0.000") : $"すぐ (曲 {_songT:0.00})")} {(s == null ? "ファイルなし" : "")}");
        Sfx.PlayAt(s, at is { } a && _zeroFrame != long.MinValue ? _zeroFrame + (long)Math.Round((a - _offset) * AudioUtil.OutRate) : 0);
    }

    // ---- ポーズ (Esc)。止めているあいだは、この画面の時計 (Clock) が止まる。再開したら、止めていた分だけ、曲と、時刻を決めて鳴らす音を、後ろへずらす ----
    private const double LeaveSec = 0.25;            // 仮: やりなおす・選曲にもどるときの、黒フェード
    private enum Out { No, Result, Retry, Quit, Next }       // Next: 段位道場の、次の曲へ
    private Out _out; private readonly string? _wave; private readonly bool _retry; private double _clearAt = -1;
    private PauseMenu? _pause; private double _pauseAt, _slept, _leaveAt = -1; private PauseMenu.Choice _leave;
    private double Clock() => (_pause != null || _held ? _pauseAt : Env.Now) - _slept;

    private void UpdatePause(GameContext ctx)
    {
        if (_leaveAt >= 0) { if (Env.Now - _leaveAt >= LeaveSec + 0.05 && _out == Out.No) Leave(ctx); return; }
        if (ctx.Input.Taken) return;
        var c = _pause!.Update(ctx.Input, _sides.Contains(0), _sides.Contains(1), don => Sfx.Play(HitSound(don, _sides.Count > 0 && _sides[0] == 1)));
        if (c == PauseMenu.Choice.None) return;
        if (Log) Console.WriteLine($"[pause] {c} 曲 {_songT:0.000}");
        if (c != PauseMenu.Choice.Resume) { _leave = c; _leaveAt = Env.Now; return; }
        double sec = Env.Now - _pauseAt; long frames = (long)Math.Round(sec * AudioUtil.OutRate);
        _slept += sec; _pause = null; if (_zeroFrame != long.MinValue) _zeroFrame += frames;
        _song.Resume(frames); Sfx.ResumeSong(frames);
        while (_keys.TryNext(out _, out _)) { }
        _keys.Paused = false;
    }

    private void Leave(GameContext ctx)
    {
        Sfx.DropSong();
        if (_leave == PauseMenu.Choice.Restart && _dan != null) { _out = Out.Retry; _dan.DropMovies(); ctx.Scenes.Change(Dan(ctx, new DanRun(_dan.Course, _dan.View) { Slept = _slept }, _sides[0], _back, _onBack, this)); }       // 段位道場は、1 曲めから (仮)
        else if (_leave == PauseMenu.Choice.Restart) { _out = Out.Retry; ctx.Scenes.Change(new EnsoScene(ctx, _tja, _wave, _courses, _back, _onBack, _songNo, _songs, _onQuit, this, foe: _foe)); }
        else { _out = Out.Quit; (_onQuit ?? _onBack)(); ctx.Scenes.Change(_back); }
    }

    public void Update(GameContext ctx)
    {
        if (_lan != null && UpdateLan(ctx)) return;
        double real = Env.Now, zero = Sfx.StreamZero();
        if (_replay != null && UpdateReplay(ctx, real, zero)) return;
        if (_lan == null && _replay == null && _pause == null && _openAt >= 0 && Clock() >= _openAt && _fadeAt < 0 && _skip is not { Used: true } && !ctx.Input.Taken && ctx.Input.Pressed(Keys.Escape))
        {
            _pauseAt = real; _pause = new PauseMenu(); _keys.Paused = true; _song.Pause(); Sfx.PauseSong();
            if (Log) Console.WriteLine($"[pause] 開く 曲 {_songT:0.000}");
            return;
        }
        if (_pause != null) { UpdatePause(ctx); return; }
        double now = Clock();
        if (_skip is { Used: true }) { UpdateSkipped(ctx, now); return; }
        if (_dan != null && _openAt < 0)
        {
            if (_danFrom < 0) _danFrom = _dan.Index == 0 ? now : -9;
            if (_dan.OpenAt < 0) { _dan.OpenAt = now + DanFirstDoor; if (_dan.Movie is { } m) { m.Begin(now); _dan.OpenAt = m.OpensAt; } if (_dan.Extra is { } x) { x.Begin(now); _dan.OpenAt = now + (x.DoorOpenSec ?? DanFirstDoor); } }
            _openAt = _dan.OpenAt; _t0 = _openAt + (_dan.Movie != null ? _dan.Movie.SongAfter(_dan.Index == 0) : _dan.Index == 0 ? DanFirstSong : DanSong) - Math.Min(0, -_offset) - _devSkip;
        }
        if (_openAt < 0) _openAt = now + CurtainSec;
        if (double.IsNaN(_t0)) _t0 = now + CurtainSec + LeadSec - Math.Min(0, -_offset) - _devSkip;       // 曲の頭と譜面の頭の、早いほうが、LeadSec のあとに来る
        if (_zeroFrame == long.MinValue && !double.IsNaN(zero) && now >= _t0 + _devSkip - 0.6)
        {
            _zeroFrame = (long)Math.Round((_t0 + _slept - zero) * AudioUtil.OutRate);
            _song.Start(_zeroFrame);
        }
        _songT = _rate != 1 ? _rateSong + (now - _rateAt) * _rate : _zeroFrame != long.MinValue && !double.IsNaN(zero) ? real - zero - _zeroFrame / (double)AudioUtil.OutRate : now - _t0;
        double t = _songT + _offset;         // 譜面の時刻
        foreach (var c in _charas.Values) c.Pump();
        _bg?.Update(_lanes, t, now, _openAt);
        foreach (var l in _lanes) l.UpdateChara(t, now); _aiLane?.UpdateChara(t, now);
        if (Log && now - _logAt > 1) { _logAt = now; Console.WriteLine($"[enso] 曲 {_songT:0.000} 時計との差 {(_songT - (now - _t0)) * 1000:0.0}ms 音の遅れ {(Sfx.Written / (double)AudioUtil.OutRate - (real - zero)) * 1000:0}ms 曲の音 {_song.TakePeak():0.00} " + string.Join(" / ", _lanes.ConvertAll(l => $"良{l.Judge.Count[0]} 可{l.Judge.Count[1]} 不可{l.Judge.Count[2]} 魂{l.Gauge.Points} 点{l.Score.Score} 連打{l.Long.Total} 平均ずれ{(l.Judge.DiffCount > 0 ? l.Judge.DiffSum / l.Judge.DiffCount * 1000 : 0):0.0}ms"))); }

        if (_replay != null) FeedReplay(t, now);
        for (int i = 0; i < _lanes.Count; i++) if (_replay == null && _lanes[i].IsAuto && !(_lan != null && i == 1)) { bool side2 = _sides[i] == 1; _lanes[i].Auto(t, now, (at, don) =>
            {
                if (at < t - 0.1) return;        // 途中から始めたときの、過ぎた音符
                if (_zeroFrame != long.MinValue) Sfx.PlayAt(HitSound(don, side2), _zeroFrame + (long)Math.Round((at - _offset) * AudioUtil.OutRate), _seVol);
            }); }
        while (_keys.TryNext(out var k, out double at))
        {
            if (Log) Console.WriteLine($"[key] {k} {at:0.000} 届くまで {(real - at) * 1000:0.0}ms");
            _skip?.Cancel(now);
            int p = Array.IndexOf(PlayKeys, k); bool rightTaiko = p >= 4 && _lan == null; p %= 4;        // 押した時刻を、譜面の時刻に直して判定する
            for (int i = 0; i < _lanes.Count; i++)
                if ((_sides[i] == 1) == rightTaiko) _lanes[i].Press(p < 2, p % 2 == 0, t - (real - at), now);
        }
        if (DevPlay != null && _replay == null) foreach (var l in _lanes) if (_lan == null || l == _lanes[0]) DevHit(l, t, now);
        if (_foe != null) FeedRival(t, now); else _ai?.Play(t, now);
        if (_lan != null) { _lanes[0].Miss(t, now); _lan.SendPlay(0, t); LanRival(t, now); }
        else if (_replay == null) foreach (var l in _lanes) l.Miss(t, now);
        if (_ai != null) { if (_foe == null) _aiLane!.Miss(t, now); UpdateAi(t, now); }
        _kusudama?.Update(t, now);
        if (_dan != null) { UpdateDan(ctx, t, now); if (_dan.CloseAt >= 0 || _out != Out.No) return; }       // 襖が閉まりはじめたら、演奏スキップも効かない
        if (_skip != null && now >= _openAt && t < _length && !ctx.Input.Taken)       // 譜面が終わったら、もう減らない (仮)
        {
            bool right = _sides[0] == 0;                    // 使っていない側のフチ
            if (ctx.Input.Pressed(right ? Pad.KaL2 : Pad.KaL)) _skip.Hit(0, now);
            if (ctx.Input.Pressed(right ? Pad.KaR2 : Pad.KaR)) _skip.Hit(1, now);
            _skip.Update(now);
            if (_skip.Used) { _ai?.Forfeit(); _froze = now; _keys.Paused = true; _song.Pause(); Sfx.DropSong(); if (Log) Console.WriteLine($"[skip] 曲 {_songT:0.000}"); return; }
        }
        if (_dan is { Final: false }) return;

        if (_ai != null) { if (_fadeAt < 0 && now >= _aiDoneAt) { _fadeAt = now; _song.FadeOut(FadeOut); } }
        else if (_fadeAt < 0 && t >= _length + TailSec && _lanes.TrueForAll(l => t >= l.EndsAt) && (_lan == null || LanOver(now))) { _fadeAt = now; _song.FadeOut(FadeSec); }
        ToResult(ctx, now);
    }

    // 演奏スキップを使ったあと: レーンは止まったまま。背景だけ動く
    private double _froze = -1;
    private void UpdateSkipped(GameContext ctx, double now)
    {
        _bg?.Update(_lanes, _songT + _offset, now, _openAt);
        if (_fadeAt < 0 && _skip!.Over(now)) _fadeAt = now;
        ToResult(ctx, now);
    }

    private void ToResult(GameContext ctx, double now)
    {
        if (_fadeAt >= 0 && !_keys.Paused) { _keys.Paused = true; if (Log) Console.WriteLine($"[fade] {Env.Now:0.000}"); }        // リザルトへのフェードの間は、太鼓のキーは効かない (音も鳴らない)
        if (_dan != null && _fadeAt >= 0 && now - _fadeAt >= FadeSec && _out == Out.No)
        {
            bool skipped = _skip is { Used: true }; _dan.Skipped = skipped;       // 演奏スキップ: 残りの曲はやらずに、不合格のリザルトへ。記録しない
            _out = Out.Result; if (Log) Console.WriteLine($"[dan] 終わり 判定 {_dan.Verdict(_lanes[0].Gauge.Fine)} (0 不合格 1 赤 2 金) ゲージ {_lanes[0].Gauge.Fine:0.0} スコア {_lanes[0].Score.Score} {_dan.Total}");
            double points = _lanes[0].Gauge.Fine; int side = _sides[0], card = CardNo(side); var i = Infos()[0]; var rec = new DanRecords(card);
            bool best = _dan.Course.Plate < 19 && _dan.Mark(points) > 0 && _dan.Course.Plate > rec.Highest(); if (!DevPlayed && !skipped) rec.Put(_dan, points);
            foreach (var o in PlayerSession.Options) o.Reset();       // 段位道場は、3 曲で 1 回
            ctx.Scenes.Change(new DanResultScene(ctx, _dan, points, side, i.Chara, i.Plate!, best, _back)); return;
        }
        if (_replay != null) { if (_fadeAt >= 0 && now - _fadeAt >= FadeOut && _out == Out.No) { _leave = PauseMenu.Choice.Quit; Leave(ctx); } return; }       // リプレイは、リザルトには行かずに、もどる
        if (_fadeAt >= 0 && now - _fadeAt >= FadeOut + (_ai != null && _skip is not { Used: true } ? AiBlackSec : 0) && _out == Out.No) { _out = Out.Result; var infos = Infos(); SaveBest(infos); ctx.Scenes.Change(new ResultScene(ctx, infos, _titleText, _songNo, _songs, _back, _onBack)); }
    }

    // 左ドン・右ドン・左カッ・右カッ: 1P は F J D K、2P は V N C M。1 人でも、入っている側のキーだけ (音も、判定も)
    private static readonly Pad[] PlayKeys = { Pad.DonL, Pad.DonR, Pad.KaL, Pad.KaR, Pad.DonL2, Pad.DonR2, Pad.KaL2, Pad.KaR2 };
    private readonly KeyWatcher _keys;

    // 開発用: MT_AUTO=1 オート / MT_ENSOPLAY="0,30,-60,72,miss" 音符を順に、このずれ (ms) で叩く
    public static readonly bool DevAuto = Environment.GetEnvironmentVariable("MT_AUTO") == "1";
    private static readonly string[]? DevPlay = Environment.GetEnvironmentVariable("MT_ENSOPLAY")?.Split(',');
    private readonly Dictionary<EnsoLane, int> _devNext = new();
    private void DevHit(EnsoLane l, double t, double now)
    {
        var notes = l.Hits; _devNext.TryGetValue(l, out int i);
        for (; i < notes.Count; i++)
        {
            string d = DevPlay![i % DevPlay.Length]; if (d == "miss") { if (notes[i].Time > t) break; continue; }
            double at = notes[i].Time + double.Parse(d, CultureInfo.InvariantCulture) / 1000; if (at > t) break;
            l.Press(notes[i].Type is 1 or 3, i % 2 == 0, at, now);
        }
        _devNext[l] = i;
    }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; double now = Clock(), t = _songT + _offset; _drawing = ctx;
        Gfx.Begin(sb);
        sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), new Color(90, 90, 90));       // 背景の素材がないとき
        _bg?.Draw(sb, now); _bg?.DrawDancers(sb); if (_ai != null) _aiView!.DrawBack(sb, _ai, _lanes[0].Chara, _aiLane!.Chara, now, _retry ? 9 : now - _openAt, _aiEndAt >= 0 ? AiView.OverTime(now - _aiEndAt) : -1); if (_dan != null) { _dan.View.DrawBack(sb, now); _dan.View.DrawInfo(ctx, _dan, now); }       // スプラッシュは、踊り子と下の帯より前 (連番から)
        double real = now; if (_froze >= 0) now = _froze;
        foreach (var l in _lanes) l.DrawBehind(sb, splash: _lanes.Count == 1 && _dan == null && _ai == null, now);       // スプラッシュ: 2 人プレイは、下もレーンなので出さない (仮)
        foreach (var l in _lanes) l.Draw(ctx, t, now); if (_ai != null) { _aiLane!.Draw(ctx, t, now); _aiView!.DrawFront(sb, _ai, t, now); _lanes[0].DrawRank(sb, now); }
        sb.End();
        _aiLane?.DrawFront(ctx, now); foreach (var l in _lanes) l.DrawFront(ctx, now);
        if (_lyric != null && Settings.Current.ShowLyrics) { Gfx.Begin(sb); _lyric.Draw(ctx, _songT, x => _lyricLane!.Playing(x + _offset)); sb.End(); }       // 飛んでいく音符より前
        _kusudama?.Draw(sb, now);
        Gfx.Begin(sb);
        if (_ai != null && _aiEndAt >= 0 && now >= _aiEndAt && !_ai.Result.Won && _aiCombo == EndingView.Kind.None) _aiView!.DrawLoseDim(sb, AiView.OverTime(now - _aiEndAt));
        if (_dan == null || DanView.ShowHeader(_dan, now)) { if (_ai != null) _header.Draw(sb, now, -19, 920); else _header.Draw(sb, now); }       // AIバトル演奏は右下 (動画から)             // 曲名は、飛んでいく音符より前
        if (_ai != null && _aiEndAt >= 0) { if (_aiCombo == EndingView.Kind.None) _aiView!.DrawEnding(sb, _ai.Result.Won, AiView.OverTime(now - _aiEndAt), now); if (_aiCombo != EndingView.Kind.None) _aiView!.DrawCombo(sb, _aiCombo == EndingView.Kind.Donderful, now - _aiComboAt, now); }
        now = real; _skip?.Draw(sb, now);
        if (_fadeAt >= 0) Gfx.FillBlack(sb, (float)((now - _fadeAt) / FadeOut));
        if (_dan != null) { _dan.Movie?.Draw(sb, now); _dan.NextMovie?.Draw(sb, now); _dan.Extra?.Draw(sb, now); _dan.NextExtra?.Draw(sb, now); if (_dan.Index == 0 && _dan.Movie == null && now - _danFrom < DanInSec) Gfx.FillBlack(sb, _danFrom < 0 ? 1 : (float)(1 - (now - _danFrom) / DanInSec)); }
        else if (_retry) { if (_clearAt < 0) _clearAt = now; Gfx.FillBlack(sb, (float)(1 - (now - _clearAt) / LeaveSec)); }       // やりなおしは、黒から晴れる
        sb.End();
        DrawGhost(ctx, t); DrawReplay(ctx);
        _lanMenu?.Draw(ctx);
        if (_pause == null && _leaveAt < 0) return;
        _pause?.Draw(ctx);
        if (_leaveAt >= 0) { Gfx.Begin(sb); Gfx.FillBlack(sb, (float)((Env.Now - _leaveAt) / LeaveSec)); sb.End(); }
    }

    public void Dispose()
    {
        _keys.Dispose(); _song.Dispose(); _header.Dispose(); _kusudama?.Dispose(); _skip?.Dispose(); _aiView?.Dispose(); if (_out == Out.Result && _charas.Remove(CharaFolder.AiDon, out var aiSet)) aiSet.Dispose();
        if (_dan != null && (_out == Out.Next || _out == Out.Retry)) return;                          // 段位道場: 画像もキャラも名札も、次の曲 (やりなおし) に渡す
        _assets.Dispose(); _dan?.View.Dispose(); _dan?.DropMovies();
        if (_out != Out.Retry) _bg?.Dispose();                                                             // やりなおすときは、背景とキャラを、次の演奏に渡す
        if (_out != Out.Result) foreach (var p in _plates) p.Dispose();                                   // 名札とキャラは、リザルトに渡す
        if (_out is Out.No or Out.Quit) foreach (var c in _charas.Values) c.Dispose();
        if (_out == Out.No) _back.Dispose();
    }

}
