using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// リザルトの、もらったもの (1 人分): 称号の帯と板 → どんメダルの板。1 つずつ、順に出す。
/// 出てくる時間と場所は、動画を測ったもの。帯の星が飛ぶところなどは、オリジナル。画像は 05.result/reward (なければ、その部品は描かない)。
/// </summary>
public sealed class RewardView : IDisposable
{
    public const int From = 344;                 // 吹き出しが消えて、始まるコマ
    // 称号: 帯 → 光 → 板 → 文字 → つぎへ (コマ)
    private const int RaysAt = 40, PanelAt = 81, TextAt = 104, NextAt = 112, TitleShown = 118, TitleAuto = 600 /* 仮: 叩かないときに、次へ進むまで */, OutLen = 10;
    // メダル: 板 → メダルが落ちる → 数字が変わる → +5 → (コンプリートの帯 → 板)
    private const int BoardLead = 63, BoardLen = 24, DropAt = 73, FallAt = 87, LandAt = 101, GlowEnd = 129, CountAt = 105, PlusAt = 149, MedalShown = 185, CompleteAt = 330, CompleteShown = 440;

    private static readonly string[] Banners = { "banner_clear", "banner_fullcombo", "banner_donderful" }, Words = { "クリア達成!", "フルコンボ達成!", "ドンダフルコンボ達成!" };
    private readonly RewardInfo _info; private float _dx /* この人の板の左上 */; private readonly ResultAssets _a; private readonly GraphicsDevice _gd;
    private readonly Dictionary<string, Texture2D?> _tex = new(); private readonly List<IDisposable> _own = new();
    private readonly List<(Texture2D? Banner, RenderTarget2D Word, RenderTarget2D Title)> _titles = new();
    private readonly Texture2D? _row;       // 枚数の行の光
    private readonly RenderTarget2D? _label, _next, _medalName, _medalText, _doneWord, _doneText;
    private readonly float[]? _sndTitle, _sndPanel, _sndMedal; private float _played = -1;
    private int _i; private float _at = From, _outAt = -1;

    public RewardView(GameContext ctx, ResultAssets a, RewardInfo info, int side)
    {
        _info = info; _a = a; _gd = ctx.Gd; _dx = side * 960; Color red = new(178, 14, 32), brown = new(112, 44, 4);
        RenderTarget2D Text(FontRole role, string s, float size, float edge, Color? c = null, Color? fill = null) { var t = ResultPlayer.Text(ctx, role, s, size, edge, c, fill); _own.Add(t); return t; }
        RenderTarget2D Lines(FontRole role, string s, float size, float edge, float pitch, Color? c = null, Color? fill = null) { var t = ResultPlayer.Lines(ctx, role, s.Split('\n'), size, edge, pitch, c, fill); _own.Add(t); return t; }
        foreach (var (crown, title) in info.Titles) _titles.Add((T(Banners[crown]), Text(FontRole.Main, Words[crown], 44, 5, red), Text(FontRole.Main, title, 44, 5, brown)));
        if (_titles.Count > 0) { _label = Text(FontRole.Sub, "称号", 19, 0); _next = Text(FontRole.Sub, "つぎへ", 27, 0, null, Color.Black); }
        if (info.Medal is { } m)
        {
            _medalName = Text(FontRole.Main, $"どんメダル【{m.Name}】", 28, 3.5f, Color.White, SeasonInk(m.Season));
            _medalText = Lines(FontRole.Sub, $"たくさんあつめて、\nどんメダルショップ【{m.Name}】で\n楽曲をゲットしよう!", 23, 2.8f, 39.5f, Color.Black); _row = Glow(ctx, 378, 66, 16);
            if (m.Complete) { _doneWord = Text(FontRole.Main, $"どんメダル【{m.Name}】コンプリート!", 40, 5, red); _doneText = Lines(FontRole.Main, $"どんメダルショップ【{m.Name}】で\n楽曲をゲットしよう!\nおめでドーン!", 34, 4, 52, brown); }
            foreach (var n in new[] { "medal_panel_", "medal_panel_full_", "medal_", "banner_medal_" }) T(n + m.Season);
            foreach (var n in new[] { "medal_glow", "medal_number", "gain_back", "gain_number" }) T(n);
        }
        foreach (var n in new[] { "panel", "rays", "button", "button_glow", "label" }) T(n);
        string sd = Path.Combine(Env.Default, "sounds", "Result"); float[]? S(string f) { var p = Path.Combine(sd, f); return Skin.Exists(p) ? Sfx.Load(p) : null; }
        _sndTitle = S("reward_banner.wav"); _sndPanel = S("reward_panel.wav"); _sndMedal = S("medal_get.wav");
    }
    private static Color SeasonInk(string s) => s switch { "Spring" => new(134, 14, 62), "Summer" => new(12, 56, 134), "Fall" => new(140, 46, 6), _ => new(52, 56, 120) };
    private Texture2D? T(string n)
    {
        if (_tex.TryGetValue(n, out var t)) return t;
        var p = Path.Combine(Env.Default, "graphics", "05.result", "reward", n + ".png"); return _tex[n] = Skin.Exists(p) ? Gfx.LoadTexture(_gd, p) : null;
    }

    private bool InTitle => _i < _titles.Count;
    private bool Last => _i == _titles.Count - 1 && _info.Medal == null || !InTitle;
    private int Lead => _titles.Count == 0 ? BoardLead : 6;       // 称号のすぐ後なら、待たない (仮)
    private int Shown => InTitle ? TitleShown : Lead + (_info.Medal!.Complete ? CompleteShown : MedalShown);
    /// <summary>全部見せ終わったか (次に叩くと、画面を出る)。</summary>
    public bool Done(float f) => Last && f - _at >= Shown;
    /// <summary>叩かないときに、画面を出てもいいか。</summary>
    public bool Idle(float f) => Last && f - _at >= Shown + (InTitle ? TitleAuto : 180);

    /// <summary>この人が叩いた。まだ途中なら、先へ進める。</summary>
    public void Hit(float f)
    {
        float k = f - _at; if (k < 0 || _outAt >= 0 || Done(f)) return;
        if (k < Shown) { int to = !InTitle && _info.Medal!.Complete && k < Lead + CompleteAt ? Lead + CompleteAt : Shown; _at = f - to; _played = Math.Max(_played, to - 1); }       // 飛ばした分の音は、鳴らさない
        else _outAt = f;
    }

    /// <summary>毎フレーム。f = 画面が出てからのコマ。</summary>
    public void Update(float f)
    {
        float k = f - _at; if (k < 0) return;
        if (InTitle && !Last && _outAt < 0 && k >= TitleShown + TitleAuto) _outAt = f;
        if (_outAt >= 0 && f - _outAt >= OutLen) { _i++; _at = f; _outAt = -1; _played = -1; k = 0; }
        if (InTitle) { Cue(0, _sndTitle); Cue(PanelAt, _sndPanel); }
        else { Cue(Lead + LandAt, _sndMedal); if (_info.Medal!.Complete) { Cue(Lead + CompleteAt, _sndTitle); Cue(Lead + CompleteAt + 57, _sndPanel); } }
        _played = Math.Max(_played, k);
        void Cue(int at, float[]? s) { if (_played < at && k >= at) { Sfx.Play(s); if (Game1.FrameLog) Console.WriteLine($"[reward] {f:0} コマ ({k:0}) 音 {(s == null ? "なし" : "あり")}"); } }
    }

    // ---------------------------------------------------------------- 描画

    private static float Ramp(float f, float from, float len) => Math.Clamp((f - from) / len, 0, 1);
    // (コマ, 値) の間を、なめらかに
    private static float Key(float f, params (float F, float V)[] k)
    {
        if (f <= k[0].F) return k[0].V;
        for (int i = 1; i < k.Length; i++) if (f < k[i].F) { float u = (f - k[i - 1].F) / (k[i].F - k[i - 1].F); return MathHelper.SmoothStep(k[i - 1].V, k[i].V, u); }
        return k[^1].V;
    }
    private void Center(SpriteBatch sb, Texture2D? t, float x, float y, float sx, float sy, float alpha, Rectangle? src = null, float turn = 0)
    {
        if (t == null || alpha <= 0 || sx <= 0 || sy <= 0) return; var r = src ?? t.Bounds;
        sb.Draw(t, new Vector2(_dx + x, y), r, Color.White * Math.Min(1, alpha), turn, new Vector2(r.Width / 2f, r.Height / 2f), new Vector2(sx, sy), SpriteEffects.None, 0);
    }
    private static float Fit(Texture2D t, float max) => Math.Min(1, max / t.Width);

    /// <summary>Gfx.Begin していない状態で呼ぶ。</summary>
    public void Draw(SpriteBatch sb, float f)
    {
        float k = f - _at; if (k < 0) return;
        float show = _outAt < 0 ? 1 : 1 - Ramp(f, _outAt, OutLen);
        Gfx.Begin(sb);
        if (InTitle)
        {
            var (banner, word, title) = _titles[_i];
            DrawPrize(sb, k, PanelAt, banner, word, show, (p, a) =>
            {
                Center(sb, T("label"), 482, 733, 1, 1, a * Ramp(p, TextAt - PanelAt, 5)); Center(sb, _label, 482, 733, 1, 1, a * Ramp(p, TextAt - PanelAt + 2, 5));
                float s = Fit(title, 740); Center(sb, title, 482, 784, s, s, a * Ramp(p, TextAt - PanelAt + 3, 6));
                float b = a * Ramp(p, NextAt - PanelAt, 6), pulse = 0.6f + 0.4f * (float)Math.Cos((p - (NextAt - PanelAt)) * 2 * Math.PI / 72);
                if (Last && k >= TitleShown + TitleAuto) pulse = 0;
                Center(sb, T("button_glow"), 482, 853, 1, 1, b * pulse); Center(sb, T("button"), 482, 853, 1, 1, b); Center(sb, _next, 482, 853, 1, 1, b);
            });
        }
        else DrawMedal(sb, k - Lead);
        sb.End();
    }

    // 帯が大きいところから縮んで着き、光が広がって、下に金の板が出る。inside = 板の中 (板が出てからのコマ, 濃さ)
    private void DrawPrize(SpriteBatch sb, float k, int panelAt, Texture2D? banner, Texture2D word, float show, Action<float, float> inside)
    {
        const float X = 482, Y = 650;
        if (k is >= RaysAt and < RaysAt + 30)
        {
            float r = k - RaysAt, a = Ramp(r, 0, 5) * (1 - Ramp(r, 17, 13)); sb.End(); Gfx.Begin(sb, additive: true);
            Center(sb, T("rays"), X, Y, 0.72f + 0.016f * r, 0.72f + 0.016f * r, a); Center(sb, T("rays"), X, Y, 0.6f + 0.03f * r, 0.95f + 0.02f * r, a * 0.4f); sb.End(); Gfx.Begin(sb);
        }
        float p = k - panelAt;
        if (p >= 0)
        {
            float s = Key(p, (0, 0.96f), (11, 1.17f), (17, 1.07f), (23, 0.9f), (29, 1.02f), (34, 1));
            Center(sb, T("panel"), 485, 803, s, s, Ramp(p, 0, 8) * show); inside(p, show);
            for (int i = 0; i < PanelStars.Length; i++) { var (x, y, size, at) = PanelStars[i]; Center(sb, _a.Star, x, y, size, size, p < 20 ? 0 : show * ResultBackground.Twinkle(k, panelAt + 20 + at)); }
        }
        float z = Key(k, (0, 1.5f), (12, 1.14f), (17, 1.09f), (24, 1.28f), (30, 1.12f), (37, 0.97f), (42, 1)), alpha = Ramp(k, -1, 10) * show;
        Center(sb, banner, X, Y, z, z, alpha); float w = Math.Min(1, 470f / word.Width) * z; Center(sb, word, X, Y - 2, w, w, alpha);
        // 帯が着いたときに、星が飛ぶ (オリジナル)
        for (int i = 0; i < 14; i++)
        {
            float q = (k - 24 - i % 3) / 30f; if (q is <= 0 or >= 1) continue;
            float a = i * MathF.Tau / 14 + 0.2f * (i % 4), d = 1 - (1 - q) * (1 - q); float x = X + MathF.Cos(a) * (250 + 210 * d), y = Y + MathF.Sin(a) * (40 + 120 * d) + 40 * q * q;
            Center(sb, _a.Star, x, y, 0.3f + 0.12f * (i % 3), 0.3f + 0.12f * (i % 3), (1 - q) * show, null, q * 1.6f * (i % 2 == 0 ? 1 : -1));
        }
    }
    private static readonly (float X, float Y, float S, int At)[] PanelStars = { (88, 838, 0.5f, 0), (872, 872, 0.55f, 14), (842, 690, 0.36f, 30), (110, 702, 0.34f, 42), (300, 912, 0.3f, 55), (690, 906, 0.32f, 24) };

    /// <summary>両端が丸い、黄色い光 (w x h の外に、halo だけ、ぼんやり広がる)。足し算で重ねる。</summary>
    private Texture2D Glow(GameContext ctx, int w, int h, int halo)
    {
        int tw = w + halo * 2, th = h + halo * 2; var d = new Color[tw * th]; float r = h / 2f;
        for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++)
        {
            float px = x + 0.5f - halo, py = y + 0.5f - halo, over = Vector2.Distance(new(px, py), new(Math.Clamp(px, r, w - r), r)) - r, u = Math.Clamp(1 - over / halo, 0, 1);
            d[y * tw + x] = new Color(205, 200, 90) * (over <= 0 ? 1 : 0.6f * u * u);
        }
        var t = new Texture2D(ctx.Gd, tw, th); t.SetData(d); _own.Add(t); return t;
    }

    private void DrawMedal(SpriteBatch sb, float k)
    {
        var m = _info.Medal!; if (k < 0) return;
        float dx0 = _dx; if (dx0 > 0) _dx -= 427;       // 2P は、キャラが右にいるので、板は左 (左右反対。仮)
        const float Left = 485, Top = 613, W = 419, H = 351, GainX = 839; float mid = Top + 169;
        float s = Key(k, (0, 0.05f), (9, 1.1f), (15, 0.95f), (20, 1.03f), (BoardLen, 1));
        void In(Texture2D? t, float x, float y, float size, float a, Rectangle? src = null) => Center(sb, t, x, mid + (y - mid) * s, size, size * s, a, src);
        Center(sb, T((m.Full ? "medal_panel_full_" : "medal_panel_") + m.Season), Left + W / 2, Top + H / 2, 1, s, Ramp(k, 0, 4));
        In(_medalName, 690, 652, Fit(_medalName!, 360), 1); if (!m.Full) In(_medalText, 690, 848, Fit(_medalText!, 356), 1);
        In(T("medal_" + m.Season), 538, 720, 1, 1);
        int n = k >= CountAt ? m.To : m.From; string t2 = n.ToString(); float pop = k < CountAt ? 1 : Key(k - CountAt, (0, 1.35f), (8, 0.95f), (12, 1));
        if (T("medal_number") is { } num) for (int i = 0; i < t2.Length; i++) In(num, 712 + (i - (t2.Length - 1) / 2f) * 28 * pop, 720, pop, 1, new Rectangle((t2[i] - '0') * num.Width / 10, 0, num.Width / 10, num.Height));
        // 上からメダルが落ちて、板のメダルに重なり、光る
        if (k is >= DropAt and < LandAt) { float u = Ramp(k, FallAt, LandAt - FallAt); Center(sb, T("medal_" + m.Season), 538, 615 + 105 * u * u, 1, 1, Ramp(k, DropAt, 8)); }
        if (k is >= LandAt and < GlowEnd) { float g = k - LandAt; sb.End(); Gfx.Begin(sb, additive: true); Center(sb, T("medal_glow"), 538, 720, 1 + 0.012f * g, 1 + 0.012f * g, 1 - Ramp(g, 8, 20)); sb.End(); Gfx.Begin(sb); }
        // 枚数の行が、メダルと枚数ごと黄色く光り、その中から「+5」の丸が出る。光が消えるころに、数字が出る
        if (k >= PlusAt) { float b = Key(k - PlusAt, (0, 1.12f), (4, 1.12f), (9, 1)); Center(sb, T("gain_back"), GainX, 720, b, b, 1); }
        if (k is > PlusAt - 11 and < PlusAt + 7)
        { sb.End(); Gfx.Begin(sb, additive: true); Center(sb, _row, Left + 17 + 189, Top + 72 + 33, 1, 1, Key(k - PlusAt, (-11, 0), (-5, 1), (0, 1), (4, 0.7f), (7, 0))); sb.End(); Gfx.Begin(sb); }
        if (k >= PlusAt + 6 && T("gain_number") is { } gn)
        {
            string g = (m.To - m.From).ToString();
            for (int i = -1; i < g.Length; i++) Center(sb, gn, GainX + (i + 1 - g.Length / 2f) * 19, 720, 1, 1, Ramp(k, PlusAt + 6, 7), new Rectangle((i < 0 ? 10 : g[i] - '0') * gn.Width / 11, 0, gn.Width / 11, gn.Height));
        }
        _dx = dx0;
        if (m.Complete && k >= CompleteAt) DrawPrize(sb, k - CompleteAt, 57, T("banner_medal_" + m.Season), _doneWord!, 1, (p, a) => Center(sb, _doneText, 482, 812, Fit(_doneText!, 760), Fit(_doneText!, 760), a * Ramp(p, 26, 8)));
    }

    public void Dispose() { foreach (var t in _tex.Values) t?.Dispose(); foreach (var o in _own) o.Dispose(); }
}
