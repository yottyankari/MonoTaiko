using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using FontStashSharp;

namespace MonoTaiko;

public enum FontRole { Main, Sub, En }

/// <summary>
/// フォントを役割 (Main / Sub / En) ごとに渡す。どのファイルを使うかは Content/default/fontconfig.json で決める:
///   { "MainFont": "FOT-OedoKtr.otf", "SubFont": "FOT-Seurat_Pro_B.otf", "EnFont": "DOMB.TTF" }
/// その字がフォントにないときは、Sub → En の順に探す (Main → Sub → En、Sub → En、En → Sub)。
/// 読めないときは Windows の Meiryo などで代わりにする。
/// </summary>
public sealed class FontProvider
{
    private sealed class Config { public string? MainFont { get; set; } public string? SubFont { get; set; } public string? EnFont { get; set; } }

    private readonly FontSystem _main, _sub, _en;

    public FontProvider()
    {
        var cfg = ReadConfig();
        _main = Load(cfg.MainFont, cfg.SubFont, cfg.EnFont);
        _sub = Load(cfg.SubFont, cfg.EnFont);
        _en = Load(cfg.EnFont, cfg.SubFont);
        _read.Clear();
    }

    public SpriteFontBase Get(FontRole role, float size) => (role switch { FontRole.Main => _main, FontRole.Sub => _sub, _ => _en }).GetFont(size);

    private static Config ReadConfig()
    {
        try { return JsonSerializer.Deserialize<Config>(Skin.ReadAllText(Path.Combine(Env.Default, "fontconfig.json"))) ?? new Config(); }
        catch (Exception e) { Console.WriteLine($"[Font] fontconfig.json を読めませんでした ({e.Message})"); return new Config(); }
    }

    private readonly Dictionary<string, byte[]> _read = new();       // 同じファイルは、1 回だけ読む
    /// <summary>files の順に探す、ひとつのフォント。1 つめが読めないときは、Windows のフォントを先頭にする。</summary>
    private FontSystem Load(string? file, params string?[] others)
    {
        var system = First(file);
        foreach (var o in others)
        {
            if (string.IsNullOrEmpty(o) || o == file) continue;
            string p = Path.Combine(Env.Default, o); if (!Skin.Exists(p)) continue;
            try { system.AddFont(Bytes(p)); } catch (Exception ex) { Console.WriteLine($"[Font] {o}: {ex.Message}"); }
        }
        return system;
    }
    private byte[] Bytes(string p) { if (!_read.TryGetValue(p, out var b)) _read[p] = b = FontUtil.FirstFontOfCollection(Skin.ReadAllBytes(p)); return b; }

    private FontSystem First(string? file)
    {
        var system = new FontSystem();
        string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(file)) candidates.Add(Path.Combine(Env.Default, file));
        foreach (var f in new[] { "meiryob.ttc", "meiryo.ttc", "YuGothM.ttc", "msgothic.ttc" }) candidates.Add(Path.Combine(fonts, f));
        foreach (var p in candidates)
        {
            if (!Skin.Exists(p)) continue;
            try { system.AddFont(Bytes(p)); return system; }
            catch (Exception ex) { Console.WriteLine($"[Font] {Path.GetFileName(p)}: {ex.Message}"); }
        }
        return system;
    }
}
