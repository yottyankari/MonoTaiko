using System;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 「○ 曲目 / ○ 曲」の板 (選曲画面と、リザルト)。
/// 字の大きさと場所は、参考の画面の画像で、縁までふくめた枠を測ったもの。字は、その枠にぴったり合わせて描く。
/// </summary>
public sealed class SongCountView
{
    /// <summary>板の左上と、縁の太さ。枠は、板の左上から (x1, y1, x2, y2)。数字は、右のはしを合わせる (1 のように細い数字でも、曲との間が同じ)。</summary>
    private readonly Vector2 _at; private readonly float _edge; private readonly Vector4 _no, _noUnit, _all, _allUnit;
    private SongCountView(Vector2 at, float edge, Vector4 no, Vector4 noUnit, Vector4 all, Vector4 allUnit) { _at = at; _edge = edge; _no = no; _noUnit = noUnit; _all = all; _allUnit = allUnit; }

    public static readonly SongCountView
        Select = new(new(1614, 235), 4.5f, new(41.5f, 16.5f, 73, 53), new(78.5f, 17.5f, 147.5f, 54.5f), new(187, 25.5f, 213, 53), new(215.5f, 25.5f, 245, 53.5f)),
        Result = new(new(1633, 4), 4f, new(43.5f, 20, 73.5f, 58), new(78, 19.5f, 149.5f, 58), new(187.5f, 27, 210, 56), new(213, 27, 245, 56.5f));

    public void Draw(GameContext ctx, Texture2D? plate, int no, int all)
    {
        var sb = ctx.Sb; if (plate != null) sb.Draw(plate, _at, Color.White);
        Piece(ctx, no.ToString(), _no, true); Piece(ctx, "曲目", _noUnit, false);
        Piece(ctx, all.ToString(), _all, true); Piece(ctx, "曲", _allUnit, false);
    }

    private void Piece(GameContext ctx, string s, Vector4 box, bool number)
    {
        float w = box.Z - box.X - _edge * 2, h = box.W - box.Y - _edge * 2;
        var f = ctx.Fonts.Get(FontRole.Sub, (int)Math.Ceiling(h * 1.25f)); var of = f.TextBounds(number ? "3" : s, Vector2.Zero); var b = f.TextBounds(s, Vector2.Zero);
        var k = new Vector2(w / (of.X2 - of.X), h / (of.Y2 - of.Y));
        var p = _at + new Vector2(number ? box.Z - _edge - b.X2 * k.X : box.X + _edge - b.X * k.X, box.Y + _edge - of.Y * k.Y);
        const int n = 20;
        for (int i = 0; i < n; i++) { float r = i * MathHelper.TwoPi / n; f.DrawText(ctx.Sb, s, p + new Vector2(MathF.Cos(r), MathF.Sin(r)) * _edge, Color.Black, 0, Vector2.Zero, k); }
        f.DrawText(ctx.Sb, s, p, Color.White, 0, Vector2.Zero, k);
    }
}
