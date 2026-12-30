using System;
using Microsoft.Xna.Framework;

namespace MonoTaiko;

/// <summary>
/// 遊びかたを選ぶ 3 本のバー: 上から AI バトル演奏 / 演奏ゲーム / 段位道場。D / K で動かす (D = 上、K = 下)。
/// 選んだバーが広がって、説明が出る。ほかの 2 本は、細いバーに、題だけ。AI と段位は 1P 専用なので、2 人のときは出さない。
/// </summary>
public sealed class ModeMenu : IDisposable
{
    public const int Ai = 0, Enso = 1, Dan = 2;
    private readonly bool _hasDan = SongLibrary.HasDan();      // 段位のファイルがなければ、段位道場のバーは出さない
    public static readonly string[] Names = { "AIバトル演奏", "演奏ゲーム", "段位道場" };

    private const double FlashDelaySec = 0.15;
    private const double MoveSec = 0.2;                  // 上下のバーが、飛んできて止まるまで (減速)
    private const float Dist = 258f;                     // 最初の、止まる場所からの距離 (px)
    // 選びなおしたときの動き (参考画像):
    // 1. 今まで選んでいたバーは、広がったまま、ほかのバーといっしょに、あたらしい場所へ動く。動きながら、説明の文字 → キャラの順に、フェードで消える
    // 2. 細いバーに縮む
    // 3. つぎに選ばれたバーが、その場で広がる (キャラと文字は、最後に出る)
    private const double MoveSec1 = 0.25 / 3, TextOutSec = 0.12 / 3, PopOutEndSec = 0.25 / 3, ShrinkSec = 0.15 / 3, ExpandSec = 0.2 / 3 / 0.4;   // 3 倍の速さ
    private const float FirstMove = 0.45f;
    // 出るとき: キャラと箱は、広がりの 60% から、説明文は 80% から、それぞれこの秒数でフェードで出る
    private const double PopInSec = 0.12, TextInSec = 0.10;
    private const double ShrinkAt = MoveSec1, ExpandAt = MoveSec1 + ShrinkSec, SelectSec = ExpandAt + ExpandSec;
    // 選んでいるバーごとの、3 本の中心の高さ (AI / 演奏 / 段位)
    private static readonly float[][] Slots =
    {
        new[] { 540f, 845f, 1030f },    // AI を選んでいる
        new[] { 235f, 540f, 845f },    // 演奏ゲームを選んでいる
        new[] { 50f, 235f, 540f },    // 段位道場を選んでいる
    };

    private readonly ModeBar[] _bar;
    private int _sel = Enso;
    private double _changedAt = -10;
    private readonly float[] _fromY = { 235f, 540f, 845f }, _fromE = { 0, 1, 0 };

    private double _confirmedAt = -1;
    private const double FlashPeriod = 0.15, FlashCount = 2, FlashOnRatio = 0.6;   // CreditBar と同じ光り方 (白く 2 回)

    /// <summary>モードが決まったとき。選んでいるバーの黄色い枠が、白く 2 回光る。</summary>
    public double ConfirmedAt => _confirmedAt;
    public void ClearConfirm() { _confirmedAt = -1; }
    public void Confirm(double now) { if (_confirmedAt < 0) _confirmedAt = now; }

    private float Flash(double now)
    {
        double t = now - _confirmedAt;
        if (_confirmedAt < 0 || t < 0 || t >= FlashPeriod * FlashCount) return 0f;
        double u = t % FlashPeriod / FlashPeriod;
        if (u >= FlashOnRatio) return 0f;
        return (float)(0.5 - 0.5 * Math.Cos(u / FlashOnRatio * 2 * Math.PI));
    }

    public int Selected => _sel;
    public string SelectedName => Names[_sel];

    public ModeMenu(GameContext ctx)
    {
        _bar = new[]
        {
            new ModeBar(ctx, "2.png", "AI.png", "AIバトル演奏", new Color(0x0B, 0x6B, 0x63), true, 910, $"「{PlayerNames.Ai}」と勝つか負けるか", "ギリギリのバトルをたのしもう!"),
            new ModeBar(ctx, "0.png", "Enso.png", "演奏ゲーム", new Color(0xDE, 0x09, 0x31), false, 960, "すきな曲や、むずかしさを", "えらんであそべるよ!"),
            new ModeBar(ctx, "1.png", "dan.png", "段位道場", new Color(0x3A, 0x2A, 0x7A), true, 1012, "3曲連続して演奏しながら、", "お題の合格を目指そう!", "合格すると腕前が認定されるよ!"),
        };
    }

    private static float Smooth(double u) => (float)Math.Clamp(u, 0, 1);   // 等速 (加減速なし)

    // 位置の進みぐあい: 広がったまま動く間に FirstMove まで、縮む間に 1 まで。つなぎめで速さが飛ばないよう、なめらかな曲線でつなぐ
    private static float YProgress(double t) => (float)Math.Clamp(t / (ShrinkAt + ShrinkSec), 0, 1);   // 等速

    private static float Ease(double u) { u = Math.Clamp(u, 0, 1); return (float)(1 - (1 - u) * (1 - u) * (1 - u)); }

    private void Current(double now, float[] y, float[] e, float[]? text = null, float[]? pop = null)
    {
        double t = now - _changedAt;
        float uMove = YProgress(t), uShrink = Smooth((t - ShrinkAt) / ShrinkSec), uExp = Smooth((t - ExpandAt) / ExpandSec);
        for (int i = 0; i < 3; i++)
        {
            float toE = _sel == i ? 1f : 0f;
            y[i] = _fromY[i] + (Slots[_sel][i] - _fromY[i]) * uMove;   // 参考画像: 広がったまま動くのは、全体の 45% ほどまで。残りは縮みながら
            bool closing = toE < _fromE[i], opening = toE > _fromE[i];
            e[i] = closing ? _fromE[i] + (toE - _fromE[i]) * uShrink : opening ? _fromE[i] + (toE - _fromE[i]) * uExp : _fromE[i];
            double to = t - ExpandAt;
            if (text != null) text[i] = closing ? 1f - (float)Math.Clamp(t / TextOutSec, 0, 1) : opening ? (float)Math.Clamp((to - 0.8 * ExpandSec) / TextInSec, 0, 1) : toE;
            if (pop != null) pop[i] = closing ? 1f - (float)Math.Clamp((t - TextOutSec) / (PopOutEndSec - TextOutSec), 0, 1) : opening ? (float)Math.Clamp((to - 0.6 * ExpandSec) / PopInSec, 0, 1) : toE;
        }
    }

    /// <summary>+1 = 下 (K)、-1 = 上 (D)。動いたら true。</summary>
    public bool Move(int delta, double now)
    {
        int n = Math.Clamp(_sel + delta, Ai, _hasDan ? Dan : Enso);
        if (n == _sel) return false;
        Current(now, _fromY, _fromE);
        _sel = n; _changedAt = now;
        return true;
    }

    /// <summary>2 人になったとき、演奏ゲームに戻す (動かさずに)。</summary>
    public void ResetToEnso()
    {
        _confirmedAt = -1;
        _sel = Enso; _changedAt = -10;
        for (int i = 0; i < 3; i++) { _fromY[i] = Slots[Enso][i]; _fromE[i] = i == Enso ? 1 : 0; }
    }

    /// <summary>s = 演奏ゲームが出はじめてからの秒。二人のときは、演奏ゲームだけ。</summary>
    public void Draw(GameContext ctx, double s, double now, bool twoPlayers)
    {
        if (s < 0) return;
        if (s < ModeBar.FullyShownSec)
        {
            _bar[Enso].Draw(ctx, s);                               // 演奏ゲームの出かた
        }
        if (twoPlayers) { if (s >= ModeBar.FullyShownSec) _bar[Enso].DrawAt(ctx, 540, 1); return; }
        var y = new float[3]; var e = new float[3]; var tx = new float[3]; var pp = new float[3];
        Current(now, y, e, tx, pp);
        double sm = s - ModeBar.SideBarsStartSec;                  // 上下のバーが、飛んでくる
        if (sm < 0) return;
        float u = (float)Math.Clamp(sm / MoveSec, 0, 1), off = Dist * (1 - u) * (1 - u);
        if (s < ModeBar.FullyShownSec)
        {
            _bar[Ai].DrawAt(ctx, y[Ai] - off, e[Ai], tx[Ai], pp[Ai]);
            if (_hasDan) _bar[Dan].DrawAt(ctx, y[Dan] + off, e[Dan], tx[Dan], pp[Dan]);
            return;
        }
        var order = new[] { 0, 1, 2 };
        Array.Sort(order, (a, b) => e[a].CompareTo(e[b]));   // 広いバーが上
        foreach (int i in order) if (i != Dan || _hasDan) _bar[i].DrawAt(ctx, y[i], e[i], tx[i], pp[i], i == _sel ? Math.Max(0, now - (_changedAt + ExpandAt)) : 0, i == _sel ? Flash(now) : 0f);
        double ft = sm - MoveSec - FlashDelaySec;          // 上下のバーが止まって 0.15 秒後に、白く光る
        if (ft >= 0) { foreach (int i in new[] { Ai, Dan }) if (e[i] < 0.01f && (i != Dan || _hasDan)) _bar[i].DrawFlash(ctx, y[i], ft); }
    }

    /// <summary>上下のバーが止まって、動かせるようになった時刻 (演奏ゲームが出はじめてからの秒)。</summary>
    public static double ReadySec => Math.Max(ModeBar.FullyShownSec, ModeBar.SideBarsStartSec + MoveSec);

    public void Dispose() { foreach (var b in _bar) b.Dispose(); }
}
