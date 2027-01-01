using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>Entry で入った人の情報。Card = カードで入った人 (称号の帯と ScoreBoard が出る)。</summary>
public sealed record SideInfo(bool Card, string Name, int Board, int Chara, int CardNo = 0)
{
    /// <summary>ネームプレートの帯 (PlateArt。"" = はじめの帯) と、その上の称号。</summary>
    public string Plate { get; init; } = ""; public string Title { get; init; } = "";
}      // Chara = キャラの番号 (CharaFolder)。CardNo = Saves/ の番号 (ゲストは 0)

/// <summary>Entry から、次の画面へ渡す情報。[0] = 左側、[1] = 右側。入っていない側は null。</summary>
public static class PlayerSession
{
    public static readonly SideInfo?[] Sides = new SideInfo?[2];
    /// <summary>演奏オプション。[0] = 左側、[1] = 右側。1 曲終わるたびに、もとにもどる。</summary>
    public static readonly PlayOptions[] Options = { new(), new() };
    /// <summary>この側 (0 = 左、1 = 右) の太鼓のキーが使えるか。1 人のときは、入っている側だけ (だれも入っていない開発用の起動では、両方)。</summary>
    public static bool Uses(int side) => Sides[side] != null || Sides[1 - side] == null;
    /// <summary>最後に遊んだコース (0〜4)。まだなら null。[0] = 左側、[1] = 右側。</summary>
    public static readonly int?[] LastCourse = new int?[2];
    /// <summary>AIバトル演奏で遊んでいるか (Entry で選ぶ)。</summary>
    public static bool Ai = DevAi; public static bool DevAi => Environment.GetEnvironmentVariable("MT_AI") == "1";
    /// <summary>AIバトル演奏は、いつも 1P (ユーザーに聞いた)。右側に 1 人で入った人を、オプションなども一緒に、左側へ移す。太鼓は、自分が入った 2P のものを、そのまま使う (PadKeys.Swap)。</summary>
    public static void SeatForAi()
    {
        if (!Ai || Sides[0] != null || Sides[1] is not { } p) return;
        Sides[0] = p.Card ? p : p with { Name = PlayerNames.Guest(0) }; Sides[1] = null;       // キャラは、選んだときのまま (仮)
        (Options[0], Options[1]) = (Options[1], Options[0]); (LastCourse[0], LastCourse[1]) = (LastCourse[1], null); PadKeys.Swap = true;
    }
    /// <summary>Entry にもどるとき: SeatForAi で移した人を、もとの右側へもどす。side = これから入ってくる人の側 (-1 = なし)。</summary>
    /// <returns>もどしたあとの、入ってくる人の側。</returns>
    public static int UnseatAi(int side)
    {
        if (!PadKeys.Swap) return side;
        PadKeys.Swap = false; (Sides[0], Sides[1]) = (Sides[1], Sides[0]); (Options[0], Options[1]) = (Options[1], Options[0]); (LastCourse[0], LastCourse[1]) = (LastCourse[1], LastCourse[0]);
        return side < 0 ? side : 1 - side;
    }
    /// <summary>AIどんの調子 (1 わるい 〜 5 いい)。曲を選ぶたびに、くじで決まる。勝ち負けとは関係ない (動画で、勝っても メチャワル → メチャヨイ → ワルイ と変わっていた)。</summary>
    public static int AiCondition = 3;
    /// <summary>調子のくじを引く (出やすさは仮: フツーが多く、メチャワルとメチャヨイは少ない)。</summary>
    public static void RollAiCondition() { AiCondition = int.TryParse(Environment.GetEnvironmentVariable("MT_AICOND"), out int c) ? c : new[] { 1, 2, 2, 3, 3, 3, 4, 4, 5 }[Random.Shared.Next(9)]; Console.WriteLine($"[ai] 調子 {AiCondition}"); }
}

/// <summary>
/// 左上の大きい操作ガイドと、ScoreBoard、ネームプレート (位置と見た目は Entry と同じ)。選曲画面で使う。
/// 作るときに名前を画像にするので、描画の外で作ること。
/// </summary>
public sealed class PlayerHud : IDisposable
{
    private static readonly Vector2 PlateBasePos = new(62 - 9, 922 - 1), PlateBasePosR = new(1540 - 9, 922 - 1);
    private static readonly Vector2 GuidePos = new(5, 0), OptionPos = new(116, 1004);       // OptionPos: 演奏オプションのアイコン (ネームプレートの下)
    private readonly int[]?[] _counts = new int[]?[2];       // 板の数字 (画面に入ったときと、1 曲終わるごとに数える)
    private void CountBoards() { for (int i = 0; i < 2; i++) _counts[i] = PlayerSession.Sides[i] is { Card: true } p ? ScoreBoardView.Counts(p.CardNo, p.Board) : null; }
    // 操作ガイドの出方は、Entry と同じ (ただし、待ち時間は 0.25 秒): 0.25 秒後に、左から 0.15 秒で入り、0.25 秒後に Large_bg が大きくなりながら消える
    private const double GuideDelaySec = 0.25, GuideSlideSec = 0.15, GuideBgDelaySec = 0.25, GuideBgSec = 0.5, GuideBgMaxScale = 1.25;
    private const float GuideWidth = 360f;
    private static readonly Vector2 GuideBgPos = new(0, 12), GuideBgCenter = new(146, 150);

    private readonly NamePlate?[] _plate = new NamePlate?[2];
    private readonly Texture2D? _scorePanel, _boardNum, _medal;
    private readonly AupAnimation? _guide;
    private readonly Texture2D? _guideBg;
    // キャラ (番号は SideInfo.Chara)。位置は Entry の着地の位置と同じ (足元が y=925、体の中心が x=217。右は左右反転)
    private const float BodyCenterX = 354f, BodyBottom = 524f;
    private static readonly Vector2 LandPoint = new(217f, 925f);
    private readonly CharaAnim?[] _loop = new CharaAnim?[2], _full = new CharaAnim?[2], _course = new CharaAnim?[2], _wait = new CharaAnim?[2], _combo = new CharaAnim?[2];
    private readonly double[] _comboAt = { -1, -1 };
    private readonly double[] _waitAt = { -1, -1 };       // 相手が決めるのを待っている (select_wait)。-1 = 待っていない
    private double _start = -1; private readonly double[] _decidedAt = { -1, -1 };
    private readonly CloudPrompt _cloud;       // 1 人のとき、あいている側に出る雲 (Entry と同じ)

    // ---- 自己ベスト (ScoreBoard の下。場所は、参考の画面に素材を当てはめて測ったもの。右側は、BestDx だけ右) ----
    private static readonly Vector2 BestPos = new(14, 572), BestSymbolPos = new(54, 612), BestLabel = new(183.5f, 602);       // BestLabel は、「自己ベスト」の真ん中
    private const float BestDx = 1550, BestLastX = 267, BestDigitY = 619, BestDigitPitch = 19.83f; private const int BestSymbolH = 40;       // 数字は右ぞろえ (仮。7 桁のときの、いちばん右の位置)
    private readonly Texture2D? _bestPanel, _bestSymbol, _bestNumber; private readonly RenderTarget2D _bestLabel;
    private readonly bool[] _digitCut = new bool[11];       // 数字の絵の左の 1 列が、前の数字のはみ出し (その列は、前の数字のほうに描く)
    private readonly (int Course, int Score)[] _best = new (int, int)[2];
    /// <summary>自己ベストに出す、コースと点数。score = 0 (記録なし) なら、何も出さない (仮)。</summary>
    public void SetBest(int side, int course, int score) => _best[side] = (course, score);
    private void DrawBest(SpriteBatch sb, int side)
    {
        var (course, score) = _best[side];
        if (score <= 0 || _bestPanel == null) return;
        var d = new Vector2(side == 1 ? BestDx : 0, 0);
        sb.Draw(_bestPanel, BestPos + d, Color.White);
        if (_bestSymbol != null) sb.Draw(_bestSymbol, BestSymbolPos + d, new Rectangle(0, course * BestSymbolH, _bestSymbol.Width, BestSymbolH), Color.White);
        sb.Draw(_bestLabel, BestLabel + d - new Vector2(_bestLabel.Width / 2f, _bestLabel.Height / 2f), Color.White);
        DrawBestNumber(sb, score, BestLastX + d.X, BestDigitY);
    }
    /// <summary>「自己ベスト」の文字と点数だけを、好きな場所に描く。</summary>
    public void DrawBestText(SpriteBatch sb, int score, Vector2 label, float lastX, float y) { sb.Draw(_bestLabel, label - new Vector2(_bestLabel.Width / 2f, _bestLabel.Height / 2f), Color.White); DrawBestNumber(sb, score, lastX, y); }
    private void DrawBestNumber(SpriteBatch sb, int score, float lastX, float y)
    {
        if (_bestNumber == null) return;
        string n = score.ToString(); int w = _bestNumber.Width / 10;
        for (int i = 0; i < n.Length; i++)
        {
            int g = n[i] - '0', x0 = _digitCut[g] ? 1 : 0, x1 = w + (_digitCut[g + 1] ? 1 : 0);
            sb.Draw(_bestNumber, new Vector2(MathF.Round(lastX - (n.Length - 1 - i) * BestDigitPitch) + x0, y), new Rectangle(g * w + x0, 0, x1 - x0, _bestNumber.Height), Color.White);
        }
    }

    public PlayerHud(GameContext ctx)
    {
        Texture2D? Best(string name) { var p = Path.Combine(Env.Default, "graphics", "02.songselect", name); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
        _bestPanel = Best("BestScore.png"); _bestSymbol = Best("BestScore_CourseSymbol.png"); _bestNumber = Best("BestScore_Number.png");
        if (_bestNumber is { } bt)
        {
            var px = new Color[bt.Width * bt.Height]; bt.GetData(px); int w = bt.Width / 10;
            bool Ink(int x) { for (int y = 0; y < bt.Height; y++) if (px[y * bt.Width + x].A > 0) return true; return false; }
            for (int k = 1; k < 10; k++) _digitCut[k] = Ink(k * w) && !Ink(k * w + 1);
        }
        _bestLabel = new RenderTarget2D(ctx.Gd, 160, 40);
        ctx.Gd.SetRenderTarget(_bestLabel); ctx.Gd.Clear(Color.Transparent); Gfx.Begin(ctx.Sb);
        var bf = ctx.Fonts.Get(FontRole.Main, 20); var bm = TextDraw.MeasureSpaced(bf, "自己ベスト", FontRole.Main);
        TextDraw.OutlinedSpaced(ctx.Sb, bf, FontRole.Main, "自己ベスト", new Vector2(80 - bm.X / 2f, 20 - bm.Y / 2f), Color.White, Color.Black, 2.5f);
        ctx.Sb.End(); ctx.Gd.SetRenderTarget(null);
        _gd = ctx.Gd; CountBoards();
        _cloud = new CloudPrompt(ctx);
        string g = Path.Combine(Env.Default, "graphics", "99.global"), ss = Path.Combine(Env.Default, "graphics", "02.SongSelect");
        for (int i = 0; i < 2; i++)
        {
            var s = PlayerSession.Sides[i];
            if (s == null) continue;
            _plate[i] = new NamePlate(ctx, s, i, PlayerSession.Sides[0] != null);
            LoadChara(i, s.Chara);
        }
        string sp = Path.Combine(ss, "ScorePanel.png"), bn = Path.Combine(ss, "board_num.png");
        if (Skin.Exists(sp)) _scorePanel = Gfx.LoadTexture(ctx.Gd, sp);
        if (Skin.Exists(bn)) _boardNum = Gfx.LoadTexture(ctx.Gd, bn);
        string md = Path.Combine(ss, "DonMedal.png");
        if (Skin.Exists(md)) _medal = Gfx.LoadTexture(ctx.Gd, md);
        string large = Path.Combine(g, "ControlGuide", "Large"), aup = Path.Combine(large, "Anime.aup2");
        _guide = AupAnimation.Load(ctx.Gd, aup);      // なければ、出さない
        string bg = Path.Combine(g, "ControlGuide", "Large_bg.png");
        if (Skin.Exists(bg)) _guideBg = Gfx.LoadTexture(ctx.Gd, bg);
    }

    /// <summary>AIバトル演奏: 曲の読み込みに移るときに、キャラを包んで消す輪 (キャラの前、板の後ろに描く)。引数は、キャラの真ん中の x と、消えはじめてからの秒数。</summary>
    public Action<SpriteBatch, float, double>? VanishRing;
    private double _vanishAt = -1; private bool _waitOnce;
    /// <summary>キャラを消しはじめる。</summary>
    public void Vanish() => _vanishAt = Env.Now;
    /// <summary>AIバトル演奏でコースが決まった: select_wait を 1 回だけ流して、最後のコマで止める。</summary>
    public void DecideAi() { _waitOnce = true; for (int i = 0; i < 2; i++) { _waitAt[i] = Env.Now; _decidedAt[i] = _comboAt[i] = -1; } }
    /// <summary>AIバトル演奏: 自己ベストの板の代わりに、区間の王冠のついた板を出す (出したら true)。</summary>
    public Func<SpriteBatch, int, bool>? BestInstead;
    private readonly GraphicsDevice _gd; private readonly int[] _charaNo = new int[2];
    private void LoadChara(int i, int no)
    {
        foreach (var set in new[] { _loop, _wait, _full, _combo, _course }) set[i]?.Dispose();
        _charaNo[i] = no;
        string cd = CharaFolder.Get(no);
        _loop[i] = new CharaAnim(_gd, Path.Combine(cd, "songselect", "select_loop"));
        _wait[i] = new CharaAnim(_gd, Path.Combine(cd, "songselect", "select_wait"));
        _full[i] = new CharaAnim(_gd, Path.Combine(cd, "10combo_full"));
        _combo[i] = new CharaAnim(_gd, Path.Combine(cd, "10combo"));
        _course[i] = new CharaAnim(_gd, Path.Combine(cd, "songselect", "select_start"));
    }

    /// <summary>名札を作りなおす (きせかえのあと)。描画の外で呼ぶこと。</summary>
    public void RefreshPlates(GameContext ctx)
    {
        for (int i = 0; i < 2; i++) if (_plate[i] != null && PlayerSession.Sides[i] is { } s) { _plate[i]!.Dispose(); _plate[i] = new NamePlate(ctx, s, i, PlayerSession.Sides[0] != null); }
    }

    /// <summary>はじめに出す動き (select_loop) を、読み終わるまで待つ。画面が出る前に呼ぶ (読みながら出すと、はじめに、ちらっと消える)。</summary>
    public void FinishLoop() { foreach (var a in _loop) a?.Finish(2); }

    /// <summary>画像の読み込みを進める。描画の外で、毎フレーム呼ぶ。</summary>
    public void Update()
    {
        if (_start < 0) _start = Env.Now;
        for (int i = 0; i < 2; i++) if (_loop[i] != null && PlayerSession.Sides[i] is { } s && s.Chara != _charaNo[i]) LoadChara(i, s.Chara);       // 設定 (F2) で変えた
        foreach (var a in _loop) a?.Pump();
        foreach (var a in _full) a?.Pump();
        foreach (var a in _combo) a?.Pump();
        foreach (var a in _course) a?.Pump();
        foreach (var a in _wait) a?.Pump();
    }

    /// <summary>左上の大きいガイドの濃さ (難易度をえらぶ画面では、出さない)。</summary>
    public float GuideAlpha = 1f;

    private bool _hold;
    /// <summary>決まった: 両方の人が、10combo_full を流す。hold = コースが決まったとき: select_start を流して、最後のコマで止める。</summary>
    public void Decide(bool hold = false) { _hold = hold; for (int i = 0; i < 2; i++) { _decidedAt[i] = Env.Now; _waitAt[i] = _comboAt[i] = -1; } }

    /// <summary>決める前にもどす (select_loop)。</summary>
    public void Reset() { CountBoards(); _hold = _waitOnce = false; _vanishAt = -1; for (int i = 0; i < 2; i++) _decidedAt[i] = _waitAt[i] = _comboAt[i] = -1; }

    /// <summary>7 曲スキップ: 叩いた側の人が、10combo を頭から流す。終わったら、select_loop にもどる。</summary>
    public void Skip(int side) { _comboAt[side] = Env.Now; _decidedAt[side] = -1; }

    /// <summary>2 人プレイで、この側 (0 = 左、1 = 右) だけが先に決めた: Decide が来るまで、select_wait をくり返す。</summary>
    public void Wait(int side) { _waitAt[side] = Env.Now; _decidedAt[side] = -1; }

    private void DrawChara(SpriteBatch sb, int side)
    {
        var loop = _loop[side]; var full = _hold ? _course[side] : _full[side];
        if (loop == null || full == null || _start < 0) return;
        bool right = side == 1;
        float x = right ? Gfx.W - LandPoint.X : LandPoint.X;
        var pos = new Vector2(x - (right ? CharaAnim.FrameW - BodyCenterX : BodyCenterX), LandPoint.Y - BodyBottom);
        float a = _vanishAt < 0 ? 1 : AiSelectView.VanishAlpha(Env.Now - _vanishAt); if (a <= 0) return;
        double fs = _decidedAt[side] < 0 ? -1 : Env.Now - _decidedAt[side];
        if (fs >= 0 && (_hold || fs < full.Duration) && full.Count > 0) full.Draw(sb, pos, fs, loop: false, flip: right);
        else if (_waitAt[side] >= 0 && _wait[side] is { Count: > 0 } wait) wait.Draw(sb, pos, Env.Now - _waitAt[side], loop: !_waitOnce, alpha: a, flip: right);
        else if (_comboAt[side] >= 0 && _combo[side] is { Count: > 0 } combo && Env.Now - _comboAt[side] < combo.Duration) combo.Draw(sb, pos, Env.Now - _comboAt[side], loop: false, flip: right);
        else loop.Draw(sb, pos, Env.Now - _start, loop: true, flip: right);
    }

    /// <summary>t = 画面に入ってからの秒 (ガイドの動きに使う)。cloud = 2人プレイの雲を出すか。SpriteBatch は、呼ぶ側で Begin / End する。</summary>
    public void Draw(SpriteBatch sb, double t, bool cloud = true)
    {
        DrawGuide(sb, t - GuideDelaySec);
        if (cloud) DrawCloud(sb);
        for (int i = 0; i < 2; i++) if (PlayerSession.Sides[i] != null) { DrawChara(sb, i); if (_vanishAt >= 0) VanishRing?.Invoke(sb, i == 0 ? LandPoint.X : Gfx.W - LandPoint.X, Env.Now - _vanishAt); }
        for (int i = 0; i < 2; i++)
        {
            var s = PlayerSession.Sides[i];
            if (s == null) continue;
            _plate[i]!.Draw(sb, i == 0 ? PlateBasePos : PlateBasePosR);
            OptionIcons.Draw(sb, PlayerSession.Options[i], OptionPos + new Vector2(i == 0 ? 0 : PlateBasePosR.X - PlateBasePos.X, 0));       // 右側は、左側と同じ並び (仮)
            if (s.Card) { DrawScoreBoard(sb, i, s.Board); if (BestInstead?.Invoke(sb, i) != true) DrawBest(sb, i); }
        }
    }

    /// <summary>「2人プレイ あと1コイン」の雲。</summary>
    public void DrawCloud(SpriteBatch sb)
    {
        bool l = PlayerSession.Sides[0] != null, r = PlayerSession.Sides[1] != null;
        if ((l ^ r) && _start >= 0) _cloud.Draw(sb, right: l, CloudPrompt.Alpha(Env.Now, _start), Credits.Coins);
    }

    private void DrawGuide(SpriteBatch sb, double s)
    {
        if (s < 0 || GuideAlpha <= 0.002f) return;
        float sp = (float)Math.Clamp(s / GuideSlideSec, 0, 1), ease = 1f - (1f - sp) * (1f - sp);
        _guide?.Draw(sb, GuidePos - new Vector2((1f - ease) * (GuideWidth + GuidePos.X), 0), s, GuideAlpha);
        double e = s - GuideBgDelaySec;
        if (_guideBg != null && e >= 0 && e < GuideBgSec)
        {
            float p = (float)(e / GuideBgSec);
            sb.Draw(_guideBg, GuideBgPos + GuideBgCenter, null, Color.White * ((1 - p) * GuideAlpha), 0f, GuideBgCenter, 1f + (float)(GuideBgMaxScale - 1) * p, SpriteEffects.None, 0f);
        }
    }

    private const double FlipSec = 20 / 60.0;                  // 板が半回転する長さ (仮)
    private DiffSort? _sort; private float _flip; private double _flipAt = -1;
    /// <summary>「むずかしさからえらぶ」を選んでいる・開いているあいだは、板を、そのむずかしさの王冠の板に、裏返す。描く前に、毎フレーム呼ぶ。</summary>
    public void ShowSort(DiffSort? sort, bool on, double now)
    {
        _sort = sort; float step = _flipAt < 0 ? 1 : (float)(Math.Min(now - _flipAt, 1 / 30.0) / FlipSec); _flipAt = now;      // 画面に入ったときは、回さない
        _flip = Math.Clamp(_flip + (on && sort is { HasBoard: true } ? step : -step), 0, 1);
    }

    private void DrawScoreBoard(SpriteBatch sb, int side, int board)
    {
        float turn = MathF.Abs(MathF.Cos(MathF.PI * _flip));        // 半回転: 真横になったところで、絵が入れかわる
        if (_flip >= 0.5f && _sort != null) _sort.DrawBoard(sb, side, turn);
        else if (_scorePanel != null && _boardNum != null) ScoreBoardView.Draw(sb, _scorePanel, _boardNum, side == 1, board, _counts[side], turn);
        if (_medal != null && _boardNum != null) DonMedal.Draw(sb, _medal, _boardNum, side == 1, DonMedal.Count(side));
    }

    public void Dispose()
    {
        _bestPanel?.Dispose(); _bestSymbol?.Dispose(); _bestNumber?.Dispose(); _bestLabel.Dispose();
        _scorePanel?.Dispose(); _boardNum?.Dispose(); _medal?.Dispose(); _guideBg?.Dispose(); _cloud.Dispose();
        foreach (var p in _plate) p?.Dispose();
        foreach (var a in _loop) a?.Dispose(); foreach (var a in _full) a?.Dispose(); foreach (var a in _course) a?.Dispose(); foreach (var a in _wait) a?.Dispose(); foreach (var a in _combo) a?.Dispose();
    }
}
