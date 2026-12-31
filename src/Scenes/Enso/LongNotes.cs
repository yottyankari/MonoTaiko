using System;
using System.Collections.Generic;

namespace MonoTaiko;

/// <summary>1 人分の、連打・風船・くすだまの打数。時刻は、譜面の頭からの秒。</summary>
public sealed class LongNotes
{
    public sealed class State
    {
        public int Hits, Need = 1; public bool Popped, Failed, Hidden; public int Shown = -1;      // Need: 割れるまでの打数、Hidden: 出さない (特訓モードの、始めた所より前)、Shown: 特訓モードで止める前に叩いた数 (-1 = なし)
        public double LastHit = -99; public float Red;       // Red: 最後に叩いたときの赤み (0 黄色 〜 1 真っ赤)
    }
    // 連打の赤み: 長さ (秒) × RedPerSec 打 (少なくとも RedMin 打) で真っ赤。叩かないと、RedWait 秒後から黄色にもどる
    private const double RedPerSec = 12, RedMin = 6, RedWait = 0.2, RedBack = 1.5;       // 仮

    private List<Note> _notes = new(); private readonly Dictionary<Note, State> _state = new(); private int _first;
    /// <summary>連打・風船・くすだまを叩いた数の合計。</summary>
    public int Total;

    public LongNotes(List<Note> notes) => SetNotes(notes);
    /// <summary>音符を入れかえる (譜面分岐)。前からあるものの打数は、そのまま。</summary>
    public void SetNotes(List<Note> notes) { _notes = notes.FindAll(n => !n.IsHit); foreach (var n in _notes) _state.TryAdd(n, new State { Need = Math.Max(1, n.Hits), Hidden = n.Time < _from }); }
    private double _from = double.NegativeInfinity;
    /// <summary>特訓モード: from から、数えなおす (それより前の連打は、出さない)。</summary>
    public void Restart(double from) { _from = from - 1e-6; _state.Clear(); SetNotes(_notes); _first = 0; Total = 0; }
    /// <summary>特訓モードの一時停止: 全部見えるようにする (合計は、そのまま)。</summary>
    public void ShowAll() { _from = double.NegativeInfinity; var old = new Dictionary<Note, State>(_state); _state.Clear(); SetNotes(_notes); _first = 0; foreach (var (n, s) in old) if (_state.TryGetValue(n, out var now)) now.Shown = s.Hidden ? s.Shown : s.Hits > 0 ? s.Hits : s.Shown; }
    /// <summary>2 人で 1 つのくすだま: 打数を、相手と共通にする。</summary>
    public void Share(Note n, State s) => _state[n] = s;
    /// <summary>from から to の前までに始まる連打を、叩いた数。</summary>
    public int Rolls(double from, double to) { int c = 0; foreach (var n in _notes) if (n.Type is 5 or 6 && n.Time >= from - 1e-6 && n.Time < to - 1e-6) c += _state[n].Hits; return c; }

    public State Of(Note n) => _state.TryGetValue(n, out var s) ? s : _state[n] = new State { Need = Math.Max(1, n.Hits) };
    public float Red(Note n, double t) { var s = _state[n]; return (float)Math.Clamp(s.Red - Math.Max(0, t - s.LastHit - RedWait) * RedBack, 0, 1); }

    /// <summary>いま判定枠にあって、叩けるもの (連打は 4 つのキー全部、風船・くすだまはドンだけ)。なければ null。</summary>
    public Note? At(bool don, double t)
    {
        for (int i = _first; i < _notes.Count && _notes[i].Time <= t; i++)
            if (t < _notes[i].End && !_state[_notes[i]].Hidden && !_state[_notes[i]].Popped && (don || _notes[i].Type is 5 or 6)) return _notes[i];
        return null;
    }

    /// <summary>叩いた。</summary>
    public State Hit(Note n, double t)
    {
        var s = _state[n]; float red = Red(n, t);
        s.Hits++; Total++; s.LastHit = t;
        if (n.Type is 5 or 6) s.Red = Math.Min(1, red + (float)(1 / Math.Max(RedMin, (n.End - n.Time) * RedPerSec)));
        else if (s.Hits >= s.Need) s.Popped = true;
        return s;
    }

    /// <summary>叩き始めたのに、割れないまま終わった風船 (1 回だけ返す)。</summary>
    public Note? Fail(double t)
    {
        for (; _first < _notes.Count && t >= _notes[_first].End; _first++)
        {
            var s = _state[_notes[_first]];
            if (_notes[_first].Type == 7 && s.Hits > 0 && !s.Popped && !s.Failed) { s.Failed = true; return _notes[_first]; }
        }
        return null;
    }
}
