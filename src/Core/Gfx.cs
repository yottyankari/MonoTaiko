using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>描画の共通部品。仮想解像度 1920x1080。mgcb は使わず、画像は実行時に読む。</summary>
public static class Gfx
{
    public const int W = 1920, H = 1080;
    public static Texture2D Pixel = null!;

    public static void Init(GraphicsDevice gd)
    {
        Pixel = new Texture2D(gd, 1, 1);
        Pixel.SetData(new[] { Color.White });
    }

    /// <summary>乗算済みアルファで描く (画像は読むときに乗算済みにする)。additive = 色をそのまま足す。</summary>
    public static void Begin(SpriteBatch sb, bool additive = false)
        => sb.Begin(SpriteSortMode.Deferred, additive ? Additive : BlendState.AlphaBlend, SamplerState.LinearClamp);

    /// <summary>全体を scale 倍して、(dx, dy) ずらして描く Begin。</summary>
    public static void BeginMoved(SpriteBatch sb, float scale, float dx, float dy)
        => sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, null, null, Matrix.CreateScale(scale, scale, 1) * Matrix.CreateTranslation(dx, dy, 0));

    /// <summary>area の外には描かない Begin。</summary>
    public static void BeginClip(SpriteBatch sb, Rectangle area)
    {
        sb.GraphicsDevice.ScissorRectangle = Rectangle.Intersect(area, new Rectangle(0, 0, W, H));
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, Clip);
    }
    private static readonly RasterizerState Clip = new() { CullMode = CullMode.None, ScissorTestEnable = true };

    private static readonly BlendState Additive = new()
    {
        ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One,
        AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One,
    };

    /// <summary>PNG などを読む (乗算済みアルファにする)。ファイルがないときは、1x1 の透明な画像 (何も出ないだけで、止まらない)。</summary>
    public static Texture2D LoadTexture(GraphicsDevice gd, string path)
    {
        if (!Skin.Exists(path))
        {
            if (_missing.Add(path)) Console.WriteLine($"[Gfx] 画像がありません: {Path.GetRelativePath(Env.Content, path)}");
            var none = new Texture2D(gd, 1, 1); none.SetData(new[] { Color.Transparent }); return none;
        }
        using var fs = Skin.OpenRead(path);
        var tex = Texture2D.FromStream(gd, fs);
        var px = new Color[tex.Width * tex.Height];
        tex.GetData(px);
        for (int i = 0; i < px.Length; i++)
        {
            var c = px[i];
            if (c.A == 255) continue;
            px[i] = new Color(c.R * c.A / 255, c.G * c.A / 255, c.B * c.A / 255, (int)c.A);
        }
        tex.SetData(px);
        return tex;
    }

    private static readonly System.Collections.Generic.HashSet<string> _missing = new();

    public static void FillBlack(SpriteBatch sb, float alpha)
    {
        if (alpha > 0.002f) sb.Draw(Pixel, new Rectangle(0, 0, W, H), Color.Black * Math.Min(1f, alpha));
    }
}
