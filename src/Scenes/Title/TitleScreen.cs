using System;
using System.IO;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// タイトル画面。00.title の 0 → 1 → 2 → 0 … を順にくり返し流す。
/// 設定「25周年アニメーション」がオンなら、0 を流す前に 25th (video.mp4) を流す。
/// aup2 は、1 本ごとに最初と最後の FadeSec 秒が黒へのフェード。25 周年 (mp4) は黒フェードなしで、終わると暗くなり、そのあと右上の札・IC・QR が消える。
/// </summary>
public sealed class TitleScreen : IScene
{
    private const double FadeSec = 0.25;
    private static readonly bool FadeLog = Environment.GetEnvironmentVariable("MT_FADELOG") == "1";
    private static readonly string[] Folders = { "0", "1", "2" };

    private readonly GameContext _ctx;
    private readonly ReaderStatus _reader;
    private readonly CoinPrompt _coin;
    private IClip? _clip;
    private double _clipStart;
    private int _next;                 // 次に流す Folders の番号
    private bool _started;           // いまの動画を、流しはじめたか
    private bool _played25;            // この周で 25th を流したか
    private double _hudFadeStart = -1, _hudFadeSec;   // 終わったあと、真っ暗な画面で札などが消えていく間 (-1 = いない)
    // Insert のあと: 即座に真っ暗 → 0.5 秒後に S/N が消える → 下が「{n}コイン」だけに → 0.5 秒後に Entry へ
    private const double SerialFadeAt = 0.5, SerialFadeSec = 0.1, EntryAt = 1.1;
    private double _leaveStart = -1;
    // コインが残ったまま、この画面に来たとき: 少しだけ見せて、黒フェードで Entry へ
    private const double CoinLeaveAt = 0.25, CoinFadeSec = 0.25 /* 仮 */;
    private bool _softLeave;

    public string? DevName => _dress != null ? "dress" : _clip?.Name;
    /// <summary>動画を流しているだけ (きせかえや、つぎの画面へ行くところではない)。</summary>
    public bool Idle => _dress == null && _leaveStart < 0;
    public double DevTime => _dress != null ? Env.Now : _clip == null ? 0 : Env.Now - _clipStart;

    // MT_KEYTITLE=1: 開発用。MT_KEYAT を、タイトルから数える
    public TitleScreen(GameContext ctx) {
        if (Environment.GetEnvironmentVariable("MT_KEYTITLE") == "1") EnsoDev.KeyAt(); _ctx = ctx; _reader = new ReaderStatus(ctx.Gd); _coin = new CoinPrompt(ctx); }

    /// <summary>最初に流す動画を、先に読んでおく (流しはじめるのは、最初の Update)。</summary>
    public void Prepare() { if (_clip == null) LoadNext(); }

    // ---- きせかえ (F4): カードを選んで、キャラやネームプレートを変える。動画は止めて、もどったら次から流す ----
    private DressUpView? _dress;
    private bool UpdateDress(GameContext ctx)
    {
        if (_dress == null)
        {
            var k = ctx.Input;
            if (_leaveStart >= 0 || k.Taken || !k.Pressed(Microsoft.Xna.Framework.Input.Keys.F4) || k.IsDown(Microsoft.Xna.Framework.Input.Keys.LeftAlt) || k.IsDown(Microsoft.Xna.Framework.Input.Keys.RightAlt)) return false;
            var people = new System.Collections.Generic.List<(SideInfo, int)>(); for (int n = 1; n <= 9; n++) if (PlayerCard.Read(n) is { } p) people.Add((p, 0));
            _dress = new DressUpView(ctx, people, session: false); return true;
        }
        _dress.Update();
        if (_dress.Covers && _clip != null) { _clip.Dispose(); _clip = null; _started = false; _hudFadeStart = -1; }
        if (_dress.Done) { _dress.Dispose(); _dress = null; }
        return true;
    }

    public void Update(GameContext ctx)
    {
        if (UpdateDress(ctx)) return;
        if (_leaveStart >= 0) { UpdateLeaving(ctx); return; }
        if (ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.Insert) || DevCoin()) { Credits.Insert(); StartLeaving(); return; }
        if ((CardLoad.KeyNumber(ctx) is > 0 and var no ? no : DevCard()) is > 0 and var card) { EntryScene.CardLoginPending = card; StartLeaving(); return; }   // 1〜9 キー: コインなしで Entry へ (パスポートカードの演出)
        _coin.Update(Credits.Coins);
        if (_hudFadeStart >= 0)
        {
            if (Env.Now - _hudFadeStart < _hudFadeSec) return;   // 札などが消えるのを待つ (次は読まない)
            _hudFadeStart = -1;
        }
        if (_clip == null) { LoadNext(); if (_clip == null) { if (Credits.Coins > 0) StartLeaving(); return; } }
        if (!_started)
        {
            _clip.Start();            // 音の準備に時間がかかっても、フェードの時間が減らないように、そのあとで時計を始める
            _clipStart = Env.Now;     // 読み込みにかかった時間は数えない
            _started = true;
        }
        double t = Env.Now - _clipStart;
        if (Credits.Coins > 0 && t >= CoinLeaveAt) { StartLeaving(soft: true); return; }
        if (t >= _clip.Duration)
        {
            if (_clip.HudFadeAfterEnd > 0) { _hudFadeStart = Env.Now; _hudFadeSec = _clip.HudFadeAfterEnd; }
            _clip.Dispose();
            _clip = null;          // 次の Update で、真っ暗なうちに次を読む
            return;
        }
        _clip.Update(t);
    }

    /// <summary>手前から: S/N・下の文字 > 黒フェード > 右上の札・IC・QR > アニメーション。</summary>
    public void Draw(GameContext ctx)
    {
        if (_dress is { Covers: true }) { _dress.Draw(); return; }
        var sb = ctx.Sb;
        double t = _clip == null ? 0 : Math.Max(0, Env.Now - _clipStart);

        if (_clip != null)
        {
            Gfx.Begin(sb);
            _clip.Draw(sb, t);
            sb.End();
        }
        _reader.Draw(ctx);       // フェードより背面

        // 黒フェード (アニメーションが切り替わる間 = _clip なし は、真っ暗)
        double fade = _clip == null ? 1 : !_clip.UsesBlackFade ? 0 : Math.Max(1 - t / FadeSec, 1 - (_clip.Duration - t) / FadeSec);
        if (_softLeave) fade = Math.Max(fade, (Env.Now - _leaveStart) / CoinFadeSec);
        if (FadeLog && _clip != null && (t < 0.4 || t > _clip.Duration - 0.4)) Console.WriteLine($"[fade] {_clip.Name} t={t:0.000} 黒={Math.Clamp(fade, 0, 1):0.00}");
        Gfx.Begin(sb);
        Gfx.FillBlack(sb, (float)fade);
        sb.End();

        if (_hudFadeStart >= 0)   // 暗くなったあと: 札・IC・QR が、黒の上で消えていく
            _reader.Draw(ctx, alpha: 1f - (float)Math.Clamp((Env.Now - _hudFadeStart) / _hudFadeSec, 0, 1));

        _coin.Draw(ctx);           // フェードより前面
        SerialDisplay.Draw(ctx, _leaveStart < 0 ? 1f : 1f - (float)Math.Clamp((Env.Now - _leaveStart - SerialFadeAt) / SerialFadeSec, 0, 1));   // フェードより前面
        _dress?.Draw();
    }

    /// <summary>ロゴ画面から、コイン / カードで直接 Entry へ向かうとき (ロゴ画面が、この画面に切りかえる)。</summary>
    public void LeaveToEntry() => StartLeaving();

    /// <param name="soft">すぐに真っ暗にせず、黒フェードで暗くする (動画は、暗くなってから止める)。</param>
    private void StartLeaving(bool soft = false)
    {
        _leaveStart = Env.Now; _softLeave = soft;
        if (!soft) _clip?.Dispose();    // 動画・音もここで止める
        if (!soft) _clip = null;        // 黒フェードが 1 になる = 即座に真っ暗 (札・IC・QR・通信アイコンは、黒の背面で見えなくなる)
        _hudFadeStart = -1;
        _coin.PrepareCreditOnly(Credits.Coins);   // 真っ暗なうちに、下の文字を用意する
    }

    private void UpdateLeaving(GameContext ctx)
    {
        if (ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.Insert)) { Credits.Insert(); _coin.PrepareCreditOnly(Credits.Coins); _coin.Update(Credits.Coins); }   // 黒いあいだも、コインは入る (切りかえは、やりなおさない)
        double t = Env.Now - _leaveStart;
        if (_clip != null) { if (t < CoinFadeSec) _clip.Update(Env.Now - _clipStart); else { _clip.Dispose(); _clip = null; } }
        if (t >= SerialFadeAt + SerialFadeSec) _coin.CreditOnly = true;
        if (t >= EntryAt) ctx.Scenes.Change(new EntryScene(ctx));
    }

    // MT_COIN=秒: その時刻に Insert を押したことにする (動作の確認用)
    private double _devCoinAt = double.TryParse(Environment.GetEnvironmentVariable("MT_COIN"), out var c) ? c : -1;
    // MT_TITLECARD=番号: タイトルが出て 1.5 秒後に、その番号のカードをかざしたことにする
    private int _devCard = int.TryParse(Environment.GetEnvironmentVariable("MT_TITLECARD"), out var tc) ? tc : 0; private double _devCardFrom = -1;
    private int DevCard()
    {
        if (_devCard <= 0) return 0;
        if (_devCardFrom < 0) _devCardFrom = Env.Now;
        if (Env.Now - _devCardFrom < 1.5) return 0;
        int n = _devCard; _devCard = 0; return n;
    }

    private bool DevCoin()
    {
        if (_devCoinAt < 0 || Env.Now < _devCoinAt) return false;
        _devCoinAt = -1;
        return true;
    }

    private void LoadNext()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // 失敗しても、ほかのものを流す (全部だめなら何も出さない)
        for (int tries = 0; tries < Folders.Length + 1 && _clip == null; tries++)
        {
            string name;
            if (_next == 0 && Settings.Current.Anniversary25Animation && !_played25)
            {
                _played25 = true;
                name = "25th";
                _clip = VideoClip.Load(_ctx.Gd, Path.Combine(Env.Default, "graphics", "00.title", "25th", "video.mp4"), name);
            }
            else
            {
                name = Folders[_next];
                _next = (_next + 1) % Folders.Length;
                if (_next == 0) _played25 = false;
                _clip = AupClip.Load(_ctx.Gd, Path.Combine(Env.Default, "graphics", "00.title", name), name);
            }
        }
        if (_clip == null) return;
        _started = false;          // 流しはじめるのは、最初の Update (Prepare で先に読んでおける)
        Console.WriteLine($"[Title] {_clip.Name} ({_clip.Duration:0.0}s, 読み込み {sw.ElapsedMilliseconds}ms)");
    }

    public void Dispose() { _dress?.Dispose(); _clip?.Dispose(); _reader.Dispose(); _coin.Dispose(); }
}
