using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>AIバトル演奏の記録: 合計の勝利数と、譜面ごとの、区間の王冠。Saves/{カード番号}/AiBattle.json。ゲストは記録しない。</summary>
public sealed class AiRecords
{
    public int Wins { get; set; }
    /// <summary>「songs からの相対パス|コース」→ 区間ごとの王冠 (0 なし / 1 銀 / 2 金 / 3 虹)。</summary>
    public Dictionary<string, int[]> Crowns { get; set; } = new();

    private static string PathOf(int card) => Path.Combine(Favorites.SavesDir(card), "AiBattle.json");
    private static string? KeyOf(string tja, int course) => BestScores.Key(tja) is { } k ? k + "|" + course : null;
    /// <summary>読めなければ null (上書きしない)。ファイルがなければ、空。</summary>
    public static AiRecords? Load(int card)
    {
        if (card <= 0) return new();
        string p = PathOf(card);
        try { return File.Exists(p) ? JsonSerializer.Deserialize<AiRecords>(File.ReadAllText(p)) : new(); }
        catch (Exception e) { Console.WriteLine($"[ai] {p} を読めませんでした ({e.Message})"); return null; }
    }
    public int[]? Of(string tja, int course) => KeyOf(tja, course) is { } k && Crowns.TryGetValue(k, out var c) ? c : null;

    /// <summary>勝ったら 1 勝を足し、区間の王冠は、これまでより良いものだけ残す。</summary>
    public static int Put(int card, string tja, int course, AiResult r)
    {
        if (card <= 0 || KeyOf(tja, course) is not { } k || Load(card) is not { } a) return 0;
        if (r.Won) a.Wins++;
        var old = a.Crowns.GetValueOrDefault(k); var now = r.Crowns.Select(c => c + 1).ToArray();
        if (old != null && old.Length == now.Length) for (int i = 0; i < now.Length; i++) now[i] = Math.Max(now[i], old[i]);
        a.Crowns[k] = now;
        try
        {
            string p = PathOf(card), tmp = p + ".tmp"; Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(a, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            File.Move(tmp, p, true);
        }
        catch (Exception e) { Console.WriteLine($"[ai] 保存できませんでした ({e.Message})"); }
        return r.Won ? a.Wins : 0;
    }

    // ごほうびが出る合計の勝利数 (攻略 Wiki の表から)。ごほうびそのものは、まだない
    private static readonly int[] Rewards = { 1, 2, 10, 25, 50, 75, 100, 125, 150, 175, 200, 250, 300, 350, 400, 500, 600, 765, 876, 1000, 2000, 3000, 4000, 5000, 10000 };
    /// <summary>次のごほうびまでの勝利数。もうなければ 0。</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int Next => NextOf(Wins);
    public static int NextOf(int wins) { foreach (int r in Rewards) if (r > wins) return r - wins; return 0; }
}
