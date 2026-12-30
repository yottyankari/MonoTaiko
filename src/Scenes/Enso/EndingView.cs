using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 曲の終わりの演出 (クリア成功 → フルコンボ・ドンダフルコンボ)。画像は 04.ensogame/end。
/// 場所・大きさ・濃さは、ドンダフルコンボとフルコンボの参考の連番 (60fps) に、素材を 1 コマずつ当てはめて測ったもの。コマの番号 f も、その連番のもの。
/// クリアだけは、動画を 1 コマずつ見て測った。2 人プレイの下の段・フルコンボの f = 120 から先は、参考がないので仮。クリア失敗は、別の動画から測った (レーンの分、12px 上げてある)。
/// </summary>
public sealed class EndingView : IDisposable
{
    public enum Kind { None, Fail, Clear, FullCombo, Donderful }

    private const double AfterLast = 1.5;                            // 最後の音符から、始まるまで
    private const int From = -1, End = 422;                          // 始まりのコマと、画面を暗くしはじめるコマ (クリアだけの動画から。ほかは仮で同じ)
    private const float Mirror = 2412;                               // 左の x + 右の x
    private const int ClearHold = 61;                                // クリアだけのときは、バチを上げたこの形で止まる

    private readonly Texture2D? _chara, _charaWhite, _clear, _letters, _clearWhite, _bg, _fan, _star; private readonly Texture2D?[] _text = new Texture2D?[2], _white = new Texture2D?[2], _glow = new Texture2D?[2], _haze = new Texture2D?[2], _confetti = new Texture2D?[50];
    private readonly Texture2D?[] _fail = new Texture2D?[5]; private readonly Texture2D? _burst;
    private readonly GraphicsDevice _gd;

    public EndingView(GraphicsDevice gd)
    {
        _gd = gd;
        _chara = T("chara.png"); _charaWhite = White(_chara); _clear = T("clear.png"); _clearWhite = White(_clear); _letters = T("Clear_Text.png");
        _bg = T("dfc_bg.png"); _fan = T("fan.png"); _star = T("gream.png");
        string[] n = { "fc", "dfc" };
        for (int i = 0; i < 2; i++) { _text[i] = T(n[i] + ".png"); _white[i] = T(n[i] + "_light.png"); _glow[i] = T(n[i] + "_bglight.png"); _haze[i] = Haze(_white[i]); }
        for (int i = 0; i < _fail.Length; i++) _fail[i] = T($"fail_{i}.png");
        _burst = T("stumble.png");
        for (int i = 0; i < _confetti.Length; i++) _confetti[i] = T($"Confetti/{i}.png");
    }

    private Texture2D? T(string rel) { var p = Path.Combine(Env.Default, "graphics", "04.ensogame", "end", rel); return Skin.Exists(p) ? Gfx.LoadTexture(_gd, p) : null; }
    // 同じ形の、真っ白な絵
    private Texture2D? White(Texture2D? src)
    {
        if (src == null) return null;
        var px = new Color[src.Width * src.Height]; src.GetData(px);
        for (int i = 0; i < px.Length; i++) { byte a = px[i].A; px[i] = new Color(a, a, a, a); }
        var t = new Texture2D(_gd, src.Width, src.Height); t.SetData(px); return t;
    }

    // 文字の左右ににじむ、白いもや (扇の「祝」が、白っぽくなる)。素材がないので、白い文字を横にぼかして作る
    private const int HazeRadius = 44;
    private Texture2D? Haze(Texture2D? src)
    {
        if (src == null) return null;
        int w = src.Width, h = src.Height; var px = new Color[w * h]; src.GetData(px); var a = new float[w * h]; var b = new float[w * h];
        for (int i = 0; i < px.Length; i++) a[i] = px[i].A;
        for (int pass = 0; pass < 3; pass++, (a, b) = (b, a))
            for (int y = 0; y < h; y++)
            {
                float sum = 0; for (int x = 0; x < HazeRadius; x++) sum += a[y * w + x];
                for (int x = 0; x < w; x++) { if (x + HazeRadius < w) sum += a[y * w + x + HazeRadius]; if (x > HazeRadius) sum -= a[y * w + x - HazeRadius - 1]; b[y * w + x] = sum / (2 * HazeRadius + 1); }
            }
        for (int i = 0; i < px.Length; i++) { byte v = (byte)Math.Clamp(a[i], 0, 255); px[i] = new Color(v, v, v, v); }
        var t = new Texture2D(_gd, w, h); t.SetData(px); return t;
    }

    /// <summary>始まる時刻 (譜面の秒)。</summary>
    public static double StartOf(double lastNote) => lastNote + AfterLast;
    /// <summary>フルコンボ・ドンダフルコンボの声が始まる秒 (仮: 文字の形が、白く出そろうところ)。</summary>
    public const double VoiceAt = (78 - From) / 60.0;
    /// <summary>始まってから、画面を暗くしはじめるまでの秒。</summary>
    public const double Length = (End - From) / 60.0;

    // ---- バチのふたり ----
    private enum Pose { Fold, Point, Raise, Up, Swing, Hammer, Haori }
    // chara.png (200x250 のコマ) の、左の人の場所。右の人は、その 1 つ右
    private static readonly Point[] PoseCell = { new(0, 0), new(0, 1), new(0, 2), new(2, 0), new(2, 1), new(2, 2), new(4, 2) };
    private const int CharaW = 200, CharaH = 250; private const float Feet = 233;        // Feet: 縮むときに動かないところ (コマの上から)
    private static readonly float[] InAlpha = { 0, 0.1f, 0.18f, 0.26f, 0.32f, 0.39f, 0.47f, 0.54f, 0.61f, 0.7f, 0.74f, 0.79f, 0.82f };      // f = -1 から
    private static readonly float[] WalkX = { 1075, 1051, 1028, 1006, 985, 965, 946, 927, 910, 893, 878, 863, 849, 836, 824, 813, 802, 793, 784, 777, 770, 764, 759, 755, 752, 750, 748 };       // f = 12 から
    private static readonly float[] StopW = { 0.98f, 0.96f, 0.96f, 0.96f, 0.96f, 0.98f };                                                      // f = 40 から
    private static readonly float[] CrouchH = { 1, 0.98f, 0.96f, 0.94f, 0.92f, 0.905f, 0.9f, 0.89f, 0.88f, 0.88f, 0.88f, 0.88f, 0.88f, 0.88f, 0.885f, 0.9f, 0.94f, 1 };        // f = 61 から
    private static readonly float[] JumpX = { 772, 770, 766, 760, 754, 746, 738, 729, 719, 709, 699, 688, 678, 667, 658, 648, 639, 630, 622, 615, 609, 602 };        // f = 79 から
    private static readonly float[] JumpY = { 254, 234, 214, 196, 178, 162, 147, 134, 122, 111, 101, 93, 86, 80, 75, 71, 68, 66, 65, 64, 63, 63 };
    private static readonly float[] DropX = { 594, 587, 580, 573, 566, 558, 550, 541, 533, 525, 517, 510, 503, 496, 491, 486, 482, 479, 477 };                       // f = 101 から
    private static readonly float[] DropY = { 63, 64, 67, 70, 74, 79, 85, 93, 101, 111, 123, 135, 149, 164, 180, 198, 216, 235, 256 };
    private static readonly float[] ShowAlpha = { 0, 0.02f, 0.1f, 0.2f, 0.31f, 0.4f, 0.58f, 0.74f, 0.9f };                                                            // f = 101 から。白い影から、色が出る
    private static readonly float[] LandH = { 1, 0.935f, 0.9f, 0.895f, 0.9f, 0.94f, 1, 1.015f, 1.02f, 1.015f };                                                       // f = 120 から
    private static readonly float[] HopDown = { 1, 0.975f, 0.94f, 0.92f, 0.91f, 0.9f, 0.895f, 0.895f, 0.895f, 0.895f, 0.895f, 0.895f, 0.895f, 0.9f, 0.915f, 0.955f }; // f = 232 から
    private static readonly float[] HopY = { 0, 5, 9, 14, 18, 21, 24, 27, 30, 32, 34, 36, 37, 38, 38, 38, 38, 38, 37, 36, 34, 32, 30, 27, 24, 21, 18, 14, 9, 5, 0 };    // f = 248 から
    private static readonly float[] HopLand = { 0.975f, 0.94f, 0.915f, 0.895f, 0.915f, 0.94f, 0.975f };                                                               // f = 279 から

    private static float At(float[] t, int i) => t[Math.Clamp(i, 0, t.Length - 1)];
    private static bool In(float[] t, int f, int from) => f >= from && f < from + t.Length;

    private void DrawChara(SpriteBatch sb, int f, float dy, bool haori = true)
    {
        if (_chara == null || _charaWhite == null) return;
        Pose p; float x, y = 276, w = 1, h = 1, alpha = 1, white = 0;
        if (f < 12) { p = Pose.Fold; x = 1065; alpha = At(InAlpha, f - From); }
        else if (f < 47) { p = Pose.Point; x = At(WalkX, f - 12); if (In(StopW, f, 40)) w = At(StopW, f - 40); }
        else if (f < 51) { p = Pose.Fold; x = 717; }
        else if (f < 54) { p = Pose.Raise; x = 733; y = 234; }
        else if (f < 57) { p = Pose.Up; x = 733; y = 235; }
        else if (f < 61) { p = Pose.Swing; x = 754; }
        else if (f < 79) { p = Pose.Hammer; x = 775; h = At(CrouchH, f - 61); }
        else if (f < 101) { p = Pose.Hammer; x = At(JumpX, f - 79); y = At(JumpY, f - 79); if (!haori) { } else if (f == 99) { alpha = 0.4f; white = 0.6f; } else if (f == 100) { alpha = 0; white = 1; } }
        else
        {
            p = haori ? Pose.Haori : Pose.Hammer; x = 478; y = 277;       // フルコンボは、着がえない
            if (f < 120) { x = At(DropX, f - 101); y = At(DropY, f - 101); if (haori && f < 110) { alpha = At(ShowAlpha, f - 101); white = 1 - alpha; } }
            else if (In(LandH, f, 120)) h = At(LandH, f - 120);
            else if (In(HopDown, f, 232)) h = At(HopDown, f - 232);
            else if (In(HopY, f, 248)) y -= At(HopY, f - 248);
            else if (In(HopLand, f, 279)) h = At(HopLand, f - 279);
        }
        if (!haori && f >= 101) x -= 2;
        var c = PoseCell[(int)p]; y += dy + Feet;
        for (int side = 0; side < 2; side++)
        {
            var src = new Rectangle((c.X + side) * CharaW, c.Y * CharaH, CharaW, CharaH);
            var at = new Vector2(side == 0 ? x : Mirror - x - CharaW, y); var origin = new Vector2(0, Feet); var scale = new Vector2(w, h);
            if (side == 1) at.X += CharaW * (1 - w);
            if (white > 0) sb.Draw(_charaWhite, at, src, Color.White * white, 0, origin, scale, SpriteEffects.None, 0);
            if (alpha > 0) sb.Draw(_chara, at, src, Color.White * alpha, 0, origin, scale, SpriteEffects.None, 0);
        }
    }

    // ---- クリア失敗 ----
    private const int TripFrom = 22, LieFrom = 51, FailTextFrom = 27, FailTextFade = 10, DroopFrom = 142;       // つまずく・倒れる・文字が出る・文字の右が下がる
    // つまずいて、傾きながらすべる (2 コマごと。左の人のコマの真ん中)
    private static readonly float[] TripX = { 972, 959, 940, 924, 912, 902, 892, 883, 876, 870.5f, 869, 869, 869, 869, 869 };
    private static readonly float[] TripY = { 373, 366, 360.5f, 358.5f, 356.5f, 354, 352.5f, 351.5f, 350.5f, 349.5f, 349, 349, 352, 362.5f, 372 };
    private static readonly float[] TripTilt = { 3, 9, 13.5f, 16.5f, 19.5f, 22.5f, 25, 27, 29, 30, 30, 30, 30, 30, 30 };
    private static readonly float[] LieY = { 261, 262, 261, 257, 256 }; private const float LieX = 777;
    private static readonly Vector2 FailAt = new(957, 323), DroopAt = new(945, 299);
    private static readonly Vector2 BurstAt = new(1024, 489); private const int BurstFrom = 21;       // つまずいた足もとの、黄色い星 (stumble.png)
    private static readonly float[] BurstScale = { 0.7f, 0.85f, 1, 1.1f, 1.2f, 1.25f, 1.3f, 1.35f }, BurstAlpha = { 0.6f, 0.85f, 1, 0.9f, 0.75f, 0.5f, 0.25f, 0.1f };

    private static float Step2(float[] t, int i) => i % 2 == 0 ? At(t, i / 2) : (At(t, i / 2) + At(t, i / 2 + 1)) / 2;       // 2 コマごとの表

    // ---- 段位道場: 「クリア成功」のかわりに、合格 (金・赤)・不合格。文字は、いちどに出る (六段の録画から)。不合格の出かたは仮 ----
    private Texture2D? _dan, _danWhite; private int _danRow; private const int DanFrom = 28, DanFade = 10;
    /// <param name="rank">0 不合格 / 1 赤合格 / 2 金合格。</param>
    public void UseDan(Texture2D? text, int rank) { _dan = text; _danWhite?.Dispose(); _danWhite = White(text); _danRow = 2 - rank; }
    private void Word(SpriteBatch sb, bool white, float dy, float alpha)
    {
        var t = white ? _dan != null ? _danWhite : _clearWhite : _dan ?? _clear; if (t == null) return;
        sb.Draw(t, ClearAt + new Vector2(0, dy), _dan != null ? new Rectangle(0, _danRow * (t.Height / 3), t.Width, t.Height / 3) : null, Color.White * alpha);
    }

    private void DrawFail(SpriteBatch sb, int f, float dy)
    {
        if (_dan != null) { if (f > DanFrom) Word(sb, false, dy, Math.Min(1, (f - DanFrom) / (float)DanFade)); }
        else if (f > FailTextFrom)
        {
            int k = Math.Clamp(f - DroopFrom + 1, 0, 4);
            if (_fail[k] is { } t) sb.Draw(t, (k == 0 ? FailAt : DroopAt) + new Vector2(0, dy), Color.White * Math.Min(1, (f - FailTextFrom) / (float)FailTextFade));
        }
        if (f < TripFrom) DrawChara(sb, f, dy);
        else if (_chara != null)
            for (int side = 0; side < 2; side++)
            {
                if (f >= LieFrom)
                {
                    sb.Draw(_chara, new Vector2(side == 0 ? LieX : Mirror - LieX - CharaW, Step2(LieY, f - LieFrom) + dy), new Rectangle((4 + side) * CharaW, CharaH, CharaW, CharaH), Color.White);
                    continue;
                }
                float x = Step2(TripX, f - TripFrom), y = Step2(TripY, f - TripFrom), tilt = MathHelper.ToRadians(Step2(TripTilt, f - TripFrom));
                sb.Draw(_chara, new Vector2(side == 0 ? x : Mirror - x, y + dy), new Rectangle((4 + side) * CharaW, 0, CharaW, CharaH), Color.White, side == 0 ? -tilt : tilt, new Vector2(CharaW, CharaH) / 2, 1, SpriteEffects.None, 0);
            }
        int g = f - BurstFrom;
        if (_burst != null && g >= 0 && g < BurstScale.Length)
            for (int side = 0; side < 2; side++)
                sb.Draw(_burst, new Vector2(side == 0 ? BurstAt.X : Mirror - BurstAt.X, BurstAt.Y + dy), null, Color.White * BurstAlpha[g], 0, new Vector2(_burst.Width, _burst.Height) / 2, BurstScale[g], side == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0);
    }

    // ---- クリア成功 ----
    private const int LetterW = 120, LetterH = 130, LetterFrom = 22, LetterStep = 3, LetterFrames = 20, LetterFade = 7; private const float LetterStretch = 0.39f;       // 1 文字ずつ、縦に伸びて戻る
    private static readonly Vector2[] LetterAt = { new(954, 316), new(1042, 318), new(1130, 318), new(1231, 320), new(1338, 319) };
    private static readonly Vector2 ClearAt = new(811, 309);
    private static readonly float[] ClearFlash = { 0.06f, 0.2f, 0.3f, 0.38f, 0.45f, 0.6f, 0.73f, 0.87f, 1 };        // f = 64 から、白くなる

    private void DrawClear(SpriteBatch sb, int f, float dy, bool fadeOut = false)
    {
        if (_dan != null && f < 64) { if (f > DanFrom) Word(sb, false, dy, Math.Min(1, (f - DanFrom) / (float)DanFade)); return; }
        if (f >= LetterFrom + 4 * LetterStep + LetterFrames)
        {
            if (f >= 78)                     // 白い光の後ろで、入れかわる。フルコンボは文字が小さくて見えるので、白い影が消えていく
            {
                if (fadeOut && f < 78 + ClearOut) Word(sb, true, dy, 1 - (f - 78) / (float)ClearOut);
                return;
            }
            Word(sb, false, dy, 1);
            if (f >= 64) Word(sb, true, dy, At(ClearFlash, f - 64));
            return;
        }
        if (_letters == null) return;
        for (int i = 0; i < LetterAt.Length; i++)
        {
            int g = f - LetterFrom - i * LetterStep; if (g <= 0) continue;
            float s = g < LetterFrames ? 1 + LetterStretch * MathF.Sin(MathF.PI * g / LetterFrames) : 1;
            sb.Draw(_letters, LetterAt[i] + new Vector2(0, dy + LetterH), new Rectangle(i * LetterW, 0, LetterW, LetterH), Color.White * Math.Min(1, g / (float)LetterFade), 0, new Vector2(0, LetterH), new Vector2(1, s), SpriteEffects.None, 0);
        }
    }

    // ---- フルコンボ・ドンダフルコンボ ----
    private const int LaneX = 499, BgY = 12, BgFrom = 68, BgFrames = 14, GlowFrames = 7;
    private static readonly Vector2 FanAt = new(557, 295); private const int FanW = 350, FanH = 220, FanFrom = 73;
    private static readonly float[] FanAlpha = { 0.15f, 0.55f, 0.8f, 1 }; private static readonly int[] FanRow = { 0, 0, 0, 0, 0, 0, 1, 1, 2, 3, 4 };      // f = 73 から
    private static readonly Vector2 TextCenter = new(1202, 385); private const float TextBase = 59;        // TextBase: 伸び縮みで動かないところ (真ん中から下へ)
    private static readonly float[] WhiteIn = { 0.3f, 0.75f, 0.9f, 1 };                                    // f = 75 から
    private static readonly float[] WhiteOut = { 1, 0.95f, 0.68f, 0.42f, 0.32f, 0.23f, 0.18f, 0.09f, 0.05f, 0 };     // f = 101 から
    private static readonly float[] TextH = { 1.12f, 1.1f, 1.078f, 1.054f, 1.036f, 1.018f, 1, 0.94f, 0.88f, 0.856f, 0.88f, 0.94f, 1 };       // f = 98 から
    private static readonly Vector2 ConfettiAt = new(602, 225); private const int ConfettiZero = 92, ConfettiFrom = 128;       // 2 コマに 1 枚

    // フルコンボの光。文字の後ろの光は足し算で、白い光の上にも、もう 1 回足す
    private static readonly float[] FcWhite = { 0, 0.19f, 0.37f, 0.5f, 0.62f, 0.74f, 0.83f, 0.9f, 0.94f, 0.97f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0.95f, 0.91f, 0.86f, 0.83f, 0.79f, 0.68f, 0.55f, 0.46f, 0.3f, 0.17f, 0.02f, 0 };      // f = 72 から
    private static readonly float[] FcOverIn = { 0, 0.13f, 0.27f, 0.46f, 0.55f }, FcOverOut = { 0.55f, 0.7f, 0.85f, 1, 1, 1, 0.95f, 0.8f, 0.62f, 0.52f, 0.48f, 0.43f, 0.33f, 0.24f, 0.15f, 0.08f, 0 };       // f = 72 から / 93 から
    private const int FcTextFrom = 92, FcGlowFrames = 8, ClearOut = 8;

    // キラキラ (真ん中と、出るコマ)。11 コマで大きくなり、9 コマで消える
    private const int StarGrow = 11, StarFade = 9, StarCycle = 100; private const float StarSize = 0.85f;
    private static readonly (int F, float X, float Y)[] StarBack = { (67, 1252, 451), (67, 1165, 315), (70, 1096, 451), (71, 1322, 315), (73, 1388, 451), (76, 961, 451), (80, 1523, 453), (82, 891, 316), (91, 852, 350), (91, 1560, 350), (109, 889, 386), (117, 1291, 452), (131, 1040, 452), (150, 1408, 317) };
    private static readonly (int F, float X, float Y)[] StarPair = { (81, 749, 374), (84, 697, 397), (85, 634, 354), (85, 814, 449), (95, 668, 433) };
    private static readonly (int F, float X, float Y)[] StarLoop = { (120, 801, 376), (137, 697, 399), (153, 787, 325), (170, 815, 447), (187, 854, 349), (203, 666, 437) };       // 左右対称で、100 コマごとにくり返す

    private const int StarClearCycle = 93;          // クリアだけのとき。くり返す
    private static readonly (int F, float X, float Y)[] StarClear = { (109, 1202, 310), (115, 1384, 311), (118, 1025, 312), (124, 1088, 451), (130, 1438, 428), (133, 965, 423), (139, 1307, 451) };

    private void Star(SpriteBatch sb, int g, float x, float y)
    {
        if (_star == null || g < 0 || g >= StarGrow + StarFade) return;
        float a = g < StarGrow ? 1 : 1 - (g - StarGrow + 1) / (float)StarFade, s = StarSize * Math.Min(1, (g + 1) / (float)StarGrow);
        sb.Draw(_star, new Vector2(x, y), null, Color.White * a, 0, new Vector2(_star.Width, _star.Height) / 2, s, SpriteEffects.None, 0);
    }
    private void Pair(SpriteBatch sb, int g, float x, float y) { Star(sb, g, x, y); Star(sb, g, Mirror - x, y); }

    /// <param name="top">レーンの上端 (1 人なら 276)。</param>
    /// <param name="sec">始まってからの秒。</param>
    public void Draw(SpriteBatch sb, Kind kind, float top, double sec)
    {
        if (kind == Kind.None || sec < 0) return;
        int f = From + (int)Math.Floor(sec * 60 + 1e-6); float dy = top - 276;
        if (kind == Kind.Fail) { DrawFail(sb, f, dy); return; }
        if (kind == Kind.Clear)
        {
            DrawClear(sb, Math.Min(f, 63), dy);
            float w = Math.Min((f - 63) / 11f, (86 - f) / 11f);         // 白く光って (f = 74, 75 で真っ白)、戻る
            if (w > 0) Word(sb, true, dy, Math.Min(1, w));
            DrawChara(sb, Math.Min(f, ClearHold), dy);
            foreach (var (at, x, y) in StarClear) if (f >= at) Star(sb, (f - at) % StarClearCycle, x, y + dy);
            return;
        }

        int k = kind == Kind.Donderful ? 1 : 0; var shift = new Vector2(0, dy);
        if (k == 1 && _bg != null && f > BgFrom) sb.Draw(_bg, new Vector2(LaneX, top + BgY), Color.White * Math.Min(1, (f - BgFrom) / (float)BgFrames));       // 背景は、ドンダフルコンボだけ
        float textH = f < 98 ? 1.13f : At(TextH, f - 98);
        if (k == 1) foreach (var (at, x, y) in StarBack) Star(sb, f - at, x, y + dy);
        if (k == 1 && f < 101) DrawChara(sb, f, dy);              // 跳ぶ前と跳んでいる間は、白い光の後ろ
        if (k == 1 && f > BgFrom && f < 104) Text(_glow[k], Math.Min(1, (f - BgFrom) / (float)GlowFrames), textH);        // バチの前・扇の後ろの光
        if (k == 0 && f > BgFrom) Text(_glow[0], Math.Min(1, (f - BgFrom) / (float)FcGlowFrames), textH, true);
        DrawClear(sb, f, dy, k == 0);
        if (f >= ConfettiFrom && _confetti[(f - ConfettiZero) / 2 % _confetti.Length] is { } conf)
        {
            sb.Draw(conf, ConfettiAt + shift, Color.White);
            sb.Draw(conf, new Vector2(Mirror - ConfettiAt.X - conf.Width, ConfettiAt.Y) + shift, null, Color.White, 0, Vector2.Zero, 1, SpriteEffects.FlipHorizontally, 0);
        }
        if (k == 0)            // フルコンボは、文字・光 → バチのふたり → 扇 の順
        {
            if (f >= FcTextFrom) Text(_text[0], 1, textH);
            if (f >= 72) { Text(_white[0], At(FcWhite, f - 72), textH); Text(_glow[0], f < 93 ? At(FcOverIn, f - 72) : At(FcOverOut, f - 93), textH, true); }
            foreach (var (at, x, y) in StarBack) Star(sb, f - at, x, y + dy);
            if (f < 101) DrawChara(sb, f, dy, false);
        }
        if (f >= FanFrom && _fan != null)
        {
            int row = FanRow[Math.Min(f - FanFrom, FanRow.Length - 1)]; var c = Color.White * At(FanAlpha, f - FanFrom);
            sb.Draw(_fan, FanAt + shift, new Rectangle(0, row * FanH, FanW, FanH), c);
            sb.Draw(_fan, new Vector2(Mirror - FanAt.X - FanW - 2, FanAt.Y) + shift, new Rectangle(FanW, row * FanH, FanW, FanH), c);
        }
        if (k == 1 && f > 95) Text(_haze[k], Math.Min(1, (f - 95) / 15f), 1);
        if (k == 1 && f >= 98) { Text(_glow[k], Math.Min(1, (f - 97) / 5f), textH); Text(_text[k], 1, textH); }
        if (k == 1 && f >= 75)
        {
            float a = f < 101 ? At(WhiteIn, f - 75) : At(WhiteOut, f - 101);
            Text(_glow[k], a, textH, true); Text(_glow[k], a, textH, true); Text(_white[k], a, textH);       // 光は、足し算で 2 回重ねると、参考と同じくらい白くとぶ
        }
        foreach (var (at, x, y) in StarPair) Pair(sb, f - at, x, y + dy);
        foreach (var (at, x, y) in StarLoop) if (f >= at) Pair(sb, (f - at) % StarCycle, x, y + dy);
        if (f >= 101) DrawChara(sb, f, dy, k == 1);

        void Text(Texture2D? t, float alpha, float h, bool add = false)
        {
            if (t != null && alpha > 0) sb.Draw(t, TextCenter + shift + new Vector2(k == 0 ? 1 : 0, TextBase), null, add ? new Color(alpha, alpha, alpha, 0f) : Color.White * alpha, 0, new Vector2(t.Width / 2f, t.Height / 2f + TextBase), new Vector2(1, h), SpriteEffects.None, 0);
        }
    }

    public void Dispose()
    {
        foreach (var t in new[] { _chara, _charaWhite, _clear, _clearWhite, _letters, _bg, _fan, _star }) t?.Dispose();
        _burst?.Dispose();
        foreach (var a in new[] { _fail, _text, _white, _glow, _haze, _confetti }) foreach (var t in a) t?.Dispose();
    }
}
