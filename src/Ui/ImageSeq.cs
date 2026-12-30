using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// フォルダの中の連番の画像 (0000.png, 0001.png, …。名前の順) を、くり返して再生する。
/// 速さは、フォルダの fps.txt (数字 1 つ)。なければ 30fps。フォルダや画像がなければ、何も描かない。
/// 同じフォルダは 1 度だけ読んで、使いまわす (Dispose しない)。
/// </summary>
public sealed class ImageSeq
{
    private static readonly Dictionary<string, ImageSeq> Cache = new();
    public static void DropCache() { foreach (var s in Cache.Values) foreach (var t in s._frames) t.Dispose(); Cache.Clear(); }
    private readonly Texture2D[] _frames;
    public readonly double Fps;
    public int Frames => _frames.Length;

    private ImageSeq(Texture2D[] frames, double fps) { _frames = frames; Fps = fps; }

    public static ImageSeq Get(GraphicsDevice gd, string dir)
    {
        if (Cache.TryGetValue(dir, out var c)) return c;
        var frames = new List<Texture2D>();
        double fps = 30;
        try
        {
            if (Skin.DirExists(dir))
            {
                foreach (var f in Skin.GetSet(dir, "*.png").OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
                    frames.Add(Gfx.LoadTexture(gd, f));
                string fp = Path.Combine(dir, "fps.txt");
                if (Skin.Exists(fp) && double.TryParse(Skin.ReadAllText(fp).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0) fps = v;
            }
        }
        catch (Exception e) { Console.WriteLine($"[seq] 読めませんでした {dir} ({e.Message})"); }
        return Cache[dir] = new ImageSeq(frames.ToArray(), fps);
    }

    public void Draw(SpriteBatch sb, Vector2 pos, double t, Color color)
    {
        if (_frames.Length == 0) return;
        sb.Draw(_frames[(int)(Math.Max(0, t) * Fps) % _frames.Length], pos, color);
    }
}
