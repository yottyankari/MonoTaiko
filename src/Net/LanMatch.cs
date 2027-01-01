using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>曲の一覧の 1 曲。H = .tja の中身から計算した値 (同じ譜面かどうかは、これで比べる)。</summary>
public sealed class LanSong
{
    public string H { get; set; } = ""; public string T { get; set; } = ""; public string S { get; set; } = "";
    public int[] L { get; set; } = Array.Empty<int>(); public bool[] B { get; set; } = Array.Empty<bool>();
}
public sealed class LanFolder { public string Title { get; set; } = ""; public string Genre { get; set; } = ""; public string Desc { get; set; } = ""; public List<LanSong> Songs { get; set; } = new(); }

/// <summary>つないだときに、はじめに送りあう、自分のこと。称号の画像は、相手が同じものを持っていなければ、あとから 1 回だけ送る。</summary>
public sealed class LanHello
{
    public string App { get; set; } = "MonoTaikoLAN"; public int Ver { get; set; } = LanMatch.Version;
    public string Name { get; set; } = ""; public string Title { get; set; } = ""; public string Plate { get; set; } = ""; public string PlateHash { get; set; } = "";
    public bool Card { get; set; } public int Chara { get; set; } public LanOptions Options { get; set; } = new();
}
public sealed class LanOptions
{
    public int Speed { get; set; } public int Random { get; set; } public int Tone { get; set; } public int Adjust { get; set; } public int Roll { get; set; }
    public bool Doron { get; set; } public bool Abekobe { get; set; } public bool NoVoice { get; set; } public bool AdjustOn { get; set; } public bool Auto { get; set; } public bool Even { get; set; }
    public static LanOptions Of(PlayOptions o) => new() { Speed = o.SpeedNo, Random = o.Random, Tone = o.Tone, Adjust = o.NoteAdjust, Roll = o.RollNo, Doron = o.Doron, Abekobe = o.Abekobe, NoVoice = o.NoVoice, AdjustOn = o.AdjustOn, Auto = o.Auto, Even = o.Even };
    public void To(PlayOptions o)
    {
        o.SpeedNo = Math.Clamp(Speed, 0, PlayOptions.Speeds.Length - 1); o.Random = Math.Clamp(Random, 0, 2); o.Tone = Math.Clamp(Tone, 0, TaikoTone.Count - 1); o.NoteAdjust = Math.Clamp(Adjust, -PlayOptions.NoteAdjustMax, PlayOptions.NoteAdjustMax);
        o.RollNo = Math.Clamp(Roll, 0, PlayOptions.RollRates.Length - 1); o.Doron = Doron; o.Abekobe = Abekobe; o.NoVoice = NoVoice; o.AdjustOn = AdjustOn; o.Auto = Auto; o.Even = Even; o.Skip = false;
    }
}
/// <summary>選曲で、ホストが実際に動かしたこと。ゲストは、これを順に、同じように動かす。K: mv バーを動かす / dec 決定 / df 難易度の画面 / ab 曲をもらえなかったので、もどる。S = だれが (0 = ホスト)。</summary>
public sealed class LanOp { public string K { get; set; } = ""; public int S { get; set; } public int N { get; set; } public bool Skip { get; set; } public string Key { get; set; } = ""; public int Sel { get; set; } public int Seed { get; set; } }
public sealed class LanReady { public int Round { get; set; } public LanOptions Options { get; set; } = new(); }
public sealed class LanFinal { public int Score { get; set; } public int Good { get; set; } public int Ok { get; set; } public int Bad { get; set; } public int Roll { get; set; } public int Combo { get; set; } }
internal sealed class LanHead { public string Id { get; set; } = ""; public string Kind { get; set; } = ""; public string Name { get; set; } = ""; public long Size { get; set; } public long Total { get; set; } }

/// <summary>
/// LAN 対戦の 1 組。どちらの画面でも、自分が 1P (上)、相手が 2P (下)。
/// 選曲は、ホストが動かしたことを、ゲストがなぞる。演奏は、叩いた時刻を送り、相手の PC で同じ判定をやり直す。
/// </summary>
public sealed class LanMatch : IDisposable
{
    public const int Version = 1;
    /// <summary>曲数の表示を出さないときの、曲数 (何曲でも続けられる)。</summary>
    public const int NoCount = int.MaxValue;
    public static LanMatch? Current { get; private set; }
    /// <summary>選曲画面に、少しの間だけ出す知らせ。</summary>
    public static string? Notice; public static double NoticeAt = -99;
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";

    public readonly bool IsHost; private readonly LanLink _link; private readonly SideInfo _me; private readonly Task<List<LanFolder>> _mine;
    private List<LanFolder>? _theirs; private LanHello? _peer; private bool _sentLib, _plateAsked, _plateDone;
    public List<LanFolder> Folders { get; private set; } = new();
    public string PeerName => _peer?.Name ?? "";
    /// <summary>名前と曲の一覧をもらって、始められるか。</summary>
    public bool Prepared { get; private set; }
    public bool Dead => _link.Dead && _drained; private bool _drained;

    public LanMatch(System.Net.Sockets.TcpClient tcp, bool host, SideInfo me)
    {
        IsHost = host; _me = me; _mine = MyLibrary(); _link = new LanLink(tcp) { OnRead = OnFile }; _link.Start();
        var (hash, _) = PlateOf(me.Plate);
        _link.Send(LanMsg.Hello, new LanHello { Name = Clean(me.Name, NameMax), Title = Clean(me.Title, NameMax), Plate = me.Plate, PlateHash = hash, Card = me.Card, Chara = me.Chara, Options = LanOptions.Of(MyOptions()) });
    }
    private static PlayOptions MyOptions() => PlayerSession.Options[PlayerSession.Sides[0] != null ? 0 : 1];

    private const int NameMax = 60;       // 受け取る名前と称号の、長さの上限 (仮)
    /// <summary>もらった文字: 改行などを取って、長すぎる分を切る。</summary>
    public static string Clean(string? s, int max) { var b = new StringBuilder(); foreach (char c in s ?? "") if (!char.IsControl(c) && b.Length < max) b.Append(c); if (b.Length > 0 && char.IsHighSurrogate(b[^1])) b.Length--; return b.ToString(); }

    // ---------------------------------------------------------------- 曲の一覧
    private static readonly ConcurrentDictionary<string, (DateTime Time, long Size, string Hash)> _hashes = new();
    private static volatile Dictionary<string, SongLibrary.SongInfo> _byHash = new();
    private static string HashOf(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
    private static string FileHash(string f) { var i = new FileInfo(f); if (_hashes.TryGetValue(f, out var h) && h.Time == i.LastWriteTimeUtc && h.Size == i.Length) return h.Hash; string r = HashOf(File.ReadAllBytes(f)); _hashes[f] = (i.LastWriteTimeUtc, i.Length, r); return r; }
    /// <summary>自分の全曲。うしろで作る (窓を開いたときから始めておくと、つなぐころには終わっている)。</summary>
    public static Task<List<LanFolder>> MyLibrary() => Task.Run(() =>
    {
        double t = Env.Now; var list = new List<LanFolder>(); var by = new Dictionary<string, SongLibrary.SongInfo>();
        foreach (var f in SongLibrary.LoadFolders())
        {
            var lf = new LanFolder { Title = f.Title, Genre = f.Genre, Desc = f.Explanation };
            foreach (var s in SongLibrary.FolderSongs(f.Dir)) try { string h = FileHash(s.File); by.TryAdd(h, s); lf.Songs.Add(new LanSong { H = h, T = s.Title, S = s.Sub.Replace("\n", "\\n"), L = s.Levels, B = s.Branch }); } catch (IOException) { }
            if (lf.Songs.Count > 0) list.Add(lf);
        }
        _byHash = by; Console.WriteLine($"[lan] 曲の一覧 {by.Count} 曲 {(Env.Now - t) * 1000:0}ms"); return list;
    });
    private static byte[] Pack(List<LanFolder> l) { using var m = new MemoryStream(); using (var z = new GZipStream(m, CompressionLevel.Fastest)) JsonSerializer.Serialize(z, l); return m.ToArray(); }
    private static List<LanFolder> Unpack(byte[] b)
    {
        using var z = new GZipStream(new MemoryStream(b), CompressionMode.Decompress); using var m = new MemoryStream(); var buf = new byte[65536]; int n;
        while ((n = z.Read(buf)) > 0) { m.Write(buf, 0, n); if (m.Length > 128 * 1024 * 1024) throw new InvalidDataException("一覧が大きすぎる"); }
        return JsonSerializer.Deserialize<List<LanFolder>>(m.ToArray()) ?? new();
    }
    private static bool IsHash(string? h) => h is { Length: 64 } && h.All(char.IsAsciiHexDigitUpper);
    // 2 台で、まったく同じ一覧になるように、自分の分も、もらった分も、同じように整える
    private static List<LanFolder> Tidy(List<LanFolder> all) => all.Where(f => f?.Songs != null).Select(f => new LanFolder
    {
        Title = Clean(f.Title, 100), Genre = Clean(f.Genre, 100), Desc = string.Join("\n", (f.Desc ?? "").Split('\n').Take(3).Select(x => Clean(x, 100))),
        Songs = f.Songs.Where(s => s != null && IsHash(s.H) && s.L is { Length: 5 }).Select(s => new LanSong { H = s.H, T = Clean(s.T, 200), S = Clean(s.S, 200).Replace("\\n", "\n"), L = s.L.Select(v => Math.Clamp(v, 0, 99)).ToArray(), B = s.B is { Length: 5 } ? s.B : new bool[5] }).ToList(),
    }).ToList();
    /// <summary>ホストの曲のあとに、ゲストだけが持っている曲を、同じ名前 (なければ、同じ色のジャンル) のフォルダに足す。</summary>
    private static List<LanFolder> Merge(List<LanFolder> host, List<LanFolder> guest)
    {
        var r = Tidy(host); var seen = r.SelectMany(f => f.Songs).Select(s => s.H).ToHashSet();
        foreach (var g in Tidy(guest))
        {
            var add = g.Songs.Where(s => seen.Add(s.H)).ToList(); if (add.Count == 0) continue; string no = SongLibrary.GenreNumber(g.Genre);
            var to = r.Find(f => f.Title == g.Title) ?? (no != "0" ? r.Find(f => SongLibrary.GenreNumber(f.Genre) == no) : null);
            if (to != null) to.Songs.AddRange(add); else { g.Songs = add; r.Add(g); }
        }
        return r.Where(f => f.Songs.Count > 0).ToList();
    }

    // ---------------------------------------------------------------- 始める・終わる
    private readonly SideInfo?[] _oldSides = new SideInfo?[2]; private PlayOptions[]? _oldOptions; private readonly int?[] _oldCourse = new int?[2];
    /// <summary>自分を 1P、相手を 2P にして、始める。</summary>
    public void Begin()
    {
        var p = _peer!; Array.Copy(PlayerSession.Sides, _oldSides, 2); Array.Copy(PlayerSession.LastCourse, _oldCourse, 2); _oldOptions = new[] { PlayerSession.Options[0], PlayerSession.Options[1] };
        var mine = MyOptions(); var theirs = new PlayOptions(); p.Options.To(theirs); mine.Skip = false; PlayerSession.Options[0] = mine; PlayerSession.Options[1] = theirs;
        PlayerSession.Sides[0] = _me; PlayerSession.Sides[1] = new SideInfo(p.Card, p.Name, 0, p.Chara) { Plate = _plateDone ? BorrowedPlate : p.Plate, Title = p.Title }; PlayerSession.LastCourse[0] = PlayerSession.LastCourse[1] = null;
        Current = this; Console.WriteLine($"[lan] 始まり {(IsHost ? "ホスト" : "ゲスト")} 曲 {Folders.Sum(f => f.Songs.Count)} (フォルダ {Folders.Count})");
    }
    /// <summary>終わる: 自分と相手を片づけて、もとの 1 人にもどす。</summary>
    public static void Close(string? notice = null)
    {
        if (Current is not { } m) return; Current = null;
        var me = PlayerSession.Sides[0]; Array.Copy(m._oldSides, PlayerSession.Sides, 2); if (me != null) PlayerSession.Sides[m._oldSides[0] != null ? 0 : 1] = me;
        PlayerSession.Options[0] = m._oldOptions![0]; PlayerSession.Options[1] = m._oldOptions[1]; foreach (var o in PlayerSession.Options) o.Reset();
        Array.Copy(m._oldCourse, PlayerSession.LastCourse, 2); if (notice != null) { Notice = notice; NoticeAt = Env.Now; }
        m.Dispose();
    }
    public void Dispose() { _link.Dispose(); lock (_fileGate) { CloseFile(false); _want = null; } if (_dir != null) DeleteDir(_dir); }

    // ---------------------------------------------------------------- 便り (毎フレーム、Pump で受け取る)
    /// <summary>ゲストが叩いた: L 左のフチ / R 右のフチ / D ドン / T Tab。</summary>
    public readonly Queue<(char Key, double At)> Pads = new();
    public readonly Queue<LanOp> Ops = new();
    /// <summary>演奏: Kind 0 = ここまで進んだ / 1 左ドン / 2 右ドン / 3 左カッ / 4 右カッ。T = 譜面の時刻。</summary>
    public readonly Queue<(byte Kind, double T)> Plays = new();
    public LanFinal? PeerFinal { get; private set; }
    private double _clock = double.MaxValue;       // 相手の時計との差 (いちばん早く届いたときのもの)
    /// <summary>何曲目か (0 から)。1 曲ごとに、2 台で足なみをそろえるのに使う。</summary>
    public int Round { get; private set; }
    private int _peerReady = -1, _peerLoaded = -1, _peerBack = -1; private bool _readySent, _loadedSent;
    public bool PeerInBars => _peerBack >= Round; public bool BothReady => _readySent && _peerReady >= Round; public bool PeerLoaded => _peerLoaded >= Round;
    public bool ReadySent => _readySent;

    public void Pump()
    {
        bool dead = _link.Dead;
        while (_link.TryNext(out var type, out var data))
            try { On(type, data); } catch (Exception e) { Console.WriteLine($"[lan] {type} を読めませんでした ({e.Message})"); if (!Prepared) { _link.Dispose(); return; } }
        if (dead) _drained = true;
        if (Prepared || _peer == null || !_mine.IsCompleted) return;
        if (_mine.IsFaulted) { Console.WriteLine($"[lan] 曲の一覧を作れませんでした ({_mine.Exception?.InnerException?.Message})"); _link.Dispose(); return; }
        if (!_sentLib) { _sentLib = true; _link.Send(LanMsg.Library, Pack(_mine.Result)); }
        if (!_plateAsked)
        {
            _plateAsked = true;
            if (_peer.Card && _peer.PlateHash.Length > 0 && PlateOf(_peer.Plate).Hash != _peer.PlateHash) Want(PlateId);
        }
        if (_theirs == null || _want != null && !_plateDone && !_failed) return;
        if (_failed) { _failed = false; _want = null; _peer.Plate = PlateArt.Default; } else if (_peer.PlateHash.Length == 0) _peer.Plate = PlateArt.Default;
        Folders = IsHost ? Merge(_mine.Result, _theirs) : Merge(_theirs, _mine.Result); Prepared = true;
    }

    private void On(LanMsg type, byte[] d)
    {
        if (_peer == null && type != LanMsg.Hello) throw new InvalidDataException("あいさつの前");
        switch (type)
        {
            case LanMsg.Hello:
                var h = JsonSerializer.Deserialize<LanHello>(d); if (h == null || h.App != "MonoTaikoLAN" || h.Ver != Version) throw new InvalidDataException("MonoTaiko ではないか、版がちがう");
                h.Name = Clean(h.Name, NameMax); h.Title = Clean(h.Title, NameMax); h.Plate = Clean(h.Plate, 100); h.Options ??= new(); if (!IsHash(h.PlateHash)) h.PlateHash = ""; _peer = h; break;
            case LanMsg.Library: _theirs = Unpack(d); break;
            case LanMsg.Pad:
                double at = BitConverter.ToDouble(d, 1); _clock = Math.Min(_clock, Env.Now - at); if (Pads.Count < 200) Pads.Enqueue(((char)d[0], at + _clock)); break;
            case LanMsg.Op: Ops.Enqueue(JsonSerializer.Deserialize<LanOp>(d)!); break;
            case LanMsg.Want: SendWanted(Encoding.UTF8.GetString(d)); break;
            case LanMsg.Ready: var r = JsonSerializer.Deserialize<LanReady>(d)!; (r.Options ?? new()).To(PlayerSession.Options[1]); _peerReady = r.Round; break;
            case LanMsg.Loaded: Plays.Clear(); PeerFinal = null; _peerLoaded = BitConverter.ToInt32(d); break;
            case LanMsg.Play: Plays.Enqueue((d[0], BitConverter.ToDouble(d, 1))); break;
            case LanMsg.Final: PeerFinal = JsonSerializer.Deserialize<LanFinal>(d); break;
            case LanMsg.Back: _peerBack = BitConverter.ToInt32(d); break;
        }
    }

    public void SendPad(char key, double at) { var b = new byte[9]; b[0] = (byte)key; BitConverter.TryWriteBytes(b.AsSpan(1), at); _link.Send(LanMsg.Pad, b); }
    public void SendOp(LanOp op) => _link.Send(LanMsg.Op, op);
    public void SendPlay(byte kind, double t) { var b = new byte[9]; b[0] = kind; BitConverter.TryWriteBytes(b.AsSpan(1), t); _link.Send(LanMsg.Play, b); }
    public void SendFinal(LanFinal f) => _link.Send(LanMsg.Final, f);
    /// <summary>曲がそろって、始められる。いまの自分のオプションも送る。</summary>
    public void SendReady() { if (_readySent) return; _readySent = true; _link.Send(LanMsg.Ready, new LanReady { Round = Round, Options = LanOptions.Of(PlayerSession.Options[0]) }); }
    /// <summary>演奏の用意ができた。</summary>
    public void SendLoaded() { if (_loadedSent) return; _loadedSent = true; _link.Send(LanMsg.Loaded, BitConverter.GetBytes(Round)); }
    /// <summary>1 曲終わって、選曲にもどった。借りた曲は、ここで消す。</summary>
    public void NextRound() { Round++; _readySent = _loadedSent = false; Pads.Clear(); DropSongs(); SendBack(); }
    /// <summary>選曲の画面にいる。</summary>
    public void SendBack() => _link.Send(LanMsg.Back, BitConverter.GetBytes(Round));
    /// <summary>いま遊ぶ曲の、ジャンルの名前 (借りた曲は、songs の中にないので)。</summary>
    public string Genre = "";

    /// <summary>ランダム・きまぐれの並び。持ち主 (ホストかゲストか) と、曲を決めたときの種で決まるので、2 台で同じになる。</summary>
    public int Seed; public Random RandomOf(int side) => new(unchecked(Seed * 31 + (IsHost == (side == 0) ? 1 : 2)));

    // ---------------------------------------------------------------- 曲と、称号の画像を送る・もらう。もらったものは temp/ に置いて、終わったら消す
    private const string PlateId = "plate"; public const string BorrowedPlate = "\u0001lan";
    private const long TjaMax = 8 << 20, WaveMax = 300 << 20, SmallMax = 4 << 20;       // 受け取る大きさの上限 (仮)
    private static readonly string[] WaveExt = { ".ogg", ".wav", ".mp3", ".flac", ".m4a", ".aac", ".wma", ".opus" }, LyricExt = { ".lrc", ".vtt" };
    private static string TempRoot => Path.Combine(AppContext.BaseDirectory, "temp");
    private readonly object _fileGate = new(); private string? _dir; private FileStream? _lock, _file; private string? _want; private volatile bool _failed; private LanHead? _head; private long _got, _total; private readonly Dictionary<string, (string? Tja, string? Wave)> _borrowed = new();
    /// <summary>もらっている途中の、進みぐあい (0〜1)。もらっていなければ null。</summary>
    public float? Progress { get { lock (_fileGate) return _want == null ? null : _total <= 0 ? 0 : Math.Clamp((float)(_got / (double)_total), 0, 1); } }
    public bool Failed => _failed;

    /// <summary>もらう。もう持っていれば、何もしない。</summary>
    public void Want(string id) { lock (_fileGate) { if (id != PlateId && Find(id) != null) return; _failed = false; _want = id; _got = _total = 0; _link.Send(LanMsg.Want, Encoding.UTF8.GetBytes(id)); } Console.WriteLine($"[lan] もらう: {id[..Math.Min(8, id.Length)]}"); }
    /// <summary>この譜面の、開けるファイル。まだなければ null。Mine = 自分の曲 (記録を残す)。</summary>
    public (string Tja, string? Wave, bool Mine)? Find(string hash)
    {
        if (_byHash.TryGetValue(hash, out var s) && File.Exists(s.File)) return (s.File, SongLibrary.LoadSong(s.File).Wave, true);
        lock (_fileGate) return _want != hash && _borrowed.TryGetValue(hash, out var b) && b.Tja != null ? (b.Tja, b.Wave, false) : null;
    }
    /// <summary>自分の songs の中の譜面か (ちがえば、借りたもの)。</summary>
    public static bool IsMine(string tja) => !Path.GetFullPath(tja).StartsWith(Path.GetFullPath(TempRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    /// <summary>自分の曲なら、そのファイル。</summary>
    public static SongLibrary.SongInfo? Mine(string hash) => _byHash.TryGetValue(hash, out var s) ? s : null;

    private static (string Hash, string? File) PlateOf(string id)
    {
        try { return PlateArt.All().Find(x => x.Id == id) is { Dir: { } dir } && PlateArt.PictureOf(dir) is { } p ? (HashOf(Skin.ReadAllBytes(p)), Skin.PathOf(p)) : ("", null); } catch { return ("", null); }
    }

    // 送るのは、一覧に入れた曲と、自分の称号の画像だけ。相手から来た文字を、ファイルの場所としては使わない
    private void SendWanted(string id)
    {
        var files = new List<(string Kind, string Path)>();
        if (id == PlateId) { if (PlateOf(_me.Plate).File is { } p) files.Add(("plate", p)); }
        else if (_byHash.TryGetValue(id, out var s))
        {
            files.Add(("tja", s.File)); if (SongLibrary.LoadSong(s.File).Wave is { } w && WaveExt.Contains(Path.GetExtension(w).ToLowerInvariant())) files.Add(("wave", w));
            try { foreach (var l in Directory.GetFiles(Path.GetDirectoryName(s.File)!).Where(x => LyricExt.Contains(Path.GetExtension(x).ToLowerInvariant())).Take(5)) files.Add(("lyric", l)); } catch { }
        }
        if (files.Count == 0) { _link.Send(LanMsg.FileFail, Encoding.UTF8.GetBytes(id)); return; }
        _link.SendFiles(Parts(id, files));
    }
    private static IEnumerable<(LanMsg, byte[])> Parts(string id, List<(string Kind, string Path)> files)
    {
        var open = new List<(string Kind, string Name, FileStream S)>();
        try
        {
            bool ok = true;
            try { foreach (var (k, p) in files) open.Add((k, Path.GetFileName(p), new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))); } catch (Exception e) { Console.WriteLine($"[lan] 送れません ({e.Message})"); ok = false; }
            if (!ok) { yield return (LanMsg.FileFail, Encoding.UTF8.GetBytes(id)); yield break; }
            long total = open.Sum(x => x.S.Length); Console.WriteLine($"[lan] 送る: {string.Join(", ", open.Select(x => x.Kind))} {total / 1024}KB");
            foreach (var (k, n, s) in open)
            {
                yield return (LanMsg.FileHead, JsonSerializer.SerializeToUtf8Bytes(new LanHead { Id = id, Kind = k, Name = n, Size = s.Length, Total = total }));
                for (long left = s.Length; left > 0;) { var b = new byte[Math.Min(LanLink.Chunk, left)]; s.ReadExactly(b); left -= b.Length; yield return (LanMsg.FileData, b); }
            }
            yield return (LanMsg.FileEnd, Encoding.UTF8.GetBytes(id));
        }
        finally { foreach (var x in open) x.S.Dispose(); }
    }

    // 読むスレッドから呼ばれる
    private bool OnFile(LanMsg type, byte[] d)
    {
        if (type is not (LanMsg.FileHead or LanMsg.FileData or LanMsg.FileEnd or LanMsg.FileFail)) return false;
        lock (_fileGate)
        {
            if (_want == null || _failed) return true;       // たのんでいないファイルは、捨てる
            try
            {
                if (type == LanMsg.FileFail) { if (Encoding.UTF8.GetString(d) == _want) throw new IOException("相手が開けなかった"); }
                else if (type == LanMsg.FileHead)
                {
                    CloseFile(true); var h = JsonSerializer.Deserialize<LanHead>(d)!; if (h.Id != _want) return true;
                    string ext = Path.GetExtension(h.Name ?? "").ToLowerInvariant();
                    long max = h.Kind switch { "tja" when _want != PlateId && ext == ".tja" => TjaMax, "wave" when _want != PlateId && WaveExt.Contains(ext) => WaveMax, "lyric" when _want != PlateId && LyricExt.Contains(ext) => SmallMax, "plate" when _want == PlateId && ext == ".png" => SmallMax, _ => -1 };
                    if (h.Size < 0 || h.Size > max) throw new InvalidDataException($"受け取れないファイル ({h.Kind} {ext} {h.Size})");
                    string dir = Path.Combine(TempDir(), h.Kind == "plate" ? "plate" : _want[..16]); Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, h.Kind == "plate" ? "Base.png" : SafeName(h.Name!, ext)); _file = new FileStream(path, FileMode.Create, FileAccess.Write); _head = h; _total = h.Total;
                }
                else if (type == LanMsg.FileData)
                {
                    if (_file == null) return true; if (_file.Length + d.Length > _head!.Size) throw new InvalidDataException("大きすぎる"); _file.Write(d); _got += d.Length;
                }
                else if (Encoding.UTF8.GetString(d) == _want)
                {
                    CloseFile(true); string dir = Path.Combine(TempDir(), _want == PlateId ? "plate" : _want[..16]);
                    if (_want == PlateId) { if (!SmallPng(Path.Combine(dir, "Base.png"))) throw new InvalidDataException("称号の画像ではない"); _plateDone = true; }
                    else
                    {
                        string? tja = Directory.GetFiles(dir, "*.tja").FirstOrDefault(); if (tja == null || HashOf(File.ReadAllBytes(tja)) != _want) throw new InvalidDataException("譜面がちがう");
                        _borrowed[_want] = (tja, Directory.GetFiles(dir).FirstOrDefault(x => WaveExt.Contains(Path.GetExtension(x).ToLowerInvariant())));
                    }
                    Console.WriteLine($"[lan] もらった: {_got / 1024}KB"); _want = null;
                }
            }
            catch (Exception e) { CloseFile(false); _failed = true; Console.WriteLine($"[lan] もらえませんでした ({e.Message})"); }
        }
        return true;
    }
    private void CloseFile(bool check) { if (_file == null) return; bool all = _file.Length == _head!.Size; _file.Dispose(); _file = null; if (check && !all) throw new InvalidDataException("途中で終わった"); }
    private static string SafeName(string name, string ext)
    {
        string n = Path.GetFileNameWithoutExtension(name.Replace('\\', '/').Split('/')[^1]); foreach (char c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        n = n.Trim(' ', '.'); if (n.Length > 80) n = n[..80].TrimEnd(); if (n.Length == 0 || Regex.IsMatch(n, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)) n = "song_" + n; return n + ext;
    }
    // 大きさのおかしな画像を、開かないように、頭だけ見る
    private static bool SmallPng(string p) { var b = new byte[24]; using var f = File.OpenRead(p); if (f.Read(b) < 24 || b[0] != 0x89 || b[1] != 'P' || b[12] != 'I') return false; int W(int i) => b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]; return W(16) is >= 100 and <= 1024 && W(20) is >= 20 and <= 512; }
    /// <summary>借りた称号の画像のフォルダ。</summary>
    public static string? PlateDir => Current is { _plateDone: true, _dir: { } d } ? Path.Combine(d, "plate") : null;

    private string TempDir()
    {
        if (_dir != null) return _dir;
        string d = Path.Combine(TempRoot, "lan_" + Guid.NewGuid().ToString("N")[..12]); Directory.CreateDirectory(d);
        _lock = new FileStream(Path.Combine(d, "lock"), FileMode.Create, FileAccess.Write, FileShare.None); return _dir = d;
    }
    private void DropSongs() { lock (_fileGate) { foreach (var b in _borrowed.Values) Remove(Path.GetDirectoryName(b.Tja!)!); _borrowed.Clear(); _want = null; _failed = false; } }
    private void DeleteDir(string d) { _lock?.Dispose(); _lock = null; Remove(d); }
    // 音源は、音のスレッドが閉じるまで少しかかるので、消せるまで、何度か試す (それでも残ったら、次に起動したときに消す)
    private static void Remove(string d)
    {
        bool Try() { try { if (Directory.Exists(d)) Directory.Delete(d, true); try { Directory.Delete(TempRoot); } catch { } Console.WriteLine($"[lan] 消した {Path.GetFileName(d)}"); return true; } catch { return false; } }
        if (!Try()) Task.Run(async () => { for (int i = 0; i < 20; i++) { await Task.Delay(500); if (Try()) return; } Console.WriteLine($"[lan] 消せませんでした {Path.GetFileName(d)}"); });
    }
    /// <summary>起動したとき: 前に落ちて残ったものを消す (いま使っている、もう 1 つの MonoTaiko のものは、残す)。</summary>
    public static void CleanTemp()
    {
        try
        {
            if (!Directory.Exists(TempRoot)) return;
            foreach (var d in Directory.GetDirectories(TempRoot, "lan_*"))
                try { string l = Path.Combine(d, "lock"); if (File.Exists(l)) using (new FileStream(l, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } Directory.Delete(d, true); } catch { }
        }
        catch { }
    }
}
