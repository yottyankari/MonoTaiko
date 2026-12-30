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
    /// <summary>勝利数の板: 出はじめ / 合計が増える / ごほうびまでが減る / 白く光る / 消えた。勝って、記録したときだけ。</summary>
    private const int BoardIn = 556, CountUp = 680, NextDown = 740, Shine = 803, BoardOut = 852;
    public int LeaveAt => _r.Total > 0 ? BoardOut : Ready;
    private const int White = 29, Badges = 40, Stamp = 72;        // 板が出てから: 白く光る / 札 / バトル勝利・敗北
    private readonly AiResult _r; private readonly Texture2D? _back, _effect, _panel, _label, _empty, _win, _lose, _white, _text, _laurel, _glow;
    private readonly Texture2D? _count, _round; private readonly Texture2D?[] _num = new Texture2D?[10], _next = new Texture2D?[10]; private readonly RenderTarget2D? _total, _rest; private readonly float _bx;
    private readonly RenderTarget2D _title; private readonly RenderTarget2D[] _no; private readonly CharaAnim _don; private readonly float _dx;

    public AiResultView(GameContext ctx, AiResult r, int side)
    {
        _r = r; _dx = side == 1 ? -960 : 0;
        Texture2D? T(string n) { string p = Path.Combine(Env.Default, "graphics", AiView.Dir, "result", n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
        _back = T(r.Won ? "Back_Win" : "Back_Lose"); _effect = T("Back_Effect"); _panel = T("Panel"); _label = T("Section_Label"); _empty = T("Badge_Empty"); _win = T("Badge_Win"); _lose = T("Badge_Lose"); _white = T("Badge_White");
        _text = T(r.Won ? "Text_Win" : "Text_Lose"); _laurel = r.Won ? T("Text_Win_Laurel") : null; _glow = r.Won ? null : T("Text_Lose_Glow");
        _title = ResultPlayer.Text(ctx, FontRole.Main, "VS." + PlayerNames.Ai, PlayerNames.Fit(ctx, FontRole.Main, "VS." + PlayerNames.Ai, 36, 500), 4); _no = new RenderTarget2D[r.Wins.Length];
        for (int i = 0; i < _no.Length; i++) _no[i] = ResultPlayer.Text(ctx, FontRole.Main, i + 1 + "区", 24, 3.5f);
        _bx = side == 1 ? 1920 - 503 - 352 : 503;
        if (r.Total > 0)
        {
            Texture2D? U(string n) { string p = Path.Combine(Env.Default, "graphics", AiView.Dir, "songselect", n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
            _count = U("WinCount_Panel"); for (int i = 0; i < 10; i++) { _num[i] = U("WinCount_Number_" + i); _next[i] = U("WinCount_Next_" + i); }
            var teal = new Color(20, 110, 112); _total = AiView.Text(ctx, "合計勝利数", 21, 3, Color.White, teal); _rest = AiView.Text(ctx, "次のごほうびまでの勝利数", 21, 3, Color.White, teal);
            _round = MakeRound(ctx.Gd);
        }
        _don = new CharaAnim(ctx.Gd, Path.Combine(CharaFolder.Get(CharaFolder.AiDon), "normal"));
    }

    public void DrawBack(SpriteBatch sb, float f)
    {
        if (_back != null) sb.Draw(_back, Vector2.Zero, Color.White);
        if (_effect != null) { float y = f * 0.35f % 1080; for (int i = 0; i < 2; i++) sb.Draw(_effect, new Vector2(0, i * 1080 - y), Color.White * 0.16f); }       // 模様が、ゆっくり上へ流れる (濃さと速さは仮)
    }

    public void Draw(SpriteBatch sb, float f)
    {
        _don.Pump(); DrawBoard(sb, f); float g = f - From; if (g < 0) return;
        float a = Math.Min(1, g / 14), x0 = 1413 + _dx;
        if (_panel != null) sb.Draw(_panel, new Vector2(939 + _dx, 173), Color.White * a);
        Mid(sb, _title, x0, 233, 1, a);
        int n = _r.Wins.Length;
        for (int i = 0; i < n; i++)
        {
            float x = x0 + (i - (n - 1) / 2f) * 158, dy = i % 2 == 0 ? 0 : 66;
            Mid(sb, _label, x, 309 + dy, 1, a); Mid(sb, _no[i], x, 309 + dy, 1, a); Mid(sb, _empty, x, 445 + dy, 1, a);
            if (g < White) continue;
            if (g >= Badges) Mid(sb, _r.Wins[i] ? _win : _lose, x, 445 + dy, 1);
            Mid(sb, _white, x, 445 + dy, 1, g < Badges ? (g - White) / (Badges - White) : 1 - (g - Badges) / 8);
        }
        _don.Draw(sb, new Vector2(1755 + _dx, 268) - new Vector2(CharaAnim.FrameW - 354, 524) * 0.39f, f / 60.0, true, a, 0.39f, true);
        float s = g - Stamp; if (s < 0) return;
        float k = Math.Min(1, s / 12), size = 1 + 0.9f * (1 - k) * (1 - k);
        Mid(sb, _laurel, x0, 777, size, k); Mid(sb, _glow, x0, 777, 1.6f * size, k * 0.7f); Mid(sb, _text, x0, 777, size, k);
    }
    // 勝利数の板: 合計が 1 増えて、次のごほうびまでが 1 減る。最後に白く光って、消える
    private void DrawBoard(SpriteBatch sb, float f)
    {
        if (_count == null || f < BoardIn || f >= BoardOut) return;
        float a = Math.Min(1, Math.Min((f - BoardIn + 1) / 16, (BoardOut - f) / 9)), y = 720; int w = _r.Total;
        sb.Draw(_count, new Vector2(_bx, y), Color.White * a);
        if (_total != null) sb.Draw(_total, new Vector2(_bx + 28, y + 40 - _total.Height / 2f), Color.White * a); if (_rest != null) sb.Draw(_rest, new Vector2(_bx + 28, y + 105 - _rest.Height / 2f), Color.White * a);
        Number(_num, f < CountUp ? w - 1 : w, y + 69, f - CountUp); Number(_next, f < NextDown ? AiRecords.NextOf(w - 1) : AiRecords.NextOf(w), y + 135, f - NextDown);
        float s = f - Shine, v = s < 0 ? 0 : s < 16 ? 0.15f + s / 16 * 0.65f : s < 20 ? 1 : Math.Max(0, 1 - (s - 20) / 15), big = s < 0 ? 0 : s < 20 ? Math.Min(1, s / 16) : Math.Max(0, 1 - (s - 20) / 12);
        if (v > 0 && _round != null) sb.Draw(_round, new Vector2(_bx + 175, y + 88), null, Color.White * (v * a), 0, new Vector2(_round.Width / 2f, _round.Height / 2f), new Vector2(1 + 0.15f * big, 1 + 0.06f * big), SpriteEffects.None, 0);
        void Number(Texture2D?[] t, int n, float cy, float k)
        {
            float tall = k is >= 0 and < 8 ? 1 + 0.4f * MathF.Sin((k + 1) / 9 * MathF.PI) : 1; string d = n.ToString();        // 変わった瞬間に、縦に伸びる
            for (int i = 0; i < d.Length; i++) if (t[d[i] - '0'] is { } c) sb.Draw(c, new Vector2(_bx + 288 - (d.Length - 1 - i) * 26, cy), null, Color.White * a, 0, new Vector2(c.Width / 2f, c.Height / 2f), new Vector2(1, tall), SpriteEffects.None, 0);
        }
    }
    private static Texture2D MakeRound(GraphicsDevice gd)
    {
        const int w = 314, h = 154, r = 24; var px = new Color[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { float dx = Math.Max(0, Math.Abs(x + 0.5f - w / 2f) - (w / 2f - r)), dy = Math.Max(0, Math.Abs(y + 0.5f - h / 2f) - (h / 2f - r)); px[y * w + x] = Color.White * Math.Clamp(r - MathF.Sqrt(dx * dx + dy * dy) + 0.5f, 0, 1); }
        var t = new Texture2D(gd, w, h); t.SetData(px); return t;
    }
    private static void Mid(SpriteBatch sb, Texture2D? t, float x, float y, float scale, float alpha = 1)
    { if (t != null && alpha > 0) sb.Draw(t, new Vector2(x, y), null, Color.White * Math.Min(1, alpha), 0, new Vector2(t.Width / 2f, t.Height / 2f), scale, SpriteEffects.None, 0); }

    public void Dispose()
    {
        foreach (var t in new[] { _back, _effect, _panel, _label, _empty, _win, _lose, _white, _text, _laurel, _glow }) t?.Dispose();
        _count?.Dispose(); _round?.Dispose(); _total?.Dispose(); _rest?.Dispose(); foreach (var t in _num) t?.Dispose(); foreach (var t in _next) t?.Dispose();
        _title.Dispose(); foreach (var t in _no) t.Dispose(); _don.Dispose();
    }
}
