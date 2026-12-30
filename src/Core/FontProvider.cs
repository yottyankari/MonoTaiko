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
/// 読めないときは Windows の Meiryo などで代わりにする。
/// </summary>
public sealed class FontProvider
{
    private sealed class Config { public string? MainFont { get; set; } public string? SubFont { get; set; } public string? EnFont { get; set; } }

    private readonly FontSystem _main, _sub, _en;

    public FontProvider()
    {
        var cfg = ReadConfig();
        _main = Load(cfg.MainFont);
        _sub = Load(cfg.SubFont);
        _en = Load(cfg.EnFont);
    }

    public SpriteFontBase Get(FontRole role, float size) => (role switch { FontRole.Main => _main, FontRole.Sub => _sub, _ => _en }).GetFont(size);

    private static Config ReadConfig()
    {
        try { return JsonSerializer.Deserialize<Config>(Skin.ReadAllText(Path.Combine(Env.Default, "fontconfig.json"))) ?? new Config(); }
        catch (Exception e) { Console.WriteLine($"[Font] fontconfig.json を読めませんでした ({e.Message})"); return new Config(); }
    }

    private static FontSystem Load(string? file)
    {
        var system = new FontSystem();
        string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(file)) candidates.Add(Path.Combine(Env.Default, file));
        foreach (var f in new[] { "meiryob.ttc", "meiryo.ttc", "YuGothM.ttc", "msgothic.ttc" }) candidates.Add(Path.Combine(fonts, f));
        foreach (var p in candidates)
        {
            if (!Skin.Exists(p)) continue;
            try { system.AddFont(FontUtil.FirstFontOfCollection(Skin.ReadAllBytes(p))); return system; }
            catch (Exception ex) { Console.WriteLine($"[Font] {Path.GetFileName(p)}: {ex.Message}"); }
        }
        return system;
    }
}
