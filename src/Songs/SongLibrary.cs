using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MonoTaiko;

/// <summary>songs フォルダの読み込み。直下のフォルダのうち box.def があるものが、ジャンルのフォルダ (名前の順)。</summary>
public static class SongLibrary
{
    public sealed record BoxFolder(string Dir, string Title, string Genre, string Explanation, bool Special = false);       // Special: 特集 (TokusyuSong.json がある)

    /// <summary>exe のとなり、または、その上の階層にある songs フォルダ。</summary>
    public static string? FindSongsDir() => _songsDir ??= SearchSongsDir();      // 曲ごとに何度も呼ばれるので、見つけたら覚えておく
    private static string? _songsDir;
    private static string? SearchSongsDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && d != null; i++, d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "songs");
            if (Directory.Exists(p)) return p;
        }
        return null;
    }

    /// <summary>段位のファイル (songs の中の dan.json) が、1 つでもあるか。なければ、段位道場は出さない。</summary>
    public static bool HasDan()
    {
        var root = FindSongsDir();
        return root != null && Directory.EnumerateFiles(root, "dan.json", SearchOption.AllDirectories).Any();
    }

    /// <summary>段位道場の課題曲。上の段位から、3 曲目 → 2 曲目 → 1 曲目の順で、同じ曲は 1 つ。「？？？」の曲 (isHidden) は、passed の段位 (合格したもの) だけ出す (ユーザーに聞いた)。</summary>
    public static List<(string File, string Genre)> DanSongs(Predicate<DanCourse> passed)
    {
        var l = new List<(string, string)>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var root = FindSongsDir(); if (root == null) return l;
        var dans = new List<DanCourse>();
        foreach (var f in Directory.GetFiles(root, "dan.json", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
            try { dans.Add(DanCourse.Load(f)); } catch (Exception e) { Console.WriteLine($"[dan] {f} を読めませんでした ({e.Message})"); }
        foreach (var d in dans.OrderByDescending(x => x.Plate)) foreach (var s in Enumerable.Reverse(d.Songs)) { string p = Path.GetFullPath(s.Tja); if ((!s.Hidden || passed(d)) && File.Exists(p) && seen.Add(p)) l.Add((p, s.Genre)); }
        return l;
    }

    /// <summary>この曲が入っているフォルダ (ジャンル)。なければ null。</summary>
    public static BoxFolder? FolderOf(string file)
        => LoadFolders().Find(f => Path.GetFullPath(file).StartsWith(Path.GetFullPath(f.Dir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    /// <summary>#TITLE: はフォルダのタイトル、#GENRE: はジャンル (色)、#EXPLANATION: は説明。</summary>
    public static List<BoxFolder> LoadFolders()
    {
        var list = new List<BoxFolder>();
        var root = FindSongsDir();
        if (root == null) return list;
        var dirs = Directory.GetDirectories(root);
        Array.Sort(dirs, StringComparer.Ordinal);
        foreach (var dir in dirs)
        {
            string def = Path.Combine(dir, "box.def");
            if (!File.Exists(def)) continue;
            string title = "", genre = "", exp = "";
            foreach (var raw in ReadText(def).Split('\n'))
            {
                var line = raw.Trim();
                if (!line.StartsWith('#')) continue;
                int c = line.IndexOf(':');
                if (c < 0) continue;
                string key = line[1..c].Trim().ToUpperInvariant(), val = line[(c + 1)..].Trim();
                if (key == "TITLE") title = val; else if (key == "GENRE") genre = val; else if (key == "EXPLANATION") exp = val;
            }
            list.Add(new BoxFolder(dir, title.Length > 0 ? title : Path.GetFileName(dir), genre, exp, File.Exists(Path.Combine(dir, SpecialFile))));
        }
        return list;
    }

    public sealed record SongInfo(string Title, string Sub, int[] Levels, string? Wave, double Demo, string File, bool[] Branch, int Price = 0, string Season = "");     // Price: LOCK: のどんメダルの枚数 (0 = はじめから遊べる)。Season: その季節だけの商品 ("" = いつでも)。 Wave: 音源のパス (なければ null)。Demo: DEMOSTART: の秒。Levels: 0 かんたん / 1 ふつう / 2 むずかしい / 3 おに / 4 エディット。ないコースは 0

    // ---- 先に読んでおく (曲が多いと、フォルダを開くときに止まるので) ----
    private static readonly ConcurrentDictionary<string, List<SongInfo>> _lists = new();                                   // フォルダ → 曲
    private static readonly ConcurrentDictionary<string, (DateTime Time, long Size, SongInfo Info, string Wave)> _read = new();      // .tja → 読んだもの。ファイルが変わっていたら、読み直す
    private static Task _loading = Task.CompletedTask;

    /// <summary>すべてのフォルダの曲を、うしろで読む。2 回目からは、変わった .tja だけを読み直すので、曲を足したり消したりしても、つぎに開くときに出る。</summary>
    public static void Refresh()
    {
        if (!_loading.IsCompleted) return;
        _loading = Task.Run(() =>
        {
            try { foreach (var f in LoadFolders()) _lists[f.Dir] = LoadSongs(f.Dir); foreach (var f in LoadFolders()) if (f.Special) _special[f.Dir] = LoadSpecial(f.Dir); foreach (var (f, _) in DanSongs(_ => true)) LoadSong(f); }
            catch (Exception e) { Console.WriteLine($"[songs] 読めませんでした ({e.Message})"); }
        });
    }
    /// <summary>フォルダの曲。まだ読んでいなければ、ここで読む。</summary>
    public static List<SongInfo> Songs(string dir) => _lists.TryGetValue(dir, out var l) ? l : _lists[dir] = LoadSongs(dir);

    // ---- 特集: フォルダに TokusyuSong.json を置く。{ "Songs": [ "05-バラエティ/10 曲のフォルダ", ... ] } (songs からの場所。曲は、もとのジャンルに置いたまま) ----
    private const string SpecialFile = "TokusyuSong.json";
    private sealed class SpecialList { public List<string?>? Songs { get; set; } }
    private static readonly ConcurrentDictionary<string, List<SongInfo>> _special = new();

    /// <summary>フォルダを開いたときに出す曲。特集なら、書いてある曲を、その順に出してから、フォルダの中の曲。検索などで二重に出ないように、Songs には、特集の曲は入れない。</summary>
    public static List<SongInfo> FolderSongs(string dir) => _special.TryGetValue(dir, out var l) ? l : File.Exists(Path.Combine(dir, SpecialFile)) ? _special[dir] = LoadSpecial(dir) : Songs(dir);

    private static List<SongInfo> LoadSpecial(string dir)
    {
        var list = new List<SongInfo>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); string root = Path.GetFullPath(FindSongsDir()!), name = Path.GetFileName(dir); int lost = 0;
        void Add(IEnumerable<SongInfo> songs) { foreach (var s in songs) if (seen.Add(Path.GetFullPath(s.File))) list.Add(s); }
        try
        {
            var opt = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true, AllowTrailingCommas = true, ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip };
            var names = new Dictionary<string, ILookup<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in System.Text.Json.JsonSerializer.Deserialize<SpecialList>(ReadText(Path.Combine(dir, SpecialFile)), opt)?.Songs ?? new())
            {
                if (string.IsNullOrWhiteSpace(e)) continue;
                string p = Path.GetFullPath(Path.Combine(root, e.Trim().Replace('\\', '/').Trim('/')));
                if (!p.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) { lost++; continue; }      // songs の外は、見ない
                if (!Directory.Exists(p))
                {
                    // 曲を足すと、フォルダの番号がずれるので、同じジャンルの中で、番号のほかが同じ名前のものを探す (1 つだけのときに使う)
                    string genre = Path.Combine(root, Path.GetRelativePath(root, p).Split(Path.DirectorySeparatorChar)[0]);
                    if (!names.TryGetValue(genre, out var by)) names[genre] = by = (Directory.Exists(genre) ? Directory.GetDirectories(genre, "*", SearchOption.AllDirectories) : Array.Empty<string>()).ToLookup(NoNumber, StringComparer.OrdinalIgnoreCase);
                    var hit = by[NoNumber(p)].Take(2).ToArray();
                    if (hit.Length != 1) { lost++; Console.WriteLine($"[tokusyu] {name}: 見つかりません: {e}"); continue; }
                    p = hit[0];
                }
                Add(LoadSongs(p));
            }
        }
        catch (Exception e) { Console.WriteLine($"[tokusyu] {name} の {SpecialFile} を読めませんでした ({e.Message})"); }
        Add(LoadSongs(dir));
        Console.WriteLine($"[tokusyu] {name}: {list.Count} 曲 (見つからない {lost})"); return list;
    }
    /// <summary>「77 曲名」→「曲名」。</summary>
    private static string NoNumber(string dir) { string n = Path.GetFileName(dir), m = n.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimStart(); return m.Length > 0 ? m : n; }

    /// <summary>フォルダの中の、すべての .tja の、曲名 (TITLE:) と、コースごとのレベル (COURSE: / LEVEL:)。フォルダの名前の順。</summary>
    public static List<SongInfo> LoadSongs(string dir)
    {
        var files = Directory.GetFiles(dir, "*.tja", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.Ordinal);
        return files.Select(LoadSong).ToList();
    }

    /// <summary>1 つの .tja の、ヘッダーを読む (前に読んだときから変わっていなければ、覚えているもの)。</summary>
    public static SongInfo LoadSong(string f)
    {
        var fi = new FileInfo(f); if (!fi.Exists) return ReadSong(f).Info;
        var (time, size) = (fi.LastWriteTimeUtc, fi.Length);
        if (_read.TryGetValue(f, out var r) && r.Time == time && r.Size == size) return r.Info with { Wave = FindWave(Path.GetDirectoryName(f)!, r.Wave) };      // 音源は、足したり消したりされるので、毎回たしかめる
        var (info, wave) = ReadSong(f); _read[f] = (time, size, info, wave); return info;
    }
    private static (SongInfo Info, string Wave) ReadSong(string f)
    {
        string t = Path.GetFileNameWithoutExtension(f), tja = "", sub = "", subja = "", wave = ""; double demo = 0; int price = 0; string season = ""; var lv = new int[5]; var branch = new bool[5];      // branch: 譜面分岐があるコース
        try
        {
            int course = 3; bool gotTitle = false, gotSub = false;      // COURSE: がまだ出てこない LEVEL: は、おに
            foreach (var raw in ReadText(f).Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("#BRANCHSTART", StringComparison.OrdinalIgnoreCase) && course is >= 0 and < 5) branch[course] = true;
                if (line.Length == 0 || line[0] == '#' || line[0] == '/') continue;
                int c = line.IndexOf(':'); if (c < 0) continue;
                string key = line[..c].Trim().ToUpperInvariant(), val = line[(c + 1)..].Trim();
                if (key == "TITLE" && !gotTitle) { if (val.Length > 0) t = val; gotTitle = true; }
                else if (key == "TITLEJA" && tja.Length == 0) tja = val;
                else if (key == "SUBTITLE" && !gotSub) { sub = val; gotSub = true; }
                else if (key == "SUBTITLEJA" && subja.Length == 0) subja = val;
                else if (key == "WAVE" && wave.Length == 0) wave = val;
                else if (key == "LOCK") { var p = val.Split(','); if (int.TryParse(p[0].Trim(), out int v)) price = Math.Clamp(v, 0, DonMedal.Max); if (p.Length > 1) season = DonMedal.KeyOf(p[1].Trim()); }      // どんメダルショップの商品
                else if (key == "DEMOSTART" && demo == 0) double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out demo);
                else if (key == "COURSE") course = CourseIndex(val, course);
                else if (key == "LEVEL" && int.TryParse(val, out int l) && course >= 0 && course < 5 && lv[course] == 0) lv[course] = Math.Max(1, l);
            }
        }
        catch { }
        if (tja.Length > 0) t = tja;       // 日本語表示: TITLEJA / SUBTITLEJA があれば、そちらを使う
        if (subja.Length > 0) sub = subja;
        sub = sub.TrimStart('-', '+').Trim().Replace("\\n", "\n");          // 先頭の "--" は、表示しない。"\n" と書いてあるところは、改行 (サブタイトルが 2 行になる)
        return (new SongInfo(t, sub, lv, FindWave(Path.GetDirectoryName(f)!, wave), Math.Max(0, demo), f, branch, price, season), wave);
    }

    /// <summary>WAVE: のファイル。なければ null (音は出さない)。わざと名前を変えたり、音源を消したりしている曲があるので、ほかの音源を代わりに探さないこと。</summary>
    private static string? FindWave(string dir, string wave)
    {
        if (wave.Length == 0) return null;
        string p = Path.Combine(dir, wave);
        return File.Exists(p) ? p : null;
    }

    public static int CourseIndex(string v, int def)
    {
        switch (v.Trim().ToLowerInvariant())
        {
            case "easy": case "0": return 0;
            case "normal": case "1": return 1;
            case "hard": case "2": return 2;
            case "oni": case "3": return 3;
            case "edit": case "ura": case "4": return 4;
            default: return def;
        }
    }

    /// <summary>UTF-8 で読めなければ、Shift-JIS として読む (古い .tja は Shift-JIS)。</summary>
    public static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try { return new System.Text.UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (System.Text.DecoderFallbackException)
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            return System.Text.Encoding.GetEncoding(932).GetString(bytes);
        }
    }

    /// <summary>ジャンルの名前 → バー・背景・bar_pop の番号。ないものは 0 (特集)。</summary>
    public static string GenreNumber(string genre)
    {
        (string Key, string No)[] map = { ("ポップス", "1"), ("キッズ", "2"), ("アニメ", "3"), ("ボーカロイド", "4"), ("ゲーム", "5"), ("バラエティ", "6"), ("ナムコ", "7"), ("クラシック", "8") };
        foreach (var (k, n) in map) if (genre.Contains(k)) return n;
        return "0";
    }
}
