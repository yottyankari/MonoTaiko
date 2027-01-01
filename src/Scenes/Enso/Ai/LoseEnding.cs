using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// AIバトル演奏に負けたときの「バトル終了」。暗くなる → 両側に回路の線 → 真ん中が光って輪が広がる → 文字の円 → 白く光って、歯車の円と輪が残る。
/// 場所と時間は、参考の動画をコマ送りして測ったもの。表の時間は、始まってからの秒。
/// </summary>
public sealed class LoseEnding : IDisposable
{
    private static readonly Color Teal = new(72, 214, 186);
    private readonly Texture2D _circle = MakeCircle(), _glow = MakeGlow();

    // (秒, 値) の表
    private static readonly (float, float)[] Dim = { (0, 0.4f), (.017f, .47f), (.035f, .7f), (1.0f, .7f), (1.12f, .5f) };
    private static readonly (float, float)[] BurstR = { (.045f, 130), (.065f, 185), (.085f, 232), (.105f, 269), (.115f, 310), (.165f, 430), (.19f, 480) }, BurstA = { (.045f, 1), (.085f, 1), (.105f, .8f), (.115f, .7f), (.155f, .35f), (.165f, .2f), (.19f, 0) };
    private static readonly (float, float)[] WaveR = { (.095f, 90), (.115f, 110), (.155f, 145), (.185f, 180), (.255f, 250), (.315f, 319), (.385f, 400), (.455f, 487), (.515f, 570), (.585f, 660), (.655f, 746), (.715f, 820) }, WaveA = { (.095f, 1), (.345f, 1), (.385f, .85f), (.455f, .75f), (.515f, .6f), (.585f, .35f), (.655f, .15f), (.715f, 0) };
    private static readonly (float, float)[] DiscR = { (.37f, 205), (.385f, 224), (.455f, 274), (.515f, 331), (.585f, 266), (.605f, 276) };
    private static readonly (float, float)[] TextK = { (.37f, .8f), (.385f, .85f), (.455f, 1.06f), (.515f, 1.05f), (.585f, .92f), (.625f, .91f), (.715f, 1) };
    private static readonly (float, float)[] GearK = { (.595f, .9f), (.625f, .95f), (.715f, 1) };
    private static readonly (float, float)[] RingK = { (.515f, .78f), (.585f, .93f), (.625f, 1) };
    private static readonly (float, float)[] FlashR = { (.6f, 270), (.655f, 325), (.685f, 385), (.715f, 416), (1.1f, 446) }, FlashA = { (.37f, .75f), (.455f, 0), (.595f, 0), (.615f, .85f), (.655f, .92f), (.685f, 1), (.715f, .9f), (.755f, .75f), (.815f, .6f), (.885f, .45f), (.965f, .25f), (1.085f, 0) };

    // 光の玉が通る道 (左側。Lose_Circuit の画像の中の場所)。右側は、画面の真ん中で 180 度回したもの
    private static readonly Vector2 At = new(-54, 281);
    private const float Speed = 1320;
    private static readonly Vector2[] Main = { new(986, 265), new(711, 259), new(658, 298), new(618, 324), new(322, 324), new(296, 312), new(290, 290), new(290, 212), new(280, 190), new(256, 181), new(50, 181), new(24, 192), new(17, 215), new(17, 262) };
    private static readonly (float Arrive, Vector2[] Path)[] Branches =       // 行き止まりの丸に着く秒
    {
        (.465f, new Vector2[] { new(817, 269), new(817, 212), new(808, 188), new(785, 179), new(629, 179) }),
        (.545f, new Vector2[] { new(930, 465), new(903, 480), new(895, 510), new(885, 533), new(862, 541), new(714, 541) }),
        (.625f, new Vector2[] { new(640, 360), new(640, 440), new(630, 464), new(606, 473), new(473, 473) }),
        (.745f, new Vector2[] { new(525, 324), new(525, 362), new(515, 386), new(490, 394), new(359, 394) }),
        (.825f, new Vector2[] { new(603, 275), new(570, 262), new(561, 240), new(561, 165), new(545, 138), new(520, 133), new(490, 145), new(480, 170), new(480, 208), new(470, 232), new(445, 240), new(366, 240) }),
        (.855f, new Vector2[] { new(213, 185), new(213, 240), new(203, 266), new(178, 274), new(125, 277) }),
        (.895f, new Vector2[] { new(980, 111), new(880, 111), new(856, 98), new(847, 70), new(838, 44), new(815, 34), new(505, 34) }),
    };

    /// <summary>画面を暗くする。曲名の板は、暗くならないので、その前に描く。</summary>
    public void DrawDim(SpriteBatch sb, double s) => sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.Black * In(Dim, (float)s));

    /// <param name="text">「バトル終了」を、この大きさと濃さで描く。</param>
    public void Draw(SpriteBatch sb, double sec, Texture2D? circuit, Texture2D? ring, Texture2D? gear, Action<float, float> text)
    {
        float s = (float)sec; var mid = new Vector2(960, 540);
        if (circuit != null && s < 1.08f)
        {
            var c = Color.White * Math.Clamp((1.08f - s) / .13f, 0, 1); var half = new Vector2(circuit.Width, circuit.Height) / 2;
            sb.Draw(circuit, At + half, null, c, 0, half, 1, SpriteEffects.None, 0); sb.Draw(circuit, 2 * mid - At - half, null, c, MathF.PI, half, 1, SpriteEffects.None, 0);
        }
        if (s is >= .045f and < .19f) { float r = In(BurstR, s), a = In(BurstA, s); Rim(r, a * .6f); Circle(r, Teal * a); Circle(r * .63f, Color.White * a); }
        if (s is >= .095f and < .715f) Image(ring, In(WaveR, s) / 424, In(WaveA, s), s * .5f);
        if (s >= .035f)
        {
            float run = s < .385f ? 1111 * (s - .035f) : 389 + Speed * (s - .385f); Ball(Main, run, 1);
            if (circuit != null) foreach (var (arrive, path) in Branches) Ball(path, Length(path) + Speed * (s - arrive), Math.Clamp((arrive + .2f - s) / .12f, 0, 1));
        }
        if (s < .37f) return;
        if (s >= .515f) Image(ring, In(RingK, s), Math.Clamp((s - .515f) / .05f, 0, 1), s * .25f);       // 回る速さは仮
        float flash = In(FlashA, s), dr = In(DiscR, s);
        if (s < .605f) { Rim(dr, 1); Circle(dr, Color.White); } else Image(gear, In(GearK, s), 1, -s * .18f);
        text(In(TextK, s), 1);
        if (flash > 0) { float r = s < .5f ? dr : In(FlashR, s); if (s is >= .5f and < .73f) Rim(r, flash * flash * Math.Clamp((.73f - s) / .03f, 0, 1)); Circle(r, Color.White * flash); }

        void Circle(float r, Color c) => sb.Draw(_circle, mid, null, c, 0, new Vector2(_circle.Width / 2f), r * 2 / (_circle.Width - 4), SpriteEffects.None, 0);
        void Rim(float r, float a) { for (int i = 7; i >= 1; i--) Circle(r + i * 3.5f, Teal * (a * .2f)); }       // 円の外に、にじむ光
        void Glow(Vector2 at, float r, float a) => sb.Draw(_glow, at, null, Color.White * a, 0, new Vector2(_glow.Width / 2f), r * 2 / _glow.Width, SpriteEffects.None, 0);
        void Image(Texture2D? t, float k, float a, float turn) { if (t != null && a > 0) sb.Draw(t, mid, null, Color.White * a, turn, new Vector2(t.Width, t.Height) / 2, k, SpriteEffects.None, 0); }
        // 光の玉と、うしろに引く細い線。左と、180 度回した右
        void Ball(Vector2[] path, float run, float a)
        {
            float full = Length(path); if (run < 0 || a <= 0 || path == Main && run > full + 100) return;
            float head = Math.Min(run, full);
            for (float d = Math.Max(0, run - 90); d < head; d += 4) Both(Along(path, d), p => sb.Draw(Gfx.Pixel, new Rectangle((int)p.X - 4, (int)p.Y - 4, 8, 8), Color.White * (a * .8f)));
            if (path != Main || run <= full) Both(Along(path, head), p => Glow(p, 66, a));
        }
        void Both(Vector2 p, Action<Vector2> draw) { p += At; draw(p); draw(2 * mid - p); }
    }

    private static float In((float T, float V)[] k, float s)
    {
        if (s <= k[0].T) return k[0].V;
        for (int i = 1; i < k.Length; i++) if (s < k[i].T) return MathHelper.Lerp(k[i - 1].V, k[i].V, (s - k[i - 1].T) / (k[i].T - k[i - 1].T));
        return k[^1].V;
    }
    private static float Length(Vector2[] p) { float l = 0; for (int i = 1; i < p.Length; i++) l += Vector2.Distance(p[i - 1], p[i]); return l; }
    private static Vector2 Along(Vector2[] p, float d)
    {
        for (int i = 1; i < p.Length; i++) { float l = Vector2.Distance(p[i - 1], p[i]); if (d <= l) return Vector2.Lerp(p[i - 1], p[i], d / l); d -= l; }
        return p[^1];
    }

    private static Texture2D MakeCircle() => Make(1024, r => Color.White * Math.Clamp(510 - r * 512, 0, 1));
    private static Texture2D MakeGlow() => Make(256, r =>
    {
        if (r >= 1) return Color.Transparent;
        float core = Math.Clamp((.36f - r) / .08f, 0, 1), halo = .9f * MathF.Pow(1 - r, 1.9f) * 1.9f; return Color.Lerp(Teal * Math.Min(halo, .9f), Color.White, core);
    });
    /// <summary>真ん中からの距離 (ふちが 1) で色が決まる、丸い画像。</summary>
    private static Texture2D Make(int size, Func<float, Color> color)
    {
        var px = new Color[size * size]; float h = size / 2f;
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) px[y * size + x] = color(MathF.Sqrt((x + .5f - h) * (x + .5f - h) + (y + .5f - h) * (y + .5f - h)) / h);
        var t = new Texture2D(Gfx.Pixel.GraphicsDevice, size, size); t.SetData(px); return t;
    }
    public void Dispose() { _circle.Dispose(); _glow.Dispose(); }
}
