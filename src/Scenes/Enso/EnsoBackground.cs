using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 演奏画面の背景。04.ensogame/background の aup2 を、そのまま再生する。なければ、その分は出さない。
///   up/番号/{n1,n2,c1,c2}/層/Anime.aup2    上 (層 = 0, 1, 2 …。重ねて出す。AupLayers。n = ふつう、c = クリア、1・2 = 1P・2P)
///   down/番号/層/Anime.aup2                下 (ふつう)
///   down/clear/名前/Anime.aup2             下 (クリア)。Config.json の LoopFrom コマまでが入りで、そこから先をくり返す。Theme のあるものは、くじに入れない
///   footer/番号.png                        下の帯。down の Config.json の Footer が true の背景のときに出す
///   dancer/番号/Config.json, dancer/番号/人/{In,Loop,Out}.aup2     踊り子
///   fevercharactor/番号/Anime.aup2         魂ゲージが満タンのあいだ、下から出てくるモブ。Config.json の LoopFrom コマまでが、その場で跳ねるくり返しで、そこから先が、帰り。満タンでなくなったら、くり返しを止めて、いまの高さから、帰りの落ちるところへ
///   renda/番号/*.png                      連打を叩くと飛んでいくもの (RendaEffect)。どれが出るかは、曲ごとのくじ (仮)。2 人プレイでは出さない
/// 上と下は、BPM に関係なく 60fps で流す (上の流れる速さは、参考の連番で 1 コマ 1.52px、aup2 が 1.54px)。踊り子は、曲の拍に合わせる。
/// 読み込みは別のスレッドで行う。曲が決まったところで Prepare しておくと、songloading のあいだに読める。
/// </summary>
public sealed class EnsoBackground : IDisposable
{
    private const double DancerDelay = 0.5;                  // songloading の幕が開ききってから、はじめの踊り子が出てくるまで
    private const double FadeSec = 0.25;                     // 仮: 通常とクリアの入れかわり
    private const float UpH = 276, DownY = 540, FooterY = 1014 /* 参考の連番と重ねて、ぴったり */, Lower2P = 276 + EnsoLane.Height * 2;
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";
    private static readonly int[] Dev = (Environment.GetEnvironmentVariable("MT_BG") ?? "").Split(',').Select(s => int.TryParse(s, out int n) ? n : -1).ToArray();

    private sealed class Place { public float X { get; set; } public float Gauge { get; set; } public bool Clear { get; set; } }       // X = 中心。Gauge = 魂ゲージがこの % から出る / Clear = クリアに入ったら出る
    private sealed class DancerConfig { public double BeatFrames { get; set; } = 40; public Place[] Places { get; set; } = Array.Empty<Place>(); }
    private sealed class DownConfig { public int LoopFrom { get; set; } public string? Theme { get; set; } public JsonElement Footer { get; set; } public bool HasFooter => Footer.ValueKind == JsonValueKind.True || Footer.ValueKind == JsonValueKind.String && Footer.GetString()?.Trim().ToLowerInvariant() == "true"; }      // Footer は true でも "true" でもよい
    private sealed class Person { public AupAnimation? In, Loop, Out; }
    private enum Pose { None, In, Loop, Out }
    private sealed class Dancer { public Place At = null!; public int Who; public Pose Pose; public double From; }

    private readonly GraphicsDevice _gd; private readonly int[] _sides; private readonly double _start = Env.Now;
    private static readonly AupAnimation?[] None = Array.Empty<AupAnimation?>(); private readonly AupAnimation?[][] _up = { None, None }, _upClear = { None, None };       // [1P・2P][層]
    private AupAnimation?[] _down = None; private AupAnimation? _downClear; private int _loopFrom; private bool _downFooter, _clearFooter; private AupAnimation.Picture? _footer;
    private AupAnimation? _mob; private int _mobLoop; private Pose _mobPose; private double _mobFrom; private int _mobFall; private float _mobDrop;
    private readonly RendaEffect _renda = new(); private int _rendaSeen; private sealed class RendaConfig { public string? Move { get; set; } }
    private DancerConfig _cfg = new(); private Person[] _people = Array.Empty<Person>(); private Dancer[] _dancers = Array.Empty<Dancer>();
    private readonly double[] _clearAmount = new double[2]; private double _clearAt, _last = -1, _beat; private bool _entered;
    private readonly ConcurrentQueue<(AupAnimation Aup, Action Set)> _ready = new(); private volatile bool _stop, _read, _logged;
    private (AupAnimation Aup, Action Set, Queue<AupAnimation.Picture> Left)? _now; private readonly List<AupAnimation> _all = new();

    private EnsoBackground(GraphicsDevice gd, IEnumerable<int> sides)
    {
        _gd = gd; _sides = sides.ToArray();
        new Thread(() => { try { Read(); } catch (Exception e) { Console.WriteLine($"[bg] 読めませんでした ({e.Message})"); } _read = true; }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "EnsoBackground" }.Start();
    }

    // ---- 読む (別のスレッド)。はじめから見えるものを、先に ----
    private void Read()
    {
        string root = Path.Combine(Env.Default, "graphics", "04.ensogame", "background");
        string? up = Pick(Path.Combine(root, "up"), 0), down = _sides.Length == 1 ? Pick(Path.Combine(root, "down"), 1) : null, dancer = _sides.Length == 1 ? Pick(Path.Combine(root, "dancer"), 2) : null;      // 2 人プレイは、下もレーン
        void Up(string kind, AupAnimation?[][] to) { if (up != null) foreach (int s in _sides) Layers(Path.Combine(up, kind + (s + 1)), l => to[s] = l); }
        Up("n", _up);
        if (down != null) Layers(down, l => _down = l);
        if (_sides.Length == 1) ReadFooter(Path.Combine(root, "footer"), down);
        if (_sides.Length == 1 && Pick(Path.Combine(root, "renda"), 6) is { } renda) _renda.Read(renda, Config<RendaConfig>(renda).Move);
        if (dancer != null) ReadDancers(dancer);
        if (_sides.Length == 1 && Pick(Path.Combine(root, "fevercharactor"), 5) is { } mob)       // どれが出るかは、くじ (仮)
        {
            int n = Config<DownConfig>(mob).LoopFrom;
            Get(Path.Combine(mob, "Anime.aup2"), a => { _mob = a; _mobLoop = n > 0 ? Math.Min(n, a.Frames) : a.Frames; if (Log) Console.WriteLine("[mob] " + Path.GetFileName(mob) + " " + string.Join(" ", Enumerable.Range(0, a.Frames).Select(f => $"{f}:{a.MeanY(f):0}"))); });
        }
        Up("c", _upClear);
        if (_sides.Length != 1) return;
        var clears = Dirs(Path.Combine(root, "down", "clear")).Select(d => (Dir: d, Cfg: Config<DownConfig>(d))).Where(c => string.IsNullOrEmpty(c.Cfg.Theme)).ToArray();
        if (clears.Length == 0) return;
        var c = clears[Dev.Length > 3 && Dev[3] >= 0 ? Dev[3] % clears.Length : Random.Shared.Next(clears.Length)];
        Get(Path.Combine(c.Dir, "Anime.aup2"), a => { _downClear = a; _clearFooter = c.Cfg.HasFooter; _loopFrom = Math.Clamp(c.Cfg.LoopFrom, 0, a.Frames - 1); });
    }

    private void ReadFooter(string dir, string? down)
    {
        _downFooter = down != null && Config<DownConfig>(down).HasFooter;
        var files = Skin.DirExists(dir) ? Skin.GetSet(dir, "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray() : Array.Empty<string>(); if (files.Length == 0) return;
        _footer = AupAnimation.Picture.Read(files[Dev.Length > 4 && Dev[4] >= 0 ? Dev[4] % files.Length : Random.Shared.Next(files.Length)]);       // 仮: くじで 1 つ。曲のあいだは、同じもの
    }

    private void ReadDancers(string dir)
    {
        var cfg = Config<DancerConfig>(dir); var folders = Dirs(dir).Where(d => int.TryParse(Path.GetFileName(d), out _)).ToArray();
        if (folders.Length == 0 || cfg.Places.Length == 0) return;
        cfg.BeatFrames = Math.Max(1, cfg.BeatFrames);
        // 場所の数だけ人がいれば、順番どおり。足りなければ、くじ (同じ人が何人も出る。参考の画面から)
        var who = cfg.Places.Select((_, i) => folders.Length >= cfg.Places.Length ? i : Random.Shared.Next(folders.Length)).ToArray();
        var people = folders.Select(_ => new Person()).ToArray(); _people = people; _cfg = cfg;
        _dancers = cfg.Places.Select((p, i) => new Dancer { At = p, Who = who[i] }).ToArray();
        foreach (int i in who.Distinct())
        {
            var pics = new Dictionary<string, AupAnimation.Picture>(StringComparer.OrdinalIgnoreCase); var p = people[i];
            Get(Path.Combine(folders[i], "In.aup2"), a => p.In = a, pics); Get(Path.Combine(folders[i], "Loop.aup2"), a => p.Loop = a, pics); Get(Path.Combine(folders[i], "Out.aup2"), a => p.Out = a, pics);
        }
    }

    private void Layers(string dir, Action<AupAnimation?[]> set)
    {
        var files = AupLayers.Files(dir); if (files.Length == 0) { Console.WriteLine($"[bg] ありません: {dir}"); return; }
        var l = new AupAnimation?[files.Length]; for (int i = 0; i < l.Length; i++) { int n = i; Get(files[i], a => l[n] = a); }
        set(l);
    }

    private void Get(string path, Action<AupAnimation> set, Dictionary<string, AupAnimation.Picture>? pics = null)
    {
        if (_stop) return;
        double t = Env.Now;
        if (AupAnimation.Read(path, pics: pics) is not { } a) { Console.WriteLine($"[bg] ありません: {path}"); return; }
        if (Log) Console.WriteLine($"[bg] {Path.GetRelativePath(Env.Default, path)} {(Env.Now - t) * 1000:0}ms");
        _ready.Enqueue((a, () => set(a)));
    }

    private static string[] Dirs(string dir) => Skin.DirExists(dir) ? Skin.GetSetDirs(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToArray() : Array.Empty<string>();
    /// <summary>番号のフォルダから、くじで 1 つ (選びかたは仮)。</summary>
    private static string? Pick(string dir, int dev)
    {
        var d = Dirs(dir).Where(x => int.TryParse(Path.GetFileName(x), out _)).ToArray(); if (d.Length == 0) return null;
        return d[Dev.Length > dev && Dev[dev] >= 0 ? Dev[dev] % d.Length : Random.Shared.Next(d.Length)];
    }
    private static T Config<T>(string dir) where T : new()
    {
        string p = Path.Combine(dir, "Config.json"); if (!Skin.Exists(p)) return new T();
        try { return JsonSerializer.Deserialize<T>(Skin.ReadAllText(p), new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) ?? new T(); }
        catch (Exception e) { Console.WriteLine($"[bg] {p} を読めませんでした ({e.Message})"); return new T(); }
    }

    /// <summary>読めた画像を、少しずつ画面の機器に渡す (主スレッドで、毎フレーム)。1 本分がそろったら、使いはじめる。</summary>
    private void Pump()
    {
        _footer?.Upload(_gd); _renda.Upload(_gd);
        for (long px = 0; px < 2_500_000;)
        {
            if (_now is not { } n)
            {
                if (!_ready.TryDequeue(out var r)) { if (Log && _read && !_logged && _ready.IsEmpty) { _logged = true; Console.WriteLine($"[bg] {_all.Count} 本を {Env.Now - _start:0.00} 秒で読んだ"); } return; }
                _all.Add(r.Aup); _now = n = (r.Aup, r.Set, new Queue<AupAnimation.Picture>(r.Aup.Pictures.ToArray()));
            }
            if (n.Left.Count == 0) { n.Set(); _now = null; continue; }
            var p = n.Left.Dequeue(); if (p.Px != null) px += p.W * p.H; p.Upload(_gd);
        }
    }

    /// <param name="t">譜面の秒。</param>
    /// <param name="openAt">songloading の幕が開ききる時刻。</param>
    public void Update(List<EnsoLane> lanes, double t, double now, double openAt)
    {
        Pump();
        double dt = _last < 0 ? 0 : now - _last; _last = now;
        for (int i = 0; i < lanes.Count && i < _sides.Length; i++)
        {
            bool on = lanes[i].Gauge.Cleared;
            if (i == 0 && lanes[i].Gauge.Cleared && _clearAmount[_sides[i]] <= 0) _clearAt = now;       // 下のクリアは、入りから
            _clearAmount[_sides[i]] = Math.Clamp(_clearAmount[_sides[i]] + (on ? dt : -dt) / FadeSec, 0, 1);
        }
        if (lanes.Count == 0) return;
        _beat = lanes[0].Chart.Beat(t); double gauge = lanes[0].Gauge.Points * 100.0 / SoulGauge.Max;
        UpdateMob(lanes[0].Gauge.Full);
        for (; _rendaSeen < lanes[0].RollHits; _rendaSeen++) _renda.Hit(now);
        if (now < openAt + DancerDelay) return;
        bool first = !_entered && _dancers.Length > 0 && Array.TrueForAll(_dancers, d => _people[d.Who].Loop != null); if (first) _entered = true;
        if (!_entered) return;
        foreach (var d in _dancers)
        {
            var p = _people[d.Who]; if (p.Loop == null) continue;
            bool want = d.At.Clear ? lanes[0].Gauge.Cleared : gauge >= d.At.Gauge; double len(AupAnimation? a) => (a?.Frames ?? 0) / _cfg.BeatFrames;
            // はじめの人たちは、すぐに、そろって入る。あとから来る人・帰る人は、次の拍から (仮)
            if (d.Pose == Pose.None && want) { d.Pose = Pose.In; d.From = first ? _beat : Math.Ceiling(_beat); }
            else if (d.Pose == Pose.In && _beat >= d.From + len(p.In)) d.Pose = Pose.Loop;
            else if (d.Pose == Pose.Loop && !want) { d.Pose = Pose.Out; d.From = Math.Ceiling(_beat); }
            else if (d.Pose == Pose.Out && _beat >= d.From + len(p.Out)) d.Pose = Pose.None;
        }
    }

    // モブ: 満タンになった次の拍から出て、満タンでなくなったら、すぐ落ちる。跳ねるのは、1 拍に 1 回 (踊り子と同じ、40 コマで 1 拍)
    private double MobBeats => (_mob!.Frames - _mobLoop) / MobBeatFrames;       // 帰りの長さ (拍)
    private const double MobBeatFrames = 40;
    private void UpdateMob(bool full)
    {
        if (_mob == null) return;
        if (_mobPose == Pose.None && full) { _mobPose = Pose.In; _mobFrom = Math.Ceiling(_beat); }
        else if (_mobPose == Pose.In && _beat < _mobFrom && !full) _mobPose = Pose.None;
        else if (_mobPose is Pose.In or Pose.Loop && !full) Fall();
        else if (_mobPose == Pose.In && _beat >= _mobFrom + MobBeats) _mobPose = Pose.Loop;
        else if (_mobPose == Pose.Out && _mobFall + (_beat - _mobFrom) * MobBeatFrames >= _mob.Frames) _mobPose = Pose.None;
    }

    // いまのコマを止めて、帰りの「いちばん高いところ → 下」のうち、同じ高さのコマから落ちる。残った差は、ずらして合わせる
    private void Fall()
    {
        float y = _mob!.MeanY(MobFrame()); int top = _mobLoop;
        for (int f = _mobLoop; f < _mob.Frames; f++) if (_mob.MeanY(f) < _mob.MeanY(top)) top = f;
        _mobFall = Math.Min(top, _mob.Frames - 1);
        for (int f = top; f < _mob.Frames; f++) if (Math.Abs(_mob.MeanY(f) - y) < Math.Abs(_mob.MeanY(_mobFall) - y)) _mobFall = f;
        _mobDrop = y - _mob.MeanY(_mobFall);
        if (Log) Console.WriteLine($"[mob] 落ちる: {_mobPose} {MobFrame()} コマ (高さ {y:0}) → {_mobFall} コマ (差 {_mobDrop:0.0})");
        _mobPose = Pose.Out; _mobFrom = _beat;
    }

    private void DrawMob(SpriteBatch sb)
    {
        if (_mob == null || _mobPose == Pose.None || _mobPose == Pose.In && _beat < _mobFrom) return;
        _mob.DrawFrame(sb, new Vector2(0, DownY + (_mobPose == Pose.Out ? _mobDrop : 0)), MobFrame());
    }
    private int MobFrame()
    {
        double f = (_beat - _mobFrom) * MobBeatFrames + 1e-6, loop = _beat * MobBeatFrames + 1e-6; int last = _mob!.Frames - 1;
        return _mobPose switch
        {
            Pose.In => (int)Math.Clamp(last - f, _mobLoop, last),       // 出てくる動きは素材にないので、帰りの逆まわし (仮)
            Pose.Out => (int)Math.Clamp(_mobFall + f, _mobFall, last),
            _ => (int)((loop % _mobLoop + _mobLoop) % _mobLoop),
        };
    }

    public void Draw(SpriteBatch sb, double now)
    {
        double t = now - _start;
        if (_sides.Length == 1) DrawDown(sb, t, now);       // 下は、上より後ろ
        for (int i = 0; i < _sides.Length; i++)
        {
            int s = _sides[i]; var at = new Vector2(0, i == 0 ? 0 : Lower2P); float c = (float)_clearAmount[s];
            if (c < 1 || _upClear[s].Length == 0 || Array.IndexOf(_upClear[s], null) >= 0) AupLayers.Draw(_up[s], sb, at, t, 1);
            if (c > 0) AupLayers.Draw(_upClear[s], sb, at, t, c);
        }
        _renda.Draw(sb, now);
    }

    private void DrawDown(SpriteBatch sb, double t, double now)
    {
        float d = (float)_clearAmount[_sides[0]]; int f = (int)((now - _clearAt) * 60);
        AupLayers.Draw(_down, sb, new Vector2(0, DownY), t, 1);
        if (d > 0 && _downClear is { } clear) clear.DrawFrame(sb, new Vector2(0, DownY), f < clear.Frames ? f : _loopFrom + (f - clear.Frames) % (clear.Frames - _loopFrom), d);
    }

    /// <summary>踊り子と、その前の、下の帯。</summary>
    public void DrawDancers(SpriteBatch sb)
    {
        if (_sides.Length != 1) return;
        foreach (var d in _dancers)
        {
            var p = _people[d.Who]; var a = d.Pose switch { Pose.In => p.In, Pose.Loop => p.Loop, Pose.Out => _beat < d.From ? p.Loop : p.Out, _ => null };
            if (a == null || d.Pose == Pose.In && _beat < d.From) continue;
            double f = (a == p.Loop ? _beat : _beat - d.From) * _cfg.BeatFrames + 1e-6; f = a == p.Loop ? (f % a.Frames + a.Frames) % a.Frames : Math.Clamp(f, 0, a.Frames - 1);
            a.DrawFrame(sb, new Vector2(MathF.Round(d.At.X - a.Width / 2f), DownY), (int)f);
        }
        float c = _downClear == null ? 0 : (float)_clearAmount[_sides[0]], footer = (_downFooter ? 1 - c : 0) + (_clearFooter ? c : 0);
        if (_footer?.Tex is { } tex && footer > 0) sb.Draw(tex, new Vector2(0, FooterY), Color.White * footer);
        DrawMob(sb);       // 下の帯より前 (仮)
    }

    /// <summary>リプレイで、好きな所に飛んだとき: 入りや帰りの動きは出さずに、その所の様子にする。</summary>
    public void Jump(List<EnsoLane> lanes, double t)
    {
        if (lanes.Count == 0) return;
        for (int i = 0; i < lanes.Count && i < _sides.Length; i++) _clearAmount[_sides[i]] = lanes[i].Gauge.Cleared ? 1 : 0;
        _clearAt = -99; _beat = lanes[0].Chart.Beat(t); double gauge = lanes[0].Gauge.Points * 100.0 / SoulGauge.Max;
        _renda.Clear(); _rendaSeen = lanes[0].RollHits; _mobPose = lanes[0].Gauge.Full ? Pose.Loop : Pose.None; _mobFrom = _beat;
        if (_entered) foreach (var d in _dancers) { d.Pose = (d.At.Clear ? lanes[0].Gauge.Cleared : gauge >= d.At.Gauge) ? Pose.Loop : Pose.None; d.From = _beat; }
    }

    /// <summary>曲の頭の状態にもどす (最初からやりなおすとき。背景の組み合わせは、同じまま)。</summary>
    public void Reset() { _clearAmount.AsSpan().Clear(); _clearAt = 0; _last = -1; _beat = 0; _entered = false; _mobPose = Pose.None; _renda.Clear(); _rendaSeen = 0; foreach (var d in _dancers) { d.Pose = Pose.None; d.From = 0; } }

    public void Dispose()
    {
        _stop = true; _footer?.Tex?.Dispose(); _footer = null; _renda.Dispose(); foreach (var a in _all) a.Dispose();
        _up.AsSpan().Fill(None); _upClear.AsSpan().Fill(None); _down = None; _downClear = _mob = null; _people = Array.Empty<Person>(); _dancers = Array.Empty<Dancer>();
    }

    // ---- 先に読んでおく分 ----
    private static EnsoBackground? _prepared;
    public static void Prepare(GraphicsDevice gd, int[] sides) { _prepared?.Dispose(); _prepared = new EnsoBackground(gd, sides); }
    public static void PumpPrepared() => _prepared?.Pump();
    /// <summary>先に読んでおいた分を受けとる (なければ、いまから読む)。</summary>
    public static EnsoBackground Take(GraphicsDevice gd, IEnumerable<int> sides)
    {
        var b = _prepared; _prepared = null;
        if (b != null && b._sides.SequenceEqual(sides)) return b;
        b?.Dispose(); return new EnsoBackground(gd, sides);
    }
}
