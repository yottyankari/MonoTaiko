using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>AIバトル演奏のリザルト: 背景と、「VS.AIどん」の板。場所と時間は、参考の動画から測ったもの (2P 側で遊んだときは、板を左半分に出す。仮)。</summary>
public sealed class AiResultView : IDisposable
{
    /// <summary>板が出はじめるコマ / 全部出そろって、次へ行けるコマ。</summary>
    public const int From = 255, Ready = From + 100;
    /// <summary>勝利数の板: 出はじめ / 合計が増える / ごほうびまでが減る / 白く光る / 消えた。記録したときだけ。負けたときは、数字が変わらないまま、出て消える (動画から)。</summary>
    private int BoardIn => _r.Won ? 560 : 550; private int CountUp => BoardIn + 120; private int NextDown => BoardIn + 181; private int Shine => BoardIn + 242; private int BoardOut => BoardIn + (_r.Won ? 296 : 172);
    // 数字が変わってからの、縦の伸び (1 コマずつ。参考の連番から): 合計 / ごほうびまで
    private static readonly float[] TotalTall = { 1, 1.05f, 1.19f, 1.38f, 1.67f, 1.95f, 1.57f, 1.29f, 1.1f }, NextTall = { 1, 1.1f, 1.29f, 1.57f, 1.9f, 1.48f, 1.19f };
    private const int HaloLife = 15; private const float FlashW = 314, FlashH = 146, FlashY = 92;        // 白く光る四角の大きさと、板の上からの真ん中
    public int LeaveAt => _r.Total >= 0 ? BoardOut : Ready;
    private const int Badges = 29, WinText = 74, LoseText = 74;        // 板が出てから: 札 / バトル勝利 / バトル敗北 (動画から)
    private int DonAt => _r.Won ? 125 : 116;        // 相手のキャラの動きが変わる (動画から)
    // 「バトル敗北」が出るとき (LoseText から、1 コマずつ。動画から): 光の玉の大きさ・濃さ / 輪の大きさ・濃さ / 文字の濃さ
    private static readonly float[] GlowSize = { 0.3f, 0.45f, 0.58f, 0.72f, 0.87f, 1.02f, 1.11f, 1.2f, 1.7f, 2.4f, 2.9f, 3.2f }, GlowAlpha = { 0, 0.5f, 0.75f, 0.9f, 1, 1, 1, 1, 0.85f, 0.6f, 0.25f, 0 },
        RingSize = { 0, 0, 0, 0, 0.1f, 0.27f, 0.68f, 1.06f, 1.1f, 1.11f, 1.05f, 1 }, RingAlpha = { 0, 0, 0, 0, 0.3f, 0.5f, 0.4f, 0.35f, 0.5f, 0.7f, 0.9f, 1 }, LoseAlpha = { 0, 0, 0, 0, 0, 0, 0, 0.1f, 0.2f, 0.4f, 0.75f, 1 };
    private readonly AiResult _r; private readonly Texture2D? _back, _effect, _panel, _label, _empty, _win, _lose, _white, _text, _laurel, _glow, _ring, _inner, _core, _disc;
    private readonly Texture2D? _count, _round; private readonly Texture2D[] _halo = new Texture2D[HaloLife]; private readonly Texture2D?[] _num = new Texture2D?[10], _next = new Texture2D?[10]; private readonly RenderTarget2D? _total, _rest; private readonly float _bx;
    private readonly RenderTarget2D _title; private readonly RenderTarget2D[] _no; private readonly CharaAnim _don; private readonly CharaAnim? _fall, _after; private readonly float _dx;        // _fall = 負けた瞬間 (1 回だけ)、_after = そのあと (くり返し)

    public AiResultView(GameContext ctx, AiResult r, int side)
    {
        _r = r; _dx = side == 1 ? -960 : 0;
        Texture2D? T(string n) { string p = Path.Combine(Env.Default, "graphics", AiView.Dir, "result", n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
        _back = T(r.Won ? "Back_Win" : "Back_Lose"); _effect = T("Back_Effect"); _panel = T("Panel"); _label = T("Section_Label"); _empty = T("Badge_Empty"); _win = T("Badge_Win"); _lose = T("Badge_Lose"); _white = T("Badge_White");
        _text = T(r.Won ? "Text_Win" : "Text_Lose"); _laurel = r.Won ? T("Text_Win_Laurel") : null; _glow = r.Won ? null : T("Text_Lose_Glow"); _ring = r.Won ? null : T("Text_Lose_Ring"); _inner = r.Won ? null : T("Text_Lose_Ring_inside"); _core = r.Won ? null : T("Text_Lose_Ring_inside_white"); _disc = r.Won || _core != null ? null : MakeDisc(ctx.Gd);
        _title = ResultPlayer.Text(ctx, FontRole.Main, "VS." + r.Foe, PlayerNames.Fit(ctx, FontRole.Main, "VS." + r.Foe, 36, 500), 4); _no = new RenderTarget2D[r.Wins.Length];
        for (int i = 0; i < _no.Length; i++) _no[i] = ResultPlayer.Text(ctx, FontRole.Main, i + 1 + "区", 24, 3.5f);
        _bx = side == 1 ? 1920 - 503 - 352 : 503;
        if (r.Total >= 0)
        {
            Texture2D? U(string n) { string p = Path.Combine(Env.Default, "graphics", AiView.Dir, "songselect", n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
            _count = T("WinCount_Panel") ?? U("WinCount_Panel"); for (int i = 0; i < 10; i++) { _num[i] = U("WinCount_Number_" + i); _next[i] = U("WinCount_Next_" + i); }
            var teal = new Color(24, 90, 78); _total = AiView.Text(ctx, "合計勝利数", 21, 2, Color.White, teal); _rest = AiView.Text(ctx, "次のごほうびまでの勝利数", 19, 2, Color.White, teal);
            _round = MakeRound(ctx.Gd); for (int i = 0; i < HaloLife; i++) _halo[i] = MakeHalo(ctx.Gd, i);
        }
        string foe = CharaFolder.Get(r.FoeChara); CharaAnim? Anim(string a, string b) => Path.Combine(foe, a, b) is var p && Skin.DirExists(p) ? new CharaAnim(ctx.Gd, p) : null;
        _don = new CharaAnim(ctx.Gd, Path.Combine(foe, "normal")); 
        if (!r.Won) _after = Anim("Kusudama", "nobeat") ?? Anim("result", "clear");        // 相手の勝ち: 手を上げてよろこぶ
        else if ((_after = Anim("", "miss6")) == null) { _fall = Anim("result", "failure_in"); _after = Anim("result", "failure_loop"); }       // 相手の負け: 足を開いてふんばる (動画から)。miss6 の絵がないキャラは、クリア失敗の動き
    }

    public void DrawBack(SpriteBatch sb, float f)
    {
        if (_back != null) sb.Draw(_back, Vector2.Zero, Color.White);
        if (_effect != null) { float y = f * 0.35f % 1080; for (int i = 0; i < 2; i++) sb.Draw(_effect, new Vector2(0, i * 1080 - y), Color.White * 0.16f); }       // 模様が、ゆっくり上へ流れる (濃さと速さは仮)
    }

    /// <summary>板が出るときは、濃くなりながら、板の真ん中を中心に、縦に伸びて戻る (14 コマ。1 コマに 5% ずつ、7 コマ目で 1.35 倍。参考の連番から)。相手のキャラも、いっしょに伸びる。</summary>
    public void Begin(SpriteBatch sb, float f)
    {
        float g = f - From, tall = 1 + 0.05f * Math.Max(0, 7 - Math.Abs(7 - g));
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, null, null, Matrix.CreateScale(1, tall, 1) * Matrix.CreateTranslation(0, 595 * (1 - tall), 0));
    }

    public void Draw(SpriteBatch sb, float f)
    {
        _don.Pump(); _fall?.Pump(); _after?.Pump(); DrawBoard(sb, f); float g = f - From; if (g < 0) return;
        float a = 1 - MathF.Pow(1 - Math.Min(1, g / 14), 1.58f), x0 = 1413 + _dx;
        if (_panel != null) sb.Draw(_panel, new Vector2(939 + _dx, 173), Color.White * a);
        Mid(sb, _title, x0, 233, 1, a);
        int n = _r.Wins.Length;
        for (int i = 0; i < n; i++)
        {
            float x = x0 + (i - (n - 1) / 2f) * 158, dy = i % 2 == 0 ? 0 : 66;
            Mid(sb, _label, x, 309 + dy, 1, a); Mid(sb, _no[i], x, 309 + dy, 1, a); Mid(sb, _empty, x, 445 + dy, 1, a);
            float q = g - Badges; if (q <= 0) continue;
            if (!_r.Wins[i]) { Mid(sb, _lose, x, 445 + dy, 1, Math.Min(1, (q - 1) / 13)); continue; }        // 負けた区は、ゆっくり濃くなるだけ
            Mid(sb, _win, x, 445 + dy, 1, Math.Min(1, q / 5)); Mid(sb, _white, x, 445 + dy, 1, Math.Clamp(Math.Min(q / 5, 1 - (q - 8) / 5.5f), 0, 1));        // 勝った区は、5 コマで真っ白になって、札になる
        }
        // 相手のキャラ: 「バトル勝利・敗北」の文字が出たあとに、がっかりする (こちらの勝ち) か、よろこぶ (こちらの負け)。切りかわる時間は動画から
        double t = (g - DonAt) / 60.0; var (don, sec, loop) = (_don, f / 60.0, true);
        if (t >= 0 && _fall is { Count: > 0 } && t < _fall.Duration) (don, sec, loop) = (_fall, t, false);
        else if (t >= 0 && _after is { Count: > 0 }) (don, sec) = (_after, t - (_fall?.Duration ?? 0));
        don.Draw(sb, new Vector2(1755 + _dx, 268) - new Vector2(CharaAnim.FrameW - 354, 524) * 0.39f, sec, loop, a, 0.39f, true);
        if (_r.Won)
        {
            // 大きくなりながら出て (5 コマ目で約 2 倍)、ぎゅっと縮んで (9 コマ目)、薄くなってから、葉っぱといっしょに戻る
            float n1 = g - WinText; if (n1 <= 0) return;
            float big = n1 <= 5 ? 1.01f + 0.204f * n1 : n1 <= 9 ? 2.03f - 0.2925f * (n1 - 5) : n1 <= 17 ? 0.86f + 0.0275f * (n1 - 9) : Math.Max(1, 1.08f - 0.0267f * (n1 - 17));
            float ta = n1 < 9 ? Math.Min(1, n1 / 5) : Math.Min(1, 0.55f + 0.056f * (n1 - 9)), leaf = n1 <= 17 ? 1 + 0.06f * Math.Clamp((n1 - 9) / 3, 0, 1) : Math.Max(1, 1.06f - 0.02f * (n1 - 17));
            if (n1 > 9) Mid(sb, _laurel, x0, 777, leaf, Math.Min(1, (n1 - 9) / 9)); Mid(sb, _text, x0, 777, big, ta);
            return;
        }
        // 光の玉がふくらんではじけると、輪と文字が残る。外の輪は左回り、内の輪は右回り (どちらも 1 秒に 45 度)
        float s = g - LoseText; if (s < 0) return;
        float At(float[] v) { int i = (int)Math.Min(s, v.Length - 1); return i + 1 < v.Length ? MathHelper.Lerp(v[i], v[i + 1], s - i) : v[i]; }
        const float y = 787; float ring = At(RingSize), ra = At(RingAlpha), turn = (s - 13) / 60 * MathF.PI / 4;
        Mid(sb, _disc, x0 + 3, y, ring, At(LoseAlpha)); if (_core != null) { Mid(sb, _inner, x0 + 3, y, ring, ra, turn); Mid(sb, _core, x0 + 3, y, ring, ra, turn); } else Mid(sb, _ring, x0 + 3, y, ring * 0.83f, ra * 0.8f, turn);        // 内の輪の絵がないスキンは、外の輪を小さくして使う
        Mid(sb, _ring, x0 + 3, y, ring, ra, -turn);
        Mid(sb, _text, x0 + 3, y, 1, At(LoseAlpha)); Mid(sb, _glow, x0 + 3, y, At(GlowSize), At(GlowAlpha) * (1 - 0.5f * At(LoseAlpha)));
    }
    // 勝利数の板: 合計が 1 増えて、次のごほうびまでが 1 減る。最後に白く光って、消える
    private void DrawBoard(SpriteBatch sb, float f)
    {
        if (_count == null || f < BoardIn || f >= BoardOut) return;
        float a = Math.Min(1 - MathF.Pow(1 - Math.Min(1, (f - BoardIn + 1) / 17.5f), 1.3f), Math.Min(1, (BoardOut - f) / 9)), y = 720; int w = _r.Total;
        Mid(sb, _count, _bx + 174.25f, y + 87.75f, 1, a);
        if (_total != null) sb.Draw(_total, new Vector2(_bx + 29, y + 36.5f - _total.Height / 2f), Color.White * a); if (_rest != null) sb.Draw(_rest, new Vector2(_bx + 29, y + 109 - _rest.Height / 2f), Color.White * a);
        if (!_r.Won) { Number(_num, w, y + 70.5f, -1, TotalTall); Number(_next, AiRecords.NextOf(w), y + 136.5f, -1, NextTall); return; }
        Number(_num, f < CountUp ? w - 1 : w, y + 70.5f, f - CountUp, TotalTall); Number(_next, f < NextDown ? AiRecords.NextOf(w - 1) : AiRecords.NextOf(w), y + 136.5f, f - NextDown, NextTall);
        // 20 コマで真っ白になって、20 コマで戻る。四角は、いっしょに広がって縮む。真っ白になったあと、ぼやけた光が、外へ広がって消える
        float s = f - Shine, v = Math.Clamp(1 - Math.Abs(s - 20) / 20, 0, 1); int u = (int)(s - 20); var mid = new Vector2(_bx + 175, y + FlashY);
        if (v > 0 && _round != null) sb.Draw(_round, mid, null, Color.White * (v * a), 0, new Vector2(_round.Width, _round.Height) / 2, 1 + 0.17f * v, SpriteEffects.None, 0);
        if (s >= 20 && u < HaloLife && _halo[u] is { } glow) sb.Draw(glow, mid, null, Color.White * (Math.Min(0.66f, 0.066f * (HaloLife - u)) * a), 0, new Vector2(glow.Width, glow.Height) / 2, 2, SpriteEffects.None, 0);
        void Number(Texture2D?[] t, int n, float cy, float k, float[] stretch)
        {
            float tall = k >= 0 && k < stretch.Length ? stretch[(int)k] : 1; string d = n.ToString();        // 変わった瞬間に、縦に伸びる
            for (int i = 0; i < d.Length; i++) if (t[d[i] - '0'] is { } c) sb.Draw(c, new Vector2(_bx + 288 - (d.Length - 1 - i) * 27.6f, cy), null, Color.White * a, 0, new Vector2(c.Width / 2f, c.Height / 2f), new Vector2(1.16f, 1.18f * tall), SpriteEffects.None, 0);
        }
    }
    /// <summary>「バトル敗北」の後ろの丸: 真ん中は白く、輪に近いほど青緑 (色は動画から)。内の輪の絵がないスキンで使う。</summary>
    private static Texture2D MakeDisc(GraphicsDevice gd)
    {
        const int w = 372; var px = new Color[w * w]; var teal = new Color(150, 240, 232);
        for (int y = 0; y < w; y++) for (int x = 0; x < w; x++)
        {
            float r = MathF.Sqrt((x + 0.5f - w / 2f) * (x + 0.5f - w / 2f) + (y + 0.5f - w / 2f) * (y + 0.5f - w / 2f)), k = Math.Clamp((r - 105) / 50, 0, 1);
            px[y * w + x] = Color.Lerp(Color.White, teal, k * k * (3 - 2 * k)) * (0.9f * Math.Clamp((182 - r) / 10, 0, 1));
        }
        var t = new Texture2D(gd, w, w); t.SetData(px); return t;
    }
    private static Texture2D MakeRound(GraphicsDevice gd)
    {
        const int w = (int)FlashW, h = (int)FlashH, r = 24; var px = new Color[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { float dx = Math.Max(0, Math.Abs(x + 0.5f - w / 2f) - (w / 2f - r)), dy = Math.Max(0, Math.Abs(y + 0.5f - h / 2f) - (h / 2f - r)); px[y * w + x] = Color.White * Math.Clamp(r - MathF.Sqrt(dx * dx + dy * dy) + 0.5f, 0, 1); }
        var t = new Texture2D(gd, w, h); t.SetData(px); return t;
    }
    /// <summary>光が広がる、u コマ目の絵 (半分の大きさで作って、2 倍で描く)。だんだん大きく、だんだんぼやける。</summary>
    private static Texture2D MakeHalo(GraphicsDevice gd, int u)
    {
        float size = 1.09f + 0.033f * u, soft = 3 + 5.3f * u, hx = FlashW / 2 * size, hy = FlashH / 2 * size, r = 30 * size; int w = (int)(hx + soft) + 2, h = (int)(hy + soft) + 2; var px = new Color[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float qx = Math.Abs(2 * x + 1 - w) - (hx - r), qy = Math.Abs(2 * y + 1 - h) - (hy - r), d = MathF.Sqrt(MathF.Max(qx, 0) * MathF.Max(qx, 0) + MathF.Max(qy, 0) * MathF.Max(qy, 0)) + Math.Min(0, Math.Max(qx, qy)) - r;
            float k = Math.Clamp(0.5f - d / (soft * 1.6f), 0, 1); px[y * w + x] = Color.White * (k * k * (3 - 2 * k));
        }
        var t = new Texture2D(gd, w, h); t.SetData(px); return t;
    }
    private static void Mid(SpriteBatch sb, Texture2D? t, float x, float y, float scale, float alpha = 1, float turn = 0)
    { if (t != null && alpha > 0) sb.Draw(t, new Vector2(x, y), null, Color.White * Math.Min(1, alpha), turn, new Vector2(t.Width / 2f, t.Height / 2f), scale, SpriteEffects.None, 0); }

    public void Dispose()
    {
        foreach (var t in new[] { _back, _effect, _panel, _label, _empty, _win, _lose, _white, _text, _laurel, _glow, _ring, _inner, _core, _disc }) t?.Dispose();
        _count?.Dispose(); _round?.Dispose(); foreach (var t in _halo) t?.Dispose(); _total?.Dispose(); _rest?.Dispose(); foreach (var t in _num) t?.Dispose(); foreach (var t in _next) t?.Dispose();
        _title.Dispose(); foreach (var t in _no) t.Dispose(); _don.Dispose(); _fall?.Dispose(); _after?.Dispose();
    }
}
