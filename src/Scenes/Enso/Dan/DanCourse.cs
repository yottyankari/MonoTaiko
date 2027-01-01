using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>段位の 1 コース (dan.json): 3 曲と、魂ゲージ・そのほかの条件。</summary>
public sealed class DanCourse
{
    public enum Kind { Great, Good, Miss, Roll, HitCount, Combo, Score }
    public sealed record Song(string Tja, int Course, string Genre, bool Hidden = false);      // Hidden: えらぶ画面で「？？？」にする
    /// <summary>赤合格と金合格の数。</summary>
    public readonly record struct Border(int Red, int Gold);
    /// <summary>条件。Borders が 1 つなら 3 曲の合計、2 つ以上なら 1 曲ごと。</summary>
    public sealed record Condition(Kind Kind, Border[] Borders)
    {
        public bool PerSong => Borders.Length > 1;
        /// <summary>「未満」の条件 (可・不可)。ほかは「以上」。</summary>
        public bool Less => Kind is Kind.Good or Kind.Miss;
        public string Name => Kind switch { Kind.Great => "良の数", Kind.Good => "可の数", Kind.Miss => "不可の数", Kind.Roll => "連打数", Kind.HitCount => "たたけた数", Kind.Combo => "最大コンボ数", _ => "スコア" };
        public Border Of(int song) => Borders[PerSong ? Math.Min(song, Borders.Length - 1) : 0];
    }

    public string Title = "", File = ""; public int Plate; public readonly List<Song> Songs = new(); public Border Gauge = new(100, 100); public readonly List<Condition> Conditions = new();

    public static DanCourse Load(string file)
    {
        string dir = Path.GetDirectoryName(file)!; var d = new DanCourse { File = file };
        using var doc = JsonDocument.Parse(SongLibrary.ReadText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); var r = doc.RootElement;
        d.Title = r.TryGetProperty("title", out var t) ? t.GetString() ?? "" : ""; d.Plate = Int(r, "danIndex", 0); if (d.Plate == 19) d.Plate = 20;        // 19 は欠番なので、外伝にする
        foreach (var s in r.GetProperty("danSongs").EnumerateArray())
            d.Songs.Add(new Song(Path.Combine(dir, s.GetProperty("path").GetString() ?? ""), Int(s, "difficulty", 3), s.TryGetProperty("genre", out var g) ? g.GetString() ?? "" : "", s.TryGetProperty("isHidden", out var h) && h.ValueKind == JsonValueKind.True));
        if (d.Songs.Count == 0) throw new InvalidDataException("曲がありません");
        if (r.TryGetProperty("conditionGauge", out var c)) d.Gauge = Read(c);
        if (r.TryGetProperty("conditions", out var list))
            foreach (var x in list.EnumerateArray())
            {
                string type = x.GetProperty("type").GetString() ?? "";
                if (!Enum.TryParse(type, true, out Kind k)) { Console.WriteLine($"[dan] 知らない条件: {type}"); continue; }
                var b = x.GetProperty("threshold").EnumerateArray().Select(Read).ToArray(); if (b.Length > 0) d.Conditions.Add(new Condition(k, b));
            }
        return d;
        static Border Read(JsonElement e) => new(Int(e, "red", 0), Int(e, "gold", 0));
    }
    private static int Int(JsonElement e, string name, int def) => e.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : def;
}
