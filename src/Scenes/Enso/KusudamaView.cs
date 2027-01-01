using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// くすだま。判定枠に来ると、上から玉が、左からどんちゃんが出てくる。叩くとふくらんで光り、割れると開いて、どんちゃんは左へ飛んでいく。
/// 2 人プレイでは、玉は 1 つで、2 人で割る (残りの打数は 2 人で 1 つ。2P のどんちゃんは、左右を反対にする)。
/// 場所・大きさ・時間は、参考の連番を 1 コマずつ測ったもの。f は、判定枠に来たときからのコマ (60fps)、k は、割れてからのコマ。
/// </summary>
public sealed class KusudamaView : IDisposable
{
    // 玉: 絵の (1020, 950) を、画面の (960, 353) に置いて、そこを中心にふくらむ
    private static readonly Vector2 Pivot = new(1020, 950), Home = new(960, 353);
    private static readonly float[] Fall = { -700, -600, -505, -415, -332, -256, -188, -126, -72, -25, 15, 47, 73, 91, 101, 105, 98, 79, 46, 0 };
    private const int Landed = 20;                           // 玉が止まって、数字が出るコマ
    private const float OpenScale = 1.06f, Swell = 0.01f;    // 開いた玉の大きさ / 1 コマにふくらむ大きさ
    private static readonly float[] StageScale = { 1, 1.05f, 1.08f, 1.12f }, StageGlow = { 0, 8, 24, 60 }, StageEdge = { 0, 0.09f, 0.16f, 0.25f }, StageLine = { 0, 0.12f, 0.18f, 0.24f };
    private const int OpenStep = 6;                          // 開いた絵は、6 コマごとに次へ
    private const int GoneFrom = 56, GoneLen = 9, Back = 66;       // 割れてから、消えはじめるまで / 消える長さ / どんちゃんが、ふだんの場所にもどるまで (Back は仮)
    private const int LineStep = 3; private const float FallLine = 0.25f, OpenLine = 0.25f;       // 集中線: 3 枚を、3 コマずつ
    private const float Dark = 0.29f;                        // 玉が落ちてくる間の、まわりの暗さ
    // 数字 (240x312 が横に 10) と「連打!!」
    private const float DigitW = 240, DigitH = 312, DigitFoot = 288, NumberY = 507, TextY = 70, NumberMax = 640;       // NumberMax (仮): 3 桁のときは、玉に収める
    private static readonly float[] TextRise = { 160, 144, 77, 25, -12, -35, -42, -37, -23, 0 }, TextAlpha = { 0, 0.35f, 0.6f, 0.85f, 0.95f, 1, 1, 1, 1, 1 };
    private const double BumpLen = 7.7; private const float BumpHeight = 0.2f;
    // どんちゃん (720x640 の左上)
    private const float DonScale = 0.91f, DonX = 337, DonY = 554;
    private static readonly Vector2[] DonIn = { new(-620, -60), new(-545, -45), new(-475, -32), new(-407, -20), new(-341, -7), new(-278, 3), new(-220, 17), new(-157, 34), new(-96, 55), new(-37, 80), new(20, 109), new(75, 142), new(128, 179), new(175, 220), new(220, 266), new(258, 315), new(292, 370), new(316, 427), new(332, 490), new(DonX, DonY) };
    private static readonly (int K, float X, float Y)[] DonOut =
    {
        (0, 338, 554), (1, 333, 534), (2, 324, 511), (3, 310, 492), (4, 297, 475), (5, 283, 465), (6, 268, 441), (19, 31, 262), (20, 11, 246), (21, -7, 229), (22, -28, 206), (23, -48, 192), (24, -67, 180),
        (25, -84, 167), (27, -127, 148), (29, -170, 125), (31, -212, 108), (33, -255, 89), (35, -298, 78), (37, -340, 68), (39, -383, 63), (41, -427, 62), (43, -477, 62), (46, -560, 66),
    };
    // 割れなかったとき: どんちゃんが failure を流す間に、玉が、だんだん速く、画面の下へ落ちていく (速さと時間は仮)。光は FailGone コマで消える
    private const float DropSpeed = 3.8f;        // 1 コマごとに、これだけ速くなる (px)。30 コマで、ひもの先まで画面の外に出る
    private const int FailGone = 10, FailDon = 24, FailDonOut = 8, FailBack = 40;

    private readonly Texture2D?[] _ball = new Texture2D?[5], _line = new Texture2D?[3]; private readonly Texture2D? _number, _text, _edge; private readonly Texture2D _glow;
    private readonly List<EnsoLane> _lanes;
    private Note? _note; private LongNotes.State? _state; private double _at, _popAt, _failAt; private float _scale = 1; private double _scaleAt;
    /// <summary>割れたときに鳴らす。</summary>
    public Action? Popped;

    public KusudamaView(GraphicsDevice gd, List<EnsoLane> lanes)
    {
        _lanes = lanes;
        Texture2D? T(string rel) { var p = Path.Combine(Env.Default, "graphics", "04.ensogame", "popup", "kusudama", rel); return Skin.Exists(p) ? Gfx.LoadTexture(gd, p) : null; }
        for (int i = 0; i < 5; i++) _ball[i] = T($"kusudama/{i}.png");
        for (int i = 0; i < 3; i++) _line[i] = T($"Overlay_{i}.png");
        _edge = T("Overlay_3.png"); _number = T("number.png"); _text = T("text.png"); _glow = MakeGlow(gd);
    }

    // 玉のまわりの光。中心から GlowR まで、だんだん弱くなる (強さは、連番の明るさの差から)
    private const int GlowPx = 256; private const float GlowR = 630;
    private static readonly float[] GlowRing = { 1, 1, 1, 0.97f, 0.93f, 0.83f, 0.66f, 0.46f, 0.24f, 0.08f, 0, 0 };       // 30, 90, 150 … px のところ
    private static Texture2D MakeGlow(GraphicsDevice gd)
    {
        var px = new Color[GlowPx * GlowPx];
        for (int y = 0; y < GlowPx; y++)
            for (int x = 0; x < GlowPx; x++)
            {
                float dx = x + 0.5f - GlowPx / 2f, dy = y + 0.5f - GlowPx / 2f, r = MathF.Sqrt(dx * dx + dy * dy) * GlowR / (GlowPx / 2f);
                float v = Table(GlowRing, (r - 30) / 60); px[y * GlowPx + x] = new Color(v, v, v, v);
            }
        var t = new Texture2D(gd, GlowPx, GlowPx); t.SetData(px); return t;
    }

    private static float Table(float[] a, double i) { i = Math.Clamp(i, 0, a.Length - 1); int n = (int)i; return n + 1 < a.Length ? a[n] + (a[n + 1] - a[n]) * (float)(i - n) : a[n]; }

    /// <param name="t">譜面の秒。</param>
    public void Update(double t, double now)
    {
        Note? next = null;
        foreach (var l in _lanes) if (l.KusudamaAt(t) is { } n && (next == null || n.Time > next.Time)) next = n;
        if (next != null && next != _note && Of(next) is { } st && st != _state) { _note = next; _state = st; _at = now - (t - next.Time); _popAt = _failAt = -1; _scale = 1; _scaleAt = now; }
        if (_state is { } s && _note is { } note)
        {
            if (s.Popped && _popAt < 0) { _popAt = now; if (_failAt < 0) Popped?.Invoke(); }
            if (!s.Popped && _failAt < 0 && t >= note.End) _failAt = now;
            for (; _scaleAt + 1 / 60.0 <= now; _scaleAt += 1 / 60.0) { float to = StageScale[Stage(now)]; _scale += Math.Clamp(to - _scale, -Swell, Swell); }
        }
        foreach (var l in _lanes) l.KusudamaAway = Away(l, now);
    }

    /// <summary>リプレイで、好きな所に飛んだとき: もう終わっているくすだまは、出さない。</summary>
    public void Jump(double t)
    {
        _note = null; _state = null; _popAt = _failAt = -1;
        foreach (var l in _lanes) if (l.KusudamaAt(t) is { } n && (l.Long.Of(n).Popped || t >= n.End)) _note = n;
    }

    private LongNotes.State? Of(Note n) { foreach (var l in _lanes) if (l.Chart.Notes.Contains(n)) return l.Long.Of(n); return null; }
    private bool Joins(EnsoLane l) => _state != null && l.HasKusudama(_state);
    private bool Away(EnsoLane l, double now) => Joins(l) && (_popAt >= 0 ? (now - _popAt) * 60 < Back : _failAt < 0 || (now - _failAt) * 60 < FailBack);
    /// <summary>どれだけ光っているか: 0 落ちてくる間 → 1 止まった → 2 残り 1/3 より少ない → 3 残り 1/6 より少ない (仮: 打数が少ないものでは、最後の 1 打)。</summary>
    private int Stage(double now)
    {
        if (_state is not { } s || (now - _at) * 60 + 1 < Landed) return 0;
        int left = s.Need - s.Hits; return left * 6 < s.Need || left <= 1 ? 3 : left * 3 < s.Need ? 2 : 1;
    }

    /// <summary>レーンと飛んでいく音符の前、曲名の後ろに描く。SpriteBatch は Begin していない状態で呼ぶ。</summary>
    public void Draw(SpriteBatch sb, double now)
    {
        if (_state is not { } s) return;
        double f = (now - _at) * 60 + 1, k = _popAt >= 0 ? (now - _popAt) * 60 : -1, q = _failAt >= 0 && _popAt < 0 ? (now - _failAt) * 60 : -1;
        if (k > Back || q > FailBack) return;
        int stage = Stage(now); float show = k >= 0 ? (float)Math.Clamp(1 - (k - GoneFrom) / GoneLen, 0, 1) : q >= 0 ? (float)Math.Clamp(1 - q / FailGone, 0, 1) : 1;

        Gfx.Begin(sb);
        Gfx.FillBlack(sb, Dark * Ramp(f));
        foreach (var l in _lanes) if (Joins(l)) DrawDon(sb, l, f, k, q, now);
        int no = k < 0 ? 0 : Math.Min(4, 1 + (int)(k / OpenStep));
        if (_ball[no] is { } ball) sb.Draw(ball, Home + new Vector2(0, Table(Fall, f) + (q > 0 ? DropSpeed / 2 * (float)(q * q) : 0)), null, Color.White * (q >= 0 ? 1 : show), 0, Pivot, k < 0 ? _scale : OpenScale, SpriteEffects.None, 0);
        sb.End();

        // 光は足し算: 玉のまわり (割れるまでは黄色、割れたら白く、ゆっくり強くなったり弱くなったりする)・画面の四すみ・集中線
        Gfx.Begin(sb, additive: true);
        float edge, line = StageLine[stage];
        if (k < 0) { float g = StageGlow[stage] * show; Glow(sb, Home, new Vector3(g, g, 0)); edge = StageEdge[stage]; }
        else
        {
            float w = 12 + 40 * (float)Math.Min(1, k / 9), wave = k < 21 ? 36 * (float)(k / 21) : 18 + 18 * MathF.Cos(MathF.Tau * (float)((k - 21) / 30));
            Glow(sb, new Vector2(960, 450), new Vector3(w * 0.8f, w * 0.8f, w) * show, 1.35f); Glow(sb, Home, new Vector3(22, 22, 0) * show); Glow(sb, new Vector2(960, 540), new Vector3(wave) * show);
            edge = 0.2f + 0.005f * wave; line = OpenLine;
        }
        if (f < Landed) line = Math.Max(line, FallLine * Ramp(f));
        Corners(sb, edge * show); Lines(sb, (int)Math.Max(0, (f - 1) / LineStep) % 3, line * show);
        sb.End();

        Gfx.Begin(sb); if (f >= Landed) DrawCount(sb, s, f, k, q, now); sb.End();
    }

    // 落ちてくる間の、暗さと集中線の強さ (0〜1)
    private static float Ramp(double f) => f < 4 ? (float)Math.Clamp(f / 4, 0, 1) : (float)Math.Clamp((19 - f) / 4, 0, 1);

    private void Glow(SpriteBatch sb, Vector2 c, Vector3 add, float wide = 1)
    {
        if (add.X + add.Y + add.Z > 0.5f) sb.Draw(_glow, c, null, new Color(add / 255), 0, new Vector2(GlowPx / 2f), GlowR * 2 / GlowPx * wide, SpriteEffects.None, 0);
    }
    private void Corners(SpriteBatch sb, float v)
    {
        if (_edge is not { } t || v <= 0) return;
        for (int i = 0; i < 4; i++) sb.Draw(t, new Vector2(i % 2 == 0 ? 0 : Gfx.W - t.Width, i < 2 ? 0 : Gfx.H - t.Height), null, Color.White * v, 0, Vector2.Zero, 1, (i % 2 == 0 ? 0 : SpriteEffects.FlipHorizontally) | (i < 2 ? 0 : SpriteEffects.FlipVertically), 0);
    }
    private void Lines(SpriteBatch sb, int no, float v)
    {
        if (_line[no] is not { } t || v <= 0) return;       // 左半分の絵。右は、左右を反対にする
        sb.Draw(t, Vector2.Zero, Color.White * v); sb.Draw(t, new Vector2(Gfx.W - t.Width, 0), null, Color.White * v, 0, Vector2.Zero, 1, SpriteEffects.FlipHorizontally, 0);
    }

    private void DrawCount(SpriteBatch sb, LongNotes.State s, double f, double k, double q, double now)
    {
        float a = (float)Table(TextAlpha, f - Landed) * (k >= 0 ? (float)Math.Clamp(1 - k / 4, 0, 1) : q >= 0 ? (float)Math.Clamp(1 - q / 4, 0, 1) : 1);
        if (_text is { } t && a > 0) sb.Draw(t, new Vector2(960 - t.Width / 2f, TextY + Table(TextRise, f - Landed) - Math.Max(0, (k < 0 ? _scale : StageScale[3]) - StageScale[1]) * 115), Color.White * a);
        if (_number is not { } num || k >= 0 || q >= 0) return;
        string n = Math.Max(0, s.Need - s.Hits).ToString(); double b = (now - LastHit) * 60 / BumpLen;
        float x = Math.Min(1, NumberMax / (DigitW * n.Length)), up = x * (b is >= 0 and < 1 ? 1 + BumpHeight * MathF.Sin(MathF.PI * (float)b) : 1);
        for (int i = 0; i < n.Length; i++)
            sb.Draw(num, new Vector2(960 + (i - (n.Length - 1) / 2f) * DigitW * x, NumberY), new Rectangle((int)((n[i] - '0') * DigitW), 0, (int)DigitW, (int)DigitH), Color.White, 0, new Vector2(DigitW / 2, DigitFoot), new Vector2(x, up), SpriteEffects.None, 0);
    }
    private double LastHit { get { double m = -99; foreach (var l in _lanes) m = Math.Max(m, l.KusudamaHit); return m; } }

    // 叩いている間だけ loop を流す (風船と同じ。叩かなくなると、ゆっくり止まる)。まだ 1 回も叩いていなければ、in で出てくる
    private void DrawDon(SpriteBatch sb, EnsoLane l, double f, double k, double q, double now)
    {
        string name = "Kusudama/loop"; int frame = 0; float alpha = 1; Vector2 at;
        if (k >= 0)
        {
            name = "Kusudama/success"; at = new Vector2(DonOut[^1].X, DonOut[^1].Y); if (k >= DonOut[^1].K) return;
            for (int i = 1; i < DonOut.Length; i++) if (k < DonOut[i].K) { var (k0, x0, y0) = DonOut[i - 1]; var (k1, x1, y1) = DonOut[i]; at = Vector2.Lerp(new(x0, y0), new(x1, y1), (float)((k - k0) / (k1 - k0))); break; }
        }
        else
        {
            int n = Math.Clamp((int)f, 0, DonIn.Length - 1); at = n + 1 < DonIn.Length && f >= 0 ? Vector2.Lerp(DonIn[n], DonIn[n + 1], (float)(f - n)) : DonIn[n];
            if (q >= 0) { name = "Kusudama/failure"; frame = (int)q; alpha = (float)Math.Clamp(1 - (q - FailDon) / FailDonOut, 0, 1); }
            else if (l.KusudamaHit < _at - 0.05) { if (f < Landed) { name = "Kusudama/in"; frame = (int)f - 1; } }
            else frame = l.KusudamaFrame;
        }
        if (alpha <= 0) return;
        bool right = l.Side == 1 && _lanes.Count > 1; if (right) at.X = Gfx.W - at.X - CharaAnim.FrameW * DonScale;
        l.DrawKusudamaChara(sb, name, frame, at, DonScale, alpha, right);
    }

    public void Dispose() { foreach (var t in _ball) t?.Dispose(); foreach (var t in _line) t?.Dispose(); _number?.Dispose(); _text?.Dispose(); _edge?.Dispose(); _glow.Dispose(); }
}
