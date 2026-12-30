using System;
using System.Collections.Generic;

namespace MonoTaiko;

/// <summary>
/// 音符の下の「ドン」「カッ」の文字 (SENotes) を決める。参考の画面の並びから割り出したルール:
/// 音符を、間隔の近いかたまりに分けて、かたまりの最後だけを長い形 (ドン・カッ)、ほかを短い形 (ド・カ) にする。
/// 16 分で、ドンだけのかたまりは、2 個目・4 個目…が「コ」(最後は「ドン」)。
/// </summary>
public static class SeNotes
{
    // senotes/{番号}.png
    public const int Don = 0, Do = 1, Ko = 2, Ka = 3, Katsu = 4, BigDon = 5, BigKatsu = 6, Roll = 9, BigRoll = 10, RollEnd = 11, Balloon = 12, Kusudama = 13;
    private const double Eps = 0.02, Long = 0.5, Sixteenth = 0.25;       // 拍。8 分より離れていたら、いつも長い形

    /// <summary>譜面の、全部の音符の Se を決める。分岐があるときは、譜面 (普通・玄人・達人) ごとに。</summary>
    public static void Assign(Chart c)
    {
        for (int b = c.HasBranch ? 2 : 0; b >= 0; b--) Assign(c, c.Notes.FindAll(n => n.Branch < 0 || n.Branch == b));
    }

    private static void Assign(Chart c, List<Note> notes)
    {
        int count = notes.Count; var gap = new double[count + 1]; gap[count] = double.MaxValue;       // gap[i] = i から次の音符まで (拍)。gap[^1] は、最後の音符の次
        for (int i = 0; i < count; i++) gap[i] = i + 1 < count ? c.Beat(notes[i + 1].Time) - c.Beat(notes[i].End) : double.MaxValue;
        // かたまりの最後か: 次が遠い・前のほうが近い・次の音符が、もっと細かいかたまりに入っている
        bool Last(int i) => gap[i] > Long + Eps || i > 0 && gap[i - 1] < gap[i] - Eps || gap[i + 1] < gap[i] - Eps;

        for (int from = 0, to; from < count; from = to + 1)
        {
            for (to = from; !Last(to); to++) { }
            bool ko = to > from && Math.Abs(gap[from] - Sixteenth) < Eps;
            for (int i = from; i <= to && ko; i++) if (notes[i].Type is 2 or 4) ko = false;
            for (int i = from; i <= to; i++)
                notes[i].Se = notes[i].Type switch
                {
                    1 => i == to ? Don : ko && (i - from) % 2 == 1 ? Ko : Do,
                    2 => i == to ? Katsu : Ka,
                    3 => BigDon, 4 => BigKatsu, 5 => Roll, 6 => BigRoll, 7 => Balloon, _ => Kusudama,
                };
        }
    }
}
