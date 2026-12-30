using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>
/// スキン。Content/{名前}/ に、default と同じ並びで graphics/・sounds/・fontconfig.json を置く。どれを使うかは Content/skinconfig.json ({ "skin": "名前" })。
/// コードの中では、いつも Content/default/... の場所で書く。開くときに、スキンに同じ場所のファイルがあれば、そちらを開く (なければ default)。
/// </summary>
public static class Skin
{
    public const string DefaultName = "default";
    public static string Current { get; private set; } = DefaultName;
    private static string? _root;                       // いまのスキンのフォルダ (default なら null)
    private static readonly string Base = Path.GetFullPath(Env.Default);
    private static string ConfigPath => Path.Combine(Env.Content, "skinconfig.json");

    /// <summary>えらべるスキン (default が先頭)。graphics / sounds / fontconfig.json / nameconfig.json のどれかがあるフォルダ。</summary>
    public static List<string> All()
    {
        var r = new List<string> { DefaultName };
        if (Directory.Exists(Env.Content))
            r.AddRange(Directory.GetDirectories(Env.Content).Where(IsSkin).Select(d => Path.GetFileName(d)!).Where(n => !Same(n, DefaultName)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        return r;
    }
    private static bool IsSkin(string d) => Directory.Exists(Path.Combine(d, "graphics")) || Directory.Exists(Path.Combine(d, "sounds")) || File.Exists(Path.Combine(d, "fontconfig.json")) || File.Exists(Path.Combine(d, PlayerNames.File));
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>となりのスキン (dir = +1 / -1)。</summary>
    public static string Next(string name, int dir) { var all = All(); int i = Math.Max(0, all.FindIndex(n => Same(n, name))); return all[(i + dir + all.Count) % all.Count]; }

    /// <summary>起動のとき: skinconfig.json のスキンにする (そのフォルダがなければ default)。</summary>
    public static void Load()
    {
        string name = DefaultName;
        try
        {
            if (File.Exists(ConfigPath))
            {
                using var j = JsonDocument.Parse(File.ReadAllText(ConfigPath), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                if (j.RootElement.TryGetProperty("skin", out var s) && s.GetString() is { Length: > 0 } n) name = n;
            }
        }
        catch (Exception e) { Console.WriteLine($"[skin] skinconfig.json を読めませんでした ({e.Message})"); }
        if (Environment.GetEnvironmentVariable("MT_SKIN") is { Length: > 0 } dev) name = dev;       // 開発用: 設定ファイルを書きかえずに、このスキンで試す
        Use(name);
    }

    private static void Use(string name)
    {
        var found = All().Find(n => Same(n, name));
        if (found == null) Console.WriteLine($"[skin] {name} がないので、default を使います");
        Current = found ?? DefaultName;
        _root = Current == DefaultName ? null : Path.GetFullPath(Path.Combine(Env.Content, Current));
        Console.WriteLine($"[skin] {Current}");
        PlayerNames.Load();
    }

    /// <summary>スキンを変えて、skinconfig.json に書き、とっておいた素材を捨てる。このあと、画面を作りなおすこと。</summary>
    public static void Change(GameContext ctx, string name)
    {
        if (Environment.GetEnvironmentVariable("MT_SKIN") is { Length: > 0 } dev) name = dev;       // 開発用: 設定ファイルを書きかえずに、このスキンで試す
        Use(name);
        try { File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new Dictionary<string, string> { ["skin"] = Current }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })); }
        catch (Exception e) { Console.WriteLine($"[skin] 保存できませんでした ({e.Message})"); }
        SongLoading.DropCache(); ModeBar.DropCache(); OptionIcons.DropCache(); ImageSeq.DropCache(); TaikoTone.DropCache(); CharaSet.DropPrepared();
        ctx.Fonts = new FontProvider();
        Credits.Preload();
    }

    // ---- 開く。path は、Content/default/ の中の場所 (それ以外の場所は、そのまま) ----
    /// <summary>スキンの中の、同じ場所 (default のとき・default の外のときは null)。</summary>
    private static string? InSkin(string path)
    {
        if (_root == null) return null;
        string f = Path.GetFullPath(path);
        return f.Length > Base.Length && f[Base.Length] is '\\' or '/' && f.StartsWith(Base, StringComparison.OrdinalIgnoreCase) ? _root + f[Base.Length..] : null;
    }
    /// <summary>ほんとうに開くファイル。</summary>
    public static string PathOf(string path) => InSkin(path) is { } p && File.Exists(p) ? p : path;
    /// <summary>スキンが、このファイルを持っているか。</summary>
    public static bool Has(string path) => InSkin(path) is { } p && File.Exists(p);

    public static bool Exists(string path) => File.Exists(PathOf(path));
    public static FileStream OpenRead(string path) => File.OpenRead(PathOf(path));
    public static string ReadAllText(string path) => File.ReadAllText(PathOf(path));
    public static byte[] ReadAllBytes(string path) => File.ReadAllBytes(PathOf(path));
    public static string[] ReadAllLines(string path) => File.ReadAllLines(PathOf(path));
    public static string[] ReadAllLines(string path, System.Text.Encoding enc) => File.ReadAllLines(PathOf(path), enc);
    public static bool DirExists(string dir) => Directory.Exists(dir) || InSkin(dir) is { } d && Directory.Exists(d);

    /// <summary>名前で使いわける画像のフォルダ: default とスキンの両方にあるもの全部 (同じ名前は、開くときにスキンのほうになる)。</summary>
    public static string[] GetFiles(string dir, string pattern, SearchOption opt = SearchOption.TopDirectoryOnly)
    {
        var own = Own(dir, pattern, opt);
        if (own.Length == 0) return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern, opt) : own;
        return (Directory.Exists(dir) ? Directory.GetFiles(dir, pattern, opt) : Array.Empty<string>()).Concat(own).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>連番や、くじで選ぶ画像のフォルダ: スキンに 1 つでもあれば、スキンの分だけ (default と混ざらないように)。</summary>
    public static string[] GetSet(string dir, string pattern) => Own(dir, pattern, SearchOption.TopDirectoryOnly) is { Length: > 0 } own ? own : Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : Array.Empty<string>();

    /// <summary>番号のフォルダ: スキンに番号のフォルダが 1 つでもあれば、スキンの分だけ。</summary>
    public static string[] GetSetDirs(string dir)
    {
        var own = OwnDirs(dir);
        return own.Any(d => int.TryParse(Path.GetFileName(d), out _)) ? own : Directory.Exists(dir) ? Directory.GetDirectories(dir) : Array.Empty<string>();
    }

    /// <summary>フォルダの中のフォルダ: スキンの分が先、default の分があと。</summary>
    public static string[] GetDirs(string dir)
        => OwnDirs(dir).Concat(Directory.Exists(dir) ? Directory.GetDirectories(dir) : Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    // スキンの中の一覧を、default の中の場所に書きなおしたもの
    private static string[] Own(string dir, string pattern, SearchOption opt)
        => InSkin(dir) is { } d && Directory.Exists(d) ? Array.ConvertAll(Directory.GetFiles(d, pattern, opt), f => Path.Combine(dir, Path.GetRelativePath(d, f))) : Array.Empty<string>();
    private static string[] OwnDirs(string dir)
        => InSkin(dir) is { } d && Directory.Exists(d) ? Array.ConvertAll(Directory.GetDirectories(d), f => Path.Combine(dir, Path.GetFileName(f))) : Array.Empty<string>();
}
