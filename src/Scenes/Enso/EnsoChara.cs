using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 演奏画面のどんちゃん。曲の BPM に合わせて動く (素材は 1 拍 = 30 コマ。拍のときに、いちばん低くなる)。
/// ふだんはレーンの上 (2 人プレイの下の段は、レーンの下)。風船のあいだは、レーンの前に出て、少し大きくなる。
/// 場所と大きさは、参考の画面の目の位置に、素材の目を合わせたもの。
/// </summary>
public sealed class EnsoChara
{
    private const double BeatFrames = 30;
    private const float X = -27.7f, Y = -118, Y2P = 687.5f, Scale = 0.777f;                       // ふだんの、720x640 の左上
    private const float BalloonX = 270.9f, BalloonY = -16.6f, BalloonY2P = 420.4f, BalloonScale = 0.917f;       // 2P は、参考の写真から
    // 風船が割れたときは、動きを最後まで流したら、次のコマで、ふだんの場所にもどる (フェードなし)
    // 割れなかったとき (連番から): 1 拍で動き終わり、薄くなって消え、少しして、ふだんの場所にもどる
    private const double OutBeat = 1, OutSec = 8 / 60.0, HideSec = 6 / 60.0, InSec = 3 / 60.0;

    private enum Balloon { None, Loop, Success, Failure }
    private readonly CharaSet _set; private readonly Chart _chart; private readonly bool _lower;
    private string? _shot; private double _shotAt; private int _missRow; private bool _missing, _slump, _cleared, _full, _gogo, _ended; private double _beat, _gogoFrom;       // _gogoFrom: gogo_loop の 0 コマ目の拍
    private Balloon _balloon; private double _balloonBeat, _outAt = -1;
    // 風船・くすだまは、叩いている間だけ動く。叩かなくなると、StopSec かけて、だんだん遅くなって止まる。また叩くと、すぐ元の速さで、続きから動く
    private sealed class HitLoop
    {
        private const double StopSec = 0.15;
        private double _hitAt = -9, _last; public double Frame { get; private set; }
        public double Since(double now) => now - _hitAt;
        public void Hit(double now, bool restart) { if (restart) Frame = 0; _hitAt = now; }
        /// <param name="frames">叩きつづけていれば、前の Update から進むコマ数。</param>
        public void Update(double now, double frames) { Frame += Math.Max(0, frames) * Speed(_last - _hitAt, now - _hitAt); _last = now; }
        // 叩いてから a 〜 b 秒の間の、速さの平均。速さは 1 - (秒 / StopSec)^2: はじめはほとんど落ちない (連打の間は、止まって見えない)
        private static double Speed(double a, double b)
        {
            static double Run(double s) { double u = Math.Clamp(s / StopSec, 0, 1); return StopSec * (u - u * u * u / 3); }
            return b - a < 1e-6 ? 0 : (Run(b) - Run(a)) / (b - a);
        }
    }
    private readonly HitLoop _balloonLoop = new(), _kusudamaLoop = new();
    private const int SlumpMiss = 10;       // これだけつづけて見逃すと、miss6

    private readonly Func<bool?>? _failed;       // 段位道場: 曲が終わったとき、失敗か (null = まだ分からない)。ふつうの演奏は、クリアしていなければ失敗
    /// <param name="g">曲の始まりのゲージ (段位道場の 2 曲めからは、前の曲のつづき)。</param>
    public EnsoChara(CharaSet set, Chart chart, bool lower, SoulGauge g, Func<bool?>? failed = null) { _set = set; _chart = chart; _lower = lower; _failed = failed; _cleared = g.Cleared; _full = g.Full; }

    // 1 回だけ流す動きの、強さ。流れているものと同じか、強いものだけが、割りこむ
    private static int Rank(string? s) => s switch { null => 0, "10combo" or "10combo_full" => 1, "Revival" => 2, "gogo_in" => 4, _ => 3 };
    private void Shot(string name) { if (Rank(name) >= Rank(_shot)) { _shot = name; _shotAt = _beat; } }

    /// <summary>叩いた (ゲージに足したあとに呼ぶ)。</summary>
    public void Hit(Judge.Result r, int combo, SoulGauge g)
    {
        if (r == Judge.Result.Bad) { Miss(g); return; }
        _missRow = 0; _missing = false;
        if (_slump) { _slump = false; if (!_gogo) Shot("Revival"); }       // ゴーゴー中は miss6 が見えていないので、復活も出さない
        else if (combo > 0 && combo % 10 == 0 && !_gogo) Shot(g.Full ? "10combo_full" : "10combo");       // ゴーゴー中は、gogo_loop のまま
        Gauge(g);
    }

    /// <summary>不可か、見逃し 1 つ。</summary>
    public void Miss(SoulGauge g)
    {
        _missing = true; if (++_missRow >= SlumpMiss) _slump = true;
        if (Rank(_shot) <= 2) _shot = null;       // 10 コンボの動きなどは、途中でやめる
        Gauge(g);
    }

    private void Gauge(SoulGauge g)
    {
        if (g.Full && !_full) Shot("full_in"); else if (g.Cleared && !_cleared) Shot("clear_in"); else if (!g.Cleared && _cleared) Shot("clear_fail");
        _full = g.Full; _cleared = g.Cleared;
    }

    public void BalloonHit(bool popped, double now) { _balloonLoop.Hit(now, _balloon != Balloon.Loop); _balloon = popped ? Balloon.Success : Balloon.Loop; _balloonBeat = _beat; _outAt = -1; }
    public void BalloonFail() { if (_balloon == Balloon.Loop) { _balloon = Balloon.Failure; _balloonBeat = _beat; _outAt = -1; } }

    /// <summary>特訓モード: ふだんの動きにもどす。</summary>
    public void Calm() { _balloon = Balloon.None; _outAt = -1; _shot = null; _missing = _slump = _gogo = false; _missRow = 0; }

    /// <param name="t">譜面の秒。</param>
    public void Update(double t, double now, bool gogo)
    {
        double before = _beat; _beat = _chart.Beat(t);
        _balloonLoop.Update(now, (_beat - before) * BeatFrames); _kusudamaLoop.Update(now, (_beat - before) * BeatFrames);
        if (LogBalloon && (_balloonLoop.Since(now) < 0.6 || _kusudamaLoop.Since(now) < 0.6)) Console.WriteLine($"[loop] {t:0.000} 風船 {_balloonLoop.Frame:0.00} くすだま {_kusudamaLoop.Frame:0.00} 叩いてから {Math.Min(_balloonLoop.Since(now), _kusudamaLoop.Since(now)):0.000}");
        if (gogo && !_gogo) Shot("gogo_in"); else if (!gogo && _shot == "gogo_in") _shot = null;
        _gogo = gogo;
        if (!_ended && t >= _chart.Length && _chart.Notes.Count > 0) { bool? bad = _failed != null ? _failed() : !_cleared; _ended = bad != null; if (bad == true) Shot("clear_fail"); }       // クリア失敗
        int shotLen = _shot == null ? 0 : _set.Get(_shot)?.Count ?? 0;
        if (_shot != null && (_beat - _shotAt) * BeatFrames >= shotLen) { _gogoFrom = _shotAt + shotLen / BeatFrames; _shot = null; }       // gogo_in などを最後まで流したら、gogo_loop は 0 コマ目から
        if (_balloon == Balloon.Success) { if ((_beat - _balloonBeat) * BeatFrames >= (_set.Get("Balloon/success")?.Count ?? 0)) _balloon = Balloon.None; }
        else if (_balloon == Balloon.Failure)
        {
            if (_outAt < 0 && _beat - _balloonBeat >= OutBeat) _outAt = now;
            if (_outAt >= 0 && now - _outAt >= OutSec + HideSec + InSec) { _balloon = Balloon.None; _outAt = -1; }
        }
        if (Log && (_shot ?? Loop) + _balloon is var nm && nm != _logged) { _logged = nm; Console.WriteLine($"[don] {t:0.00} 拍 {_beat:0.00} {_shot ?? Loop} 風船 {_balloon}"); }
    }

    private static readonly bool LogBalloon = Environment.GetEnvironmentVariable("MT_AUTOREST") != null;
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1"; private string _logged = "";       // 開発用: 動きが変わったら書き出す
    // 強い順: 風船 (Draw で、ふだんのほうを隠す) → ゴーゴータイム → ミス → クリア → 通常
    private string Loop => _gogo ? "gogo_loop" : _slump ? "miss6" : _missing ? "miss" : _cleared ? "clear_loop" : "normal";
    // 拍のときの (いちばん低い) コマ
    private static double Low(string loop) => loop switch { "clear_loop" => 29, "miss6" => 15, _ => 13 };

    /// <summary>くすだまを叩いた。restart: このくすだまの、最初の 1 打。</summary>
    public void KusudamaHit(double now, bool restart) => _kusudamaLoop.Hit(now, restart);
    /// <summary>くすだまの loop の、いまのコマ。</summary>
    public int KusudamaFrame => _set.Get("Kusudama/loop") is { Count: > 0 } a ? (int)(_kusudamaLoop.Frame % a.Count) : 0;
    /// <summary>くすだまで、ふだんの場所にいない。</summary>
    public bool Away;
    /// <summary>くすだまのどんちゃん (場所は KusudamaView が決める)。</summary>
    public void DrawKusudama(SpriteBatch sb, string name, int frame, Vector2 at, float scale, float alpha, bool flip) { if (_set.Get(name) is { } a) a.Draw(sb, at, (Math.Clamp(frame, 0, a.Count - 1) + 0.5) / CharaAnim.Fps, false, alpha, scale, flip); }

    /// <summary>ふだんの場所にいるときの濃さ (風船・くすだまで前に出ている間は 0)。</summary>
    public float Alpha(double now) => Fade * (Away ? 0 : _balloon == Balloon.None ? 1 : _outAt < 0 ? 0 : (float)Math.Clamp((now - _outAt - OutSec - HideSec) / InSec, 0, 1));
    /// <summary>濃さ (ゴースト対戦の相手は、すける)。</summary>
    public float Fade = 1;

    /// <summary>ふだんの場所。レーンより後ろに描く。</summary>
    public void Draw(SpriteBatch sb, double now) => DrawIn(sb, now, new Vector2(X, _lower ? Y2P : Y), Scale, false);
    /// <summary>ふだんの動きを、好きな場所に描く (AIバトル演奏)。feet = 足元の真ん中。</summary>
    public void DrawAt(SpriteBatch sb, double now, Vector2 feet, float scale, bool flip) => DrawIn(sb, now, feet - new Vector2(flip ? CharaAnim.FrameW - 354 : 354, 524) * scale, scale, flip);
    /// <summary>決まった動きの、決まったコマを、好きな場所に描く (AIバトル演奏の、区間の終わり)。ないときは、ふだんの動き。</summary>
    public void DrawPose(SpriteBatch sb, double now, Vector2 feet, float scale, bool flip, string name, double frame)
    { if (_set.Get(name) is { } a) Frame(sb, a, feet - new Vector2(flip ? CharaAnim.FrameW - 354 : 354, 524) * scale, frame, Fade, scale, flip); else DrawAt(sb, now, feet, scale, flip); }
    private void DrawIn(SpriteBatch sb, double now, Vector2 at, float scale, bool flip)
    {
        float alpha = Alpha(now);
        if (alpha <= 0) return;
        if (_shot != null && _set.Get(_shot) is { } s) { LogFrame(_shot, (_beat - _shotAt) * BeatFrames); Frame(sb, s, at, (_beat - _shotAt) * BeatFrames, alpha, scale, flip); return; }
        string name = Loop; var a = _set.Get(name); if (a == null) a = _set.Get(name = "normal");
        if (a == null) return;
        double len = Math.Max(1, Math.Round(a.Count / BeatFrames)) * BeatFrames, i = (name == "gogo_loop" ? (_beat - _gogoFrom) * BeatFrames + 1e-6 : _beat * BeatFrames + Low(name)) % len;       // 119 コマのものは、4 拍 = 120 コマとして流す
        if (i < 0) i += len;
        LogFrame(name, i); Frame(sb, a, at, i, alpha, scale, flip);
    }

    // 開発用: 動きのつなぎ目と、くり返しの頭で、前の最後のコマと、次の最初のコマを書き出す
    private string _drawn = ""; private double _drawnFrame;
    private void LogFrame(string name, double frame)
    {
        if (Log && (name != _drawn || frame < _drawnFrame)) Console.WriteLine($"[don] コマ {_drawn} {(int)_drawnFrame} → {name} {(int)frame}");
        _drawn = name; _drawnFrame = frame;
    }

    /// <summary>風船のどんちゃん。レーンと飛んでいく音符の前、風船の後ろに描く。</summary>
    public void DrawBalloon(SpriteBatch sb, double now)
    {
        if (_balloon == Balloon.None) return;
        float alpha = _outAt < 0 ? 1 : (float)Math.Clamp(1 - (now - _outAt) / OutSec, 0, 1);
        if (alpha <= 0 || _set.Get(_balloon == Balloon.Loop ? "Balloon/loop" : _balloon == Balloon.Success ? "Balloon/success" : "Balloon/failure") is not { } a) return;
        double i = _balloon == Balloon.Loop ? _balloonLoop.Frame % a.Count : (_beat - _balloonBeat) * BeatFrames;
        LogFrame("Balloon/" + _balloon, i);
        Frame(sb, a, new Vector2(BalloonX, _lower ? BalloonY2P : BalloonY), i, alpha, BalloonScale);
    }

    private static void Frame(SpriteBatch sb, CharaAnim a, Vector2 at, double frame, float alpha, float scale, bool flip = false) =>
        a.Draw(sb, at, (Math.Floor(Math.Clamp(frame, 0, a.Count - 1)) + 0.5) / CharaAnim.Fps, false, alpha, scale, flip);
}
