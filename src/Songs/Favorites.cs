using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>お気に入りの曲。アカウントごとに、Saves/{カード番号}/Favorites.json に保存する (songs からの相対パスを、登録した順に並べた配列)。</summary>
public sealed class Favorites
{
    private readonly string _path; private readonly string? _songs;
    private readonly List<string> _list = new();
    private readonly bool _broken;            // 読めなかったファイルは、上書きしない

    public static string SavesDir(int cardNo) => Path.Combine(Directory.GetParent(Env.Content)?.FullName ?? AppContext.BaseDirectory, "Saves", cardNo.ToString());

    public Favorites(int cardNo)
    {
        _path = Path.Combine(SavesDir(cardNo), "Favorites.json"); _songs = SongLibrary.FindSongsDir();
        try { if (File.Exists(_path)) _list.AddRange(JsonSerializer.Deserialize<string[]>(File.ReadAllText(_path)) ?? Array.Empty<string>()); }
        catch (Exception e) { _broken = true; Console.WriteLine($"[favorite] {_path} を読めませんでした ({e.Message})"); }
    }

    private static string Key(string tja) => BestScores.Key(tja)!;

    /// <summary>登録していなければ登録、していれば解除。返り値 = 登録された。保存できなければ null。</summary>
    public bool? Toggle(string tja)
    {
        if (_songs == null || _broken) return null;
        string k = Key(tja); int i = _list.IndexOf(k);
        if (i >= 0) _list.RemoveAt(i); else _list.Add(k);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_list, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            File.Move(tmp, _path, true);
            return i < 0;
        }
        catch (Exception e)
        {
            if (i >= 0) _list.Insert(i, k); else _list.Remove(k);
            Console.WriteLine($"[favorite] 保存できませんでした ({e.Message})"); return null;
        }
    }

    /// <summary>登録した曲の .tja (いまもあるものだけ)。</summary>
    public List<string> Files()
    {
        var l = new List<string>();
        if (_songs != null) foreach (var k in _list) { string p = Path.GetFullPath(Path.Combine(_songs, k)); if (File.Exists(p)) l.Add(p); }
        return l;
    }
}
