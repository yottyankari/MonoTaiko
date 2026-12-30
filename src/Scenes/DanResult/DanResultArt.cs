using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>段位リザルトの画像 (07.dan/result。スコアの数字は、ふつうのリザルトの 05.result から。段位の札・丸印・枠・難易度は、07.dan の info と select から)。画面を作るときに、使うものだけ、同時に読む。なければ、その部品は描かない。</summary>
public sealed class DanResultArt : IDisposable
{
    private static readonly string Dir = Path.Combine(Env.Default, "graphics", "07.dan");
    private readonly GraphicsDevice _gd; private readonly Dictionary<string, Texture2D?> _t = new();
    /// <summary>2 枚めの板の、中の枠がないもの。</summary>
    public readonly Texture2D? Blank;
    /// <summary>スコアの数字 (05.result)。1 字 70x85 で、上の段が黒い縁、下の段が中の白。</summary>
    public Texture2D? Score => _t.GetValueOrDefault(ScoreName);
    private const string ScoreName = "../05.result/Score_Number";
    public const int BoxTop = 58, BoxBottom = 278;       // 板の中で、点数などの枠があるところ

    public DanResultArt(GraphicsDevice gd, int plate, int rank, int ring, string? backdrop, string glyphs, IEnumerable<int> chars)
    {
        _gd = gd; var want = new List<string>();
        void Folder(string f) { var d = Path.Combine(Dir, f); if (Skin.DirExists(d)) want.AddRange(Skin.GetFiles(d, "*.png").Select(p => f + "/" + Path.GetFileNameWithoutExtension(p))); }
        foreach (var f in new[] { "background", "result_info", "result_info/counter", "result_info/song_num", "exam_info/value_counter", "exam_info/value_counter_max", "exam_info/exam_sub_counter", "exam_info/exam_sub_counter_max", "tamashii", "tamashii/num_clear", "tamashii/num_max", "tamashii/num_noclear" }) Folder("result/" + f);
        Folder("info/badge"); Folder("select/board/diff"); foreach (var n in new[] { "select/board/difficulty_star", "info/exam_frame_back_all", "info/exam_frame_front_all", "info/gauge_border_cell", $"info/plate/{plate}" }) want.Add(n);
        foreach (var n in new[] { "good", "ok", "bad", "drumroll" }) want.Add($"result/result_info/{n}");
        foreach (var n in new[] { "bg", "rainbow", "sub_bg", "sub_front", "sub_rainbow" }) want.Add("result/exam_info/exam_" + n);
        want.Add(ScoreName); want.Add("gauge/rainbow");
        if (rank == 0) Folder("result/mark/fail");
        else { Folder("result/mark/shine"); string text = rank == 2 ? "gold" : "red"; foreach (var n in new[] { $"disc_{ring}", $"glow_{ring}", $"ray_{ring}", "disc_white", "text_white", "text_" + text, $"text_{text}_glow", "star" }) want.Add("result/mark/" + n); want.Add("result/shoudan/star"); }
        if (backdrop != null) { want.Add("result/shoudan/" + backdrop); want.Add("result/shoudan/piece"); for (int i = 0; i < 3; i++) want.Add($"result/shoudan/ray/{(backdrop == "bg_g" ? "g" : "w")}{i}"); foreach (int c in chars) want.Add($"result/shoudan/{glyphs}/{c}"); if (plate == DanResultScene.Tatsujin) { want.Add("result/congrats/text_bg"); want.Add("result/congrats/text_02/0"); } }

        var px = new Color[want.Count][]; var size = new Point[want.Count];
        Parallel.For(0, want.Count, i =>
        {
            var p = Path.Combine(Dir, want[i] + ".png"); if (!Skin.Exists(p)) return;
            try
            {
                var im = StbImageSharp.ImageResult.FromMemory(Skin.ReadAllBytes(p), StbImageSharp.ColorComponents.RedGreenBlueAlpha); var d = im.Data; var c = new Color[im.Width * im.Height];
                for (int k = 0; k < c.Length; k++) { int a = d[k * 4 + 3]; c[k] = new Color(d[k * 4] * a / 255, d[k * 4 + 1] * a / 255, d[k * 4 + 2] * a / 255, a); }
                px[i] = c; size[i] = new Point(im.Width, im.Height);
            }
            catch (Exception e) { Console.WriteLine($"[danresult] {want[i]} を読めませんでした ({e.Message})"); }
        });
        for (int i = 0; i < want.Count; i++) _t[want[i]] = px[i] == null ? null : Make(px[i], size[i].X, size[i].Y);

        Color[]? Px(string n, out int w, out int h) { int i = want.IndexOf("result/" + n); w = h = 0; if (i < 0 || px[i] == null) return null; w = size[i].X; h = size[i].Y; return px[i]; }
        if (Px("background/result_board_1", out int bw, out _) is { } bp)
        {
            var c = (Color[])bp.Clone(); int from = 100, to = bw - 60;       // 下の模様で、枠をうめる (模様は 224px ごとに同じ)
            for (int y = BoxTop; y < BoxBottom; y++) Array.Copy(bp, (y + 224) * bw + from, c, y * bw + from, to - from);
            Blank = Make(c, bw, bp.Length / bw);
        }
    }
    private Texture2D Make(Color[] c, int w, int h) { var t = new Texture2D(_gd, w, h); t.SetData(c); return t; }

    /// <summary>07.dan/result の画像。頭に @ をつけると、07.dan の画像 (ほかの画面といっしょに使うもの)。</summary>
    public Texture2D? this[string name] => _t.GetValueOrDefault(name[0] == '@' ? name[1..] : "result/" + name);
    public void Draw(SpriteBatch sb, string name, float x, float y, float a = 1) { if (this[name] is { } t) sb.Draw(t, new Vector2(x, y), Color.White * a); }
    public void Dispose() { foreach (var t in _t.Values) t?.Dispose(); Blank?.Dispose(); }
}
