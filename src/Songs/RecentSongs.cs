using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>最近あそんだ曲。アカウントごとに、Saves/{カード番号}/Recent.json に保存する (songs からの相対パスを、新しい順に並べた配列)。演奏が始まったときに入れる。ゲストは、残さない。</summary>
public static class RecentSongs
{
    private const int Max = 20;
    private static string PathOf(int cardNo) => Path.Combine(Favorites.SavesDir(cardNo), "Recent.json");

    // ファイルがなければ空。読めなければ null (上書きしない)
    private static List<string>? Load(int cardNo)
    {
        string p = PathOf(cardNo);
        try { return File.Exists(p) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(p)) ?? new() : new(); }
        catch (Exception e) { Console.WriteLine($"[recent] {p} を読めませんでした ({e.Message})"); return null; }
    }

    /// <summary>いちばん前に入れる。もう入っていれば、前に動かす。</summary>
    public static void Add(int cardNo, string tja)
    {
        if (cardNo <= 0 || BestScores.Key(tja) is not { } k || Load(cardNo) is not { } l) return;
        l.RemoveAll(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase)); l.Insert(0, k);
        if (l.Count > Max) l.RemoveRange(Max, l.Count - Max);
        try
        {
            string p = PathOf(cardNo), tmp = p + ".tmp"; Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(l, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            File.Move(tmp, p, true);
        }
        catch (Exception e) { Console.WriteLine($"[recent] 保存できませんでした ({e.Message})"); }
    }

    /// <summary>あそんだ曲の .tja (いまもあるものだけ)。</summary>
    public static List<string> Files(int cardNo)
    {
        var r = new List<string>();
        if (cardNo > 0 && SongLibrary.FindSongsDir() is { } dir && Load(cardNo) is { } l)
            foreach (var k in l) { string p = Path.GetFullPath(Path.Combine(dir, k)); if (File.Exists(p)) r.Add(p); }
        return r;
    }
}
