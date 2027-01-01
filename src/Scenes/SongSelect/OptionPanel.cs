using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>演奏オプションの板の画像 (02.songselect/option)。なければ、その部品は描かない。</summary>
public sealed class OptionAssets : IDisposable
{
    public readonly Texture2D? Back, Base, Value, Arrow, Icon, AdjustHelp, AdjustPreview, AdjustBalloon, AdjustDot, SkipHelp;
    public OptionAssets(GraphicsDevice gd, string dir)
    {
        Texture2D? T(string n) { var p = Path.Combine(dir, n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(gd, p) : null; }
        Back = T("background"); Base = T("base"); Value = T("value"); Arrow = T("arrow"); Icon = T("icon"); AdjustHelp = T("adjust_help"); AdjustPreview = T("adjust_preview"); AdjustBalloon = T("adjust_balloon"); AdjustDot = T("adjust_dot"); SkipHelp = T("skip_help");
    }
    public void Dispose() { foreach (var t in new[] { Back, Base, Value, Arrow, Icon, AdjustHelp, AdjustPreview, AdjustBalloon, AdjustDot, SkipHelp }) t?.Dispose(); }
}

/// <summary>
/// 演奏オプションの板 (1 人分)。難易度をえらぶ画面の、スパナで開く。フチ = 値を変える / 面 = 次の行へ。いちばん下で面をたたくと、閉じる。
/// 場所は、演奏オプション参考 の画像に素材を当てはめて測った (右側のもの。左側は、左右対称の場所)。
/// </summary>
public sealed class OptionPanel
{
    private enum Row { Speed, Doron, Abekobe, Random, Skip, Adjust, Voice, Tone, Auto, RollRate, Training, Even }
    private static readonly string[] Labels = { "はやさ", "ドロン", "あべこべ", "ランダム", "演奏スキップ", "音符位置調整", "ボイス", "音色", "オートプレイ", "オート連打", "特訓モード", "等速" };
    private static readonly Row[] Normal = { Row.Speed, Row.Doron, Row.Abekobe, Row.Random, Row.Skip, Row.Adjust, Row.Voice, Row.Tone }, Special = { Row.Auto, Row.RollRate, Row.Training, Row.Even };
    private bool Enabled(Row r) => (r != Row.RollRate || _o.Auto) && (r is not (Row.Skip or Row.Training) || PlayerSession.Sides[0] == null || PlayerSession.Sides[1] == null) && (r != Row.Training || !PlayerSession.Ai && LanMatch.Current == null);        // 演奏スキップと特訓モードは、1 人のときだけ (仮)。灰色で、カーソルも止まらない

    private static readonly string[] Notes = { "オートプレイ・特訓モードでは、", "スコアや王冠は記録されません" };       // 特殊演奏オプションの、行の下 (仮)

    // 板の左上からの場所
    private const float X = 1490, Y = 464, RowX = 32, RowY = 94, RowPitch = 61, ValueX = 210, ValueY = 7, ArrowLX = 216, ArrowRX = 356, ArrowY = 11, IconX = 32, IconY = 23;
    private const float TitleX = 108, TitleCy = 57, LabelX = 45, RowCy = 25.5f, ValueCx = 300, ValueMaxW = 116 /* 矢印の間 */;
    private const float TitleMaxW = 290; private const int TitleSize = 32, TextSize = 26; private const float Edge = 3.5f;
    // 音符位置調整の吹き出し。素材の中の場所は素材から、置く場所と動きは、参考の録画に素材を当てはめて測った
    private const float HelpX = 386, PreviewX = 375, HelpTailY = 79.5f, PreviewTailY = 135, PreviewCx = 224, PreviewCy = 142, TickPitch = 11.7f, BalloonTipX = 95.5f, BalloonY = 21, BalloonCy = 66.5f - 21, TuneArrowX = 94.5f, TuneArrowScale = 1.45f;
    private static readonly Rectangle HelpInside = new(45, 22, 332, 118), PreviewInside = new(60, 30, 327, 211);       // 2P: しっぽを右にするので、枠ごと裏返して、この中だけ、もとの向きで描く
    private const double TuneBlankSec = 0.05;      // 「する」で面をたたくと、説明が消えて、黄色い板 (1 コマめはうすい) → 絵が 2 コマでうかぶ → 矢印と数字、の順に出る
    private const float HelpFade = 4;              // 説明の吹き出しは、4 コマで入れかわる (参考の録画から)。位置をえらぶ絵が消えるときは、すぐ
    private static readonly string[] SkipLines = { "つかっていない太鼓のフチを左右交互に", "10回叩くと演奏を終了できます", "演奏を途中で終了させた場合", "ごほうびはもらえません" };
    private const float SkipCx = 206, SkipY = 36, SkipPitch = 29.7f, SkipSize = 27, SkipW = 324;       // SkipW = いちばん長い行の幅
    private double _rowAt = -10; private int _from = -1;       // いまの行に来た時刻と、その前の行 (説明を消していく行。なければ -1)
    private double _tuneAt = -1;       // 位置をえらんでいる間は、はじめた時刻
    private static readonly Color Dim = new(128, 128, 128);
    // 動き: 下から 14 コマで上がって、行きすぎてから、4 コマでもどる (参考から)。閉じるときは、そのちょうど逆
    private const double RiseSec = 14 / 60.0, SettleSec = 4 / 60.0, CloseSec = RiseSec + SettleSec; private const float From = 616, Over = -70;

    private readonly int _side; private readonly OptionAssets _a; private readonly PlayOptions _o; private readonly Action<float[]?> _play; private readonly float[]? _dong, _ka;
    private readonly Row[] _rows; private readonly bool _special; private int _no; private Row _row => _rows[_no]; private double _openAt = -1, _closeAt = -1; private readonly double[] _pushAt = { -10, -10 };       // [左, 右] の矢印を押した時刻
    public bool Open => _openAt >= 0 && _closeAt < 0;

    public OptionPanel(int side, OptionAssets a, PlayOptions o, Action<float[]?> play, float[]? dong, float[]? ka, bool special = false) { _special = special; _rows = special ? Special : Normal; _side = side; _a = a; _o = o; _play = play; _dong = dong; _ka = ka; }

    public void Show(double now) { _openAt = now; _closeAt = -1; _no = 0; _tuneAt = -1; _from = -1; _rowAt = -10; _pushAt[0] = _pushAt[1] = -10; }
    public void Close(double now) { if (Open) _closeAt = now; _tuneAt = -1; }

    // 音色のプレビュー: 音色の行にいる間、「ドン、カッ、、」をくり返す (「、」= 1 秒)。行に来てから鳴るまでの PreviewDelay は仮
    private const double Beat = 1.0, PreviewDelay = 0.4; private const int BeatsPerLoop = 3;
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";
    private double _previewAt; private int _beat;
    private void Preview(double at) { _previewAt = at; _beat = 0; }

    /// <summary>毎フレーム呼ぶ。</summary>
    public void Update(double now)
    {
        if (!Open || _row != Row.Tone || now < _previewAt + _beat * Beat) return;
        int b = _beat % BeatsPerLoop; _beat = Math.Max(_beat, (int)((now - _previewAt) / Beat)) + 1;
        if (b > 1) return;
        var (dong, ka) = TaikoTone.Get(_o.Tone); _play(b == 0 ? dong : ka);
        if (Log) Console.WriteLine($"[preview] {_side + 1}P {TaikoTone.Name(_o.Tone)} {(b == 0 ? "don" : "ka")} {now:0.000}");
    }

    public void Next(double now)
    {
        _play(_dong);
        if (_row == Row.Adjust && _o.AdjustOn && _tuneAt < 0) { _tuneAt = now; _pushAt[0] = _pushAt[1] = -10; return; }       // 位置をえらぶ。もう 1 回で、次の行へ
        bool tuned = _tuneAt >= 0; _tuneAt = -1;
        int n = _no; do n++; while (n < _rows.Length && !Enabled(_rows[n]));
        if (n == _rows.Length) { Close(now); return; }
        _from = tuned ? -1 : _no; _rowAt = now; _no = n; if (_row == Row.Tone) Preview(now + PreviewDelay);
    }

    /// <summary>値を変える。端まで行くと、反対の端にもどる (仮)。</summary>
    public void Change(int dir, double now)
    {
        static int Turn(int v, int d, int n) => ((v + d) % n + n) % n;
        _pushAt[dir < 0 ? 0 : 1] = now;
        switch (_row)
        {
            case Row.Speed: _o.SpeedNo = Turn(_o.SpeedNo, dir, PlayOptions.Speeds.Length); break;
            case Row.Doron: _o.Doron = !_o.Doron; break;
            case Row.Abekobe: _o.Abekobe = !_o.Abekobe; break;
            case Row.Random: _o.Random = Turn(_o.Random, dir, 3); break;
            case Row.Skip: _o.Skip = !_o.Skip; break;
            case Row.Adjust when _tuneAt >= 0:       // 端で止まる
                int v = Math.Clamp(_o.NoteAdjust + dir, -PlayOptions.NoteAdjustMax, PlayOptions.NoteAdjustMax); if (v == _o.NoteAdjust) return;
                _o.NoteAdjust = v; break;
            case Row.Adjust: _o.AdjustOn = !_o.AdjustOn; break;
            case Row.Voice: _o.NoVoice = !_o.NoVoice; break;
            case Row.Auto: _o.Auto = !_o.Auto; break;
            case Row.Training: _o.Training = !_o.Training; break;
            case Row.Even: _o.Even = !_o.Even; break;
            case Row.RollRate: _o.RollNo = Turn(_o.RollNo, dir, PlayOptions.RollRates.Length); break;
            case Row.Tone: _o.Tone = Turn(_o.Tone, dir, TaikoTone.Count); Preview(now); return;       // 変えたら、その音色で、頭から
        }
        _play(_ka);
    }

    private (string Text, bool Changed) Value(Row r) => r switch
    {
        Row.Speed => (_o.Speed.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), _o.SpeedNo != 0),
        Row.Doron => (_o.Doron ? "する" : "しない", _o.Doron),
        Row.Abekobe => (_o.Abekobe ? "する" : "しない", _o.Abekobe),
        Row.Random => (_o.Random switch { 1 => "きまぐれ", 2 => "でたらめ", _ => "なし" }, _o.Random != 0),
        Row.Skip when Enabled(r) => (_o.Skip ? "する" : "しない", _o.Skip),
        Row.Adjust => (_o.AdjustOn ? "する" : "しない", _o.AdjustOn),
        Row.Voice => (_o.NoVoice ? "なし" : "あり", _o.NoVoice),
        Row.Tone => (TaikoTone.Name(_o.Tone), _o.Tone != 0),
        Row.Auto => (_o.Auto ? "する" : "しない", _o.Auto),
        Row.Training when Enabled(r) => (_o.Training ? "する" : "しない", _o.Training),
        Row.Even => (_o.Even ? "する" : "しない", _o.Even),
        Row.RollRate => ($"{_o.RollRate:0}打/秒", _o.Auto && _o.RollNo != 2),
        _ => ("しない", false),
    };

    private float Shift(double now)
    {
        double t = now - _openAt;
        float y = t < RiseSec ? MathHelper.Lerp(From, Over, (float)(t / RiseSec)) : t < RiseSec + SettleSec ? MathHelper.Lerp(Over, 0, (float)((t - RiseSec) / SettleSec)) : 0;
        if (_closeAt < 0) return y;
        double c = now - _closeAt; return c < SettleSec ? MathHelper.Lerp(0, Over, (float)(c / SettleSec)) : MathHelper.Lerp(Over, From, (float)Math.Min(1, (c - SettleSec) / RiseSec));
    }

    public void Draw(GameContext ctx, double now)
    {
        if (_openAt < 0 || _closeAt >= 0 && now - _closeAt >= CloseSec) return;
        var sb = ctx.Sb; int bw = _a.Back?.Width ?? 432;
        var p = new Vector2(_side == 1 ? X : Gfx.W - X - bw, Y + Shift(now));
        if (_a.Back != null) sb.Draw(_a.Back, p, Color.White);
        if (_a.Icon is { } ic) { int w = ic.Width / 3, no = _side == 0 ? 0 : PlayerSession.Sides[0] == null ? 1 : 2; sb.Draw(ic, p + new Vector2(IconX, IconY), new Rectangle(no * w, 0, w, ic.Height), Color.White); }
        var tf = ctx.Fonts.Get(FontRole.Main, TitleSize); var font = ctx.Fonts.Get(FontRole.Main, TextSize);
        string title = _special ? "特殊演奏オプション" : "演奏オプション"; float tw = TextDraw.MeasureSpaced(tf, title, FontRole.Main).X;
        Text(sb, tw > TitleMaxW ? ctx.Fonts.Get(FontRole.Main, (int)(TitleSize * TitleMaxW / tw)) : tf, title, p + new Vector2(TitleX, TitleCy), 0, Color.White);
        for (int i = 0; i < _rows.Length; i++)
        {
            Row r = _rows[i]; bool on = Enabled(r), cur = i == _no && _closeAt < 0; var (text, changed) = Value(r); var at = p + new Vector2(0, RowY + RowPitch * i); var tint = on ? Color.White : Dim;
            if (_a.Base != null) sb.Draw(_a.Base, at + new Vector2(RowX, 0), cur ? Color.Yellow : on ? Color.White * 0.5f : Dim * 0.75f);
            if (_a.Value != null) sb.Draw(_a.Value, at + new Vector2(ValueX, ValueY), changed ? Color.Yellow : tint);
            Text(sb, font, Labels[(int)r], at + new Vector2(LabelX, RowCy), 0, tint);
            float vw = TextDraw.MeasureSpaced(font, text, FontRole.Main).X;       // 長い名前は、矢印の間に入る大きさに
            Text(sb, vw > ValueMaxW ? ctx.Fonts.Get(FontRole.Main, (int)(TextSize * ValueMaxW / vw)) : font, text, at + new Vector2(ValueCx, RowCy), 0.5f, tint);
            float Push(int k) => _tuneAt >= 0 ? 0 : DiffSort.Pushed(now - _pushAt[k]);
            if (!cur || _a.Arrow is not { } ar) continue;
            sb.Draw(ar, at + new Vector2(ArrowLX - Push(0), ArrowY), Color.White);
            sb.Draw(ar, at + new Vector2(ArrowRX + Push(1), ArrowY), null, Color.White, 0, Vector2.Zero, 1, SpriteEffects.FlipHorizontally, 0);
        }
        if (_closeAt < 0)
        {
            Vector2 At(int no) => p + new Vector2(0, RowY + RowPitch * no + RowCy); float k = Math.Clamp((float)(now - _rowAt) * 60 / HelpFade, 0, 1);
            if (_from >= 0 && k < 1) DrawHelp(ctx, sb, _rows[_from], At(_from), 1 - k);
            if (_tuneAt >= 0) DrawTune(ctx, sb, At(_no), now); else DrawHelp(ctx, sb, _row, At(_no), k);
        }
        if (_special) for (int i = 0; i < Notes.Length; i++) Text(sb, ctx.Fonts.Get(FontRole.Main, 22), Notes[i], p + new Vector2(bw / 2f, RowY + RowPitch * _rows.Length + 40 + 34 * i), 0.5f, Color.White);
    }

    // 行の横の吹き出し (row = 板の左の端・行の中央の高さ)
    private Vector2 Put(SpriteBatch sb, Texture2D t, Vector2 row, float x, float tail, Rectangle inside, float alpha, float pic)       // pic = 中の絵の濃さ (1 でなければ、黄色い板の上に)。返り値 = 中の絵の、素材の (0, 0) にあたる場所
    {
            bool right = _side == 1; int bw = _a.Back?.Width ?? 432;
            var at = new Vector2(right ? row.X + bw - x - t.Width : row.X + x, row.Y - tail); at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
            sb.Draw(t, at, null, Color.White * alpha, 0, Vector2.Zero, 1, right ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
            float dx = right ? t.Width - inside.Right - inside.X : 0; var o = at + new Vector2(dx, 0);
            if (pic < 1) sb.Draw(Gfx.Pixel, new Rectangle((int)o.X + inside.X - 2, (int)o.Y + inside.Y - 2, inside.Width + 4, inside.Height + 4), new Color(255, 208, 0) * alpha);
            if (pic > 0 && (right || pic < 1)) sb.Draw(t, o + inside.Location.ToVector2(), inside, Color.White * (alpha * pic));
            return o;
    }
    // 説明の吹き出し (音符位置調整と、演奏スキップの行)
    private void DrawHelp(GameContext ctx, SpriteBatch sb, Row r, Vector2 row, float a)
    {
        if (a <= 0) return;
        if (r == Row.Adjust && _a.AdjustHelp is { } h) Put(sb, h, row, HelpX, HelpTailY, HelpInside, a, 1);
        if (r != Row.Skip || _a.SkipHelp is not { } s) return;
        var o = Put(sb, s, row, HelpX, HelpTailY, HelpInside, a, 1); var f = ctx.Fonts.Get(FontRole.Sub, PlayerNames.Fit(ctx, FontRole.Sub, SkipLines[0], SkipSize, SkipW));
        for (int i = 0; i < SkipLines.Length; i++)
        {
            var m = TextDraw.MeasureSpaced(f, SkipLines[i], FontRole.Sub);
            TextDraw.OutlinedSpaced(sb, f, FontRole.Sub, SkipLines[i], new Vector2(MathF.Round(o.X + SkipCx - m.X / 2), MathF.Round(o.Y + SkipY + SkipPitch * i - m.Y / 2)), Color.White * a, Color.Black * a, 2.5f);
        }
    }
    // 音符位置調整の、位置をえらぶ絵
    private void DrawTune(GameContext ctx, SpriteBatch sb, Vector2 row, double now)
    {
        double since = now - _tuneAt; if (since < TuneBlankSec || _a.AdjustPreview is not { } pv) return;
        int n = (int)((since - TuneBlankSec) * 60 + 1e-3);
        var c = Put(sb, pv, row, PreviewX, PreviewTailY, PreviewInside, n == 0 ? 0.3f : 1, Math.Clamp((n - 1) / 3f, 0, 1)) + new Vector2(PreviewCx, PreviewCy); if (n < 4) return;
        int v = _o.NoteAdjust; float tick = c.X + v * TickPitch;
        if (_a.AdjustDot is { } dot) sb.Draw(dot, new Vector2(tick - dot.Width / 2f, c.Y - dot.Height / 2f), Color.White);
        if (_a.Arrow is { } ar)       // 端まで行くと、その向きの矢印は消える
            for (int k = 0; k < 2; k++)
            {
                if (v == (k == 0 ? -1 : 1) * PlayOptions.NoteAdjustMax) continue;
                float x = c.X + (k == 0 ? -1 : 1) * (TuneArrowX + DiffSort.Pushed(now - _pushAt[k]));
                sb.Draw(ar, new Vector2(x, c.Y - 1), null, Color.White, 0, new Vector2(ar.Width / 2f, ar.Height / 2f), TuneArrowScale, k == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0);
            }
        var at = new Vector2(MathF.Round(tick - BalloonTipX), c.Y - PreviewCy + BalloonY); if (_a.AdjustBalloon is { } b) sb.Draw(b, at, Color.White);
        var f = ctx.Fonts.Get(FontRole.Sub, 18); string s = v == 0 ? "0" : (v < 0 ? "左" : "右") + Math.Abs(v); var m = TextDraw.MeasureSpaced(f, s, FontRole.Sub);
        TextDraw.OutlinedSpaced(sb, f, FontRole.Sub, s, new Vector2(MathF.Round(at.X + BalloonTipX - m.X / 2), MathF.Round(at.Y + BalloonCy - m.Y / 2)), Color.White, Color.Black, 2.5f);
    }

    private static void Text(SpriteBatch sb, FontStashSharp.SpriteFontBase f, string s, Vector2 at, float ax, Color c)
    {
        var m = TextDraw.MeasureSpaced(f, s, FontRole.Main);
        TextDraw.OutlinedSpaced(sb, f, FontRole.Main, s, new Vector2(MathF.Round(at.X - m.X * ax), MathF.Round(at.Y - m.Y / 2)), c, Color.Black, Edge);
    }
}
