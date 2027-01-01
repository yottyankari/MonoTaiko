using System;
using System.Collections.Generic;

namespace MonoTaiko;

/// <summary>1 人分の判定。音符ごとの結果と、良・可・不可の数を持つ。時刻は、譜面の頭からの秒。</summary>
public sealed class Judge
{
    /// <summary>判定の幅 (前後それぞれ、秒)。かんたん・ふつうは広い。</summary>
    public readonly double Good, Ok, Bad;
    private const double BigPairSec = 0.05;            // 大音符を叩いたあと、この間にもう片方の手が来ても、同じ大音符を叩いた分として、数えない

    public enum Result { Good, Ok, Bad }
    private List<Note> _hits = new(); private int[] _state = Array.Empty<int>();       // -1 まだ、0 良、1 可、2 不可 (叩いた)、3 見逃し、4 数えない (特訓モードの、始めた所より前)
    private Dictionary<Note, int> _index = new();
    private int _first;                                // ここより前は、全部すんでいる
    private double _bigAt = -9; private bool _bigDon, _bigLeft;
    public readonly int[] Count = new int[3];
    /// <summary>いまのコンボ数 (良・可で増え、不可・見逃しで 0 にもどる) と、いちばん多かった数。</summary>
    public int Combo, MaxCombo;
    /// <summary>音符 1 個の結果が決まった: 音符、結果 (0 良 / 1 可 / 2 不可 / 3 見逃し)、ずれ (秒)。</summary>
    public Action<Note, int, double>? Judged;
    public double DiffSum; public int DiffCount;       // 叩いたずれの合計 (＋ = 遅い)

    /// <param name="course">0 かんたん / 1 ふつう / 2 むずかしい / 3 おに / 4 裏。</param>
    public Judge(List<Note> hits, int course)
    {
        // むずかしい以上: 判定枠を見せている参考の録画から測った (音符の速さ 6 段階で、枠の広がり ÷ 速さ)。かんたん・ふつうは、録画がないので、遊びやすいように自分で決めた値 (仮)
        (Good, Ok, Bad) = course <= 1 ? (0.045, 0.110, 0.130) : (0.023, 0.073, 0.107);
        SetHits(hits);
    }

    /// <summary>音符を入れかえる (譜面分岐)。前からある音符の結果は、そのまま。</summary>
    public void SetHits(List<Note> hits)
    {
        var state = new int[hits.Count]; var index = new Dictionary<Note, int>();
        for (int i = 0; i < hits.Count; i++) { state[i] = _index.TryGetValue(hits[i], out int old) ? _state[old] : hits[i].Time < _from ? 4 : -1; index[hits[i]] = i; }
        _hits = hits; _state = state; _index = index; _first = 0;
    }

    private double _from = double.NegativeInfinity;
    /// <summary>特訓モード: from から、数えなおす (それより前の音符は、出さない)。</summary>
    public void Restart(double from) { ShowAll(); _from = from - 1e-6; for (int i = 0; i < _hits.Count; i++) if (_hits[i].Time < _from) _state[i] = 4; Array.Clear(Count); Combo = MaxCombo = DiffCount = 0; DiffSum = 0; }
    /// <summary>特訓モードの一時停止: 叩いた音符も、もう一度、全部見えるようにする (数は、そのまま)。</summary>
    public void ShowAll() { _from = double.NegativeInfinity; Array.Fill(_state, -1); _first = 0; _bigAt = -9; }

    /// <summary>from から to の前までの音符の、精度 (%)。良 1・可 0.5。wait = まだ判定の出ていない音符がある。</summary>
    public double Accuracy(double from, double to, out bool wait)
    {
        int n = 0; double sum = 0; wait = false;
        for (int i = 0; i < _hits.Count && _hits[i].Time < to - 1e-6; i++)
        {
            if (_hits[i].Time < from - 1e-6) continue;
            if (_state[i] < 0) { wait = true; continue; }
            if (_state[i] == 4) continue;
            n++; sum += _state[i] == 0 ? 1 : _state[i] == 1 ? 0.5 : 0;
        }
        return n == 0 ? 0 : sum / n * 100;
    }

    /// <summary>流れてくる音符として、まだ見えているか (叩いたものは消える。見逃したものは、そのまま流れていく)。</summary>
    public bool Visible(Note n) => _state[_index[n]] is -1 or 3;

    /// <summary>before より前の音符で、まだ叩けるもの (遅れて叩く分) があるか。連打の頭のすぐ前の音符を、連打に取られないように。</summary>
    public bool Late(bool don, double t, double before)
    {
        for (int i = _first; i < _hits.Count && _hits[i].Time < before; i++) if (_state[i] < 0 && _hits[i].Type is 1 or 3 == don && t - _hits[i].Time <= Ok) return true;
        return false;
    }

    /// <summary>叩いた。音符に当たらなければ null。</summary>
    public (Note Note, Result Result)? Hit(bool don, bool left, double t)
    {
        if (don == _bigDon && left != _bigLeft && t - _bigAt is >= 0 and < BigPairSec) { _bigAt = -9; return null; }
        int pick = -1;
        for (int i = _first; i < _hits.Count && _hits[i].Time - t <= Bad; i++)
        {
            if (_state[i] >= 0 || _hits[i].Type is 1 or 3 != don || t - _hits[i].Time > Bad) continue;
            // いちばん先の音符。ただし、それがもう不可の幅まで遅れていて、次の音符のほうが近ければ、次の音符
            if (pick < 0) { pick = i; if (t - _hits[i].Time <= Ok) break; }
            else { if (Math.Abs(_hits[i].Time - t) < t - _hits[pick].Time) pick = i; break; }
        }
        if (pick < 0) return null;
        var n = _hits[pick]; double d = t - n.Time, a = Math.Abs(d);
        var r = a <= Good ? Result.Good : a <= Ok ? Result.Ok : Result.Bad;
        _state[pick] = (int)r; Count[(int)r]++; Combo = r == Result.Bad ? 0 : Combo + 1; MaxCombo = Math.Max(MaxCombo, Combo); DiffSum += d; DiffCount++; Judged?.Invoke(n, (int)r, d);
        if (n.Type >= 3) { _bigAt = t; _bigDon = don; _bigLeft = left; }
        return (n, r);
    }

    /// <summary>叩かれないまま過ぎた音符を、不可にする。返り値 = 新しく見逃した数。</summary>
    public int Miss(double t)
    {
        int miss = 0;
        for (int i = _first; i < _hits.Count && t - _hits[i].Time > Bad; i++) if (_state[i] < 0) { _state[i] = 3; Count[2]++; Combo = 0; miss++; Judged?.Invoke(_hits[i], 3, 0); }
        while (_first < _hits.Count && _state[_first] >= 0) _first++;
        return miss;
    }
}
