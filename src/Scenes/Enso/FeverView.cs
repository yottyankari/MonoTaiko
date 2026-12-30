using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 魂ゲージが満タンの間、どんちゃんに重なる黄色い光 (FeverEffect) とキラキラ (Star)。どちらも足し算で、1 秒でくり返す。
/// 明るさ・場所・時刻は、参考の連番 (60fps) から測ったもの。
/// </summary>
public sealed class FeverView
{
    private const float X = 250, Y = 136, LowerShift = 805.5f;               // 光の中心。LowerShift: 2 人プレイの下の段 (どんちゃんのずれと同じ)
    private static readonly Vector2 Scale = new(1.2f, 1.4f);
    private const int Cycle = 60, Half = 30; private const float Low = 0.28f, High = 0.72f, FallFrom = 0.63f;      // 30 コマで明るくなり、すっと少し下がってから、30 コマで暗くなる
    // キラキラ: 場所と、出るコマ (光がいちばん暗いときを 0 として) と、大きさ。10 コマごとに出て、大きさはそのまま、10 コマで薄くなって消える。左側は、連番ではランクの後ろで、ほとんど見えなかった
    private static readonly (float X, float Y, int At, float Size)[] Stars = { (421, 79, 9, 0.8f), (408, 235, 19, 0.7f), (272, 149, 30, 1.4f), (427, 202, 39, 0.8f), (126, 42, 39, 0.8f), (326, 147, 49, 1.35f), (248, 23, 49, 1.1f), (258, 141, 59, 0.45f), (308, 17, 59, 1.1f) };
    private const int StarFrames = 10;

    private readonly bool _lower; private double _at = -1;
    public FeverView(bool lower) => _lower = lower;
    public void Update(bool full, double now) { if (!full) _at = -1; else if (_at < 0) _at = now; }

    private static Color Add(float a) => new(a, a, a, 0f);        // 乗算済みの絵に、これを掛けると、足し算になる

    /// <param name="alpha">どんちゃんの濃さ (風船で前に出ている間は 0)。</param>
    public void Draw(SpriteBatch sb, EnsoAssets a, float alpha, double now)
    {
        if (_at < 0 || alpha <= 0) return;
        int f = (int)Math.Floor((now - _at) * 60 + 1e-6); var shift = new Vector2(0, _lower ? LowerShift : 0); int k = f % Cycle;
        float p = k < Half ? MathHelper.Lerp(Low, High, k / (float)(Half - 1)) : MathHelper.Lerp(FallFrom, Low, (k - Half) / (float)Half);
        if (a.Fever is { } t) sb.Draw(t, new Vector2(X, Y) + shift, null, Add(p * alpha), 0, new Vector2(t.Width, t.Height) / 2, Scale, SpriteEffects.None, 0);
        if (a.FeverStar is not { } s) return;
        foreach (var (x, y, at, size) in Stars)
        {
            int j = ((f - at) % Cycle + Cycle) % Cycle; if (f < at || j >= StarFrames) continue;
            float u = j / (float)StarFrames;
            sb.Draw(s, new Vector2(x, y) + shift, null, Add((1 - u) * alpha), 0, new Vector2(s.Width, s.Height) / 2, size, SpriteEffects.None, 0);
        }
    }
}
