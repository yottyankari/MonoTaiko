using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 風船のふくらみと、残りの打数の吹き出し。叩いた割合で 1〜7 段目、割れたら 8 段目を見せて消える。
/// 割れないまま終わると、1 段ずつしぼんで、回りながら舞って消える。
/// </summary>
public sealed class BalloonPopup
{
    // 判定枠の中心からの場所。参考の画面に素材を重ねて測ったもの。叩いているときは、しぼむときより 4px 右にある
    private const float AnimeX = 222.5f, FailX = 218.5f, AnimeY = -1.5f, PopupX = 113.5f, PopupY = -218.5f, NumberX = -1, NumberY = -16, Step = 64, InnerW = 200;
    private const float Lower2P = 173;       // 2P は、風船も吹き出しも、レーンの中心から見て、これだけ下 (参考の写真から。ずれは 4px くらいありうる)
    private const int Stages = 8, CellW = 72, CellH = 86;
    private const double PopHold = 0.1, PopFade = 0.05;
    // 割れなかったとき (参考の連番を 1 コマずつ測ったもの): 1 コマに 1 段しぼみ、いちばん小さい風船が StillFrames コマ止まったあと、下の表のとおりに舞う。最後の場所で LastFrames コマ止まって、消える
    private const int StillFrames = 2, LastFrames = 6;
    private const float SmallX = 68, SmallY = 180;       // いちばん小さい風船の中心 (コマの中で)
    private static readonly (float X, float Y, float Deg)[] Flutter =       // 小さい風船の中心 (判定枠の中心から) と、角度
    [
        (115.8f, 2.1f, 6), (138.5f, 11.8f, 12), (158.9f, 25.9f, 18), (175.9f, 44.1f, 24), (189.5f, 65.3f, 30), (199.9f, 88.1f, 35.5f),
        (220.6f, 66.3f, 52.6f), (248.1f, 54.0f, 69.4f), (278.8f, 55.4f, 86.6f), (306.3f, 68.4f, 103.1f), (327.4f, 91.0f, 120.4f),
        (339.4f, 77.9f, 130.7f), (354.9f, 69.6f, 140.5f), (372.4f, 66.8f, 150.4f), (389.6f, 68.5f, 160.5f), (405.8f, 75.1f, 170.1f), (419.5f, 85.5f, 180),
    ];

    private enum State { None, Active, Popped, Failed }
    private readonly bool _lower; private State _state; private int _hits, _need = 1; private double _at;

    public BalloonPopup(bool lower) => _lower = lower;

    public void Hit(Note n, LongNotes.State s, double now) { _hits = s.Hits; _need = Math.Max(1, n.Hits); _state = s.Popped ? State.Popped : State.Active; _at = now; }
    public void Fail(double now) { if (_state == State.Active) { _state = State.Failed; _at = now; } }
    public void Cancel() => _state = State.None;
    private int Stage => Math.Min(Stages - 2, _hits * (Stages - 1) / _need);

    /// <param name="c">判定枠の中心。</param>
    public void Draw(SpriteBatch sb, EnsoAssets a, Vector2 c, double now)
    {
        if (_lower) c.Y += Lower2P;
        double t = now - _at; var at = c + new Vector2(AnimeX, AnimeY);
        switch (_state)
        {
            case State.Active:
                Balloon(sb, a, at, Stage, Color.White);
                if (a.BalloonBubble is { } b) sb.Draw(b, c + new Vector2(PopupX, PopupY) - new Vector2(b.Width / 2, b.Height / 2), null, Color.White, 0, Vector2.Zero, 1, SpriteEffects.None, 0);
                if (a.BalloonNumber is { } num)
                {
                    string s = (_need - _hits).ToString(); float step = Step, y = c.Y + PopupY + NumberY + CellH / 2f;
                    float k = Math.Min(1, InnerW / (step * (s.Length - 1) + CellW));       // 桁が多いときは、吹き出しに収める
                    for (int i = 0; i < s.Length; i++)
                        sb.Draw(num, new Vector2(c.X + PopupX + NumberX + (i - (s.Length - 1) / 2f) * step * k, y), new Rectangle((s[i] - '0') * CellW, 0, CellW, CellH), Color.White, 0, new Vector2(CellW / 2f, CellH), new Vector2(k, k * RollPopup.Bump(t)), SpriteEffects.None, 0);
                }
                break;
            case State.Popped:
                if (t < PopHold + PopFade) Balloon(sb, a, at, Stages - 1, Color.White * (float)Math.Min(1, 1 - (t - PopHold) / PopFade));
                else _state = State.None;
                break;
            case State.Failed:
                int f = (int)(t * 60 + 0.001), k0 = f - Stage - StillFrames; at.X = c.X + FailX;
                if (k0 < 0) Balloon(sb, a, at, Math.Max(0, Stage - f), Color.White);
                else if (k0 < Flutter.Length + LastFrames - 1) { var m = Flutter[Math.Min(k0, Flutter.Length - 1)]; Small(sb, a, c + new Vector2(m.X, m.Y), m.Deg); }
                else _state = State.None;
                break;
        }
    }

    private void Balloon(SpriteBatch sb, EnsoAssets a, Vector2 at, int stage, Color color)
    {
        if (a.Balloon is not { } t) return;
        int h = t.Height / Stages;
        sb.Draw(t, at, new Rectangle(0, h * stage, t.Width, h), color, 0, new Vector2(t.Width / 2f, h / 2f), 1, SpriteEffects.None, 0);
    }

    private void Small(SpriteBatch sb, EnsoAssets a, Vector2 at, float deg)
    {
        if (a.Balloon is not { } t) return;
        sb.Draw(t, at, new Rectangle(0, 0, t.Width, t.Height / Stages), Color.White, MathHelper.ToRadians(deg), new Vector2(SmallX, SmallY), 1, SpriteEffects.None, 0);
    }
}
