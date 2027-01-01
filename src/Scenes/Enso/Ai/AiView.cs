using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>AIバトル演奏の画面: 上と下の陣地の床、2 人のキャラ、区間の札・時計・成績の板、区間とバトルの終わりの演出。場所・色・時間は、参考の動画から測ったもの。</summary>
public sealed class AiView : IDisposable
{
    public const string Dir = "08.ai";
    private readonly Dictionary<string, Texture2D?> _t = new(); private readonly GraphicsDevice _gd;
    private readonly RenderTarget2D _plateName, _overBattle, _overEnd; private readonly RenderTarget2D[] _no = new RenderTarget2D[5];
    private Texture2D? T(string rel)
    {
        if (_t.TryGetValue(rel, out var t)) return t;
        string p = Path.Combine(Env.Default, "graphics", Dir, rel + ".png");
        return _t[rel] = Skin.Exists(p) ? Gfx.LoadTexture(_gd, p) : null;
    }
    public Texture2D? Lane => T("enso/Lane"); public Texture2D? MiniBack => T("enso/MiniTaiko_Back"); public Texture2D? RollFan(int i) => T("enso/roll/Fan_" + i); public Texture2D? RollNumber(int i) => T("enso/roll/Number_" + i);

    /// <param name="foe">相手の名前。</param>
    public AiView(GameContext ctx, string foe)
    {
        _gd = ctx.Gd;
        foreach (var s in new[] { "enso/Lane", "enso/MiniTaiko_Back", "enso/AiDon_Plate", "enso/Score_Ai", "enso/Score_Player", "enso/Score_Label", "enso/Timer_Bar", "enso/Timer_Frame", "enso/floor/Back", "enso/floor/Back_Win", "enso/floor/Back_Lose", "enso/attack/Ai", "enso/attack/Player", "enso/effect/Star", "enso/effect/Rays", "enso/effect/Win_Ornament_Left", "enso/effect/Win_Ornament_Right", "enso/attack/Angry", "enso/attack/Angry_Light", "enso/attack/Landing",
            "enso/badge/Frame_5", "enso/badge/Frame_3", "enso/badge/Now", "enso/badge/White", "enso/badge/Win_Small", "enso/badge/Lose_Small", "enso/badge/Crown_Silver", "enso/badge/Crown_Gold", "enso/badge/Crown_Rainbow", "enso/badge/Win_Light", "enso/badge/Lose_Light",
            "ending/Lose_Disc", "ending/Lose_Text", "ending/Lose_Circuit", "ending/Lose_Ring", "ending/Win_Laurel", "ending/Win_Laurel_Gold", "ending/Win_Shouri", "ending/Win_Battle", "ending/Win_Glow", "ending/Win_Rays", "ending/Star", "ending/Triangle", "ending/Triangle_Purple", "ending/Triangle_White", "ending/Triangle_Rainbow", "ending/Full_Text", "ending/Full_Text_Light", "ending/Full_Disc", "ending/Donda_Text", "ending/Donda_Text_Light", "ending/Donda_Disc", "ending/Donda_Rays", "ending/Donda_Burst" }) T(s);       // はじめに全部読む (途中でカクッとならないように)
        for (int i = 0; i < 10; i++) { T("enso/Score_Number_" + i); RollNumber(i); }
        for (int i = 0; i < 5; i++) RollFan(i);
        T("enso/attack/Player_Trail"); T("enso/attack/Ai_Trail");
        for (int i = 0; i < 6; i++) { T("enso/badge/Win_Spin_" + i); T("enso/badge/Lose_Spin_" + i); }
        _plateName = Text(ctx, foe, PlayerNames.Fit(ctx, FontRole.Main, foe, 30, 250), 3.5f, Color.White, Color.Black);
        // 「バトル終了」の文字 (Lose_Text がないスキンで使う)
        var teal = new Color(70, 214, 206); _overBattle = Text(ctx, "バトル", 112, 10, teal, new Color(18, 104, 122)); _overEnd = Text(ctx, "終了", 210, 14, teal, new Color(18, 104, 122));
        for (int i = 0; i < 5; i++) _no[i] = Text(ctx, i + 1 + "区", 17, 0, Color.White, Color.Black);
        _up = new[] { MakeUpper(true), MakeUpper(false) }; _down = new[] { MakeLower(true), MakeLower(false) }; _upBare = new[] { Make(true, UpTop, UpH, NoLines, UpShape), Make(false, UpTop, UpH, NoLines, UpShape) }; _downBare = new[] { Make(true, DownTop, DownH, NoLines, DownShape), Make(false, DownTop, DownH, NoLines, DownShape) }; _gold = Gild(_up[0]); _emblem = Stamp(_up[0], T("enso/floor/Win_Emblem")) ?? Gild(_up[0]); _halo = MakeHalo();
    }
    public static RenderTarget2D Text(GameContext ctx, string text, float size, float edge, Color fill, Color edgeColor, FontRole role = FontRole.Main)
    {
        var font = ctx.Fonts.Get(role, size); var m = TextDraw.MeasureSpaced(font, text, role); int pad = (int)Math.Ceiling(edge) + 6;
        var rt = new RenderTarget2D(ctx.Gd, Math.Clamp((int)Math.Ceiling(m.X) + pad * 2, 1, 4096), (int)Math.Ceiling(m.Y) + pad * 2);
        ctx.Gd.SetRenderTarget(rt); ctx.Gd.Clear(Color.Transparent); Gfx.Begin(ctx.Sb);
        if (edge > 0) TextDraw.OutlinedSpaced(ctx.Sb, font, role, text, new Vector2(pad), fill, edgeColor, edge); else TextDraw.Spaced(ctx.Sb, font, role, text, new Vector2(pad), fill);
        ctx.Sb.End(); ctx.Gd.SetRenderTarget(null); return rt;
    }

    // ---- 床。19 列 (真ん中が 0)。色は、列の番号と、どちらの陣地かで決まる ----
    private static readonly int[] Red = { 0xFF004A, 0xFF0D45, 0xFF183F, 0xFE2637, 0xFF3332, 0xFF3F29, 0xFF4D24, 0xFF5A1E, 0xFF6618, 0xFE7311, 0xFF8726, 0xFE8C2B, 0xFE9331, 0xFF9B33, 0xFFA338, 0xFFA83D, 0xFFB041, 0xFEB745, 0xFFC444 };
    private static readonly int[] Blue = { 0x83FEF7, 0x53FEF5, 0x00F7F8, 0x00EBF9, 0x02DFFA, 0x00D3FB, 0x00C7FC, 0x00BCFC, 0x00B1FC, 0x00A4FB, 0x0098FF, 0x0090FE, 0x0B7DF2, 0x1269E9, 0x1C54DB, 0x243DD2, 0x2E29C5, 0x3514B6, 0x3F00AB };
    public const float GaugeScale = 0.8f, GaugeX = 384, GaugeY = 56.4f;        // 魂ゲージ: ふだんの 0.8 倍で、右下に寄せる
    private const int UpTop = 57, UpH = 219, DownTop = 804, DownH = 276;
    private static float Half(float y) => 32.8f + (y - 70) * 0.098f; private static float Pitch(float y) => 71.8f + (y - 70) * 0.157f; private static float Grow(float y) => 0.4f - (y - 70) * 0.0017f;       // 上の床: その高さでの、真ん中の列の半分の幅 / となりの列の幅 / 外の列ほど広がる分 (コマ送りの画像の線から)
    private static float X(float u, float half, float pitch, float grow) { float n = Math.Abs(u) - 0.5f; return 960 + (n <= 0 ? 2 * half * u : Math.Sign(u) * (half + n * pitch + n * n * grow)); }
    private static float UpX(float u, float y) => X(u, Half(y), Pitch(y), Grow(y)); private static float DownX(float u) => X(u, 53, 106, 0);
    private static readonly (int A, int B)[] UpLines = { (57, 58), (90, 93), (132, 135), (176, 179), (222, 227) }, DownLines = { (868, 873), (940, 944), (1010, 1015) };
    private static readonly (int A, int B)[] NoLines = Array.Empty<(int, int)>();
    private readonly Texture2D[] _up, _down, _upBare, _downBare;        // Bare = 横線なし (はじめに 1 列ずつ出てくるとき)
    private static (float, float, float, float) UpShape(float y) => (Half(y), Pitch(y), Grow(y), 2.7f + (y - 62) * 0.018f);
    private static (float, float, float, float) DownShape(float y) => (53, 106, 0, 5.75f);
    private Texture2D MakeUpper(bool red) => Make(red, UpTop, UpH, UpLines, UpShape);
    private Texture2D MakeLower(bool red) => Make(red, DownTop, DownH, DownLines, DownShape);
    private Texture2D Make(bool red, int top, int h, (int A, int B)[] lines, Func<float, (float Half, float Pitch, float Grow, float Line)> shape)
    {
        var px = new Color[1920 * h];
        for (int y = 0; y < h; y++)
        {
            var (half, pitch, grow, line) = shape(y + top); bool across = Array.Exists(lines, l => y + top >= l.A && y + top <= l.B);
            for (int x = 0; x < 1920; x++)
            {
                float d = x + 0.5f - 960, a = Math.Abs(d), n = a <= half ? 0 : grow == 0 ? (a - half) / pitch : (MathF.Sqrt(pitch * pitch + 4 * grow * (a - half)) - pitch) / (2 * grow); int k = a <= half ? 0 : 1 + (int)n; if (d < 0) k = -k;
                if (Math.Abs(k) > AiBattle.Limit) continue;        // 床の外は、透明
                float near = a <= half ? half - a : Math.Min(n - (int)n, 1 - n + (int)n) * (pitch + 2 * grow * n); int c = (red ? Red : Blue)[k + 9];
                float ink = across ? 0 : Math.Clamp(near - line + 0.5f, 0, 1); px[y * 1920 + x] = new Color((int)(((c >> 16) & 255) * ink), (int)(((c >> 8) & 255) * ink), (int)((c & 255) * ink), 255);
            }
        }
        var t = new Texture2D(_gd, 1920, h); t.SetData(px); return t;
    }

    // バトルに勝ったあとの、上の床: 葉っぱに囲まれた印が、線の下に光る (動画から)。線は、印の白いところほど、うすく見える。絵のないスキンは null
    private readonly Texture2D _emblem;
    private Texture2D? Stamp(Texture2D from, Texture2D? mark)
    {
        if (mark == null || mark.Width != from.Width || mark.Height != from.Height) return null;
        var px = new Color[from.Width * from.Height]; from.GetData(px); var m = new Color[px.Length]; mark.GetData(m); var bright = new Color[px.Length]; _gold.GetData(bright); for (int i = 0; i < px.Length; i++) px[i] = Color.Lerp(px[i], bright[i], 0.4f);        // 床ぜんたいも、少し明るい
        for (int i = 0; i < px.Length; i++)
        {
            if (px[i].A == 0 || m[i].A == 0) continue;
            float ink = Math.Max(px[i].R, Math.Max(px[i].G, px[i].B)) / 255f, k = ink + (1 - ink) * (0.1f + 0.64f * m[i].B / 255f), rest = 1 - m[i].A / 255f;
            px[i] = new Color((int)Math.Min(255, m[i].R * k + px[i].R * rest), (int)Math.Min(255, m[i].G * k + px[i].G * rest), (int)Math.Min(255, m[i].B * k + px[i].B * rest), 255);
        }
        var t = new Texture2D(_gd, from.Width, from.Height); t.SetData(px); return t;
    }
    // 区間に勝ったときの、上の床 (うすく重ねる): 真ん中ほど、白っぽい金色に光る (線はそのまま)。色は動画を見て合わせたもの
    private readonly Texture2D _gold, _halo;
    private Texture2D Gild(Texture2D from)
    {
        var px = new Color[from.Width * from.Height]; from.GetData(px);
        for (int i = 0; i < px.Length; i++)
        {
            if (px[i].A == 0) continue;
            float dx = (i % from.Width - 960) / 1000f, dy = (i / from.Width - 110) / 420f, k = Math.Clamp(1.25f - MathF.Sqrt(dx * dx + dy * dy) * 1.25f, 0, 1), ink = Math.Max(px[i].R, Math.Max(px[i].G, px[i].B)) / 255f;
            px[i] = Color.Lerp(px[i], new Color((int)(255 * ink), (int)(246 * ink), (int)(150 * ink), 255), k);
        }
        var t = new Texture2D(_gd, from.Width, from.Height); t.SetData(px); return t;
    }
    // 境目の光のふち: 外から順に、黄色が濃くなって、白になる (コマ送りの画像から、色を測ったもの)
    private static readonly float[] HaloYellow = { 0.08f, 0.36f, 0.56f, 0.8f, 0.95f, 1 }, HaloWhite = { 0, 0, 0.13f, 0.5f, 0.9f, 1 };
    private Texture2D MakeHalo() { var px = new Color[48]; for (int i = 0; i < 48; i++) { float y = Curve(HaloYellow, i / 47f); px[i] = new Color(y, y, Curve(HaloWhite, i / 47f), y); } var t = new Texture2D(_gd, 48, 1); t.SetData(px); return t; }


    // 境目の列は、40 コマ (0.67 秒) ごとに、光って消える。区間の札は、39 コマごと。どちらも曲の速さとは関係ない (動画から測った)
    private static readonly float[] Glow = { 0, 0.56f, 0.945f, 0.957f, 0.945f, 0.967f, 0.85f, 0.64f, 0.39f, 0.18f, 0 };
    private static readonly double[] DevIntro = (Environment.GetEnvironmentVariable("MT_AIINTRO") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(double.Parse).ToArray(); private double _devAt = -1;        // 開発用: はじめの動きを、このコマで止める (0.5 秒ごとに次へ)
    private double _from = double.NaN; private double Frame(double now) => (now - _from) * 60 + 1;        // 床が出はじめてからのコマ
    private float Pulse(double now) { double f = Frame(now); return f < 60 ? 1 : Curve(Glow, (float)((f - 40) % 40 / 40)); }
    private float BadgePulse(double now) { double p = (Frame(now) + 21) / 39; return 0.9f * (float)(1 - Math.Abs(2 * (p - Math.Floor(p)) - 1)); }

    private static readonly double[] DevEnd = (Environment.GetEnvironmentVariable("MT_AIEND") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(double.Parse).ToArray();       // 開発用: 区間の終わりの動きを、このコマで止める (0.5 秒ごとに次へ)
    private static double Since(AiBattle b, double now) { double s = now - b.EndedAt; return s >= 0 && s < DevEnd.Length * 0.5 && !b.Over ? DevEnd[(int)(s / 0.5)] / 60 + 0.001 : s; }
    private static readonly double[] DevOver = (Environment.GetEnvironmentVariable("MT_AIOVER") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(double.Parse).ToArray();       // 開発用: バトルの終わりを、0.5 秒ごとに、この秒で止めて見る
    public static double OverTime(double s) => s >= 0 && s < DevOver.Length * 0.5 ? DevOver[(int)(s / 0.5)] : s;
    private float _endPos; private double _endSeen = -99;        // 区間が終わったときの、境目の場所
    private float _pos; private double _posAt = -1;        // いま描いている、境目の場所
    private void Move(AiBattle b, double now, double end)
    {
        double dt = _posAt < 0 ? 0 : Math.Clamp(now - _posAt, 0, 0.1); _posAt = now; double s = Since(b, now); if (b.EndedAt != _endSeen) { _endSeen = b.EndedAt; _endPos = _pos; }
        if (end >= 0 && b.Result.Won) { _pos = (float)Math.Min(10.5, -10.5 + 21 * end / 0.57); return; }        // バトルに勝った: いちど全部が青になって、左から赤で塗りかわる
        if (end >= 0) { _pos = Math.Max(-10.5f, 8 - (int)(end * 60) / 2); return; }        // 負けた: いちど全部が赤になって、2 コマに 1 列ずつ、右から青で塗りかわる (動画から)
        if (b.Last >= 0 && (s < AiBattle.SectionSec || b.Over)) { int f = (int)(s * 60); float to = f >= 38 ? 10.5f : -9 + f / 2; _pos = b.Win[b.Last] == true ? to : -to; return; }       // 区間の終わり: いちど全部が相手の色になって、2 コマに 1 列ずつ、勝ったほうの色で塗りかわる (コマ送りの画像から)
        _pos += (Math.Clamp(b.Diff, -AiBattle.Limit, AiBattle.Limit) - _pos) * (float)(1 - Math.Exp(-dt / 0.07));       // 押されて動く速さは仮
    }

    /// <summary>レーンより後ろのもの: 背景・床・キャラ。</summary>
    /// <param name="intro">幕が開いてからの秒。床は、外側から 1 列ずつ出て、横線が流れて、境目が光って、そのあと 2 人が上から降りてくる。</param>
    /// <param name="end">バトルの終わりの演出が始まってからの秒 (まだなら -1)。</param>
    public void DrawBack(SpriteBatch sb, AiBattle b, EnsoChara me, EnsoChara ai, double now, double intro, double end)
    {
        if (DevIntro.Length > 0) { if (_devAt < 0) _devAt = now; intro = (DevIntro[Math.Min((int)((now - _devAt) / 0.5), DevIntro.Length - 1)] - 1) / 60; _from = now - intro; }
        if (double.IsNaN(_from)) _from = now - (intro >= 9 ? 0 : intro);
        Move(b, now, end); bool won = end >= 0 && b.Result.Won; double s = Since(b, now); bool ended = b.Last >= 0 && (s < AiBattle.SectionSec || b.Over), win = ended && (won || b.Win[b.Last] == true);
        sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.Black);
        if (T("enso/floor/Back") is { } back) { sb.Draw(back, Vector2.Zero, Color.White); sb.Draw(back, new Vector2(0, DownTop), null, Color.White, 0, Vector2.Zero, 1, SpriteEffects.FlipVertically, 0); }
        // 画像の 50 コマ目 (0.82 秒) までは、背景は変わらない。後光と同じころに変える
        if (ended && T(win ? "enso/floor/Back_Win" : "enso/floor/Back_Lose") is { } lit) sb.Draw(lit, Vector2.Zero, Color.White * (float)(Math.Clamp((s - 0.83) / 0.2, 0, 1) * (won ? Math.Clamp((2.95 - end) / 0.15, 0, 1) : 1)));

        // 床。はじめの動き (コマ送りの画像から): 3 コマに 1 列ずつ外から出る → 23 コマ目から横線が流れこむ → 28 コマ目に、真ん中の列が光る
        double f = intro * 60 + 1; bool full = f >= OpenAt; float lu = _pos - 0.5f, ru = _pos + 0.5f, cut = 9.5f - (f < 1 ? 0 : Math.Min(9, (int)((f - 1) / 3) + 1)), bare = full ? -1 : 8.5f - 1.68f * (float)(f - LineAt);
        for (int i = 0; i < UpH; i++) { int y = UpTop + i; Row(_up, _upBare, i, y, 1, u => UpX(u, y)); }
        Row(_down, _downBare, 0, DownTop, DownH, DownX);
        if (won && end > 0.5) { float k = (float)Math.Clamp((end - 0.5) / 0.2, 0, 1); sb.Draw(_emblem, new Vector2(0, UpTop), Color.White * k); Light(77, 28, 0.9f * k, AiBattle.Limit); }        // 右はしの列も、光ったまま (上の床だけ)
        if (ended && !won && win && s > 0.65) sb.Draw(_gold, new Vector2(0, UpTop), Color.White * (0.38f * (float)Math.Clamp((s - 0.65) / 0.1, 0, 1)));       // 塗りおわると、上の床が少し明るくなる
        if (full && Math.Abs(_pos) < 10)
        {
            if (f < WideAt) Light(70 + 10 * (float)(f - OpenAt), 28 + 2.4f * (float)(f - OpenAt), 0.508f + 0.0547f * (float)(f - OpenAt));        // 光が、3 列ぶんまで広がる
            else
            {
                Action? side = null; if (f < WideAt + 20) { float w = 160 + 2 * (float)(f - WideAt); side = () => Light(w, w - 110, 1 - (float)(f - WideAt) / 20); }        // 両どなりの光は、20 コマで消える (真ん中の光より前)
                float a = Pulse(now); Light(f < 60 ? 69 : 62 + 17 * a, 28, a); side?.Invoke();
            }
        }
        void Row(Texture2D[] t, Texture2D[] plain, int src, int y, int h, Func<float, float> x)
        {
            if (full) { Part(t[0], 0, x(ru)); Part(t[1], x(ru), 1920); return; }        // 境目の列は赤い床。その上に光を重ねる
            Part(t[0], 0, Math.Min(x(-bare), x(-cut))); Part(plain[0], x(-bare), x(-cut)); Part(plain[1], x(cut), x(bare)); Part(t[1], Math.Max(x(bare), x(cut)), 1920);
            void Part(Texture2D tex, float from, float to) { int l = (int)Math.Clamp(Math.Round(from), 0, 1920), r = (int)Math.Clamp(Math.Round(to), 0, 1920); if (r > l) sb.Draw(tex, new Vector2(l, y), new Rectangle(l, src, r - l, h), Color.White); }
        }
        // 境目の光。half = 真ん中からの幅 (下の床での px)、halo = そのうち、黄色いふちの幅。上の床は、奥ほど細い
        void Light(float half, float halo, float a, float? at = null)
        {
            var c = Color.White * a; const int over = 10; float lu = (at ?? _pos) - 0.5f, ru = (at ?? _pos) + 0.5f;
            if (at == null) Strip(DownTop, DownH, DownX(lu), DownX(ru), 1, 47);
            for (int i = -over; i < UpH; i++) { float y = Math.Max(UpTop, UpTop + i); Strip(UpTop + i, 1, UpX(lu, y), UpX(ru, y), Pitch(y) / 106, i < 0 ? (i + over) * 47 / over : 47); }
            void Strip(int y, int h, float l, float r, float k, int row)
            {
                float outer = l - (half - 53) * k, inner = outer + halo * k, inner2 = r + (half - 53 - halo) * k, soft = halo * k; var v = c * Curve(HaloYellow, row / 47f);
                sb.Draw(_halo, new Vector2(outer, y), null, v, 0, Vector2.Zero, new Vector2(soft / 48, h), SpriteEffects.None, 0); sb.Draw(_halo, new Vector2(inner2, y), null, v, 0, Vector2.Zero, new Vector2(soft / 48, h), SpriteEffects.FlipHorizontally, 0);
                sb.Draw(_halo, new Vector2(inner, y), new Rectangle(row, 0, 1, 1), c, 0, Vector2.Zero, new Vector2(inner2 - inner, h), SpriteEffects.None, 0);
            }
        }
        if (won && end > 0.35 && end < 2.95 && b.Last >= 0 && b.Win[b.Last] == true) Ornaments(sb, s * 60, (float)Math.Min(1, (2.95 - end) / 0.3));        // 左右の飾りは、「バトル勝利」のあとまで残る (動画から)
        if (f < DropFrom || end > (won ? 0.35 : 0.1)) return;
        DrawCharas(sb, b, me, ai, now, s, ended, win, intro);
    }
    private static Color Rgb(int c) => new((c >> 16) & 255, (c >> 8) & 255, c & 255);

    private const float CharaScale = 0.44f, Feet = 226, MeDx = -111, AiDx = 110, WinnerX = 960;
    // はじめの動き (1 秒 60 コマで数えて): 横線が流れはじめる / 真ん中が光る / 光がいちばん広い / 2 人が降りはじめる / 着地して火花
    private const int LineAt = 23, OpenAt = 28, WideAt = 37, DropFrom = 32, LandAt = 42; private const double FireAt = 1.03;        // FireAt = 炎が出る (秒)
    private static readonly float[] DropX = { 285, 250, 214, 177, 140, 116, 87, 60, 39, 19, 0 }, DropY = { 222, 206, 190, 172, 151, 131, 107, 84, 57, 31, 0 };        // 着地する場所からのずれ (1 コマごと。ななめ上の外から来る)
    private const double BackTo = 19, HitAt = 24;        // 区間の終わり: ここまで下がる / ぶつかる (コマ)
    private static readonly float[] HomeX = { 0, 0.03f, 0.1f, 0.18f, 0.28f, 0.41f, 0.61f, 0.82f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 }, HomeY = { 0, 8, 22, 28, 48, 48, 50, 38, 24, 18, 11, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0, 0 };        // 真ん中へもどるときの、進みぐあいと高さ (1 コマごと)
    // 左右の飾り: 下から上がってきて、そのあとは、ゆっくり外へ広がる。fr = 区間が終わってからのコマ
    private void Ornaments(SpriteBatch sb, double fr, float a)
    {
        float rise = Curve(OrnamentY, (float)(fr / 10)), drift = Math.Min(20, 0.5f * (float)Math.Max(0, fr - 10)), turn = 0.014f * (float)Math.Min(fr, 60);
        for (int i = -1; i <= 1; i += 2) { float x = i < 0 ? 695 : 1423; Mid(sb, T("ending/Triangle_Purple"), x, 161, 2.45f, 0.9f * a, -i * turn); Mid(sb, T("ending/Triangle_White"), x, 165, 1.24f, a, -i * turn); }       // 白い三角 (回る速さは仮)
        Mid(sb, T("enso/effect/Win_Ornament_Left"), 308 - drift, 157 + rise, 1, a, 0, SpriteEffects.FlipHorizontally); Mid(sb, T("enso/effect/Win_Ornament_Right"), 1565 + drift, 157 + rise, 1, a, 0, SpriteEffects.FlipHorizontally);
    }
    private static readonly float[] FireWide = { 0.35f, 0.52f, 0.71f, 0.88f }, OrnamentY = { 300, 260, 205, 165, 125, 105, 72, 50, 29, 2, 0 }, BadgeSize = { 2.69f, 2.33f, 2.08f, 1.8f, 1.46f, 1.25f, 1 };
    private static readonly float[] SparkSize = { 0.7f, 0.815f, 0.925f, 0.97f, 1.03f, 1.145f, 1.17f, 1.2f, 1.22f, 1.24f }, SparkAlpha = { 1, 1, 1, 1, 1, 1, 0.65f, 0.4f, 0.22f, 0.08f };
   
    private void DrawCharas(SpriteBatch sb, AiBattle b, EnsoChara me, EnsoChara ai, double now, double s, bool ended, bool win, double intro)
    {
        float line = UpX(Math.Clamp(_pos, -9.4f, 9.4f), 200);
        if (!ended)
        {
            float wave = 1 + 0.035f * MathF.Sin((float)now * 47); var c = Color.White * 0.95f; bool fight = intro >= FireAt; double f = intro * 60 + 1; float dropped = (float)((f - DropFrom) / (LandAt - DropFrom)), dx = Curve(DropX, dropped), dy = Curve(DropY, dropped);
            var red = fight ? T("enso/attack/Player") : null; var blue = fight ? T("enso/attack/Ai") : null;
            Fire(c); me.DrawAt(sb, now, new Vector2(line + MeDx - dx, Feet - dy), CharaScale, false); ai.DrawAt(sb, now, new Vector2(line + AiDx + dx, Feet - dy), CharaScale, true);
            if (f >= LandAt && f < LandAt + SparkSize.Length && T("enso/attack/Landing") is { } land)
            {
                float big = SparkSize[(int)f - LandAt], v = SparkAlpha[(int)f - LandAt];
                Mid(sb, land, line - 132, 204, big, v, 0, SpriteEffects.FlipHorizontally); Mid(sb, land, line + 133, 204, big, v);
            }
            if (red != null || blue != null) { sb.End(); Gfx.Begin(sb, additive: true); Fire(Color.White * 0.8f); sb.End(); Gfx.Begin(sb); }
            if (b.Angry)        // 怒りのマーク: 赤と、光った絵が、0.31 秒ごとに入れかわる
            {
                float p = (float)(now % 0.31 / 0.31), glow = p < 0.55f ? 0 : p < 0.62f ? (p - 0.55f) / 0.07f : p < 0.85f ? 1 : (1 - p) / 0.15f;
                Mid(sb, T("enso/attack/Angry"), line + AiDx + 100, 75, 1, 1 - glow); Mid(sb, T("enso/attack/Angry_Light"), line + AiDx + 100, 75, 1, glow);
            }
            void Fire(Color col)
            {
                if (red != null) sb.Draw(red, new Vector2(line + 6, 146), null, col, 0, new Vector2(red.Width - 10, red.Height / 2f), new Vector2(0.86f, 0.86f * wave), SpriteEffects.None, 0);
                if (blue != null) sb.Draw(blue, new Vector2(line - 6, 146), null, col, 0, new Vector2(10, blue.Height / 2f), new Vector2(0.86f, 0.86f * (2 - wave)), SpriteEffects.FlipHorizontally, 0);
            }
            return;
        }
        // 区間が終わった (コマ送りの画像から。1 秒 60 コマ): 勝ったほうが、だんだん速く下がって、20 コマ目に炎をまとって走ってくる → 24 コマ目にぶつかる → 相手は飛んでいき、勝ったほうは、跳ねて真ん中にもどる
        double fr = s * 60; int dir = win ? 1 : -1; float edge = UpX(Math.Clamp(_endPos, -9.4f, 9.4f), 200), from = edge + (win ? MeDx : AiDx), foe = edge + (win ? AiDx : MeDx), stop = foe - dir * 160, show = (float)Math.Clamp((s - 0.88) / 0.15, 0, 1);
        var hero = win ? me : ai; var loser = win ? ai : me; string kind = win ? "Player" : "Ai"; var side = win ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
        if (show > 0 && T("enso/effect/Rays") is { } rays) { sb.End(); Gfx.Begin(sb, additive: true); Mid(sb, rays, WinnerX, 146, 1.05f, 0.85f * show, (float)(now * 0.35)); sb.End(); Gfx.Begin(sb); }
        // 相手: ぶつかるまでは、その場にいる。そのあと、少し浮いて、外へ
        float away = (float)Math.Max(0, fr - HitAt - 1), up = 43 * Math.Max(0, 1 - (away - 8.5f) * (away - 8.5f) / 72.25f); var foeAt = new Vector2(foe + dir * 57 * away, Feet - (away > 17 ? 0 : up));
        void Foe() { if (away <= 0) loser.DrawAt(sb, now, foeAt, CharaScale, win); else loser.DrawPose(sb, now, foeAt, CharaScale, win, "Balloon/failure", 0); }
        if (foeAt.X is > -200 and < 2120) Foe();
        if (fr < BackTo) hero.DrawAt(sb, now, new Vector2(from - dir * 12.6f * (float)(fr * fr), Feet), CharaScale, !win);
        else
        {
            float x = stop - dir * 220 * (float)Math.Max(0, HitAt - fr), lift = 6; double jump = fr - 28;
            if (jump > 0) { float k = (float)(jump / 21); x = MathHelper.Lerp(stop, WinnerX, Curve(HomeX, k)); lift += Curve(HomeY, k); }
            var at = new Vector2(x, Feet - lift); float wide = Curve(FireWide, (float)((fr - 21) / 3)), burn = fr < 21 ? 0 : (float)Math.Clamp((27 - fr) / 2.5, 0, 1);
            void Body() { if (jump is > 0 and < 21) hero.DrawPose(sb, now, at, CharaScale, !win, "10combo", 14 + jump * 1.4); else hero.DrawAt(sb, now, at, CharaScale, !win); }
            void Fire(float a) { if (T("enso/attack/" + kind) is { } fire) sb.Draw(fire, new Vector2(x + dir * 62, 146), null, Color.White * a, 0, new Vector2(win ? fire.Width - 10 : 10, fire.Height / 2f), new Vector2(wide, 0.86f), side, 0); }
            if (burn > 0) Fire(burn);
            Body();
            if (burn > 0)
            {
                sb.End(); Gfx.Begin(sb, additive: true); Fire(0.8f * burn); if (fr < 26) Body(); if (fr is >= 25 and < 27) Foe();        // ぶつかった相手も、白く光る
                if (fr >= 22.5 && T($"enso/attack/{kind}_Trail") is { } trail) sb.Draw(trail, new Vector2(x + dir * 40, 140), null, Color.White * burn, 0, new Vector2(win ? trail.Width : 0, trail.Height / 2f), 0.85f, side, 0);
                if (fr >= HitAt) Mid(sb, T("ending/Win_Glow"), stop + dir * 85, 120, 0.32f + 0.05f * (float)(fr - HitAt), burn);       // ぶつかった光 (絵は仮)
                sb.End(); Gfx.Begin(sb);
            }
        }
        if (win) Ornaments(sb, fr, 1);
        if (show > 0 && T("enso/effect/Star") is { } star)
            for (int i = 0; i < 9; i++)
            {
                double p = now * 1.1 + i * 0.37; int n = (int)p * 7 + i * 13; float u = (float)(p % 1);       // キラキラは、くじの代わりに、番号から場所を決める (仮)
                Mid(sb, star, WinnerX + (n * 97 % 620) - 310, 22 + n * 53 % 200, 0.55f * MathF.Sin(u * MathF.PI), show);
            }
    }

    // ---- レーンの前: 成績の板・区間の札・時計 ----
    private static readonly Vector2 BoardPos = new(9, 86), AiBoardPos = new(9, 631), FramePos = new(224, 132), TimerPos = new(300, 263), PlatePos = new(-12, 547), BadgePos = new(594, 149);
    private static readonly Color Green = new(0, 255, 0), Yellow = new(255, 240, 0);
    public void DrawFront(SpriteBatch sb, AiBattle b, double t, double now)
    {
        double s = Since(b, now);
        Board(sb, "enso/Score_Player", BoardPos, b.Now[0]); Board(sb, "enso/Score_Ai", AiBoardPos, b.Now[1]);
        if (T("enso/AiDon_Plate") is { } pl) { sb.Draw(pl, PlatePos, Color.White); Mid(sb, _plateName, PlatePos.X + 170, PlatePos.Y + 47, 1); }
        // 時計: 区間の進みぐあい。3 分の 2 を過ぎると、黄色で点滅する (動画から)
        float p = b.Over ? 1 : b.Progress(t); int k = Math.Min(b.Index, b.Sections - 1);
        sb.Draw(Gfx.Pixel, new Rectangle((int)TimerPos.X + 6, (int)TimerPos.Y + 25, 184, 23), new Color(90, 90, 90));
        if (p > 0) sb.Draw(Gfx.Pixel, new Rectangle((int)TimerPos.X + 6, (int)TimerPos.Y + 25, (int)(184 * p), 23), p < 2 / 3f ? Green : Yellow * Blink(now));
        if (T("enso/Timer_Frame") is { } tf) sb.Draw(tf, TimerPos, Color.White);
        Mid(sb, _no[k], TimerPos.X + 19, TimerPos.Y + 12, 0.95f); if (k + 1 < b.Sections) Mid(sb, _no[k + 1], TimerPos.X + 177.5f, TimerPos.Y + 12, 0.95f);
        // 札
        if (T(b.Sections == 5 ? "enso/badge/Frame_5" : "enso/badge/Frame_3") is { } fr) sb.Draw(fr, FramePos, Color.White);
        for (int i = 0; i < b.Sections; i++)
        {
            var at = FramePos + new Vector2(MathF.Round(51.3f + 46.4f * (i + (5 - b.Sections))), i % 2 == 0 ? 45 : 67);        // 枠の、ひし形の真ん中
            if (i == b.Index) { Mid(sb, T("enso/badge/Now"), at.X, at.Y, 1); Mid(sb, T("enso/badge/White"), at.X, at.Y, 1, BadgePulse(now)); }
            else if (i < b.Index && (i < b.Last || s >= 1.7)) Mid(sb, T(b.Win[i] == true ? "enso/badge/Win_Small" : "enso/badge/Lose_Small"), at.X, at.Y, i == b.Last && s < 1.85 ? 1 + (float)(1.85 - s) * 3 : 1);
        }
        if (b.Last < 0 || s >= AiBattle.CrownSec || s < 0) return;
        // 大きい札: 出て、1 回まわって、光って、消えて、王冠にかわる
        string side = b.Win[b.Last] == true ? "Win" : "Lose";
        if (s < 1.75)
        {
            int spin = s is >= 1.0 and < 1.3 ? (int)((s - 1.0) / 0.05) % 6 : 0; float big = Curve(BadgeSize, (float)(s / 0.1)), a = (float)Math.Clamp((1.75 - s) / 0.15, 0, 1);
            Mid(sb, T($"enso/badge/{side}_Spin_{spin}"), BadgePos.X, BadgePos.Y, big, a);
            if (s is >= 1.28 and < 1.5) Mid(sb, T($"enso/badge/{side}_Light"), BadgePos.X, BadgePos.Y, 1 + (float)(s - 1.28) * 0.8f, 1 - (float)Math.Max(0, (s - 1.36) / 0.14));
        }
        else if (b.Crown[b.Last] >= 0)
        {
            float a = (float)Math.Clamp(Math.Min((s - 1.75) / 0.12, (AiBattle.CrownSec - s) / 0.15), 0, 1);
            Mid(sb, T(new[] { "enso/badge/Crown_Silver", "enso/badge/Crown_Gold", "enso/badge/Crown_Rainbow" }[b.Crown[b.Last]]), BadgePos.X, BadgePos.Y, 1 + 0.4f * (1 - (float)Math.Clamp((s - 1.75) / 0.12, 0, 1)), a);
        }
    }
    private static float Blink(double now) { float u = (float)(now * 3 % 1); return u < 0.2f ? 0 : 0.35f + 0.65f * (1 - Math.Abs((u - 0.2f) / 0.4f - 1)); }
    private void Board(SpriteBatch sb, string name, Vector2 at, AiBattle.Tally n)
    {
        if (T(name) is { } b) sb.Draw(b, at, Color.White); if (T("enso/Score_Label") is { } l) sb.Draw(l, at + new Vector2(31, 24), Color.White);
        int[] v = { n.Good, n.Ok, n.Bad, n.Rolls };
        for (int r = 0; r < 4; r++) { string s = v[r].ToString(); for (int i = 0; i < s.Length; i++) Mid(sb, T("enso/Score_Number_" + s[i]), at.X + 168 - (s.Length - 1 - i) * 15.5f, at.Y + 37.5f + 25.6f * r, 1); }
    }
    private static void Mid(SpriteBatch sb, Texture2D? t, float x, float y, float scale, float alpha = 1, float turn = 0, SpriteEffects fx = SpriteEffects.None)
    { if (t != null && alpha > 0 && scale > 0) sb.Draw(t, new Vector2(x, y), null, Color.White * Math.Min(1, alpha), turn, new Vector2(t.Width / 2f, t.Height / 2f), scale, fx, 0); }

    // ---- バトルの終わり。s = 始まってからの秒 ----
    private readonly LoseEnding _lose = new();
    /// <summary>負けたときに、画面を暗くする (曲名の板より前に描く)。</summary>
    public void DrawLoseDim(SpriteBatch sb, double s) => _lose.DrawDim(sb, s);
    public void DrawEnding(SpriteBatch sb, bool won, double s, double now)
    {
        if (s < 0) return;
        if (!won)
        {
            _lose.Draw(sb, s, T("ending/Lose_Circuit"), T("ending/Lose_Ring"), T("ending/Lose_Disc"), (k, a) =>
            {
                if (T("ending/Lose_Text") is { } t) { Mid(sb, t, 960, 544, k, a); return; }
                Mid(sb, _overBattle, 960, 544 - 158 * k, 1.2f * k, a); Mid(sb, _overEnd, 960, 544 + 48 * k, 1.3f * k, a);       // 絵がないスキンでは、文字で描く
            });
            return;
        }
        if (s >= AiBattle.WinSec) return;
        const float vis = 1; float inn = (float)Math.Clamp(s / 0.28, 0, 1), size = s < 0.32 ? Curve(LaurelSize, (float)(s / 0.32)) : 1;        // 月桂樹は、画面からはみ出す大きさから縮んで、最後はぱっと消える
        if (s > 0.6) { sb.End(); Gfx.Begin(sb, additive: true); Mid(sb, T("ending/Win_Rays"), 960, 540, 1.1f, 0.7f * vis, (float)(s * 0.3)); Mid(sb, T("ending/Win_Glow"), 960, 540, 1.5f + 0.4f * (float)Math.Clamp((s - 0.6) / 0.3, 0, 1), vis * (float)Math.Clamp(1.4 - s, 0, 1)); sb.End(); Gfx.Begin(sb); }
        Mid(sb, T("ending/Win_Laurel"), 960, 540, size, inn * vis);
        float shine = s is > 0.62 and < 1 ? MathF.Sin((float)((s - 0.62) / 0.38) * MathF.PI) : s is > 1.45 and < 2.25 ? MathF.Sin((float)((s - 1.45) / 0.8) * MathF.PI) : 0;
        if (shine > 0) { sb.End(); Gfx.Begin(sb, additive: true); Mid(sb, T("ending/Win_Laurel_Gold"), 960, 540, 1, 0.75f * shine); sb.End(); Gfx.Begin(sb); }      // 金色に光る
        Mid(sb, T("ending/Win_Battle"), 960, 397, 1, vis * (float)Math.Clamp((s - 0.24) / 0.05, 0, 1));
        float d = (float)Math.Clamp((s - 0.42) / 0.23, 0, 1); Mid(sb, T("ending/Win_Shouri"), 960, 645, 2 - d, d * vis);
        if (s > 0.6 && T("ending/Triangle") is { } tri)
            for (int i = 0; i < 26; i++) { float a = i * 2.399f, far = 330 + (i * 71 % 190) + (float)(s - 0.6) * (170 + i * 37 % 160); Mid(sb, tri, 960 + MathF.Cos(a) * far * 1.35f, 540 + MathF.Sin(a) * far, 0.12f + i % 5 * 0.07f, vis * (float)Math.Clamp(2.2 - s, 0, 1), a * 3 + (float)s * 2); }      // 飛び散る三角 (仮)
    }

    // ---- フルコンボ・ドンダフルコンボ。s = 始まってからの秒。大きい文字が縮んで出て、円が開いて、光って、三角が飛び散る ----
    private static readonly float[] TextSize = { 2.6f, 2.1f, 1.7f, 1.35f, 1.05f, 0.9f, 0.98f, 1.1f, 1.1f, 1.06f, 1 };        // 0.07 秒ごと (動画から)
    public void DrawCombo(SpriteBatch sb, bool all, double s, double now)
    {
        if (s < 0.04) return;
        string n = all ? "ending/Donda" : "ending/Full"; float a = (float)Math.Clamp((s - 0.04) / 0.26, 0, 1), size = Curve(TextSize, (float)(s / 0.7));
        float disc = (float)Math.Clamp((s - 0.34) / 0.2, 0, 1), lit = (float)(Math.Clamp((s - 0.6) / 0.06, 0, 1) * Math.Clamp((1.0 - s) / 0.2, 0, 1)), rays = (float)(Math.Clamp((s - 0.62) / 0.08, 0, 1) * Math.Clamp((1.9 - s) / 0.7, 0, 1));
        disc = 1 - (1 - disc) * (1 - disc); Mid(sb, T(n + "_Disc"), 960, 540, (all ? 1 : 0.9f) * disc, (float)Math.Clamp((1.15 - s) / 0.3, 0, 1), all ? (float)(s * 0.4) : 0);
        if (rays > 0)
        {
            sb.End(); Gfx.Begin(sb, additive: true);
            Mid(sb, T(all ? "ending/Donda_Rays" : "ending/Win_Rays"), 960, 540, 1.1f, rays, (float)(s * 0.3)); Mid(sb, T(all ? "ending/Donda_Burst" : "ending/Win_Glow"), 960, 540, 0.9f + 0.3f * (float)s, rays * 0.8f, (float)(-s * 0.2)); Mid(sb, T("ending/Win_Glow"), 960, 540, 1.2f, lit);
            sb.End(); Gfx.Begin(sb);
        }
        if (s > 0.68)       // 飛び散る三角: 広がりながら、だんだん遅くなって、下へ落ちる (数と散り方は仮)
            for (int i = 0; i < 60; i++)
            {
                float u = (float)(s - 0.68), life = 1.1f + i * 37 % 100 / 100f; if (u > life) continue;
                float turn = i * 2.399f, far = 230 + (380 + i * 61 % 420) * (1 - MathF.Exp(-u * 2.2f)); string kind = all && i % 4 == 0 ? "ending/Triangle_Rainbow" : (i % 3) switch { 0 => "ending/Triangle", 1 => "ending/Triangle_White", _ => "ending/Triangle_Purple" };
                Mid(sb, T(kind), 960 + MathF.Cos(turn) * far * 1.2f, 540 + MathF.Sin(turn) * far * 0.8f + 90 * u * u, (0.28f + i % 5 * 0.12f) * (1 - 0.6f * u / life), Math.Clamp((life - u) * 4, 0, 1), turn * 3 + u * 2.5f);
            }
        Mid(sb, T(n + "_Text"), 960, 540, size, a); Mid(sb, T(n + "_Text_Light"), 960, 540, size, lit);
        if (T("ending/Star") is { } star)       // 文字の上のキラキラ (場所は仮)
            for (int i = 0; i < 5; i++) { double p = now * 1.3 + i * 0.41; int k = (int)p * 5 + i * 11; Mid(sb, star, 480 + k * 131 % 960, 420 + k * 71 % 230, 0.75f * MathF.Sin((float)(p % 1) * MathF.PI), 1); }
    }

    private static readonly float[] LaurelSize = { 3.9f, 3.3f, 2.6f, 2.1f, 1.7f, 1.42f, 1.2f, 1.05f, 1 };
    private static float Curve(float[] c, float u) { float x = Math.Clamp(u, 0, 1) * (c.Length - 1); int i = Math.Min((int)x, c.Length - 2); return MathHelper.Lerp(c[i], c[i + 1], x - i); }

    public void Dispose()
    {
        foreach (var t in _t.Values) t?.Dispose(); foreach (var t in _up) t.Dispose(); foreach (var t in _down) t.Dispose(); foreach (var t in _no) t.Dispose();
        _lose.Dispose(); _plateName.Dispose(); _gold.Dispose(); _emblem.Dispose(); _halo.Dispose(); foreach (var t in _upBare) t.Dispose(); foreach (var t in _downBare) t.Dispose(); _overBattle.Dispose(); _overEnd.Dispose();
    }
}
