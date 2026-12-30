using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// レーンの色 (叩いた色・ゴーゴータイム) と、判定枠の炎、ゴーゴーに入ったときのスプラッシュ。
/// 動き・大きさ・濃さは、参考の連番 (60fps) に、素材を当てはめて測ったもの。
/// </summary>
public sealed class GoGoView
{
    // 叩いた色: 5 コマそのまま、4 コマで消える。黄色は、良・可のとき
    private const float RedAlpha = 0.7f, BlueAlpha = 0.6f, YellowAlpha = 0.7f; private const int FlashHold = 5, FlashFade = 4;
    // ゴーゴーの帯: 足し算で重ねる。2 コマ目から 6 コマで、真ん中から上下に開き、終わりは 4 コマで消える
    private const float LaneAlpha = 0.45f, LaneMid = 109; private const int OpenAt = 2, OpenFrames = 6, EndFrames = 4;
    // 炎: 8 枚を 0.25 秒で回る。絵の中の炎の玉の中心 (84, 186) を、判定枠の中心に合わせて (測ると -4.5 / -3.5 ずれ)、右に 15 度傾ける。大きくなっても、中心は同じ
    private static readonly int[] FireOrder = { 1, 2, 3, 4, 0, 5, 6, 7 };
    private static readonly float[] FireSize = { 1.4f, 2.2f, 2.8f, 3.15f, 3.2f, 3.2f, 3.07f, 3.0f, 2.85f, 2.6f, 2.45f, 2.36f, 2.26f, 2.15f, 2.05f, 1.85f, 1.68f, 1.55f, 1.4f };
    private static readonly Vector2 FireBody = new(84, 186), FireShift = new(-4.5f, -3.5f);
    private const float FireDeg = 15, FireNormal = 1.4f, FireCalm = 0.72f; private const int FireDimAt = 22, FireDimFrames = 7;
    // スプラッシュ: 根元の x と、傾き (度)。右の 2 本は、左右反対の絵。1 枚 2 コマ
    private static readonly (float X, float Deg, bool Flip)[] Splash = { (70, 12, false), (434, 6, false), (792, 0, false), (1117, 0, false), (1478, -6, true), (1841, -12, true) };
    private const float SplashY = 1090, SplashScale = 1.4f;

    private readonly float _top; private bool _on; private double _onAt = -99, _offAt = -99, _tapAt = -99, _goodAt = -99; private bool _don;
    public GoGoView(float top) => _top = top;

    private static double Frame(double now, double at) => Math.Floor((now - at) * 60 + 1e-6);
    private static Color Add(float a) => new(a, a, a, 0f);        // 乗算済みの絵に、これを掛けると、足し算になる

    public void Update(bool gogo, double now) { if (gogo && !_on) _onAt = now; else if (!gogo && _on) _offAt = now; _on = gogo; }
    /// <summary>太鼓を叩いた (音符がなくても)。</summary>
    public void Tap(bool don, double now) { _don = don; _tapAt = now; }
    /// <summary>良・可だった。</summary>
    public void Good(double now) => _goodAt = now;

    private float Power(double now) => _on ? 1 : (float)Math.Clamp(1 - (Frame(now, _offAt) + 1) / EndFrames, 0, 1);
    private static float Flash(double f) => f < 0 ? 0 : (float)Math.Clamp(1 - (f - FlashHold + 1) / FlashFade, 0, 1);

    /// <summary>レーンの色。レーンの絵の、すぐ上に描く。</summary>
    public void DrawLane(SpriteBatch sb, EnsoAssets a, float laneX, double now)
    {
        var at = new Vector2(laneX, _top); float tap = Flash(Frame(now, _tapAt)), good = Flash(Frame(now, _goodAt));
        if (tap > 0 && a.LaneFlash[_don ? 0 : 1] is { } c) sb.Draw(c, at, Color.White * ((_don ? RedAlpha : BlueAlpha) * tap));
        if (good > 0 && a.LaneFlash[2] is { } y) sb.Draw(y, at, Color.White * (YellowAlpha * good));
        float open = (float)Math.Clamp((Frame(now, _onAt) - OpenAt + 1) / OpenFrames, 0, 1), p = Power(now);
        if (p > 0 && open > 0 && a.LaneGoGo is { } g) sb.Draw(g, at + new Vector2(0, LaneMid), null, Add(LaneAlpha * p), 0, new Vector2(0, LaneMid), new Vector2(1, open), SpriteEffects.None, 0);
    }

    /// <summary>炎。outside: レーンの外にはみ出す分 (どんちゃんより後ろ) / そうでなければ、レーンの中の分。Begin しなおすので、sb は Begin 済みの状態で呼ぶ。</summary>
    public void DrawFire(SpriteBatch sb, EnsoAssets a, Vector2 center, bool outside, double now)
    {
        float p = Power(now); if (p <= 0) return;
        int f = (int)Math.Min(Frame(now, _onAt), 1e6); if (a.Fire[FireOrder[(int)((now - _onAt) * 32) & 7]] is not { } t) return;
        float s = f < FireSize.Length ? FireSize[Math.Max(f, 0)] : FireNormal;
        p *= MathHelper.Lerp(1, FireCalm, Math.Clamp((f - FireDimAt) / (float)FireDimFrames, 0, 1));
        sb.End();
        int top = (int)_top, low = top + (int)EnsoLane.Height;
        // 2 人プレイの下の段は、上にははみ出さない
        if (outside) { if (_top <= 276) Part(0, top); Part(low, Gfx.H); } else Part(top, low);
        Gfx.Begin(sb);
        void Part(int from, int to)
        {
            Gfx.BeginClip(sb, new Rectangle(0, from, Gfx.W, to - from));
            sb.Draw(t, center + FireShift, null, Add(p), MathHelper.ToRadians(FireDeg), FireBody, s, SpriteEffects.None, 0);
            sb.End();
        }
    }

    /// <summary>スプラッシュ。背景のすぐ前 (レーンより後ろ)。</summary>
    public void DrawSplash(SpriteBatch sb, EnsoAssets a, double now)
    {
        int f = (int)Math.Min((Frame(now, _onAt) + 1) / 2, 999); if (f < 0 || f >= a.Splash.Length || a.Splash[f] is not { } t) return;
        foreach (var (x, deg, flip) in Splash)
            sb.Draw(t, new Vector2(x, SplashY), null, Add(1), MathHelper.ToRadians(deg), new Vector2(t.Width / 2f, t.Height), SplashScale, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
    }
}
