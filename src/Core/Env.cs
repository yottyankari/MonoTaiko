using System;
using System.IO;

namespace MonoTaiko;

/// <summary>Content フォルダの場所と、開発用の仮想時計。</summary>
public static class Env
{
    public static readonly string Content = FindContent();
    public static string Default => Path.Combine(Content, "default");

    private static string FindContent()
    {
        // 実行フォルダ (ビルドで Content\default をコピーしてある) → 上のフォルダ (開発中) の順に探す
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string c = Path.Combine(d.FullName, "Content");
            if (Directory.Exists(Path.Combine(c, "default"))) return c;
        }
        return Path.Combine(AppContext.BaseDirectory, "Content");
    }

    private static readonly System.Diagnostics.Stopwatch Watch = System.Diagnostics.Stopwatch.StartNew();
    /// <summary>開発用: MT_SPEED=8 で時計を速める (動作確認だけ。音はずれる)。</summary>
    public static readonly double Speed = double.TryParse(Environment.GetEnvironmentVariable("MT_SPEED"), out var s) && s > 0 ? s : 1;
    /// <summary>起動してからの秒 (MT_SPEED の倍率つき)。</summary>
    public static double Now => Watch.Elapsed.TotalSeconds * Speed;
}
