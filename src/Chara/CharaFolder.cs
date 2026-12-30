using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MonoTaiko;

/// <summary>
/// キャラの番号 → 99.global/chara/ の「番号.名前」のフォルダ。
/// default/ = はじめからいるキャラ (00.donchan = 0、01.katsuchan = 1 …)、custom/ = 自分で入れたキャラ (番号に 1000 を足す。00.kumamon = 1000)。
/// </summary>
public static class CharaFolder
{
    private const int CustomBase = 1000;
    /// <summary>AIバトル演奏の相手 (ai/00.aidon)。えらぶ一覧には出ない。</summary>
    public const int AiDon = -1;
    private static string Root(string kind) => Path.Combine(Env.Default, "graphics", "99.global", "chara", kind);

    /// <summary>番号のフォルダがなければ、0 (どんちゃん)。</summary>
    public static string Get(int no)
    {
        if (no == AiDon && Path.Combine(Root("ai"), "00.aidon") is var ai && Skin.DirExists(ai)) return ai;
        var all = All();
        foreach (var c in all) if (c.No == no) return c.Dir;
        foreach (var c in all) if (c.No == 0) return c.Dir;
        return Path.Combine(Root("default"), "00.donchan");
    }

    /// <summary>えらべるキャラ (番号の順)。同じ番号が 2 つあるときは、先のほう。</summary>
    public static List<(int No, string Name, string Dir)> All()
    {
        var r = new List<(int No, string Name, string Dir)>();
        foreach (var (kind, add) in new[] { ("default", 0), ("custom", CustomBase) })
        {
            string root = Root(kind);
            if (!Skin.DirExists(root)) continue;
            foreach (var d in Skin.GetDirs(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string n = Path.GetFileName(d); int dot = n.IndexOf('.');
                if (dot <= 0 || !int.TryParse(n[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out int k) || k >= CustomBase) continue;
                if (!r.Exists(x => x.No == k + add)) r.Add((k + add, n[(dot + 1)..], d));
            }
        }
        return r.OrderBy(x => x.No).ToList();
    }

    /// <summary>画面に出す名前 (フォルダの名前の、「番号.」のうしろ)。</summary>
    public static string NameOf(int no)
    {
        var all = All(); int i = Math.Max(0, all.FindIndex(x => x.No == no));
        return all.Count == 0 ? "" : all[i].Name switch { "donchan" => "どんちゃん", "katsuchan" => "かっちゃん", var n => n };
    }

    /// <summary>段位 (0 = 五級 … 18 = 達人) に合格したときの、着がえた姿の待ち動作のフォルダ (dan-i/「番号.名前」/songselect/select_loop、なければ normal)。画像がなければ null。</summary>
    public static string? Costume(int plate)
    {
        var dirs = new List<string>();
        if (Environment.GetEnvironmentVariable("MT_COSTUME") is { Length: > 0 } dev) dirs.Add(Path.Combine(Root("."), dev));       // 開発用: "custom/00.kumamon" など
        else if (Skin.DirExists(Root("dan-i"))) dirs.AddRange(Skin.GetDirs(Root("dan-i")).Where(d => Path.GetFileName(d).StartsWith($"{plate:00}.", StringComparison.Ordinal)));
        foreach (var d in dirs)
            foreach (var n in new[] { Path.Combine("songselect", "select_loop"), "normal" })
                if (Path.Combine(d, n) is var p && Skin.DirExists(p) && Skin.GetFiles(p, "*.png").Any()) return p;
        return null;
    }

    /// <summary>となりのキャラ (dir = +1 / -1)。端まで行ったら、反対の端。</summary>
    public static int Next(int no, int dir)
    {
        var all = All(); if (all.Count == 0) return no;
        int i = Math.Max(0, all.FindIndex(x => x.No == no));
        return all[(i + dir + all.Count) % all.Count].No;
    }

    /// <summary>カードの PlayerData.json の、キャラの番号だけを書きかえる (ほかの項目は、そのまま)。</summary>
    public static void SaveToCard(int cardNo, int no)
    {
        try
        {
            string p = Path.Combine(Favorites.SavesDir(cardNo), "PlayerData.json");
            if (!Skin.Exists(p) || System.Text.Json.Nodes.JsonNode.Parse(Skin.ReadAllText(p)) is not System.Text.Json.Nodes.JsonObject o) return;
            o["Chara"] = no;
            var opt = new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            File.WriteAllText(p, o.ToJsonString(opt));
        }
        catch (Exception e) { Console.WriteLine($"[chara] 保存できませんでした ({e.Message})"); }
    }
}
