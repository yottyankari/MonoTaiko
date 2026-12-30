using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>左の太鼓。叩いた所が光る。minitaiko.png は縦に 5 つ: 太鼓 / 右の面 / 左の面 / 右のふち / 左のふち。</summary>
public sealed class MiniTaiko
{
    public enum Part { DonRight, DonLeft, KaRight, KaLeft }
    private const float X = 309, Y = 35;                      // レーンの左上 (0, 276) からの場所 (= 309, 311。参考の連番から)
    private const int HoldFrames = 4, FadeFrames = 4;          // 60fps。5 コマ光り、つぎの 3 コマで 75% → 50% → 25%、8 コマ目に消える (参考の連番から)
    private const float GlowAlpha = 0.86f;                    // 光は少し透けて、太鼓のふちや鋲が見える (参考の色から)
    private static readonly Part[] Order = { Part.KaRight, Part.KaLeft, Part.DonRight, Part.DonLeft };       // ふちは、面より後ろ
    private readonly double[] _hitAt = { -9, -9, -9, -9 };

    public void Hit(Part p, double now) => _hitAt[(int)p] = now;

    public void Draw(SpriteBatch sb, Texture2D? tex, float top, double now)
    {
        if (tex == null) return;
        int h = tex.Height / 5; var pos = new Vector2(X, top + Y);
        sb.Draw(tex, pos, new Rectangle(0, 0, tex.Width, h), Color.White);
        foreach (var p in Order)
        {
            float a = 1 - (float)Math.Clamp((Math.Floor((now - _hitAt[(int)p]) * 60 + 1e-6) - HoldFrames) / FadeFrames, 0, 1);
            if (a > 0.002f) sb.Draw(tex, pos, new Rectangle(0, h * ((int)p + 1), tex.Width, h), Color.White * (a * GlowAlpha));
        }
    }
}
