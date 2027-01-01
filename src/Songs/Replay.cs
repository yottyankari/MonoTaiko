using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>
/// 1 回の演奏の記録 (リプレイ)。動画ではなく、いつ・どこを叩いたかだけなので、1 曲で数十 KB。
/// 叩いた時刻と、その前に「ここまで見逃しを調べた」時刻を、そのまま取っておくので、流しなおすと、判定も点数もまったく同じになる。
/// ファイルは Saves/{カード番号}/Replays/{曲の印}-{コース}-{日時}.mtr。はじめに Head (JSON)、そのあとに、縮めた中身。
/// </summary>
public sealed class Replay
{
    /// <summary>叩いた 1 回。T = 叩いた時刻 (譜面の秒)、Seen = その前に見逃しを調べた、いちばん新しい時刻、Score = 叩いたあとの点数。</summary>
    public readonly record struct Hit(double T, double Seen, bool Don, bool Left, int Score);
    /// <summary>音符 1 個の結果。Result: 0 良 / 1 可 / 2 不可 (叩いた) / 3 見逃し。Diff = ずれ (秒。＋ = 遅い。見逃しは 0)。</summary>
    public readonly record struct Mark(float Time, byte Result, float Diff);

    public sealed class Head
    {
        public string Song { get; set; } = ""; public string Title { get; set; } = ""; public string Hash { get; set; } = "";       // Song: songs からの場所。Hash: 譜面のファイルの中身の印
        public int Course { get; set; } public int Part { get; set; } = -1;                               // Part: 双打の P1・P2 (0 / 1)。ひとり用は -1
        public int? Seed { get; set; }                                                                    // ランダムの並びの種
        public int Score { get; set; } public int Good { get; set; } public int Ok { get; set; } public int Bad { get; set; } public int Roll { get; set; } public int Combo { get; set; }
        public int Crown { get; set; }                                                                    // 0 なし / 1 銀 / 2 金 / 3 虹
        public DateTime Date { get; set; }
        public int Speed { get; set; } public int Random { get; set; } public int Tone { get; set; }
        public bool Doron { get; set; } public bool Abekobe { get; set; } public bool NoVoice { get; set; } public bool Even { get; set; }
        public PlayOptions Options() => new() { SpeedNo = Speed, Random = Random, Tone = Tone, Doron = Doron, Abekobe = Abekobe, NoVoice = NoVoice, Even = Even };
    }

    public Head Info = new(); public string File = "";
    public List<Hit> Hits = new(); public List<Mark> Marks = new();

    // ---------------------------------------------------------------- 保存する場所
    private const string Magic = "MTRP1", Ext = ".mtr";
    private const int Keep = 5;                 // 仮: 1 つの譜面につき、いちばん点の高いものと、新しいもの 5 つを残す
    private static string Dir(int card) => Path.Combine(Favorites.SavesDir(card), "Replays");
    private static string Mark8(string key) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key.ToLowerInvariant())), 0, 5).ToLowerInvariant();
    /// <summary>譜面のファイルの中身の印。書きかえられた譜面では、流せないので、見分けるために使う。</summary>
    public static string HashOf(string tja) { try { return Convert.ToHexString(SHA1.HashData(System.IO.File.ReadAllBytes(tja))); } catch { return ""; } }

    /// <summary>保存して、その譜面の古いものを片づける。失敗しても、演奏には関係ない。</summary>
    public void Save(int card)
    {
        if (card <= 0 || Hits.Count == 0) return;
        try
        {
            Directory.CreateDirectory(Dir(card));
            string name = $"{Mark8(Info.Song)}-{Info.Course}-{Info.Date.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}{Ext}", p = Path.Combine(Dir(card), name), tmp = p + ".tmp";
            using (var f = System.IO.File.Create(tmp))
            {
                using (var w = new BinaryWriter(f, Encoding.UTF8, true)) { w.Write(Magic); w.Write(JsonSerializer.Serialize(Info)); }
                using var z = new DeflateStream(f, CompressionLevel.Optimal); using var b = new BinaryWriter(z);
                b.Write(Hits.Count); foreach (var h in Hits) { b.Write(h.T); b.Write(h.Seen); b.Write((byte)((h.Don ? 1 : 0) | (h.Left ? 2 : 0))); b.Write(h.Score); }
                b.Write(Marks.Count); foreach (var m in Marks) { b.Write(m.Time); b.Write(m.Result); b.Write(m.Diff); }
            }
            System.IO.File.Move(tmp, p, true); File = p;
            Console.WriteLine($"[replay] 保存 {name} 叩いた数 {Hits.Count} {new FileInfo(p).Length / 1024.0:0.0} KB");
            Tidy(card);
        }
        catch (Exception e) { Console.WriteLine($"[replay] 保存できませんでした ({e.Message})"); }
    }

    private void Tidy(int card)
    {
        var all = Of(card, Info.Song, Info.Course); if (all.Count <= Keep) return;       // 新しい順
        var best = Best(all);
        foreach (var r in all.Skip(Keep)) if (r != best) try { System.IO.File.Delete(r.File); } catch (Exception e) { Console.WriteLine($"[replay] 片づけられませんでした ({e.Message})"); }
    }

    // ---------------------------------------------------------------- 読む
    /// <summary>いちばん点の高いもの (同じ点なら、先に出したもの)。</summary>
    public static Replay? Best(IEnumerable<Replay> list) => list.OrderByDescending(r => r.Info.Score).ThenBy(r => r.Info.Date).FirstOrDefault();
    /// <summary>この譜面のもの (はじめの部分だけ)。新しい順。</summary>
    public static List<Replay> Of(int card, string song, int course) => Find(card, $"{Mark8(song)}-{course}-*{Ext}").FindAll(r => r.Info.Song.Equals(song, StringComparison.OrdinalIgnoreCase));
    /// <summary>全部 (はじめの部分だけ)。新しい順。</summary>
    public static List<Replay> All(int card) => Find(card, "*" + Ext);

    private static List<Replay> Find(int card, string pattern)
    {
        var l = new List<Replay>(); if (card <= 0 || !Directory.Exists(Dir(card))) return l;
        foreach (var p in Directory.GetFiles(Dir(card), pattern))
            try { using var f = System.IO.File.OpenRead(p); using var r = new BinaryReader(f, Encoding.UTF8); if (HeadOf(r) is { } h) l.Add(new Replay { Info = h, File = p }); }
            catch (Exception e) { Console.WriteLine($"[replay] {Path.GetFileName(p)} を読めませんでした ({e.Message})"); }
        return l.OrderByDescending(x => x.Info.Date).ToList();
    }
    private static Head? HeadOf(BinaryReader r) => r.ReadString() == Magic ? JsonSerializer.Deserialize<Head>(r.ReadString()) : null;

    /// <summary>中身も読む。読めなければ false。</summary>
    private bool _broken;   // 読めなかったものを、毎コマ読み直さない
    public bool LoadBody()
    {
        if (Hits.Count > 0 || _broken) return !_broken;
        try
        {
            using var f = System.IO.File.OpenRead(File); using (var r = new BinaryReader(f, Encoding.UTF8, true)) if (HeadOf(r) == null) return false;
            using var z = new DeflateStream(f, CompressionMode.Decompress); using var b = new BinaryReader(z);
            var hits = new List<Hit>(); var marks = new List<Mark>();
            for (int n = b.ReadInt32(); n > 0; n--) { double t = b.ReadDouble(), seen = b.ReadDouble(); byte k = b.ReadByte(); hits.Add(new Hit(t, seen, (k & 1) != 0, (k & 2) != 0, b.ReadInt32())); }
            for (int n = b.ReadInt32(); n > 0; n--) marks.Add(new Mark(b.ReadSingle(), b.ReadByte(), b.ReadSingle()));
            Hits = hits; Marks = marks; return hits.Count > 0;
        }
        catch (Exception e) { Console.WriteLine($"[replay] {Path.GetFileName(File)} を読めませんでした ({e.Message})"); _broken = true; return false; }
    }

    /// <summary>もとの譜面のファイル。なければ null。</summary>
    public string? Tja { get { if (SongLibrary.FindSongsDir() is not { } d) return null; string p = Path.GetFullPath(Path.Combine(d, Info.Song)); return System.IO.File.Exists(p) ? p : null; } }

    // ---------------------------------------------------------------- 早い・遅いと、苦手なところ
    /// <summary>叩いた音符の、ずれの平均 (ミリ秒。＋ = 遅い)。</summary>
    public double Average { get { double s = 0; int n = 0; foreach (var m in Marks) if (m.Result < 3) { s += m.Diff; n++; } return n == 0 ? 0 : s / n * 1000; } }
    /// <summary>ずれのばらつき (ミリ秒。標準偏差)。</summary>
    public double Spread { get { double a = Average, s = 0; int n = 0; foreach (var m in Marks) if (m.Result < 3) { s += Math.Pow(m.Diff * 1000 - a, 2); n++; } return n == 0 ? 0 : Math.Sqrt(s / n); } }
    public int Early => Marks.Count(m => m.Result is 1 or 2 && m.Diff < 0);
    public int Late => Marks.Count(m => m.Result is 1 or 2 && m.Diff > 0);

    /// <summary>苦手なところ: 不可 1 個 = 2、可 1 個 = 1 として、Window 秒ごとの重さが大きい所から、重ならないように count 個 (時刻の順)。</summary>
    public List<(double From, double To, int Ok, int Bad)> Weak(int count, double window = 5)
    {
        var bad = Marks.Where(m => m.Result != 0).OrderBy(m => m.Time).ToList(); var r = new List<(double From, double To, int Ok, int Bad)>();
        while (r.Count < count)
        {
            (double From, double To, int Ok, int Bad) top = default; int w = 0;
            foreach (var m in bad)
            {
                double a = m.Time, b = a + window; if (r.Exists(x => a < x.To && x.From < b)) continue;
                int ok = 0, ng = 0; foreach (var n in bad) if (n.Time >= a - 1e-4 && n.Time < b) { if (n.Result == 1) ok++; else ng++; }
                if (ng * 2 + ok > w) { w = ng * 2 + ok; top = (a, b, ok, ng); }
            }
            if (w < 2) break;       // 可 1 個だけの所は、苦手とは言わない
            r.Add(top);
        }
        return r.OrderBy(x => x.From).ToList();
    }

    /// <summary>この時刻までの点数 (くらべるときに使う)。i は、呼ぶ側がおぼえておく、次に見る番号。</summary>
    public int ScoreAt(double t, ref int i) { while (i < Hits.Count && Hits[i].T <= t) i++; return i == 0 ? 0 : Hits[i - 1].Score; }
}
