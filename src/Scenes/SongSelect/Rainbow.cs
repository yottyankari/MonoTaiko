using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>ランダム選曲で、曲が替わっている間の、下へ流れる虹。バーの白い縁の内側だけを、1 行ずつ塗る。</summary>
public sealed class Rainbow : IDisposable
{
    // 録画の連番から: 同じ高さの色は 82.5 コマ (60fps) で一回り。模様の長さは、1080p で 385px
    private const double PeriodSec = 82.5 / 60, Length = 385;
    // 一回りの中の位置 (コマ) と、そのときの色
    private static readonly (float At, int R, int G, int B)[] Keys =
    {
        (0, 255, 255, 3), (5.5f, 255, 236, 18), (9.5f, 255, 203, 52), (13.5f, 255, 173, 74), (17.5f, 255, 141, 112), (21.5f, 255, 106, 137),
        (26, 254, 84, 165), (31, 246, 88, 175), (36.5f, 226, 110, 217), (40, 205, 132, 249), (43.5f, 196, 136, 255), (47.5f, 175, 144, 255),
        (50.5f, 138, 155, 253), (53.5f, 102, 167, 255), (57.5f, 51, 182, 255), (61.5f, 9, 200, 254), (64.5f, 54, 213, 200), (67.5f, 100, 223, 161),
        (70.5f, 136, 231, 113), (73.5f, 178, 239, 78), (76.5f, 213, 246, 43), (78.5f, 238, 251, 20), (82.5f, 255, 255, 3),
    };
    // Random.png の、縁の内側 (左右・上・下からの余白) と、角の丸み
    private const int Left = 12, Right = 16, Top = 13, Bottom = 16, Radius = 18, W = 938 - Left - Right;
    private readonly Texture2D _mask;       // 白い、角の丸い板の上半分 (下半分は、逆さに使う)

    public Rainbow(GraphicsDevice gd)
    {
        _mask = new Texture2D(gd, W, Radius + 1);
        var px = new Color[W * (Radius + 1)];
        for (int y = 0; y <= Radius; y++)
        {
            double dy = Math.Max(0, Radius - y - 0.5);
            for (int x = 0; x < W; x++)
            {
                double dx = Math.Max(0, Radius - Math.Min(x, W - 1 - x) - 0.5);
                px[y * W + x] = Color.White * (float)Math.Clamp(Radius - Math.Sqrt(dx * dx + dy * dy) + 0.5, 0, 1);
            }
        }
        _mask.SetData(px);
    }

    private static Color At(double u)
    {
        float f = (float)((u - Math.Floor(u)) * 82.5);
        int i = 1; while (i < Keys.Length - 1 && Keys[i].At < f) i++;
        var a = Keys[i - 1]; var b = Keys[i]; float k = Math.Clamp((f - a.At) / (b.At - a.At), 0, 1);
        return new Color((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
    }

    /// <summary>x, top, h = バーの画像の左上と高さ。t = 流れはじめてからの秒。</summary>
    public void Draw(SpriteBatch sb, float x, float top, float h, double t)
    {
        int x0 = (int)Math.Round(x) + Left, y0 = (int)Math.Round(top) + Top, n = (int)Math.Round(h) - Top - Bottom;
        for (int y = 0; y < n; y++)
            sb.Draw(_mask, new Rectangle(x0, y0 + y, W, 1), new Rectangle(0, Math.Min(Radius, Math.Min(y, n - 1 - y)), W, 1), At(t / PeriodSec - (y - n / 2.0) / Length));
    }

    public void Dispose() => _mask.Dispose();
}
