using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>画面の左上の「S/N:000000-000000 G/V:1.00」。中身は設定 (Settings.SerialNumber / GameVersion)。SubFont の白い文字に黒い縁。</summary>
public static class SerialDisplay
{
    private const float Size = 17.5f;
    private const float Outline = 1.2f;
    private static readonly Vector2 Pos = new(5, 5);   // 左上から (右へ5px, 下へ5px)

    public static string Text => $"S/N:{Settings.Current.SerialNumber} G/V:{Settings.Current.GameVersion}";

    public static void Draw(GameContext ctx, float alpha = 1f)
    {
        if (alpha <= 0.002f) return;
        var sb = ctx.Sb;
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);   // FontStashSharp の文字は乗算済みアルファ
        TextDraw.Outlined(sb, ctx.Fonts.Get(FontRole.Sub, Size), Text, Pos, Color.White * alpha, Color.Black * alpha, Outline);
        sb.End();
    }
}
