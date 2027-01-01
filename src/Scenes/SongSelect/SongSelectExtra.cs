using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>選曲画面の、リプレイ (F7) と、マイフォルダ (曲検索の条件を取っておいたフォルダ)。</summary>
public sealed partial class SongSelectScene
{
    // ---------------------------------------------------------------- リプレイ。バーの画面だけ。開いている間も、見ている間も、タイマーは止めておく
    private ReplayList? _replays; private double _replayLast; private bool _watching;
    private bool UpdateReplays(GameContext ctx, double now)
    {
        if (_replays == null)
        {
            if (_phase != Phase.Idle || _ai != null || _search != null || _dress != null || _shop != null || _lanView != null || _back != null || _joinAt >= 0 || _timerAt < 0 || TimerValue(now) <= 0 || ctx.Input.Taken || !ctx.Input.Pressed(Keys.F7)) return false;
            if (!Array.Exists(PlayerSession.Sides, p => p is { Card: true })) return false;       // ゲストは、残らないので、開かない (仮)
            var it = _cur.Items[_cur.Sel]; _replays = new ReplayList(it.Kind == Kind.Song ? it.File : null); _replayLast = now; Sfx.Play(_dong); return true;
        }
        double dt = now - _replayLast; if (_timerStop < 0) _timerAt += dt;
        _replayLast = now;
        if (_watching)       // 幕が閉じる途中 (このあと、演奏画面にかわる)
        {
            _bgmGain = Math.Max(0, _bgmGain - (float)(dt / DemoPlayer.FadeSec)); if (_bgm != null) _bgm.Volume = _bgmGain;
            _hud.Update(); return true;
        }
        while (_edgeKeys != null && _edgeKeys.TryNext(out _, out _)) { }
        _hud.Update(); EnsureText(ctx, _cur); UpdateDemo(now);
        if (ctx.Input.Taken) return true;
        var r = _replays.Update(ctx.Input, PlayerSession.Uses(0), PlayerSession.Uses(1));
        if (_replays.Moved) Sfx.Play(_ka); if (_replays.Hit) Sfx.Play(_dong);
        if (r == ReplayList.Result.Close) { _replays = null; _skipAt = _edgeAt[0] = _edgeAt[1] = -10; Sfx.Play(_ka); }
        if (r is ReplayList.Result.Watch or ReplayList.Result.Export) Watch(ctx, _replays!.Picked!, _replays.PickedSide, r == ReplayList.Result.Export);
        if (r == ReplayList.Result.Battle) Battle(ctx, _replays!.Picked!, _replays.PickedSide);
        return true;
    }

    private (SongLibrary.SongInfo Song, int?[] Courses) LeaveList(Replay r, int side)
    {
        var song = SongLibrary.LoadSong(r.Tja!); var courses = new int?[2]; courses[side] = r.Info.Course;
        _watching = true; Sfx.Play(_dong); _demo.Stop(); _demoItem = null; Sfx.Stop(_voicePlaying); _voicePlaying = null; _edgeKeys?.Dispose(); _edgeKeys = null;
        return (song, courses);
    }
    private void Watch(GameContext ctx, Replay r, int side, bool export)
    {
        var (song, courses) = LeaveList(r, side);
        CharaSet.Prepare(ctx.Gd, new[] { PlayerSession.Sides[side]?.Chara ?? 0 }); EnsoBackground.Prepare(ctx.Gd, new[] { side });
        ctx.Scenes.StartTransition(new SongLoading(ctx, song.Title, song.Sub, c => c.Scenes.Change(new EnsoScene(c, r.Tja!, song.Wave, courses, this, BackFromReplay, _songNo, _reader.SongsPerPlay, BackFromReplay, replay: r, export: export), keep: true)));
    }
    // ゴースト対戦。ふつうの 1 曲として遊ぶ (曲数が進んで、記録も残る)。オプションを何も変えていなければ、そのリプレイのときのものにする (仮)
    private void Battle(GameContext ctx, Replay r, int side)
    {
        var (song, courses) = LeaveList(r, side); var o = PlayerSession.Options[side]; var h = r.Info;
        if (o.SpeedNo == 0 && !o.Doron && !o.Abekobe && o.Random == 0) { o.SpeedNo = h.Speed; o.Doron = h.Doron; o.Abekobe = h.Abekobe; o.Random = h.Random; }
        CharaSet.Prepare(ctx.Gd, new[] { PlayerSession.Sides[side]?.Chara ?? 0 }); PlayerSession.LastCourse[side] = h.Course;
        void Back(Action how) { _replays = null; _watching = false; how(); }
        ctx.Scenes.StartTransition(new SongLoading(ctx, song.Title, song.Sub, c => c.Scenes.Change(new EnsoScene(c, r.Tja!, song.Wave, courses, this, () => Back(NextSong), _songNo, _reader.SongsPerPlay, () => Back(BackToBars), foe: r), keep: true), last: _songNo >= _reader.SongsPerPlay, skip: EnsoScene.CanSkip(courses)));
    }
    // 見おわったら、一覧にもどる。曲数もタイマーも、進まない
    private void BackFromReplay() { _watching = false; _clearAt = -1; _clearSec = InFadeSec; }

    // ---------------------------------------------------------------- マイフォルダ
    private readonly Dictionary<Item, List<SongLibrary.SongInfo>> _mySongs = new();
    private IEnumerable<(int, string, string, string)> SearchFolders() => _folderItems.Select((x, i) => (i, x.Title, x.Dir, x.Genre)).Where(x => x.Dir != null).Select(x => (x.i, x.Title, x.Dir!, x.Genre));

    /// <summary>条件に合う曲。同じ曲は 1 つ。並びは、フォルダの順。</summary>
    private List<SongLibrary.SongInfo> MySongs(Item it)
    {
        if (_mySongs.TryGetValue(it, out var l)) return l;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return _mySongs[it] = SongSearch.Find(SearchFolders(), new[] { _records[it.MySide] }, it.My!.Query).FindAll(s => seen.Add(s.File));
    }

    // フォルダを足した・消したあと: リストを作りなおして、そのフォルダ (消したなら、いまの所) にもどる
    private void RefreshFolders(MyFolders.Entry? show, int near, double now)
    {
        var old = _folderItems; _folderItems = BuildFolders(null); _mySongs.Clear();
        var resume = new Dictionary<int, int>(_resume); _resume.Clear();
        foreach (var (i, at) in resume) if (i >= 0 && i < old.Length && old[i].My == null && Array.FindIndex(_folderItems, x => x.My == null && x.Title == old[i].Title && x.Dir == old[i].Dir) is >= 0 and var n) _resume[n] = at;
        _openIdx = show != null ? Math.Max(0, Array.FindIndex(_folderItems, x => x.My is { } m && m.Name == show.Name && m.Query == show.Query)) : Math.Clamp(near, 0, _folderItems.Length - 1);
        _cur.Dispose(); _cur = new Ring(_folderItems, _openIdx, true); SetBg(_cur.Items[_cur.Sel].Bg, now);
        Sfx.Stop(_voicePlaying); _voicePlaying = null; _voiced = _cur.Items[_cur.Sel]; _selAt = now;
    }

    // 検索の窓で、「フォルダにする」「消す」を決めた
    private void KeepSearch(SongSearch s, bool delete, bool second, double now)
    {
        var mine = s.Editing; int side = mine?.MySide ?? (PlayerSession.Sides[0] is { Card: true } && !(second && PlayerSession.Sides[1] is { Card: true }) ? 0 : 1);
        if (PlayerSession.Sides[side] is not { Card: true, CardNo: > 0 } who) return;
        var all = new MyFolders(who.CardNo); var old = mine == null ? null : all.List.Find(x => x.Name == mine.My!.Name && x.Query == mine.My.Query);
        if (delete) { if (old != null && all.Remove(old)) RefreshFolders(null, Array.FindIndex(_folderItems, x => x.My == mine!.My), now); return; }
        if (all.Put(s.FolderName, s.Text, old) is { } made) RefreshFolders(made, 0, now);
        if (VoiceLog) Console.WriteLine($"[myfolder] {s.FolderName} = {s.Text}");
    }
}
