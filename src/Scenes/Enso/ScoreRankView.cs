using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// スコアランク (粋・雅・極)。点数がとどくと、どんちゃんの前に、下から上がってきて、少しふくらんで止まり、上へ消える。
/// 場所と動きは、参考の連番 (60fps) に、素材を 1 コマずつ当てはめて測ったもの。
/// </summary>
public sealed class ScoreRankView
{
    /// <summary>ランクになる点数 (仮)。scorerank.png の左からの順。</summary>
    private static readonly int[] Border = { 500_000, 600_000, 700_000, 800_000, 900_000, 950_000, 1_000_000 };
    /// <summary>この点数のランク (0〜6)。なければ -1。</summary>
    public static int RankOf(int score) => Array.FindLastIndex(Border, b => score >= b);
    private const int Cell = 200;
    private const float X = 152, Y = 138, LowerY = 942;        // 絵の中心。LowerY (仮): 2 人プレイの下の段は、上の段と上下反対の場所
    private const float RiseStep = 1.5f, LeaveStep = 32 / 14f; private const int RiseFrames = 13, FadeInFrames = 12, LeaveAt = 145, FadeOutFrames = 13;
    private const int PopAt = 14; private static readonly float[] Pop = { 1.02f, 1.04f, 1.05f, 1.06f, 1.08f, 1.06f, 1.045f, 1.035f, 1.02f };

    private readonly bool _lower; private int _got = -1; private double _at = -99;
    public ScoreRankView(bool lower) => _lower = lower;

    private static int Frame(double now, double at) => (int)Math.Floor((now - at) * 60 + 1e-6);
    private bool Showing(double now) => Frame(now, _at) < LeaveAt + FadeOutFrames;

    /// <summary>点数が入った。前のランクが出ている間は待ち、消えたあとの最初の 1 打で出す (連番で、極が 100 万点の数打あとに出ていたので)。</summary>
    public void Check(int score, double now)
    {
        if (Showing(now)) return;
        int r = RankOf(score);
        if (r > _got) { _got = r; _at = now; }
    }

    public void Draw(SpriteBatch sb, EnsoAssets a, double now)
    {
        if (_got < 0 || !Showing(now) || a.ScoreRank is not { } tex) return;
        int f = Frame(now, _at), o = f - LeaveAt;
        float alpha = o > 0 ? 1 - o / (float)FadeOutFrames : Math.Min(1, f / (float)FadeInFrames);
        float dy = o > 0 ? -LeaveStep * o : RiseStep * Math.Max(0, RiseFrames - f), s = f >= PopAt && f - PopAt < Pop.Length ? Pop[f - PopAt] : 1;
        sb.Draw(tex, new Vector2(X, _lower ? LowerY - dy : Y + dy), new Rectangle(_got * Cell, 0, Cell, Cell), Color.White * alpha, 0, new Vector2(Cell / 2f), s, SpriteEffects.None, 0);
    }
}
