using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>段位をえらぶ画面の画像 (07.dan/select)。なければ、その部品は描かない。</summary>
public sealed class DanSelectArt : IDisposable
{
    public static readonly string Dir = Path.Combine(Env.Default, "graphics", "07.dan", "select");
    private readonly GraphicsDevice _gd; private readonly Dictionary<string, Texture2D?> _t = new();
    public DanSelectArt(GraphicsDevice gd) { _gd = gd; }
    public Texture2D? this[string name]
    {
        get
        {
            if (_t.TryGetValue(name, out var t)) return t;
            var p = Path.Combine(Dir, name + ".png"); return _t[name] = Skin.Exists(p) ? Gfx.LoadTexture(_gd, p) : null;
        }
    }
    public void Draw(SpriteBatch sb, string name, float x, float y, Color? c = null) { if (this[name] is { } t) sb.Draw(t, new Vector2(x, y), c ?? Color.White); }
    /// <summary>ほかの画面といっしょに使う画像: 段位の札 (07.dan/info/plate)・確認の窓のボタン (01.entry の名前入力)。</summary>
    public const string Plate = "../info/plate/", Button = "../../01.entry/card/NameEntry/selection_box", ButtonCursor = Button + "_highlight";
    private static IEnumerable<string> Shared()
    {
        string plates = Path.Combine(Dir, Plate); if (Skin.DirExists(plates)) foreach (var f in Skin.GetFiles(plates, "*.png")) yield return f;
        foreach (var n in new[] { Button, ButtonCursor }) { var p = Path.Combine(Dir, n + ".png"); if (Skin.Exists(p)) yield return p; }
    }
    /// <summary>使う前に、全部読んでおく。</summary>
    public void Preload()
    {
        if (!Skin.DirExists(Dir)) return;
        var files = Skin.GetFiles(Dir, "*.png", SearchOption.AllDirectories).Concat(Shared()).ToArray(); var px = new Color[files.Length][]; var size = new Point[files.Length];
        System.Threading.Tasks.Parallel.For(0, files.Length, i =>        // 読むのは同時に、テクスチャにするのは 1 枚ずつ
        {
            try
            {
                var im = StbImageSharp.ImageResult.FromMemory(Skin.ReadAllBytes(files[i]), StbImageSharp.ColorComponents.RedGreenBlueAlpha); var d = im.Data; var p = new Color[im.Width * im.Height];
                for (int k = 0; k < p.Length; k++) { int a = d[k * 4 + 3]; p[k] = new Color(d[k * 4] * a / 255, d[k * 4 + 1] * a / 255, d[k * 4 + 2] * a / 255, a); }
                px[i] = p; size[i] = new Point(im.Width, im.Height);
            }
            catch (Exception e) { Console.WriteLine($"[danselect] {Path.GetFileName(files[i])} を読めませんでした ({e.Message})"); }
        });
        for (int i = 0; i < files.Length; i++)
        {
            string name = Path.GetRelativePath(Dir, files[i])[..^4].Replace('\\', '/'); if (px[i] == null) { _t[name] = null; continue; }
            var t = new Texture2D(_gd, size[i].X, size[i].Y); t.SetData(px[i]); _t[name] = t;
        }
    }
    public void Dispose() { foreach (var t in _t.Values) t?.Dispose(); }
}

/// <summary>1 つの段位の、大きい板 (段位の札・3 曲・合格条件)。場所と大きさは、参考の録画から測ったもの。1 回だけ画像にして、使いまわす。</summary>
public sealed class DanBoard : IDisposable
{
    public readonly DanCourse Course; private readonly SongLibrary.SongInfo[] _songs; private RenderTarget2D? _rt; private readonly RenderTarget2D?[] _pool;
    public DanBoard(DanCourse c, RenderTarget2D?[] pool)
    {
        Course = c; _pool = pool; _songs = new SongLibrary.SongInfo[c.Songs.Count];
        for (int i = 0; i < _songs.Length; i++) _songs[i] = SongLibrary.LoadSong(c.Songs[i].Tja);
    }

    private const float X = 330, Y = 182, RowPitch = 110, JudgeX = 766, JudgeY = 613, JudgePitch = 132, SegPitch = 327;
    private const int TitleSize = 38, StarSize = 29, HeadSize = 24, GaugeSize = 36, NumSize = 30, LabelSize = 17; private const float BestSize = 28.5f, TitleMaxW = 1120;       // 長い曲名は、板に入る大きさに (仮)
    private static readonly Color Ink = new(40, 40, 40), Brown = new(80, 61, 46), Line = new(75, 61, 44);

    /// <summary>板の色。0 黄 / 1 青 / 2 赤 / 3 銀 / 4 金 / 5 緑 / 6 橙。</summary>
    private static int Side(int plate) => plate switch { < 5 => 0, < 10 => 1, < 15 => 2, < 18 => 3, 18 => 4, 19 => 6, _ => 5 };

    private static Texture2D? _corner;
    private static Texture2D Corner(GraphicsDevice gd)       // 右上の角 (太さ 2、半径 24)
    {
        if (_corner is { IsDisposed: false }) return _corner;
        const int n = 24; var px = new Color[n * n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { float d = MathF.Sqrt((x + 0.5f) * (x + 0.5f) + (n - y - 0.5f) * (n - y - 0.5f)); px[y * n + x] = Color.White * (Math.Clamp(n - d, 0, 1) * Math.Clamp(d - n + 3, 0, 1)); }
        _corner = new Texture2D(gd, n, n); _corner.SetData(px); return _corner;
    }

    /// <summary>板を画像にする。描画の外で呼ぶこと。</summary>
    public RenderTarget2D Prepare(GameContext ctx, DanSelectArt art, Func<int, bool> seen, DanRecord? best)
    {
        bool fresh = best == _best; _best = best; if (fresh && _rt != null && Array.IndexOf(_pool, _rt) is var at and >= 0) { for (int i = at; i > 0; i--) _pool[i] = _pool[i - 1]; _pool[0] = _rt; return _rt; }      // 使った順にならべる
        var rt = _pool[^1] ?? new RenderTarget2D(ctx.Gd, Gfx.W, Gfx.H);
        for (int i = _pool.Length - 1; i > 0; i--) _pool[i] = _pool[i - 1];
        _pool[0] = _rt = rt;
        ctx.Gd.SetRenderTarget(rt); ctx.Gd.Clear(Color.Transparent); Gfx.Begin(ctx.Sb); Paint(ctx, art, seen, best); ctx.Sb.End(); ctx.Gd.SetRenderTarget(null);
        return rt;
    }
    /// <summary>この画像は、ほかの段位が使うことになった。</summary>
    public void Drop(RenderTarget2D rt) { if (_rt == rt) _rt = null; }
    public RenderTarget2D? Image => _rt;

    private DanRecord? _best;
    private void Paint(GameContext ctx, DanSelectArt art, Func<int, bool> seen, DanRecord? best)
    {
        var sb = ctx.Sb; int side = Side(Course.Plate);
        art.Draw(sb, "board/Box", X, Y);
        art.Draw(sb, $"board/side/l_{side}", X + 34, Y + 32); art.Draw(sb, $"board/side/r_{side}", X + 1470, Y + 32);
        for (int i = 0; i < _songs.Length && i < 3; i++)
        {
            float y = 234 + RowPitch * i; int course = Course.Songs[i].Course;
            art.Draw(sb, "board/row", 412, y); art.Draw(sb, $"board/label/{i}", 430, y + 12); art.Draw(sb, $"board/diff/{course}", 528, y + 7);
            art.Draw(sb, "board/difficulty_star", 528, y + 55);
            string lv = _songs[i].Levels[course].ToString(); var sf = ctx.Fonts.Get(FontRole.Main, StarSize); var sm = sf.MeasureString(lv);
            sf.DrawText(sb, lv, new Vector2(582 - sm.X / 2, y + 73.5f - sm.Y / 2), Color.Black);
            bool hide = Course.Songs[i].Hidden && !seen(i);
            string title = hide ? "？？？" : _songs[i].Title; int size = TitleSize; float w = TextDraw.MeasureSpaced(ctx.Fonts.Get(FontRole.Main, size), title, FontRole.Main).X;
            if (w > TitleMaxW) size = (int)(size * TitleMaxW / w);
            Text(ctx, size, title, 633, y + 51.4f, 0, Color.White, Ink, 4f * size / TitleSize);
        }
        // 合格条件の枠
        art.Draw(sb, "board/exam_header", 420, 568);
        void Rect(int x, int y, int w, int h) => sb.Draw(Gfx.Pixel, new Rectangle(x, y, w, h), Line);
        Rect(830, 603, 930, 2); Rect(1782, 627, 2, 394); Rect(420, 605, 2, 416); sb.Draw(Corner(ctx.Gd), new Vector2(1760, 603), Line);
        art.Draw(sb, "board/exam_gauge_box", 436, 615); art.Draw(sb, "board/exam_gauge_best_pill", 446, 731);
        Text(ctx, HeadSize, "魂ゲージ", 597, 636, 0.5f, Color.White, Brown, 3);
        Text(ctx, GaugeSize, "%以上", 731, 693.5f, 1, Color.White, Color.Black, 4); Text(ctx, GaugeSize, Course.Gauge.Red.ToString(), 610, 693.5f, 1, Color.White, Color.Black, 4);
        if (best?.Values != null) { Text(ctx, LabelSize, "自己ベスト", 454, 748, 0, Color.Black, Color.Transparent, 0); Text(ctx, BestSize, best.Gauge + " %", 734, 748, 1, Color.Black, Color.Transparent, 0); }
        for (int k = 0; k < Course.Conditions.Count && k < 3; k++)
        {
            var c = Course.Conditions[k]; float y = JudgeY + JudgePitch * k;
            art.Draw(sb, "board/judge_box", JudgeX, y); Text(ctx, HeadSize, c.Name, 922, y + 23, 0.5f, Color.White, Brown, 3);
            for (int s = 0; s < (c.PerSong ? Math.Min(3, c.Borders.Length) : 1); s++)
            {
                float x = SegPitch * s;
                art.Draw(sb, $"board/seg/{(c.PerSong ? s + 1 : 0)}", 780 + x, y + 50); art.Draw(sb, "board/exam_best_pill", 783 + x, y + 87);
                if (best?.Values is { } bv && k < bv.Length && s < bv[k].Length) { Text(ctx, LabelSize, "自己ベスト", 791 + x, y + 104, 0, Color.Black, Color.Transparent, 0); Text(ctx, BestSize, bv[k][s].ToString(), 1087 + x, y + 104, 1, Color.Black, Color.Transparent, 0); }
                Text(ctx, NumSize, c.Less ? "未満" : "以上", 1083 + x, y + 66.8f, 1, Color.White, Color.Black, 3); Text(ctx, NumSize, c.Of(s).Red.ToString(), 1012 + x, y + 66.8f, 1, Color.White, Color.Black, 3);
            }
        }
        art.Draw(sb, DanSelectArt.Plate + Course.Plate, 118, 171); if (best is { Mark: > 0 }) art.Draw(sb, $"mark/big/{best.Mark - 1}", 95, 512);
    }

    public static void Text(GameContext ctx, float size, string s, float x, float cy, float ax, Color fill, Color edge, float r)
    {
        var f = ctx.Fonts.Get(FontRole.Main, size); var m = TextDraw.MeasureSpaced(f, s, FontRole.Main);
        TextDraw.OutlinedSpaced(ctx.Sb, f, FontRole.Main, s, new Vector2(MathF.Round(x - m.X * ax), MathF.Round(cy - m.Y / 2)), fill, edge, r);
    }

    public void Dispose() { }
}
