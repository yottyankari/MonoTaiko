using System;
using System.IO;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>設定 (Config.json)。実行ファイルのあるフォルダに保存する。</summary>
public sealed class Settings
{
    /// <summary>タイトルで、0 を再生する前に 25 周年アニメーション (00.title/25th) を流す。</summary>
    public bool Anniversary25Animation { get; set; }

    /// <summary>全画面で出す (false = 窓)。</summary>
    public bool FullScreen { get; set; }

    /// <summary>演奏中に、歌詞を出す (歌詞のある曲だけ)。</summary>
    public bool ShowLyrics { get; set; } = true;

    /// <summary>演奏中に、自分のいちばんいいリプレイとの、点数の差を出す。</summary>
    public bool ShowGhost { get; set; }

    /// <summary>起動したときに、新しいバージョンがあるか、GitHub を見る。</summary>
    public bool CheckUpdate { get; set; } = true;

    /// <summary>画面の左上に出す製造番号 (「S/N:」の後ろ) とバージョン (「G/V:」の後ろ)。</summary>
    public string SerialNumber { get; set; } = "000000-000000";
    public string GameVersion { get; set; } = "1.00";

    /// <summary>録画 (F11)。高さ 1080 / 720、60 / 30 fps、画質 0〜2 (軽い・ふつう・きれい)、自動で止める 0 = しない・1 = 演奏が終わったら・2 = リザルトが終わったら。</summary>
    public int RecordHeight { get; set; } = 1080;
    public int RecordFps { get; set; } = 60;
    public int RecordQuality { get; set; } = 1;
    public int RecordAutoStop { get; set; } = 2;

    /// <summary>太鼓のキー (PadKeys)。場所の名前 → キーの名前。ないときは、はじめの設定。</summary>
    public System.Collections.Generic.Dictionary<string, string[]>? Keys { get; set; }

    /// <summary>音量 (%)。全体・曲 (演奏とデモ)・BGM (タイトルの動画も)・効果音 (打音と声)。</summary>
    public int VolumeMaster { get; set; } = 100;
    public int VolumeSong { get; set; } = 100;
    public int VolumeBgm { get; set; } = 100;
    public int VolumeSe { get; set; } = 100;

    private static string FilePath => Path.Combine(AppContext.BaseDirectory, "Config.json");
    // 手で書き換えたときの、最後のカンマやコメントがあっても読む
    private static readonly JsonSerializerOptions ReadOptions = new() { AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip };
    public static Settings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), ReadOptions) ?? new Settings();
        }
        catch (Exception e) { Console.WriteLine($"[Settings] 読めませんでした ({e.Message})"); }
        PadKeys.Load(); Mix.Apply();
    }

    public static void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception e) { Console.WriteLine($"[Settings] 保存できませんでした ({e.Message})"); }
    }
}
