using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 叩いたときの、判定枠のエフェクト (顔・爆発・とげ) と、判定の文字。
/// 動きの表は、04.ensogame/参考 の連番 (60fps。大音符の良) から測った。1 つの数字 = 1 コマ。
/// </summary>
public sealed class HitEffect
{
    public const int Frames = 18;
    private static readonly float[] FaceA = { 1, 1, 1, 1, 1, .95f, .93f, .90f, .85f, .81f, .74f, .68f, .62f, .56f, .51f, .45f, .32f, .15f, 0 };
    // 爆発: 横の何番めか・大きさ・濃さ
    private static readonly int[] BoomCell = { 0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2 };
    private static readonly float[] BoomS = { .64f, .93f, 1 };      // 広がるのは大音符だけ。小さい音符は、最初から通常の大きさ
    private static readonly float[] BoomA = { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, .85f, .65f, .42f, .2f, 0 };
    // とげ (大音符だけ): 1 回めは、外へ広がって消える。2 回めは、中心から伸びる
    private static readonly float[] Spike1S = { .63f, .90f, .98f, 1.02f, 1.065f, 1.085f, 1.1f };
    private static readonly float[] Spike1A = { 1, 1, 1, 1, 1, 1, .4f, 0 };
    private static readonly float[] Spike2S = { 0, 0, 0, 0, 0, .25f, .45f, .53f, .63f, .70f, .74f, .75f, .785f, .815f, .835f, .875f, .91f, .93f };
    private static readonly float[] Spike2A = { 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, .95f, .8f, .55f, .35f, .15f, 0 };
    // 文字: 判定枠の中心から、上へ
    private static readonly float[] TextY = { 130.5f, 126.5f, 121.5f, 116.5f, 111.5f };
    private static readonly float[] TextA = { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, .85f, .62f, .4f, .15f, 0 };
    private static T At<T>(T[] t, int f) => t[Math.Min(f, t.Length - 1)];

    // 出方は 2 パターン。いつも: 音符が消えて、爆発だけが 1 コマ出てから、音符が飛んでいく。
    // たまに (小さい音符だけ): 音符が判定枠の真ん中に 1 コマ残り、その上に小さい爆発が出る。新しい判定の文字と、ふつうの大きさの爆発は、次のコマから (参考の画面から。出る割合は仮)
    private const int LateOneIn = 30; private const float LateS = .375f;
    /// <summary>叩いてから、音符が飛びはじめるまで (どちらのパターンも、1 コマ)。</summary>
    public const double FlyDelay = 1 / 60.0;
    private (double At, bool Big, int Judge) _prev = (-9, false, 0); private bool _don;      // _prev: 1 コマ残っている間に見せる、前の顔
    private double _at = -9; private bool _big; private int _judge;      // judge: 0 良 / 1 可 / 2 不可 (文字だけ)
    private readonly System.Collections.Generic.List<(double At, int Judge)> _old = new();      // まだ消えていない、前の判定の文字 (古い順)

    /// <summary>新しく叩くと、前の顔と爆発は、入れかわる。前の文字は、消えるまで残る。</summary>
    public void Hit(bool don, bool big, int judge, double now) => Hit(don, big, judge, now, !big && judge < 2 && Random.Shared.Next(LateOneIn) == 0);
    public void Hit(bool don, bool big, int judge, double now, bool late)
    {
        _old.RemoveAll(o => FrameOf(o.At, now) >= Frames); if (Frame(now) is >= 0 and < Frames) _old.Add((_at, _judge));
        _prev = (_at, _big, _judge); _don = don; _big = big; _judge = judge; _at = late ? now + FlyDelay : now;
    }

    private static int FrameOf(double at, double now) => (int)Math.Floor((now - at) * 60 + 1e-6);
    private int Frame(double now) => FrameOf(_at, now);
    /// <summary>光る顔。音符より後ろ。c = 判定枠の中心。</summary>
    public void DrawFace(SpriteBatch sb, EnsoAssets a, Vector2 c, double now)
    {
        if (Frame(now) == -1) DrawFace(sb, a, c, FrameOf(_prev.At, now), _prev.Big, _prev.Judge); else DrawFace(sb, a, c, Frame(now), _big, _judge);
    }
    /// <summary>爆発・とげ (加算) と、判定の文字。音符より前。SpriteBatch は Begin していない状態で呼ぶ。</summary>
    public void DrawFront(SpriteBatch sb, EnsoAssets a, Vector2 c, double now)
    {
        if (_old.Count > 0 && a.JudgeText is { } t)      // 前の文字は、新しい爆発と文字の後ろ (参考の画面のとおり)
        {
            Gfx.Begin(sb); foreach (var o in _old) Text(sb, t, c, FrameOf(o.At, now), o.Judge); sb.End();
        }
        if (Frame(now) == -1) DrawLate(sb, a, c); else DrawFront(sb, a, c, Frame(now), _big, _judge);
    }

    // 1 コマ残った音符と、その上の小さい爆発
    private void DrawLate(SpriteBatch sb, EnsoAssets a, Vector2 c)
    {
        if (a.Flying[_don ? 0 : 1] is { } note) { Gfx.Begin(sb); sb.Draw(note, c - new Vector2(97.5f, 94.5f), Color.White); sb.End(); }
        if (a.Boom is not { } boom) return;
        Gfx.Begin(sb, additive: true); Put(sb, boom, new Rectangle(0, boom.Height / 4 * _judge, boom.Width / 5, boom.Height / 4), c, LateS, 1); sb.End();
    }

    public static void DrawFace(SpriteBatch sb, EnsoAssets a, Vector2 c, int f, bool big, int judge)
    {
        if (f >= 0 && f < Frames && judge < 2 && a.Face[judge * 2 + (big ? 1 : 0)] is { } face) Put(sb, face, face.Bounds, c, 1, At(FaceA, f));
    }

    public static void DrawFront(SpriteBatch sb, EnsoAssets a, Vector2 c, int f, bool big, int judge)
    {
        if (f < 0 || f >= Frames) return;
        if (judge < 2)
        {
            Gfx.Begin(sb, additive: true);
            if (a.Boom is { } boom)       // 縦: 小の良 / 小の可 / 大の良 / 大の可
                Put(sb, boom, new Rectangle(boom.Width / 5 * At(BoomCell, f), boom.Height / 4 * ((big ? 2 : 0) + judge), boom.Width / 5, boom.Height / 4), c, big ? At(BoomS, f) : 1, At(BoomA, f));
            if (big && a.Spike is { } sp)
            {
                var r = new Rectangle(0, sp.Height / 2 * judge, sp.Width, sp.Height / 2);
                Put(sb, sp, r, c, At(Spike1S, f), At(Spike1A, f)); Put(sb, sp, r, c, At(Spike2S, f), At(Spike2A, f));
            }
            sb.End();
        }
        if (a.JudgeText is not { } t) return;
        Gfx.Begin(sb);
        Text(sb, t, c, f, judge);
        sb.End();
    }

    private static void Text(SpriteBatch sb, Texture2D t, Vector2 c, int f, int judge)
    {
        if (f >= 0 && f < Frames) Put(sb, t, new Rectangle(0, t.Height / 3 * judge, t.Width, t.Height / 3), c - new Vector2(0, At(TextY, f)), 1, At(TextA, f));
    }

    private static void Put(SpriteBatch sb, Texture2D t, Rectangle r, Vector2 c, float scale, float alpha)
    {
        if (alpha > 0.002f && scale > 0) sb.Draw(t, c, r, Color.White * alpha, 0, new Vector2(r.Width / 2f, r.Height / 2f), scale, SpriteEffects.None, 0);
    }
}
