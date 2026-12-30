using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 襖のかわりに、曲の前に流す演出。スキンではなく、段位のフォルダに入れる: (dan.json のあるフォルダ)/ChangeEffect/(演出の名前)/
///   Config.json   どの曲の前か (transitionIndex: -1 = 1 曲めの前 / 0 = 1 → 2 曲め / 1 = 2 → 3 曲め) と、時刻
///   Anime.aup2    演奏画面の上に重ねて再生する (十段の、画面が割れる演出)。titleFadeStartMs で、次の曲の画面に替わる
///   movie.mp4     Anime.aup2 がないとき、全画面で流す (達人)。あれば sound.ogg (.wav) も。番号の .png は、そのコマ (1/60 秒) を置きかえる絵で、透けたところに演奏画面が見える
/// playDefaultScreen が true なら、ふつうの襖のまま、その上に Anime.aup2 を重ねる。演出がない曲は、ふつうの襖だけ。暗くなる速さや間隔は、達人と十段の録画を測ったもの。
/// </summary>
public sealed class DanMovie : IDisposable
{
    private readonly VideoClip? _clip; private readonly AupAnimation? _aup; private readonly float[]? _sound; private readonly SortedList<int, Texture2D> _still = new();
    private readonly bool _white; private double _at = -1; private bool _started, _heard; private readonly Cues _cue;

    /// <summary>Config.json の時刻 (秒)。0 = 切り替わりはじめ (仮)。Anime.aup2 のときだけ使う。書いていないものは、十段の録画の値 (襖のときは、いつもの襖の時刻)。</summary>
    private readonly record struct Cues(bool Default, double Effect, double? PanelSet, double? TitleSet, double TitleIn, double TitleShow, double? OldTitleSet, double Note)
    {
        public static Cues Read(JsonElement r)
        {
            return new Cues(r.TryGetProperty("playDefaultScreen", out var d) && d.ValueKind == JsonValueKind.True, Sec("effectStartMs") ?? 0, Sec("conditionPanelChangeMs"), Sec("titleFadeStartMs"),
                Sec("titleFadeInDurationMs") ?? 0, Sec("titleDisplayDurationMs") ?? 3.8, Sec("previousTitleHideMs"), Sec("nextNoteHitMs") ?? 0);
            double? Sec(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? Math.Max(0, v.GetDouble() / 1000) : null;
        }
        public double Title => TitleSet ?? 5.55;
        public double Panel => PanelSet ?? Title + 2.295;
        public double OldTitle => OldTitleSet ?? Title;
    }

    private DanMovie(AupAnimation aup, Cues cue)
    {
        _aup = aup; _cue = cue; if (aup.Sounds.Count > 0 && Skin.Exists(aup.Sounds[0].File)) _sound = Sfx.Load(aup.Sounds[0].File);
    }
    private DanMovie(VideoClip clip, string dir, GraphicsDevice gd)
    {
        _clip = clip; _white = clip.StartsWhite;
        foreach (var f in new[] { "sound.ogg", "sound.wav" }) if (_sound == null && Skin.Exists(Path.Combine(dir, f))) _sound = Sfx.Load(Path.Combine(dir, f));
        foreach (var p in Skin.GetFiles(dir, "*.png")) if (int.TryParse(Path.GetFileNameWithoutExtension(p), out int n)) _still[n] = Gfx.LoadTexture(gd, p);
    }

    /// <summary>段位のフォルダの ChangeEffect を全部読む。[n] = n + 1 曲めの前に流すもの (なければ null)。</summary>
    public static DanMovie?[] LoadAll(GraphicsDevice gd, DanCourse course)
    {
        var all = new DanMovie?[course.Songs.Count]; var root = Path.Combine(Path.GetDirectoryName(course.File) ?? "", "ChangeEffect"); if (!Skin.DirExists(root)) return all;
        foreach (var dir in Skin.GetDirs(root))
        {
            string name = Path.GetFileName(dir), config = Path.Combine(dir, "Config.json");
            try
            {
                if (!Skin.Exists(config)) { Console.WriteLine($"[dan] ChangeEffect/{name}: Config.json がありません"); continue; }
                using var doc = JsonDocument.Parse(SongLibrary.ReadText(config), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); var r = doc.RootElement;
                if (!r.TryGetProperty("transitionIndex", out var v) || !v.TryGetInt32(out int i) || ++i < 0 || i >= all.Length) { Console.WriteLine($"[dan] ChangeEffect/{name}: transitionIndex が正しくありません"); continue; }
                if (all[i] != null) { Console.WriteLine($"[dan] ChangeEffect/{name}: 同じ transitionIndex の演出が、もうあります"); continue; }
                all[i] = Load(gd, dir, Cues.Read(r)); if (all[i] == null) Console.WriteLine($"[dan] ChangeEffect/{name}: Anime.aup2 も movie.mp4 も読めませんでした");
            }
            catch (Exception e) { Console.WriteLine($"[dan] ChangeEffect/{name} を読めませんでした ({e.Message})"); }
        }
        return all;
    }
    private static DanMovie? Load(GraphicsDevice gd, string dir, Cues cue)
    {
        if (AupAnimation.Load(gd, Path.Combine(dir, "Anime.aup2")) is { } aup) return new DanMovie(aup, cue);
        if (!Skin.Exists(Path.Combine(dir, "movie.mp4"))) return null;
        var clip = VideoClip.Load(gd, Path.Combine(dir, "movie.mp4"), "dan"); return clip == null ? null : new DanMovie(clip, dir, gd);
    }

    /// <summary>前の曲の最後の音符から、画面がかくれはじめるまでと、かくれきるまで。白から始まる映像は、白く、ゆっくり。</summary>
    public double CloseAfter => Overlay ? 0.235 : _white ? 3.0 : 2.05;
    public double CoverSec => Overlay ? 0 : _white ? 0.97 : 0.52;
    private double ClearSec => _white ? 0.1 : 0.3;         // 終わってから、演奏画面が見えてくる時間
    private double Length => _still.Count > 0 ? (_still.Keys[^1] + 1) / 60.0 : _clip?.Duration ?? 0;

    /// <summary>ふつうの襖に重ねるだけの演出 (playDefaultScreen) か。</summary>
    public bool WithDoors => _aup != null && _cue.Default;
    /// <summary>襖に重ねる演出: 切り替わりはじめから、襖が開いて次の曲名が出るまで・条件が替わりはじめる時刻 (書いていなければ、いつもどおり)。</summary>
    public double? DoorOpenSec => _cue.TitleSet;
    public double? DoorPanelAt => _cue.PanelSet is { } p ? _at + p : null;
    /// <summary>重ねる演出: 次の曲の音符が見えはじめる時刻。</summary>
    public double NotesAt => Overlay ? _at + _cue.Note : -1;
    /// <summary>演奏画面に重ねる演出 (Anime.aup2) か。</summary>
    public bool Overlay => _aup != null;
    /// <summary>重ねる演出: 次の曲の画面に替わる時刻、1 曲ごとの条件が替わりはじめる時刻、前の曲名を消すまで (切り替わりはじめから)。</summary>
    public double SwapAt => _at + _cue.Title;
    public double PanelAt => _at + _cue.Panel;
    public double OldTitleSec => _cue.OldTitle;
    /// <summary>重ねる演出: レーンの真ん中の曲名の濃さ。</summary>
    public float TitleAlpha(double now, double fade) { double u = now - SwapAt; return (float)Math.Min(_cue.TitleIn <= 0 ? 1 : Math.Clamp(u / _cue.TitleIn, 0, 1), 1 - Math.Clamp((u - _cue.TitleIn - _cue.TitleShow) / fade, 0, 1)); }
    /// <summary>隠れはじめてから、中で次の曲に替わるまで。</summary>
    public double SwapAfter => Overlay ? _cue.Title : CoverSec + 0.1;
    /// <summary>次の曲の始まり (襖なら、開くとき) にあたる時刻。映像は終わる少し前、重ねる演出は、次の曲の画面に替わったあと。</summary>
    public double OpensAt => Overlay ? SwapAt + 1.55 : _at + Length - 0.15;
    /// <summary>OpensAt から、曲が始まるまで。</summary>
    public double SongAfter(bool first) => Overlay ? 3.45 : first ? 4.3 : 2.7;
    /// <summary>隠れはじめてから、前の曲の余りを消しはじめるまで。重ねる演出は、次の曲に替わる 1 秒前から (仮)。</summary>
    public double MusicOutAfter => Overlay ? Math.Max(0, _cue.Title - 1) : 0;

    /// <summary>at = 映像が始まる時刻 (その前の CoverSec 秒で、画面がかくれる)。重ねる演出は、切り替わりはじめる時刻。</summary>
    public void Begin(double at) => _at = at;
    public void Draw(SpriteBatch sb, double now)
    {
        if (_at < 0) return; double u = now - _at;
        if (_aup != null)
        {
            u -= _cue.Effect; if (u < 0) return;
            if (!_heard) { _heard = true; if (_sound != null) Sfx.PlayAt(_sound, 1); }
            _aup.DrawFrame(sb, Vector2.Zero, (int)(u * _aup.Rate + 1e-6)); return;
        }
        if (_clip == null) return;
        if (!_heard && u >= -CoverSec) { _heard = true; Sfx.PlayAt(_sound, 1); }          // 音は、画面がかくれはじめるところから (音の山と、映像の光る所が合う)
        if (u < 0) { Cover(sb, 1 + u / CoverSec, _white ? Color.White : Color.Black); return; }
        if (!_started) { _started = true; _clip.Start(); }
        if (u >= Length) { if (_still.Count == 0) Cover(sb, 1 - (u - Length) / ClearSec, Color.Black); return; }
        if (_still.TryGetValue((int)(u * 60), out var t)) { sb.Draw(t, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.White); return; }
        _clip.Update(u); _clip.Draw(sb, u);
    }
    private static void Cover(SpriteBatch sb, double a, Color c) { if (a > 0) sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), c * (float)Math.Min(1, a)); }
    public void Dispose() { _clip?.Dispose(); _aup?.Dispose(); foreach (var t in _still.Values) t.Dispose(); }
}
