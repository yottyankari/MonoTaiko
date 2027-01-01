using System;
using System.IO;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// ゲストと、AIバトル演奏の相手の名前。Content/{スキン}/nameconfig.json で決める:
///   { "1Pname": "左の人", "2Pname": "右の人", "AiName": "相手" }
/// "EndText" は、おしまい画面のあとの、黒い画面の文字 (\n で改行)。空なら、文字を出さずに、そのままタイトルへ。
/// スキンにないもの (空のものも) は default の nameconfig.json、そこにもなければ、下の名前。
/// </summary>
public static class PlayerNames
{
    public const string File = "nameconfig.json";
    private const int MaxLength = 40;
    public static string Guest1P { get; private set; } = "1Pゲスト";
    public static string Guest2P { get; private set; } = "2Pゲスト";
    public static string Ai { get; private set; } = "Ai";
    public static string[] EndText { get; private set; } = Array.Empty<string>();
    public static string Guest(int side) => side == 0 ? Guest1P : Guest2P;

    /// <summary>スキンを決めたあとに呼ぶ。</summary>
    public static void Load()
    {
        (Guest1P, Guest2P, Ai) = ("1Pゲスト", "2Pゲスト", "Ai"); EndText = Array.Empty<string>();
        string path = Path.Combine(Env.Default, File);
        Read(path); if (Skin.Has(path)) Read(Skin.PathOf(path));
    }

    private static void Read(string path)
    {
        if (!System.IO.File.Exists(path)) return;
        try
        {
            using var j = JsonDocument.Parse(System.IO.File.ReadAllText(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            foreach (var p in j.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.String && p.Name.Equals("EndText", StringComparison.OrdinalIgnoreCase)) { EndText = string.IsNullOrWhiteSpace(p.Value.GetString()) ? Array.Empty<string>() : p.Value.GetString()!.Replace("\r", "").Split('\n'); continue; }
                if (p.Value.ValueKind != JsonValueKind.String || p.Value.GetString()?.Replace("\r", "").Replace("\n", " ").Trim() is not { Length: > 0 } v) continue;
                if (v.Length > MaxLength) v = v[..MaxLength];
                switch (p.Name.ToLowerInvariant()) { case "1pname": Guest1P = v; break; case "2pname": Guest2P = v; break; case "ainame": Ai = v; break; }
            }
        }
        catch (Exception e) { Console.WriteLine($"[names] {path} を読めませんでした ({e.Message})"); }
    }

    /// <summary>名前が width に入る文字の大きさ (入るときは size のまま)。</summary>
    public static float Fit(GameContext ctx, FontRole role, string text, float size, float width)
    {
        float w = TextDraw.MeasureSpaced(ctx.Fonts.Get(role, size), text, role).X;
        return w <= width ? size : Math.Max(8, MathF.Floor(size * width / w));
    }

    private const float PlateMin = 12;       // これより小さくしないと入らないときは、横につぶす (仮)
    /// <summary>ネームプレートの名前 (白い文字に黒い縁)。長い名前は、枠に入るように小さくする。center = 真ん中。Sb は Begin 済みであること。</summary>
    public static void DrawOnPlate(GameContext ctx, string name, Vector2 center, float size, float outline, float width = NamePlate.NameWidth)
    {
        float s = Math.Max(Math.Min(size, PlateMin), Fit(ctx, FontRole.Main, name, size, width)); var font = ctx.Fonts.Get(FontRole.Main, s);
        var m = TextDraw.MeasureSpaced(font, name, FontRole.Main); float k = Math.Min(1, width / Math.Max(1, m.X)), edge = s < size ? Math.Max(1.8f, outline * s / size) : outline;
        if (k < 1) { ctx.Sb.End(); ctx.Sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, null, null, Matrix.CreateScale(k, 1, 1) * Matrix.CreateTranslation(center.X * (1 - k), 0, 0)); }
        TextDraw.OutlinedSpaced(ctx.Sb, font, FontRole.Main, name, center - m / 2f, Color.White, Color.Black, edge);
        if (k < 1) { ctx.Sb.End(); ctx.Sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp); }
    }
}
