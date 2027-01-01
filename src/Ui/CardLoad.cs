using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// カードの、読み込みの演出 (Entry)。
/// 背景を 50% グレーにして、「通信中」の箱が、細い形から 0.1 秒で元の大きさになり (フェードで出る。文字は、フェードの 1/4 のころから出る)、
/// 箱の中の 5 つの顔が、左から順に、回る。0.25〜0.75 秒のランダムな時間のあと、箱・文字・顔が、フェードで消える。
/// 6 フレーム待って、「通信に成功しました」の箱が、同じように細い形から出て、キャラが、アニメーションする。
/// </summary>
public sealed class CardLoad : IDisposable
{
    // ---- 時間 (秒) ----
    internal const double ScaleSec = 0.1;                // 細い形 → 元の大きさ
    private const float ThinY = 0.16f;                   // 細いときの、縦の大きさ (元の 0.16 倍)
    private const double BoxFadeSec = 0.25;              // 箱が、フェードで出る時間
    private const double TextFadeSec = 0.15;             // 文字が、フェードで出る時間
    private const double OutFadeSec = 0.1;               // 箱・文字・顔が、フェードで消える時間
    private const double HoldMin = 0.25, HoldMax = 0.75; // 顔が回りはじめてから、消えはじめるまで (ランダム)
    private const double GapSec = 6 / 60.0;              // 消えてから、次の箱が出るまで (6 フレーム)
    private const double FaceFrameSec = 1 / 30.0;        // 顔の 1 コマの長さ。8 コマで 1 つの顔が 1 回転
    private const int Fps = 60;
    private const double SuccessHoldSec = 2.0;         // 成功が出てから、消えはじめるまで
    private const double CharaOutSec = 2 / 60.0;        // キャラが、フェードで消える (2 フレーム)
    private const double PanelOutSec = 0.1;              // 文字と箱が、フェードで消える
    private const double AfterOutSec = 0.25;             // 箱が消えてから、背景が晴れはじめるまで
    private const double DimClearSec = 0.25;             // 背景が、50% グレーから晴れる
    private const double To20Sec = 15 / 60.0;            // 晴れてから、タイマーが 20 になるまで
    private const double GrayOffSec = 28 / 60.0;         // 20 になってから、グレーが解けるまで
    private const int CountFrom = 20, RedAt = 9;        // 数えはじめる秒と、赤くなる秒
    private const double DecidedEndSec = 0.45;           // 左右 / つかわない を決めてから、光が終わって、画面がパッと消えるまで

    // ---- 場所 ----
    private static readonly Vector2 BoxCenter = new(962, 538);      // 箱の画像 (1456x496) の中心
    private const float TitleY = 427, Sub1Y = 590, Sub2Y = 642;      // 文字の中心の高さ (画面)
    private static readonly float[] FaceX = { 720, 840, 960, 1080, 1200 };
    private const float FaceY = 616;

    // 文字
    private const int TitleSize = 64, SubSize = 32;
    private const float TitleOutline = 6.5f, SubOutline = 3f;

    // 成功のキャラ (anim の 44 コマを、ピクセルから読みとった。画面の中の、体 (ピンクの部分) の外わく)
    private static readonly int[,] CharaBox =
    {
        {198,348,636,762},{200,348,632,762},{208,340,616,762},{210,340,580,726},{210,340,550,696},{210,340,524,670},
        {210,340,522,670},{210,340,506,650},{208,340,478,622},{210,340,472,614},{210,340,470,612},{210,340,474,616},
        {210,340,474,616},{210,340,484,628},{210,340,532,678},{210,340,570,716},{210,340,616,762},{202,346,626,762},
        {202,346,626,762},{198,350,636,762},{194,354,642,764},{196,354,644,764},{196,352,642,764},{198,350,638,762},
        {198,350,638,762},{202,348,630,762},{210,340,614,762},{210,340,580,726},{210,340,550,696},{210,340,524,670},
        {210,340,524,670},{210,340,504,650},{210,340,476,622},{210,340,468,614},{210,340,466,612},{210,340,470,616},
        {210,340,470,616},{212,340,482,628},{212,340,532,678},{212,338,570,716},{212,338,624,762},{258,344,636,738},
        {258,344,636,738},{286,320,672,728},
    };
    private static readonly float[] CharaAlpha = new float[44];     // 最後の 3 コマだけ、うすくなる
    private static readonly Vector2 CharaRestPos = new(170, 615);    // ジャンプが終わったあと、キャラが待つ場所 (chara.png をそのままの大きさで置く左上)
    private const int CharaMaskX = 28, CharaMaskY = 22, CharaMaskW = 148, CharaMaskH = 137;   // chara.png の中の、ピンクの部分

    private readonly Texture2D _loadBox, _successBox, _chara;
    private readonly Texture2D[] _faces = new Texture2D[8];
    private readonly RenderTarget2D _loadText, _successText;
    private readonly double _hold;
    private readonly SideSelect _side;
    private const double LightSec = 0.5;                 // 光が、広がって消える時間
    private double _t0 = -1;
    private readonly bool _saveMode;                 // 名前を決めたときの通信 (「どちらの太鼓で」は出さない)
    private OneShot? _loadSnd; private bool _sndTried;
    private OneShot? _successSnd; private bool _successPlayed;

    static CardLoad() { for (int i = 0; i < 44; i++) CharaAlpha[i] = i == 41 || i == 42 ? 0.75f : i == 43 ? 0.25f : 1f; }

    /// <summary>描画の途中で呼ばないこと (描画先を切り替えるため)。</summary>
    public CardLoad(GameContext ctx, string? saveLine = null, string? playerName = null, int chara = 0)
    {
        _saveMode = saveLine != null;
        var dir = Path.Combine(Env.Default, "graphics", "01.entry", "card", "card_load");
        _loadBox = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "loading", "box.png"));
        for (int i = 0; i < 8; i++) _faces[i] = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "loading", $"face_{i}.png"));
        _successBox = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "success", "box.png"));
        _chara = Gfx.LoadTexture(ctx.Gd, Path.Combine(dir, "success", "chara.png"));
        _loadText = RenderText(ctx, new[] { ("通信中", TitleY, true) });
        _successText = saveLine != null
            ? RenderText(ctx, new[] { ("通信に成功しました", TitleY, true), (saveLine, Sub1Y, false) })
            : RenderText(ctx, new[] { ("通信に成功しました", TitleY, true), ("タッチした後は", Sub1Y, false), ("お取り忘れにご注意ください", Sub2Y, false) });
        _side = new SideSelect(ctx, playerName, chara);
        _hold = HoldMin + new Random().NextDouble() * (HoldMax - HoldMin);
    }

    /// <summary>箱の上の段に出す、大きい文字の画像。</summary>
    internal static RenderTarget2D TitleText(GameContext ctx, string text) => RenderText(ctx, new[] { (text, TitleY, true) });
    internal static float BoxAlpha(double s) => Clamp01(s / BoxFadeSec);
    /// <summary>箱が、細い形から元の大きさになって、フェードで出る (s = 出はじめてからの秒、mul = 消えるときの濃さ)。</summary>
    internal static void DrawOpening(SpriteBatch sb, Texture2D? box, Texture2D text, double s, float mul)
        => DrawPanel(sb, box, text, Math.Max(0.01f, ThinY + (1 - ThinY) * EaseOut(s / ScaleSec)), BoxAlpha(s) * mul, Clamp01((s - BoxFadeSec / 4) / TextFadeSec) * mul);

    /// <summary>箱の画像と同じ大きさ (1456x496) の、文字の画像。箱と一緒に、拡大・縮小できる。</summary>
    private static RenderTarget2D RenderText(GameContext ctx, (string Text, float Y, bool Title)[] lines)
    {
        var gd = ctx.Gd; var sb = ctx.Sb;
        var rt = new RenderTarget2D(gd, 1456, 496);
        gd.SetRenderTarget(rt);
        gd.Clear(Color.Transparent);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        var o = new Vector2(1456 / 2f - BoxCenter.X, 496 / 2f - BoxCenter.Y);     // 画面の座標 → 箱の画像の中の座標
        foreach (var (text, y, title) in lines)
        {
            var role = title ? FontRole.Main : FontRole.Sub;
            var font = ctx.Fonts.Get(role, title ? TitleSize : SubSize);
            var size = TextDraw.MeasureSpaced(font, text, role);
            var pos = new Vector2(BoxCenter.X - size.X / 2f, y - size.Y / 2f) + o;
            if (title) TextDraw.OutlinedSpaced(sb, font, role, text, pos, Color.White, Color.Black, TitleOutline);   // 白い字に、黒い縁
            else TextDraw.OutlinedSpaced(sb, font, role, text, pos, Color.Black, Color.White, SubOutline);           // 説明は、参考画像のとおり、黒い字に白い縁
        }
        sb.End();
        gd.SetRenderTarget(null);
        return rt;
    }

    /// <summary>1〜9 キー (テンキーも) を、いま押したか。パスポートカードを、かざしたことにする。</summary>
    /// <summary>いま押した 1〜9 キー (テンキーも) の数字 (パスポートカードの番号)。押していなければ 0。</summary>
    public static int KeyNumber(GameContext ctx)
    {
        for (int i = 1; i <= 9; i++)
            if (ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.D0 + i) || ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.NumPad0 + i)) return i;
        return 0;
    }

    public void Start(double now) { if (_t0 < 0) _t0 = now; }
    public bool Started => _t0 >= 0;

    private static float EaseOut(double u) { u = Math.Clamp(u, 0, 1); return (float)(1 - (1 - u) * (1 - u) * (1 - u)); }
    private static float Clamp01(double v) => (float)Math.Clamp(v, 0, 1);

    private double SuccessAt => ScaleSec + _hold + OutFadeSec + GapSec;     // 成功の箱が出はじめる (開始から)
    private double TOut => ScaleSec + SuccessHoldSec;                      // 成功の箱が出はじめてから、消えはじめるまで
    private double TDim => TOut + PanelOutSec + AfterOutSec;                // 背景が晴れはじめる
    private double T20 => TDim + DimClearSec + To20Sec;                     // タイマーが 20 になる
    private double TGray => T20 + GrayOffSec;                               // グレーが解けて、数えはじめる
    private double TEnd => TGray + CountFrom;                               // 0 になって、おわり

    /// <summary>「どちらの太鼓で」の画面が、出ているあいだか (20 のタイマーのあいだ)。このあいだ、F/J などは、この画面のもの。</summary>
    public bool SidePanelActive(double now) { if (_saveMode) return false; double u = now - _t0 - SuccessAt; return _t0 >= 0 && u >= T20 && u < TEnd; }

    /// <summary>毎フレーム (Update)。</summary>
    public void Update(GameContext ctx, double now)
    {
        if (!_successPlayed && _t0 >= 0 && now >= _t0 + SuccessAt)      // 「通信に成功しました」が出たら、Success.ogg
        {
            _successPlayed = true;
            string sp = Path.Combine(Env.Default, "sounds", "entry", "Success.ogg");
            if (Skin.Exists(sp)) _successSnd = OneShot.PlayFile(sp, se: true);
        }
        if (_saveMode && _t0 >= 0)      // 通信中の演出のあいだ、Loading.ogg を鳴らす
        {
            if (!_sndTried && now - _t0 < SuccessAt)
            {
                _sndTried = true;
                string p = Path.Combine(Env.Default, "sounds", "entry", "Loading.ogg");
                if (!Skin.Exists(p)) p = Path.Combine(Env.Default, "sounds", "Loading.ogg");
                _loadSnd = Skin.Exists(p) ? OneShot.PlayFile(p, se: true) : null;
                if (_loadSnd == null) Console.WriteLine("[Audio] Loading.ogg が見つかりません (sounds/entry/Loading.ogg)");
            }
            if (_loadSnd != null && now - _t0 >= SuccessAt) { _loadSnd.Dispose(); _loadSnd = null; }
        }
        if (SidePanelActive(now)) { _side.Start(now); _side.Update(ctx, now); }
    }

    /// <summary>演出が、すべて終わったか (タイマーが 0 になって、60 に戻った)。</summary>
    /// <summary>名前を決めた通信: 成功の箱が消えた時刻 (このあと、どんちゃんが出る)。</summary>
    /// <summary>名前を決めた通信: 「通信に成功しました」の箱が出はじめる時刻。</summary>
    public double SuccessStartAt => _t0 + SuccessAt;
    public double EndAt => _t0 + SuccessAt + TDim + DimClearSec;     // 箱が消えて、背景が晴れきった時刻

    public bool Finished(double now) => _saveMode ? _t0 >= 0 && now >= EndAt : _t0 >= 0 && (now - _t0 >= SuccessAt + TEnd || (_side.Decided && now - _side.DecidedAt >= DecidedEndSec));

    /// <summary>決めた結果 (0 = ひだり、1 = つかわない、2 = みぎ)。まだ決めていなければ -1。</summary>
    public int Chosen => _side.Decided ? _side.Selected : -1;

    /// <summary>右上のタイマーの、いまの状態。</summary>
    public (int Value, bool Gray, bool Red, float Light) Timer(double now)
    {
        double u = now - _t0 - SuccessAt;
        if (_t0 < 0 || u < T20) return (60, true, false, -1);
        if (u < TGray) return (CountFrom, true, false, -1);
        int k = (int)(u - TGray);
        int v = CountFrom - k;
        if (v <= 0) return (60, true, false, -1);
        return (v, false, v <= RedAt, v <= RedAt ? (float)((u - TGray - k) / LightSec) : -1f);   // 光は、すばやく広がって消える
    }

    /// <summary>背景を 50% グレーにする (ほかの絵の上、下の文字の下)。成功の箱が消えたあとは、フェードで晴れる。</summary>
    public void DrawDim(GameContext ctx, double now)
    {
        if (_t0 < 0) return;
        double u = now - _t0 - SuccessAt;
        float a = 0.5f * (1 - Clamp01((u - TDim) / DimClearSec));
        if (a > 0.002f) ctx.Sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.Black * a);
    }

    /// <summary>sb は、Gfx.Begin 済みであること。</summary>
    public void Draw(GameContext ctx, double now)
    {
        if (_t0 < 0) return;
        double s = now - _t0;
        double faceStart = ScaleSec;
        double outAt = faceStart + _hold;                        // 消えはじめる
        double successAt = outAt + OutFadeSec + GapSec;          // 成功の箱が出はじめる

        if (s < successAt)
        {
            float sy = Math.Max(0.01f, ThinY + (1 - ThinY) * EaseOut(s / ScaleSec));
            float outMul = 1 - Clamp01((s - outAt) / OutFadeSec);
            float boxA = Clamp01(s / BoxFadeSec) * outMul;
            float textA = Clamp01((s - BoxFadeSec / 4) / TextFadeSec) * outMul;
            if (outMul <= 0) return;
            DrawPanel(ctx.Sb, _loadBox, _loadText, sy, boxA, textA);
            if (s >= faceStart) DrawFaces(ctx.Sb, s - faceStart, boxA);
            return;
        }

        double u = s - successAt;
        float sy2 = Math.Max(0.01f, ThinY + (1 - ThinY) * EaseOut(u / ScaleSec));
        float panelMul = 1 - Clamp01((u - TOut) / PanelOutSec);                // 2 秒たつと、文字と箱が、フェードで消える
        float charaMul = 1 - Clamp01((u - TOut) / CharaOutSec);                // キャラは、2 フレームで消える
        if (panelMul > 0)
            DrawPanel(ctx.Sb, _successBox, _successText, sy2, Clamp01(u / BoxFadeSec) * panelMul, Clamp01((u - BoxFadeSec / 4) / TextFadeSec) * panelMul);
        if (u >= ScaleSec && charaMul > 0) DrawChara(ctx.Sb, (int)((u - ScaleSec) * Fps), charaMul);
        if (SidePanelActive(now)) _side.Draw(ctx, now, Clamp01((u - T20) / SideSelect.FadeSec));    // 20 のタイマーのあいだ、パッと消えるまで
    }

    /// <summary>箱と文字を、中心を軸に、縦だけ sy 倍にして描く。</summary>
    private static void DrawPanel(SpriteBatch sb, Texture2D? box, Texture2D text, float sy, float boxA, float textA)
    {
        var origin = new Vector2(text.Width / 2f, text.Height / 2f);       // 箱と文字は、同じ大きさ
        var scale = new Vector2(1f, sy);
        if (box != null) sb.Draw(box, BoxCenter, null, Color.White * boxA, 0f, origin, scale, SpriteEffects.None, 0f);
        if (textA > 0.002f) sb.Draw(text, BoxCenter, null, Color.White * textA, 0f, origin, scale, SpriteEffects.None, 0f);
    }

    /// <summary>n つ並んだ顔の、左から i 番目の、いまのコマ (0〜7)。どんメダルショップでも使う。</summary>
    internal static int FaceFrame(double s, int i, int n)
    {
        double slotSec = 8 * FaceFrameSec; int turn = (int)(Math.Max(0, s) / slotSec);
        return i == turn % n ? Math.Clamp((int)((s - turn * slotSec) / FaceFrameSec), 0, 7) : 0;
    }
    /// <summary>成功のキャラの、s 秒めの、待つ場所からのずれと、大きさ・濃さ。どんメダルショップでも使う。</summary>
    internal static (Vector2 Move, Vector2 Scale, float Alpha) CharaPose(double s)
    {
        int f = Math.Max(0, (int)(s * Fps)); if (f > 40) return (Vector2.Zero, Vector2.One, 1);
        float sx = (CharaBox[f, 1] + 2 - CharaBox[f, 0]) / (float)CharaMaskW, sy = (CharaBox[f, 3] + 2 - CharaBox[f, 2]) / (float)CharaMaskH;
        return (new Vector2(CharaBox[f, 0] - CharaMaskX * sx, CharaBox[f, 2] - CharaMaskY * sy) - CharaRestPos, new Vector2(sx, sy), CharaAlpha[f]);
    }

    /// <summary>5 つの顔。左から順に、1 つずつ 0 → 7 と回る。5 つめが回りおわると、また左から。</summary>
    private void DrawFaces(SpriteBatch sb, double s, float alpha)
    {
        for (int i = 0; i < FaceX.Length; i++)
        {
            var tex = _faces[FaceFrame(s, i, FaceX.Length)];
            sb.Draw(tex, new Vector2(FaceX[i], FaceY) - new Vector2(tex.Width / 2f, tex.Height / 2f), Color.White * alpha);
        }
    }

    /// <summary>キャラ。anim の 44 コマから読みとった、体の外わくに合わせて、縦横の大きさを変えながら描く (つぶれたり、のびたり)。</summary>
    private void DrawChara(SpriteBatch sb, int frame, float mul)
    {
        if (frame < 0) return;
        if (frame > 40)    // ジャンプが終わったら、この位置で待つ
        {
            sb.Draw(_chara, CharaRestPos, Color.White * mul);
            return;
        }
        float x0 = CharaBox[frame, 0], x1 = CharaBox[frame, 1] + 2, y0 = CharaBox[frame, 2], y1 = CharaBox[frame, 3] + 2;
        float sx = (x1 - x0) / CharaMaskW, sy = (y1 - y0) / CharaMaskH;
        var pos = new Vector2(x0 - CharaMaskX * sx, y0 - CharaMaskY * sy);
        sb.Draw(_chara, pos, null, Color.White * (CharaAlpha[frame] * mul), 0f, Vector2.Zero, new Vector2(sx, sy), SpriteEffects.None, 0f);
    }

    public void Dispose()
    {
        _loadSnd?.Dispose();
        _successSnd?.Dispose();
        _side.Dispose();
        _loadBox.Dispose(); _successBox.Dispose(); _chara.Dispose(); _loadText.Dispose(); _successText.Dispose();
        foreach (var f in _faces) f.Dispose();
    }
}
