using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>1 人分の記録 (読んだときのもの)。</summary>
public sealed class PlayRecords
{
    private readonly Dictionary<string, int[]> _scores, _crowns;
    public PlayRecords(int cardNo) { _scores = BestScores.Load(cardNo, BestScores.ScoreFile) ?? new(); _crowns = BestScores.Load(cardNo, BestScores.CrownFile) ?? new(); }

    private static int Of(Dictionary<string, int[]> all, string tja, int course)
        => BestScores.Key(tja) is { } k && all.TryGetValue(k, out var s) && s != null && course >= 0 && course < s.Length ? s[course] : 0;
    /// <summary>この曲の記録が、1 つでもあるか。</summary>
    public bool Has(string tja) => (_scores.Count > 0 || _crowns.Count > 0) && BestScores.Key(tja) is { } k && (_scores.ContainsKey(k) || _crowns.ContainsKey(k));
    /// <summary>自己ベスト。記録がなければ 0。</summary>
    public int Score(string tja, int course) => Of(_scores, tja, course);
    /// <summary>王冠: 0 なし / 1 銀 (クリア) / 2 金 (フルコンボ) / 3 虹 (ドンダフルコンボ)。</summary>
    public int Crown(string tja, int course) => Math.Clamp(Of(_crowns, tja, course), 0, 3);
    /// <summary>記録がある譜面の、点数と王冠 (0 = なし)。もう songs にない曲は、数えない。</summary>
    public IEnumerable<(int Score, int Crown)> All(int[] courses)
    {
        if (SongLibrary.FindSongsDir() is not { } dir) yield break;
        var keys = new HashSet<string>(_scores.Keys); keys.UnionWith(_crowns.Keys);
        foreach (var k in keys)
        {
            string tja = Path.Combine(dir, k);
            if (!File.Exists(tja)) continue;
            foreach (int c in courses) if (Score(tja, c) > 0 || Crown(tja, c) > 0) yield return (Score(tja, c), Crown(tja, c));
        }
    }
    /// <summary>スコアランク (0〜6)。なければ -1。</summary>
    public int Rank(string tja, int course) => ScoreRankView.RankOf(Score(tja, course));
}

/// <summary>
/// 自己ベストの点数と、王冠。アカウントごとに、Saves/{カード番号}/ の BestScores.json と Crowns.json に保存する (songs からの相対パス → コースごとの値。0 = 記録なし)。
/// ゲスト (カード番号 0) は、記録しない。
/// </summary>
public static class BestScores
{
    public const string ScoreFile = "BestScores.json", CrownFile = "Crowns.json";
    private const int Courses = 5;
    private static string PathOf(int cardNo, string file) => Path.Combine(Favorites.SavesDir(cardNo), file);
    public static string? Key(string tja)
    {
        if (SongLibrary.FindSongsDir() is not { } dir) return null;
        // GetRelativePath は、フォルダの名前に "~" があると、呼ぶたびにディスクを調べるので遅い (短い名前かもしれないため)。songs の中とわかるときは、切り取るだけにする
        bool inside = tja.Length > dir.Length + 1 && tja[dir.Length] is '\\' or '/' && tja.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && !tja.Contains("..") && !tja.Contains("\\.\\");
        return (inside ? tja[(dir.Length + 1)..] : Path.GetRelativePath(dir, tja)).Replace('\\', '/');
    }

    // ファイルがなければ空。読めなければ null (上書きしない)
    internal static Dictionary<string, int[]>? Load(int cardNo, string file)
    {
        if (cardNo <= 0) return new();
        string p = PathOf(cardNo, file);
        try { return File.Exists(p) ? JsonSerializer.Deserialize<Dictionary<string, int[]>>(File.ReadAllText(p)) : new(); }
        catch (Exception e) { Console.WriteLine($"[best] {p} を読めませんでした ({e.Message})"); return null; }
    }

    /// <summary>これまでのベスト。記録がなければ 0。</summary>
    public static int Get(int cardNo, string tja, int course)
        => cardNo > 0 && Key(tja) is { } k && Load(cardNo, ScoreFile) is { } all && all.TryGetValue(k, out var s) && s != null && course >= 0 && course < s.Length ? s[course] : 0;

    /// <summary>点数と王冠を、それぞれ、これまでより良ければ記録する。crown = 0 なし / 1 銀 / 2 金 / 3 虹。</summary>
    public static void Put(int cardNo, string tja, int course, int score, int crown) { PutIn(cardNo, ScoreFile, tja, course, score); PutIn(cardNo, CrownFile, tja, course, crown); }

    private static void PutIn(int cardNo, string file, string tja, int course, int value)
    {
        if (cardNo <= 0 || course is < 0 or >= Courses || Key(tja) is not { } k || Load(cardNo, file) is not { } all) return;
        var s = all.TryGetValue(k, out var old) && old != null ? old : new int[Courses];
        if (s.Length < Courses) Array.Resize(ref s, Courses);
        if (value <= s[course]) return;
        s[course] = value; all[k] = s;
        try
        {
            string p = PathOf(cardNo, file), tmp = p + ".tmp"; Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            File.Move(tmp, p, true);
        }
        catch (Exception e) { Console.WriteLine($"[best] 保存できませんでした ({e.Message})"); }
    }
}
