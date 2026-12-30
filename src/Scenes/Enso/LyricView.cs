using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace MonoTaiko;

/// <summary>演奏中の歌詞。画面の下の真ん中に出す (オリジナルなので、場所も大きさも仮)。</summary>
public sealed class LyricView
{
    private const float CenterX = 960, Bottom = 985, BottomAi = 860, LineH = 58, MaxW = 1760, Size = 44, Edge = 5;       // Bottom: 一番下の行の真ん中。AIバトル演奏は、曲名の上
    private readonly List<Lyric> _all; private readonly float _bottom;

    public LyricView(List<Lyric> all, bool ai) { _all = all; _bottom = ai ? BottomAi : Bottom; }

    /// <param name="t">曲の頭からの秒。</param>
    /// <param name="branch">その時刻に遊んでいる譜面 (0 普通 / 1 玄人 / 2 達人)。</param>
    public void Draw(GameContext ctx, double t, Func<double, int> branch)
    {
        string text = "";
        for (int i = _all.Count - 1; i >= 0; i--) if (_all[i].Time <= t && (_all[i].Branch < 0 || _all[i].Branch == branch(_all[i].Time))) { text = _all[i].Text; break; }
        if (text.Length == 0) return;
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            float size = PlayerNames.Fit(ctx, FontRole.Main, lines[i], Size, MaxW); var f = ctx.Fonts.Get(FontRole.Main, size); var m = TextDraw.MeasureSpaced(f, lines[i], FontRole.Main);
            TextDraw.OutlinedSpaced(ctx.Sb, f, FontRole.Main, lines[i], new Vector2(MathF.Round(CenterX - m.X / 2), MathF.Round(_bottom - (lines.Length - 1 - i) * LineH - m.Y / 2)), Color.White, Color.Black, Edge * size / Size);
        }
    }
}
