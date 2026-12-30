using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>AIバトル演奏の、曲の読み込み: はじめに選曲画面の上の「START!」(<see cref="AiStart"/>) を出し、そのあと青い画面に曲名とヒント → 演奏画面。場所と時間は、参考の動画から測ったもの。</summary>
public sealed class AiLoading : ITransition
{
    /// <summary>この画面で使う絵。大きいので、選曲画面に入るときに読んでおく。</summary>
    public sealed class Art : IDisposable
    {
        public readonly Texture2D? Back, Ring, Tri, Middle, Left, HintFrame, SkipBadge, Corner, Lines, Edge, Shade, GlowLeft, GlowMiddle, ShapesTR, ShapesBR, ShapesBL;
        public Art(GameContext ctx)
        {
            Texture2D? T(string n) { string p = Path.Combine(Env.Default, "graphics", AiView.Dir, "songloading", n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
            Back = T("Back"); Ring = T("Ring"); Tri = T("Triangles"); Middle = T("Title_Middle"); Left = T("Title_Left"); HintFrame = T("Hint_Frame"); SkipBadge = T("Skip_Badge");
            Corner = T("Corner"); Lines = T("Lines"); Edge = T("Edge"); Shade = T("Shade"); GlowLeft = T("Title_Glow_Left"); GlowMiddle = T("Title_Glow_Middle"); ShapesTR = T("Shapes_TopRight"); ShapesBR = T("Shapes_BottomRight"); ShapesBL = T("Shapes_BottomLeft");
        }
        public void Dispose() { foreach (var t in new[] { Back, Ring, Tri, Middle, Left, HintFrame, SkipBadge, Corner, Lines, Edge, Shade, GlowLeft, GlowMiddle, ShapesTR, ShapesBR, ShapesBL }) t?.Dispose(); }
    }

    private const double Hold = 1.9, OutSec = 0.85, OutFade = 0.13, InFrom = 0.35;       // 曲名が出ている長さ / 出るときの長さ (青い画面が消える → 真っ黒 → 演奏画面が明るくなる)
    private static readonly double[] DevStart = Array.ConvertAll((Environment.GetEnvironmentVariable("MT_AISTART") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries), double.Parse);       // 開発用: START! の画面を、このコマで 0.5 秒ずつ止める
    private readonly Art _art; private readonly RenderTarget2D _text; private readonly AiStart _start;
    private readonly Action<GameContext> _swap; private readonly double _t0; private readonly int _me; private readonly bool _flip; private double _outAt = -1; private bool _swapped; private readonly bool _skip;
    public bool Done { get; private set; }
    public bool Covers => Env.Now - _t0 >= AiStart.Black && _outAt < 0;

    /// <param name="me">人のキャラの番号。</param>
    /// <param name="flip">人が右側にいる。</param>
    public AiLoading(GameContext ctx, string title, string sub, Action<GameContext> swap, bool skip, AiStart start, Art art, int me, bool flip)
    {
        _swap = swap; _skip = skip; _start = start; _art = art; _me = me; _flip = flip;
        _text = new RenderTarget2D(ctx.Gd, Gfx.W, 1000 - SongLoading.TextTop); ctx.Gd.SetRenderTarget(_text); ctx.Gd.Clear(Color.Transparent); Gfx.Begin(ctx.Sb);
        var teal = new Color(2, 73, 83);       // 文字のフチ (動画から測った色)
        SongLoading.Line(ctx, FontRole.Main, title, 62, 437, Color.White, 6f, teal); SongLoading.Line(ctx, FontRole.Main, sub, 38, 532, Color.White, 4f, teal);
        if (skip) SongLoading.Line(ctx, FontRole.Sub, "演奏スキップON", 30, 107, Color.Black, 0, cx: 350);
        var hint = SongLoading.PickHint(); if (hint.Length > 0) SongLoading.Line(ctx, FontRole.Sub, "ゲームのヒント", 30, 746, Color.White, 0);
        for (int i = 0; i < hint.Length; i++) SongLoading.Line(ctx, FontRole.Sub, hint[i], 30, 803 + 50 * i, Color.White, 0);
        ctx.Sb.End(); ctx.Gd.SetRenderTarget(null); _t0 = Env.Now + DevStart.Length * 0.5;
    }

    public void Update(GameContext ctx)
    {
        CharaSet.PumpPrepared(); double now = Env.Now; _start.Update(_me, _flip);
        if (_outAt >= 0) { Done = now - _outAt >= OutSec; return; }
        if (now - _t0 < AiStart.Sec + 0.3 + Hold) return;
        if (!_swapped) { _swapped = true; _swap(ctx); return; }
        _outAt = Env.Now;
    }

    private static float U(double v) => (float)Math.Clamp(v, 0, 1);
    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; double t = Env.Now - _t0; if (t < 0) t = DevStart[Math.Clamp((int)(t / 0.5) + DevStart.Length - 1, 0, DevStart.Length - 1)] / 60; Gfx.Begin(sb);
        double o = _outAt < 0 ? 0 : Env.Now - _outAt;
        if (t < AiStart.Sec) _start.Draw(sb, t); else if (o < InFrom) DrawLoading(sb, t - AiStart.Sec, 1 - U(o / OutFade)); else Gfx.FillBlack(sb, 1 - U((o - InFrom) / (OutSec - InFrom)));
        sb.End();
    }

    private const double FrameAt = 0.225, FullAt = 0.341, EdgeAt = 0.275, ShapeAt = 0.39;       // 曲名の枠が出はじめる / 広がりきって、文字・ヒント・光の線が出る / 左右の暗い端が入りはじめる / 小さな模様が出はじめる
    /// <summary>青い画面。輪や模様は動かない (動画では、出たあと止まったまま)。</summary>
    private void DrawLoading(SpriteBatch sb, double t, float alpha)
    {
        var p = _art; sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.Black); float a = U(t / 0.25) * alpha; bool full = t >= FullAt;
        void At(Texture2D? x, float px, float py, float k, float scale = 1, SpriteEffects fx = SpriteEffects.None) { if (x != null && k > 0) sb.Draw(x, new Vector2(px, py), null, Color.White * k, 0, Vector2.Zero, scale, fx, 0); }
        At(p.Back, 0, 0, a);
        if (p.Ring != null) At(p.Ring, 982 - p.Ring.Width / 2f, 566 - p.Ring.Height / 2f, a * 0.7f);       // 中心は、画面の真ん中より少し右下
        At(p.Tri, 0, 0, a);
        if (p.Shade != null)       // 上下の、暗い横じま
        {
            int h = p.Shade.Height; var src = new Rectangle(2, 0, 4, h);
            sb.Draw(p.Shade, new Rectangle(0, Gfx.H - h, Gfx.W, h), src, Color.White * a); sb.Draw(p.Shade, new Rectangle(0, 0, Gfx.W, h), src, Color.White * a, 0, Vector2.Zero, SpriteEffects.FlipVertically, 0);
        }
        float s = U((t - ShapeAt) / 0.3) * alpha; At(p.ShapesTR, 1521, 104.5f, s * 0.2f, 0.667f); At(p.ShapesBR, 1520, 692, s * 0.55f, 0.782f); At(p.ShapesBL, -71.5f, 716, s * 0.2f);       // 小さな模様
        if (full) At(p.Lines, 0, 0, alpha);
        if (p.Edge != null && t >= EdgeAt) { float off = p.Edge.Width * (1 - U((t - EdgeAt) / 0.085)); At(p.Edge, Gfx.W - p.Edge.Width + off, 0, alpha); At(p.Edge, -off, 0, alpha, 1, SpriteEffects.FlipHorizontally); }
        if (t < FrameAt) return;
        DrawFrame(sb, U(0.34 + (t - FrameAt) * 5.69), alpha * U(0.4 + (t - FrameAt) * 9));
        if (!full) return;
        if (p.HintFrame != null) At(p.HintFrame, 960 - p.HintFrame.Width / 2f, 628, alpha);
        if (_skip) At(p.SkipBadge, 37, 56, alpha);
        sb.Draw(_text, new Vector2(0, SongLoading.TextTop), Color.White * alpha);
    }

    /// <summary>曲名の枠。真ん中から、横に広がる (wide = 1 で、いっぱい)。</summary>
    private void DrawFrame(SpriteBatch sb, float wide, float alpha)
    {
        void Part(Texture2D? x, float px, float py, float sx = 1, SpriteEffects fx = SpriteEffects.None, Rectangle? src = null) { if (x != null) sb.Draw(x, new Vector2(960 + (px - 960) * wide, py), src, Color.White * alpha, 0, Vector2.Zero, new Vector2(sx * wide, 1), fx, 0); }
        const float left = 22, top = 265;
        foreach (var (l, m) in new[] { (_art.GlowLeft, _art.GlowMiddle), (_art.Left, _art.Middle) })
        {
            if (l == null || m == null) continue; float w = l.Width;
            Part(l, left, top); Part(l, Gfx.W - left - w, top, 1, SpriteEffects.FlipHorizontally); Part(m, left + w, top, (Gfx.W - 2 * (left + w)) / 4, SpriteEffects.None, new Rectangle(2, 0, 4, m.Height));
        }
        for (int i = 0; i < 4; i++) Part(_art.Corner, i % 2 == 0 ? 1746 : 46, i < 2 ? 292 : 534, 1, (i % 2 == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally) | (i < 2 ? SpriteEffects.None : SpriteEffects.FlipVertically));       // 四隅のカギ形
    }

    public void Dispose() => _text.Dispose();       // 絵と START! の板は、選曲画面 (AiSelectView) の持ちもの
}
