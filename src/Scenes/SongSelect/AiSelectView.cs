using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>AIバトル演奏の、曲えらびの画面: ドームの背景、AIどん・調子・勝利数の板、区間の王冠のついた自己ベスト。場所は、参考の動画から測ったもの。人が右側のときは、左右反対の場所 (仮)。</summary>
public sealed class AiSelectView : IDisposable
{
    // 調子の名前は、参考の動画から
    private static readonly string[] Names = { "メチャワル", "ワルイ", "フツー", "ヨイ", "メチャヨイ" };
    private readonly Texture2D? _dome, _grad, _plate, _cond, _bar, _panel, _best, _bestUra; private readonly Texture2D?[] _fx = new Texture2D?[3], _num = new Texture2D?[10], _next = new Texture2D?[10], _crown = new Texture2D?[3];
    private readonly RenderTarget2D _name, _total, _rest; private readonly RenderTarget2D[] _mood = new RenderTarget2D[5];
    private readonly CharaAnim _don, _sad, _roll, _wait; private double _decidedAt = -1, _vanishAt = -1; private readonly int _side; private AiRecords _rec = new(); private double _start = -1;       // はじめて描いたとき (どんちゃんと同じ)
    private const double LoadWait = 2;       // AIどんを読み終わるのを、いちばん長く待つ秒数 (まだ画面は出ていない)

    public readonly AiStart Start; public readonly AiLoading.Art LoadingArt;

    public AiSelectView(GameContext ctx)
    {
        // AIどんは、いちばん先に読みはじめる (ほかの絵を読んでいる間に、読み終わる)。あとから読むと、どんちゃんより遅れて出る
        _don = new CharaAnim(ctx.Gd, Path.Combine(CharaFolder.Get(CharaFolder.AiDon), "songselect", "select_loop"));
        _roll = new CharaAnim(ctx.Gd, Path.Combine(CharaFolder.Get(CharaFolder.AiDon), "result", "rolling_loop"));
        _sad = new CharaAnim(ctx.Gd, Path.Combine(CharaFolder.Get(CharaFolder.AiDon), "result", "failure_loop"));
        Texture2D? T(string n) { string p = Path.Combine(Env.Default, "graphics", AiView.Dir, n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
        _side = PlayerSession.Sides[0] == null && PlayerSession.Sides[1] != null ? 1 : 0;
        _dome = T("songselect/Dome"); _grad = T("songselect/Dome_Gradation"); _plate = T("songselect/AiDon_Plate"); _cond = T("songselect/Condition"); _bar = T("songselect/Condition_Bar"); _panel = T("songselect/WinCount_Panel"); _best = T("songselect/Best_Panel"); _bestUra = T("songselect/Best_Panel_Ura");
        _fx[0] = T("songselect/effect/triangles"); _fx[1] = T("songselect/effect/ring"); _fx[2] = T("songselect/effect/flower");
        for (int i = 0; i < 10; i++) { _num[i] = T("songselect/WinCount_Number_" + i); _next[i] = T("songselect/WinCount_Next_" + i); }
        _crown[0] = T("result/Crown_Silver"); _crown[1] = T("result/Crown_Gold"); _crown[2] = T("result/Crown_Rainbow");
        var teal = new Color(20, 110, 112); _name = AiView.Text(ctx, PlayerNames.Ai, PlayerNames.Fit(ctx, FontRole.Main, PlayerNames.Ai, 36, 290), 4, Color.White, Color.Black);
        _total = AiView.Text(ctx, "合計勝利数", 21, 3, Color.White, teal); _rest = AiView.Text(ctx, "次のごほうびまでの勝利数", 21, 3, Color.White, teal);
        for (int i = 0; i < 5; i++) _mood[i] = AiView.Text(ctx, Names[i], 31, 0, new Color(96, 255, 232), Color.Black);
        _wait = new CharaAnim(ctx.Gd, Path.Combine(CharaFolder.Get(CharaFolder.AiDon), "songselect", "select_wait")); Start = new AiStart(ctx); LoadingArt = new AiLoading.Art(ctx);
        Loop(PlayerSession.AiCondition).Finish(LoadWait);
        Reload();
    }

    /// <summary>コースが決まった: select_wait を 1 回だけ流して、最後のコマで止める。</summary>
    public void Decide() => _decidedAt = Env.Now;
    /// <summary>AIどんを消しはじめる (「START!」の板が出る前)。</summary>
    public void Vanish() => _vanishAt = Env.Now;
    /// <summary>消えていくキャラの濃さ (3 コマで消える)。</summary>
    public static float VanishAlpha(double sec) => MathF.Pow((float)Math.Clamp(1 - sec * 20, 0, 1), 1.3f);
    /// <summary>キャラを包む輪: 4 コマで広がって、そのあと、ゆっくり大きくなりながら消える。</summary>
    public void DrawVanish(SpriteBatch sb, float x, double sec)
    {
        float f = (float)(sec * 60); if (Start.Ring is not { } ring || f < 0.5f || f >= 14) return;
        float s = f < 4 ? MathF.Sqrt((f - 0.5f) / 3.5f) : 1 + (f - 4) * 0.01f, a = f < 4 ? 1 : 1 - (f - 4) / 10;
        sb.Draw(ring, new Vector2(x, 690), null, Color.White * a, 0, new Vector2(ring.Width / 2f, ring.Height / 2f), 0.93f * s, SpriteEffects.None, 0);
    }
    /// <summary>勝利数と王冠の記録を、読み直す。</summary>
    public void Reload() { _decidedAt = _vanishAt = -1; _rec = (PlayerSession.Sides[_side] is { Card: true, CardNo: > 0 } s ? AiRecords.Load(s.CardNo) : null) ?? new(); }

    // 後ろで、ゆっくり浮かぶ模様 (数・場所・速さは仮)
    private static readonly (int No, float X, float Y, float V)[] Floats = { (0, 330, 640, 14), (1, 620, 420, 9), (2, 1120, 700, 11), (0, 1380, 480, 12), (1, 1560, 760, 10), (2, 180, 460, 13) };
    public void DrawBack(SpriteBatch sb, double now)
    {
        if (_start < 0) _start = now;
        if (_grad != null) sb.Draw(_grad, Vector2.Zero, Color.White);
        foreach (var (no, x, y, v) in Floats) if (_fx[no] is { } t) { float d = (float)((now - _start) * v % 500); sb.Draw(t, new Vector2(x, y - d + 180), null, Color.White * (0.35f * MathF.Sin(d / 500 * MathF.PI)), (float)(now * 0.12 + x), new Vector2(t.Width / 2f, t.Height / 2f), 1, SpriteEffects.None, 0); }
        if (_dome != null) sb.Draw(_dome, Vector2.Zero, Color.White);
    }

    private float Mx(float x, float w) => _side == 0 ? x : 1920 - x - w;
    public void Draw(SpriteBatch sb, double now)
    {
        if (_start < 0) _start = now;
        _don.Pump(); _sad.Pump(); _roll.Pump(); _wait.Pump(); Start.Update(PlayerSession.Sides[_side]?.Chara ?? 0, _side == 1); float a = _vanishAt < 0 ? 1 : VanishAlpha(now - _vanishAt); int m = Math.Clamp(PlayerSession.AiCondition, 1, 5); bool flip = _side == 0;
        // 調子が悪いと、ワルイは足を広げてへたりこみ、メチャワルは横に転がる
        // 決めたあとは、どの調子でも select_wait (メチャヨイのほかは仮)
        if (_decidedAt >= 0 && _wait.Count > 0) { if (a > 0) _wait.Draw(sb, new Vector2(flip ? 1703 - (CharaAnim.FrameW - 354) : 217 - 354, 925 - 524), now - _decidedAt, false, a, 1, flip); if (_vanishAt >= 0) DrawVanish(sb, flip ? 1703 : 217, now - _vanishAt); }
        else Loop(m).Draw(sb, new Vector2((flip ? 1703 - (CharaAnim.FrameW - 354) : 217 - 354), 925 - 524), now - _start, true, 1, 1, flip);
        if (_plate != null) { float x = Mx(1501, _plate.Width); sb.Draw(_plate, new Vector2(x, 914), null, Color.White); Mid(sb, _name, x + 201, 961); }
        if (_cond != null)
        {
            float x = Mx(1654, _cond.Width); sb.Draw(_cond, new Vector2(x, 525), Color.White); Mid(sb, _mood[m - 1], x + 135, 577);
            for (int i = 0; i < m; i++) Mid(sb, _bar, x + 71 + 31.6f * i, 602);
        }
        if (PlayerSession.Sides[_side] is not { Card: true } || _panel == null) return;        // ゲストは、記録しないので、出さない (仮)
        float p = Mx(1563, _panel.Width); sb.Draw(_panel, new Vector2(p, 282), Color.White);
        sb.Draw(_total, new Vector2(p + 28, 322 - _total.Height / 2f), Color.White); sb.Draw(_rest, new Vector2(p + 28, 387 - _rest.Height / 2f), Color.White);
        Number(sb, _num, _rec.Wins, p + 288, 351); Number(sb, _next, _rec.Next, p + 288, 417);
    }
    private static void Number(SpriteBatch sb, Texture2D?[] t, int v, float right, float y) { string s = v.ToString(); for (int i = 0; i < s.Length; i++) Mid(sb, t[s[i] - '0'], right - (s.Length - 1 - i) * 26, y); }

    /// <summary>自己ベストの板 (おに・裏)。王冠は、区間ごと。</summary>
    public bool DrawBest(SpriteBatch sb, PlayerHud hud, int side, string? file, int course, int score)
    {
        if (side != _side || course < 3 || file == null || score <= 0 || (course == 4 ? _bestUra : _best) is not { } t) return false;       // ほかのコースは板の絵がないので、いつもの板 (仮)
        var at = new Vector2(side == 0 ? 19 : 1920 - 19 - t.Width, 570); sb.Draw(t, at, Color.White);       // 上のどんメダルの板と重ならない高さ (参考の動画から測った場所より 12 下。仮)
        hud.DrawBestText(sb, score, at + new Vector2(207, 27), at.X + 268, at.Y + 43);
        if (_rec.Of(file, course) is { } c)
            for (int i = 0; i < c.Length && i < 5; i++) if (c[i] > 0 && _crown[Math.Min(c[i], 3) - 1] is { } k) sb.Draw(k, at + new Vector2(52 + 53 * i, 108), null, Color.White, 0, new Vector2(28), 0.8f, SpriteEffects.None, 0);
        return true;
    }
    private static void Mid(SpriteBatch sb, Texture2D? t, float x, float y) { if (t != null) sb.Draw(t, new Vector2(MathF.Round(x - t.Width / 2f), MathF.Round(y - t.Height / 2f)), Color.White); }

    private CharaAnim Loop(int mood) => mood <= 1 && _roll.Count > 0 ? _roll : mood <= 2 && _sad.Count > 0 ? _sad : _don;
    public void Dispose()
    {
        foreach (var t in new[] { _dome, _grad, _plate, _cond, _bar, _panel, _best, _bestUra }) t?.Dispose();
        foreach (var a in new[] { _fx, _num, _next, _crown }) foreach (var t in a) t?.Dispose();
        _name.Dispose(); _total.Dispose(); _rest.Dispose(); foreach (var t in _mood) t.Dispose(); _don.Dispose(); _sad.Dispose(); _roll.Dispose(); _wait.Dispose(); Start.Dispose(); LoadingArt.Dispose();
    }
}
