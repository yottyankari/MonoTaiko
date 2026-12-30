using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

public enum NetState { Online, Unstable, Offline }

/// <summary>画面の右下の、通信の状態のアイコン (99.global/internet/{Online, Unstable, Offline}.png、35x35)。</summary>
public sealed class NetStatusIcon : IDisposable
{
    private static readonly Vector2 Pos = new(1870, 1031);

    private readonly Texture2D?[] _tex = new Texture2D?[3];
    public NetState State { get; set; } = NetState.Online;

    public NetStatusIcon(GraphicsDevice gd)
    {
        string dir = Path.Combine(Env.Default, "graphics", "99.global", "internet");
        string[] names = { "Online.png", "Unstable.png", "Offline.png" };
        for (int i = 0; i < names.Length; i++)
        {
            string p = Path.Combine(dir, names[i]);
            if (Skin.Exists(p)) _tex[i] = Gfx.LoadTexture(gd, p);
            else Console.WriteLine($"[NetStatusIcon] 画像がありません: {p}");
        }
    }

    public void Draw(GameContext ctx, float alpha = 1f)
    {
        var tex = _tex[(int)State];
        if (tex == null || alpha <= 0.002f) return;
        Gfx.Begin(ctx.Sb);
        ctx.Sb.Draw(tex, Pos, Color.White * alpha);
        ctx.Sb.End();
    }

    public void Dispose() { foreach (var t in _tex) t?.Dispose(); }
}
