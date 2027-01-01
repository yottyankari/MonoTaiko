using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MonoTaiko;

/// <summary>AIバトル演奏の成績。Wins = 区間ごとの勝ち、Crowns = 区間ごとの王冠 (-1 なし / 0 銀 / 1 金 / 2 虹)。</summary>
public sealed record AiResult(bool[] Wins, int[] Crowns) 
{
    public bool Won => Wins.Count(w => w) * 2 > Wins.Length;
    /// <summary>このバトルのあとの、合計の勝利数 (記録しないときは -1)。</summary>
    public int Total { get; set; } = -1;
    /// <summary>ゴースト対戦か (記録には数えない)。Foe = 相手の名前、FoeChara = 相手のキャラの番号。</summary>
    public bool Ghost { get; init; } public string Foe { get; init; } = PlayerNames.Ai; public int FoeChara { get; init; } = CharaFolder.AiDon;
}

/// <summary>
/// AIバトル演奏の中身: 区間・陣地・AIどんの叩き方。
/// 決まり (100 秒以上なら 5 区間、同じ陣地なら勝ち、多く勝てばバトルの勝ち、連打と不可は陣地に関係しない) は、攻略 Wiki の説明から。AIどんの強さの式は、自分で作ったもの (仮)。
/// </summary>
public sealed class AiBattle
{
    private const double LongSec = 100, EndMargin = 0.6;       // これ以上の長さなら 5 区間 / 最後の音符から、最後の区間が終わるまで (動画から)
    public const int Limit = 9;                                // 陣地は、真ん中から、左右に 9 マス
    /// <summary>区間が終わってから、次の区間の動きにもどるまで / その区間の王冠が消えるまで (動画から)。</summary>
    public const double SectionSec = 3.05, CrownSec = 4.4;
    public const double LoseSec = 4.9, WinSec = 2.45, ComboSec = 2.6;       // バトル終了 / バトル勝利 / そのあとのフルコンボ (動画から)

    public sealed class Tally { public int Good, Ok, Bad, Rolls; }
    public readonly int Sections; public readonly double[] Ends; private readonly double _start;
    public readonly bool?[] Win; public readonly int[] Crown;
    /// <summary>いまの区間 (0 から)。全部終わったら Sections。</summary>
    public int Index { get; private set; }
    /// <summary>この区間の成績 [人, AIどん]。</summary>
    public readonly Tally[] Now = { new(), new() }; private readonly Tally[] _base = { new(), new() };
    /// <summary>陣地: プラスなら優勢。</summary>
    public int Diff { get; private set; }
    /// <summary>区間が終わった時刻 (画面の時計)。まだなら -99。</summary>
    public double EndedAt { get; private set; } = -99;
    /// <summary>終わったばかりの区間の番号。</summary>
    public int Last => Index - 1;
    public bool Over => Index >= Sections;
    private readonly int _good, _ok; private readonly EnsoLane _me, _ai; private readonly Random _rnd;
    private static readonly string? Dev = Environment.GetEnvironmentVariable("MT_AIWIN");       // 開発用: "1,0,1" 区間の勝ち負けを、成績に関係なく、この順にする
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";

    public AiBattle(EnsoLane me, EnsoLane ai, int course, double songStart)
    {
        _me = me; _ai = ai; _rnd = new Random();
        // 良と可の重さ。Wiki に例がある 4 曲の値を、コースごとに使う (仮: 本当は、譜面ごとに変えたい)
        (_good, _ok) = course <= 1 ? (5, 3) : course == 2 ? (3, 2) : (3, 1);
        double end = me.LastNote + EndMargin; _start = Math.Min(songStart, 0);
        Sections = end - _start >= LongSec ? 5 : 3; Ends = new double[Sections]; Win = new bool?[Sections]; Crown = Enumerable.Repeat(-1, Sections).ToArray();
        for (int i = 0; i < Sections; i++)
        {
            double want = _start + (end - _start) * (i + 1) / Sections, best = want, gap = 2;        // 区間の境目は、いちばん近い小節線 (2 秒より遠ければ、そのまま。仮)
            if (i < Sections - 1) foreach (var b in me.Chart.Bars) if (Math.Abs(b.Time - want) < gap) { gap = Math.Abs(b.Time - want); best = b.Time; }
            Ends[i] = best;
        }
        if (Log) Console.WriteLine($"[ai] {Sections} 区間 {string.Join(" ", Ends.Select(x => x.ToString("0.00", CultureInfo.InvariantCulture)))} 調子 {PlayerSession.AiCondition}");
    }

    /// <summary>いまの区間が、どこまで進んだか (0〜1)。</summary>
    public float Progress(double t) { int i = Math.Min(Index, Sections - 1); double a = i == 0 ? _start : Ends[i - 1]; return (float)Math.Clamp((t - a) / Math.Max(0.01, Ends[i] - a), 0, 1); }

    private static void Read(EnsoLane l, Tally b, Tally n) { n.Good = l.Judge.Count[0] - b.Good; n.Ok = l.Judge.Count[1] - b.Ok; n.Bad = l.Judge.Count[2] - b.Bad; n.Rolls = l.Long.Total - b.Rolls; }
    private void Count()
    {
        Read(_me, _base[0], Now[0]); Read(_ai, _base[1], Now[1]);
        Diff = Now[0].Good * _good + Now[0].Ok * _ok - Now[1].Good * _good - Now[1].Ok * _ok;
    }

    /// <summary>キーを全部調べたあとに、毎フレーム呼ぶ。</summary>
    public void Update(double t, double now)
    {
        if (Over) return;
        Count();
        if (t < Ends[Index]) return;
        bool win = Dev != null ? Dev.Split(',')[Index % Dev.Split(',').Length] == "1" : Diff >= 0; var n = Now[0]; int all = n.Good + n.Ok + n.Bad;
        Win[Index] = win;
        // 王冠: 全部良なら虹、不可なしなら金、精度 8 割からなら銀 (銀の条件は仮)
        Crown[Index] = n.Bad == 0 ? n.Ok == 0 ? 2 : 1 : (n.Good + n.Ok * 0.5) >= all * 0.8 ? 0 : -1;
        if (Log) Console.WriteLine($"[ai] {t:0.00} {Index + 1} 区 {(win ? "勝" : "負")} 陣地 {Diff} 王冠 {Crown[Index]} 良{n.Good} 可{n.Ok} 不可{n.Bad} / AI 良{Now[1].Good} 可{Now[1].Ok} 不可{Now[1].Bad}");
        Index++; EndedAt = now;
        if (Over) return;               // 最後の区間の数は、出したまま
        foreach (var (l, b) in new[] { (_me, _base[0]), (_ai, _base[1]) }) { b.Good = l.Judge.Count[0]; b.Ok = l.Judge.Count[1]; b.Bad = l.Judge.Count[2]; b.Rolls = l.Long.Total; }
        Count();
    }

    private int Wins(bool side) => Win.Count(w => w == side);
    /// <summary>AIどんが怒って、強くなっている (仮: 人が 2 区間以上多く勝っている)。</summary>
    public bool Angry => !Ghost && !Over && Wins(true) - Wins(false) >= 2;
    /// <summary>演奏スキップを使った: 全部の区間が負けで、王冠もなし。</summary>
    public void Forfeit() { for (int i = 0; i < Sections; i++) { Win[i] = false; Crown[i] = -1; } Index = Sections; }
    public AiResult Result => new(Win.Select(w => w == true).ToArray(), (int[])Crown.Clone()) { Ghost = Ghost, Foe = Ghost ? GhostName : PlayerNames.Ai, FoeChara = GhostChara };
    /// <summary>ゴースト対戦: 相手は、AIどんの代わりに、自分のリプレイ。叩くのは EnsoScene (FeedRival)。</summary>
    public bool Ghost { get; init; } public int GhostChara { get; init; } = CharaFolder.AiDon; public const string GhostName = "ゴースト";

    // ---- AIどんの演奏: 人の精度に合わせて、陣地が離れると、近づくほうへ、良と可の割合を変える (式は仮) ----
    private double _lack = 0.05; private int _seen; private List<Note>? _list; private int _next; private readonly HashSet<Note> _done = new(); private Note? _plan; private double _offset; private bool _miss, _left;
    private static readonly double[] Mood = { 1.5, 1.25, 1, 0.8, 0.6 };       // 調子 1〜5: 可の出やすさ
    private const double LackPace = 0.06, Pull = 0.035;                        // 人の精度の変わりやすさ / 1 マス離れるごとの、可の割合の変化

    /// <summary>AIどんが叩く。人の判定の前に、毎フレーム呼ぶ。</summary>
    public void Play(double t, double now)
    {
        var c = _me.Judge.Count; bool played = c[0] + c[1] > 0;
        for (int n = c[0] + c[1] + c[2]; _seen < n; ) { double d = 1 - (c[0] + c[1] * _ok / (double)_good - _was) / (n - _seen); _was = c[0] + c[1] * _ok / (double)_good; _lack += (Math.Clamp(d, 0, 1) - _lack) * (1 - Math.Pow(1 - LackPace, n - _seen)); _seen = n; }
        var hits = _ai.Hits; if (_list != hits) { _list = hits; _next = 0; _plan = null; }        // 分岐で、音符が入れかわった
        for (; _next < hits.Count; _next++)
        {
            var n = hits[_next]; if (_done.Contains(n)) continue;
            if (_plan != n) { if (n.Time > t + 0.12) return; _plan = n; Decide(n, played); }
            if (_miss) { _done.Add(n); continue; }
            if (t < n.Time + _offset) return;
            _done.Add(n); _ai.Press(n.Type is 1 or 3, _left, n.Time + _offset, now); _left = !_left;
        }
    }
    private double _was;
    private void Decide(Note n, bool played)
    {
        double k = Mood[Math.Clamp(PlayerSession.AiCondition, 1, 5) - 1], ok, bad = 0;
        if (!played) ok = 0.05 * k;                       // 人が 1 度も叩いていなければ、精度の高いフルコンボ
        else
        {
            int lead = Math.Clamp(Diff, -Limit, Limit), sets = Wins(true) - Wins(false);
            if (sets >= 2) k *= 0.6; else if (sets <= -2) k *= 1.25;
            ok = Math.Clamp((_lack / (1 - _ok / (double)_good) + 0.02) * k - lead * Pull, 0.004, 0.85);
            bad = Math.Clamp((_lack - 0.35) * 0.6, 0, 0.3) * (lead < 0 ? 1 : 0.5);
        }
        double r = _rnd.NextDouble(), g = _ai.Judge.Good, w = _ai.Judge.Ok; _miss = r < bad; int sign = _rnd.Next(2) * 2 - 1;
        _offset = r < bad + ok ? sign * (g + 0.004 + _rnd.NextDouble() * (w - g - 0.008)) : sign * _rnd.NextDouble() * g * 0.8;
        if (!Over && Math.Abs(n.Time - Ends[Index]) < 0.03) _offset = Ends[Index] - n.Time - 0.008;        // 境目の線の上の音符は、区間が変わる直前に叩く
    }
}
