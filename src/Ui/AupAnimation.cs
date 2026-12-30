using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StbImageSharp;

namespace MonoTaiko;

/// <summary>
/// AviUtl2 のプロジェクト (.aup2) を、そのまま再生する。使えるもの:
/// 画像ファイル + 標準描画 (X / Y / 中心X / 中心Y / 回転 (X軸・Y軸は、遠近なしで縮める) / 拡大率 / 縦横比 / 透明度 / 合成モードの通常と加算)、拡大率フィルタ、グループ制御 (X / Y / Z軸回転 / 拡大率 / 対象レイヤー数)、
/// 隠したレイヤー、直線移動 (時間制御つきも)・瞬間移動、音声ファイル (Sounds。鳴らすのは、使う側)。使えないものがあれば、読むときに書き出す。
/// 画像は、.aup2 に書かれた場所の後ろのほうが合うものを、指定のフォルダから探す。レイヤーの番号が大きいほど、手前。
/// </summary>
public sealed class AupAnimation : IDisposable
{
    private sealed class Effect { public string Name = ""; public readonly Props P = new(); }
    // 部品が何万もある aup2 で、メモリのごみを出さない (ごみ集めで、画面が止まる) ように、使う項目だけを、小さな表で持つ
    private sealed class Props
    {
        private readonly List<(string K, string V)> _l = new(8);
        public void Set(string k, string v) { for (int i = 0; i < _l.Count; i++) if (_l[i].K == k) { _l[i] = (k, v); return; } _l.Add((k, v)); }
        public string? GetValueOrDefault(string k) { foreach (var (a, v) in _l) if (a == k) return v; return null; }
        public string GetValueOrDefault(string k, string def) => GetValueOrDefault(k) ?? def;
    }
    private static readonly HashSet<string> Used = new() { "effect.name", "ファイル", "連番ファイル", "再生位置", "X", "Y", "中心X", "中心Y", "X軸回転", "Y軸回転", "Z軸回転", "拡大率", "縦横比", "透明度", "合成モード", "Group", "対象レイヤー数" };
    private sealed class Obj { public int Layer, Start, End; public int[] Keys = Array.Empty<int>(); public readonly List<Effect> Fx = new(); }

    /// <summary>動く値。V が 1 つなら、ずっと同じ。</summary>
    private readonly struct Track
    {
        private readonly float _one; private readonly float[]? _v; private readonly int[] _at; private readonly bool _hold; private readonly Vector4? _curve;      // _at[i]: _v[i] になるコマ
        public Track(string? text, float def, Obj o, int last, Action<string> warn)
        {
            _v = null; _at = Array.Empty<int>(); _hold = false; _curve = null; _one = def;
            if (string.IsNullOrEmpty(text) || float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _one)) { if (string.IsNullOrEmpty(text)) _one = def; return; }       // 動かない値
            int bar = text?.IndexOf('|') ?? -1;
            if (bar >= 0)       // 時間制御: 「…,直線移動(時間制御),0|x1,y1,x2,y2」の 3 次ベジェ
            {
                var c = text![(bar + 1)..].Split(',').Select(s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) ? n : float.NaN).ToArray(); text = text[..bar];
                if (c.Length >= 4 && !c.Take(4).Any(float.IsNaN)) _curve = new Vector4(c[0], c[1], c[2], c[3]);
            }
            var v = new List<float>(); string move = "";
            foreach (var s in (text ?? "").Split(',')) { if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float n)) { move = s.Replace("(時間制御)", ""); break; } v.Add(n); }
            if (v.Count == 0) v.Add(def);
            _hold = move == "瞬間移動"; if (move is not ("" or "直線移動" or "瞬間移動")) warn($"動き「{move}」(直線移動として動かす)");
            if (move == "" && v.Count > 1) v.RemoveRange(1, v.Count - 1);
            _v = v.ToArray(); _at = new int[_v.Length];
            for (int i = 0; i < _at.Length; i++)       // last = 最後の値になるコマ
                _at[i] = i == _at.Length - 1 ? last : _at.Length == o.Keys.Length ? o.Keys[i] : o.Start + (last - o.Start) * i / (_at.Length - 1);
        }
        public float At(int f)
        {
            if (_v == null) return _one; if (_v.Length == 1) return _v[0];
            int i = 0; while (i < _v.Length - 2 && f >= _at[i + 1]) i++;
            if (_hold) return _v[i];
            float u = Math.Clamp((f - _at[i]) / (float)Math.Max(1, _at[i + 1] - _at[i]), 0, 1);
            return _v[i] + (_v[i + 1] - _v[i]) * (_curve is { } c ? Ease(c, u) : u);
        }
        private static float Ease(Vector4 c, float u)
        {
            float lo = 0, hi = 1, t = u;
            for (int i = 0; i < 24; i++) { t = (lo + hi) / 2; if (Bezier(c.X, c.Z, t) < u) lo = t; else hi = t; }
            return Bezier(c.Y, c.W, t);
        }
        private static float Bezier(float a, float b, float t) => 3 * (1 - t) * (1 - t) * t * a + 3 * (1 - t) * t * t * b + t * t * t;
    }

    /// <summary>画像 1 枚。読む (Px) のは別のスレッドでもよく、画面の機器に渡す (Tex) のは主スレッド。</summary>
    public sealed class Picture
    {
        public int W, H; public byte[]? Px; public Texture2D? Tex;
        public static Picture Read(string path)
        {
            ImageResult img; using (var fs = Skin.OpenRead(path)) img = ImageResult.FromStream(fs, ColorComponents.RedGreenBlueAlpha);
            var d = img.Data;
            for (int i = 0; i < d.Length; i += 4) { int a = d[i + 3]; if (a == 255) continue; d[i] = (byte)(d[i] * a / 255); d[i + 1] = (byte)(d[i + 1] * a / 255); d[i + 2] = (byte)(d[i + 2] * a / 255); }
            return new Picture { W = img.Width, H = img.Height, Px = d };
        }
        public void Upload(GraphicsDevice gd) { if (Px == null) return; Tex = new Texture2D(gd, W, H); Tex.SetData(Px); Px = null; }
    }

    private sealed class Group { public int Layer, Last, Start, End; public string No = "0"; public Track X, Y, Rot, Scale, Fade; }
    private sealed class Part
    {
        public int Layer, Start, End; public Picture Pic = null!; public bool Add; public Group[] Groups = Array.Empty<Group>();
        public Track X, Y, CenterX, CenterY, RotX, RotY, Rot, Scale, Aspect, Fade; public (Track All, Track X, Track Y)[] Zoom = Array.Empty<(Track, Track, Track)>();
    }

    public readonly int Width, Height, Rate, Frames;
    /// <summary>1 周の長さ (秒)。</summary>
    public double Duration => Frames / (double)Rate;
    /// <summary>音声ファイル: Start のコマで、File を Offset 秒の位置から鳴らす。</summary>
    public readonly record struct Sound(string File, int Start, double Offset);
    public readonly List<Sound> Sounds = new();
    private readonly List<Part> _parts = new();
    private readonly Dictionary<string, Picture> _pics;
    /// <summary>使っている画像 (Read したときは、描く前に、全部 Upload する)。</summary>
    public IEnumerable<Picture> Pictures => _pics.Values;
    private const int Chunk = 64; private Part[][] _at = Array.Empty<Part[]>();       // Chunk コマごとの、そこに出てくる部品 (部品が何万もある aup2 でも、描くときに全部は見ない)

    /// <summary>読む (画像は、.aup2 と同じフォルダから)。ファイルがない・読めない・描くものがないときは null。</summary>
    public static AupAnimation? Load(GraphicsDevice gd, string aupPath, bool endOnLast = false)
    {
        var a = Read(aupPath, endOnLast); if (a != null) foreach (var p in a.Pictures) p.Upload(gd);
        return a;
    }

    /// <summary>読むだけ (別のスレッドでもよい)。描く前に、主スレッドで Pictures を Upload する。</summary>
    /// <param name="pics">同じ画像を使う aup2 どうしで、画像を分けあうとき。</param>
    public static AupAnimation? Read(string aupPath, bool endOnLast = false, Dictionary<string, Picture>? pics = null)
    {
        if (!Skin.Exists(aupPath)) return null;
        try { var a = new AupAnimation(aupPath, endOnLast, pics); if (a._parts.Count > 0) return a; }
        catch (Exception e) { Console.WriteLine($"[aup] {aupPath} を読めませんでした ({e.Message})"); }
        return null;
    }

    /// <param name="endOnLast">動きの最後の値になるコマ。true = そのオブジェクトの最後のコマ、false = その次のコマ (つぎのオブジェクトへ、なめらかにつながる)。</param>
    private AupAnimation(string aupPath, bool endOnLast, Dictionary<string, Picture>? pics)
    {
        _pics = pics ?? new(StringComparer.OrdinalIgnoreCase);
        string imageDir = Path.GetDirectoryName(Path.GetFullPath(aupPath))!;
        int LastOf(Obj o) => endOnLast ? Math.Max(o.Start, o.End) : o.End + 1;
        var objs = new Dictionary<int, Obj>();
        var fx = new Dictionary<(int, int), Effect>();
        var scene = new Dictionary<string, string>();
        var hidden = new HashSet<int>(); int hideLayer = -1;
        string sec = "";
        int oi = -1, ei = -1;       // いまの [oi] か [oi.ei]
        var used = Used.GetAlternateLookup<ReadOnlySpan<char>>(); var values = new HashSet<string>(); var known = values.GetAlternateLookup<ReadOnlySpan<char>>();       // 同じ文字の値は、使いまわす
        foreach (var lineAt in Skin.ReadAllText(aupPath).AsSpan().EnumerateLines())
        {
            var line = lineAt.TrimEnd();
            if (line.Length > 1 && line[0] == '[' && line[^1] == ']')
            {
                var name = line[1..^1]; hideLayer = oi = ei = -1; int dot = name.IndexOf('.');
                if (int.TryParse(dot < 0 ? name : name[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out int a) && (dot < 0 || int.TryParse(name[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out ei))) { oi = a; sec = ""; }
                else { sec = name.ToString(); ei = -1; }
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            if (oi >= 0 && ei >= 0)
            {
                if (!used.TryGetValue(line[..eq], out var key)) continue;
                if (!known.TryGetValue(line[(eq + 1)..], out var val)) values.Add(val = line[(eq + 1)..].ToString());
                if (!objs.TryGetValue(oi, out var ob)) objs[oi] = ob = new Obj();
                if (!fx.TryGetValue((oi, ei), out var e)) { fx[(oi, ei)] = e = new Effect(); ob.Fx.Add(e); }
                if (key == "effect.name") e.Name = val; else e.P.Set(key, val);
                continue;
            }
            string k = line[..eq].ToString(), v = line[(eq + 1)..].ToString();
            if (sec == "scene.0") { scene[k] = v; continue; }
            if (sec.StartsWith("layer.")) { if (k == "layer") hideLayer = int.Parse(v); else if (k == "hide" && v == "1") hidden.Add(hideLayer); continue; }
            if (oi < 0) continue;
            if (!objs.TryGetValue(oi, out var o)) objs[oi] = o = new Obj();
            if (k == "layer") o.Layer = int.Parse(v);
            else if (k == "frame") { o.Keys = v.Split(',').Select(int.Parse).ToArray(); o.Start = o.Keys[0]; o.End = o.Keys[^1]; }
        }
        Width = int.Parse(scene.GetValueOrDefault("video.width", "0"));
        Height = int.Parse(scene.GetValueOrDefault("video.height", "0"));
        Rate = Math.Max(1, int.Parse(scene.GetValueOrDefault("video.rate", "60")));

        var warned = new HashSet<string>();
        void Warn(string s) { if (warned.Add(s)) Console.WriteLine($"[aup] {Path.GetFileName(Path.GetDirectoryName(aupPath))}/{Path.GetFileName(aupPath)}: 使えない {s}"); }
        var groups = new List<Group>();
        foreach (var o in objs.Values)
        {
            if (hidden.Contains(o.Layer)) continue;
            var sound = o.Fx.Find(e => e.Name == "音声ファイル");
            Frames = Math.Max(Frames, sound != null ? o.Start + 1 : o.End + 1);       // 音の長さは、1 周の長さに入れない
            if (sound != null) Sounds.Add(new Sound(Path.GetFileName(sound.P.GetValueOrDefault("ファイル", "").Replace('\\', '/')), o.Start, new Track(sound.P.GetValueOrDefault("再生位置"), 0, o, LastOf(o), _ => { }).At(o.Start)));
            if (o.Fx.Find(e => e.Name == "グループ制御") is not { } g) continue;
            Track T(string k, float def) => new(g.P.GetValueOrDefault(k), def, o, LastOf(o), Warn);
            int n = int.TryParse(g.P.GetValueOrDefault("対象レイヤー数"), out int c) ? c : 0;       // 0 = 下の全部
            groups.Add(new Group { Layer = o.Layer, Last = n > 0 ? o.Layer + n : int.MaxValue, Start = o.Start, End = o.End, No = g.P.GetValueOrDefault("Group", "0"), X = T("X", 0), Y = T("Y", 0), Rot = T("Z軸回転", 0), Scale = T("拡大率", 100), Fade = T("透明度", 0) });
        }
        groups.Sort((a, b) => b.Layer.CompareTo(a.Layer));       // 近いグループから、順に掛ける
        foreach (var o in objs.Values.OrderBy(o => o.Layer))
        {
            if (hidden.Contains(o.Layer)) continue;
            foreach (var e in o.Fx) if (e.Name is not ("画像ファイル" or "標準描画" or "拡大率" or "グループ制御" or "音声ファイル" or "音声再生")) Warn($"「{e.Name}」");
            if (o.Fx.Find(e => e.Name == "画像ファイル") is not { } img || o.Fx.Find(e => e.Name == "標準描画") is not { } dr) continue;
            if (img.P.GetValueOrDefault("連番ファイル", "0") != "0") Warn("連番ファイル");
            if (Find(imageDir, img.P.GetValueOrDefault("ファイル", "")) is not { } pic) { Warn($"画像 {Path.GetFileName(img.P.GetValueOrDefault("ファイル", "").Replace('\\', '/'))} (見つからない)"); continue; }
            Track T(string k, float def) => new(dr.P.GetValueOrDefault(k), def, o, LastOf(o), Warn);
            string blend = dr.P.GetValueOrDefault("合成モード", "通常"), no = dr.P.GetValueOrDefault("Group", "0"); if (blend is not ("通常" or "加算")) Warn($"合成モード「{blend}」(通常で描く)");
            _parts.Add(new Part
            {
                Layer = o.Layer, Start = o.Start, End = o.End, Pic = pic, Add = blend == "加算",
                Groups = groups.FindAll(g => g.Layer < o.Layer && o.Layer <= g.Last && g.No == no && g.Start <= o.End && g.End >= o.Start).ToArray(),
                X = T("X", 0), Y = T("Y", 0), CenterX = T("中心X", 0), CenterY = T("中心Y", 0), RotX = T("X軸回転", 0), RotY = T("Y軸回転", 0), Rot = T("Z軸回転", 0), Scale = T("拡大率", 100), Aspect = T("縦横比", 0), Fade = T("透明度", 0),
                Zoom = o.Fx.Where(e => e.Name == "拡大率").Select(e => (new Track(e.P.GetValueOrDefault("拡大率"), 100, o, LastOf(o), Warn), new Track(e.P.GetValueOrDefault("X"), 100, o, LastOf(o), Warn), new Track(e.P.GetValueOrDefault("Y"), 100, o, LastOf(o), Warn))).ToArray(),
            });
        }
        var at = new List<Part>[(Frames + Chunk - 1) / Chunk]; for (int i = 0; i < at.Length; i++) at[i] = new();
        foreach (var o in _parts) for (int i = Math.Max(0, o.Start) / Chunk; i <= o.End / Chunk; i++) at[i].Add(o);
        _at = Array.ConvertAll(at, l => l.ToArray());
    }

    // 「...\背景\上\0.png」なら、背景/上/0.png → 上/0.png → 0.png の順に探す (違うフォルダの、同じ名前の画像を取り違えないように)
    private readonly Dictionary<string, Picture?> _found = new();      // 同じ画像を使う部品が何千もあるので、探した結果を覚えておく
    private Picture? Find(string dir, string file) => _found.TryGetValue(file, out var t) ? t : _found[file] = Search(dir, file);
    private Picture? Search(string dir, string file)
    {
        var p = file.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < p.Length; i++)
        {
            if (p[i].Contains(':') || p[i..].Contains("..")) continue;
            string path = Path.Combine(dir, Path.Combine(p[i..]));
            if (_pics.TryGetValue(path, out var t)) return t;
            if (Skin.Exists(path)) return _pics[path] = Picture.Read(path);
        }
        return null;
    }

    /// <summary>秒 t (くり返す) のコマを描く。origin = 画面の上での、動画の左上。加算も、ふつうの Begin のままでよい。</summary>
    public void Draw(SpriteBatch sb, Vector2 origin, double t, float alpha)
    {
        if (Frames == 0) return;
        DrawFrame(sb, origin, (int)((long)(Math.Max(0, t) * Rate) % Frames), alpha);
    }

    /// <summary>秒 → コマ (くり返さずに、最後のコマで止まる)。</summary>
    public int FrameAt(double t) => Math.Clamp((int)Math.Floor(t * Rate), 0, Math.Max(0, Frames - 1));

    /// <summary>f コマ目に見えている絵の、高さ (Y) の平均。</summary>
    public float MeanY(int f)
    {
        if (f < 0 || f >= Frames || f / Chunk >= _at.Length) return 0;
        float sum = 0; int n = 0;
        foreach (var o in _at[f / Chunk])
        {
            if (f < o.Start || f > o.End || o.Fade.At(f) >= 100) continue;
            var pos = new Vector2(o.X.At(f), o.Y.At(f) - o.CenterY.At(f));
            foreach (var g in o.Groups) if (f >= g.Start && f <= g.End) pos = new Vector2(g.X.At(f), g.Y.At(f)) + Vector2.Transform(pos * (g.Scale.At(f) / 100f), Matrix.CreateRotationZ(MathHelper.ToRadians(g.Rot.At(f))));
            sum += pos.Y; n++;
        }
        return n == 0 ? 0 : sum / n;
    }

    /// <summary>動画の外にはみ出した分を、切り落とす (回っている絵は、そのまま)。</summary>
    public bool Clip { get; set; }
    /// <summary>動画の幅より広い絵 (流れる模様など) だけは、この左右で切る。</summary>
    public (float L, float R)? WideClip { get; set; }

    /// <summary>f コマ目を描く。</summary>
    public void DrawFrame(SpriteBatch sb, Vector2 origin, int f, float alpha = 1)
    {
        if (f < 0 || f >= Frames || f / Chunk >= _at.Length) return;
        foreach (var o in _at[f / Chunk])
        {
            if (f < o.Start || f > o.End || o.Pic.Tex is not { } tex) continue;
            float op = Math.Clamp(1 - o.Fade.At(f) / 100f, 0, 1) * alpha;
            if (op <= 0.002f) continue;
            var pos = new Vector2(o.X.At(f), o.Y.At(f)); float rot = o.Rot.At(f), aspect = Math.Clamp(o.Aspect.At(f) / 100f, -1, 1);
            var zoom = Vector2.One; foreach (var z in o.Zoom) zoom *= new Vector2(z.X.At(f), z.Y.At(f)) * z.All.At(f) / 10000f;
            var scale = zoom * (o.Scale.At(f) / 100f) * new Vector2(aspect > 0 ? 1 - aspect : 1, aspect < 0 ? 1 + aspect : 1);       // 縦横比: ＋ = 縦長 (横が縮む)、− = 横長 (縦が縮む)
            foreach (var g in o.Groups)
            {
                if (f < g.Start || f > g.End) continue;
                float gs = g.Scale.At(f) / 100f, gr = g.Rot.At(f);
                pos = new Vector2(g.X.At(f), g.Y.At(f)) + Vector2.Transform(pos * gs, Matrix.CreateRotationZ(MathHelper.ToRadians(gr))); scale *= gs; rot += gr; op *= 1 - g.Fade.At(f) / 100f;
            }
            scale *= new Vector2(MathF.Cos(MathHelper.ToRadians(o.RotY.At(f))), MathF.Cos(MathHelper.ToRadians(o.RotX.At(f))));       // マイナスなら、裏返し
            if (op <= 0.002f || Math.Abs(scale.X) < 1e-4f || Math.Abs(scale.Y) < 1e-4f) continue;
            var flip = (scale.X < 0 ? SpriteEffects.FlipHorizontally : 0) | (scale.Y < 0 ? SpriteEffects.FlipVertically : 0);
            var center = new Vector2(tex.Width / 2f + o.CenterX.At(f) / Math.Max(0.0001f, zoom.X), tex.Height / 2f + o.CenterY.At(f) / Math.Max(0.0001f, zoom.Y));
            var color = Color.White * op; if (o.Add) color.A = 0;       // 乗算済みの絵なので、A を 0 にすると足し算になる
            if (Clip && rot == 0 && flip == SpriteEffects.None)
            {
                var tl = new Vector2(Width / 2f, Height / 2f) + pos - center * scale; var (cl, cr) = WideClip is { } wc && tex.Width >= Width ? wc : (0f, Width); var at = Vector2.Max(tl, new Vector2(cl, 0)); var end = Vector2.Min(tl + new Vector2(tex.Width, tex.Height) * scale, new Vector2(cr, Height));
                int sx = (int)MathF.Round((at.X - tl.X) / scale.X), sy = (int)MathF.Round((at.Y - tl.Y) / scale.Y), sw = (int)MathF.Round((end.X - at.X) / scale.X), sh = (int)MathF.Round((end.Y - at.Y) / scale.Y);
                if (sw > 0 && sh > 0) sb.Draw(tex, origin + at, new Rectangle(sx, sy, Math.Min(sw, tex.Width - sx), Math.Min(sh, tex.Height - sy)), color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                continue;
            }
            sb.Draw(tex, origin + new Vector2(Width / 2f, Height / 2f) + pos, null, color, MathHelper.ToRadians(rot), center, new Vector2(Math.Abs(scale.X), Math.Abs(scale.Y)), flip, 0f);
        }
    }

    public void Dispose() { foreach (var p in _pics.Values) { p.Tex?.Dispose(); p.Tex = null; p.Px = null; } }
}
