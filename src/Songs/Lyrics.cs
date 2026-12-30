using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace MonoTaiko;

/// <summary>歌詞の 1 つ分。Time = 曲の頭からの秒。次の歌詞まで出る (Text が空なら、消す)。Branch: 分岐の中に書いてあれば、その譜面 (-1 = どれでも)。</summary>
public sealed record Lyric(double Time, string Text, int Branch = -1);

/// <summary>
/// 歌詞を集める。使う順:
///   1. 譜面の LYRICS: / LYRICFILE: に書いてあるファイル (.lrc か .vtt)
///   2. 譜面の中の #LYRIC (\n で改行。文字なしで消す)
///   3. 譜面か音源と同じ名前の .lrc / .vtt
/// </summary>
public static class Lyrics
{
    public static List<Lyric> For(string tja, string? wave, Chart c)
    {
        string dir = Path.GetDirectoryName(tja) ?? "";
        if (c.LyricFile.Length > 0)
            foreach (var name in new[] { c.LyricFile, c.LyricFile.Split(',')[0].Trim() })
                if (File.Exists(Path.Combine(dir, name)) && Read(Path.Combine(dir, name)) is { Count: > 0 } named) return named;
        if (c.Lyrics.Count > 0) return c.Lyrics.Select(x => x with { Time = x.Time - c.Offset }).ToList();
        foreach (var f in new[] { tja, wave })
            foreach (var ext in new[] { ".lrc", ".vtt" })
                if (!string.IsNullOrEmpty(f) && Path.ChangeExtension(f, ext) is var p && File.Exists(p) && Read(p) is { Count: > 0 } same) return same;
        return new();
    }

    private static List<Lyric> Read(string file)
    {
        try { var s = SongLibrary.ReadText(file); return s.TrimStart('\uFEFF').StartsWith("WEBVTT", StringComparison.Ordinal) ? Vtt(s) : Lrc(s); }
        catch (Exception e) { Console.WriteLine($"[lyric] {file} を読めませんでした ({e.Message})"); return new(); }
    }

    private static double Sec(string min, string sec) => int.Parse(min, CultureInfo.InvariantCulture) * 60 + double.Parse(sec.Replace(':', '.').Replace(',', '.'), CultureInfo.InvariantCulture);

    private static readonly Regex Stamp = new(@"\G\s*\[(\d{1,4}):(\d{1,2}(?:[.:]\d+)?)\]"), Word = new(@"<\d+:\d+(?:[.:]\d+)?>"), Shift = new(@"^\s*\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase);
    // [分:秒.xx]歌詞。1 行に時刻がいくつあってもいい。[offset:ミリ秒] は、プラスなら早く出す。同じ時刻の行は、2 行にして出す
    private static List<Lyric> Lrc(string s)
    {
        var r = new List<Lyric>(); double shift = 0;
        foreach (var raw in s.Split('\n'))
        {
            string line = raw.Trim(); if (Shift.Match(line) is { Success: true } o) { shift = int.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0; continue; }
            var at = new List<double>(); int end = 0;
            for (var m = Stamp.Match(line); m.Success; m = m.NextMatch()) { at.Add(Sec(m.Groups[1].Value, m.Groups[2].Value)); end = m.Index + m.Length; }
            string text = Word.Replace(line[end..], "").Trim(); foreach (double t in at) r.Add(new(t, text));
        }
        return r.GroupBy(x => x.Time).OrderBy(g => g.Key).Select(g => new Lyric(g.Key - shift, string.Join("\n", g.Select(x => x.Text).Where(x => x.Length > 0).Distinct()))).ToList();
    }

    private static readonly Regex Range = new(@"^(?:(\d+):)?(\d{1,2}):(\d{1,2}[.,]\d+)\s*-->\s*(?:(\d+):)?(\d{1,2}):(\d{1,2}[.,]\d+)"), Tag = new("<[^>]*>");
    // WebVTT。ふりがな (<rt>) と、ほかの言葉の訳 (<lang xx> から後ろ) は出さない
    private static List<Lyric> Vtt(string s)
    {
        var r = new List<Lyric>(); var lines = s.Replace("\r", "").Split('\n'); double shift = Regex.Match(lines[0], @"Offset:\s*([+-]?[\d.]+)", RegexOptions.IgnoreCase) is { Success: true } o ? double.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        static double T(Match m, int i) => (m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) * 3600 : 0) + Sec(m.Groups[i + 1].Value, m.Groups[i + 2].Value);
        for (int i = 1; i < lines.Length; i++)
        {
            if (Range.Match(lines[i].Trim()) is not { Success: true } m) continue;
            var body = new List<string>(); while (i + 1 < lines.Length && lines[i + 1].Trim().Length > 0) body.Add(lines[++i]);
            string text = string.Join("\n", body); int lang = text.IndexOf("<lang", StringComparison.OrdinalIgnoreCase); if (lang >= 0) text = text[..lang];
            text = WebUtility.HtmlDecode(Tag.Replace(Regex.Replace(text, "<rt>.*?</rt>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline), "")).Trim();
            double from = T(m, 1) + shift; if (r.Count > 0 && r[^1].Text.Length == 0 && r[^1].Time >= from) r.RemoveAt(r.Count - 1);       // すぐ次があれば、間で消さない
            r.Add(new(from, text)); r.Add(new(T(m, 4) + shift, ""));
        }
        return r.OrderBy(x => x.Time).ToList();
    }
}
