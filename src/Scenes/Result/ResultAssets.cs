using System;
using System.IO;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>リザルトの画像 (05.result) とことば。ないものは null のまま (描かないだけで、止まらない)。</summary>
public sealed class ResultAssets : IDisposable
{
    public readonly Texture2D? Panel, PanelText, Header, CourseSymbol, OptionBack, Rank, Crown, CrownRays, ScoreNumber, JudgeNumber, BestBand, BestGlow, BestNumber, Balloon, Star, FlowerBand, SongCount;
    public readonly Texture2D?[] Flowers = new Texture2D?[3], Fireworks = new Texture2D?[3], BestSlash = new Texture2D?[18];
    /// <summary>背景: [0] 1P・2P の色 (上半分と下半分) / [1] クリア。</summary>
    public readonly Texture2D?[] Bg = new Texture2D?[2];
    /// <summary>[側, クリア]。使う側だけ読む。</summary>
    public readonly Texture2D?[,] Mountain = new Texture2D?[2, 2];
    /// <summary>[0] 1P / [1] 2P / [2] クリア。</summary>
    public readonly Texture2D?[][] Clouds = { new Texture2D?[8], new Texture2D?[8], new Texture2D?[8] };
    public readonly EnsoAssets Gauge;
    private readonly GraphicsDevice _gd; private readonly string _dir = Path.Combine(Env.Default, "graphics", "05.result"); private readonly string?[][] _words = new string?[4][];

    /// <param name="left">1P 側がいるか。right は 2P 側。</param>
    public ResultAssets(GraphicsDevice gd, bool left, bool right, bool cleared)
    {
        _gd = gd; OptionIcons.Load(gd); Gauge = EnsoAssets.GaugeOnly(gd);
        Panel = T("Panel_Base.png"); PanelText = T("Panel_Text_ja.png"); Header = T("Header.png"); CourseSymbol = T("CourseSymbol.png"); OptionBack = T("Option_Background.png");
        Rank = T("ScoreRank.png"); Crown = T("Crown.png"); CrownRays = T("Crown_Effect.png"); ScoreNumber = T("Score_Number.png"); JudgeNumber = T("Judge_Number.png");
        BestBand = T("BestScore_Base.png"); BestGlow = T("BestScore_Effect.png"); BestNumber = T("BestScore_Number.png"); MakeSlash();
        Balloon = T("Speech_Balloon.png"); Star = T("bloom/Star.png"); FlowerBand = T("bloom/Flower_Big.png");
        for (int i = 0; i < 3; i++) { Flowers[i] = T($"bloom/Flower_{i}.png"); if (cleared) Fireworks[i] = T($"bg/fireworks_{i}.png"); }
        Bg[0] = T("bg/Background_Normal.png"); if (cleared) Bg[1] = T("bg/Background_Clear.png");
        string[] side = { "1P", "2P" };
        for (int s = 0; s < 2; s++)
        {
            if (!(s == 0 ? left : right)) continue;
            Mountain[s, 0] = T($"bg/mountain/{side[s]}_Normal.png"); if (cleared) Mountain[s, 1] = T($"bg/mountain/{side[s]}_Clear.png");
            for (int i = 0; i < 8; i++) Clouds[s][i] = T($"bg/cloud/{side[s]}/{i}.png");
        }
        if (cleared) for (int i = 0; i < 8; i++) Clouds[2][i] = T($"bg/cloud/clear/{i}.png");
        string count = Path.Combine(Env.Default, "graphics", "99.global", "SongCount.png"); if (Skin.Exists(count)) SongCount = Gfx.LoadTexture(gd, count);
        try
        {
            string p = Path.Combine(_dir, "Speech_Text.json"); if (!Skin.Exists(p)) return;
            using var j = JsonDocument.Parse(Skin.ReadAllText(p)); var ja = j.RootElement.GetProperty("Japanese");
            for (int i = 0; i < 4; i++) if (ja.TryGetProperty(i.ToString(), out var w)) _words[i] = JsonSerializer.Deserialize<string[]>(w.GetRawText())!;
        }
        catch (Exception e) { Console.WriteLine($"[result] Speech_Text.json を読めませんでした ({e.Message})"); }
    }

    public string[] Words(int mood) => (string[]?)_words[mood] ?? Array.Empty<string>();
    private Texture2D? T(string rel) { var p = Path.Combine(_dir, rel); return Skin.Exists(p) ? Gfx.LoadTexture(_gd, p) : null; }

    // ベスト更新の帯を通る、斜めの白い光。帯の形からはみ出さないように切り抜いた絵を、1 コマずつ作っておく
    private void MakeSlash()
    {
        using var s = T("BestScore_SlashEffect.png"); if (s == null || BestBand is not { } b) return;
        var sp = new Color[s.Width * s.Height]; s.GetData(sp); var bp = new Color[b.Width * b.Height]; b.GetData(bp);
        for (int f = 0; f < BestSlash.Length; f++)
        {
            int left = -137 + 27 * f; var px = new Color[bp.Length];          // 1 コマに 27px ずつ右へ
            for (int y = 0; y < b.Height && y < s.Height; y++)
                for (int x = Math.Max(0, left); x < b.Width && x < left + s.Width; x++) px[y * b.Width + x] = sp[y * s.Width + x - left] * (bp[y * b.Width + x].R > 40 ? bp[y * b.Width + x].A / 255f : bp[y * b.Width + x].A == 255 ? 1 : 0);
            var t = new Texture2D(_gd, b.Width, b.Height); t.SetData(px); BestSlash[f] = t;
        }
    }

    public void Dispose()
    {
        foreach (var t in new[] { Panel, PanelText, Header, CourseSymbol, OptionBack, Rank, Crown, CrownRays, ScoreNumber, JudgeNumber, BestBand, BestGlow, BestNumber, Balloon, Star, FlowerBand, SongCount }) t?.Dispose();
        foreach (var a in new[] { Flowers, Fireworks, BestSlash, Bg, Clouds[0], Clouds[1], Clouds[2] }) foreach (var t in a) t?.Dispose();
        foreach (var t in Mountain) t?.Dispose();
        Gauge.Dispose();
    }
}
