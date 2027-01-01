using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// エントリー画面 (カードの読み込みは、まだ)。
/// 入りは、黒から 15 フレームで晴れる。晴れてから 15 フレーム後に、15 フレームかけて Background_blur.png を上から重ねる。
/// blur が出はじめると同時に、none/CreditBar.png を中央 (0,0) に、15 フレームかけて出す。
/// </summary>
public sealed class EntryScene : IScene
{
    private const double Fps = 60;                         // 1 フレーム = 1/60 秒
    private const double FadeSec = 15 / Fps;              // どのフェードも 15 フレーム
    private const double InFadeAt = 0;                     // 入りの黒フェード (晴れる) の始まり
    private const double BlurAt = InFadeAt + FadeSec + 15 / Fps;   // 黒が晴れてから 15 フレーム後に、blur を始める
    private const double BarAt = BlurAt;                   // blur が出はじめると同時
    private const double FireworksAt = BlurAt + FadeSec;   // ぼかしが出きったあと
    // CreditBar の文字の点滅: BlinkPeriod 秒ごとに、FadeSec かけて消え、BlinkHold 秒消えたまま、FadeSec かけて戻る。バーが出きってから始める
    // F / J で 1P のエントリー (ゲストモード。記録は保存しない)
    private const float PlateTextSize = 30, PlateTextOutline = 3f;
    private const float TitledTextScale = 0.85f, TitledTextDownPx = 15f;   // ネームプレートに称号があるとき: 名前の文字の大きさ、下げる量
    
    private const double FlashPeriod = 0.15, FlashCount = 2;   // バーが白く 2 回点滅する (1 回 0.15 秒)
    private const double FlashOnRatio = 0.6;   // 1 回のうち、光っている割合 (残りは、消えたまますきま)
    private const double BarGoneDelay = 0.0, BarGoneFade = 0.25;   // 点滅が終わって、すぐ、0.25 秒のフェードで、バーが消える
    private const double CreditBarGoneSec = FlashPeriod * FlashCount + BarGoneDelay + BarGoneFade;   // 入ってから、CreditBar が消えきるまで
    private static readonly bool FlashLog = Environment.GetEnvironmentVariable("MT_FLASHLOG") == "1";
    private readonly float[]? _dong = Sfx.Load(Path.Combine(Env.Default, "sounds", "Taiko", "0", "dong.ogg"));   // エントリーのときの、太鼓の音
    private readonly float[]? _join1P = Sfx.Load(Path.Combine(Env.Default, "sounds", "entry", "join_1p.ogg"));   // 1P として参加した声
    private readonly float[]? _join2P = Sfx.Load(Path.Combine(Env.Default, "sounds", "entry", "join_2p.ogg"));   // 2P として参加した声
    private readonly float[]? _hitTaiko = Sfx.Load(Path.Combine(Env.Default, "sounds", "entry", "hit_taiko.ogg"));   // CreditBar が出ているあいだ、くり返す声
    private const double HitTaikoGapSec = 0.5;      // 鳴りおわってから、次に鳴らすまで
    private double _hitTaikoNext = -1;
    private double _joinedAt = -1;                              // 1P が入った時刻
    private bool _joinedAtSet;                                  // 入ったか (時刻が負になることもあるので、時刻では見ない)
    private double _devStartAt = double.TryParse(Environment.GetEnvironmentVariable("MT_START"), out var ds) ? ds : -1;
    // ネームプレートの位置 (参考画像): 白い板の左端が x=62、上が y=922
    // 左側: 白い板の左端が x=62。右側: x=1540。上は y=922 (どちらも参考画像)
    private static readonly Vector2 PlateBasePos = new(62 - 9, 922 - 1), PlateLeftPos = new(62 - 1, 922 - 1);
    private static readonly Vector2 PlateBasePosR = new(1540 - 9, 922 - 1), PlateCirclePosR = new(1540 - 1, 922 - 1);
    private static readonly Vector2 PlateTextOffset = new(160 + 17 - 9, 36 + 1);   // 板の画像の中での、文字の中心 (板の中央より、丸のぶん右)
    private bool _joinedL, _joinedR;                            // 左側・右側が、もう入っているか
    private double _joinTimeL, _joinTimeR;                     // それぞれが入った時刻 (どんちゃん・かっちゃんの登場の始まり)
    private double _modeBarAt = -1;                            // あそびかたのバーが、出はじめる時刻 (どんちゃんが、着地するまでの 1/3 のころ)
    private const double ModeSelectDelay = 0.15;                    // 演奏ゲームが出きってから、音を鳴らすまで
    private bool _modeSoundPlayed;
    private double _joinVoiceEnd = -1;                       // 参加の声が、鳴りおわる時刻。ModeSelect は、その 0.15 秒後より前には鳴らさない
    private const double AfterJoinVoiceSec = 0.15;
    private void PlayJoinVoice(float[]? clip)
    {
        Sfx.Play(clip);
        if (clip != null) _joinVoiceEnd = Math.Max(_joinVoiceEnd, Env.Now + clip.Length / 2.0 / 48000);   // 48kHz のステレオ
    }
    private readonly float[]? _modeSelect = Sfx.Load(Path.Combine(Env.Default, "sounds", "entry", "ModeSelect.ogg"));   // 演奏ゲームが出きったときの音
    private readonly float[]? _nameInput = Sfx.Load(Path.Combine(Env.Default, "sounds", "entry", "NameInput.wav"));   // 「名前を決めるドン!」
    private bool _nameInputPlayed;
    private readonly ModeMenu _modeMenu;
    /// <summary>タイトルで 1〜9 を押して、コインなしで入ったとき、カード読み込みの演出をする。</summary>
    public static int CardLoginPending;      // タイトルやロゴでかざしたカードの番号 (1〜9)。0 = なし
    private CardLoad? _card;
    // ---- モードを選ぶ画面の、60 秒のタイマー (演奏ゲームが出きったら、グレーが解けて、数えはじめる。0 で、選んでいるモードに決まる) ----
    private const int ModeTimerSec = 60, ModeTimerRedAt = 9;
    private const double ModeTimerLightSec = 0.5;
    private double _modeTimerPaused;                         // カードの演出で止まっていた時間の合計
    private double _cardStartedAt = -1;
    private bool _modeConfirmed;
    private int _modeFrozen = -1;                         // 太鼓で決めたとき、タイマーが止まる数字
    private double _modeTimerResetAt = -1;                    // 2 人目が入って、タイマーが 60 に戻った時刻
    private double ModeTimerStart => Math.Max(_modeBarAt + ModeBar.FullyShownSec + _modeTimerPaused, _modeTimerResetAt);
    private (int Value, bool Gray, bool Red, float Light) ModeTimer()
    {
        if (_modeConfirmed && _modeFrozen >= 0) return (_modeFrozen, false, false, -1);   // 決めたときの数字で止まる
        if (_modeBarAt < 0 || _modeConfirmed) return (_modeConfirmed ? 0 : ModeTimerSec, !_modeConfirmed, false, -1);
        double e = Env.Now - ModeTimerStart;
        if (e < 0) return (ModeTimerSec, true, false, -1);
        int k = (int)e, v = ModeTimerSec - k;
        if (v <= 0 && (_unpaidL || _unpaidR)) return (0, false, true, -1);   // まだグレーアウトのままなら、モードは決まらない
        if (v <= 0) { _modeConfirmed = true; _modeMenu.Confirm(Env.Now); PlayGlad(); Console.WriteLine("[mode] 時間切れ: " + _modeMenu.SelectedName + "に決まりました"); return (0, false, false, -1); }
        return (v, false, v <= ModeTimerRedAt, v <= ModeTimerRedAt ? (float)((e - k) / ModeTimerLightSec) : -1f);
    }
    private bool _cardHides;                               // 先に入っているとき、カードの演出のあいだ、モード・キャラ・ネームプレートを隠す
    private bool _cardPlayerL, _cardPlayerR;                // その側が、カードで入った人 (名前は、まだ空)
    // 演奏ゲームだけを出す: 2 人のとき、または、ゲスト (カードを使っていない 1 人) のとき
    private bool EnsoOnly => (_joinedL && _joinedR) || (_joinedL && !_cardPlayerL) || (_joinedR && !_cardPlayerR);
    private bool _unpaidL, _unpaidR;                      // コインなしで、カードで入った側: コインを入れて、太鼓を叩くまで、グレーアウト (モードも選べない)
    private double _unlockAtL = -1, _unlockAtR = -1;     // グレーアウトが解けた時刻 (10combo_full を流す)
    // キャラ (番号ごとに 1 回だけ読む)。Normal = normal の 0〜25 をくり返す、Full = 10combo_full: モードが決まったとき
    private readonly System.Collections.Generic.Dictionary<int, (CharaAnim Normal, CharaAnim Full)> _chara = new();
    private readonly int[] _charaNo = { 0, 1 };       // [左, 右] のキャラの番号。ゲストは、左 = どんちゃん、右 = かっちゃん。カードの人は、アカウントの番号
    private CharaAnim CharaNormal(int side) => _chara[_charaNo[side]].Normal;
    private CharaAnim CharaFull(int side) => _chara[_charaNo[side]].Full;
    private void LoadChara(GameContext ctx, int no)
    {
        if (_chara.ContainsKey(no)) return;
        string d = CharaFolder.Get(no);
        _chara[no] = (new CharaAnim(ctx.Gd, Path.Combine(d, "normal"), NormalFrames), new CharaAnim(ctx.Gd, Path.Combine(d, "10combo_full")));
    }
    private CardAlready? _already;       // 「もう読み込んでいます」。出ているあいだは、太鼓も、次のカードも効かない (タイマーは動く。仮)
    private bool InUse(int card) => _joinedL && _cardPlayerL && _cardNo[0] == card || _joinedR && _cardPlayerR && _cardNo[1] == card;
    // かざしたカードの演出を作る。キャラも、このときに読みはじめる
    private CardLoad NewCard(GameContext ctx)
    {
        var a = ReadAccount(_pendingCardNo);
        int no = a?.Chara ?? 0;
        LoadChara(ctx, no);
        return new CardLoad(ctx, null, a?.Name, no);
    }
    private readonly float[]?[] _glad = Enumerable.Range(1, 6).Select(i => Sfx.Load(Path.Combine(Env.Default, "sounds", "Result", $"Glad_{i}.wav"))).ToArray();   // モードを決めたときの声: 1〜3 = 1P、4〜6 = 2P
    private readonly Random _rng = new();

    // 左上の操作ガイド (Large): CreditBar (または演奏ゲーム) が出て 2 秒後に 0.1 秒で出る。出た 0.25 秒後に Large_bg が、1.25 倍まで大きくなりながら、フェードで消える
    private bool _guideTried;
    private AupAnimation? _guide;      // Large/Anime.aup2 (AviUtl のプロジェクト) を、そのまま再生
    private Texture2D? _guideBg;
    private double _guideBase = -1;
    private bool _guideAfterCard;       // カードを読んだあと: モード選択に入ったら、もう一度、左から入ってくる
    private const double GuideDelaySec = 2.0, GuideSlideSec = 0.15, GuideBgDelaySec = 0.25, GuideBgSec = 0.5, GuideBgMaxScale = 1.25;
    private const float GuideWidth = 360f;                      // 動画の幅 (左の外から入ってくる距離)
    private static readonly Vector2 GuidePos = new(5, 0);            // 動画 (360x310) の左上。Base.png (310x310) が、動画の真ん中から X=-30 なので、パネルの左端が、画面の x=0、上端が y=38 になる
    private static readonly Vector2 GuideBgPos = new(0, 12);         // Large_bg (350x300) の左上 (中身が、パネルと同じ位置に重なる)
    private static readonly Vector2 GuideBgCenter = new(146, 150);   // Large_bg の、大きくなる中心 (中身の真ん中)

    /// <summary>モードが決まったとき、入っている側ごとに、声をランダムで 1 つ鳴らす (左 = Glad_1〜3、右 = Glad_4〜6)。</summary>
    private void PlayGlad(int onlySide = -1)
    {
        if (_joinedL && onlySide != 1) Sfx.Play(_glad[_rng.Next(0, 3)]);          // 左側 = 1P の声
        if (_joinedR && onlySide != 0) Sfx.Play(_glad[3 + _rng.Next(0, 3)]);      // 右側 = 2P の声 (右だけの 1 人プレイでも、2P の声)
    }

    private readonly float[]? _ka = Sfx.Load(Path.Combine(Env.Default, "sounds", "Taiko", "0", "ka.ogg"));
    private const double BlinkPeriod = 1.25, BlinkHold = 0.0;

    // 提灯の光 (加算合成)。置く場所は、背景の電球の中心
    private static readonly Vector2[] LightPos = { new(24, 334), new(1449, 438), new(1649, 409), new(1860, 386) };
    private readonly Texture2D _light;
    private readonly Texture2D _newPlate1P, _newPlate2P;   // アカウントがないとき、板の上半分にかさねる
    private Texture2D? _titleLine1P, _titleLine2P;      // 称号 (上の帯) と、白い部分の間の、黒い線 (4px)
    private const int TitleLineH = 4;
    internal static int BandBottom = 40;                  // 帯の、いちばん下の見える行 (画像の中)
    private readonly Texture2D _barWhite, _plateBase, _plateLeft, _plateRight, _plate2PRight;   // バーの白い影 (点滅用)、ネームプレート
    private readonly RenderTarget2D _plateTextL, _plateTextR;                   // ネームプレートの名前
    private readonly FireworksBg _fireworks;
    private const double LightPeriod = 4.0;      // 光が、1 回消えて戻るまでの秒数 (ゆっくり)
    private const float LightMin = 0.5f;         // いちばん暗いときの濃さ (不透明度 50%)
    private const float LightMax = 0.8f;         // いちばん明るいときの濃さ (不透明度 80%)
    private readonly Texture2D _bg, _blur, _creditBar;
    private readonly CoinPrompt _coin;
    private readonly CloudPrompt _cloud;                 // 使っていない側の、雲 (2人プレイ / あと1コイン)
    private double _cloudSince = -1;                       // 雲が出はじめた時刻
    private readonly ReaderStatus _reader;
    private readonly TimerDisplay _timer;
    private LoopBgm? _bgm;
    private LoopBgm.Loaded? _nameBgm; private bool _nameBgmTried, _nameBgmSwitched;   // 名前を決める場面の BGM (nameentry)
    private double _start = -1;     // 最初の Update で始める (画像・音を読む時間で、フェードが進まないように)
    private RenderTarget2D? _barText;      // CreditBar の上の文字 (バーと同じ大きさの画像)
    private int _barTextCoins = -1;
    private const float BarTextSize = 54, BarTextOutline = 6.5f;

    public string? DevName => "entry";
    public double DevTime => _start < 0 ? 0 : Env.Now - _start;

    // ---- 選曲画面から、2 人目が入るためにもどってきたとき ----
    private int _joinSide = -1; private readonly double _joinFrom;       // _joinSide: このあと入ってくる側 (0 = 左、1 = 右)。_joinFrom: この時刻までは待つ (entryback が鳴りおわるまで。仮)
    private readonly bool[] _kept = new bool[2];                          // 選曲画面から残っている人 (演奏オプションなどは、そのまま)

    /// <summary>先に入っていた人を、もう着地した姿で出しておく。</summary>
    private void KeepPlayers(GameContext ctx)
    {
        for (int i = 0; i < 2; i++)
        {
            if (PlayerSession.Sides[i] is not { } p) continue;
            _kept[i] = true; _charaNo[i] = p.Chara; LoadChara(ctx, p.Chara);
            if (i == 0) { _joinedL = true; _cardPlayerL = p.Card; _joinTimeL = Env.Now - 10; } else { _joinedR = true; _cardPlayerR = p.Card; _joinTimeR = Env.Now - 10; }
            if (!p.Card) continue;
            _cardNo[i] = p.CardNo; _acct[i] = new Account(p.Name, p.Board, p.Chara) { Plate = p.Plate, Title = p.Title }; _acctPlate[i] = new PlateArt(ctx, p.Plate, i, p.CardNo); _counts[i] = ScoreBoardView.Counts(p.CardNo, p.Board); _acctText[i] = RenderPlateText(ctx, p.Name, 25, true, p.Title, DanBadge.Has(p.CardNo));
        }
        _joinedAt = Env.Now - 10; _joinedAtSet = true;       // CreditBar は出さない
    }

    /// <param name="joinSide">選曲画面からもどってきたとき: 新しく入る側 (0 = 左、1 = 右)。ふつうの入りは -1。</param>
    public EntryScene(GameContext ctx, int joinSide = -1, double joinFrom = 0)
    {
        _joinSide = PlayerSession.UnseatAi(joinSide); _joinFrom = joinFrom;
        string dir = Path.Combine(Env.Default, "graphics", "01.entry");
        _bg = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Background.png"));
        _blur = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Background_blur.png"));
        _creditBar = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "none", "CreditBar.png"));
        _light = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "Background_Light_Effect.png"));
        _barWhite = MakeWhite(ctx.Gd, _creditBar);
        _plateBase = Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "nameplate", "NamePlate_Base.png"));
        _newPlate1P = Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "nameplate", "NewPlayerPlate_1P.png"));
        _newPlate2P = Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "nameplate", "NewPlayerPlate_2P.png"));
        _titleLine1P = MakeBottomLine(ctx.Gd, _newPlate1P, TitleLineH);
        _titleLine2P = MakeBottomLine(ctx.Gd, _newPlate2P, TitleLineH);
        _plateLeft = Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "nameplate", "1P_Left.png"));
        _plateRight = Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "nameplate", "1P_Right.png"));
        _plate2PRight = Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "nameplate", "2P_Right.png"));
        if (CardLoginPending == 0 && int.TryParse(Environment.GetEnvironmentVariable("MT_CARD"), out int devCard) && devCard > 0) CardLoginPending = devCard;
        if (CardLoginPending > 0) { _pendingCardNo = CardLoginPending; _card = NewCard(ctx); CardLoginPending = 0; }
        _modeMenu = new ModeMenu(ctx);
        LoadChara(ctx, 0); LoadChara(ctx, 1);
        _plateTextL = RenderPlateText(ctx, PlayerNames.Guest1P, 25);   // 左側の名前は、25px 右へ
        _plateTextR = RenderPlateText(ctx, PlayerNames.Guest2P, 25);   // 右側の名前は、25px 右へ
        _fireworks = new FireworksBg(ctx.Gd, Path.Combine(dir, "Background_Fireworks.png"));
        _bgm = LoopBgm.Prepare("entry");   // 読み込みは、黒い画面のうちに済ませる
        _reader = new ReaderStatus(ctx.Gd);
        _timer = new TimerDisplay(ctx.Gd);
        LoadGuide(ctx);     // あそびかたの画像は、重いので、いま読んでおく (あとで描くときに、カクッとならないように)
        RenderBarText(ctx);
        _coin = new CoinPrompt(ctx, creditOnly: true);
        _cloud = new CloudPrompt(ctx);
        _coin.PrepareCreditOnly(Credits.Coins);
        if (joinSide >= 0) KeepPlayers(ctx);
    }

    public void Update(GameContext ctx)
    {
        _ctxRef = ctx;
        if (ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.Insert) || DevCoin()) Credits.Insert();   // Entry でも、コインを入れられる
        if (_card != null && _card.Finished(Env.Now))
        {
            int chosen = _card.Chosen;
            _card.Dispose(); _card = null; _cardHides = false;
            if (_modeBarAt >= 0 && _cardStartedAt >= 0) _modeTimerPaused += Math.Max(0, Env.Now - Math.Max(_cardStartedAt, ModeTimerStart));   // カードのあいだは、モードのタイマーを止める
            if (chosen == 0) JoinFromCard(left: true);        // ひだりを選んだ: どんちゃんが入り、モードが出る
            else if (chosen == 2) JoinFromCard(left: false);   // みぎを選んだ
        }   // 0 になったら、60 に戻り、CreditBar が出ている状態に戻る
        _card?.Update(ctx, Env.Now);
        UpdateHitTaiko();
        if (_save != null)
        {
            _save.Update(ctx, Env.Now);
            if (!_saved && Env.Now >= _save.SuccessStartAt) { _saved = true; SavePlayerData(_saveSide); }     // 「通信に成功しました」が出たら、保存
            if (_save.Finished(Env.Now)) { _save.Dispose(); _save = null; }
        }
        bool panelOpen = _card != null && _card.SidePanelActive(Env.Now);   // 「どちらの太鼓で」が出ているあいだは、F/J などは、その画面のもの
        if (_already != null && _already.Finished(Env.Now)) { _already.Dispose(); _already = null; }
        int keyNo = _card == null && _already == null && _start >= 0 ? CardLoad.KeyNumber(ctx) : 0;
        if (keyNo > 0 && InUse(keyNo)) { if (!_modeConfirmed) _already = new CardAlready(ctx, Env.Now); keyNo = 0; }       // もう使っているカード
        if (_card == null && _start >= 0 && (keyNo > 0 || DevCard())) { _pendingCardNo = keyNo > 0 ? keyNo : 1; _card = NewCard(ctx); _card.Start(Env.Now); _cardHides = _joinedL || _joinedR; _cardStartedAt = Env.Now; }   // Entry に入ったあと (ゲストで入ったあとも) 1〜9 で、カードの演出
        if (_start >= 0 && !panelOpen && _card == null && _already == null)
        {
            bool leftHit = ctx.Input.Pressed(Pad.DonL) || ctx.Input.Pressed(Pad.DonR) || DevStart();
            bool rightHit = ctx.Input.Pressed(Pad.DonL2) || ctx.Input.Pressed(Pad.DonR2) || DevStartR();
            if (leftHit) { if (_joinedL) { if (_unpaidL) TryUnlock(true); else DecideMode(); } else TryJoin(left: true); }      // F / J = 左側 (入っているなら、モードを決める)
            if (rightHit) { if (_joinedR) { if (_unpaidR) TryUnlock(false); else DecideMode(); } else TryJoin(left: false); }   // V / N = 右側
        }
        if (_joinSide >= 0 && _start >= 0 && _card == null && Env.Now >= Math.Max(_start + InFadeAt + FadeSec, _joinFrom)) { bool l = _joinSide == 0; _joinSide = -1; TryJoin(l, hit: false); }       // 画面が晴れてから、2 人目が入ってくる
        UpdateModeSelect(ctx);
        UpdateNameRing(ctx);
        if (LeaveFadeAt >= 0 && _bgm != null) _bgm.Volume = 1f - (float)Math.Clamp((Env.Now - LeaveFadeAt) / LeaveFadeSec, 0, 1);   // BGM も、黒フェードと同じ長さで、小さくなる
        if (LeaveFadeAt >= 0 && !_leftForSongSelect && Env.Now >= LeaveFadeAt + LeaveFadeSec + LeaveWaitSec) { _leftForSongSelect = true; StorePlayers(); PlayerSession.Ai = _modeMenu.Selected == ModeMenu.Ai || PlayerSession.DevAi; Console.WriteLine($"[leave] 黒フェード開始 {LeaveFadeAt:0.00} 秒 → 選曲 {Env.Now:0.00} 秒 (新規={NewAccount})"); ctx.Scenes.Change(_modeMenu.Selected == ModeMenu.Dan ? new DanSelectScene(ctx) : new SongSelectScene(ctx)); }
        if (DevModeKey('F')) DecideMode();   // 開発用: MT_MODEKEYS="F@秒"
        if (_modeBarAt >= 0 && !_modeSoundPlayed && Env.Now - _modeBarAt >= ModeBar.FullyShownSec + ModeSelectDelay && Env.Now >= _joinVoiceEnd + AfterJoinVoiceSec) { _modeSoundPlayed = true; Sfx.Play(_modeSelect); }
        if (Credits.Coins != _barTextCoins) { RenderBarText(ctx); _coin.PrepareCreditOnly(Credits.Coins); }
        if (_start >= 0 && Env.Now - _start >= FireworksAt) _fireworks.Update(Env.Now);   // ぼかしが出きってから、花火を出しはじめる
        if (NameEntry && !_nameInputPlayed && Env.Now >= NameBgStart + NameBgSec) { _nameInputPlayed = true; Sfx.Play(_nameInput); Console.WriteLine($"[name] {Env.Now:0.00} NameInput (背景が出はじめて {Env.Now - NameBgStart:0.00} 秒、長さ {(_nameInput?.Length ?? 0) / 2.0 / AudioUtil.OutRate:0.00} 秒)"); }      // 背景が出きって、文字をえらべるようになったとき、1 回
        if (NewAccount && !_nameBgmTried) { _nameBgmTried = true; _nameBgm = LoopBgm.Load("nameentry"); }         // 先に、読んでおく (読めなくても、1 回だけ)
        if (NameEntry && !_nameBgmSwitched && _nameBgm != null && _bgm != null)      // 名前を決める場面に入ったら、いまの BGM の同じ場所から、nameentry に切りかえる
        {
            _nameBgmSwitched = true;
            var nb = LoopBgm.Continue(_nameBgm, _bgm);
            if (nb != null) { _bgm.Dispose(); _bgm = nb; nb.Start(); Console.WriteLine($"[name] {Env.Now:0.00} BGM を nameentry に切りかえた"); }
        }
        if (_start >= 0) return;
        _start = Env.Now;                  // 最初のフレーム: フェード (と音) の始まり
        _bgm?.Start();
    }

    /// <summary>バーの上の文字。1 人プレイは、いつも「太鼓をたたいてスタート!」。2 人プレイは、1 枚なら「あと1コイン」、2 枚以上なら「太鼓をたたいてスタート!」。描画の外で呼ぶこと。</summary>
    private void RenderBarText(GameContext ctx)
    {
        _barTextCoins = Credits.Coins;
        string start = "太鼓をたたいてスタート!";
        string p2 = Credits.Coins >= 2 ? start : "あと1コイン";
        var labels = new (string Text, float X, float Y, bool Dark)[]   // バーの中心からのずれ (px)。Dark = 黒い文字に白い縁
        {
            ("１人プレイ", -316, -86, true), (start, 182, -86, false),
            ("２人プレイ", -308, 90, true), (p2, 182, 90, false),
        };
        var gd = ctx.Gd;
        _barText?.Dispose();
        _barText = new RenderTarget2D(gd, _creditBar.Width, _creditBar.Height);
        gd.SetRenderTarget(_barText);
        gd.Clear(Color.Transparent);
        ctx.Sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);   // 透明な下地に重ねると、乗算済みの色になる
        var font = ctx.Fonts.Get(FontRole.Main, BarTextSize);
        foreach (var (text, dx, dy, dark) in labels)
        {
            var size = TextDraw.MeasureSpaced(font, text, FontRole.Main);
            var pos = new Vector2(_creditBar.Width / 2f + dx - size.X / 2f, _creditBar.Height / 2f + dy - size.Y / 2f);
            TextDraw.OutlinedSpaced(ctx.Sb, font, FontRole.Main, text, pos, dark ? Color.Black : Color.White, dark ? Color.White : Color.Black, BarTextOutline);
        }
        ctx.Sb.End();
        gd.SetRenderTarget(null);
    }

    // MT_CARD2=秒: Entry で、その時刻に 1 を押したことにする (動作の確認用)
    private double _devCardAt = double.TryParse(Environment.GetEnvironmentVariable("MT_CARD2"), out var cd) ? cd : -1;
    private bool DevCard() { if (_devCardAt < 0 || _start < 0 || Env.Now - _start < _devCardAt) return false; _devCardAt = -1; return true; }

    // MT_COIN2=秒: Entry で、その時刻に Insert を押したことにする (動作の確認用)
    private double _devCoinAt = double.TryParse(Environment.GetEnvironmentVariable("MT_COIN2"), out var c) ? c : -1;
    private bool DevCoin()
    {
        if (_devCoinAt < 0 || _start < 0 || Env.Now - _start < _devCoinAt) return false;
        _devCoinAt = -1;
        return true;
    }

    // MT_MODEKEYS="K@6.0,D@7.0": Entry で、その時刻に、そのキーを押したことにする (動作の確認用)
    private readonly System.Collections.Generic.List<(double At, char Key, bool Done)> _devModeKeys = ParseModeKeys();
    private static System.Collections.Generic.List<(double, char, bool)> ParseModeKeys()
    {
        var l = new System.Collections.Generic.List<(double, char, bool)>();
        foreach (var p in (Environment.GetEnvironmentVariable("MT_MODEKEYS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        { var a = p.Split('@'); if (a.Length == 2 && double.TryParse(a[1], out var t)) l.Add((t, char.ToUpper(a[0][0]), false)); }
        return l;
    }
    private bool DevModeKey(char k)
    {
        for (int i = 0; i < _devModeKeys.Count; i++)
            if (!_devModeKeys[i].Done && _devModeKeys[i].Key == k && _start >= 0 && Env.Now - _start >= _devModeKeys[i].At) { _devModeKeys[i] = (_devModeKeys[i].At, k, true); return true; }
        return false;
    }

    /// <summary>F / J (V / N) で、いま選んでいるモードに決める。dong が鳴って、選んでいるバーの黄色い枠が、白く光る。</summary>
    private void DecideMode()
    {
        if (_unpaidL || _unpaidR) return;                      // グレーアウトのあいだは、決められない
        if (_modeBarAt < 0 || _card != null || _modeConfirmed) return;
        if (Env.Now - _modeBarAt < ModeMenu.ReadySec) return;   // バーが出きるまでは、決められない
        _modeFrozen = ModeTimer().Value;
        _modeConfirmed = true;
        _modeMenu.Confirm(Env.Now);
        Sfx.Play(_dong);
        PlayGlad();
        Console.WriteLine("[mode] 決定: " + _modeMenu.SelectedName);
    }

    /// <summary>D (上) / K (下) で、あそびかたを選ぶ。</summary>
    private void UpdateModeSelect(GameContext ctx)
    {
        if (_unpaidL || _unpaidR) return;                      // グレーアウトのあいだは、選べない
        if (_modeBarAt < 0 || _card != null || _modeConfirmed) return;
        if (EnsoOnly) { if (_modeMenu.Selected != ModeMenu.Enso) _modeMenu.ResetToEnso(); return; }   // 2 人のときは、演奏ゲームだけ
        if (Env.Now - _modeBarAt < ModeMenu.ReadySec) return;
        // 左 (1 人) は D / K、右だけで入っているときは C / M (右側のカ)
        if (_already != null) return;
        bool rightOnly = _joinedR && !_joinedL;
        var up = rightOnly ? Pad.KaL2 : Pad.KaL;
        var down = rightOnly ? Pad.KaR2 : Pad.KaR;
        if ((ctx.Input.Pressed(up) || DevModeKey('D')) && _modeMenu.Move(-1, Env.Now)) Sfx.Play(_ka);
        if ((ctx.Input.Pressed(down) || DevModeKey('K')) && _modeMenu.Move(+1, Env.Now)) Sfx.Play(_ka);
    }

    /// <summary>カードで、ひだり / みぎ を決めたとき。コインは使わない。その側のキャラが、もう一度入り、モードも、もう一度出る。</summary>
    private void JoinFromCard(bool left)
    {
        _cardNo[left ? 0 : 1] = _pendingCardNo;
        LoadAccount(left ? 0 : 1);
        _charaNo[left ? 0 : 1] = _acct[left ? 0 : 1]?.Chara ?? 0;
        if (_ctxRef != null) LoadChara(_ctxRef, _charaNo[left ? 0 : 1]);
        bool second = left ? _joinedR : _joinedL;
        bool wasJoined = left ? _joinedL : _joinedR;     // もう、ゲストなどで入っている側を、カードで上書きするとき
        if (!_joinedAtSet) { _joinedAt = Env.Now - 10; _joinedAtSet = true; }     // CreditBar は、もう出さない
        if (left) { _joinedL = true; _cardPlayerL = true; _joinTimeL = Env.Now; } else { _joinedR = true; _cardPlayerR = true; _joinTimeR = Env.Now; }
        _modeBarAt = Env.Now + ArrivalSec / 3;           // モードも、はじめから
        _modeTimerPaused = 0; _modeConfirmed = false; _modeFrozen = -1; _modeMenu.ClearConfirm();      // タイマーも、60 から
        if (!wasJoined)                                  // 上書きのときは、コインはもう使っているので、グレーアウトしない (コインも使わない)
        {
            bool paid = Credits.TryConsume();            // コインがなければ、コインを入れて太鼓を叩くまで、グレーアウト
            if (left) { _unpaidL = !paid; _unlockAtL = -1; } else { _unpaidR = !paid; _unlockAtR = -1; }
        }
        // コインがなくてグレーアウトの側があるあいだは、CreditBar だけ (モードは、コインを入れて太鼓を叩いてから)
        if (_unpaidL || _unpaidR) _modeBarAt = -1;
        _modeSoundPlayed = false;
        PlayJoinVoice(second ? _join2P : _join1P);
    }

    /// <summary>グレーアウトの側の太鼓を叩いたとき、コインがあれば、1 枚つかって解除する。10combo_full と、join の声が流れる。タイマーは、そのまま。</summary>
    private void TryUnlock(bool left)
    {
        if (!Credits.TryConsume()) return;
        if (left) { _unpaidL = false; _unlockAtL = Env.Now; } else { _unpaidR = false; _unlockAtR = Env.Now; }
        if (_modeBarAt < 0 && !_unpaidL && !_unpaidR) { _modeBarAt = Env.Now + CreditBarGoneSec + ArrivalSec / 3; _modeSoundPlayed = false; }     // CreditBar が消えてから、モードを出す
        if (!_unpaidL && !_unpaidR) _joinedAt = Env.Now;     // 解けたら、CreditBar は、入ったときと同じ光り方をして、消える
        Sfx.Play(_dong);
        PlayJoinVoice(left ? _join1P : _join2P);        // グレーアウトが解けるときの声は、Glad ではなく join
    }

    // CreditBar が出きっているあいだ、hit_taiko を、鳴りおわって 0.5 秒置きに流す。出なおしたら、すぐ流す
    private void UpdateHitTaiko()
    {
        bool shown = _start >= 0 && Env.Now - _start >= BarAt + FadeSec && _card == null && _save == null && !NameEntry
                     && (!_joinedAtSet || (_unpaidL && _joinedL) || (_unpaidR && _joinedR));
        if (!shown) { _hitTaikoNext = -1; return; }
        if (_hitTaiko == null || (_hitTaikoNext >= 0 && Env.Now < _hitTaikoNext)) return;
        Sfx.Play(_hitTaiko);
        _hitTaikoNext = Env.Now + _hitTaiko.Length / 2.0 / 48000 + HitTaikoGapSec;
    }

    private double _devStartRAt = double.TryParse(Environment.GetEnvironmentVariable("MT_STARTR"), out var dr) ? dr : -1;   // MT_STARTR=秒: 右側 (V/N) を押したことにする
    /// <summary>その側が、まだ入っていなくて、コインが 1 枚以上あれば、コインを 1 枚つかって入る。</summary>
    private void TryJoin(bool left, bool hit = true)
    {
        if (left ? _joinedL : _joinedR) return;
        if (!Credits.TryConsume()) return;
        bool second = left ? _joinedR : _joinedL;                // もう片方が先に入っていれば、2P
        if (!_joinedAtSet) { _joinedAt = Env.Now; _joinedAtSet = true; }     // バーの点滅と消えるのは、最初に入ったときだけ
        double appear = Math.Max(Env.Now, _joinedAt + CreditBarGoneSec);   // どんちゃんとバーは、CreditBar が消えてから出る (ネームプレートは、すぐ)
        if (left) { _joinedL = true; _joinTimeL = Env.Now; } else { _joinedR = true; _joinTimeR = Env.Now; }   // どんちゃんは、CreditBar が光りはじめるとき (= 入ったとき) に、登場をはじめる
        if (_modeBarAt < 0 && !_unpaidL && !_unpaidR) _modeBarAt = appear + ArrivalSec / 3;
        if (second) { _modeTimerResetAt = Env.Now; _modeTimerPaused = 0; }   // 2 人目が入ると、タイマーは 60 に戻る
        if (hit) Sfx.Play(_dong);
        PlayJoinVoice(second ? _join2P : _join1P);
    }

    private bool DevStartR()
    {
        if (_devStartRAt < 0 || _start < 0 || Env.Now - _start < _devStartRAt) return false;
        _devStartRAt = -1;
        return true;
    }

    private bool DevStart()
    {
        if (_devStartAt < 0 || _start < 0 || Env.Now - _start < _devStartAt) return false;
        _devStartAt = -1;
        return true;
    }

    /// <summary>バーの、色のある所 (黒い縁以外) だけを白くした画像。点滅で、バーの上に重ねる。</summary>
    /// <summary>帯の画像の、いちばん下の行の形 (幅) で、黒い線の画像を作る。</summary>
    internal static Texture2D MakeBottomLine(GraphicsDevice gd, Texture2D band, int h)
    {
        var px = new Color[band.Width * band.Height];
        band.GetData(px);
        int last = band.Height - 1;
        while (last > 0) { bool any = false; for (int x = 0; x < band.Width && !any; x++) any = px[last * band.Width + x].A > 128; if (any) break; last--; }   // 帯の、いちばん下の、見える行
        BandBottom = last;
        var line = new Color[band.Width * h];
        for (int x = 0; x < band.Width; x++)
        {
            byte a = px[last * band.Width + x].A;                 // 乗算済みアルファ: 黒は、(0,0,0,a)
            for (int y = 0; y < h; y++) line[y * band.Width + x] = new Color((byte)0, (byte)0, (byte)0, a);
        }
        var t = new Texture2D(gd, band.Width, h);
        t.SetData(line);
        return t;
    }

    private static Texture2D MakeWhite(GraphicsDevice gd, Texture2D src)
    {
        var px = new Color[src.Width * src.Height];
        src.GetData(px);
        for (int i = 0; i < px.Length; i++)
        {
            var c = px[i];                       // 乗算済みアルファ
            if (c.A == 0) { px[i] = Color.Transparent; continue; }
            float lum = (c.R + c.G + c.B) / 3f / c.A;                 // 元の明るさ (0〜1)
            float w = Math.Clamp((lum - 0.25f) / 0.3f, 0f, 1f);       // 黒い縁は 0 (光らない)、黄色は 1
            byte a = (byte)(c.A * w);
            px[i] = new Color(a, a, a, a);
        }
        var t = new Texture2D(gd, src.Width, src.Height);
        t.SetData(px);
        return t;
    }

    // 次の画面に、入った人を渡す
    private void StorePlayers()
    {
        for (int i = 0; i < 2; i++)
        {
            if (!_kept[i]) { PlayerSession.Options[i] = new PlayOptions(); PlayerSession.LastCourse[i] = null; }
            PlayerSession.Options[i].ResetSpecial();
            bool joined = i == 0 ? _joinedL : _joinedR, card = i == 0 ? _cardPlayerL : _cardPlayerR;
            if (!joined) { PlayerSession.Sides[i] = null; continue; }
            string name = !card ? PlayerNames.Guest(i) : _acct[i]?.Name ?? string.Concat(_name[i]);
            PlayerSession.Sides[i] = new SideInfo(card, name, _acct[i]?.ScoreBoard ?? NewScoreBoard, _charaNo[i], card ? _cardNo[i] : 0) { Plate = _acct[i]?.Plate ?? "", Title = _acct[i]?.Title ?? "" };
        }
    }

    /// <summary>ネームプレートの名前 (MainFont、白い文字に黒い縁)。描画の外で呼ぶこと。</summary>
    private RenderTarget2D RenderPlateText(GameContext ctx, string name, float dx = 0, bool hasTitle = false, string title = "", bool dan = false)
    {
        var gd = ctx.Gd;
        var rt = new RenderTarget2D(gd, _plateBase.Width, _plateBase.Height);
        gd.SetRenderTarget(rt);
        gd.Clear(Color.Transparent);
        ctx.Sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        var c = PlateTextOffset + new Vector2(dx, hasTitle ? TitledTextDownPx : 0); if (dan) c.X = DanBadge.NameCx;   // 称号 (NewPlayerPlate や、数字のフォルダの板の、上の帯) があるときは、文字を小さくして、下げる
        PlayerNames.DrawOnPlate(ctx, name, c, hasTitle ? PlateTextSize * TitledTextScale : PlateTextSize, PlateTextOutline, dan ? DanBadge.NameWidth : NamePlate.NameWidth);   // 白い文字に、黒い縁 (16 点)
        PlateArt.DrawTitle(ctx, title);
        ctx.Sb.End();
        gd.SetRenderTarget(null);
        return rt;
    }

    private static float FlashAlpha(double t)
    {
        if (t < 0 || t >= FlashPeriod * FlashCount) return 0f;
        double u = t % FlashPeriod / FlashPeriod;          // 1 回ぶんの中での位置 (0〜1)
        if (u >= FlashOnRatio) return 0f;                   // 後ろのすきまは、消えたまま (2 回が、つながって見えないように)
        return (float)(0.5 - 0.5 * Math.Cos(u / FlashOnRatio * 2 * Math.PI));   // 0 → 1 → 0 を、なめらかに
    }

    private static float BarTextBlink(double t)
    {
        t -= BarAt + FadeSec;          // バー (と文字) が出きってから
        if (t < 0) return 1f;
        t %= BlinkPeriod;
        if (t < FadeSec) return (float)(1 - t / FadeSec);
        t -= FadeSec;
        if (t < BlinkHold) return 0f;
        t -= BlinkHold;
        if (t < FadeSec) return (float)(t / FadeSec);
        return 1f;
    }

    private static float Fade(double t, double at) => (float)System.Math.Clamp((t - at) / FadeSec, 0, 1);

    /// <summary>画像の中心を、画面の中心 (+ オフセット) に合わせて描く。</summary>
    private static void DrawCentered(SpriteBatch sb, Texture2D tex, Vector2 offset, float alpha)
        => sb.Draw(tex, new Vector2(Gfx.W / 2f, Gfx.H / 2f) + offset, null, Color.White * alpha, 0, new Vector2(tex.Width / 2f, tex.Height / 2f), 1f, SpriteEffects.None, 0);

    public void Draw(GameContext ctx)
    {
        double t = Env.Now - _start;
        Gfx.Begin(ctx.Sb);
        DrawCentered(ctx.Sb, _bg, Vector2.Zero, 1f);
        _fireworks.Draw(ctx.Sb, Env.Now);                 // 花火 (背景の上、ぼかしの下)
        DrawCentered(ctx.Sb, _blur, Vector2.Zero, Fade(t, BlurAt));
        float lightAlpha = LightMin + (LightMax - LightMin) * (float)(0.5 + 0.5 * Math.Cos(t * 2 * Math.PI / LightPeriod));   // なめらかに、明るい → 暗い → 明るい
        ctx.Sb.End();
        Gfx.Begin(ctx.Sb, additive: true);                // 光は、加算合成
        foreach (var p in LightPos) ctx.Sb.Draw(_light, p - new Vector2(_light.Width / 2f, _light.Height / 2f), Color.White * lightAlpha);
        ctx.Sb.End();
        Gfx.Begin(ctx.Sb);
        float barVis = 1f;      // バーと文字の濃さ (点滅が終わったあと、消えていく)
        if (_joinedAtSet) barVis = (float)Math.Clamp(1 - (Env.Now - _joinedAt - FlashPeriod * FlashCount - BarGoneDelay) / BarGoneFade, 0, 1);
        if ((_unpaidL && _joinedL) || (_unpaidR && _joinedR)) barVis = 1;     // どんちゃんがグレーアウトしているあいだは、CreditBar が出ている
        if (_card != null) barVis = 0;     // カードで入るときは、CreditBar は出さない (参考画像に、ない)
        if (barVis > 0.002f)
        {
        DrawCentered(ctx.Sb, _creditBar, Vector2.Zero, Fade(t, BarAt) * barVis);
        float flash = FlashAlpha(Env.Now - _joinedAt);
        if (FlashLog && _joinedAtSet && Env.Now - _joinedAt < 0.8) Console.WriteLine($"[flash] t={Env.Now - _joinedAt:0.000} 白={flash:0.00}");
        if (_joinedAtSet && flash > 0.002f)    // 1P のバー (上の段) が、白く光る
        {
            var topRow = new Rectangle(0, 0, _barWhite.Width, _barWhite.Height / 2);
            ctx.Sb.Draw(_barWhite, new Vector2(Gfx.W / 2f - _barWhite.Width / 2f, Gfx.H / 2f - _barWhite.Height / 2f), topRow, Color.White * flash * barVis);
        }
        if (_barText != null) DrawCentered(ctx.Sb, _barText, Vector2.Zero, Fade(t, BarAt) * BarTextBlink(t) * barVis);
        }
        ctx.Sb.End();
        if (_modeBarAt >= 0 && !_cardHides && !NameEntry) { Gfx.Begin(ctx.Sb); _modeMenu.Draw(ctx, Env.Now - _modeBarAt, Env.Now, EnsoOnly); ctx.Sb.End(); }
        DrawChara(ctx, CharaNormal(0), CharaFull(0), _joinedL && !_cardHides, _joinTimeL, false, NewSide(false), _unpaidL, _unlockAtL);     // ネームプレートの後ろ
        DrawChara(ctx, CharaNormal(1), CharaFull(1), _joinedR && !_cardHides, _joinTimeR, true, NewSide(true), _unpaidR, _unlockAtR);
        DrawNameBackgrounds(ctx);
        Gfx.Begin(ctx.Sb);
        var pwL = Color.White * PlateAlpha(NewSide(false)); var pwR = Color.White * PlateAlpha(NewSide(true));   // 名前を決める画面へ行くとき、新しいアカウントの札は消える
        if (_joinedL && !_cardHides)
        {
            ctx.Sb.Draw(_plateBase, PlateBasePos, pwL);
            if (_cardPlayerL && _acctPlate[0] is { } artL) artL.Draw(ctx.Sb, PlateBasePos, pwL);
            else if (_cardPlayerL) { ctx.Sb.Draw(_newPlate1P, PlateBasePos, pwL); ctx.Sb.Draw(_titleLine1P!, PlateBasePos + new Vector2(0, BandBottom - 2), pwL); }   // 称号と白い部分の間に、黒い線
            ctx.Sb.Draw(_plateLeft, PlateLeftPos, pwL);      // 1P の丸は、板の左端
            if (_cardPlayerL && _donePlateText != null && _saveSide == 0 && _plateAt >= 0 && Env.Now >= _plateAt) ctx.Sb.Draw(_donePlateText, PlateBasePos, pwL);   // 決めた名前
            if (_cardPlayerL && _acctText[0] != null) ctx.Sb.Draw(_acctText[0], PlateBasePos, pwL);     // アカウントの名前
            if (!_cardPlayerL) ctx.Sb.Draw(_plateTextL, PlateBasePos, pwL);
        }
        if (_joinedR && !_cardHides)
        {
            ctx.Sb.Draw(_plateBase, PlateBasePosR, pwR);
            if (_cardPlayerR && _acctPlate[1] is { } artR) artR.Draw(ctx.Sb, PlateBasePosR, pwR);
            else if (_cardPlayerR) { ctx.Sb.Draw(_newPlate2P, PlateBasePosR, pwR); ctx.Sb.Draw(_titleLine2P!, PlateBasePosR + new Vector2(0, BandBottom - 2), pwR); }
            ctx.Sb.Draw(_joinedL ? _plate2PRight : _plateRight, PlateCirclePosR, pwR);   // 両側が入っていれば 2P、右だけなら 1P
            if (_cardPlayerR && _donePlateText != null && _saveSide == 1 && _plateAt >= 0 && Env.Now >= _plateAt) ctx.Sb.Draw(_donePlateText, PlateBasePosR, pwR);
            if (_cardPlayerR && _acctText[1] != null) ctx.Sb.Draw(_acctText[1], PlateBasePosR, pwR);
            if (!_cardPlayerR) ctx.Sb.Draw(_plateTextR, PlateBasePosR, pwR);
        }
        if (!_cardHides) { DrawScoreBoard(ctx, false); DrawScoreBoard(ctx, true); }     // アカウントを使っている人の、ScoreBoard
        DrawGuide(ctx);
        DrawCloud(ctx);
        ctx.Sb.End();
        Gfx.Begin(ctx.Sb);
        var ts = _card?.Timer(Env.Now) ?? (NameEntry ? NameTimer() : ModeTimer());
        _timer.Draw(ctx.Sb, ts.Item1, ts.Item2, ts.Item3);   // 右上のタイマー (60。カードの演出のあとは、数える)
        _timer.DrawLight(ctx.Sb, ts.Item4);
        if (_card != null && (_card.Started || t >= BlurAt))                // 背景の光 (ぼかし) が出はじめるフレームから、カード読み込みの演出
        {
            _card.Start(Env.Now);
            _card.DrawDim(ctx, Env.Now);                           // 背景を 50% グレーに (下の文字の下)
            _card.Draw(ctx, Env.Now);
        }
        _already?.Draw(ctx.Sb, Env.Now);
        ctx.Sb.End();
        _reader.Draw(ctx);                                // 右上の札・IC・QR (通信中・通信成功のときの、50% グレーの上。暗くならない。黒フェードよりは背面)
        Gfx.Begin(ctx.Sb);
        float leave = LeaveFadeAt >= 0 ? (float)Math.Clamp((Env.Now - LeaveFadeAt) / LeaveFadeSec, 0, 1) : 0f;
        Gfx.FillBlack(ctx.Sb, Math.Max(1f - Fade(t, InFadeAt), leave));   // 入りの黒フェード / 選曲へ行くときの黒フェード
        ctx.Sb.End();
        if (!(LeaveFadeAt >= 0 && Env.Now >= LeaveFadeAt + LeaveFadeSec + LeaveWaitSec)) _coin.Draw(ctx);   // 黒になって 0.1 秒後に、コインの表示が消える
    }

    // ---- どんちゃん / かっちゃんの登場 (画面の横の外から、横にまっすぐ入り、途中から斜めに落ちて、着地する。normal を流しながら) ----
    internal const int NormalFrames = 26;                      // normal の 0〜25 (リザルトの待っている動きも同じ)
    private const double NormalSpeed = 1.0;                      // normal をくり返す速さ (1 = 60fps)
    private const double ArrivalSec = 0.35;                    // 着地までの時間
    private const float BodyCenterX = 354f, BodyBottom = 524f;  // 720x640 のコマの中での、体の横の中心と、足元 (ふちの透明を除く)
    private static readonly Vector2 StartPoint = new(-201f, 771f);   // 体の (横の中心, 足元) の、最初の位置 (左側。体は、画面の外。まっすぐ右へ)
    private static readonly Vector2 CornerPoint = new(138f, 771f);   // ここまで横にまっすぐ進み、そこから、斜めに落ちる
    private static readonly Vector2 LandPoint = new(217f, 925f);     // 着地する位置 (左側)

    // 決まったあと: 10combo_full が終わったら (最後のコマで止まる)、黒フェード → 少し待って、コインの表示を消して、選曲へ
    private const double LeaveFadeSec = 0.25, LeaveWaitSec = 0.1, LeaveHoldSec = 0.25;
    private double FadeStart => LeaveStart + LeaveHoldSec;      // 10combo_full の最後のコマで止めて、0.25 秒まってから、フェードをはじめる
    /// <summary>黒フェードをはじめる時刻。10combo_full の最後のコマで止めて 0.25 秒まつ。名前を決めた人は、通信のあとの 10combo_full が終わってから。</summary>
    private double LeaveFadeAt => NewAccount ? (_plateAt >= 0 ? _plateAt + CharaFull(_saveSide).Duration + LeaveHoldSec : -1) : (LeaveStart >= 0 ? FadeStart : -1);
    private double LeaveStart => _modeMenu.ConfirmedAt < 0 ? -1 : _modeMenu.ConfirmedAt + Math.Max(CharaFull(0).Duration, CharaFull(1).Duration);
    private bool _leftForSongSelect;
    // 新しいアカウント (カードで入った人。名前がまだ空) のとき: 選曲へは行かず、名前を決める画面へ
    private bool NewAccount => NewSide(false) || NewSide(true);
    private bool NameEntry => NewAccount && LeaveStart >= 0 && Env.Now >= LeaveStart;
    private const double NameBgSec = 0.25, NameTimerSec = 100;
    private const float FloatPx = 15f;
    private double NameBgStart => LeaveStart + ArrivalSec;      // プレイヤーが完全に出ていってから、背景が出る
    private Texture2D? _nameBg1P, _nameBg2P, _circle1P, _circle2P, _slot1P, _slot2P, _slotNow, _ringNow, _ringOutline, _arrow, _slotOutline;
    // ---- 文字の円 (3 階層): 0 = ふつうの円、1 = その行の字 + もどる、2 = 小さい字があるときの、ふつう / 小さい字 + もどる ----
    private const float ArrowOffsetX = 73f, ArrowScale = 1.4f, ArrowLoopSec = 0.75f, ArrowTravel = 16f;   // 上の円の中心から左右へ 73px。参考画像から測った
    private const float RingStepSec = 0.12f, OutlineFadeSec = 0.75f, LayerFadeSec = 0.1f;
    private readonly int[] _lvl = new int[2];                    // いま選んでいる階層
    private readonly float[,] _lp = new float[2, 3];             // 階層ごとの、回っている位置
    private readonly int[,] _lt = new int[2, 3];                 // 階層ごとの、行き先
    private readonly float[,] _vis = new float[2, 3];            // 見えている度合い
    private readonly float[,] _lit = new float[2, 3];            // 0 = グレー (下の階層)、1 = ふつうの円
    private readonly int[] _row = new int[2];                    // 1 階層目で開いている行
    private readonly System.Collections.Generic.List<string>[] _name = { new(), new() };
    private bool _ringInit;
    // 「この名前でよろしいですか?」(CheckBox)。名前が 5 文字になるか、「おわる」を決めると、フェードで出る。D/K で、はい/いいえ
    private readonly double[] _chkAt = { -1, -1 };
    private readonly int[] _chkSel = new int[2];        // 0 = はい, 1 = いいえ
    private readonly bool[] _nameDone = new bool[2];    // 「はい」で、名前が決まった
    private const float CheckFadeSec = 0.25f;
    private readonly double[] _doneAt = { -1, -1 };   // 「はい」が決まった時刻 (CreditBar と同じ光り方)
    private CardLoad? _save;                          // 名前を決めたあとの「通信中」→「通信に成功しました」
    private int _pendingCardNo = 1; private readonly int[] _cardNo = { 1, 1 };   // かざしたカードの番号 (1〜9 キー)。Saves/{番号}/ に保存する
    // アカウント (Saves/{番号}/PlayerData.json がある人): 名前入力はしない。ScoreBoard を出す
    private sealed record Account(string Name, int ScoreBoard, int Chara) { public string Plate { get; init; } = ""; public string Title { get; init; } = ""; }
    private readonly PlateArt?[] _acctPlate = new PlateArt?[2];       // アカウントの帯      // Chara = どんちゃんの番号 (chara/default/ の「番号.名前」)
    private readonly Account?[] _acct = new Account?[2];
    private readonly RenderTarget2D?[] _acctText = new RenderTarget2D?[2];
    private GameContext? _ctxRef;
    private Texture2D? _scorePanel, _boardNum;
    private bool NewSide(bool right) => right ? _joinedR && _cardPlayerR && _acct[1] == null : _joinedL && _cardPlayerL && _acct[0] == null;
    private bool _saved;
    private bool _saveStarted; private int _saveSide; private double _plateAt = -1;   // _plateAt: 通信が終わって、背景が晴れて、0.075 秒あと。ネームプレートが出て、どんちゃんが 10combo_full
    private RenderTarget2D? _donePlateText;
    private const double PlateWaitSec = 0.075, ContentFadeSec = 0.25;
    private readonly bool[] _auto = new bool[2];      // 名前が 0 文字のまま、時間が 0: 自動で、1 文字決めて、「おわる」→「はい」
    private readonly double[] _autoAt = new double[2];
    private Texture2D? _selBoxWhite;
    private Texture2D? _checkBox1P, _checkBox2P, _selBox, _selBoxHi;
    private void OpenCheck(int side) { _chkAt[side] = Env.Now; _chkSel[side] = 0; }
    // 決めた文字が、まん中の円から、上の枠へ飛んでいく (弧をえがく)。着くと、枠に入り、円は一度消えて、また出る
    private readonly double[] _flyAt = { -1, -1 };
    private readonly string[] _flyCh = { "", "" };
    private readonly bool[] _flyLanded = new bool[2];
    private const double FlyDur = 0.5, RingBackDelay = 0.2, RingBackFade = 0.25;
    private const float RingBackFromScale = 1.35f;     // 出直すとき、円の輪は、この大きさから、元へちぢむ
    private float RingScale(int side) { float a = RingAlpha(side); return 1f + (RingBackFromScale - 1f) * (1f - a) * (1f - a); }   // ちぢむのは、はじめが速く、だんだんゆっくり
    private float RingAlpha(int side)
    {
        if (_flyAt[side] < 0) return 1f;
        double t = Env.Now - (_flyAt[side] + FlyDur);               // 飛んでいるあいだは、円はそのまま
        if (t < 0) return 1f;
        return (float)Math.Clamp((t - RingBackDelay) / RingBackFade, 0, 1);   // 着いたら消えて、少しして、また出る
    }
    private double _ringT = -1;
    private static readonly float[] LayerRadius = { 210f, 153f, 92f };
    private static readonly string[] RowKana = { "あいうえお", "かきくけこ", "さしすせそ", "たちつてと", "なにぬねの", "はひふへほ", "まみむめも", "やゆよ", "らりるれろ", "わをん" };
    private static readonly System.Collections.Generic.Dictionary<string, string[]> Variants = MakeVariants();   // 3 層目: 小さい文字、濁点、半濁点
    private static readonly string[] Symbols = { "～", "ー", "？", "！", "もどる" };                          //「～」を決めたときの、2 層目 (上から、時計まわり。「～」が最初)
    private static System.Collections.Generic.Dictionary<string, string[]> MakeVariants()
    {
        var d = new System.Collections.Generic.Dictionary<string, string[]>();
        string[] small = { "あ|ぁ", "い|ぃ", "う|ぅ", "え|ぇ", "お|ぉ", "や|ゃ", "ゆ|ゅ", "よ|ょ" };
        foreach (var p in small) { var a = p.Split('|'); d[a[0]] = new[] { a[1] }; }
        const string kBase = "かきくけこさしすせそたちつてとはひふへほ", kVoiced = "がぎぐげござじずぜぞだぢづでどばびぶべぼ";
        for (int i = 0; i < kBase.Length; i++) d[kBase[i].ToString()] = new[] { kVoiced[i].ToString() };
        d["つ"] = new[] { "っ", "づ" };
        const string hBase = "はひふへほ", hSemi = "ぱぴぷぺぽ";
        for (int i = 0; i < hBase.Length; i++) d[hBase[i].ToString()] = new[] { d[hBase[i].ToString()][0], hSemi[i].ToString() };
        return d;
    }
    private static int Wrap(int i, int n) => ((i % n) + n) % n;

    /// <summary>その階層の、並ぶ文字。出さないときは null。</summary>
    private string[]? LayerItems(int side, int L)
    {
        int lv = _lvl[side];
        if (L == 0) return RingLabels;
        int row = lv == 0 ? Wrap((int)Math.Round(_lp[side, 0]), RingLabels.Length) : _row[side];
        if (row == RowKana.Length) return L == 1 ? Symbols : null;       //「～」
        if (row > RowKana.Length) return null;
        var one = new string[RowKana[row].Length + 1];
        for (int i = 0; i < one.Length - 1; i++) one[i] = RowKana[row][i].ToString();
        one[^1] = "もどる";
        if (L == 1) return one;
        if (lv == 0) return null;
        string k = one[Wrap((int)Math.Round(_lp[side, 1]), one.Length)];
        if (!Variants.TryGetValue(k, out var vs)) return null;
        var r = new string[vs.Length + 2]; r[0] = k; vs.CopyTo(r, 1); r[^1] = "もどる"; return r;
    }

    private void EnterLevel(int side, int L)
    {
        if (L > _lvl[side]) { _lp[side, L] = 0; _lt[side, L] = 0; }
        _lvl[side] = L;
    }

    /// <summary>F / J (右の人は V / N) で決める。</summary>
    private void DecideLetter(int side)
    {
        int lv = _lvl[side];
        var items = LayerItems(side, lv);
        if (items == null) return;
        int idx = Wrap((int)Math.Round(_lp[side, lv]), items.Length);
        string it = items[idx];
        Sfx.Play(_dong);
        if (lv == 0)
        {
            if (idx <= RowKana.Length && _name[side].Count >= NameLength) return;      // 5 文字: 2 層目へは、進めない
            if (idx <= RowKana.Length) { _row[side] = idx; EnterLevel(side, 1); }
            else if (it == "もどる" && _name[side].Count > 0) _name[side].RemoveAt(_name[side].Count - 1);
            else if (it == "おわる" && _name[side].Count > 0) OpenCheck(side);
            return;                                            // 「～」「おわる」は、まだ
        }
        if (it == "もどる") { EnterLevel(side, lv - 1); return; }
        if (lv == 1 && LayerItems(side, 2) != null) { EnterLevel(side, 2); return; }
        if (_name[side].Count < NameLength) { _flyAt[side] = Env.Now; _flyCh[side] = it; _flyLanded[side] = false; return; }   // 上の枠へ飛んでいく
        EnterLevel(side, 0);
    }

    /// <summary>名前を決める画面で、D / K (右の人は C / M) で、円を回す。F / J (V / N) で決める。</summary>
    private void UpdateNameRing(GameContext ctx)
    {
        if (!NameEntry || Env.Now < NameBgStart + NameBgSec) { _ringT = Env.Now; return; }
        float dt = _ringT < 0 ? 0f : (float)(Env.Now - _ringT);
        _ringT = Env.Now;
        if (!_ringInit)
        {
            _ringInit = true;
            for (int s = 0; s < 2; s++) { _vis[s, 0] = 1; _vis[s, 1] = 1; _lit[s, 0] = 1; }
        }
        var K = Microsoft.Xna.Framework.Input.Keys.A;   // (型の指定用)
        bool timeUp = NameTimer().Value <= 0;
        bool devSide = true;
        for (int side = 0; side < 2; side++)
        {
            bool right = side == 1;
            if (!NewSide(right)) continue;
            var prev = right ? Pad.KaL2 : Pad.KaL;
            var next = right ? Pad.KaR2 : Pad.KaR;
            var ok1 = right ? Pad.DonL2 : Pad.DonL;
            var ok2 = right ? Pad.DonR2 : Pad.DonR;
            bool dev = devSide; devSide = false;                 // 開発用のキー (MT_MODEKEYS) は、最初の人だけ。E = 決定
            if (_nameDone[side])      // 決まったあと: 光りおわったら、通信の演出
            {
                if (!_saveStarted && Env.Now >= _doneAt[side] + FlashPeriod * FlashCount) { _saveStarted = true; _saveSide = side; _save = new CardLoad(ctx, "なまえがきまりました!"); _save.Start(Env.Now); _plateAt = _save.EndAt + PlateWaitSec; _donePlateText = RenderPlateText(ctx, string.Concat(_name[side]), 25, true); Console.WriteLine($"[name] 通信: {Env.Now:0.00} 秒、プレート: {_plateAt:0.00} 秒"); }
                continue;
            }
            if (_flyAt[side] >= 0)
            {
                if (!_flyLanded[side] && Env.Now >= _flyAt[side] + FlyDur) { _flyLanded[side] = true; _name[side].Add(_flyCh[side]); EnterLevel(side, 0); _lp[side, 0] = 0; _lt[side, 0] = 0; if (_name[side].Count >= NameLength) _lt[side, 0] = -1; }   // 枠に、文字が入る。出直すときは「あ」が上。5 文字なら、確認
                if (Env.Now >= _flyAt[side] + FlyDur + RingBackDelay + RingBackFade) _flyAt[side] = -1;
            }
            bool busy = _flyAt[side] >= 0;                       // 飛んでいるあいだは、押せない
            if (timeUp && !_nameDone[side] && _chkAt[side] < 0 && _name[side].Count == 0 && !_auto[side]) { _auto[side] = true; _autoAt[side] = Env.Now; }
            if (_auto[side] && _chkAt[side] < 0 && !busy && Env.Now >= _autoAt[side] && Math.Abs(_lp[side, _lvl[side]] - _lt[side, _lvl[side]]) < 0.01f)
            {
                int al = _lvl[side];
                var its = LayerItems(side, al);
                if (its != null)
                {
                    if (_name[side].Count == 0)                       // その場で、決める。「もどる」「おわる」の上なら、先頭の文字へ
                    {
                        string cur = its[Wrap((int)Math.Round(_lp[side, al]), its.Length)];
                        if (cur == "もどる" || cur == "おわる") { _lt[side, al] = 0; _autoAt[side] = Env.Now + 0.2; }
                        else { DecideLetter(side); _autoAt[side] = Env.Now + 0.3; }
                    }
                    else                                              // 1 文字入ったら、「おわる」へ移って、決める
                    {
                        int cur = Wrap(_lt[side, 0], RingLabels.Length), d = Wrap(RingLabels.Length - 1 - cur + RingLabels.Length / 2, RingLabels.Length) - RingLabels.Length / 2;
                        if (d != 0) { _lt[side, 0] += d; _autoAt[side] = Env.Now + 0.1; }
                        else { DecideLetter(side); _auto[side] = false; }
                    }
                }
            }
            if (timeUp && !_nameDone[side] && _name[side].Count > 0 && _flyAt[side] < 0 && !_auto[side])    // 時間が 0: 「はい」へ移って、決まる
            {
                if (_chkAt[side] < 0) OpenCheck(side);
                else if (Env.Now - _chkAt[side] >= CheckFadeSec) { _chkSel[side] = 0; _nameDone[side] = true; _doneAt[side] = Env.Now; Sfx.Play(_dong); }
            }
            if (_chkAt[side] >= 0 && !_nameDone[side])
            {
                if (Env.Now - _chkAt[side] < CheckFadeSec) continue;      // 出きるまで、押せない
                if (ctx.Input.Pressed(prev) || ctx.Input.Pressed(next) || (dev && (DevModeKey('D') || DevModeKey('K')))) { _chkSel[side] ^= 1; Sfx.Play(_ka); }
                if (ctx.Input.Pressed(ok1) || ctx.Input.Pressed(ok2) || (dev && DevModeKey('E')))
                {
                    Sfx.Play(_dong);
                    if (_chkSel[side] == 0) { _nameDone[side] = true; _doneAt[side] = Env.Now; }        // はい (このあとは、まだ)
                    else _chkAt[side] = -1;                                // いいえ: 文字を選ぶ画面にもどる
                }
                continue;
            }
            int lv = _lvl[side];
            var items = LayerItems(side, lv);
            if (items != null && !busy)
            {
                if (ctx.Input.Pressed(prev) || (dev && DevModeKey('D'))) { _lt[side, lv]--; Sfx.Play(_ka); }
                if (ctx.Input.Pressed(next) || (dev && DevModeKey('K'))) { _lt[side, lv]++; Sfx.Play(_ka); }
                if (ctx.Input.Pressed(ok1) || ctx.Input.Pressed(ok2) || (dev && DevModeKey('E'))) DecideLetter(side);
            }
            lv = _lvl[side];
            for (int L = 0; L < 3; L++)
            {
                float d = _lt[side, L] - _lp[side, L], step = dt / RingStepSec;      // 等速
                _lp[side, L] = Math.Abs(d) <= step ? _lt[side, L] : _lp[side, L] + Math.Sign(d) * step;
                float fs = dt / LayerFadeSec;
                float visT = lv >= L - 1 && lv <= L ? 1f : 0f, litT = lv >= L ? 1f : 0f;
                _vis[side, L] = MoveToward(_vis[side, L], visT, fs);
                _lit[side, L] = MoveToward(_lit[side, L], litT, fs);
                if (L > 0 && lv < L && _lit[side, L] <= 0.001f) { _lp[side, L] = 0; _lt[side, L] = 0; }   // グレーになりきったら、もとの位置へ
            }
        }
    }
    private static float MoveToward(float v, float to, float step) => Math.Abs(to - v) <= step ? to : v + Math.Sign(to - v) * step;
    // 円状に並べる文字 (参考画像): 上から時計まわり。まん中 (背景の左上から (467, 533))、半径 210
    private static readonly string[] RingLabels = { "あ", "か", "さ", "た", "な", "は", "ま", "や", "ら", "わ", "～", "もどる", "おわる" };
    private static readonly Vector2 RingCenterInBg = new(467f, 533f);
    private const float RingRadius = 210f;
    private const int NameLength = 5;                                  // 名前の長さ (枠の数)
    private static readonly Vector2 SlotFirstInBg = new(227f, 203f);   // 1 つ目の枠の中心 (背景の左上から)
    private const float SlotStep = 120f;
    private const string TitleText = "なまえをえらぼう!";
    private static readonly Vector2 TitleLeftCenterInBg = new(73f, 105f);   // 文字の左端と、縦の中心
    private static string SavesDir(int cardNo) => Favorites.SavesDir(cardNo);

    /// <summary>Saves/{カード番号}/PlayerData.json があれば、アカウントとして読む (なければ、新しいアカウント)。</summary>
    private static Account? ReadAccount(int cardNo)
    {
        try
        {
            string p = Path.Combine(SavesDir(cardNo), "PlayerData.json");
            if (!Skin.Exists(p)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(Skin.ReadAllText(p));
            var r = doc.RootElement;
            string name = r.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
            int board = r.TryGetProperty("ScoreBoard", out var b) && b.TryGetInt32(out var bi) ? Math.Clamp(bi, 0, 4) : 0;
            int chara = r.TryGetProperty("Chara", out var cj) && cj.TryGetInt32(out var ci) ? Math.Max(0, ci) : 0;      // 書いていなければ、どんちゃん
            return name.Length == 0 || PlayerCard.Read(cardNo) is not { } card ? null : new Account(name, board, chara) { Plate = card.Plate, Title = card.Title };      // 名前がなければ、まだ新しいアカウント
        }
        catch (Exception ex) { Console.WriteLine($"[account] 読めませんでした ({ex.Message})"); return null; }
    }

    private void LoadAccount(int side)
    {
        _acctText[side]?.Dispose(); _acctText[side] = null;
        _acct[side] = ReadAccount(_cardNo[side]);
        _counts[side] = ScoreBoardView.Counts(_cardNo[side], _acct[side]?.ScoreBoard ?? NewScoreBoard);
        if (_acct[side] != null && _ctxRef != null) _acctText[side] = RenderPlateText(_ctxRef, _acct[side]!.Name, 25, true, _acct[side]!.Title, DanBadge.Has(_cardNo[side]));
        _acctPlate[side]?.Dispose(); _acctPlate[side] = _acct[side] is { } a && _ctxRef != null ? new PlateArt(_ctxRef, a.Plate, side, _cardNo[side]) : null;
    }

    /// <summary>1 人だけ入っているとき、あいている側に、雲を出す。カードの演出や、名前を決める画面のあいだは、出さない。</summary>
    private void DrawCloud(GameContext ctx)
    {
        bool one = _joinedL ^ _joinedR;
        if (!one || _joinSide >= 0 || _card != null || NameEntry || _cardHides) { _cloudSince = -1; return; }
        if (_cloudSince < 0) _cloudSince = Env.Now;
        _cloud.Draw(ctx.Sb, right: _joinedL, CloudPrompt.Alpha(Env.Now, _cloudSince), Credits.Coins);     // 左が入っていれば、右に出す
    }

    /// <summary>左上の操作ガイド (Large)。IC カードを読むあいだは、パッと消える。</summary>
    private void DrawGuide(GameContext ctx)
    {
        if (_card != null) { _guideAfterCard = true; _guideBase = -1; }
        if (_start < 0 || _card != null || NameEntry) return;      // 名前を決める画面 (参考画像) には、出ていない
        if (_guideAfterCard && _guideBase < 0)
        {
            if (_modeBarAt < 0) { _guide?.Draw(ctx.Sb, GuidePos, Env.Now, 1f); return; }     // CreditBar だけのあいだは、そのまま出しておく
            if (Env.Now < _modeBarAt) return;
            _guideBase = Env.Now;
        }
        if (_guideBase < 0)
        {
            double bar = _start + BarAt;                     // CreditBar が出はじめる時刻
            if (Env.Now >= bar) _guideBase = bar;
            else if (_modeBarAt >= 0 && Env.Now >= _modeBarAt) _guideBase = _modeBarAt;
            else return;
        }
        double s = Env.Now - _guideBase - GuideDelaySec;
        if (s < 0) return;
        LoadGuide(ctx);     // ふつうは、画面を作るときに読み終わっている
        // 左から、すっと入ってくる (フェードではない)。だんだん遅くなって止まる
        float sp = (float)Math.Clamp(s / GuideSlideSec, 0, 1), ease = 1f - (1f - sp) * (1f - sp);
        _guide?.Draw(ctx.Sb, GuidePos - new Vector2((1f - ease) * (GuideWidth + GuidePos.X), 0), s, 1f);
        double e = s - GuideBgDelaySec;                      // 出た 0.25 秒後に、Large_bg が大きくなりながら消える
        if (_guideBg != null && e >= 0 && e < GuideBgSec)
        {
            float p = (float)(e / GuideBgSec);
            ctx.Sb.Draw(_guideBg, GuideBgPos + GuideBgCenter, null, Color.White * (1 - p), 0f, GuideBgCenter, 1f + (float)(GuideBgMaxScale - 1) * p, SpriteEffects.None, 0f);
        }
    }

    /// <summary>あそびかたの画像を読む (重いので、描くときではなく、画面を作るときに、1 回だけ)。</summary>
    private void LoadGuide(GameContext ctx)
    {
        if (_guideTried) return;
        _guideTried = true;
        ImageSeq.Get(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "ControlGuide", "Small_00"));     // SideSelect の連番は、先に読んでおく (カードをかざしたとき、止まらないように)
        ImageSeq.Get(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "ControlGuide", "Small_01"));
        string dir = Path.Combine(Env.Default, "graphics", "99.global", "ControlGuide");
        string aup = Path.Combine(dir, "Large", "Anime.aup2"), bg = Path.Combine(dir, "Large_bg.png");
        _guide = AupAnimation.Load(ctx.Gd, aup);      // なければ、出さない
        if (Skin.Exists(bg)) _guideBg = Gfx.LoadTexture(ctx.Gd, bg);
        if (_guide != null) Console.WriteLine($"[guide] Large {_guide.Frames} コマ ({_guide.Rate}fps)");
    }

    private readonly int[]?[] _counts = new int[]?[2];                 // 板の数字 (カードを読んだときに数える)
    private const int NewScoreBoard = 4;                              // 新規作成の ScoreBoard (PlayerData.json にも、これを書く)

    /// <summary>アカウントを使っている人の、ScoreBoard (ScorePanel の 5 つのうちの 1 つ) と、数字。</summary>
    private void DrawScoreBoard(GameContext ctx, bool right)
    {
        int side = right ? 1 : 0;
        var a = _acct[side];
        if (!(right ? _joinedR && _cardPlayerR : _joinedL && _cardPlayerL)) return;
        if (a == null && NameEntry && Env.Now >= NameBgStart) return;      // 新規作成: 名前を決める背景が出たら、ネームプレートと同じに、消える
        int board = a?.ScoreBoard ?? NewScoreBoard;                          // 新規作成は、初期の ScoreBoard
        _scorePanel ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "02.SongSelect", "ScorePanel.png"));
        _boardNum ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "02.SongSelect", "board_num.png"));
        ScoreBoardView.Draw(ctx.Sb, _scorePanel, _boardNum, right, board, _counts[side]);
    }

    /// <summary>Saves/{カード番号}/PlayerData.json に、名前などを書く (Content フォルダのとなり)。</summary>
    private void SavePlayerData(int side)
    {
        try
        {
            string root = Directory.GetParent(Env.Content)?.FullName ?? AppContext.BaseDirectory;
            string dir = SavesDir(_cardNo[side]);
            Directory.CreateDirectory(dir);
            var data = new System.Collections.Generic.Dictionary<string, object>
            {
                ["Name"] = string.Concat(_name[side]),
                ["Nameplate"] = side == 1 ? "default_p2" : "default_p1",     // default_p1 / default_p2、または NamePlate/ の数字フォルダの数字
                ["ScoreBoard"] = NewScoreBoard,
                ["Chara"] = _charaNo[side],
            };
            var opt = new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            File.WriteAllText(Path.Combine(dir, "PlayerData.json"), System.Text.Json.JsonSerializer.Serialize(data, opt));
            Console.WriteLine($"[save] {Path.Combine(dir, "PlayerData.json")}");
        }
        catch (Exception e) { Console.WriteLine($"[save] 保存できませんでした ({e.Message})"); }
    }

    private void DrawCheck(GameContext ctx, int side, float bgX, float bgY, Texture2D bg, float p)
    {
        string dir = Path.Combine(Env.Default, "graphics", "01.entry", "card", "NameEntry");
        _checkBox1P ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "CheckBox_1P.png"));
        _checkBox2P ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "CheckBox_2P.png"));
        _selBox ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "selection_box.png"));
        _selBoxHi ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "selection_box_highlight.png"));
        var box = side == 1 ? _checkBox2P : _checkBox1P;
        float a = p * (float)Math.Clamp((Env.Now - _chkAt[side]) / CheckFadeSec, 0, 1);
        var c = new Vector2(bgX + bg.Width / 2f, bgY + 267f + box.Height / 2f);      // 箱のまん中 (背景の左上から、267px 下に、箱の上)
        ctx.Sb.Draw(box, c, null, Color.White * a, 0f, new Vector2(box.Width / 2f, box.Height / 2f), 1f, SpriteEffects.None, 0f);
        void Mid(FontRole role, int size, string t, Vector2 pt, Color fill, Color? edge, float r)
        {
            var f = ctx.Fonts.Get(role, size);
            var m = TextDraw.MeasureSpaced(f, t, role);
            if (edge == null) TextDraw.Spaced(ctx.Sb, f, role, t, pt - m / 2f, fill * a);
            else TextDraw.OutlinedSpaced(ctx.Sb, f, role, t, pt - m / 2f, fill * a, edge.Value * a, r);
        }
        Mid(FontRole.Main, 46, "この名前でよろしいですか?", c + new Vector2(0, -127.5f), Color.White, Color.Black, 5f);
        Mid(FontRole.Sub, 26, "名前はあとから、SavesフォルダのPlayerData.jsonでかえられるよ", c + new Vector2(0, -77.5f), Color.White, new Color(50, 20, 10), 3f);
        string[] lab = { "はい", "いいえ" };
        for (int i = 0; i < 2; i++)
        {
            var bp = c + new Vector2(i == 0 ? -155f : 155f, 7.5f);
            bool on = _chkSel[side] == i;
            var bo = new Vector2(_selBox.Width / 2f, _selBox.Height / 2f);
            ctx.Sb.Draw(_selBox, bp, null, (on ? Color.White : new Color(115, 115, 115)) * a, 0f, bo, 0.9f, SpriteEffects.None, 0f);
            if (on) ctx.Sb.Draw(_selBoxHi, bp, null, Color.White * a, 0f, bo, 0.9f, SpriteEffects.None, 0f);
            if (i == 0 && _nameDone[side])                      // 決まったら、CreditBar と同じ光り方 (白く 2 回)
            {
                _selBoxWhite ??= MakeWhite(ctx.Gd, _selBox);
                ctx.Sb.Draw(_selBoxWhite, bp, null, Color.White * FlashAlpha(Env.Now - _doneAt[side]) * a, 0f, bo, 0.9f, SpriteEffects.None, 0f);
            }
            Mid(FontRole.Sub, 36, lab[i], bp, Color.Black, null, 0f);
        }
    }
    private (int Value, bool Gray, bool Red, float Light) NameTimer()
    {
        double e = Env.Now - (NameBgStart + NameBgSec);          // 背景が出きってから、数える
        if (e < 0) return ((int)NameTimerSec, false, false, -1);
        int k = (int)e, v = (int)NameTimerSec - k;
        if (v <= 0) return (0, false, true, -1);
        return (v, false, v <= ModeTimerRedAt, v <= ModeTimerRedAt ? (float)((e - k) / ModeTimerLightSec) : -1f);
    }
    /// <summary>文字の円盤: Circle/Small の 0.png (1P) / 1.png (2P) を、円状に並べる。mainfont の、白い字に黒い縁。背景といっしょに、95% から 100% に拡大しながら、フェードで出る。</summary>
    private void DrawRing(GameContext ctx, bool right, float bgX, float bgY, Texture2D bg, float p, float fadeMul = 1f)
    {
        string dir = Path.Combine(Env.Default, "graphics", "01.entry", "card", "NameEntry", "Circle", "Small");
        _circle1P ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "0.png"));
        _circle2P ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "1.png"));
        var circle = right ? _circle2P : _circle1P;
        _slot1P ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "..", "Large", "0.png"));
        _slot2P ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "..", "Large", "1.png"));
        _slotNow ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "..", "Large", "2.png"));
        _slotOutline ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "..", "Large", "2_Outline.png"));
        _ringNow ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "2.png"));
        _ringOutline ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "2_Outline.png"));
        _arrow ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "..", "..", "Arrow.png"));
        int side = right ? 1 : 0;
        float sc = 0.95f + 0.05f * p;
        p *= fadeMul;                                                         // 消えるときは、大きさは、そのまま
        var bgCenter = new Vector2(bgX + bg.Width / 2f, bgY + bg.Height / 2f);
        var ringCenter = new Vector2(bgX, bgY) + RingCenterInBg;
        void Label(string label, Vector2 pt, float a, Color fill, Color edge, int basePx = 0)
        {
            int size = (int)Math.Round((basePx > 0 ? basePx : label.Length > 1 ? 26 : 50) * sc);   // 「もどる」「おわる」は、円におさまる大きさ
            var font = ctx.Fonts.Get(FontRole.Main, size);
            var m = TextDraw.MeasureSpaced(font, label, FontRole.Main);
            TextDraw.OutlinedSpaced(ctx.Sb, font, FontRole.Main, label, pt - m / 2f, fill * a, edge * a, 5f * sc);
        }
        // 上の、名前の 5 つの枠 (Large)。つぎに入れる枠は、黄色
        var slot = right ? _slot2P : _slot1P;
        int filled = _name[side].Count;
        for (int k = 0; k < NameLength; k++)
        {
            var sp = new Vector2(bgX, bgY) + SlotFirstInBg + new Vector2(SlotStep * k, 0);
            sp = bgCenter + (sp - bgCenter) * sc;
            var t = k == filled ? _slotNow! : slot;
            ctx.Sb.Draw(t, sp, null, Color.White * p, 0f, new Vector2(t.Width / 2f, t.Height / 2f), sc, SpriteEffects.None, 0f);
            if (k < filled) Label(_name[side][k], sp, p, Color.White, Color.Black, 62);
            if (k == filled)                                   // いま入れる (黄色い) 枠も、2_Outline が、小さい円と同じように光る
                ctx.Sb.Draw(_slotOutline!, sp, null, Color.White * p * (1f - (float)(Env.Now % OutlineFadeSec) / OutlineFadeSec), 0f, new Vector2(_slotOutline!.Width / 2f, _slotOutline.Height / 2f), sc, SpriteEffects.None, 0f);
        }
        // 「なまえをえらぼう!」
        {
            var tf = ctx.Fonts.Get(FontRole.Main, (int)Math.Round(52 * sc));
            var tm = TextDraw.MeasureSpaced(tf, TitleText, FontRole.Main);
            var tp = new Vector2(bgX, bgY) + TitleLeftCenterInBg;
            tp = bgCenter + (tp - bgCenter) * sc;
            TextDraw.OutlinedSpaced(ctx.Sb, tf, FontRole.Main, TitleText, new Vector2(tp.X, tp.Y - tm.Y / 2f), Color.White * p, Color.Black * p, 5f * sc);
        }
        var origin = new Vector2(circle.Width / 2f, circle.Height / 2f);
        float pr = _chkAt[side] >= 0 ? 0f : p * RingAlpha(side);                                       // 円 (階層・まん中・矢印) の濃さ
        float rs = RingScale(side);
        bool flying = _flyAt[side] >= 0 && Env.Now < _flyAt[side] + FlyDur;   // まん中の円は、飛んでいくので、ない
        // まん中の、からの円 (いつも出ている)
        if (!flying) ctx.Sb.Draw(circle, bgCenter + (ringCenter - bgCenter) * sc, null, Color.White * pr, 0f, origin, sc, SpriteEffects.None, 0f);
        // 深い階層から先に描く (浅い階層が、手前)。グレーの円は、決めると 0.1 秒で、ふつうの円になる
        for (int L = 2; L >= 0; L--)
        {
            var items = LayerItems(side, L);
            float vis = _vis[side, L], lit = _lit[side, L];
            if (items == null || vis <= 0.001f) continue;
            int n = items.Length;
            float rpos = _lp[side, L], a = pr * vis;
            Vector2 At(double idx)
            {
                double ang = (idx - rpos) * 2 * Math.PI / n;     // 上から、時計まわり。位置が進むと、円は反時計まわりに回る
                var q = ringCenter + new Vector2((float)Math.Sin(ang), -(float)Math.Cos(ang)) * LayerRadius[L] * rs;
                return bgCenter + (q - bgCenter) * sc;
            }
            var tint = Color.Lerp(new Color(60, 50, 50), Color.White, lit);
            for (int i = 0; i < n; i++) ctx.Sb.Draw(circle, At(i), null, tint * a, 0f, origin, sc, SpriteEffects.None, 0f);
            // いま選んでいる文字: 上に、黄色い円。回っている間は、うすくなる
            int near = (int)Math.Round(rpos);
            float ya = a * lit * (1f - Math.Min(1f, 2f * Math.Abs(rpos - near)));
            if (ya > 0.001f) ctx.Sb.Draw(_ringNow!, At(near), null, Color.White * ya, 0f, origin, sc, SpriteEffects.None, 0f);
            // 文字は、円のあとに、1 回だけ描く (かさねると、黒い縁で、白い字が暗くなる)
            var fill = Color.Lerp(new Color(105, 95, 95), Color.White, lit);
            var edge = Color.Lerp(new Color(20, 15, 15), Color.Black, lit);
            for (int i = 0; i < n; i++) Label(items[i], At(i), a, fill, edge);
            // 2_Outline: 動かない。0.75 秒でフェードして消え、パッと出る、をくりかえす
            if (lit > 0.001f)
            {
                float ph = (float)(Env.Now % OutlineFadeSec) / OutlineFadeSec;
                ctx.Sb.Draw(_ringOutline!, At(rpos), null, Color.White * a * lit * (1f - ph), 0f, origin, sc, SpriteEffects.None, 0f);
            }
        }
        // 上の、選んでいる文字の、左右の青い矢印 (Arrow.png は左向き。右は、反転)。左右へゆっくり離れながら、消える。パッと出て、くりかえす
        {
            int al = _lvl[side];
            float ph = (float)(Env.Now % ArrowLoopSec) / ArrowLoopSec;
            float ar = (RingAlpha(side) >= 0.999f ? p : 0f) * _lit[side, al] * (1f - ph);   // 矢印は、輪が元の大きさにもどってから                  // 透明度 100% まで行って、消える
            float ax = (ArrowOffsetX + ArrowTravel * ph) * sc;          // 左右へ、離れていく
            var topPt = bgCenter + (ringCenter + new Vector2(0, -LayerRadius[al]) - bgCenter) * sc;
            var ao = new Vector2(_arrow.Width / 2f, _arrow.Height / 2f);
            float asc = sc * ArrowScale;
            ctx.Sb.Draw(_arrow, topPt + new Vector2(-ax, 0), null, Color.White * ar, 0f, ao, asc, SpriteEffects.None, 0f);
            ctx.Sb.Draw(_arrow, topPt + new Vector2(ax, 0), null, Color.White * ar, 0f, ao, asc, SpriteEffects.FlipHorizontally, 0f);
        }
        // つぎの階層がないときは、まん中の円が、選んでいる文字になる (「もどる」は、ふつうの赤い円のまま)
        {
            int lv = _lvl[side];
            var its = LayerItems(side, lv);
            if (its != null)
            {
                float rp = _lp[side, lv];
                int nr = (int)Math.Round(rp);
                string it = its[Wrap(nr, its.Length)];
                bool hasNext = lv == 0 ? Wrap(nr, its.Length) <= RowKana.Length : lv == 1 && it != "もどる" && _row[side] < RowKana.Length && Variants.ContainsKey(it);
                if (!hasNext && it != "もどる" && !flying)
                {
                    float ca = pr * _lit[side, lv] * (1f - Math.Min(1f, 2f * Math.Abs(rp - nr)));
                    var cp = bgCenter + (ringCenter - bgCenter) * sc;
                    ctx.Sb.Draw(_ringNow!, cp, null, Color.White * ca, 0f, origin, sc, SpriteEffects.None, 0f);
                    Label(it, cp, ca, Color.White, Color.Black);
                }
            }
        }
        // 決めた文字: まん中の円から、弧をえがいて、上の枠へ飛んでいく (たてに伸びた、黄色い円)
        if (_flyAt[side] >= 0 && Env.Now < _flyAt[side] + FlyDur)
        {
            float u = (float)((Env.Now - _flyAt[side]) / FlyDur);
            var p0 = RingCenterInBg;
            var p2 = SlotFirstInBg + new Vector2(SlotStep * _name[side].Count, 0);
            var c = new Vector2(p0.X + (p2.X - p0.X) * 0.65f, Math.Min(p0.Y, p2.Y) - 330f);   // 枠より上まで、ふくらむ
            var q = (1 - u) * (1 - u) * p0 + 2 * (1 - u) * u * c + u * u * p2;
            var vel = 2 * (1 - u) * (c - p0) + 2 * u * (p2 - c);
            float rot = (float)Math.Atan2(vel.X, -vel.Y);                                  // 進む向きに、細長くする
            var fp = bgCenter + (new Vector2(bgX, bgY) + q - bgCenter) * sc;
            ctx.Sb.Draw(_ringNow!, fp, null, Color.White * p, rot, origin, new Vector2(0.85f, 1.2f) * sc, SpriteEffects.None, 0f);
            Label(_flyCh[side], fp, p, Color.White, Color.Black);
        }
        if (_chkAt[side] >= 0) DrawCheck(ctx, side, bgX, bgY, bg, p);
    }

    private float PlateAlpha(bool newSide) => newSide && NameEntry && Env.Now >= NameBgStart && !(_plateAt >= 0 && Env.Now >= _plateAt) ? 0f : 1f;   // キャラが出ていく間は出たまま。Background が出る瞬間に、パッと消える

    /// <summary>NameEntry/Background_1P (2P) が、95% から 100% に拡大しながら、フェードで出る。</summary>
    private void DrawNameBackgrounds(GameContext ctx)
    {
        if (!NameEntry || Env.Now < NameBgStart) return;
        _nameBg1P ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "01.entry", "card", "NameEntry", "Background_1P.png"));
        _nameBg2P ??= Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "01.entry", "card", "NameEntry", "Background_2P.png"));
        float p = (float)Math.Clamp((Env.Now - NameBgStart) / NameBgSec, 0, 1);
        Gfx.Begin(ctx.Sb);
        for (int side = 0; side < 2; side++)
        {
            bool right = side == 1;
            if (!NewSide(right)) continue;
            var tex = right ? _nameBg2P : _nameBg1P;     // 右側 = 2P
            float x = right ? Gfx.W - 30 - tex.Width : 30, y = 117;   // 参考画像の位置 (右は、左右対称)
            ctx.Sb.Draw(tex, new Vector2(x + tex.Width / 2f, y + tex.Height / 2f), null, Color.White * p, 0f, new Vector2(tex.Width / 2f, tex.Height / 2f), 0.95f + 0.05f * p, SpriteEffects.None, 0f);
            bool after = _plateAt >= 0 && Env.Now >= _plateAt && side == _saveSide;     // 通信がおわったあと
            float cf = after ? 1f - (float)Math.Clamp((Env.Now - _plateAt) / ContentFadeSec, 0, 1) : 1f;   // 文字などは、0.25 秒で消える
            if (cf > 0f) DrawRing(ctx, right, x, y, tex, p, cf);
            if (cf > 0f) DrawNameGuide(ctx, right, p * cf);
            if (after)
            {
                var ch = CharaFull(side);
                if (ch.Count > 0) ch.Draw(ctx.Sb, new Vector2(x + tex.Width / 2f - (right ? -7f : 7f) - CharaAnim.FrameW / 2f, y + 393f - CharaAnim.FrameH / 2f), Env.Now - _plateAt, loop: false, flip: right);
            }
        }
        if (_save != null) { _save.DrawDim(ctx, Env.Now); _save.Draw(ctx, Env.Now); }
        ctx.Sb.End();
    }

    // 名前を決める背景の下の、操作ガイド (Small_01 の連番 + 「えらぶ」「決定」)。左は、札の真ん中が x=600 (右は、左右対称)
    private static readonly Vector2 NameGuidePosL = new(414, 939);
    private const float NameGuideTextSize = 24, NameGuideTextDy = 47;
    private static readonly float[] NameGuideTextDx = { 131, 302 };       // えらぶ / 決定 の真ん中 (札の左端から)
    private void DrawNameGuide(GameContext ctx, bool right, float alpha)
    {
        var seq = ImageSeq.Get(ctx.Gd, Path.Combine(Env.Default, "graphics", "99.global", "ControlGuide", "Small_01"));
        if (seq.Frames == 0) return;                                        // 画像がなければ、ガイドも文字も出さない
        var pos = right ? new Vector2(Gfx.W - NameGuidePosL.X - 372, NameGuidePosL.Y) : NameGuidePosL;
        seq.Draw(ctx.Sb, pos, Env.Now - NameBgStart, Color.White * alpha);
        var f = ctx.Fonts.Get(FontRole.Sub, NameGuideTextSize);
        string[] t = { "えらぶ", "決定" };
        for (int i = 0; i < 2; i++)
        {
            var sz = TextDraw.MeasureSpaced(f, t[i], FontRole.Sub);
            TextDraw.Spaced(ctx.Sb, f, FontRole.Sub, t[i], new Vector2(pos.X + NameGuideTextDx[i] - sz.X / 2f, pos.Y + NameGuideTextDy - sz.Y / 2f), Color.Black * alpha);
        }
    }

    private const float JumpHeight = 75f;
    /// <summary>決まったときの、どんちゃんの上がりかた (px)。はじめの 12% で、勢いよく上がる (減速)。後半 (50〜72%) で、加速して、もとの位置へ落ちる。</summary>
    private static float JumpOffset(double s, double dur)
    {
        double u = s / dur;
        if (u < 0.12) { double k = u / 0.12; return (float)(JumpHeight * (1 - (1 - k) * (1 - k))); }
        if (u < 0.5) return JumpHeight;
        if (u < 0.72) { double k = (u - 0.5) / 0.22; return (float)(JumpHeight * (1 - k * k)); }
        return 0f;
    }

    private void DrawChara(GameContext ctx, CharaAnim anim, CharaAnim full, bool joined, double joinTime, bool right, bool newSide = false, bool gray = false, double unlockAt = -1)
    {
        full.Pump();
        anim.Pump();
        if (!joined) return;
        double s = Env.Now - joinTime;
        if (s < 0) return;                                       // CreditBar が消えるまで、待つ
        float u = (float)Math.Clamp(s / ArrivalSec, 0, 1);
        bool exiting = newSide && NameEntry;                    // 新しいアカウント: 15px 浮いて、入ってきた動きの逆で、出ていく
        if (exiting) { u = 1f - (float)Math.Clamp((Env.Now - LeaveStart) / ArrivalSec, 0, 1); if (u <= 0) return; }
        float len1 = (CornerPoint - StartPoint).Length(), len2 = (LandPoint - CornerPoint).Length();
        float d = u * (len1 + len2);                              // 道のりの、どこまで進んだか (一定の速さ)
        var pt = d <= len1 ? Vector2.Lerp(StartPoint, CornerPoint, d / len1) : Vector2.Lerp(CornerPoint, LandPoint, (d - len1) / len2);
        float cx = pt.X, by = pt.Y;
        float bodyX = right ? Gfx.W - cx : cx;                   // 右側は、左右反転
        var pos = new Vector2(bodyX - (right ? CharaAnim.FrameW - BodyCenterX : BodyCenterX), by - BodyBottom);
        if (exiting) pos.Y -= FloatPx;
        Gfx.Begin(ctx.Sb);
        double fs = _modeMenu.ConfirmedAt >= 0 ? Env.Now - _modeMenu.ConfirmedAt : -1;
        if (!exiting && fs >= 0 && full.Count > 0 && u >= 1f) full.Draw(ctx.Sb, pos + new Vector2(0, -JumpOffset(fs, full.Duration)), fs, loop: false, flip: right);   // 最後のコマで止まる   // 決まったとき: 10combo_full。上に勢いよく上がって、後半で落ちる
        else if (!exiting && unlockAt >= 0 && Env.Now - unlockAt < full.Duration && full.Count > 0 && u >= 1f) full.Draw(ctx.Sb, pos, Env.Now - unlockAt, loop: false, flip: right);   // グレーアウトが解けた: 10combo_full
        else anim.Draw(ctx.Sb, pos, s * NormalSpeed, loop: true, flip: right, gray: gray);
        ctx.Sb.End();
    }

    public void Dispose() { _already?.Dispose(); _cloud.Dispose(); _guide?.Dispose(); _guideBg?.Dispose(); _donePlateText?.Dispose(); _acctText[0]?.Dispose(); _acctText[1]?.Dispose(); foreach (var p in _acctPlate) p?.Dispose(); _newPlate1P.Dispose(); _newPlate2P.Dispose(); _barWhite.Dispose(); _plateBase.Dispose(); _plateLeft.Dispose(); _plateRight.Dispose(); _plate2PRight.Dispose(); _plateTextL.Dispose(); _nameBg1P?.Dispose(); _nameBg2P?.Dispose(); _circle1P?.Dispose(); _circle2P?.Dispose(); _slot1P?.Dispose(); _slot2P?.Dispose(); _slotNow?.Dispose(); _ringNow?.Dispose(); _ringOutline?.Dispose(); _arrow?.Dispose(); _slotOutline?.Dispose(); foreach (var (_, c) in _chara) { c.Normal.Dispose(); c.Full.Dispose(); } _modeMenu.Dispose(); _card?.Dispose(); _plateTextR.Dispose(); _reader.Dispose(); _timer.Dispose(); _barText?.Dispose(); _bgm?.Dispose(); _coin.Dispose(); _bg.Dispose(); _light.Dispose(); _fireworks.Dispose(); _blur.Dispose(); _creditBar.Dispose(); }
}
