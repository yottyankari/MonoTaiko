using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// カードで入ったあとの「どちらの太鼓でつかいますか?」の画面 (ひだり / つかわない / みぎ)。
/// Playside_Panel・Playside_SelectBar・どんちゃん (entry_ss_loop)・ネームプレート・文字が、フェードで出る。
/// 左右のカ (D / K) で選び、ドン (F / J) で決める。決めるときは、CreditBar と同じ光り方で光って、dong が鳴る。
/// </summary>
public sealed class SideSelect : IDisposable
{
    public const double FadeSec = 0.25;
    private const double FlashPeriod = 0.15, FlashCount = 2, FlashOnRatio = 0.6;   // CreditBar と同じ光り方
    private const double GlowPeriod = 1.6;                                          // ゆっくりした点滅

    private static readonly float[] ButtonX = { 656, 960, 1264 };                    // ひだり / つかわない / みぎ (SelectBar の中の位置)
    private const float ButtonY = 800;
    private const float SideEffectDy = 0;   // ひだり / みぎ の光 (4〜6 段目) だけ、下へずらす量 (px)
    private const int EffRowH = 130;
    // どんちゃん (720x640 のコマの、体の横の中心と足元) を、この位置に置く
    private const float BodyCenterX = 354f, BodyBottom = 524f;
    private static readonly Vector2 DonPos = new(960, 555);
    private static readonly Vector2 PlateCenter = new(960, 616);
    private const float QuestionY = 712;
    private const float NoteSize = 21, NoteCenterY = 620;

    private readonly Texture2D _panel, _bar, _effect, _plateBase, _noteBg;
    private readonly Texture2D _band, _bandLine, _plateCircle;      // ネームプレートの、称号の帯、帯の下の黒い線、1P の丸
    private readonly ImageSeq _guide;                              // 下の白い札の、操作ガイド (Small_00)
    private static readonly Vector2 GuidePos = new(764, 854);       // 白い札 (x 769〜1131、y 854〜949) の真ん中に、372x96 を置く
    private const float GuideTextSize = 24, GuideTextY = 901;              // 札の中の文字: 大きさ、真ん中の高さ
    private static readonly float[] GuideTextX = { 895, 1066 };            // えらぶ / 決定 の真ん中 (見えている札の部分)
    private readonly bool _hasName;
    private readonly CharaAnim _don;
    private readonly RenderTarget2D _text;      // 質問の文字と、ネームプレートの名前 (1920x1080 の画面と同じ位置)
    private readonly float[]? _dong, _ka, _voice;
    private int _sel = 1;                       // 0 = ひだり / 1 = つかわない / 2 = みぎ
    private double _decidedAt = -1;
    private double _t0 = -1;

    public int Selected => _sel;
    public bool Decided => _decidedAt >= 0;
    public double DecidedAt => _decidedAt;

    /// <summary>描画の途中で呼ばないこと (描画先を切り替えるため)。</summary>
    public SideSelect(GameContext ctx, string? playerName, int chara = 0)
    {
        var dir = Path.Combine(Env.Default, "graphics", "01.entry", "card", "card_load", "side_select");
        _panel = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Playside_Panel.png"));
        _bar = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Playside_SelectBar.png"));
        _effect = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Playside_Effect.png"));
        _plateBase = Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "nameplate", "NamePlate_Base.png"));
        _noteBg = Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "01.entry", "card", "NameEntry", "TextBackground.png"));   // 1920x1080 の画面と同じ位置に、そのまま置く
        string np = Path.Combine(Env.Default, "graphics", "99.global", "nameplate");
        _band = Gfx.LoadTexture(ctx.Gd, Path.Combine(np, "NewPlayerPlate_1P.png"));
        _bandLine = EntryScene.MakeBottomLine(ctx.Gd, _band, 4);
        _plateCircle = Gfx.LoadTexture(ctx.Gd, Path.Combine(np, "1P_Left.png"));
        _guide = ImageSeq.Get(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "ControlGuide", "Small_00"));     // 連番 (なければ、ガイドも文字も出さない)
        _hasName = !string.IsNullOrWhiteSpace(playerName);
        _don = new CharaAnim(ctx.Gd, Path.Combine(CharaFolder.Get(chara), _hasName ? "entry_ss_loop" : Path.Combine("songselect", "select_loop")));   // 新規のカードは select_loop
        _dong = Sfx.Load(Path.Combine(Env.Default, "sounds", "Taiko", "0", "dong.ogg"));
        _ka = Sfx.Load(Path.Combine(Env.Default, "sounds", "Taiko", "0", "ka.ogg"));
        _voice = Sfx.Load(Path.Combine(Env.Default, "sounds", "entry", "side_select.ogg"));
        _text = RenderText(ctx, playerName);
    }

    private RenderTarget2D RenderText(GameContext ctx, string? name)
    {
        var gd = ctx.Gd; var sb = ctx.Sb;
        var rt = new RenderTarget2D(gd, Gfx.W, Gfx.H);
        gd.SetRenderTarget(rt);
        gd.Clear(Color.Transparent);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        var q = ctx.Fonts.Get(FontRole.Main, 44);
        const string question = "どちらの太鼓でつかいますか?";
        var qs = TextDraw.MeasureSpaced(q, question, FontRole.Main);
        TextDraw.OutlinedSpaced(sb, q, FontRole.Main, question, new Vector2(960 - qs.X / 2f, QuestionY - qs.Y / 2f), Color.White, Color.Black, 5.5f);   // 白い字に、黒い縁
        // 操作ガイドの札の文字 (画像の札は、空)
        var gf = ctx.Fonts.Get(FontRole.Sub, GuideTextSize);
        foreach (var (txt, cx) in (_guide.Frames > 0 ? new[] { ("えらぶ", GuideTextX[0]), ("決定", GuideTextX[1]) } : Array.Empty<(string, float)>()))
        {
            var gs = TextDraw.MeasureSpaced(gf, txt, FontRole.Sub);
            TextDraw.Spaced(sb, gf, FontRole.Sub, txt, new Vector2(cx - gs.X / 2f, GuideTextY - gs.Y / 2f), Color.Black);
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            var n = ctx.Fonts.Get(FontRole.Main, 30 * 0.85f);      // 称号の帯があるので、小さく、15px 下げる
            var ns = TextDraw.MeasureSpaced(n, name, FontRole.Main);
            TextDraw.OutlinedSpaced(sb, n, FontRole.Main, name, PlateCenter + new Vector2(0, 1 + 15 - 5) - ns / 2f, Color.White, Color.Black, 3f);
        }
        else
        {
            // 名前がないとき (新規のカード): 枠の中に、2 行の説明
            var f = ctx.Fonts.Get(FontRole.Sub, NoteSize);
            string[] lines = { "新規のバナパスポートカードです", "一度使用するとデータ移行用としては使用できなくなります" };
            float lh = 34f, y0 = NoteCenterY - lh * (lines.Length - 1) / 2f;
            for (int i = 0; i < lines.Length; i++)
            {
                var ls = TextDraw.MeasureSpaced(f, lines[i], FontRole.Sub);
                TextDraw.OutlinedSpaced(sb, f, FontRole.Sub, lines[i], new Vector2(960 - ls.X / 2f, y0 + i * lh - ls.Y / 2f), new Color(0xD4, 0x79, 0x21), Color.White, 3f);
            }
        }
        sb.End();
        gd.SetRenderTarget(null);
        return rt;
    }

    // 開発用: MT_SIDEKEYS="K@0.5,F@1.5" (画面が出てからの秒に、そのキーを押したことにする)
    private readonly System.Collections.Generic.List<(double At, char Key, bool Done)> _devKeys = ParseDevKeys();
    private static System.Collections.Generic.List<(double, char, bool)> ParseDevKeys()
    {
        var l = new System.Collections.Generic.List<(double, char, bool)>();
        foreach (var p in (Environment.GetEnvironmentVariable("MT_SIDEKEYS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var a = p.Split('@');
            if (a.Length == 2 && double.TryParse(a[1], out var t)) l.Add((t, char.ToUpper(a[0][0]), false));
        }
        return l;
    }
    private bool DevPressed(char key, double s)
    {
        for (int i = 0; i < _devKeys.Count; i++)
            if (!_devKeys[i].Done && _devKeys[i].Key == key && s >= _devKeys[i].At) { _devKeys[i] = (_devKeys[i].At, key, true); return true; }
        return false;
    }

    public void Start(double now) { if (_t0 >= 0) return; _t0 = now; Sfx.Play(_voice); }      // 画面が出はじめたら、声を 1 回
    public bool Started => _t0 >= 0;

    /// <summary>毎フレーム (Update)。画面が出ているあいだだけ、呼ぶ。</summary>
    public void Update(GameContext ctx, double now)
    {
        _don.Pump();
        if (_t0 < 0 || Decided) return;
        var inp = ctx.Input;
        double ds = now - _t0;
        if (Environment.GetEnvironmentVariable("MT_SIDELOG") == "1") Console.WriteLine($"[side] ds={ds:0.00} sel={_sel} decided={Decided}");
        if ((inp.Pressed(Pad.KaL) || inp.Pressed(Pad.KaL2) || DevPressed('D', ds)) && _sel > 0) { _sel--; Sfx.Play(_ka); }          // 左のカ (ka が鳴る)
        if ((inp.Pressed(Pad.KaR) || inp.Pressed(Pad.KaR2) || DevPressed('K', ds)) && _sel < 2) { _sel++; Sfx.Play(_ka); }          // 右のカ
        if (inp.Pressed(Pad.DonL) || inp.Pressed(Pad.DonR) || inp.Pressed(Pad.DonL2) || inp.Pressed(Pad.DonR2) || DevPressed('F', ds))        // ドン
        {
            _decidedAt = now;
            Sfx.Play(_dong);
        }
    }

    private static float Flash(double t)
    {
        if (t < 0 || t >= FlashPeriod * FlashCount) return 0f;
        double u = t % FlashPeriod / FlashPeriod;
        if (u >= FlashOnRatio) return 0f;
        return (float)(0.5 - 0.5 * Math.Cos(u / FlashOnRatio * 2 * Math.PI));
    }

    /// <summary>sb は Gfx.Begin 済みであること。alpha = フェードの濃さ。</summary>
    public void Draw(GameContext ctx, double now, float alpha)
    {
        if (_t0 < 0 || alpha <= 0.002f) return;
        var sb = ctx.Sb;
        double s = now - _t0;
        var white = Color.White * alpha;
        sb.Draw(_panel, Vector2.Zero, white);
        sb.Draw(_bar, Vector2.Zero, white);

        // どんちゃん (アニメーションしながら)
        _don.Draw(sb, new Vector2(DonPos.X - BodyCenterX, DonPos.Y - BodyBottom), s, loop: true, alpha: alpha);

        _guide.Draw(sb, GuidePos, s, white);     // 操作ガイド (30fps でくり返す)。文字は、このあとの _text に入っている

        // ネームプレート
        if (_hasName)
        {
            var tl = PlateCenter - new Vector2(_plateBase.Width / 2f, _plateBase.Height / 2f);
            sb.Draw(_plateBase, tl, white);
            sb.Draw(_band, tl, white);
            sb.Draw(_bandLine, tl + new Vector2(0, EntryScene.BandBottom - 2), white);
        }
        else sb.Draw(_noteBg, Vector2.Zero, white);
        sb.Draw(_text, Vector2.Zero, white);

        // 選んでいるボタンの、エフェクト (つかわない = 1〜3 段目、ひだり / みぎ = 4〜6 段目)
        int rowBase = _sel == 1 ? 0 : 3;
        float x = ButtonX[_sel];
        float glow = (float)(0.55 + 0.45 * Math.Cos(s * 2 * Math.PI / GlowPeriod));   // ゆっくりした点滅
        DrawEffect(sb, rowBase + 0, x, white);                                         // 選んでいる枠
        DrawEffect(sb, rowBase + 1, x, Color.White * (alpha * glow));                 // ゆっくり光る
        if (Decided) DrawEffect(sb, rowBase + 2, x, Color.White * (alpha * Flash(now - _decidedAt)));   // 決めたときの光
    }

    private void DrawEffect(SpriteBatch sb, int row, float centerX, Color color)
    {
        var src = new Rectangle(0, row * EffRowH, _effect.Width, EffRowH);
        sb.Draw(_effect, new Vector2(centerX - _effect.Width / 2f, ButtonY - EffRowH / 2f + (row >= 3 ? SideEffectDy : 0)), src, color);
    }

    public void Dispose() { _panel.Dispose(); _bar.Dispose(); _effect.Dispose(); _plateBase.Dispose(); _noteBg.Dispose(); _band.Dispose(); _bandLine.Dispose(); _plateCircle.Dispose(); _text.Dispose(); _don.Dispose(); }
}
