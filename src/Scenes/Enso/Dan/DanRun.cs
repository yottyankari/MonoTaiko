using System;

namespace MonoTaiko;

/// <summary>段位道場の、3 曲を通した記録: 曲ごとの成績と、次の曲へ引きつぐもの (スコア・コンボ・魂ゲージ)。合否もここで決める。</summary>
public sealed class DanRun
{
    public readonly record struct Stat(int Good, int Ok, int Bad, int Roll, int MaxCombo, int Score);

    public readonly DanCourse Course; public readonly DanView View;
    public int Index; private readonly Stat[] _stats;
    /// <summary>次の曲へ引きつぐもの。MaxCombo は 3 曲通し。</summary>
    public int Score, Combo, MaxCombo; public double Points;
    /// <summary>襖が開きはじめる時刻と、閉まりはじめた時刻 (-1 = まだ)、止めていた秒の合計。どれも、演奏画面の時計。</summary>
    public double OpenAt = -1, CloseAt = -1, Slept;
    /// <summary>最後の音符まで終わったか (3 曲め)、いまの曲が、あと何秒で終わるか。</summary>
    public bool Over; public double Left = 999;
    /// <summary>いまの曲の、最後の音符まで終わったか。</summary>
    public bool SongOver;
    /// <summary>演奏スキップで終わったか (かならず不合格)。</summary>
    public bool Skipped;

    /// <summary>曲ごとの、前に流す演出 (なければ、襖)。曲の間に読むと止まるので、始めるときに全部読んでおく。</summary>
    public DanMovie?[] Movies = Array.Empty<DanMovie?>();
    private DanMovie? At(int i, bool doors) => i < Movies.Length && Movies[i] is { } m && m.WithDoors == doors ? m : null;
    /// <summary>いまの曲・次の曲の前の、襖のかわりになる演出。</summary>
    public DanMovie? Movie => At(Index, false);
    public DanMovie? NextMovie => At(Index + 1, false);
    /// <summary>いまの曲・次の曲の前の、襖の上に重ねる演出。</summary>
    public DanMovie? Extra => At(Index, true);
    public DanMovie? NextExtra => At(Index + 1, true);
    public void DropMovies() { foreach (var m in Movies) m?.Dispose(); Movies = Array.Empty<DanMovie?>(); }
    /// <summary>いまの曲の、これから始まる連打の長さの合計 (秒)。</summary>
    public double RollsLeft = 999;

    public DanRun(DanCourse course, DanView view) { Course = course; View = view; _stats = new Stat[course.Songs.Count]; }
    public bool Last => Index >= Course.Songs.Count - 1;
    /// <summary>条件を落としたか: 「未満」を超えた (すぐ)、1 曲ごとの「以上」に届かないまま、その曲が終わった。魂ゲージと、3 曲通しの「以上」は、最後まで分からない。</summary>
    public bool Failed
    {
        get
        {
            if (Skipped) return true;
            foreach (var c in Course.Conditions)
                for (int i = 0; i <= (c.PerSong ? Index : 0); i++)
                    if ((c.Less || c.PerSong && (i < Index || SongOver)) && Rank(c, c.Of(i), Value(c, i)) == 0) return true;
            return false;
        }
    }
    /// <summary>この曲で終わるか: 3 曲めか、とちゅうで条件を落とした。</summary>
    public bool Final => Last || Failed;
    public Stat Now { set => _stats[Index] = value; }
    public Stat Of(int song) => _stats[song];
    /// <summary>合格の印: 0 不合格 / 1〜3 赤合格 / 4〜6 金合格。輪は、白・金 (不可なし)・虹 (全部が良)。</summary>
    public int Mark(double points) { int v = Failed ? 0 : Verdict(points); var t = Total; return v == 0 ? 0 : (v - 1) * 3 + (t.Bad > 0 ? 1 : t.Ok > 0 ? 2 : 3); }

    public Stat Total
    {
        get { int g = 0, o = 0, b = 0, r = 0, m = 0, s = 0; foreach (var x in _stats) { g += x.Good; o += x.Ok; b += x.Bad; r += x.Roll; m = Math.Max(m, x.MaxCombo); s += x.Score; } return new Stat(g, o, b, r, m, s); }
    }

    /// <summary>条件の、いまの数。song は、1 曲ごとの条件のときだけ使う。</summary>
    public int Value(DanCourse.Condition c, int song)
    {
        var s = c.PerSong ? _stats[song] : Total;
        return c.Kind switch { DanCourse.Kind.Great => s.Good, DanCourse.Kind.Good => s.Ok, DanCourse.Kind.Miss => s.Bad, DanCourse.Kind.Roll => s.Roll, DanCourse.Kind.HitCount => s.Good + s.Ok + s.Roll, DanCourse.Kind.Combo => s.MaxCombo, _ => s.Score };
    }

    /// <summary>0 不合格 / 1 赤 / 2 金。</summary>
    public static int Rank(DanCourse.Condition c, DanCourse.Border b, int v) => c.Less ? v < b.Gold ? 2 : v < b.Red ? 1 : 0 : v >= b.Gold ? 2 : v >= b.Red ? 1 : 0;
    public int GaugeRank(double points) => points >= Course.Gauge.Gold * 100 ? 2 : points >= Course.Gauge.Red * 100 ? 1 : 0;

    /// <summary>全部の条件のうち、いちばん低いもの。</summary>
    public int Verdict(double points)
    {
        if (Skipped) return 0;
        int r = GaugeRank(points);
        foreach (var c in Course.Conditions)
            for (int i = 0; i < (c.PerSong ? _stats.Length : 1); i++) r = Math.Min(r, Rank(c, c.Of(i), Value(c, i)));
        return r;
    }
}
