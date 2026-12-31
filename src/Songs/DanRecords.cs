using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>段位 1 つ分の記録。</summary>
public sealed class DanRecord
{
    /// <summary>合格の印: 0 なし / 1〜3 赤合格 / 4〜6 金合格 (輪が 白・金・虹 の順)。</summary>
    public int Mark { get; set; }
    /// <summary>段位の番号 (札の番号)、何曲めまで見たか。</summary>
    public int Plate { get; set; }
    public int Seen { get; set; }
    /// <summary>自己ベスト: 魂ゲージ (%)、条件ごとの数 (1 曲ごとの条件は、曲の数だけ)。「未満」の条件は、少ないほうが良い。3 曲とも終わるまでは null。</summary>
    public int Gauge { get; set; }
    public int[][]? Values { get; set; }
}

/// <summary>段位道場の記録。Saves/{カード番号}/Dan.json (dan.json の、songs からの相対パス → 記録)。ゲストは記録しない。</summary>
public sealed class DanRecords
{
    private readonly int _card; private readonly Dictionary<string, DanRecord>? _all;       // null: 読めなかったので、上書きしない
    private string PathOf => Path.Combine(Favorites.SavesDir(_card), "Dan.json");
    public DanRecords(int cardNo)
    {
        _card = cardNo; if (cardNo <= 0) { _all = new(); return; }
        try { _all = File.Exists(PathOf) ? JsonSerializer.Deserialize<Dictionary<string, DanRecord>>(File.ReadAllText(PathOf)) : new(); }
        catch (Exception e) { Console.WriteLine($"[dan] {PathOf} を読めませんでした ({e.Message})"); }
    }

    public DanRecord? Get(DanCourse c) => _all != null && BestScores.Key(c.File) is { } k && _all.TryGetValue(k, out var r) ? r : null;
    /// <summary>これまでに合格した、いちばん上の段位と、その合格の印 (なければ -1)。創作と外伝は、数えない。</summary>
    public (int Plate, int Mark) Best() { var b = (Plate: -1, Mark: 0); if (_all != null) foreach (var r in _all.Values) if (r is { Mark: > 0, Plate: >= 0 and < 19 } && (r.Plate, r.Mark).CompareTo(b) > 0) b = (r.Plate, r.Mark); return b; }
    public int Highest() => Best().Plate;

    public void Put(DanRun run, double points)
    {
        if (_card <= 0 || _all == null || BestScores.Key(run.Course.File) is not { } k) return;
        var c = run.Course; if (!_all.TryGetValue(k, out var r) || r == null) _all[k] = r = new DanRecord();
        r.Plate = c.Plate; r.Seen = Math.Max(r.Seen, run.Index + 1); r.Mark = Math.Max(r.Mark, run.Mark(points));
        if (run.Last)          // とちゅうで終わったときは、自己ベストにしない (仮)
        {
            bool fresh = r.Values == null || r.Values.Length != c.Conditions.Count; if (fresh) { r.Values = new int[c.Conditions.Count][]; r.Gauge = 0; }
            r.Gauge = Math.Max(r.Gauge, (int)(points / 100));
            for (int i = 0; i < c.Conditions.Count; i++)
            {
                var x = c.Conditions[i]; int n = x.PerSong ? c.Songs.Count : 1; var old = fresh ? null : r.Values![i]; if (old != null && old.Length != n) old = null;
                var now = new int[n]; for (int s = 0; s < n; s++) { int v = run.Value(x, s); now[s] = old == null ? v : x.Less ? Math.Min(old[s], v) : Math.Max(old[s], v); }
                r.Values![i] = now;
            }
        }
        try
        {
            string tmp = PathOf + ".tmp"; Directory.CreateDirectory(Path.GetDirectoryName(PathOf)!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(_all, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })); File.Move(tmp, PathOf, true);
        }
        catch (Exception e) { Console.WriteLine($"[dan] 記録を保存できませんでした ({e.Message})"); }
    }
}
