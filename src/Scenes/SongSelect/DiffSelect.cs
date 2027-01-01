using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>難易度をえらぶ画面の画像。SongSelect に入るときに、1 回だけ読む。画像がなければ、その部品は描かない。</summary>
public sealed class DiffAssets : IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly List<Texture2D> _all = new();
    private readonly Dictionary<string, Texture2D> _back = new();
    public readonly Texture2D?[] Card = new Texture2D?[5], CardGray = new Texture2D?[5], CardWhite = new Texture2D?[5], CardFlat = new Texture2D?[5], CardPale = new Texture2D?[5], Symbol = new Texture2D?[5];
    public readonly Texture2D?[] Inner = new Texture2D?[2], Face = new Texture2D?[2], Icon = new Texture2D?[2], IconWhite = new Texture2D?[2];     // [0] = おに、[1] = 裏
    public readonly Texture2D? Ring, Back, BackOff, Option, Cursor, Whirl, CourseEffect, ButtonEffect, ButtonWhite, Star, StarBg, Level; public readonly Texture2D?[] Crown = new Texture2D?[4], Rank = new Texture2D?[7];       // Crown: なし / 銀 / 金 / 虹

    public DiffAssets(GraphicsDevice gd, string dir)
    {
        _gd = gd;
        string c = Path.Combine(dir, "course"), o = Path.Combine(c, "oni-edit"), b = Path.Combine(dir, "background");
        string[] names = { "easy", "normal", "hard", "oni", "edit" };
        for (int i = 0; i < 5; i++)
        {
            Card[i] = T(Path.Combine(c, names[i] + ".png"));
            CardGray[i] = Map(Card[i], (r, g, bl, a) => { int y = (r * 299 + g * 587 + bl * 114) / 1000; return new Color(y, y, y, a); });
            Symbol[i] = T(Path.Combine(c, "big_CourseSymbol", i + ".png"));
        }
        CardWhite[3] = White(Card[3]); CardWhite[4] = White(Card[4]);
        for (int i = 3; i < 5; i++)
        {
            CardFlat[i] = Map(Card[i], (_, _, _, a) => new Color(a, a, a, a));       // 黒い線も光る、まっ白な札
            CardPale[i] = Map(Card[i], (r, g, bl, a) => { int v = Math.Max(0, Math.Min(r, Math.Min(g, bl)) - 30); return new Color(v, v, v, v); });      // 白っぽいところだけの札
        }
        string[] oe = { "Oni", "Edit" };
        for (int i = 0; i < 2; i++)
        {
            Inner[i] = T(Path.Combine(o, "Background_1_" + oe[i] + ".png")); Face[i] = T(Path.Combine(o, "Face_" + oe[i] + ".png"));
            Icon[i] = T(Path.Combine(o, oe[i] + ".png")); IconWhite[i] = White(Icon[i]);
        }
        Whirl = T(Path.Combine(o, "whirlpool.png")); Ring = T(Path.Combine(o, "Background_0.png"));
        Back = T(Path.Combine(c, "back.png"));
        // 「もどる」が使えないとき
        BackOff = T(Path.Combine(c, "使用しない_back.png")) ?? Map(Back, (r, g, bl, a) => { int y = (r * 299 + g * 587 + bl * 114) / 1000; return new Color(y, y, y, a); });
        Option = T(Path.Combine(c, "option.png")); Cursor = T(Path.Combine(c, "Cursor.png"));
        CourseEffect = T(Path.Combine(c, "course_effect.png")); ButtonEffect = T(Path.Combine(c, "Effect.png")); ButtonWhite = White(ButtonEffect);
        Branch = T(Path.Combine(dir, "..", "branch.png"));
        Star = T(Path.Combine(c, "star.png")); StarBg = T(Path.Combine(c, "star_bg.png")); Level = T(Path.Combine(c, "difficulty_level.png"));
        for (int i = 0; i < 4; i++) Crown[i] = T(Path.Combine(c, "crown", i + ".png")); for (int i = 0; i < 7; i++) Rank[i] = T(Path.Combine(c, "scorerank", i + ".png"));
        if (Skin.DirExists(b)) foreach (var p in Skin.GetFiles(b, "*.png")) if (T(p) is { } t) _back[Path.GetFileNameWithoutExtension(p)] = t;
    }

    /// <summary>譜面分岐のしるし。</summary>
    public Texture2D? Branch { get; }
    public Texture2D? Background(string bar) => _back.TryGetValue(bar, out var t) || _back.TryGetValue("0", out t) ? t : null;

    private Texture2D? T(string path)
    {
        if (!Skin.Exists(path)) return null;
        var t = Gfx.LoadTexture(_gd, path); _all.Add(t); return t;
    }

    private Texture2D? Map(Texture2D? src, Func<int, int, int, int, Color> f)
    {
        if (src == null) return null;
        var px = new Color[src.Width * src.Height]; src.GetData(px);
        for (int i = 0; i < px.Length; i++) px[i] = f(px[i].R, px[i].G, px[i].B, px[i].A);
        var t = new Texture2D(_gd, src.Width, src.Height); t.SetData(px); _all.Add(t);
        return t;
    }

    /// <summary>白く光らせる用: 黒い線は光らせず、それ以外を白にする (加算で重ねる)。</summary>
    private Texture2D? White(Texture2D? src) => Map(src, (r, g, b, a) => { int v = Math.Min(a, Math.Max(r, Math.Max(g, b)) * 255 / 90); return new Color(v, v, v, v); });

    public void Dispose() { foreach (var t in _all) t.Dispose(); }
}

/// <summary>
/// 難易度をえらぶ画面 (曲を決めたあと)。もどる・オプション・4 つの札。位置と動きは、diffselect/course/参考 の連番 (60fps) から測った。
/// 「おに」で右のフチを 10 回たたくと、裏と入れかわる (裏のある曲だけ)。2 人のときは、それぞれが自分のカーソルで決める。
/// </summary>
public sealed class DiffSelect : IDisposable
{
    public enum Result { None, Moved, Back, Option, Course, Special }
    private const int SlotBack = -2, SlotOption = -1, UraHitsNeeded = 10, SpecialHitsNeeded = 10;

    // ---- 位置 (参考画像から測った) ----
    private static readonly Vector2 PanelPos = new(324, 48), BackPos = new(376, 398), OptionPos = new(508, 398), Card0 = new(645, 403);
    private const float CardPitch = 215f, CardW = 200f, CardH = 360f, BalloonY = 313f, BalloonSplit = 40f;      // BalloonSplit: 2 人が同じ所にいるときの、吹き出しの左右のずれ
    private const float TitleCy = 193f, SubCy = 251f, NameDy = 224f;
    private const int TitleSize = 55, SubSize = 34, Sub2Size = 20, Sub2Pitch = 30, NameSize = 33, TitleMaxW = 1080;
    private static readonly Vector2 IconCenter = new(100, 129);              // 札の中の、鬼の絵のまん中
    private const float SymbolCx = 200f, SymbolTop = 172f, SymbolSrcTop = 62f, SymbolAlpha = 0.6f;
    private const float MarkX = 22, MarkY = 22, MarkStep = 38;                // 札の左上から、王冠の左上。ランクは、MarkStep だけ内側
    private static readonly Vector2 GuidePos = new(774, 930);

    // ---- 裏の切りかえ (コマごとの値。参考の連番のとおり) ----
    private const int UraFrames = 89, GrowAt = 6, FaceAt = 27, ColorAt = 27, SpinAt = 18, ShrinkAt = 50, TextInAt = 54, FlashAt = 59;
    private static readonly float[] Grow = { .5f, .68f, .83f, .91f, .936f, .95f, .965f, .979f, .986f, .993f, 1f };
    private static readonly float[] FaceW = { 1f, .9f, .605f, .1f, 0f, .1f, .386f, .605f, .77f, .886f, .965f, 1f };        // 0 のところで、おに ⇔ 裏 の面が入れかわる
    private static readonly float[] ColorU = { .04f, .16f, .34f, .46f, .587f, .685f, .79f, .85f, .92f, 1f };
    private static readonly float[] Spin = { 0, 2, 8, 20, 36, 52, 76, 104, 134, 172, 212, 261, 311, 360, 408, 450, 488, 526, 560, 590, 616, 644, 662, 680, 694, 706, 714, 718, 720 };
    private static readonly float[] Shrink = { .993f, .993f, .986f, .979f, .97f, .766f, .62f, .532f, .504f, .5f };
    private static float Tab(float[] t, double f) { if (f <= 0) return t[0]; if (f >= t.Length - 1) return t[^1]; int i = (int)f; return MathHelper.Lerp(t[i], t[i + 1], (float)(f - i)); }

    // ---- かくれている鬼が出てくる (ゲスト)。録画の連番 (60fps) に、素材を 1 コマずつ当てはめて測ったもの ----
    // 墨の渦が広がる → 黒い鬼が明るくなる → 渦が鬼の後ろにすぼむ → 縮む → 札が、白く光って出る。終わると、叩いた人のカーソルが鬼に移る
    private const int OniFrames = 90, OniIconAt = 5, OniShrinkAt = 37, OniCardAt = 45;
    private static readonly float[] WhirlS = { .39f, .517f, .63f, .728f, .805f, .884f, .93f, .974f, .995f, 1.01f, 1.012f, 1.011f, .99f, .985f, .98f, .976f, .974f, .971f, .963f, .957f, .945f, .93f, .92f, .9f, .884f, .872f, .86f, .843f, .822f, .80f, .78f, .765f };      // 1 コマめから
    private static readonly float[] WhirlA = { .18f, .36f, .5f, .63f, .75f, .87f, .95f, 1f };                                       // 1 コマめから
    private static readonly (float F, float Deg)[] WhirlTurn = { (1, 253.5f), (6, 311.5f), (11, 378.5f), (16, 433.6f), (20, 476), (24, 507.4f), (32, 568) };
    private static readonly float[] OniS = { .87f, .885f, .92f, .932f, .944f, .955f, .965f, .97f, .975f, .98f, .98f, .983f, .985f, .988f, .99f, .995f, 1f };       // OniIconAt から
    private static readonly float[] OniLight = { 0, .18f, .355f, .51f, .635f, .755f, .83f, .91f, .96f, .985f, 1f };                      // OniIconAt から
    private static readonly float[] OniShrink = { .99f, .975f, .944f, .915f, .873f, .711f, .591f, .521f };                           // OniShrinkAt から
    private static readonly float[] OniGlow = { 99, 99, 99, 99, 96, 95, 93, 91, 86, 82, 77, 71, 68, 62, 59, 54, 51, 47, 44, 42, 38, 37, 34, 32, 29, 28, 25, 24, 22, 19, 19, 17, 14, 12, 9, 7, 5, 3, 1, 0 };     // OniCardAt から (0〜255)
    private static readonly float[] OniGlowBlack = { 60, 55, 49, 44, 38, 33, 29, 24, 19, 17, 15, 11, 9, 8, 6, 3, 0 };               // 同じく、黒い線の分
    /// <summary>この曲の鬼を、かくしておくか。ゲストだけで、まだ鬼を出していないとき (選曲のバーも、これに合わせる)。</summary>
    public static bool HidesOni(int[] levels, bool oniOpen) => !oniOpen && !Array.Exists(PlayerSession.Sides, p => p is { Card: true }) && (levels[3] > 0 || levels[4] > 0) && (levels[0] > 0 || levels[1] > 0 || levels[2] > 0);
    private bool _hidden; private double _oniAt = -10; private Cur? _opener;
    private static readonly float[]? DevOni = Environment.GetEnvironmentVariable("MT_ONIAT") is { Length: > 0 } v ? Array.ConvertAll(v.Split(','), float.Parse) : null;      // 開発用: 鬼が出る動きを、このコマで止める (0.5 秒ごとに次へ)
    private double OniFrame(double now) => DevOni is { } d && _oniAt > 0 ? d[Math.Clamp((int)((now - _oniAt) / 0.5), 0, d.Length - 1)] : (now - _oniAt) * 60;
    /// <summary>かくれていた鬼が、いま出はじめた (読んだら、消すこと)。</summary>
    public bool OniAppeared;

    private sealed class Cur { public int Side, Slot, Hits, SymDiff = -1, Course; public double MovedAt = -10, SymAt = -10, SymAgain = -1, DecidedAt = -1; }
    private readonly List<Cur> _cur = new();
    private readonly DiffAssets _a;
    private readonly int[] _levels; private readonly int[,] _crown = new int[2, 5], _rank = { { -1, -1, -1, -1, -1 }, { -1, -1, -1, -1, -1 } };        // [左右の人, コース]
    private readonly Texture2D? _panel;
    private readonly RenderTarget2D _title;
    private readonly RenderTarget2D[] _name = new RenderTarget2D[4], _nameGray = new RenderTarget2D[4];
    private static readonly string[] Names = { "かんたん", "ふつう", "むずかしい", "おに" };
    private readonly bool[]? _branch; private readonly RenderTarget2D _branchText;       // 譜面分岐があるコースには、札の下に、しるしと文字
    private static readonly Vector2 BranchPos = new(14, 304), BranchTextCenter = new(91, 323.5f); private const int BranchSize = 18;       // 参考の画像から測った
    private bool _ura;
    private double _uraAt = -10;                 // 切りかえが始まった時刻
    private readonly double _start = Env.Now;
    private readonly bool _backLocked;           // 「もどる」が使えない (残り時間が少ないとき)

    /// <param name="oniOpen">ゲストが、もう鬼を出した。</param>
    /// <param name="last">[左, 右] の、最後に遊んだコース (0〜4)。null = まだ遊んでいない (1 曲目) → 「もどる」から。</param>
    public DiffSelect(GameContext ctx, DiffAssets a, string title, string sub, int[] levels, string bar, int?[] last, bool backLocked = false, string? file = null, PlayRecords?[]? records = null, bool oniOpen = false, bool ura = false, bool[]? branch = null)
    {
        for (int s = 0; s < 2 && file != null; s++)
            for (int c = 0; c < 5; c++) { _crown[s, c] = records?[s]?.Crown(file, c) ?? 0; _rank[s, c] = records?[s]?.Rank(file, c) ?? -1; }
        _backLocked = backLocked; _branch = branch;
        _branchText = Text(ctx, 120, 40, sb =>
        {
            var f = ctx.Fonts.Get(FontRole.Sub, BranchSize); var m = TextDraw.MeasureSpaced(f, "譜面分岐", FontRole.Sub);
            TextDraw.OutlinedSpaced(sb, f, FontRole.Sub, "譜面分岐", new Vector2(60 - m.X / 2f, 20 - m.Y / 2f), Color.Black, Color.White, 2f);
        });
        _a = a; _levels = levels; _panel = a.Background(bar);
        _ura = levels[4] > 0 && (ura || levels[3] <= 0);        // ura: 「むずかしさからえらぶ」で、裏をえらんだ → はじめから裏を出す
        bool l = PlayerSession.Sides[0] != null, r = PlayerSession.Sides[1] != null;
        if (l || !r) _cur.Add(new Cur { Side = 0 });
        if (r) _cur.Add(new Cur { Side = 1 });
        // ゲストだけなら、鬼はかくしておく (カードの人が 1 人でもいれば、出す。仮)。ほかの難易度がない曲では、叩く場所がないので、かくさない
        _hidden = HidesOni(levels, oniOpen);
        foreach (var c in _cur)
        {
            c.Slot = !backLocked ? SlotBack : OptionShown ? SlotOption : Nearest(0);
            if (c.Slot >= 0) SetSymbol(c, Env.Now);
            if (last[c.Side] is not int lc) continue;
            c.Slot = Nearest(Math.Min(lc, 3));       // 前に裏を決めていても、おに (表) から
            c.MovedAt = Env.Now;
            SetSymbol(c, Env.Now);
        }
        _title = Text(ctx, 1160, 210, sb =>
        {
            Line(sb, ctx, title, TitleSize, 580, TitleCy - 97, 7f, Color.White, Color.Black);
            if (sub.Length > 0) Line(sb, ctx, sub, SubSize, 580, SubCy - 97, 4.5f, Color.White, Color.Black);
        });
        for (int i = 0; i < 4; i++)
        {
            string n = Names[i];
            _name[i] = Text(ctx, 220, 60, sb => Line(sb, ctx, n, NameSize, 110, 30, 4.5f, Color.White, Color.Black));
            _nameGray[i] = Text(ctx, 220, 60, sb => Line(sb, ctx, n, NameSize, 110, 30, 4.5f, new Color(170, 170, 170), new Color(60, 60, 60)));
        }
    }

    private static RenderTarget2D Text(GameContext ctx, int w, int h, Action<SpriteBatch> draw)
    {
        var rt = new RenderTarget2D(ctx.Gd, w, h);
        ctx.Gd.SetRenderTarget(rt); ctx.Gd.Clear(Color.Transparent);
        Gfx.Begin(ctx.Sb); draw(ctx.Sb); ctx.Sb.End();
        ctx.Gd.SetRenderTarget(null);
        return rt;
    }
    private static void Line(SpriteBatch sb, GameContext ctx, string s, int size, float cx, float cy, float edge, Color fill, Color outline)
    {
        if (s.Contains('\n')) { var l = s.Split('\n'); for (int i = 0; i < l.Length; i++) Line(sb, ctx, l[i], Sub2Size, cx, cy - 3 + Sub2Pitch * (i - (l.Length - 1) / 2f), 3f, fill, outline); return; }      // サブタイトルが 2 行: 小さくして、上下に分ける
        var f = ctx.Fonts.Get(FontRole.Main, size); var m = TextDraw.MeasureSpaced(f, s, FontRole.Main);
        int size0 = size;
        while (m.X > TitleMaxW && size > 16) { size -= 2; f = ctx.Fonts.Get(FontRole.Main, size); m = TextDraw.MeasureSpaced(f, s, FontRole.Main); }
        TextDraw.OutlinedSpaced(sb, f, FontRole.Main, s, new Vector2(cx - m.X / 2f, cy - m.Y / 2f), fill, outline, edge * size / size0);
    }

    // ---------------------------------------------------------------- 操作

    private int Shown(int slot) => slot == 3 && _ura ? 4 : slot;
    private bool Has(int slot) => slot == SlotBack ? !_backLocked : slot < 0 || (slot != 3 || !_hidden) && (_levels[slot] > 0 || slot == 3 && _levels[4] > 0);
    // オプションを開けるのは、カードで入った人だけ。カードの人が 1 人でもいれば、絵が出て、ゲストもそこに止まれる (開けない)。ゲストだけなら、絵も出さず、とばす
    private bool OptionShown => _cur.Exists(CanOption);
    private static bool CanOption(Cur c) => PlayerSession.Sides[c.Side] is { Card: true };
    private int Nearest(int slot)
    {
        for (int d = 0; d < 4; d++) { if (slot - d >= 0 && Has(slot - d)) return slot - d; if (slot + d <= 3 && Has(slot + d)) return slot + d; }
        return SlotBack;
    }
    /// <summary>おに ⇔ 裏 や、鬼が出る動きの途中で、操作できないか。</summary>
    public bool Busy => Switching(Env.Now);
    private double UraFrame(double now) => (now - _uraAt) * 60;
    private bool Switching(double now) => UraFrame(now) < UraFrames || OniFrame(now) < OniFrames;

    private void SetSymbol(Cur c, double now)
    {
        int d = c.Slot < 0 ? -1 : Shown(c.Slot);
        if (d == c.SymDiff) return;
        c.SymDiff = d; c.SymAt = now;
    }

    private Cur? Find(int side) => _cur.Find(c => c.Side == side);

    /// <summary>dir = -1 (左のフチ) / +1 (右のフチ)。side = 0 (1P のキー) / 1 (2P のキー)。1 人のときも、入っている側のキーだけ。</summary>
    public Result Move(int side, int dir)
    {
        double now = Env.Now;
        if (Find(side) is not { } c || c.DecidedAt >= 0 || Switching(now)) return Result.None;
        if (dir > 0 && c.Slot == 3)
        {
            if (_levels[3] <= 0 || _levels[4] <= 0) return Result.None;
            if (++c.Hits >= UraHitsNeeded)
            {
                SwitchUra(now);
            }
            return Result.Moved;
        }
        if (dir > 0 && _hidden && c.Slot >= 0 && c.Slot == Nearest(3))        // むずかしい (なければ、いちばん右の札) で、右のフチを 10 回
        {
            if (++c.Hits >= UraHitsNeeded)
            {
                ShowOni(c, now);
            }
            return Result.Moved;
        }
        if (dir < 0 && c.Slot == SlotBack && !PlayerSession.Ai)        // もどるで、左のフチを 10 回: 特殊演奏オプション (AIバトル演奏では、開かない)
        {
            if (++c.Hits < SpecialHitsNeeded) return Result.Moved;
            c.Hits = 0; return Result.Special;
        }
        c.Hits = 0;
        int s = c.Slot + dir;
        while (s <= 3 && s >= SlotBack && (!Has(s) || s == SlotOption && !OptionShown)) s += dir;       // ない難易度と、使えないオプションは、とばす
        if (s < SlotBack || s > 3) return Result.None;
        c.Slot = s; c.MovedAt = now;
        SetSymbol(c, now);
        return Result.Moved;
    }

    private void SwitchUra(double now)
    {
        _ura = !_ura; _uraAt = now; UraSwitched = true;
        foreach (var o in _cur) { o.Hits = 0; if (o.Slot == 3 && o.DecidedAt < 0) { SetSymbol(o, now); o.MovedAt = now + UraFrames / 60.0; } }     // 吹き出しは、切りかえが終わったときに、はずんで出る。もう決めた人は、カーソルもシンボルも、そのまま
    }
    private void ShowOni(Cur c, double now)
    {
        _hidden = false; _oniAt = now; _opener = c; OniAppeared = true;
        foreach (var o in _cur) o.Hits = 0;
        c.Slot = 3; c.MovedAt = c.SymAgain = now + OniFrames / 60.0; SetSymbol(c, now);         // 後ろの大きい鬼は、カーソルが移るときに、もう一度出る
    }
    /// <summary>Tab: かくれた鬼がいれば、出す (2 人のときは、まだ決めていない左の人のカーソルが、鬼に移る)。いなければ、おに ⇔ 裏。できなければ false。</summary>
    /// <param name="side">この人のカーソルを動かす (まだ決めていないとき)。</param>
    public bool Toggle(int side = -1)
    {
        double now = Env.Now;
        if (Switching(now) || (_cur.Find(c => c.Side == side && c.DecidedAt < 0) ?? _cur.Find(c => c.DecidedAt < 0)) is not { } first) return false;
        if (_hidden) { ShowOni(first, now); if (Game1.FrameLog) Console.WriteLine($"[tab] おにが出る {now:0.00}"); return true; }
        if (_levels[3] <= 0 || _levels[4] <= 0) return false;
        SwitchUra(now); if (Game1.FrameLog) Console.WriteLine($"[tab] 裏 {_ura} {now:0.00}"); return true;
    }

    /// <summary>おに ⇔ 裏 の切りかえが、いま始まった (読んだら、消すこと)。</summary>
    public bool UraSwitched;

    /// <summary>時間切れ: まだ決めていない人を、1 つ進める。もどる・オプションにいれば、右のフチを 1 回。札にいれば、決定。</summary>
    public Result TimeUp(int side)
    {
        if (_cur.Find(c => c.Side == side) is not { DecidedAt: < 0 } c) return Result.None;
        if (c.Slot < 0 && _levels.Length > 0 && Nearest(0) >= 0) return Move(side, +1);
        return c.Slot < 0 ? Result.None : Decide(side);
    }

    public Result Decide(int side)
    {
        double now = Env.Now;
        if (Find(side) is not { } c || c.DecidedAt >= 0 || Switching(now)) return Result.None;
        c.Hits = 0;
        if (c.Slot == SlotBack) return Result.Back;      // 相手が決めたあとでも、もどれる
        if (c.Slot == SlotOption) return CanOption(c) ? Result.Option : Result.None;
        c.DecidedAt = now; c.Course = Shown(c.Slot);
        return Result.Course;
    }

    /// <summary>この人のカーソルの側 (0 = 左、1 = 右)。</summary>
    public int SideOf(int side) => Find(side)?.Side ?? side;
    /// <summary>決めたコース (0〜4)。まだなら null。</summary>
    public int? CourseOf(int side) => _cur.Find(c => c.Side == side) is { DecidedAt: >= 0 } c ? c.Course : null;
    public bool AllDecided => _cur.TrueForAll(c => c.DecidedAt >= 0);
    public double LastDecidedAt { get { double t = -1; foreach (var c in _cur) t = Math.Max(t, c.DecidedAt); return t; } }

    // ---------------------------------------------------------------- 描画 (SpriteBatch は、呼ぶ側で Begin / End する)

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; double now = Env.Now, uf = UraFrame(now); bool sw = uf < UraFrames;
        double of = OniFrame(now); bool oni = of < OniFrames;
        foreach (var c in _cur) DrawSymbol(sb, c, now);
        if (_panel != null) sb.Draw(_panel, PanelPos, Color.White);
        sb.Draw(_title, new Vector2(960 - 580, 97), Color.White);
        foreach (var c in _cur) if (!(sw && c.Slot == 3 && c.DecidedAt < 0) && !(oni && c == _opener)) DrawFrame(sb, c, now);
        if ((_backLocked ? _a.BackOff : _a.Back) is { } back) sb.Draw(back, BackPos, Color.White);
        if (_a.Option != null && OptionShown) sb.Draw(_a.Option, OptionPos, Color.White);
        for (int i = 0; i < 4; i++) if (i == 3 && sw) DrawSwitch(sb, uf); else if (i == 3 && oni) DrawAppear(sb, of); else if (i != 3 || !_hidden) DrawCard(sb, i);
        bool together = _cur.Count == 2 && _cur[0].Slot == _cur[1].Slot;
        foreach (var c in _cur) if (!(sw && c.Slot == 3 && c.DecidedAt < 0) && !(oni && c == _opener)) DrawBalloon(sb, c, now, together);
        DrawGuide(ctx, GuidePos, Env.Now - _start);
    }

    private static Vector2 CardPos(int slot) => Card0 + new Vector2(CardPitch * slot, 0);
    private static float CenterX(int slot) => slot == SlotBack ? BackPos.X + 64 : slot == SlotOption ? OptionPos.X + 64 : CardPos(slot).X + CardW / 2;

    // 1P / 2P の吹き出し。動いたときは、3 コマで 10px しずんで、3 コマでもどる
    private void DrawBalloon(SpriteBatch sb, Cur c, double now, bool together)
    {
        if (_a.Cursor == null) return;
        double f = (now - c.MovedAt) * 60;
        float dy = f < 0 || f >= 6 ? 0 : (float)(10 * (1 - Math.Abs(f - 3) / 3));
        int h = _a.Cursor.Height / 3, row = c.Side == 0 ? 0 : _cur.Count == 2 ? 1 : 2;
        float x = CenterX(c.Slot) + (together ? c.Side == 0 ? -BalloonSplit : BalloonSplit : 0) - _a.Cursor.Width / 2f;
        sb.Draw(_a.Cursor, new Vector2(x, BalloonY + dy), new Rectangle(0, row * h, _a.Cursor.Width, h), Color.White);
    }

    // 黄色い枠。決めたときは、5 コマで白くなり、5 コマでもどるのを、2 回。そのあと、12 コマでフェードして消える
    private void DrawFrame(SpriteBatch sb, Cur c, double now)
    {
        double df = c.DecidedAt < 0 ? -1 : (now - c.DecidedAt) * 60;
        float white = df < 0 || df >= 20 ? 0 : (float)(1 - Math.Abs(df % 10 - 5) / 5);
        float glow = 0.5f + 0.25f * (float)Math.Cos((now - c.MovedAt) * 2 * Math.PI / 1.2);          // 選曲のバーの光と、同じ
        float fa = df < 20 ? 1f : (float)Math.Clamp(1 - (df - 20) / 12, 0, 1);
        if (fa <= 0) return;
        if (c.Slot >= 0)
        {
            if (_a.CourseEffect is not { } t) return;
            int w = t.Width / 3; var pos = new Vector2(CenterX(c.Slot) - w / 2f, Card0.Y + CardH / 2 - 0.5f - 200);
            sb.Draw(t, pos, new Rectangle(w, 0, w, t.Height), Color.White * (glow * fa));
            sb.Draw(t, pos, new Rectangle(0, 0, w, t.Height), Color.White * fa);
            if (white > 0) sb.Draw(t, pos, new Rectangle(w * 2, 0, w, t.Height), Color.White * white);
        }
        else if (_a.ButtonEffect is { } b)
        {
            int w = b.Width / 2; var pos = new Vector2(CenterX(c.Slot) - w / 2f, BackPos.Y + 64 - b.Height / 2f);
            sb.Draw(b, pos, new Rectangle(w, 0, w, b.Height), Color.White * glow);
            sb.Draw(b, pos, new Rectangle(0, 0, w, b.Height), Color.White);
        }
    }

    private void DrawCard(SpriteBatch sb, int slot)
    {
        int d = Shown(slot); var pos = CardPos(slot);
        bool has = _levels[d] > 0;
        var card = has ? _a.Card[d] : _a.CardGray[d];
        if (card != null) sb.Draw(card, pos, Color.White);
        if (has) DrawInfo(sb, slot, d, 1f);
        else sb.Draw(_nameGray[slot], pos + new Vector2(CardW / 2 - 110, NameDy - 30), Color.White);         // ない難易度: 札と文字をグレーにして、★とレベルは出さない
    }

    // 札の上の、王冠・名前・★とレベル・★のゲージ
    private void DrawInfo(SpriteBatch sb, int slot, int d, float alpha)
    {
        var pos = CardPos(slot); var col = Color.White * alpha; int lv = _levels[d];
        for (int i = 0; i < _cur.Count; i++)         // 王冠 (なければ、空の王冠) と、その内側にスコアランク。2 人なら、2P の分は、左右を逆にして、札の右に
        {
            int s = _cur[i].Side; float x = i == 0 ? MarkX : CardW - MarkX - 40, step = i == 0 ? MarkStep : -MarkStep;
            if (PlayerSession.Sides[s] is not { Card: true }) continue;       // ゲストには、空の王冠も出さない
            if (_a.Crown[_crown[s, d]] is { } cr) sb.Draw(cr, pos + new Vector2(x, MarkY), col);
            if (_rank[s, d] >= 0 && _a.Rank[_rank[s, d]] is { } rk) sb.Draw(rk, pos + new Vector2(x + step, MarkY), col);
        }
        sb.Draw(_name[slot], pos + new Vector2(CardW / 2 - 110, NameDy - 30), col);
        if (_a.Level is { } t)
        {
            int w = t.Width / 12;
            sb.Draw(t, pos + new Vector2(59, 246), new Rectangle(0, 0, w, t.Height), col);
            sb.Draw(t, pos + new Vector2(95, 246), new Rectangle(w * Math.Min(lv, 11), 0, w, t.Height), col);
        }
        if (_branch?[d] == true)
        {
            if (_a.Branch != null) sb.Draw(_a.Branch, pos + BranchPos, col);
            sb.Draw(_branchText, pos + BranchTextCenter - new Vector2(60, 20), col);
        }
        if (_a.StarBg != null) sb.Draw(_a.StarBg, pos + new Vector2(13, 283), col);
        if (_a.Star != null) for (int k = 0; k < Math.Min(10, lv); k++) sb.Draw(_a.Star, pos + new Vector2(19 + 15 * k, 283), col);
    }

    // おに ⇔ 裏: 文字が消える → 絵が 2 倍に → 渦が 2 回転する間に、面が裏返る → 縮んで、白く光る
    private void DrawSwitch(SpriteBatch sb, double f)
    {
        int to = _ura ? 1 : 0, from = 1 - to;
        var pos = CardPos(3); var ic = pos + IconCenter;
        float cu = f < ColorAt - 1 ? 0 : Tab(ColorU, f - ColorAt);
        if (_a.Card[3 + from] is { } c0 && cu < 1) sb.Draw(c0, pos, Color.White);
        if (_a.Card[3 + to] is { } c1 && cu > 0) sb.Draw(c1, pos, Color.White * cu);
        if (f < 10) DrawInfo(sb, 3, 3 + from, (float)(1 - f / 10));
        float ti = (float)Math.Clamp((f - TextInAt) / 10, 0, 1);

        if (f >= GrowAt && f < ShrinkAt + Shrink.Length)
        {
            float s = f < ShrinkAt ? Tab(Grow, f - GrowAt) : Tab(Shrink, f - ShrinkAt);
            Center(sb, _a.Ring, ic, s, s, 0, 1f);
            float rot = MathHelper.ToRadians(Tab(Spin, f - SpinAt));
            if (cu < 1) Center(sb, _a.Inner[from], ic, s, s, rot, 1f);
            if (cu > 0) Center(sb, _a.Inner[to], ic, s, s, rot, cu);
            Center(sb, _a.Face[f < FaceAt + 4 ? from : to], ic, s * Tab(FaceW, f - FaceAt), s, 0, 1f);
        }
        if (ti > 0) DrawInfo(sb, 3, 3 + to, ti);
        if (f >= FlashAt - 1)
        {
            float w = f < FlashAt ? (float)(f - FlashAt + 1) * 0.62f : f < FlashAt + 1 ? 0.62f + (float)(f - FlashAt) * 0.18f : (float)Math.Min(0.8, (UraFrames - f) * 0.041);
            float hs = 0.5f + 0.17f * (float)Math.Clamp((f - FlashAt) / 5, 0, 1);           // 光は、絵より少し大きく広がる
            sb.End(); Gfx.Begin(sb, additive: true);
            if (_a.CardWhite[3 + to] is { } cw) sb.Draw(cw, pos, Color.White * (w * 0.13f));
            Center(sb, _a.IconWhite[to], ic, hs, hs, 0, w * 0.35f);
            Center(sb, _a.IconWhite[to], ic, 0.5f, 0.5f, 0, w);
            sb.End(); Gfx.Begin(sb);
        }
    }

    // かくれていた鬼が出てくる
    private void DrawAppear(SpriteBatch sb, double f)
    {
        int o = _ura ? 1 : 0; var pos = CardPos(3); var ic = pos + IconCenter;
        if (f < OniCardAt)
        {
            if (f >= 1 && f < 1 + WhirlS.Length)
            {
                int k = 1; while (k < WhirlTurn.Length - 1 && WhirlTurn[k].F < f) k++;
                var (f0, d0) = WhirlTurn[k - 1]; var (f1, d1) = WhirlTurn[k]; float s = Tab(WhirlS, f - 1);
                Center(sb, _a.Whirl, ic, s, s, MathHelper.ToRadians(MathHelper.Lerp(d0, d1, (float)((f - f0) / (f1 - f0)))), Tab(WhirlA, f - 1));
            }
            if (f >= OniIconAt)
            {
                float s = f < OniShrinkAt ? Tab(OniS, f - OniIconAt) : Tab(OniShrink, f - OniShrinkAt), l = Tab(OniLight, f - OniIconAt);
                if (_a.Icon[o] is { } t) sb.Draw(t, ic, null, new Color(l, l, l, 1f), 0, new Vector2(t.Width / 2f, t.Height / 2f), s, SpriteEffects.None, 0f);
            }
            return;
        }
        DrawCard(sb, 3);
        float g = Tab(OniGlow, f - OniCardAt) / 255f, b = Tab(OniGlowBlack, f - OniCardAt) / 255f;
        if (g <= 0) return;
        float ghost = 0.5f + 0.045f * (float)Math.Clamp((f - OniCardAt) / 8, 0, 1);
        sb.End(); Gfx.Begin(sb, additive: true);
        if (_a.CardPale[3 + o] is { } pale) sb.Draw(pale, pos, Color.White * Math.Min(0.3f, g * 1.35f));       // 白っぽいところほど、強く光る
        if (_a.CardFlat[3 + o] is { } flat) sb.Draw(flat, pos, Color.White * b);
        if (_a.CardWhite[3 + o] is { } cw) sb.Draw(cw, pos, Color.White * Math.Max(0, g * 0.92f - b));
        sb.End(); Gfx.Begin(sb);
        Center(sb, _a.Icon[o], ic, ghost, ghost, 0, 0.35f * (float)Math.Clamp((75 - f) / 20, 0, 1));                          // 鬼の絵の、少し大きい、うすい写し
    }

    private static void Center(SpriteBatch sb, Texture2D? t, Vector2 at, float sx, float sy, float rot, float alpha)
    {
        if (t == null || sx <= 0.002f || alpha <= 0.002f) return;
        sb.Draw(t, at, null, Color.White * alpha, rot, new Vector2(t.Width / 2f, t.Height / 2f), new Vector2(sx, sy), SpriteEffects.None, 0f);
    }

    // 後ろの大きいマーク: 12 コマで下から上へ伸びて出て、24 コマ目に落ちつく。決めたときは、伸びながら白く光り、白いふちが残った、はっきりした色で止まる
    private void DrawSymbol(SpriteBatch sb, Cur c, double now)
    {
        if (c.SymDiff < 0 || _a.Symbol[c.SymDiff] is not { } t) return;
        if (c.SymAgain >= 0 && now >= c.SymAgain) { c.SymAt = c.SymAgain; c.SymAgain = -1; }
        double f = (now - c.SymAt) * 60;
        float u = (float)(1 - Math.Pow(1 - Math.Clamp(f / 12, 0, 1), 2)), v = (float)Math.Pow(Math.Clamp((f - 13) / 11, 0, 1), 2);
        float dy = f < 13 ? 150 - 226 * u : -76 * (1 - v), st = f < 13 ? u : 1 - v, alpha = SymbolAlpha * (float)Math.Clamp(f / 11, 0, 1), white = 0, under = 0;
        if (c.DecidedAt >= 0)
        {
            double df = (now - c.DecidedAt) * 60;
            float p = df < 10 ? (float)(1 - Math.Pow(1 - df / 10, 2)) : (float)Math.Clamp(1 - (df - 10) / 20, 0, 1);
            white = df < 10 ? (float)(df / 10) : (float)Math.Clamp(1 - (df - 10) / 20, 0, 1);
            under = (float)Math.Clamp(df / 10, 0, 1); alpha = MathHelper.Lerp(alpha, 1f, under);
            dy -= 57 * p; st += 0.75f * p;
        }
        int h = t.Height / 2; float cx = c.Side == 0 ? SymbolCx : Gfx.W - SymbolCx;
        var scale = new Vector2(1 - 0.03f * st, 1 + 0.1f * st); var origin = new Vector2(t.Width / 2f, SymbolSrcTop); var at = new Vector2(cx, SymbolTop + dy);
        var wr = new Rectangle(0, h, t.Width, h);
        if (under > 0) sb.Draw(t, at, wr, Color.White * under, 0f, origin, scale, SpriteEffects.None, 0f);
        sb.Draw(t, at, new Rectangle(0, 0, t.Width, h), Color.White * alpha, 0f, origin, scale, SpriteEffects.None, 0f);
        if (white > 0) sb.Draw(t, at, wr, Color.White * (white * 0.8f), 0f, origin, scale, SpriteEffects.None, 0f);
    }

    // 下の操作ガイド (Small_01 の連番 + 「えらぶ」「決定」。Entry の名前入力と同じ画像)
    internal static void DrawGuide(GameContext ctx, Vector2 pos, double t0, bool flat = false)       // flat: 下の角が丸くない札 (窓の下にくっつける)
    {
        var seq = ImageSeq.Get(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "ControlGuide", flat ? "Small_00" : "Small_01"));
        if (seq.Frames == 0) return;
        seq.Draw(ctx.Sb, pos, t0, Color.White);
        var f = ctx.Fonts.Get(FontRole.Sub, 24);
        string[] t = { "えらぶ", "決定" }; float[] dx = { 131, 302 };
        for (int i = 0; i < 2; i++)
        {
            var sz = TextDraw.MeasureSpaced(f, t[i], FontRole.Sub);
            TextDraw.Spaced(ctx.Sb, f, FontRole.Sub, t[i], new Vector2(pos.X + dx[i] - sz.X / 2f, pos.Y + 47 - sz.Y / 2f), Color.Black);
        }
    }

    public void Dispose() { _title.Dispose(); _branchText.Dispose(); foreach (var t in _name) t.Dispose(); foreach (var t in _nameGray) t.Dispose(); }
}
