using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// Entry の、あそびかたのバー 1 本 (演奏ゲーム / AI バトル演奏 / 段位道場)。
/// 出かた (演奏ゲームだけ。Draw): 画面の中央に、フェードで出る → 濃さが 50% で、縦に伸びはじめる (フェードも続く) →
/// 2 倍ほどに伸びたら、Overlay (下の説明の箱) を置き、Bar_Pop (2 人のキャラ) を、中央で左右に割って置く。
/// 割った 2 つは、4 フレームで、左右が 4px ほど離れて止まる。そのあと、題 (Main フォント) と説明 (Sub フォント) が出る。
/// そのあと (DrawAt): 選ばれているバーは、広がって、説明が出る。選ばれていないバーは、細いバーに、題だけ。
/// </summary>
public sealed class ModeBar : IDisposable
{
    // 時間 (出はじめからの秒)
    private const double FadeSec = 0.25;                  // 濃さ 0 → 100%
    private const double StretchFrom = FadeSec * 0.5;     // 濃さが 50% になったら、伸ばしはじめる
    private const double StretchSec = 0.25;               // 伸びる時間
    private const double PopSec = 4 / 60.0;               // Bar_Pop の左右が離れる時間 (4 フレーム)
    private const float PopGap = 4f;                      // 止まったときの、左右のすきま (px)
    private const double PopFadeSec = 0.1;                 // Overlay・Bar_Pop・文字が、フェードで出る時間

    // バーの画像 (980x160) の切り方: 上の 32px と下の 32px は、そのまま。まん中の 96px だけを伸ばす
    private const int BarW = 980, BarH = 160, Cap = 32;
    private const float FinalCanvasH = 384f;               // 伸びきったときの、画像全体の高さ (外の枠が 360px)
    private const float OverlayAppearH = BarH * 2f;        // 画像全体が、この高さ (2 倍) になったら、Overlay などを置く
    private static readonly Vector2 Center = new(960, 540);

    // Overlay (980x160 の中の、うす白い箱は x93〜887, y38〜121) を、参考画像の下の箱に合わせて、拡大して置く
    private static readonly Rectangle OverlayBox = new(500, 498, 920, 202);
    private static readonly Rectangle OverlayArt = new(93, 38, 795, 84);
    // Bar_Pop (1344x486) は、中央が 672。参考画像に合わせて、画像の左上をここに置く
    private static readonly Vector2 PopPos = new(288, 297);
    // 題と説明 (バーの中心 = (960,540) から)
    private const float TitleY = 435, DescCenterY = 598.5f;
    private const int TitleSize = 70, DescSize = 31;
    private const float TitleAccentR = 4f, TitleBlackR = 8f, DescOutline = 3f;
    private static readonly Color Red = new(0xDE, 0x09, 0x31);
    private const float CompactOverlayAlpha = 0.75f;       // 細いバーの中の、うすい箱の濃さ
    private static readonly Vector2 CompactTitleCenter = new(490, 78);   // 細いバーの画像の中での、題の中心
    private static readonly Vector2 TagOffset = new(-54, -19);           // 1P 専用の札 (400x70) の左上: 細いバー画像の左上から

    private readonly Texture2D _bar, _overlay, _pop, _tag;
    public static void DropCache() { _selected?.Dispose(); _selected = null; }
    private static Texture2D? _selected;                  // Bar/Selected.png: 縦に 3 つ (1: ふちどり / 2: ぼんやり光る / 3: 白)
    private readonly bool _hasTag;
    private readonly RenderTarget2D _text;                 // 題と説明 (まとめて描いて、まとめて薄くする)
    private readonly RenderTarget2D _compactText;          // 細いバーの上の題
    private static readonly Point TextOrigin = new(460, 340);   // _text の左上の、画面での位置
    /// <summary>細いときの、バーの中心の横。</summary>
    public float CompactX { get; }

    public ModeBar(GameContext ctx, string barFile, string popFile, string title, Color accent, bool onePlayerOnly, float compactX, params string[] desc)
    {
        var dir = Path.Combine(Env.Default, "graphics", "01.entry");
        _bar = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Bar", barFile));
        _overlay = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Bar", "Overlay.png"));
        _pop = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Bar_Pop", popFile));
        _tag = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "1POnly.png"));
        _selected ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Bar", "Selected.png"));
        _hasTag = onePlayerOnly;
        CompactX = compactX;
        _text = RenderText(ctx, title, accent, desc);
        _compactText = RenderCompact(ctx, title, accent);
    }

    /// <summary>題: 白の字 / 色の縁 / 黒の縁 (外)。pos は文字の左上。</summary>
    private static void DrawTitle(GameContext ctx, string title, Vector2 pos, Color accent)
    {
        var sb = ctx.Sb;
        var main = ctx.Fonts.Get(FontRole.Main, TitleSize);
        TextDraw.OutlinedSpaced(sb, main, FontRole.Main, title, pos, Color.Black, Color.Black, TitleBlackR);
        TextDraw.OutlinedSpaced(sb, main, FontRole.Main, title, pos, accent, accent, TitleAccentR);
        TextDraw.Spaced(sb, main, FontRole.Main, title, pos, Color.White);
    }

    private static RenderTarget2D RenderText(GameContext ctx, string title, Color accent, string[] desc)
    {
        var gd = ctx.Gd; var sb = ctx.Sb;
        var rt = new RenderTarget2D(gd, 1000, 400);
        gd.SetRenderTarget(rt);
        gd.Clear(Color.Transparent);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        var o = -TextOrigin.ToVector2();
        // 説明: Sub フォントの、白い字に黒い縁。箱の中央に、行ごとに並べる (2 行は 53px おき、3 行は 48px おき)
        var sub = ctx.Fonts.Get(FontRole.Sub, DescSize);
        float step = desc.Length >= 3 ? 48f : 53f;
        for (int i = 0; i < desc.Length; i++)
        {
            var ds = TextDraw.MeasureSpaced(sub, desc[i], FontRole.Sub);
            float cy = DescCenterY + (i - (desc.Length - 1) / 2f) * step;
            TextDraw.OutlinedSpaced(sb, sub, FontRole.Sub, desc[i], new Vector2(Center.X - ds.X / 2f, cy - ds.Y / 2f) + o, Color.White, Color.Black, DescOutline);
        }
        sb.End();
        gd.SetRenderTarget(null);
        return rt;
    }

    private static RenderTarget2D RenderCompact(GameContext ctx, string title, Color accent)
    {
        var gd = ctx.Gd; var sb = ctx.Sb;
        var rt = new RenderTarget2D(gd, BarW, BarH);
        gd.SetRenderTarget(rt);
        gd.Clear(Color.Transparent);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        var main = ctx.Fonts.Get(FontRole.Main, TitleSize);
        var ts = TextDraw.MeasureSpaced(main, title, FontRole.Main);
        DrawTitle(ctx, title, CompactTitleCenter - ts / 2f, accent);
        sb.End();
        gd.SetRenderTarget(null);
        return rt;
    }

    private static float EaseOut(double u) { u = Math.Clamp(u, 0, 1); return (float)(1 - Math.Pow(1 - u, 3)); }

    /// <summary>画像全体の高さ (s 秒のとき)。</summary>
    private static float CanvasH(double s) => BarH + (FinalCanvasH - BarH) * EaseOut((s - StretchFrom) / StretchSec);

    private void DrawBar(SpriteBatch sb, float left, float top, float h, Color color)
    {
        int mid = BarH - Cap * 2;
        float midH = h - Cap * 2;
        sb.Draw(_bar, new Vector2(left, top), new Rectangle(0, 0, BarW, Cap), color);
        sb.Draw(_bar, new Rectangle((int)left, (int)Math.Round(top + Cap), BarW, (int)Math.Round(midH)), new Rectangle(0, Cap, BarW, mid), color);
        sb.Draw(_bar, new Vector2(left, top + Cap + midH), new Rectangle(0, BarH - Cap, BarW, Cap), color);
    }

    /// <summary>題。広がるほど、バーの上の方へ上がる (広がりきると、中心から 105px 上)。</summary>
    private void DrawTitleAt(SpriteBatch sb, float cx, float centerY, float e, float alpha)
        => sb.Draw(_compactText, new Vector2(cx - BarW / 2f, centerY - BarH / 2f - 103f * e), Color.White * alpha);

    /// <summary>出かた (演奏ゲームだけ)。s = 出はじめからの秒。</summary>
    public void Draw(GameContext ctx, double s)
    {
        if (s < 0) return;
        var sb = ctx.Sb;
        float alpha = (float)Math.Clamp(s / FadeSec, 0, 1);
        float h = CanvasH(s);
        DrawBar(sb, Center.X - BarW / 2f, Center.Y - h / 2f, h, Color.White * alpha);
        if (h < OverlayAppearH) return;     // 2 倍ほどになるまでは、バーだけ
        double sPop = s - TimeAt(OverlayAppearH);
        DrawDetails(sb, Vector2.Zero, (float)Math.Clamp(sPop / PopFadeSec, 0, 1), (float)Math.Clamp(sPop / PopSec, 0, 1));
        DrawTitleAt(sb, Center.X, Center.Y, 1f, (float)Math.Clamp(sPop / PopFadeSec, 0, 1));
    }

    /// <summary>Overlay (説明の箱)・Bar_Pop (2 人のキャラ)・題と説明。shift = 広がりきった位置 (中心 960,540) からのずれ。</summary>
    private void DrawDetails(SpriteBatch sb, Vector2 shift, float a, float popT, float textA = -1f, float popA = -1f, bool overlay = true)
    {
        if (textA < 0) textA = a;
        if (popA < 0) popA = a;
        if (a <= 0.002f && textA <= 0.002f && popA <= 0.002f) return;
        var white = Color.White * a;
        float sx = OverlayBox.Width / (float)OverlayArt.Width, sy = OverlayBox.Height / (float)OverlayArt.Height;
        if (overlay)
            sb.Draw(_overlay, new Vector2(OverlayBox.X - OverlayArt.X * sx, OverlayBox.Y - OverlayArt.Y * sy) + shift, null, white, 0f, Vector2.Zero, new Vector2(sx, sy), SpriteEffects.None, 0f);
        float gap = PopGap * popT;       // 中央で左右に割る。4 フレームで、左右が 4px ほど離れて止まる
        int half = _pop.Width / 2;
        sb.Draw(_pop, PopPos + shift + new Vector2(-gap / 2f, 0), new Rectangle(0, 0, half, _pop.Height), Color.White * popA);
        sb.Draw(_pop, PopPos + shift + new Vector2(half + gap / 2f, 0), new Rectangle(half, 0, _pop.Width - half, _pop.Height), Color.White * popA);
        sb.Draw(_text, TextOrigin.ToVector2() + shift, Color.White * textA);
    }

    /// <summary>選ぶ画面での描きかた。e = 0 (細いバー) 〜 1 (広がったバー)、centerY = バーの中心の高さ。</summary>
    private const int SelRowH = 210, SelW = 1009, SelCap = 80;   // Selected.png の 1 段の高さ / 幅 / 上下の、そのまま使う部分
    private const double GlowPeriodSec = 1.2;                  // 2 段目の点滅 (75% 2192 25% 2192 75%) の 1 周の秒

    /// <summary>Selected.png の 1 段目 (ふち) と 2 段目 (光) と 3 段目 (決定のときの白)を、バーの後ろに置く。上下の端はそのまま、まん中だけを、バーの高さに合わせて伸ばす。</summary>
    private static void DrawSelected(SpriteBatch sb, float cx, float centerY, float h, double glowT, float flash)
    {
        if (_selected == null) return;
        float dh = h + (SelRowH - BarH);                       // 細いバー (高さ 160) の、まわりに 25px ずつ
        float left = cx - SelW / 2f, top = centerY - dh / 2f;
        for (int row = 0; row < 3; row++)
        {
            // 1 段目は 100% (うしろ)。2 段目は、75% から、ゆっくり点滅 (前)
            float a = row == 2 ? flash : row == 0 ? 1f : 0.5f + 0.25f * (float)Math.Cos(glowT * 2 * Math.PI / GlowPeriodSec);
            var col = Color.White * a;
            if (a <= 0.002f) continue;
            int sy = row * SelRowH;
            sb.Draw(_selected, new Rectangle((int)left, (int)top, SelW, SelCap), new Rectangle(0, sy, SelW, SelCap), col);
            sb.Draw(_selected, new Rectangle((int)left, (int)(top + SelCap), SelW, (int)Math.Round(dh - SelCap * 2)), new Rectangle(0, sy + SelCap, SelW, SelRowH - SelCap * 2), col);
            sb.Draw(_selected, new Rectangle((int)left, (int)(top + dh - SelCap), SelW, SelCap), new Rectangle(0, sy + SelRowH - SelCap, SelW, SelCap), col);
        }
    }

    private void DrawOverlayMoving(SpriteBatch sb, float cx, float centerY, float e)
    {
        // 細いとき: バー画像の中の、うす白い箱。広がりきったとき: OverlayBox (広がりきった位置からのずれを足す)
        var from = new Vector2(cx - BarW / 2f + OverlayArt.X, centerY - BarH / 2f + OverlayArt.Y);
        var fromSize = new Vector2(OverlayArt.Width, OverlayArt.Height);
        var to = new Vector2(OverlayBox.X + (cx - Center.X), OverlayBox.Y + (centerY - Center.Y));
        var toSize = new Vector2(OverlayBox.Width, OverlayBox.Height);
        var pos = Vector2.Lerp(from, to, e); var size = Vector2.Lerp(fromSize, toSize, e);
        var scale = new Vector2(size.X / OverlayArt.Width, size.Y / OverlayArt.Height);
        sb.Draw(_overlay, pos - new Vector2(OverlayArt.X * scale.X, OverlayArt.Y * scale.Y), null, Color.White * (CompactOverlayAlpha + (1f - CompactOverlayAlpha) * e), 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    private const float SlantPerPx = 0.1685f;

    public void DrawAt(GameContext ctx, float centerY, float e, float textAlpha = 1f, float popAlpha = 1f, double glowT = 0, float flash = 0f)
    {
        var sb = ctx.Sb;
        e = Math.Clamp(e, 0, 1);
        // 左右の位置は、高さだけで決まる (開く/閉じる の大きさでは変えない。変えると、途中で左右にズレて見える)。
        // 画素の端にそろえる (小数だと、上下の端と、まん中の伸ばす部分が、1px 近くズレる)
        float cx = MathF.Round(Center.X + SlantPerPx * (centerY - Center.Y));
        float h = BarH + (FinalCanvasH - BarH) * e;
        float left = cx - BarW / 2f, top = MathF.Round(centerY - h / 2f);
        if (e > 0.001f) DrawSelected(sb, cx, centerY, h, glowT, flash);   // 選ばれたバーの黄色いふち: バーより後ろ (広がりはじめた次のフレームから、細くなりきるまで)
        DrawBar(sb, left, top, h, Color.White);
        DrawOverlayMoving(sb, cx, centerY, e);   // 細いバーのときの Overlay が、そのまま、拡大しながら移動して、説明の箱になる
        DrawTitleAt(sb, cx, centerY, e, 1f);
        if (_hasTag) sb.Draw(_tag, new Vector2(left, top) + TagOffset, Color.White);
        DrawDetails(sb, new Vector2(cx - Center.X, centerY - Center.Y), Math.Clamp((e - 0.6f) / 0.4f, 0, 1), 1f, textAlpha, popAlpha, false);
    }

    private Texture2D? _silhouette;
    public const double FlashSec = 0.3, FlashScale = 1.25;   // 白い光が、消えながら、1.25 倍まで大きくなる

    /// <summary>細いバーが止まってから 0.15 秒後に、バーの形の白い光が、フェードで消えながら 1.5 倍に大きくなる。t = 光りはじめてからの秒。</summary>
    public void DrawFlash(GameContext ctx, float centerY, double t)
    {
        if (t < 0 || t >= FlashSec) return;
        if (_silhouette == null)
        {
            var px = new Color[_bar.Width * _bar.Height];
            _bar.GetData(px);
            for (int i = 0; i < px.Length; i++) { byte a = px[i].A; px[i] = new Color(a, a, a, a); }   // 形はそのまま、色は白 (乗算済みアルファ)
            _silhouette = new Texture2D(ctx.Gd, _bar.Width, _bar.Height);
            _silhouette.SetData(px);
        }
        float p = (float)(t / FlashSec);
        float cx = Center.X + SlantPerPx * (centerY - Center.Y);
        ctx.Sb.Draw(_silhouette, new Vector2(cx, centerY), null, Color.White * (1f - p), 0f, new Vector2(_bar.Width / 2f, _bar.Height / 2f), 1f + (float)(FlashScale - 1) * p, SpriteEffects.None, 0f);
    }

    /// <summary>バーが出はじめてから、すべて (文字まで) 出きるまでの秒。</summary>
    public static readonly double FullyShownSec = TimeAt(OverlayAppearH) + PopFadeSec;

    /// <summary>上下のバー (AI バトル演奏・段位道場) が、飛んでくる時刻。演奏ゲームの文字が 25% ほど出たころ。</summary>
    public static readonly double SideBarsStartSec = TimeAt(OverlayAppearH) + PopFadeSec * 0.25;

    /// <summary>画像全体の高さが target になる時刻 (出はじめからの秒)。</summary>
    private static double TimeAt(float target)
    {
        double lo = StretchFrom, hi = StretchFrom + StretchSec;
        for (int i = 0; i < 30; i++) { double m = (lo + hi) / 2; if (CanvasH(m) < target) lo = m; else hi = m; }
        return hi;
    }

    public void Dispose() { _silhouette?.Dispose(); _text.Dispose(); _compactText.Dispose(); _bar.Dispose(); _overlay.Dispose(); _pop.Dispose(); _tag.Dispose(); }
}
