using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>
/// マイフォルダ: 曲検索 (F3) の条件に、名前をつけて取っておいたもの。選曲画面に、その条件に合う曲だけのフォルダが並ぶ。
/// アカウントごとに、Saves/{カード番号}/MyFolders.json に保存する ([{"Name": "名前", "Query": "★10 おに Crown=None"}, …])。
/// </summary>
public sealed class MyFolders
{
    public sealed class Entry { public string Name { get; set; } = ""; public string Query { get; set; } = ""; }
    private readonly string _path; private readonly bool _broken;       // 読めなかったファイルは、上書きしない
    public readonly List<Entry> List = new();

    public MyFolders(int cardNo)
    {
        _path = Path.Combine(Favorites.SavesDir(cardNo), "MyFolders.json");
        try { if (File.Exists(_path)) foreach (var e in JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(_path), new JsonSerializerOptions { AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip }) ?? Array.Empty<Entry>()) if (!string.IsNullOrWhiteSpace(e?.Name) && !string.IsNullOrWhiteSpace(e.Query)) List.Add(e); }
        catch (Exception e) { _broken = true; Console.WriteLine($"[myfolder] {_path} を読めませんでした ({e.Message})"); }
    }

    /// <summary>取っておく。old があれば、それを書きかえる。同じ名前のものがあれば、それも置きかわる (仮)。保存できなければ null。</summary>
    public Entry? Put(string name, string query, Entry? old)
    {
        var was = new List<Entry>(List); var e = new Entry { Name = name, Query = query };
        int at = old != null ? List.IndexOf(old) : List.FindIndex(x => x.Name == name);
        if (at >= 0) List[at] = e; else List.Add(e);
        List.RemoveAll(x => x != e && x.Name == name);
        if (Save()) return e;
        List.Clear(); List.AddRange(was); return null;
    }
    public bool Remove(Entry e) { int i = List.IndexOf(e); if (i < 0) return false; List.RemoveAt(i); if (Save()) return true; List.Insert(i, e); return false; }

    private bool Save()
    {
        if (_broken) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!); string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(List, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            File.Move(tmp, _path, true); return true;
        }
        catch (Exception e) { Console.WriteLine($"[myfolder] 保存できませんでした ({e.Message})"); return false; }
    }
}
