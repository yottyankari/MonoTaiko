using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 選曲画面 (作りはじめ)。ジャンルのフォルダのバーが、ぐるぐる回る。F/J (2P は V/N) で、フォルダを開くと、
/// バーが外側から順に画面の外へ出て、選んだフォルダが横に細くなって消え、曲のリストが、逆の動きで出る。
/// バーの広がり・スクロールは、Entry の ModeMenu と同じ動き。
/// </summary>
public sealed partial class SongSelectScene : IScene
{
    public string? DevName => "songselect";
    public double DevTime => Env.Now - _start;
    private readonly double _start = Env.Now;
    private const double BackFadeSec = 0.5;          // リザルトからもどったときの黒フェード (晴れる)。参考の動画から
    private double _clearSec = InFadeSec;
    private const double InFadeSec = 15 / 60.0;      // 入りの黒フェード (晴れる): Entry と同じ、15 フレーム
    private double _inFadeAt = -1;                    // 最初に描いた時刻 (画面を作る時間は、ふくめない)
    private double _clearAt = -1;                     // 黒フェードが晴れはじめた時刻。リザルトからもどるたびに、やりなおす
    private static readonly bool FadeLog = Environment.GetEnvironmentVariable("MT_FADELOG") == "1";

    // ---- 背景: 960x1080 を横に 3 枚つなげて、右から左へ、ゆっくり動かす。選んでいるバーが変わると、0.25 秒のフェードで、べつの背景へ ----
    private const float BgTile = 960, BgSpeed = 70f;       // 1 枚の幅 (px)、動く速さ (px/秒。「ゆっくり」とだけ聞いたので、見て決めた)
    private const double BgFadeSec = 0.25;
    private readonly Dictionary<string, Texture2D?> _bgs = new();
    private string _bgFrom = "0", _bgTo = "0";
    private double _bgAt = -10;

    // ---- バーの並び (参考画像から測った) ----
    private const float SelX = 493, SelTop = 382, SelH = 316;     // 選んでいるバーの、見える部分の左上と高さ
    private const float Pitch = 135f, GapSel = 33f;               // ふつうのバーの上下の間隔 / 選んでいるバーとのすきま
    private const float VisH = 128f, VisTop = 1f, ImgW = 938f, ImgH = 133f, VisW = 934f;   // 細いバー: 見える部分の高さ・画像の上からの位置・画像の大きさ・見える部分の幅 (画像の左から)
    private const float ShiftNear = 50f, ShiftFar = 40f;          // 横のずれ: 選んでいるバーのとなりは 50px、そこから外は 40px ずつ
    private const float Grow = SelH - VisH;                       // 広がると、増える高さ
    private const int Cap = 48;                                   // バー画像の、上下のそのまま使う部分 (まん中だけを伸ばす)

    // ---- フォルダを開く / 閉じる (外へ出る動き。曲のリストが出るときは、これを逆にまわす) ----
    private const double ExitStart = 0.10, Stagger = 0.04, SlideSec = 0.20;   // 外側のバーから、0.04 秒ずつおくれて、0.2 秒かけて、画面の外へ
    private const int MaxRing = 5;
    private const double TextFadeStart = 0.12, TextFadeSec = 0.20;            // 説明と bar_pop が、消える
    private const double FlashPeriod = 0.15, FlashCount = 2, FlashOnRatio = 0.6;   // 黄色い縁が、白く 2 回光る (ModeMenu・CreditBar と同じ)
    private const double FrameFadeAt = 0.30, FrameFadeSec = 0.15;             // そのあと、縁が、フェードで消える
    private const double NarrowSec = 0.20;                                    // 選んだバーが、overlay ごと、横に細くなって消える
    private static readonly double NarrowStart = ExitStart + Stagger * (MaxRing - 1) + SlideSec;
    private static readonly double TotalSec = NarrowStart + NarrowSec;

    private enum Kind { Folder, System, Back, Random, Song }
    private sealed class Item
    {
        public bool Special;       // 特集のフォルダ。Shop = どんメダルショップの季節。Season・Price = 店の中の曲の、季節と枚数
        public Kind Kind; public double OpenedAt; public string Title = "", Bar = "", Bg = "", Desc = ""; public string? Pop, Dir, Deco; public bool Sort, Dan; public bool[]? Branch; public string Genre = ""; public string? Wave, File; public double Demo; public bool Fav, Recent; public int[]? Levels; public List<LanSong>? Lan; public MyFolders.Entry? My; public int MySide; public string? Hash, Shop, Season; public int Price; public readonly int[] Crown = { -1, -1 }, Rank = { -1, -1 }, BestCourse = { -1, -1 }, Best = new int[2], BestUra = new int[2];      // Crown・Rank: [左, 右] の人の、王冠とスコアランクの絵の番号 (-1 = なし)。Best: 自己ベスト (表) の点数と、そのコース。BestUra: 裏の点数
    }

    // 文字の縁の色: 参考の画面のキャプチャから測ったもの (0 = 特集は、指定の色)
    private static readonly Dictionary<string, Color> EdgeColors = new()
    {
        ["0"] = Hex(0x5F0714), ["1"] = Hex(0x1C4544), ["2"] = Hex(0x8F3A19), ["3"] = Hex(0x881F59), ["4"] = Hex(0x273344),
        ["5"] = Hex(0x471F68), ["6"] = Hex(0x194B1A), ["7"] = Hex(0x812409), ["8"] = Hex(0x5E442F), ["9"] = Hex(0x1C4544),
        ["dan"] = Hex(0x00195C), ["diff_sort"] = Hex(0x691C2F), ["favorite"] = Hex(0x443701),
        ["shop_Spring"] = Hex(0x6E0326), ["shop_Summer"] = Hex(0x032781), ["shop_Fall"] = Hex(0x7B2103), ["shop_Winter"] = Hex(0x30335D),
        ["Back"] = Hex(0x473015), ["Random"] = Hex(0x4B3715),        // Random は、指定の色
    };
    private static Color Hex(int rgb) => new((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
    private static Color EdgeOf(string bar) => EdgeColors.TryGetValue(bar, out var c) ? c : Hex(0x1C4544);

    // ---- 動き (ModeMenu と同じ。「3 倍の速さ」の数字もそのまま) ----
    private const double MoveSec1 = 0.25 / 3, TextOutSec = 0.12 / 3, PopOutEndSec = 0.25 / 3, ShrinkSec = 0.15 / 3, ExpandSec = 0.2 / 3 / 0.4;
    private const double PopInSec = 0.12, TextInSec = 0.10;
    private const double ShrinkAt = MoveSec1, ExpandAt = MoveSec1 + ShrinkSec;

    // ぐるぐる回る、バーの列 (フォルダのリスト、曲のリスト)。
    // 動きは、バーごとではなく「場所 (選んでいるバーから k 番め)」ごとに持つ。項目の数が少なくても、同じバーが何度か並んで、画面が空かない。
    private const int R = 7;       // 選んでいるバーから、上下に、これだけ先まで (画面の外の分もふくむ)
    private sealed class Ring
    {
        public readonly Item[] Items;
        public int Sel;
        public readonly bool IsFolders;
        public double ChangedAt = -10;
        // 動きはじめのときの、各場所の位置・広がり・説明の濃さ・bar_pop の濃さ (添字 = k + R)
        public readonly Vector2[] FromC = new Vector2[2 * R + 1];
        public readonly float[] FromE = new float[2 * R + 1], FromT = new float[2 * R + 1], FromP = new float[2 * R + 1];
        public readonly Dictionary<int, RenderTarget2D> Title = new(), Desc = new();
        public int N => Items.Length;

        public Ring(Item[] items, int sel, bool isFolders = false)
        {
            Items = items; Sel = sel; IsFolders = isFolders;
            for (int k = -R; k <= R; k++) { int j = k + R; FromC[j] = Layout(k); FromE[j] = FromT[j] = FromP[j] = k == 0 ? 1 : 0; }
        }

        /// <summary>選んでいるバーから k 番めの場所に出る項目の番号。</summary>
        public int ItemAt(int k) => ((Sel + k) % N + N) % N;

        public void Current(double now, Vector2[] c, float[] e, float[] text, float[] pop)
        {
            double t = now - ChangedAt;
            float uMove = Lin(t / (ShrinkAt + ShrinkSec)), uShrink = Lin((t - ShrinkAt) / ShrinkSec), uExp = Lin((t - ExpandAt) / ExpandSec);
            for (int k = -R; k <= R; k++)
            {
                int j = k + R;
                float toE = k == 0 ? 1f : 0f;
                c[j] = Vector2.Lerp(FromC[j], Layout(k), uMove);
                bool closing = toE < FromE[j] || (toE == 0 && (FromT[j] > 0 || FromP[j] > 0)), opening = !closing && toE > FromE[j];
                e[j] = closing ? FromE[j] + (toE - FromE[j]) * uShrink : opening ? FromE[j] + (toE - FromE[j]) * uExp : FromE[j];
                double to = t - ExpandAt;
                text[j] = closing ? FromT[j] * (1f - Lin(t / TextOutSec)) : opening ? Lin((to - 0.8 * ExpandSec) / TextInSec) : toE;
                pop[j] = closing ? FromP[j] * (1f - Lin((t - TextOutSec) / (PopOutEndSec - TextOutSec))) : opening ? Lin((to - 0.6 * ExpandSec) / PopInSec) : toE;
            }
        }

        /// <summary>+1 = 下 (バーは、ひとつ上へ)、-1 = 上。</summary>
        public bool Move(int delta, double now)
        {
            if (N < 1) return false;        // 1 つだけでも、同じバーが並んで、動ける
            int m = 2 * R + 1;
            var cc = new Vector2[m]; var ee = new float[m]; var tt = new float[m]; var pq = new float[m];
            Current(now, cc, ee, tt, pq);
            var nc = new Vector2[m]; var ne = new float[m]; var nt = new float[m]; var np = new float[m];
            for (int k = -R; k <= R; k++)
            {
                int j = k + R, ko = k + delta;        // いま k 番めに来るバーは、動く前は ko 番めにいた
                if (Math.Abs(ko) <= R) { nc[j] = cc[ko + R]; ne[j] = ee[ko + R]; nt[j] = tt[ko + R]; np[j] = pq[ko + R]; }
                else { nc[j] = Layout(ko); ne[j] = nt[j] = np[j] = 0; }     // 画面の外から、入ってくる
            }
            Array.Copy(nc, FromC, m); Array.Copy(ne, FromE, m); Array.Copy(nt, FromT, m); Array.Copy(np, FromP, m);
            Sel = ((Sel + delta) % N + N) % N; ChangedAt = now;
            return true;
        }

        /// <summary>7 曲スキップ: 並びは、いっぺんに delta だけ入れかわって、動くのは、ふつうの 1 つ分だけ (録画から)。</summary>
        public bool Skip(int delta, double now)
        {
            if (N < 1) return false;
            int m = 2 * R + 1, d = Math.Sign(delta);
            var cc = new Vector2[m]; var ee = new float[m]; var tt = new float[m]; var pq = new float[m];
            Current(now, cc, ee, tt, pq);
            for (int k = -R; k <= R; k++)
            {
                int j = k + R, ko = k + d;
                FromC[j] = Layout(ko); FromT[j] = FromP[j] = 0;        // 中身は別の曲になるので、説明は消えたところから
                FromE[j] = Math.Abs(ko) <= R ? ee[ko + R] : 0;        // 開いていたバーは、そこから閉じる
            }
            Sel = ((Sel + delta) % N + N) % N; ChangedAt = now;
            return true;
        }

        public void Dispose()
        {
            foreach (var t in Title.Values) t.Dispose();
            foreach (var t in Desc.Values) t.Dispose();
            Title.Clear(); Desc.Clear();
        }
    }

    private static float Lin(double u) => (float)Math.Clamp(u, 0, 1);

    // k = 選んでいるバーからの位置 (上が負)。バーの中心。
    private static Vector2 Layout(int k)
    {
        if (k == 0) return new Vector2(SelX + VisW / 2f, SelTop + SelH / 2f);
        float top = k < 0 ? SelTop - GapSel - VisH + (k + 1) * Pitch : SelTop + SelH + GapSel + (k - 1) * Pitch;
        int n = Math.Abs(k);
        float dx = ShiftNear + ShiftFar * (n - 1);
        return new Vector2(SelX + VisW / 2f + (k < 0 ? -dx : dx), top + VisH / 2f);
    }

    // SongFlash: 曲を決めた光 → ToDiff: バーが消えて、難易度の画面が出る → Diff → ToBars: もどる
    private enum Phase { Idle, Exiting, Entering, SongFlash, ToDiff, Diff, ToBars, Leaving, Rolling, Sorting }
    private const double SwapFadeSec = 0.2;           // バー ⇔ 難易度の画面: 片方が 0.2 秒で消えて、もう片方が 0.2 秒で出る (仮)
    private DiffSelect? _diff;
    private readonly DiffAssets _diffAssets;
    private readonly DiffSort? _sort; private List<SongLibrary.SongInfo> _sortSongs = new();       // 「むずかしさからえらぶ」の板と、それで選んだ曲
    private readonly RenderTarget2D _fadeRt;           // フェードの間だけ使う、1 枚の絵 (重なりが透けないように)
    private readonly float[]? _startVoice, _diffVoice, _songStart; private bool _startVoicePlayed;
    private bool _songStartPlayed;
    private readonly float[]? _uraVoice;
    private readonly float[]? _oniVoice; private bool _oniOpen;       // _oniOpen: ゲストが鬼を出した。2 曲目・3 曲目でも、はじめから出ている
    // ---- タイマー: _timerFrom 秒から、_timerAt に数えはじめる。_timerStop 以上なら、そこで止まっている ----
    private double _timerAt = -1, _timerStop = -1; private int _timerFrom = TimerSec;
    private const int ShortSec = 20;                   // 残りがこれより少ないときに難易度の画面へ行くと、この秒数にもどす
    private bool _shortUsed;                           // もう 1 度、20 秒にもどした (次からは、「もどる」が使えない)
    private bool _timeUpDecide;                        // 時間切れで曲が決まった (「もどる」は使えない)
    private double _autoAt = -1;                       // 時間切れのあと、つぎに自動で動く時刻
    private const double AutoStepSec = 0.15;           // 自動で動く間かく (仮)
    private const double LeaveSec = 2.55;              // みんなが決めてから、幕が閉じはじめるまで (参考の連番の時刻から)
    private double TimerElapsed(double now) => _timerAt < 0 ? 0 : (_timerStop >= 0 ? _timerStop : now) - _timerAt;
    private int TimerValue(double now) => Math.Max(0, _timerFrom - (int)TimerElapsed(now));
    private Phase _phase = Phase.Idle;
    private double _phaseAt;
    private Ring _cur;
    private Ring? _next;
    private Item[] _folderItems;      // フォルダのリスト (曲のリストの、あとにも、つながる)
    private int _openIdx;                      // いま開いているフォルダ
    private LoopBgm? _bgm; private bool _bgmStarted;
    private readonly CoinPrompt _coin;          // 画面の下の「{n}コイン」(1 枚以上入っているときだけ)
    private readonly TimerDisplay _timer;       // 右上のタイマー (Entry と同じ)
    private readonly ReaderStatus _reader;       // 右上の QR (選曲画面は、札と IC は出さない)
    private int _songNo = 1;       // このプレイの、何曲目か
    private readonly Dictionary<int, int> _resume = new();     // フォルダごとの、つぎに開くときの位置 (閉じた「とじる」の 1 つ次か、遊んだ曲)
    private readonly PlayerHud _hud;       // 左上のガイド・ScoreBoard・ネームプレート (Entry と同じ)
    private readonly Texture2D? _countTex;       // 曲数 ("3曲目 / 3曲") の背景
    private readonly Texture2D?[] _diffTex = new Texture2D?[5];       // diff/0..4.png (かんたん・ふつう・むずかしい・おに・裏)
    private readonly Texture2D?[] _diffNum = new Texture2D?[11];      // diff/num/0..10.png (0 = "1" 〜 9 = "10"、10 = "10+")
    private readonly RenderTarget2D[] _diffLabel = new RenderTarget2D[4];
    private static readonly string[] DiffNames = { "かんたん", "ふつう", "むずかしい", "おに" };
    private const float DiffBranchX = 3f, DiffBranchY = 5f;      // 参考の画像にアイコンを当てはめて測った
    private const float DiffX = -365f, DiffY = 27f, DiffPitch = 182f, DiffNumX = 129f, DiffNumY = 24f, DiffLabelCx = 50f, DiffLabelCy = 73f;
    private const int TimerSec = 100, TimerRedAt = 9;
    private const double TimerLightSec = 0.5;

    private readonly Dictionary<string, Texture2D?> _barTex = new(), _popTex = new();
    private Texture2D? _shadow, _overlay, _selected;
    private readonly string _dir = Path.Combine(Env.Default, "graphics", "02.SongSelect");

    private readonly float[]? _ka = Sfx.Load(Path.Combine(Env.Default, "sounds", "Taiko", "0", "ka.ogg"));
    private readonly OptionAssets _optionAssets; private readonly OptionPanel[] _option = new OptionPanel[2], _special = new OptionPanel[2];       // _special: 特殊演奏オプション
    private readonly float[]? _dong = Sfx.Load(Path.Combine(Env.Default, "sounds", "Taiko", "0", "dong.ogg"));

    private readonly AiSelectView? _ai; private (string? File, int Course, int Score) _aiBest;       // AIバトル演奏 (ふつうの演奏は null)
    /// <param name="home">LAN 対戦の選曲のとき: 終わったらもどる、もとの選曲画面 (LanMatch.Begin のあとで作る)。</param>
    public SongSelectScene(GameContext ctx, SongSelectScene? home = null)
    {
        _home = home; _lan = home != null ? LanMatch.Current : null; _devKeys = ParseKeys(_lan != null ? "MT_LANKEYS" : "MT_SSKEYS");
        if (!_dev2P && Environment.GetEnvironmentVariable("MT_2P") is { } p2) { _dev2P = true; if (p2.EndsWith("right")) PlayerSession.Sides[0] = null; if (p2 is "cards" or "one") PlayerSession.Sides[0] = new SideInfo(true, "カード1", 4, 0, 98); if (p2 != "one") PlayerSession.Sides[1] ??= p2.StartsWith("card") ? new SideInfo(true, "カード", 4, 0, 99) : new SideInfo(false, PlayerNames.Guest2P, 0, 1); }      // 開発用: 右側にも、人がいることにする (card = カードの人、cards = 2 人ともカード、one = 左の 1 人だけがカード)
        PlayerSession.SeatForAi(); Rewards.Reload(); _folderItems = BuildFolders(_lan);
        _cur = new Ring(_folderItems, 0, true);
        _bgm = LoopBgm.Prepare("SongSelect");     // SongSelect_in → SongSelect_loop
        _coin = new CoinPrompt(ctx, creditOnly: true);
        _timer = new TimerDisplay(ctx.Gd);
        _reader = new ReaderStatus(ctx.Gd);
        EnsoDev.KeyAt();
        for (int i = 0; i < 2; i++) if (PlayerSession.Sides[i] is { Card: true, CardNo: > 0 } fs) _fav[i] = new Favorites(fs.CardNo);
        _hud = new PlayerHud(ctx); SetMarks(Array.Empty<Item>());
        if (PlayerSession.Ai) { PlayerSession.RollAiCondition(); _ai = new AiSelectView(ctx); _hud.VanishRing = _ai.DrawVanish; _hud.BestInstead = (sb, s) => _ai.DrawBest(sb, _hud, s, _aiBest.File, _aiBest.Course, _aiBest.Score); }
        _diffAssets = new DiffAssets(ctx.Gd, Path.Combine(_dir, "diffselect"));
        _optionAssets = new OptionAssets(ctx.Gd, Path.Combine(_dir, "option"));
        OptionIcons.Load(ctx.Gd);
        for (int i = 0; i < 2; i++) { _option[i] = new OptionPanel(i, _optionAssets, PlayerSession.Options[i], Sfx.Play, _dong, _ka); _special[i] = new OptionPanel(i, _optionAssets, PlayerSession.Options[i], Sfx.Play, _dong, _ka, special: true); }
        _fadeRt = new RenderTarget2D(ctx.Gd, Gfx.W, Gfx.H);
        if (Array.Exists(_folderItems, x => x.Sort)) _sort = new DiffSort(ctx.Gd, Path.Combine(_dir, "diff_sort"));
        _rainbow = new Rainbow(ctx.Gd);
        ImageSeq.Get(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "ControlGuide", "Small_01"));
        string vd = Path.Combine(Env.Default, "sounds", "songselect");
        _startVoice = Sfx.Load(Path.Combine(vd, "genrevoice", "start.ogg")); _diffVoice = Sfx.Load(Path.Combine(vd, "select_difficulty.ogg")); _songStart = Sfx.Load(Path.Combine(vd, "songstart.ogg"));
        _uraVoice = Sfx.Load(Path.Combine(vd, "ura_appeared.wav")); _oniVoice = Sfx.Load(Path.Combine(vd, "oni_appeared.wav"));
        if (int.TryParse(Environment.GetEnvironmentVariable("MT_TIMER"), out int ts)) _timerFrom = ts;       // 開発用: タイマーの最初の秒数
        if (int.TryParse(Environment.GetEnvironmentVariable("MT_SONGNO"), out int sn) && _lan == null) { _songNo = sn; PlayerSession.LastCourse[0] ??= 3; }       // 開発用: 何曲目か
        for (int i = 0; i < _crownTex.Length; i++) _crownTex[i] = Mark("crown", i);
        for (int i = 0; i < _rankTex.Length; i++) _rankTex[i] = Mark("scorerank", i);
        Texture2D? Mark(string dir, int i) { var p = Path.Combine(_dir, dir, i + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
        for (int d = 0; d < _diffTex.Length; d++) { var dp = Path.Combine(_dir, "diff", d + ".png"); if (Skin.Exists(dp)) _diffTex[d] = Gfx.LoadTexture(ctx.Gd, dp); }
        for (int d = 0; d <= 10; d++) { var dp = Path.Combine(_dir, "diff", "num", d + ".png"); if (Skin.Exists(dp)) _diffNum[d] = Gfx.LoadTexture(ctx.Gd, dp); }
        for (int d = 0; d < 4; d++) _diffLabel[d] = MakeDiffLabel(ctx, DiffNames[d]);
        { var cp = Path.Combine(Env.Default, "graphics", "99.global", "SongCount.png"); if (Skin.Exists(cp)) _countTex = Gfx.LoadTexture(ctx.Gd, cp); }
        string bd = Path.Combine(_dir, "bar", "bar");
        string sh = Path.Combine(bd, "shadow.png"), ov = Path.Combine(bd, "Overlay.png"), se = Path.Combine(bd, "Selected.png");
        if (Skin.Exists(sh)) _shadow = Gfx.LoadTexture(ctx.Gd, sh);
        if (Skin.Exists(ov)) _overlay = Gfx.LoadTexture(ctx.Gd, ov);
        if (Skin.Exists(se)) _selected = Gfx.LoadTexture(ctx.Gd, se);
        _ctxGd = ctx.Gd;
        SongLoading.Preload(ctx.Gd);
        // バー・bar_pop・背景は、最初に全部読んでおく (使うときに、ファイルを読んで、カクッとならないように)
        PreloadAll(_barTex, Path.Combine(_dir, "bar", "bar"));
        foreach (var it in _folderItems) DecoTex(DecoOf(it));
        PreloadAll(_popTex, Path.Combine(_dir, "bar", "bar_pop"));
        PreloadAll(_bgs, Path.Combine(_dir, "Background"));
        _bgFrom = _bgTo = _cur.Items[_cur.Sel].Bg;
        _hud.FinishLoop();
    }
    private readonly GraphicsDevice _ctxGd;
    private void PreloadAll(Dictionary<string, Texture2D?> cache, string dir)
    {
        if (!Skin.DirExists(dir)) return;
        foreach (var p in Skin.GetFiles(dir, "*.png")) Load(cache, p, Path.GetFileNameWithoutExtension(p));
    }

    private Texture2D? Load(Dictionary<string, Texture2D?> cache, string path, string key)
    {
        if (cache.TryGetValue(key, out var t)) return t;
        t = Skin.Exists(path) ? Gfx.LoadTexture(_ctxGd, path) : null;
        cache[key] = t;
        return t;
    }
    private Texture2D? BarTex(string name) => Load(_barTex, Path.Combine(_dir, "bar", "bar", name + ".png"), name);
    private const float DecoX = 7, DecoY = 12;       // 飾りの左上: バーの見える部分から (参考の画面に素材を重ねて、4 つの季節で測った)
    private readonly Dictionary<string, Texture2D?> _decoTex = new();
    private static string? DecoOf(Item it) => it.Deco ?? (it.Kind == Kind.Folder && (it.Special || it.Title.Contains("特集")) ? "decoration" : null);       // 特集のフォルダの飾り (中の曲には付けない。仮)
    private Texture2D? DecoTex(string? name) => name == null ? null : Load(_decoTex, Path.Combine(_dir, "bar", "bar_decoration", name + ".png"), name);
    private Texture2D? PopTex(string? name) => name == null ? null : Load(_popTex, Path.Combine(_dir, "bar", "bar_pop", name + ".png"), name);
    private Texture2D? BgTex(string name) => Load(_bgs, Path.Combine(_dir, "Background", name + ".png"), name);

    // ---- フォルダのリスト: songs の box.def の順 + 決まったフォルダ ----
    private static Item[] BuildFolders(LanMatch? lan)
    {
        var items = new List<Item>();
        if (lan != null)       // LAN 対戦: 2 人の曲を合わせた、ジャンルのフォルダだけ
        {
            foreach (var f in lan.Folders) { string no = SongLibrary.GenreNumber(f.Genre); items.Add(new Item { Kind = Kind.Folder, Title = f.Title, Bar = no, Bg = no, Desc = f.Desc, Pop = no, Genre = f.Genre, Lan = f.Songs }); }
            if (items.Count > 0) return items.ToArray();
        }
        foreach (var f in SongLibrary.LoadFolders())
        {
            string no = SongLibrary.GenreNumber(f.Genre);
            items.Add(new Item { Kind = Kind.Folder, Title = f.Title, Bar = no, Bg = no, Desc = f.Explanation, Pop = no, Dir = f.Dir, Genre = f.Genre, Special = f.Special });
        }
        if (items.Count == 0)      // box.def が 1 つもないとき: 仮のジャンル
        {
            (string T, string B)[] g = { ("ポップス", "1"), ("キッズ", "2"), ("アニメ", "3"), ("ボーカロイド", "4"), ("ゲームミュージック", "5"), ("バラエティ", "6"), ("ナムコオリジナル", "7"), ("クラシック", "8") };
            foreach (var (t, b) in g) items.Add(new Item { Kind = Kind.System, Title = t, Bar = b, Bg = b, Pop = b, Desc = t + "の曲をあつめたよ!" });
        }
        if (!Array.Exists(PlayerSession.Sides, p => p is { Card: true })) return items.ToArray();       // ゲストだけなら、ジャンルのフォルダだけ (1 人でもカードの人がいれば、全部出す。仮)
        // ユーザーに聞いた順: ... → むずかしさから選ぶ → お気に入り → (マイフォルダ。仮) → 最近あそんだ曲 → 段位道場の課題曲 → どんメダルショップ
        items.Add(new Item { Kind = Kind.System, Title = "むずかしさからえらぶ", Bar = "diff_sort", Bg = "diff_sort", Pop = "diff_sort", Desc = "特定のむずかしさや★の数の\n曲だけをえらべるよ", Sort = true });
        items.Add(new Item { Kind = Kind.System, Title = "お気に入り", Bar = "favorite", Bg = "favorite", Pop = "favorite", Desc = "お気に入りの曲があそべるよ!", Fav = true });
        for (int s = 0; s < 2; s++) if (PlayerSession.Sides[s] is { Card: true, CardNo: > 0 } who) foreach (var m in new MyFolders(who.CardNo).List) items.Add(new Item { Kind = Kind.System, Title = m.Name, Bar = "9", Bg = "9", Desc = m.Query, My = m, MySide = s });       // マイフォルダ (色は仮)
        items.Add(new Item { Kind = Kind.System, Title = "最近あそんだ曲", Bar = "9", Bg = "9", Pop = "9", Desc = "最近あそんだ曲があそべるよ!", Recent = true });
        if (SongLibrary.HasDan()) items.Add(new Item { Kind = Kind.System, Title = "段位道場の課題曲", Bar = "dan", Bg = "dan", Pop = "dan", Desc = "段位道場の課題曲があそべるよ!", Dan = true });
        foreach (var (key, name) in DonMedal.Shops())
            items.Add(new Item { Kind = Kind.System, Title = $"どんメダルショップ【{name}】", Bar = "shop_" + key, Bg = "shop", Pop = "shop", Deco = key, Shop = key, Desc = $"どんメダル【{name}】をあつめて\n楽曲をゲットしよう!" });
        return items.ToArray();
    }

    // ---- 曲のリスト: とじる → 7 曲 → とじる → 6 曲 → ランダム選曲 → (くりかえし) ----
    // ---- お気に入り (アカウントごと)。[左, 右]。ゲストと、いない側は null ----
    private readonly Favorites?[] _fav = new Favorites?[2];
    // フォルダに出す曲: 1P の人の曲、2P の人の曲の順。同じ曲は 1 つ
    private List<string> FavFiles()
    {
        var l = new List<string>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in _fav) if (v != null) foreach (var f in v.Files()) if (seen.Add(f)) l.Add(f);
        return l;
    }
    // 最近あそんだ曲 (アカウントごと)。並べかたは、お気に入りと同じ (2 人なら 1P → 2P の順。仮)
    private List<string>? _recentFiles;            // 演奏からもどったら、読み直す
    private List<string> RecentFiles()
    {
        if (_recentFiles != null) return _recentFiles;
        var l = new List<string>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in PlayerSession.Sides) if (p is { Card: true, CardNo: > 0 }) foreach (var f in RecentSongs.Files(p.CardNo)) if (seen.Add(f)) l.Add(f);
        return _recentFiles = l;
    }
    // 段位道場の課題曲。隠し曲は、その段位に合格していれば出す (2 人なら、どちらかが合格していれば。仮)
    private List<string>? _danFiles;
    private List<string> DanFiles()
    {
        if (_danFiles != null) return _danFiles;
        var recs = new List<DanRecords>(); foreach (var p in PlayerSession.Sides) if (p is { Card: true, CardNo: > 0 }) recs.Add(new DanRecords(p.CardNo));
        return _danFiles = SongLibrary.DanSongs(d => recs.Exists(r => r.Get(d) is { Mark: > 0 })).ConvertAll(x => x.File);
    }
    // むずかしさからえらぶの中の曲は、もとのジャンルの色 (お気に入りと最近あそんだ曲は、そのフォルダの色)
    private string GenreBar(string file, string def)
    {
        foreach (var f in _folderItems) if (f.Dir != null && file.StartsWith(Path.GetFullPath(f.Dir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return f.Bar;
        return def;
    }
    private bool CanOpen(Item it) => it.Lan != null || (it.Shop != null ? Goods(it.Shop).Count > 0 : it.Fav ? FavFiles().Count > 0 : it.Recent ? RecentFiles().Count > 0 : it.Dan ? DanFiles().Count > 0 : it.My != null ? MySongs(it).Count > 0 : it.Kind == Kind.Folder && it.Dir != null && (!it.Special || SongLibrary.FolderSongs(it.Dir).Exists(s => !Rewards.Hides(s))));       // 特集は、曲が 1 つもなければ、開かない
    // F10 = 1P、Shift+F10 = 2P: 選んでいる曲を、お気に入りに登録・解除 (登録 = ドン、解除 = カッ)。カードの人が 1 人なら、どちらでも、その人
    private void ToggleFavorite(bool shift)
    {
        var fav = _fav[0] != null && _fav[1] != null ? _fav[shift ? 1 : 0] : _fav[0] ?? _fav[1];
        if (fav == null || _cur.Items[_cur.Sel] is not { Kind: Kind.Song, File: { } f } it) return;
        if (fav.Toggle(f) is not { } added) return;
        Sfx.Play(added ? _dong : _ka);
        Console.WriteLine($"[favorite] {(fav == _fav[0] ? "1P" : "2P")} {(added ? "登録" : "解除")}: {it.Title}");
    }

    // ---- 王冠とスコアランク (バーの左のはし。場所は、参考の画面に素材を当てはめて測ったもの) ----
    private const int MarkSize = 72; private const float MarkX = 42, Mark2P = 850, MarkSmall = 0.75f;        // 真ん中: バーの見える部分の左から。Mark2P: 2 人のとき、2P の分は、これだけ右。MarkSmall: 細いバーでの大きさ
    private static readonly Vector2 CrownY = new(37, 44), RankY = new(91, 116);          // バーの見える部分の上から。X = 細いバー / Y = 広がったバー
    private readonly Texture2D?[] _crownTex = new Texture2D?[15], _rankTex = new Texture2D?[35];             // 種類 * 5 + コース
    private readonly PlayRecords?[] _records = new PlayRecords?[2];
    // 出すのは、記録のあるいちばん難しいコースのもの (参考の画面で、おにのほうが点が高くても、裏の印だった)。王冠とランクは、べつべつに選ぶ
    private void SetMarks(IEnumerable<Item> items)
    {
        for (int s = 0; s < 2; s++) _records[s] = PlayerSession.Sides[s] is { Card: true, CardNo: > 0 } i ? new PlayRecords(i.CardNo) : null;
        foreach (var it in items)
            for (int s = 0; s < 2; s++)
            {
                if (it.File == null || _records[s] is not { } rec) continue;
                if (!rec.Has(it.File)) { it.BestCourse[s] = 0; continue; }
                for (int c = 4; c >= 0 && it.Crown[s] < 0; c--) if (rec.Crown(it.File, c) is > 0 and var cr) it.Crown[s] = (cr - 1) * 5 + c;
                it.BestUra[s] = rec.Score(it.File, 4);
                for (int c = 3; c >= 0 && it.Best[s] <= 0; c--) { it.Best[s] = rec.Score(it.File, c); it.BestCourse[s] = c; }        // 表は、記録のあるいちばん難しいコース (仮)。裏とは、UraBest で入れ替わる
                for (int c = 4; c >= 0 && it.Rank[s] < 0; c--) if (rec.Rank(it.File, c) is >= 0 and var rk) it.Rank[s] = rk * 5 + c;
            }
    }
    private void DrawMarks(SpriteBatch sb, Item it, Vector2 cc, float visH, float e, float sx)
    {
        bool two = PlayerSession.Sides[0] != null && PlayerSession.Sides[1] != null;
        for (int s = 0; s < 2; s++) { Mark(s, it.Crown[s] >= 0 ? _crownTex[it.Crown[s]] : null, CrownY); Mark(s, it.Rank[s] >= 0 ? _rankTex[it.Rank[s]] : null, RankY); }
        void Mark(int s, Texture2D? t, Vector2 y)
        {
            if (t == null) return;
            float k = MathHelper.Lerp(MarkSmall, 1, e), x = MarkX - VisW / 2f; if (s == 1 && two) x += Mark2P;
            sb.Draw(t, new Vector2(cc.X + x * sx, cc.Y - visH / 2f + MathHelper.Lerp(y.X, y.Y, e)), null, Color.White, 0, new Vector2(MarkSize / 2f), new Vector2(k * sx, k), SpriteEffects.None, 0);
        }
    }

    private Ring BuildSongs(int fi)
    {
        var folder = _folderItems[fi]; double t0 = Env.Now;
        var songs = folder.Lan != null ? folder.Lan.ConvertAll(LanInfo) : folder.Shop != null ? Goods(folder.Shop) : folder.Sort ? _sortSongs : folder.Fav ? FavFiles().ConvertAll(SongLibrary.LoadSong) : folder.Recent ? RecentFiles().ConvertAll(SongLibrary.LoadSong) : folder.Dan ? DanFiles().ConvertAll(SongLibrary.LoadSong) : folder.My != null ? MySongs(folder) : SongLibrary.FolderSongs(folder.Dir!);
        if (folder.Lan == null && folder.Shop == null) songs = songs.FindAll(s => !Rewards.Hides(s));       // 店の曲は、手に入れるまで、店にだけ出る (仮)
        if (VoiceLog) foreach (var x in songs) if (x.Wave == null) Console.WriteLine($"[demo] 音源なし: {x.Title}");
        var l = new List<Item>();
        Item Back() => new() { Kind = Kind.Back, Title = "とじる", Bar = "Back", Bg = folder.Bg };
        void Take(int n, ref int i) { for (int k = 0; k < n && i < songs.Count; k++, i++) l.Add(new Item { Kind = Kind.Song, Title = songs[i].Title, Desc = songs[i].Sub, Levels = songs[i].Levels, Branch = songs[i].Branch, Wave = songs[i].Wave, Demo = songs[i].Demo, File = songs[i].File.Length > 0 ? songs[i].File : null, Price = songs[i].Price, Season = folder.Shop, Hash = folder.Lan?[i].H, Bar = folder.Sort || folder.My != null ? GenreBar(songs[i].File, folder.Bar) : folder.Bar, Bg = folder.Bg }); }
        int idx = 0;
        while (idx < songs.Count)
        {
            l.Add(Back()); Take(7, ref idx);
            if (idx >= songs.Count) break;
            l.Add(Back()); Take(6, ref idx);
            l.Add(new Item { Kind = Kind.Random, Title = "ランダムにえらぶ", Bar = "Random", Bg = folder.Bg });
        }
        if (l.Count == 0) l.Add(Back());
        double t1 = Env.Now; SetMarks(l);
        if (Game1.FrameLog) Console.WriteLine($"[open] {folder.Title} {songs.Count} 曲: 読む {(t1 - t0) * 1000:0.0}ms / 記録 {(Env.Now - t1) * 1000:0.0}ms");
        int sel = l.Count > 1 ? 1 : 0;
        if (_resume.TryGetValue(fi, out int rs) && rs < l.Count) sel = rs;      // 前の続きから
        for (int k = 1; k < _folderItems.Length; k++) l.Add(_folderItems[(fi + k) % _folderItems.Length]);   // そのジャンルが終わると、つぎは、ほかのジャンルのフォルダ
        return new Ring(l.ToArray(), sel);
    }

    private void SetBg(string name, double now)
    {
        if (name == _bgTo) return;
        _bgFrom = _bgTo; _bgTo = name; _bgAt = now;     // 0.25 秒のフェードで、背景を変える
    }

    // 開発用: MT_SSKEYS="K@1.0,D@2.0,F@3.0" (この画面が出てからの秒)
    private readonly List<(double At, char Key, bool Done)> _devKeys;
    private static List<(double, char, bool)> ParseKeys(string name)
    {
        var l = new List<(double, char, bool)>();
        foreach (var p in (Environment.GetEnvironmentVariable(name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        { var a = p.Split('@'); if (a.Length == 2 && double.TryParse(a[1], out var t)) l.Add((t, char.ToUpper(a[0][0]), false)); }
        return l;
    }
    private bool DevKey(char k)
    {
        for (int i = 0; i < _devKeys.Count; i++)
            if (!_devKeys[i].Done && _devKeys[i].Key == k && Env.Now - _start >= _devKeys[i].At) { _devKeys[i] = (_devKeys[i].At, k, true); return true; }
        return false;
    }

    // ---- 2 人目の参加: コインが 1 枚以上あって、使っていない側の太鼓 (面) をたたくと (1 曲目の選曲のときだけ)、entryback が鳴って、黒フェードで Entry にもどる。コインは、Entry で入るときに使う ----
    private readonly float[]? _skip = Sfx.Load(Path.Combine(Env.Default, "sounds", "songselect", "Skip.ogg"));       // 7 曲スキップ
    private readonly float[]? _entryBack = Sfx.Load(Path.Combine(Env.Default, "sounds", "songselect", "entryback.wav"));
    private const double JoinFadeSec = 0.25;       // Entry から選曲へ行くときの黒フェードと同じ (仮)
    private double _joinAt = -1; private int _joinSide = -1; private bool _joinDone; private static bool _dev2P;
    private bool UpdateJoin(GameContext ctx, double now)
    {
        if (_joinAt < 0)
        {
            bool l = PlayerSession.Sides[0] != null, r = PlayerSession.Sides[1] != null;
            if (_ai != null || l == r || _songNo > 1 || Credits.Coins < 1 || _timerAt < 0 || TimerValue(now) <= 0 || _phase == Phase.Leaving || _diff is { AllDecided: true }) return false;       // コースが決まったあと・時間切れのあとは、入れない (仮)
            if (!(l ? ctx.Input.Pressed(Pad.DonL2) || ctx.Input.Pressed(Pad.DonR2) : ctx.Input.Pressed(Pad.DonL) || ctx.Input.Pressed(Pad.DonR))) return false;
            _joinAt = now; _joinSide = l ? 1 : 0;
            Sfx.Stop(_voicePlaying); _voicePlaying = null; StopRollSound(); _demo.Stop(); Sfx.Play(_entryBack);
            Console.WriteLine($"[join] {now:0.00} {(l ? "右" : "左")}側が参加 → Entry");
        }
        if (_bgm != null) _bgm.Volume = _bgmGain * (float)Math.Clamp(1 - (now - _joinAt) / JoinFadeSec, 0, 1);
        _hud.Update();
        if (_joinDone || now - _joinAt < JoinFadeSec) return true;
        _joinDone = true; ctx.Scenes.Change(new EntryScene(ctx, _joinSide, _joinAt + (_entryBack?.Length ?? 0) / 2.0 / AudioUtil.OutRate));
        return true;
    }

    // ---- Esc: 窓を出して、Entry にもどれる (オリジナル)。入り直しになるので、使ったコイン (1 人 1 枚) を返して、曲数も 1 曲目から ----
    // ---- 曲検索 (F3)。バーの画面だけ。開いている間は、タイマーを止めておく (仮) ----
    private SongSearch? _search; private double _searchLast;
    private bool UpdateSearch(GameContext ctx, double now)
    {
        if (_search == null)
        {
            if (_phase != Phase.Idle || _back != null || _joinAt >= 0 || _timerAt < 0 || TimerValue(now) <= 0 || ctx.Input.Taken || !ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.F3)) return false;
            var mine = _cur.Items[_cur.Sel] is { My: not null } my ? my : null;       // マイフォルダの上で開いたら、その条件を直せる
            _search = new SongSearch(SearchFolders(), _records, mine == null ? null : new(mine.My!, mine.MySide)) { CanKeep = Array.Exists(PlayerSession.Sides, p => p is { Card: true, CardNo: > 0 }) };
            _searchLast = now; Sfx.Play(_dong); return true;
        }
        if (_timerStop < 0) _timerAt += now - _searchLast;
        _searchLast = now;
        while (_edgeKeys != null && _edgeKeys.TryNext(out _, out _)) { }       // 打った文字で、あとからバーが動かないように
        _hud.Update(); EnsureText(ctx, _cur); UpdateDemo(now);
        if (ctx.Input.Taken) return true;
        var r = _search.Update(ctx.Input);
        if (r == SongSearch.Result.Close) { _search = null; Sfx.Play(_ka); }
        if (r is SongSearch.Result.Keep or SongSearch.Result.Delete)
        {
            var s = _search!; _search = null; _skipAt = _edgeAt[0] = _edgeAt[1] = -10; Sfx.Play(_dong);
            KeepSearch(s, r == SongSearch.Result.Delete, s.Second, now); return true;
        }
        if (r != SongSearch.Result.Open) return true;
        var hit = _search.Picked!; _search = null; _skipAt = _edgeAt[0] = _edgeAt[1] = -10;
        if (!_cur.IsFolders) _resume[_openIdx] = _cur.Sel;
        _openIdx = hit.Folder; _next = BuildSongs(_openIdx);
        int at = Array.FindIndex(_next.Items, x => x.Kind == Kind.Song && x.File == hit.Song.File); if (at >= 0) _next.Sel = at;
        _phase = Phase.Exiting; _phaseAt = now; Sfx.Play(_dong); _hud.Decide();
        if (VoiceLog) Console.WriteLine($"[search] {hit.FolderTitle} / {hit.Song.Title} → {at}");
        return true;
    }

    // ---- きせかえ (F4)。バーの画面だけ。開いている間は、タイマーを止めておく ----
    private DressUpView? _dress; private double _dressLast;
    private bool UpdateDress(GameContext ctx, double now)
    {
        if (_dress == null)
        {
            var k = ctx.Input;
            if (_phase != Phase.Idle || _back != null || _search != null || _joinAt >= 0 || _timerAt < 0 || TimerValue(now) <= 0 || k.Taken || !k.Pressed(Microsoft.Xna.Framework.Input.Keys.F4) || k.IsDown(Microsoft.Xna.Framework.Input.Keys.LeftAlt) || k.IsDown(Microsoft.Xna.Framework.Input.Keys.RightAlt)) return false;       // Alt+F4 では開かない
            var people = new List<(SideInfo, int)>(); for (int i = 0; i < 2; i++) if (PlayerSession.Sides[i] is { } p) people.Add((p, i));
            if (people.Count == 0) return false;
            _dress = new DressUpView(ctx, people, session: true, (side, info) => { PlayerSession.Sides[side] = info; _hud.RefreshPlates(ctx); });
            _dressLast = now; Sfx.Play(_dong); return true;
        }
        if (_timerStop < 0) _timerAt += now - _dressLast;
        _dressLast = now;
        while (_edgeKeys != null && _edgeKeys.TryNext(out _, out _)) { }
        _hud.Update(); EnsureText(ctx, _cur); UpdateDemo(now); _dress.Update();
        if (_dress.Done) { _dress.Dispose(); _dress = null; _skipAt = _edgeAt[0] = _edgeAt[1] = -10; }
        return true;
    }

    private PauseMenu? _back; private double _backLast, _backAt = -1; private bool _backDone;
    private bool UpdateBack(GameContext ctx, double now)
    {
        if (_back == null)
        {
            bool free = _phase is Phase.Idle or Phase.Sorting || _phase == Phase.Diff && _diff is { AllDecided: false };       // 動いている途中や、決めたあとは出さない
            if (!free || _joinAt >= 0 || _timerAt < 0 || TimerValue(now) <= 0 || ctx.Input.Taken || !ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.Escape)) return false;
            _back = new PauseMenu(PauseMenu.Entry); _backLast = now; return true;
        }
        if (_timerStop < 0) _timerAt += now - _backLast;       // 窓が出ている間は、タイマーを止めておく
        _backLast = now;
        while (_edgeKeys != null && _edgeKeys.TryNext(out _, out _)) { }       // 窓の中で叩いた縁で、あとからバーが動かないように
        _hud.Update(); EnsureText(ctx, _cur);
        if (_backAt >= 0)
        {
            if (_bgm != null) _bgm.Volume = _bgmGain * (float)Math.Clamp(1 - (now - _backAt) / JoinFadeSec, 0, 1);
            if (_backDone || now - _backAt < JoinFadeSec) return true;
            _backDone = true;
            for (int i = 0; i < 2; i++) { if (PlayerSession.Sides[i] != null) Credits.Refund(1); PlayerSession.Sides[i] = null; }
            Console.WriteLine($"[back] {now:0.00} Entry へ コイン {Credits.Coins}");
            ctx.Scenes.Change(new EntryScene(ctx)); return true;
        }
        UpdateDemo(now);
        if (ctx.Input.Taken) return true;
        var c = _back.Update(ctx.Input, PlayerSession.Uses(0), PlayerSession.Uses(1), don => Sfx.Play(don ? _dong : _ka));
        if (VoiceLog && c != PauseMenu.Choice.None) Console.WriteLine($"[back] {now:0.00} {c}");
        if (c == PauseMenu.Choice.Resume) _back = null;
        else if (c == PauseMenu.Choice.Quit) { _backAt = now; Sfx.Stop(_voicePlaying); _voicePlaying = null; _demo.Stop(); }
        return true;
    }

    public void Update(GameContext ctx)
    {
        if (ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.Insert)) Credits.Insert();     // ここでも、コインは入れられる
        if (Credits.Coins >= 1) _coin.PrepareCreditOnly(Credits.Coins);
        double now = Env.Now;
        ReadEdges(now);
        if (_lan != null) { if (UpdateLan(ctx, now)) return; }
        else if (UpdateReplays(ctx, now) || UpdateLanView(ctx, now) || UpdateShop(ctx, now) || UpdateDress(ctx, now) || UpdateSearch(ctx, now) || UpdateBack(ctx, now) || UpdateJoin(ctx, now)) return;
        if (_phase == Phase.Exiting && now - _phaseAt >= TotalSec)
        {
            var old = _cur;
            _cur = _next!; _next = null; _phase = Phase.Entering; _phaseAt = now;
            old.Dispose();
            SetBg(_cur.Items[_cur.Sel].Bg, now);
        }
        else if (_phase == Phase.Entering && now - _phaseAt >= TotalSec) _phase = Phase.Idle;

        bool timeUp = _timerAt >= 0 && TimerValue(now) <= 0;
        if (_phase == Phase.Rolling) UpdateRoll(now);
        else if (_phase == Phase.Sorting) UpdateSort(ctx, now, timeUp);
        else if (_lan != null) { if (_phase == Phase.Idle) LanBars(ctx, now, timeUp); }
        else if (_phase == Phase.Idle && timeUp) AutoBars(now);
        else if (_phase == Phase.Idle)
        {
            bool P(Pad l, Pad r) => PlayerSession.Uses(0) && ctx.Input.Pressed(l) || PlayerSession.Uses(1) && ctx.Input.Pressed(r);       // 入っている側の太鼓のキーだけ
            if (PlayerSession.Uses(0) && (ctx.Input.Pressed(Pad.DonL) || ctx.Input.Pressed(Pad.DonR))) _hitSide = 0; else if (PlayerSession.Uses(1) && (ctx.Input.Pressed(Pad.DonL2) || ctx.Input.Pressed(Pad.DonR2))) _hitSide = 1;
            bool decide = P(Pad.DonL, Pad.DonL2) || P(Pad.DonR, Pad.DonR2) || DevKey('F');
            foreach (var (side, dir, at) in _edges) Edge(side, dir, at, now);
            if (ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.F10)) ToggleFavorite(ctx.Input.IsDown(Microsoft.Xna.Framework.Input.Keys.LeftShift) || ctx.Input.IsDown(Microsoft.Xna.Framework.Input.Keys.RightShift));
            if (DevKey('X')) ToggleFavorite(false); if (DevKey('Y')) ToggleFavorite(true);      // 開発用: X = F10、Y = Shift+F10
            if (decide) Decide(now);
        }
        if (_phase is Phase.SongFlash or Phase.ToDiff or Phase.Diff or Phase.ToBars or Phase.Leaving) UpdateDiff(ctx, now);
        if (!_startVoicePlayed && _inFadeAt >= 0) { _startVoicePlayed = true; _voicePlaying = Sfx.PlayStoppable(_startVoice); _voiceFrom = Env.Now + (_startVoice?.Length ?? 0) / 2.0 / AudioUtil.OutRate; }      // 画面が出たら、1 回だけ
        if (_bgm != null && !_bgmStarted) { _bgm.Start(); _bgmStarted = true; }
        UpdateGenreVoice(now);
        UpdateDemo(now);
        _hud.Update();
        EnsureText(ctx, _cur); EnsurePrice(ctx);
        if (_next != null) EnsureText(ctx, _next);
        if (_phase is Phase.ToDiff or Phase.ToBars)       // フェードの間は、1 枚の絵にしてから、うすくする
        {
            bool bars = (_phase == Phase.ToDiff) == (now - _phaseAt < SwapFadeSec);
            ctx.Gd.SetRenderTarget(_fadeRt); ctx.Gd.Clear(Color.Transparent);
            Gfx.Begin(ctx.Sb);
            if (bars) DrawRing(ctx.Sb, _cur, now, -1, false); else _diff?.Draw(ctx);
            ctx.Sb.End(); ctx.Gd.SetRenderTarget(null);
        }
        else if (_sort is { } so && so.Visible(now)) { ctx.Gd.SetRenderTarget(_fadeRt); ctx.Gd.Clear(Color.Transparent); Gfx.Begin(ctx.Sb); so.Draw(ctx, now); ctx.Sb.End(); ctx.Gd.SetRenderTarget(null); }
    }

    // ---- フォルダの声 (genrevoice): フォルダに止まって、バーが開いたら流す。動くと、止める ----
    private readonly System.Threading.Tasks.Task<Dictionary<string, float[]?>> _genreVoice = System.Threading.Tasks.Task.Run(LoadGenreVoices);
    private Item? _voiced; private object? _voicePlaying; private double _voiceFrom;
    private static string VoiceKey(string s) => SongLibrary.GenreNumber(s) is var n && n != "0" ? n : s.Replace("™", "").Trim();
    // Genre.txt: 「番号 = 名前」。番号.ogg が、その名前のフォルダの声
    private static Dictionary<string, float[]?> LoadGenreVoices()
    {
        var d = new Dictionary<string, float[]?>();
        string dir = Path.Combine(Env.Default, "sounds", "songselect", "genrevoice"), list = Path.Combine(dir, "Genre.txt");
        d[VoiceKey("お気に入り")] = Sfx.Load(Path.Combine(dir, "start.ogg"));      // お気に入りは、start.ogg
        if (!Skin.Exists(list)) return d;
        foreach (var line in Skin.ReadAllLines(list))
        {
            int e = line.IndexOf('='); if (e < 0) continue;
            string p = Path.Combine(dir, line[..e].Trim() + ".ogg");
            if (Skin.Exists(p)) d[VoiceKey(line[(e + 1)..])] = Sfx.Load(p);
        }
        return d;
    }
    private void UpdateGenreVoice(double now)
    {
        if (_phase != Phase.Idle || !_startVoicePlayed || !_genreVoice.IsCompletedSuccessfully) return;
        var it = _cur.Items[_cur.Sel];
        if (it == _voiced || now < _voiceFrom || now - Math.Max(_selAt, _phaseAt) < ExpandAt + ExpandSec) return;
        _voiced = it;
        if (it.Kind is not (Kind.Folder or Kind.System)) return;
        if (_genreVoice.Result.TryGetValue(VoiceKey(it.Genre.Length > 0 ? it.Genre : it.Title), out var v)) { _voicePlaying = Sfx.PlayStoppable(v); if (VoiceLog) Console.WriteLine($"[voice] {now - _start:0.00} {it.Title}"); }
    }
    // ---- デモ (試聴): 曲に止まって、バーが開いたら流す。難易度の画面でも流れたまま。幕が閉じはじめると、パッと止まる ----
    private readonly DemoPlayer _demo = new();
    private Item? _demoItem; private float _bgmGain = 1f; private double _demoLast = -1, _peakAt;
    private void UpdateDemo(double now)
    {
        var it = _cur.Items[_cur.Sel];
        bool inDiff = _phase is Phase.SongFlash or Phase.ToDiff or Phase.Diff or Phase.ToBars;
        bool onSong = (_phase == Phase.Idle || inDiff) && it.Kind == Kind.Song && it.Wave != null;
        if (_demoItem != null && (!onSong || _demoItem != it)) { _demo.Stop(fade: _phase != Phase.Leaving); _demoItem = null; if (VoiceLog) Console.WriteLine($"[demo] {now:0.00} 停止 ({_phase})"); }      // songloading に入るときは、フェードせずに切る
        if (onSong && _demoItem == null && (inDiff || now - Math.Max(_selAt, _phaseAt) >= ExpandAt + ExpandSec)) { _demoItem = it; _demo.Play(it.Wave!, it.Demo, VoiceLog ? it.Title : ""); }
        // 選曲の BGM は、曲に止まっている間と、songloading の間は、消しておく (同じ長さのフェード)
        float step = _demoLast < 0 ? 0 : (float)((now - _demoLast) / DemoPlayer.FadeSec), to = onSong || _phase == Phase.Leaving ? 0f : 1f;
        _demoLast = now;
        _bgmGain = to > _bgmGain ? Math.Min(to, _bgmGain + step) : Math.Max(to, _bgmGain - step);
        if (_bgm != null) _bgm.Volume = _bgmGain;
        if (VoiceLog && now - _peakAt >= 0.5) { _peakAt = now; Console.WriteLine($"[mix] {now - _start:0.0} {_phase} demo={_demo.TakePeak():0.00} bgm={_bgmGain:0.00}"); }
    }

    // ---- 縁: 1 回で 1 つ動く。すばやく 2 回で、7 曲スキップ。そのあとクールタイムの間は、縁が効かない (打音も鳴らない)。
    //      クールタイムが終わってから少しの間は、1 回でまたスキップ。叩かなければ、ふつうにもどる ----
    // 進む数と時間は、録画の、叩いた音と並びから: 1 回目の 1 つと、2 回目の 7 つで、合わせて 8 (7 曲と「とじる」)。続けてのスキップは、1 回で 8
    private const int SkipBars = 7;
    private const double DoubleSec = 0.135;        // この間に、同じ縁を 2 回 (録画では、0.12 秒はスキップになり、0.15 秒はならない)
    private const double SkipCoolSec = 0.3;        // クールタイム: スキップしてからこの間は、縁を叩いても何も起きない
    private const double SkipKeepSec = 0.2;        // クールタイムが終わってからこの間は、1 回でまたスキップ
    private static readonly Pad[] EdgeKeys = { Pad.KaL, Pad.KaR, Pad.KaL2, Pad.KaR2 };
    private KeyWatcher? _edgeKeys; private readonly List<(int Side, int Dir, double At)> _edges = new();       // このフレームで叩かれた縁
    private readonly double[] _edgeAt = { -10, -10 }; private readonly int[] _edgeDir = new int[2]; private double _skipAt = -10;

    // 2 回の間が短いので、画面のコマと関係なく見る (KeyWatcher)。演奏に行っている間は、止めておく
    private void ReadEdges(double now)
    {
        _edges.Clear();
        if (_phase == Phase.Leaving) { _edgeKeys?.Dispose(); _edgeKeys = null; return; }
        _edgeKeys ??= new KeyWatcher(EdgeKeys, _ => { });
        while (_edgeKeys.TryNext(out var k, out double at))
        {
            int i = Array.IndexOf(EdgeKeys, k);
            if (now - at < 0.3 && PlayerSession.Uses(i / 2)) _edges.Add((_lan != null ? 0 : i / 2, i % 2 == 0 ? -1 : 1, at));       // 設定を開いていた間などの、古いものは捨てる
        }
        if (_phase is not (Phase.Idle or Phase.Sorting)) return;
        if (DevKey('D')) _edges.Add((0, -1, now)); if (DevKey('K')) _edges.Add((0, 1, now));
    }

    private void Edge(int side, int dir, double at, double now)
    {
        bool list = _cur.N > 1;       // フォルダのリストでも同じ。数が少なければ、ぐるっと回る
        double since = at - _skipAt;
        if (list && since < SkipCoolSec) { if (VoiceLog) Console.WriteLine($"[edge] {at - _start:0.000} クールタイム"); return; }
        bool again = list && since <= SkipCoolSec + SkipKeepSec;
        bool twice = list && !again && _edgeDir[side] == dir && at - _edgeAt[side] <= DoubleSec;
        _edgeAt[side] = at; _edgeDir[side] = dir; if (again || twice) _skipAt = at;
        int n = again ? SkipBars + 1 : twice ? SkipBars : 1;
        if (n > 1 ? _cur.Skip(dir * n, now) : _cur.Move(dir, now)) { LanSend(new LanOp { K = "mv", S = side, N = dir * n, Skip = n > 1, Sel = _cur.Sel }); Moved(now, again || twice ? _skip : _ka); if (again || twice) { _hud.Skip(side); if (VoiceLog) Console.WriteLine($"[skip] 音 {(_skip == null ? "なし" : $"{_skip.Length / 2.0 / AudioUtil.OutRate:0.00} 秒")}"); } }       // スキップのときは、縁の音は鳴らさない
        if (VoiceLog) Console.WriteLine($"[edge] {at - _start:0.000} {(again ? "続けて" : twice ? "2 回" : "ふつう")} {dir * n:+0;-0} → {_cur.Sel}/{_cur.N}");
    }

    // 「むずかしさからえらぶ」の板。時間切れなら、いまの値で開く (曲がなければ、閉じる。仮)
    private void UpdateSort(GameContext ctx, double now, bool timeUp)
    {
        var s = _sort!;
        if (timeUp) { if (s.SongCount > 0) OpenSort(now); else { s.Close(now); _phase = Phase.Idle; _phaseAt = now; _cur.Move(+1, now); Moved(now); } return; }
        foreach (var (_, dir, _) in _edges) { s.Change(dir, now); Sfx.Play(_ka); }
        bool Hit(int side, Pad a, Pad b) => PlayerSession.Uses(side) && (ctx.Input.Pressed(a) || ctx.Input.Pressed(b));
        if (!(Hit(0, Pad.DonL, Pad.DonR) || Hit(1, Pad.DonL2, Pad.DonR2) || DevKey('F'))) return;
        if (s.Next()) OpenSort(now); else Sfx.Play(_dong);
    }
    private bool InSort => _sort != null && !_cur.IsFolders && _folderItems[_openIdx].Sort;       // それで開いたリストの中
    private readonly float[]?[] _glad = Enumerable.Range(1, 6).Select(i => Sfx.Load(Path.Combine(Env.Default, "sounds", "Result", $"Glad_{i}.wav"))).ToArray();      // 左 = 1〜3、右 = 4〜6 のどれか
    private void OpenSort(double now)
    {
        SetMarks(Array.Empty<Item>());                                     // 王冠の記録を、読み直す
        _sortSongs = _sort!.Songs(_records[0] ?? _records[1]);             // 2 人とも記録があるときは、1P の王冠で並べる (仮)
        _sort.Close(now); _resume.Remove(_openIdx); _next = BuildSongs(_openIdx);
        _phase = Phase.Exiting; _phaseAt = now; Sfx.Play(_dong); _hud.Decide();
        for (int s = 0; s < 2; s++) if (PlayerSession.Sides[s] != null) Sfx.Play(_glad[s * 3 + Random.Shared.Next(3)]);
    }

    private static readonly bool VoiceLog = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";
    private double _selAt;
    // 選んでいるバーが動いた: 音・背景・前の声を止める
    private void Moved(double now) => Moved(now, _ka);
    private void Moved(double now, float[]? sound)
    {
        if (VoiceLog) Console.WriteLine($"[moved] {(sound == _ka ? "縁" : "skip")} ka {(_ka?.Length ?? 0) / 2.0 / AudioUtil.OutRate:0.00} 秒");
        Sfx.Play(sound); SetBg(_cur.Items[_cur.Sel].Bg, now);
        Sfx.Stop(_voicePlaying); _voicePlaying = null; _voiced = null; _selAt = now; _voiceFrom = 0;      // start.ogg の途中で動いたときも、止めて、すぐ次の声へ
    }

    // 時間切れ (バーの画面): 開けるフォルダ・曲のある所まで、下へ動いて、決定する
    private void AutoBars(double now)
    {
        if (now < _autoAt) return;
        bool Opens(Item it) => CanOpen(it) || it.Kind == Kind.Song && !Locked(it) && it.Levels != null && Array.Exists(it.Levels, v => v > 0);
        if (!Array.Exists(_cur.Items, Opens)) return;            // 開けるものが、1 つもない
        _autoAt = now + AutoStepSec;
        if (Opens(_cur.Items[_cur.Sel])) { _timeUpDecide = _cur.Items[_cur.Sel].Kind == Kind.Song; LanSeed(); Decide(now); }
        else if (_cur.Move(+1, now)) { LanSend(new LanOp { K = "mv", N = 1, Sel = _cur.Sel }); Moved(now); }
    }

    private void UpdateDiff(GameContext ctx, double now)
    {
        double t = now - _phaseAt;
        if (_phase == Phase.SongFlash)
        {
            if (t < FlashPeriod * FlashCount) return;
            var it = _cur.Items[_cur.Sel];
            bool shortTime = TimerValue(now) < ShortSec, locked = _timeUpDecide || shortTime && _shortUsed;
            if (_lan is { IsHost: true }) { _lan.Seed = Random.Shared.Next(); LanSend(new LanOp { K = "df", N = locked ? 1 : 0, Skip = shortTime, Seed = _lan.Seed, Key = it.Hash ?? "" }); }
            else if (_lan != null)       // ゲストは、ホストが難易度の画面に行くのを待って、同じにする
            {
                if (!_lan.Ops.TryPeek(out var op) || op.K != "df") return;
                _lan.Ops.Dequeue(); _lan.Seed = op.Seed; locked = op.N == 1; shortTime = op.Skip;
                if (it.Hash != op.Key && Array.Find(_cur.Items, x => x.Hash == op.Key) is { } right) { Console.WriteLine("[lan] 曲がずれていたので、ホストに合わせた"); PutRoll(right); it = right; }
            }
            _diff?.Dispose();
            if (shortTime) { _shortUsed = true; _timerFrom = ShortSec; _timerAt = now; }        // 残り 20 秒未満なら、20 秒にもどす
            _timeUpDecide = false; _autoAt = -1;
            _diff = new DiffSelect(ctx, _diffAssets, it.Title, it.Desc, it.Levels!, it.Bar, _songNo > 1 ? PlayerSession.LastCourse : new int?[2], locked, it.File, _records, _oniOpen, InSort && _sort!.Course == 4, it.Branch);
            _phase = Phase.ToDiff; _phaseAt = now; _songStartPlayed = false;
            Sfx.Play(_diffVoice);
            return;
        }
        if (_phase == Phase.ToDiff) { if (t >= SwapFadeSec * 2) { _phase = Phase.Diff; _phaseAt = now; } return; }
        if (_phase == Phase.ToBars) { if (t >= SwapFadeSec * 2) { _phase = Phase.Idle; _phaseAt = now; _diff?.Dispose(); _diff = null; } return; }
        if (_diff == null) return;
        if (_phase == Phase.Leaving) return;
        void CloseOptions(double at) { foreach (var o in _option) o.Close(at); foreach (var o in _special) o.Close(at); }
        bool timeUp = TimerValue(now) <= 0 && _lan is not { IsHost: false };
        if (timeUp) CloseOptions(now);        // 時間切れなら、いまの値のまま閉じる (仮)
        if (timeUp && now >= _autoAt)
        {
            _autoAt = now + AutoStepSec;
            for (int s = 0; s < 2; s++) { var r = _diff.TimeUp(s); if (r != DiffSelect.Result.None) LanSend(new LanOp { K = "tu", S = s }); React(r, s, now); }
        }
        if (_lan != null) { LanDiff(ctx, now, timeUp); if (_phase != Phase.Diff) return; }
        else if (!timeUp && ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.Tab) && !ctx.Input.IsDown(Microsoft.Xna.Framework.Input.Keys.LeftAlt) && !ctx.Input.IsDown(Microsoft.Xna.Framework.Input.Keys.RightAlt) && !_option[0].Open && !_option[1].Open && !_special[0].Open && !_special[1].Open && _diff.Toggle()) Sfx.Play(_ka);       // Tab: かくれた鬼を出す → おに ⇔ 裏 (Alt+Tab では動かない)
        for (int s = 0; s < 2 && !timeUp && _lan == null; s++)       // 1P: D F J K / 2P: C V N M
        {
            bool P(Pad a, Pad b) => ctx.Input.Pressed(s == 0 ? a : b);
            bool left = P(Pad.KaL, Pad.KaL2) || DevKey(s == 0 ? 'D' : 'C');
            bool right = P(Pad.KaR, Pad.KaR2) || DevKey(s == 0 ? 'K' : 'M');
            bool dec = P(Pad.DonL, Pad.DonL2) || P(Pad.DonR, Pad.DonR2) || DevKey(s == 0 ? 'F' : 'V');
            var panel = _special[s].Open ? _special[s] : _option[s];
            if (panel.Open) { if (left) panel.Change(-1, now); if (right) panel.Change(+1, now); if (dec) panel.Next(now); panel.Update(now); continue; }
            if (left) React(_diff.Move(s, -1), s, now);
            if (right) React(_diff.Move(s, +1), s, now);
            if (dec) React(_diff.Decide(s), s, now);
            if (_phase != Phase.Diff) return;
        }
        if (_diff.OniAppeared) { _diff.OniAppeared = false; _oniOpen = true; Sfx.Play(_oniVoice); }       // ゲストの、かくれた鬼
        if (_diff.UraSwitched) { _diff.UraSwitched = false; Sfx.Play(_uraVoice); }        // おに → 裏 も、裏 → おに も
        if (!_diff.AllDecided) return;
        if (_timerStop < 0) _timerStop = now;            // みんな決めたら、タイマーは止まる
        if (!_songStartPlayed) { _songStartPlayed = true; Sfx.Play(_songStart); }
        if (_lan != null && !LanReady(now) || _phase != Phase.Diff) return;
        if (now - _diff.LastDecidedAt < LeaveSec) return;
        _phase = Phase.Leaving; _phaseAt = now;
        for (int s = 0; s < 2; s++) if (_diff.CourseOf(s) is { } course) PlayerSession.LastCourse[s] = course;
        var song = _cur.Items[_cur.Sel];
        CharaSet.Prepare(ctx.Gd, new[] { 0, 1 }.Where(i => _diff.CourseOf(i) != null).Select(i => PlayerSession.Sides[i]?.Chara ?? 0));       // 演奏のキャラは、songloading のあいだに読む
        if (_ai != null)
        {
            int side = _diff.CourseOf(0) != null ? 0 : 1; _hud.Vanish(); _ai.Vanish(); CharaSet.Prepare(ctx.Gd, new[] { PlayerSession.Sides[side]?.Chara ?? 0, CharaFolder.AiDon });
            ctx.Scenes.StartTransition(new AiLoading(ctx, song.Title, song.Desc, c => c.Scenes.Change(new EnsoScene(c, song.File!, song.Wave, PlayerSession.LastCourse, this, NextSong, _songNo, _reader.SongsPerPlay, BackToBars), keep: true), EnsoScene.CanSkip(Array.ConvertAll(new[] { 0, 1 }, i => _diff.CourseOf(i))), _ai.Start, _ai.LoadingArt, PlayerSession.Sides[side]?.Chara ?? 0, side == 1));
            return;
        }
        if (_lan != null)
        {
            EnsoBackground.Prepare(ctx.Gd, new[] { 0, 1 }); var (tja, wave, _) = _lan.Find(song.Hash!)!.Value; _lan.Genre = _folderItems[_openIdx] is { Genre: { Length: > 0 } g } ? g : _folderItems[_openIdx].Title; var m = _lan;
            ctx.Scenes.StartTransition(new SongLoading(ctx, song.Title, song.Desc, c => c.Scenes.Change(new EnsoScene(c, tja, wave, PlayerSession.LastCourse, this, NextSong, _songNo, LanMatch.NoCount, BackToBars), keep: true), hold: () => LanMatch.Current == m && !m.PeerLoaded && !m.Dead));
            return;
        }
        if (TrainingScene.On(Array.ConvertAll(new[] { 0, 1 }, i => _diff.CourseOf(i))) is >= 0 and var ts)
        {
            ctx.Scenes.StartTransition(new SongLoading(ctx, song.Title, song.Desc, c => c.Scenes.Change(new TrainingScene(c, song.File!, song.Wave, PlayerSession.LastCourse[ts]!.Value, ts, this, BackToBars), keep: true)));
            return;
        }
        EnsoBackground.Prepare(ctx.Gd, new[] { 0, 1 }.Where(i => _diff.CourseOf(i) != null).ToArray());
        ctx.Scenes.StartTransition(new SongLoading(ctx, song.Title, song.Desc, c => c.Scenes.Change(new EnsoScene(c, song.File!, song.Wave, PlayerSession.LastCourse, this, NextSong, _songNo, _reader.SongsPerPlay, BackToBars), keep: true), last: _songNo >= _reader.SongsPerPlay, skip: EnsoScene.CanSkip(Array.ConvertAll(new[] { 0, 1 }, i => _diff.CourseOf(i)))));
    }

    // 演奏が終わったら、次の曲えらびになる (仮: 最後の曲のあとは、最後の曲のまま)
    private void NextSong() { if (_ai != null) PlayerSession.RollAiCondition(); foreach (var o in PlayerSession.Options) o.Reset(); _songNo = _lan != null ? _songNo + 1 : Math.Min(_songNo + 1, _reader.SongsPerPlay); BackToBars(); _clearSec = BackFadeSec; }
    // バーの画面にもどす。ポーズでやめたときは、これだけ (仮: 曲数は進めない)
    private void BackToBars()
    {
        _rollItem = null; _ai?.Reload(); if (_lan != null && LanMatch.Current == _lan) _lan.NextRound();
        _clearAt = -1; _clearSec = InFadeSec; _diff?.Dispose(); _diff = null; _hud.Reset(); SetMarks(Array.Empty<Item>());
        if (!_cur.IsFolders) _resume[_openIdx] = _cur.Sel;         // 次に開いたとき、いま遊んだ曲から
        SongLibrary.Refresh(); _goods.Clear(); _recentFiles = _danFiles = null; _resume.Remove(Array.FindIndex(_folderItems, x => x.Recent)); _mySongs.Clear(); for (int i = 0; i < _folderItems.Length; i++) if (_folderItems[i].My != null) _resume.Remove(i);       // 並びが変わるので、いちばん新しい曲から
        _cur.Dispose(); _cur = new Ring(_folderItems, _openIdx, true);        // 2 曲目からは、開いていたジャンルのフォルダにもどる
        SetBg(_cur.Items[_cur.Sel].Bg, Env.Now);
        _voiced = null; _voiceFrom = Env.Now + 20 / 60.0;                      // フォルダの声は、幕が開きはじめてから
        _phase = Phase.Idle; _phaseAt = _timerAt = Env.Now;
        _timerFrom = TimerSec; _timerStop = _autoAt = -1; _shortUsed = false;
    }

    // 難易度の画面での、操作の結果 (音と、キャラの動き)
    private void React(DiffSelect.Result r, int s, double now)
    {
        switch (r)
        {
            case DiffSelect.Result.Moved: Sfx.Play(_ka); break;
            case DiffSelect.Result.Back: Sfx.Play(_dong); foreach (var o in _option) o.Close(now); foreach (var o in _special) o.Close(now); _hud.Reset(); EndRoll(); _phase = Phase.ToBars; _phaseAt = now; break;       // 先に決めて待っていた人も、select_loop にもどる
            case DiffSelect.Result.Special: Sfx.Play(_dong); _special[s].Show(now); break;
            case DiffSelect.Result.Option: Sfx.Play(_dong); _option[s].Show(now); break;
            case DiffSelect.Result.Course:
                int side = _diff!.SideOf(s);
                Sfx.Play(_dong);
                if (_ai != null) { _hud.DecideAi(); _ai.Decide(); } else if (_diff.AllDecided) _hud.Decide(hold: true); else _hud.Wait(side);        // 2 人プレイ: 先に決めた人は待つ。そろったら、2 人とも select_start (最後のコマで止まる)
                break;
        }
    }

    // ---- ランダムにえらぶ: 開いたバーの中で、曲が次々に替わり、止まった曲に、そのまま決まる (録画の連番から測った) ----
    private const double RollStep = 0.071, RollHold = 32 / 60.0;     // 曲が替わる間かく / 止まってから、自動で決まるまで
    private const int RollCount = 28;                                // 替わる回数 (仮: 録画は途中からで、24 回より多いことしか分からない)
    private Item? _rollItem; private List<Item> _rollSongs = new(); private int _rollN;      // _rollItem = もとの「ランダムにえらぶ」
    private readonly Rainbow _rainbow;
    private readonly float[]? _rollLoop = Sfx.Load(Path.Combine(Env.Default, "sounds", "songselect", "random", "random_loop.wav"));     // 替わっている間
    private readonly float[]? _rollStop = Sfx.Load(Path.Combine(Env.Default, "sounds", "songselect", "random", "random_stop.wav"));     // 止まったとき
    private object? _rollPlaying;
    private void StartRoll(Item it, double now)
    {
        _rollSongs = new List<Item>();       // このフォルダの曲から (仮)
        foreach (var x in _cur.Items) if (x.Kind == Kind.Song && !Locked(x) && x.Levels != null && Array.Exists(x.Levels, v => v > 0)) _rollSongs.Add(x);
        if (_rollSongs.Count == 0) return;
        Sfx.Play(_dong); _hud.Decide();
        _rollItem = it; _rollN = 0; _phase = Phase.Rolling; _phaseAt = now;
        PutRoll(PickRoll());
        _rollPlaying = Sfx.PlayStoppable(_rollLoop); if (VoiceLog) Console.WriteLine($"[roll] {now:0.000} loop");
    }
    private void StopRollSound() { Sfx.Stop(_rollPlaying); _rollPlaying = null; }
    private Item PickRoll()
    {
        int n = _rollSongs.Count, i = _rollRandom.Next(n);
        return n > 1 && _rollSongs[i] == _cur.Items[_cur.Sel] ? _rollSongs[(i + 1 + _rollRandom.Next(n - 1)) % n] : _rollSongs[i];      // 同じ曲は、続けて出さない
    }
    // 選んでいる場所の項目を差しかえて、文字の画像も作り直す
    private void PutRoll(Item x)
    {
        int i = _cur.Sel; _cur.Items[i] = x;
        if (_cur.Title.Remove(i, out var a)) a.Dispose();
        if (_cur.Desc.Remove(i, out var b)) b.Dispose();
    }
    private void UpdateRoll(double now)
    {
        double t = now - _phaseAt;
        int n = Math.Min(RollCount, (int)(t / RollStep));
        bool last = n > _rollN && n >= RollCount;       // いま、止まった
        if (n > _rollN) { for (; _rollN < n; _rollN++) PutRoll(PickRoll()); if (VoiceLog) Console.WriteLine($"[roll] {t:0.000} {n} {_cur.Items[_cur.Sel].Title}"); }
        if (last) { StopRollSound(); Sfx.Play(_rollStop); if (VoiceLog) Console.WriteLine($"[roll] {t:0.000} stop"); }
        if (t >= RollCount * RollStep + RollHold) Decide(now);
    }
    // 難易度の画面から「もどる」と、「ランダムにえらぶ」にもどる (仮)
    private void EndRoll() { if (_rollItem is { } it) { PutRoll(it); _rollItem = null; } }

    private void Decide(double now)
    {
        _skipAt = _edgeAt[0] = _edgeAt[1] = -10;
        var it = _cur.Items[_cur.Sel];
        if (CanOpen(it))        // フォルダを開く (曲のリストの中の、ほかのジャンルのフォルダも)
        {
            _openIdx = Array.IndexOf(_folderItems, it);
            _next = BuildSongs(_openIdx);
        }
        else if (it.Kind == Kind.Back && !_cur.IsFolders) { SongLibrary.Refresh(); _resume[_openIdx] = (_cur.Sel + 1) % _cur.N; _next = new Ring(_folderItems, _openIdx, true); }   // とじる: いま開いているフォルダに、もどる
        else if (Locked(it)) { OpenShop(it, now); return; }
        else if (it.Kind == Kind.Song && it.Levels != null) { Sfx.Play(_dong); _hud.Decide(); _phase = Phase.SongFlash; _phaseAt = now; return; }     // 曲を決めた → 光ってから、難易度をえらぶ
        else if (it.Kind == Kind.Random) { StartRoll(it, now); return; }
        else if (it.Sort && _sort != null) { _openIdx = Array.IndexOf(_folderItems, it); Sfx.Play(_dong); _sort.Open(now); _phase = Phase.Sorting; _phaseAt = now; return; }
        else return;
        _phase = Phase.Exiting; _phaseAt = now;
        Sfx.Play(_dong);
        _hud.Decide();       // フォルダを開く・とじるでも、どんちゃんは 10combo_full
    }

    // ---- 題と説明の文字 (バーごとに、1 枚の画像にしておく。選んでいる前後だけ) ----
    private void EnsureText(GameContext ctx, Ring r)
    {
        int made = 0;
        var window = new HashSet<int>();
        var need = new List<(int K, int I)>();
        for (int k = -(R + 2); k <= R + 2; k++)
        {
            int i = r.ItemAt(k);
            if (!window.Add(i)) continue;
            if (!r.Title.ContainsKey(i) || (r.Items[i].Desc.Length > 0 && !r.Desc.ContainsKey(i))) need.Add((Math.Abs(k), i));
        }
        foreach (var key in new List<int>(r.Title.Keys)) if (!window.Contains(key)) { r.Title[key].Dispose(); r.Title.Remove(key); }
        foreach (var key in new List<int>(r.Desc.Keys)) if (!window.Contains(key)) { r.Desc[key].Dispose(); r.Desc.Remove(key); }
        need.Sort();
        foreach (var (_, i) in need)     // 選んでいるバーに近いものから、1 フレームに 3 本まで
        {
            if (made++ >= 3) break;
            if (!r.Title.ContainsKey(i)) r.Title[i] = MakeTitle(ctx, r.Items[i]);
            if (r.Items[i].Desc.Length > 0 && !r.Desc.ContainsKey(i)) r.Desc[i] = MakeDesc(ctx, r.Items[i]);
        }
    }

    private static RenderTarget2D MakeDiffLabel(GameContext ctx, string s)
    {
        var gd = ctx.Gd; var sb = ctx.Sb;
        var rt = new RenderTarget2D(gd, 120, 30);
        gd.SetRenderTarget(rt); gd.Clear(Color.Transparent);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        var f = ctx.Fonts.Get(FontRole.Main, 17); var m = TextDraw.MeasureSpaced(f, s, FontRole.Main);
        TextDraw.OutlinedSpaced(sb, f, FontRole.Main, s, new Vector2(60 - m.X / 2f, 15 - m.Y / 2f), Color.Black, Color.White, 2f);
        sb.End(); gd.SetRenderTarget(null);
        return rt;
    }

    // おにと裏の両方がある曲は、おに → 裏 → おに … と、UraSec 秒ごとに、フェードで入れ替わる。バーが開いたときは、おにから
    private const double UraSec = 1.0, UraFadeSec = 0.25;       // UraFadeSec (仮): 入れ替わりにかかる時間 (UraSec の中)
    private static float UraShown(double sec)
    {
        if (sec < UraSec) return 0;
        bool ura = (long)(sec / UraSec) % 2 == 1; float k = (float)Math.Min(1, sec % UraSec / UraFadeSec); return ura ? k : 1 - k;
    }

    // 自己ベストは、フェードなしで、難易度のフェードが終わったときに変わる (仮。参考の画面で、難易度が完全に裏の色でも、自己ベストはまだ「おに」だった)
    private static bool UraBest(double sec) => sec >= UraFadeSec && (long)((sec - UraFadeSec) / UraSec) % 2 == 1;

    // 曲のバーの中の難易度 (かんたん・ふつう・むずかしい・おに か 裏)。ない難易度は出さず、ある分だけを、中央に並べる
    private void DrawDiffs(SpriteBatch sb, Item it, Vector2 cc, float sx, float alpha, double now)
    {
        if (it.Levels is not { } levels) return;
        bool hide = DiffSelect.HidesOni(levels, _oniOpen);                  // ゲストは、鬼を出すまで、ここでも出さない
        bool Has(int d) => d == 3 ? !hide && (levels[3] > 0 || levels[4] > 0) : levels[d] > 0;        // おにと裏は、同じ 1 つの場所
        int count = 0; for (int d = 0; d < 4; d++) if (Has(d)) count++;
        float Place(int d) { int n = 0; for (int q = 0; q < d; q++) if (Has(q)) n++; return DiffX + DiffPitch * (n + (4 - count) / 2f); }
        for (int d = 0; d < 3; d++) Panel(d, d, alpha);
        float ura = levels[4] <= 0 ? 0 : levels[3] <= 0 ? 1 : UraShown(now - it.OpenedAt);
        if (ura < 1) Panel(3, 3, alpha);
        if (ura > 0) Panel(4, 3, alpha * ura);           // 裏は、おにの上に重ねる (入れ替わりの途中で、うすくならない)
        for (int d = 0; d < 4; d++)                      // 「おに」の文字は、裏でも同じなので、入れ替わりの途中でも変わらないように、最後に 1 回だけ
        {
            float ox = cc.X + Place(d) * sx, oy = cc.Y + DiffY, a = alpha;
            if (Has(d) && _diffTex[d] != null) sb.Draw(_diffLabel[d], new Rectangle((int)Math.Round(ox + (DiffLabelCx - 60) * sx), (int)Math.Round(oy + DiffLabelCy - 15), (int)Math.Round(120 * sx), 30), Color.White * a);
        }

        void Panel(int d, int place, float show)
        {
            if (levels[d] <= 0 || place == 3 && hide || _diffTex[d] is not { } tex) return;
            int lv = levels[d]; float a = show;
            float ox = cc.X + Place(place) * sx, oy = cc.Y + DiffY;
            sb.Draw(tex, new Rectangle((int)Math.Round(ox), (int)Math.Round(oy), (int)Math.Round(tex.Width * sx), tex.Height), Color.White * a);
            float ncx = ox + (DiffNumX + 24 - 0.5f) * sx, ny = oy + DiffNumY;
            void Num(int n, float dx) { var t = _diffNum[n]; if (t != null) sb.Draw(t, new Rectangle((int)Math.Round(ncx - 24 * sx + dx * sx), (int)Math.Round(ny), (int)Math.Round(48 * sx), 48), Color.White * a); }
            if (it.Branch?[d] == true && _diffAssets.Branch is { } br) sb.Draw(br, new Rectangle((int)Math.Round(ox + DiffBranchX * sx), (int)Math.Round(oy + DiffBranchY), (int)Math.Round(br.Width * sx), br.Height), Color.White * a);      // 譜面分岐のしるし
            Num(Math.Min(lv, 11) - 1, 0);      // 0.png = "1" 〜 9.png = "10"、10.png = "10+" (11 以上)
        }
    }

    private void DrawCount(GameContext ctx)
    {
        if (_countTex == null || _lan != null) return;       // LAN 対戦は、何曲でも続けられるので、出さない
        Gfx.Begin(ctx.Sb); SongCountView.Select.Draw(ctx, _countTex, _songNo, _reader.SongsPerPlay); ctx.Sb.End();      // 1 コインで遊べる曲数のうち、いま何曲目か
    }

    private static RenderTarget2D MakeTitle(GameContext ctx, Item it)
    {
        var gd = ctx.Gd; var sb = ctx.Sb;
        var rt = new RenderTarget2D(gd, (int)ImgW, (int)ImgH);
        gd.SetRenderTarget(rt); gd.Clear(Color.Transparent);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        int size = it.Kind is Kind.Song or Kind.Back ? 42 : it.Deco != null ? 54 : 52, size0 = size; var f = ctx.Fonts.Get(FontRole.Main, size);   // 曲名と「とじる」は、少し小さい (同じ曲の、参考の画面と比べた)
        var ts = TextDraw.MeasureSpaced(f, it.Title, FontRole.Main, it.Deco != null);
        while (ts.X > 740 && size > 28) { size -= 2; f = ctx.Fonts.Get(FontRole.Main, size); ts = TextDraw.MeasureSpaced(f, it.Title, FontRole.Main, it.Deco != null); }   // 長い曲名は、はみ出さないように、小さくする (縁も、同じ割合で細くする)
        TextDraw.OutlinedSpaced(sb, f, FontRole.Main, it.Title, new Vector2(ImgW / 2f - ts.X / 2f, VisTop + VisH / 2f - ts.Y / 2f), Color.White, EdgeOf(it.Bar), 7f * size / size0, it.Deco != null);
        sb.End(); gd.SetRenderTarget(null);
        return rt;
    }

    private const int DescPitch = 52, SubPitch = 30;        // 説明・曲のサブタイトルが 2 行のときの、行の間隔 (参考の画面から)
    private static RenderTarget2D MakeDesc(GameContext ctx, Item it)
    {
        var gd = ctx.Gd; var sb = ctx.Sb;
        var lines = it.Desc.Split('\n'); int pitch = it.Kind == Kind.Song ? SubPitch : DescPitch; var rt = new RenderTarget2D(gd, 800, 60 + pitch * (lines.Length - 1));
        gd.SetRenderTarget(rt); gd.Clear(Color.Transparent);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        var role = it.Kind == Kind.Song ? FontRole.Main : FontRole.Sub;      // 曲のサブタイトルは、Main フォント
        int dsz = it.Kind == Kind.Song ? lines.Length > 1 ? 17 : 24 : it.Deco != null ? 32 : 30, dsz0 = dsz; var f = ctx.Fonts.Get(role, dsz); float Wide() { float w = 0; foreach (var l in lines) w = Math.Max(w, TextDraw.MeasureSpaced(f, l, role, it.Deco != null).X); return w; }
        while (Wide() > 760 && dsz > 12) { dsz -= 1; f = ctx.Fonts.Get(role, dsz); }
        for (int i = 0; i < lines.Length; i++) { var ds = TextDraw.MeasureSpaced(f, lines[i], role, it.Deco != null); TextDraw.OutlinedSpaced(sb, f, role, lines[i], new Vector2(400 - ds.X / 2f, 30 + pitch * i - ds.Y / 2f), Color.White, EdgeOf(it.Bar), (it.Deco != null ? 4f : 3f) * dsz / dsz0, it.Deco != null); }
        sb.End(); gd.SetRenderTarget(null);
        return rt;
    }

    // 画像の、上下の端 (cap) はそのまま、まん中だけを伸ばして、高さ h にする。横は、cx を中心に、sx 倍
    private static void Sliced(SpriteBatch sb, Texture2D t, float cx, float top, float h, int cap, float sx, Color col, int capB = 0)
    {
        int w = Math.Max(1, (int)Math.Round(t.Width * sx)), x = (int)Math.Round(cx - w / 2f), mid = t.Height - cap - (capB = capB > 0 ? capB : cap);
        int y0 = (int)Math.Round(top), y2 = (int)Math.Round(top + h - capB);       // 3 枚のつなぎ目に、すき間ができないように、先に場所を決める
        sb.Draw(t, new Rectangle(x, y0, w, cap), new Rectangle(0, 0, t.Width, cap), col);
        sb.Draw(t, new Rectangle(x, y0 + cap, w, Math.Max(0, y2 - y0 - cap)), new Rectangle(0, cap, t.Width, mid), col);
        sb.Draw(t, new Rectangle(x, y2, w, capB), new Rectangle(0, t.Height - capB, t.Width, capB), col);
    }

    private const int SelRowH = 210, SelW = 1009, SelCap = 80;
    private const double GlowPeriodSec = 1.2;
    // 黄色いふち (Selected.png の 1 段目) と、ぼんやり光る 2 段目。3 段目の白は、決めたときに光る。バーの後ろ。ふちの形は、見えるバーより 19px ずつ大きい
    private void DrawSelected(SpriteBatch sb, Vector2 c, float visH, double glowT, float alpha, float sx, float flash)
    {
        if (_selected == null) return;
        float dh = visH + 80f, top = c.Y - dh / 2f;
        int w = Math.Max(1, (int)Math.Round(SelW * sx)), x = (int)Math.Round(c.X - w / 2f);
        for (int pass = 0; pass < 4; pass++)       // 白い光 (3 段目) は、2 回重ねて、濃くする
        {
            int row = Math.Min(pass, 2);
            float a = row == 0 ? alpha : row == 1 ? alpha * (0.5f + 0.25f * (float)Math.Cos(glowT * 2 * Math.PI / GlowPeriodSec)) : flash;
            if (a <= 0.002f) continue;
            var col = Color.White * a;
            int sy = row * SelRowH;
            sb.Draw(_selected, new Rectangle(x, (int)top, w, SelCap), new Rectangle(0, sy, SelW, SelCap), col);
            sb.Draw(_selected, new Rectangle(x, (int)(top + SelCap), w, (int)Math.Round(dh - SelCap * 2)), new Rectangle(0, sy + SelCap, SelW, SelRowH - SelCap * 2), col);
            sb.Draw(_selected, new Rectangle(x, (int)(top + dh - SelCap), w, SelCap), new Rectangle(0, sy + SelRowH - SelCap, SelW, SelCap), col);
        }
    }

    private static float Flash(double s)
    {
        if (s < 0 || s >= FlashPeriod * FlashCount) return 0f;
        double u = s % FlashPeriod / FlashPeriod;
        if (u >= FlashOnRatio) return 0f;
        return (float)(0.5 - 0.5 * Math.Cos(u / FlashOnRatio * 2 * Math.PI));
    }

    // 説明の箱 (Overlay の、うす白い部分): 細いバーの中 (69,23 / 795x84) → 広がったとき (70,117 / 794x178)。画像の上からの位置
    private static readonly Vector2 BoxFromPos = new(69, 23), BoxToPos = new(70, 117), BoxFromSize = new(795, 84), BoxToSize = new(794, 178);
    private static readonly float SongBoxTopUp = 95f;     // 曲のバーは、overlay の上の端が、曲名より上まで来る (フォルダより 92px 上)

    public void Draw(GameContext ctx)
    {
        ctx.Gd.Clear(Color.Black);
        if (_lan == null ? LanMatch.Current != null : LanMatch.Current != _lan) return;       // LAN 対戦に移る・もどる瞬間: 人の並びが変わっているので、黒のまま
        if (_dress is { Covers: true }) { _dress.Draw(); return; }
        Gfx.Begin(ctx.Sb);
        var sb = ctx.Sb; double now = Env.Now;
        float off = (float)((now - _start) * BgSpeed % BgTile);      // 1 枚ぶん動くと、もとの見た目にもどる (= 1 枚目が右へ出た)
        float k = (float)Math.Clamp((now - _bgAt) / BgFadeSec, 0, 1);
        if (_ai != null) _ai.DrawBack(sb, now);
        else { if (k < 1) DrawBg(sb, _bgFrom, off, 1f); DrawBg(sb, _bgTo, off, k); }

        double xs = -1; bool entering = false;
        if (_phase == Phase.Exiting) xs = now - _phaseAt;
        else if (_phase == Phase.Entering) { xs = Math.Max(0, TotalSec - (now - _phaseAt)); entering = true; }   // 出てくるときは、出ていくときの、逆まわし
        float swap = _phase is Phase.ToDiff or Phase.ToBars ? (float)Math.Clamp((now - _phaseAt) / SwapFadeSec, 0, 2) : 0;
        if (swap > 0 || _phase is Phase.ToDiff or Phase.ToBars) sb.Draw(_fadeRt, Vector2.Zero, Color.White * Math.Abs(1 - swap));
        else if (_phase is Phase.Diff or Phase.Leaving) _diff?.Draw(ctx);
        else DrawRing(sb, _cur, now, xs, entering);
        sb.End();
        _hud.GuideAlpha = _phase is Phase.Diff or Phase.Leaving ? 0 : _phase == Phase.ToDiff ? Math.Max(0, 1 - swap) : _phase == Phase.ToBars ? Math.Max(0, swap - 1) : 1;
        if (Credits.Coins >= 1 && ctx.Scenes.Transition is not (SongLoading or AiLoading)) _coin.Draw(ctx);     // バーより前。1 コイン以上のときだけ
        if (_inFadeAt < 0) _timerAt = _inFadeAt = Env.Now;
        if (_clearAt < 0) _clearAt = Env.Now;
        {       // 右上のタイマー (100 秒。最初に描いたときから、数える。残り 9 秒から赤) と、QR
            double te = TimerElapsed(Env.Now); int tk = (int)te, tv = TimerValue(Env.Now);
            Gfx.Begin(ctx.Sb);
            var bi = _cur.Items[_cur.Sel]; bool on = bi.Kind == Kind.Song && _phase != Phase.Exiting, uraBest = UraBest(now - bi.OpenedAt);
            for (int s = 0; s < 2; s++)
            {
                bool u = bi.BestUra[s] > 0 && (uraBest || bi.Best[s] <= 0);        // 片方しか記録がなければ、そのまま (仮)
                _hud.SetBest(s, u ? 4 : bi.BestCourse[s], !on ? 0 : u ? bi.BestUra[s] : bi.Best[s]); if (PlayerSession.Sides[s] != null) _aiBest = (bi.File, u ? 4 : bi.BestCourse[s], !on ? 0 : u ? bi.BestUra[s] : bi.Best[s]);
            }
            bool sorting = _sort != null && _sort.Visible(now) && _phase is (Phase.Sorting or Phase.Exiting or Phase.Idle);
            _sort?.Count(_records);
            _ai?.Draw(sb, now);
            _hud.ShowSort(_sort, InSort || bi.Sort && _cur.IsFolders, now);
            _hud.Draw(ctx.Sb, Env.Now - _inFadeAt, cloud: _songNo == 1 && !sorting && _ai == null);      // 2 人目が入れるのは 1 曲目だけなので、雲も 1 曲目だけ
            if (sorting) { ctx.Sb.Draw(_fadeRt, Vector2.Zero, Color.White * _sort!.Alpha(now)); if (_songNo == 1 && _ai == null) _hud.DrawCloud(ctx.Sb); }       // 板は、キャラより前、雲より後ろ
            foreach (var o in _option) o.Draw(ctx, Env.Now); foreach (var o in _special) o.Draw(ctx, Env.Now);
            _timer.Draw(ctx.Sb, tv, false, tv <= TimerRedAt);
            _timer.DrawLight(ctx.Sb, tv > 0 && tv <= TimerRedAt ? (float)((te - tk) / TimerLightSec) : -1f);
            ctx.Sb.End();
            _reader.Draw(ctx, ic: false, plate: false);
            DrawCount(ctx);
        }
        _back?.Draw(ctx); _search?.Draw(ctx); _replays?.Draw(ctx); _dress?.Draw(); _shop?.Draw(); _lanView?.Draw(ctx); DrawLan(ctx);
        float inFade = 1f - (float)Math.Clamp((Env.Now - _clearAt) / _clearSec, 0, 1);
        if (_backAt >= 0) inFade = Math.Max(inFade, (float)Math.Clamp((Env.Now - _backAt) / JoinFadeSec, 0, 1));
        if (_lanEndAt >= 0) inFade = Math.Max(inFade, (float)Math.Clamp((Env.Now - _lanEndAt) / JoinFadeSec, 0, 1));
        if (_joinAt >= 0) inFade = Math.Max(inFade, (float)Math.Clamp((Env.Now - _joinAt) / JoinFadeSec, 0, 1));
        if (FadeLog && inFade > 0) Console.WriteLine($"[fade] {Env.Now:0.000} 選曲 黒={inFade:0.00} 曲={_songNo}");
        if (inFade > 0.001f) { Gfx.Begin(ctx.Sb); Gfx.FillBlack(ctx.Sb, inFade); ctx.Sb.End(); }      // 全部の前に、黒
    }

    private void DrawRing(SpriteBatch sb, Ring r, double now, double xs, bool entering)
    {
        int n = 2 * R + 1;
        var c = new Vector2[n]; var e = new float[n]; var tx = new float[n]; var pp = new float[n];
        r.Current(now, c, e, tx, pp);
        var order = new List<int>();     // 場所 (選んでいるバーから k 番め)
        for (int k0 = -R; k0 <= R; k0++) order.Add(k0);
        order.Sort((a, b) => e[a + R] != e[b + R] ? e[a + R].CompareTo(e[b + R]) : a.CompareTo(b));    // 広いバーが上
        foreach (int k in order)
        {
            int j = k + R, i = r.ItemAt(k);
            var it = r.Items[i];
            if (k == 0) it.OpenedAt = r.ChangedAt + ExpandAt;        // 閉じていくバーは、前に開いた時刻のまま (裏との入れ替わりが、飛ばないように)
            var bar = BarTex(it.Bar);
            if (bar == null) continue;
            var cc = c[j]; float sx = 1f, aText = tx[j], aPop = pp[j], frameA = e[j], flash = 0f, aTitle = 1f;
            if (k == 0 && _phase == Phase.SongFlash) flash = Flash(now - _phaseAt);
            if (xs >= 0)
            {
                int kk = k;
                if (kk != 0)       // 外側のバーから、上のバーは上へ、下のバーは下へ、出ていく
                {
                    int ring = Math.Min(Math.Abs(kk), MaxRing);
                    float u = Lin((xs - (ExitStart + Stagger * (MaxRing - ring))) / SlideSec);
                    float off = Math.Sign(kk) * u * u * 1300f; cc.Y += off; cc.X += off * (40f / 135f);     // 並びと同じ傾きで、斜めに出ていく (上は左上へ、下は右下へ)
                }
                else
                {
                    sx = 1f - Lin((xs - NarrowStart) / NarrowSec);                       // overlay ごと、横に細くなる
                    float tf = 1f - Lin((xs - TextFadeStart) / TextFadeSec);
                    aText *= tf; aPop *= tf; aTitle = tf;     // タイトルも、説明・bar_pop と同じ時に、フェードで消える
                    frameA *= 1f - Lin((xs - FrameFadeAt) / FrameFadeSec);     // 縁は、大きさを変えない。バーが細くなる前に消え、広がりきってから出る
                    if (!entering) flash = Flash(xs);
                }
            }
            if (cc.Y < -300 || cc.Y > 1380 || sx <= 0.004f) continue;
            float visH = VisH + Grow * e[j], imgH = ImgH + Grow * e[j];
            float top = cc.Y - visH / 2f - VisTop, bx = cc.X + (ImgW - VisW) / 2f * sx;        // cc = 見える部分の真ん中 / bx = 画像の真ん中
            if (e[j] > 0.001f) DrawSelected(sb, cc, visH, k == 0 ? Math.Max(0, now - (r.ChangedAt + ExpandAt)) : 0, frameA, 1f, flash);   // 閉じているときは出さない
            if (_shadow != null) Sliced(sb, _shadow, bx, top - 2, imgH + 10, 50, sx, Color.White);
            if (it.Deco != null) Sliced(sb, bar, bx, top, imgH, 38, sx, Color.White, 40);      // 季節のバー: 上 38 / 真ん中 55 (元の絵を丸ごと縮めたもの。開くと、ほぼ元の大きさに戻る) / 下 40
            else if (k == 0 && _phase == Phase.Rolling && _rollN < RollCount && BarTex("Random") is { } rnd)       // 替わっている間は、虹色のバー
            {
                Sliced(sb, rnd, bx, top, imgH, Cap, sx, Color.White);
                _rainbow.Draw(sb, bx - ImgW / 2f, top, imgH, now - _phaseAt);
            }
            else Sliced(sb, bar, bx, top, imgH, Cap, sx, Color.White);
            if (_overlay != null && it.Kind != Kind.Back && it.Kind != Kind.Random)
            {
                float up = it.Kind == Kind.Song ? SongBoxTopUp : 0f;
                var pos = Vector2.Lerp(BoxFromPos, BoxToPos - new Vector2(0, up), e[j]); var size = Vector2.Lerp(BoxFromSize, BoxToSize + new Vector2(0, up), e[j]);
                var scale = new Vector2(size.X / BoxFromSize.X, size.Y / BoxFromSize.Y);
                float xl = cc.X - VisW / 2f + pos.X - BoxFromPos.X * scale.X;            // 画像の左上
                float xx = cc.X + (xl - cc.X) * sx;
                // 縦は、上と下を切り取って、真ん中だけを伸ばす (角がゆがまない)。横は、そのまま拡大
                int oh = _overlay.Height, ow = _overlay.Width, cut = 24;
                int srcTop = (int)BoxFromPos.Y + cut, srcBot = (int)(BoxFromPos.Y + BoxFromSize.Y) - cut;      // 上の部分: 0..srcTop / 下の部分: srcBot..oh / 真ん中: その間
                float dTop = top + pos.Y - BoxFromPos.Y, dBotStart = top + pos.Y + size.Y - cut;
                int dw = (int)Math.Round(ow * scale.X * sx); int dx = (int)Math.Round(xx);
                var col = Color.White * (0.75f + 0.25f * e[j]);
                sb.Draw(_overlay, new Rectangle(dx, (int)Math.Round(dTop), dw, srcTop), new Rectangle(0, 0, ow, srcTop), col);
                sb.Draw(_overlay, new Rectangle(dx, (int)Math.Round(dTop + srcTop), dw, (int)Math.Round(dBotStart - (dTop + srcTop))), new Rectangle(0, srcTop, ow, srcBot - srcTop), col);
                sb.Draw(_overlay, new Rectangle(dx, (int)Math.Round(dBotStart), dw, oh - srcBot), new Rectangle(0, srcBot, ow, oh - srcBot), col);

            }
            if (DecoTex(DecoOf(it)) is { } deco) sb.Draw(deco, new Vector2(cc.X + (DecoX - VisW / 2f) * sx, top + VisTop + DecoY), null, Color.White, 0, Vector2.Zero, new Vector2(sx, 1), SpriteEffects.None, 0);       // 季節の飾り (広がっても、上のまま)
            if (it.Kind == Kind.Song) { DrawMarks(sb, it, cc, visH, e[j], sx); DrawLock(sb, it, cc, visH, sx); }
            if (r.Title.TryGetValue(i, out var tt)) sb.Draw(tt, new Rectangle((int)Math.Round(cc.X - ImgW * sx / 2f), (int)Math.Round(top + ((it.Kind == Kind.Back || it.Kind == Kind.Random) ? Grow * e[j] / 2f : it.Kind == Kind.Song ? 25f * e[j] : -2f * e[j])), (int)Math.Round(ImgW * sx), (int)ImgH), Color.White * aTitle);
            if (aText > 0.002f && r.Desc.TryGetValue(i, out var dd)) sb.Draw(dd, new Rectangle((int)Math.Round(cc.X - 400 * sx), (int)Math.Round(cc.Y + (it.Kind == Kind.Song ? -25 : 47) - dd.Height / 2f), (int)Math.Round(800 * sx), dd.Height), Color.White * aText);
            if (aText > 0.002f && it.Kind == Kind.Song) DrawDiffs(sb, it, cc, sx, aText, now);
            var pop = PopTex(it.Pop);
            if (k == 0) DrawPrice(sb, it, aText);
            if (pop != null && aPop > 0.002f) sb.Draw(pop, new Vector2(0, cc.Y - 240), Color.White * aPop);
        }
    }

    private void DrawBg(SpriteBatch sb, string name, float off, float alpha)
    {
        var bg = BgTex(name);
        if (bg == null) return;
        for (int i = 0; i < 3; i++) sb.Draw(bg, new Vector2(i * BgTile - off, 0), Color.White * alpha);
    }

    public void Dispose()
    {
        _lanView?.Dispose(); if (_lan != null) { if (LanMatch.Current == _lan) LanMatch.Close(); if (!_wentHome) _home!.Dispose(); }
        StopRollSound(); _sort?.Dispose(); DisposeShop();
        foreach (var b in _bgs.Values) b?.Dispose();
        foreach (var b in _barTex.Values) b?.Dispose();
        foreach (var b in _popTex.Values) b?.Dispose(); foreach (var b in _decoTex.Values) b?.Dispose();
        _shadow?.Dispose(); _overlay?.Dispose(); _selected?.Dispose();
        _dress?.Dispose(); _ai?.Dispose(); _edgeKeys?.Dispose(); _cur.Dispose(); _next?.Dispose(); _bgm?.Dispose(); _demo.Dispose(); _coin.Dispose(); _timer.Dispose(); _reader.Dispose(); _hud.Dispose(); _diff?.Dispose(); _diffAssets.Dispose(); _optionAssets.Dispose(); _fadeRt.Dispose(); _rainbow.Dispose(); _countTex?.Dispose();
        foreach (var t in _crownTex) t?.Dispose(); foreach (var t in _rankTex) t?.Dispose();
        foreach (var t in _diffTex) t?.Dispose(); foreach (var t in _diffNum) t?.Dispose(); foreach (var t in _diffLabel) t.Dispose();
    }
}
