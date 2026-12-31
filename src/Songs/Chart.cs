using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MonoTaiko;

/// <summary>音符 1 つ。Type は TJA の数字のまま: 1 ドン / 2 カッ / 3 ドン(大) / 4 カッ(大) / 5 連打 / 6 連打(大) / 7 風船 / 9 くすだま。</summary>
public sealed class Note
{
    public int Type;
    public double Time, End;               // 譜面の頭 (#START) からの秒。End は、連打・風船・くすだまの終わり (ほかは Time と同じ)
    public double Bpm, Scroll, EndBpm, EndScroll;
    public int Hits;                       // 風船・くすだまの、割れるまでの打数
    public int Branch = -1;                // -1 = 分岐の外、0 普通 / 1 玄人 / 2 達人
    public int Part = -1;                  // 何番目の分岐 (Chart.Branches) の中か
    public int Se;                         // 下に出る文字 (SeNotes の番号)
    public bool IsHit => Type is >= 1 and <= 4;
}

public sealed record BarLine(double Time, double Bpm, double Scroll, int Branch, int Part);

/// <summary>譜面分岐 1 回分 (#BRANCHSTART)。JudgeAt (1 小節前) までの成績で、Start からの譜面を決める。From: 数え始めの時刻 (前の #SECTION)。</summary>
/// <param name="Roll">false = 精度 (%) / true = 連打の数。</param>
public sealed record BranchPoint(double From, double JudgeAt, double Start, bool Roll, double Expert, double Master)
{
    public int Pick(double value) => value >= Master ? 2 : value >= Expert ? 1 : 0;
}

/// <summary>1 コース分の譜面。拍の長さや #BPMCHANGE などは、全部、秒に直してある。</summary>
public sealed class Chart
{
    public readonly List<Note> Notes = new();
    public readonly List<BarLine> Bars = new();
    /// <summary>小節の頭の時刻 (小節線が見えない小節も。早い順。分岐の同じ小節は、1 つに数える)。</summary>
    public readonly List<double> Measures = new();
    public readonly List<(double Start, double End, int Branch)> Gogo = new();
    public readonly List<BranchPoint> Branches = new();
    public readonly List<(double Time, int Branch)> Holds = new();       // #LEVELHOLD: この譜面でここを通ったら、あとは分岐しない
    /// <param name="branch">いまの譜面 (0 普通 / 1 玄人 / 2 達人)。</param>
    public bool IsGogo(double t, int branch) { foreach (var g in Gogo) if (t >= g.Start && t < g.End && (g.Branch < 0 || g.Branch == branch)) return true; return false; }

    private readonly List<(double T, double Bpm, double Beat)> _tempo = new();
    /// <summary>譜面の頭から、何拍目か (BPM の変化を、全部足したもの。頭より前は、マイナス)。</summary>
    public double Beat(double t)
    {
        if (_tempo.Count == 0) return t * 2;
        int i = _tempo.Count - 1; while (i > 0 && _tempo[i].T > t) i--;
        return _tempo[i].Beat + (t - _tempo[i].T) * _tempo[i].Bpm / 60;
    }
    private void Tempo(double t, double bpm) => _tempo.Add((t, bpm, _tempo.Count == 0 ? 0 : _tempo[^1].Beat + (t - _tempo[^1].T) * _tempo[^1].Bpm / 60));

    // 時間が前にもどったとき: それより後の BPM の変化を捨てて、拍が、とぎれずにつづくようにする
    private void RewindTempo(double t, double bpm) { while (_tempo.Count > 1 && _tempo[^1].T >= t) _tempo.RemoveAt(_tempo.Count - 1); Tempo(t, bpm); }

    public readonly List<Lyric> Lyrics = new();       // #LYRIC (Time は、ここでは譜面の頭からの秒)
    public string LyricFile = "";          // LYRICS: / LYRICFILE: (歌詞のファイル)
    public double Length;                  // #END の場所 (秒)
    public double Offset;                  // OFFSET: 曲の中での譜面の頭 = -Offset 秒
    public float SongVol = 1, SeVol = 1;   // SONGVOL: / SEVOL: (100 = そのまま)
    public bool HasBranch, Double;         // Double: 双打譜面 (2 人で別々の譜面)
    public int Level = 1;                  // LEVEL: ★の数

    /// <summary>.tja の 1 コース (0 かんたん 〜 4 裏) を読む。なければ null。</summary>
    /// <param name="part">双打譜面 (STYLE:Double) の、0 = P1 / 1 = P2 を読む。双打譜面がなければ、ふつうの譜面。-1 なら、ふつうの譜面 (それがなければ、双打の P1)。</param>
    public static Chart? Load(string file, int course, int part = -1)
    {
        var lines = SongLibrary.ReadText(file).Split('\n');
        double bpm = 120, offset = 0, songVol = 100, seVol = 100;
        int cur = 3, level = 1; bool dbl = false; var balloon = new List<int>();
        Chart? spare = null, single = null; string lyricFile = "", other = part == 1 ? "P1" : "P2";
        for (int i = 0; i < lines.Length; i++)
        {
            string line = Clean(lines[i]);
            if (line.Length == 0) continue;
            if (line[0] == '#')
            {
                if (!line.StartsWith("#START", StringComparison.OrdinalIgnoreCase)) continue;
                string side = line[6..].Trim().ToUpperInvariant();
                int end = i + 1;
                while (end < lines.Length && !Clean(lines[end]).Equals("#END", StringComparison.OrdinalIgnoreCase)) end++;
                bool two = dbl || side.Length > 0;
                if (cur == course && side != other)
                {
                    var c = new Chart { Offset = offset, SongVol = (float)(songVol / 100), SeVol = (float)(seVol / 100), Level = level, LyricFile = lyricFile };
                    c.Parse(lines, i + 1, end, bpm, balloon);
                    if (two) { c.Double = true; if (part >= 0) return c; spare ??= c; }
                    else if (part < 0) return c;
                    else single ??= c;
                }
                i = end; continue;
            }
            int colon = line.IndexOf(':'); if (colon < 0) continue;
            string key = line[..colon].Trim().ToUpperInvariant(), val = line[(colon + 1)..].Trim();
            switch (key)
            {
                case "BPM": bpm = Num(val, bpm); break;
                case "OFFSET": offset = Num(val, offset); break;
                case "LYRICS": case "LYRICFILE": lyricFile = val; break;
                case "SONGVOL": songVol = Math.Clamp(Num(val, 100), 0, 200); break;
                case "SEVOL": seVol = Math.Clamp(Num(val, 100), 0, 200); break;
                case "COURSE": cur = SongLibrary.CourseIndex(val, cur); dbl = false; balloon = new(); break;
                case "LEVEL": level = (int)Math.Clamp(Num(val, 1), 1, 99); break;
                case "STYLE": dbl = val.Equals("Double", StringComparison.OrdinalIgnoreCase) || val == "2"; break;
                case "BALLOON":
                    balloon = new();
                    foreach (var b in val.Split(',')) if (int.TryParse(b.Trim(), out int n)) balloon.Add(n);
                    break;
            }
        }
        return single ?? spare;
    }

    private static string Clean(string s) { int c = s.IndexOf("//", StringComparison.Ordinal); return (c >= 0 ? s[..c] : s).Trim(); }
    private static double Num(string s, double def) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : def;

    private struct State { public double T, Bpm, Scroll, Beats; public bool BarOn; }

    private void Parse(string[] lines, int from, int to, double bpm, List<int> balloon)
    {
        var st = new State { T = 0, Bpm = bpm, Scroll = 1, Beats = 4, BarOn = true };
        Tempo(0, bpm);
        var atBranch = st; int branch = -1, balloonNo = 0; double gogo = -1, section = 0, lastSection = 0, head = 0; bool gogoAtBranch = false; Note? open = null;
        var measure = new List<string>();        // カンマまでの、数字 (1 文字ずつ) と、# の命令
        int digits = 0;

        void Close(double t) { if (open == null) return; open.End = Math.Max(t, open.Time); open.EndBpm = st.Bpm; open.EndScroll = st.Scroll; open = null; }
        // ゴーゴーを、いまの譜面の分として、ここで区切る。返り値 = ゴーゴー中だったか
        bool CutGogo() { if (gogo < 0) return false; if (st.T > gogo) Gogo.Add((gogo, st.T, branch)); gogo = -1; return true; }
        void Enter(int b) { if (!HasBranch) return; CutGogo(); st = atBranch; branch = b; if (gogoAtBranch) gogo = st.T; }
        void Command(string s)
        {
            int sp = s.IndexOfAny(new[] { ' ', '\t' }); string name = (sp < 0 ? s : s[..sp]).ToUpperInvariant(), arg = sp < 0 ? "" : s[(sp + 1)..].Trim();
            switch (name)
            {
                case "#BPMCHANGE": { double v = Num(arg, st.Bpm); if (v > 0) { st.Bpm = v; if (branch <= 0) Tempo(st.T, v); } break; }
                case "#DELAY":            // 秒だけ、譜面をおくらせる (マイナスなら、早める)
                {
                    double v = Num(arg, 0); if (v == 0) break;
                    st.T += v; if (v < 0 && branch <= 0) RewindTempo(st.T, st.Bpm);
                    break;
                }
                case "#LYRIC": Lyrics.Add(new(st.T, arg.Replace("\\n", "\n"), branch)); break;
                case "#SCROLL": st.Scroll = Num(arg, st.Scroll); break;
                case "#MEASURE":
                    var p = arg.Split('/');
                    if (p.Length == 2 && Num(p[0], 0) is > 0 and var a && Num(p[1], 0) is > 0 and var b) st.Beats = 4 * a / b;
                    break;
                case "#GOGOSTART": if (gogo < 0) gogo = st.T; break;
                case "#GOGOEND": CutGogo(); break;
                case "#BARLINEOFF": st.BarOn = false; break;
                case "#BARLINEON": st.BarOn = true; break;
                case "#SECTION": if (section < st.T) lastSection = section; section = st.T; break;
                case "#LEVELHOLD": Holds.Add((st.T, branch)); break;
                case "#BRANCHSTART":
                    gogoAtBranch = CutGogo(); HasBranch = true; branch = -1; atBranch = st;
                    var q = arg.Split(',');
                    Branches.Add(new BranchPoint(section < st.T ? section : lastSection, head, st.T, q[0].Trim().StartsWith("r", StringComparison.OrdinalIgnoreCase), q.Length > 1 ? Num(q[1], 101) : 101, q.Length > 2 ? Num(q[2], 102) : 102));
                    break;
                case "#N": Enter(0); break;
                case "#E": Enter(1); break;
                case "#M": Enter(2); break;
                case "#BRANCHEND": { bool on = CutGogo(); branch = -1; if (on) gogo = st.T; Tempo(st.T, st.Bpm); break; }
            }
        }
        void Digit(char c)
        {
            int type = c switch { 'A' or 'a' => 3, 'B' or 'b' => 4, _ => c - '0' };
            if (type == 0) return;
            if (type == 8) { Close(st.T); return; }
            if (type >= 5 && open != null) return;            // 連打の途中で、同じ数字がつづく書き方 (9 ... 9 ... 8 など)
            Close(st.T);
            var n = new Note { Type = type, Time = st.T, End = st.T, Bpm = st.Bpm, EndBpm = st.Bpm, Scroll = st.Scroll, EndScroll = st.Scroll, Branch = branch, Part = branch < 0 ? -1 : Branches.Count - 1 };
            if (type is 7 or 9) { n.Hits = balloonNo < balloon.Count ? balloon[balloonNo] : 5; balloonNo++; }
            if (type >= 5) open = n;
            Notes.Add(n);
        }
        void Flush()
        {
            bool first = true; double beats = st.Beats; head = st.T;
            void Head() { if (!first) return; first = false; beats = st.Beats; Measures.Add(st.T); if (st.BarOn) Bars.Add(new BarLine(st.T, st.Bpm, st.Scroll, branch, branch < 0 ? -1 : Branches.Count - 1)); }
            foreach (var m in measure)
            {
                if (m[0] == '#') { Command(m); continue; }
                Head(); Digit(m[0]);
                st.T += beats / digits * 60 / st.Bpm;
            }
            Head();
            if (digits == 0) st.T += beats * 60 / st.Bpm;     // カンマだけの小節
            measure.Clear(); digits = 0;
        }

        for (int i = from; i < to; i++)
        {
            string line = Clean(lines[i]);
            if (line.Length == 0) continue;
            if (line[0] == '#') { if (digits == 0) { foreach (var m in measure) Command(m); measure.Clear(); Command(line); } else measure.Add(line); continue; }
            foreach (char c in line)
            {
                if (c == ',') Flush();
                else if (c is >= '0' and <= '9' or 'A' or 'B' or 'a' or 'b') { measure.Add(c.ToString()); digits++; }
            }
        }
        foreach (var m in measure) if (m[0] == '#') Command(m);
        Close(st.T);
        CutGogo();
        Length = st.T;
        Measures.Sort(); for (int i = Measures.Count - 1; i > 0; i--) if (Measures[i] - Measures[i - 1] < 0.001) Measures.RemoveAt(i);
        SeNotes.Assign(this);
    }
}
