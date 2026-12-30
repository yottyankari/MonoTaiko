using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 右上の丸いタイマー (99.global/timer)。Timer_Normal.png (100%) の上に、Number.png (0〜9 を 10 等分) で数字を並べる。
/// 普段は全体を 50% のグレーにする。残り 10 秒未満 (9 秒から) は、Timer_Red.png と白い数字になる。タイトル画面には置かない。
/// </summary>
public sealed class TimerDisplay : IDisposable
{
    private static readonly Vector2 Center = new(1790, 131);   // 丸の中心 (参考画像。選曲画面の 99 の丸に合わせた)
    private static readonly Color Tint = new(128, 128, 128, 255);   // 50% のグレー (乗算済みアルファの画像に、色だけかける)

    private const float DigitTighten = 2.5f, DigitShiftX = 2f;   // 参考画像の数字に合わせた、詰め (px) と、右へのずれ (px)
    private readonly Texture2D _circle, _circleRed, _light, _digits, _digitsWhite;
    private readonly int _cellW;
    private readonly float[]? _blip = Sfx.Load(Path.Combine(Env.Default, "sounds", "timer_blip.ogg"));   // 残り 9 秒以下で、1 秒減るたびの音
    private const int BlipFrom = 9;
    // 残りがこの秒になったときの声 (ファイル名は min だが、秒)。数えている間だけ鳴る
    private static readonly (int At, string File)[] VoiceFiles = { (5, "5min.wav"), (10, "10min.wav"), (30, "30min.wav") };
    private readonly float[]?[] _voices = Array.ConvertAll(VoiceFiles, v => Path.Combine(Env.Default, "sounds", v.File) is var p && Skin.Exists(p) ? Sfx.Load(p) : null);
    private const double BumpUpSec = 0.1, BumpDownSec = 0.25;     // 1.25 倍まで 0.1 秒で大きくなり、0.25 秒でもどる
    private const float BumpScale = 1.25f;
    private int _lastValue = -1; private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";
    private double _bumpAt = -1000;

    public TimerDisplay(GraphicsDevice gd)
    {
        string dir = Path.Combine(Env.Default, "graphics", "99.global", "timer");
        _circle = Gfx.LoadTexture(gd, Path.Combine(dir, "Timer_Normal.png"));
        _circleRed = Gfx.LoadTexture(gd, Path.Combine(dir, "Timer_Red.png"));
        _light = Gfx.LoadTexture(gd, Path.Combine(dir, "Light.png"));
        _digits = Gfx.LoadTexture(gd, Path.Combine(dir, "Number.png"));
        _digitsWhite = MakeWhite(gd, _digits);
        _cellW = _digits.Width / 10;
    }

    /// <summary>数字の形はそのままで、色だけを白にした画像 (乗算済みアルファ)。</summary>
    private static Texture2D MakeWhite(GraphicsDevice gd, Texture2D src)
    {
        var px = new Color[src.Width * src.Height];
        src.GetData(px);
        for (int i = 0; i < px.Length; i++) { int a = px[i].A; px[i] = new Color(a, a, a, a); }
        var t = new Texture2D(gd, src.Width, src.Height);
        t.SetData(px);
        return t;
    }

    /// <summary>value (0〜100) を、丸の中央に並べる。gray = 50% のグレー、red = 赤い丸に白い数字。SpriteBatch は、呼ぶ側で Begin / End する。</summary>
    public void Draw(SpriteBatch sb, int value, bool gray = true, bool red = false, float alpha = 1)
    {
        value = Math.Clamp(value, 0, 100);
        if (_lastValue >= 0 && value < _lastValue && value <= BlipFrom && red) { Sfx.Play(_blip); _bumpAt = Env.Now; }   // 残り 9 秒以下で 1 減るたび
        if (!gray && _lastValue > value && _lastValue - value <= 3)      // 決めたときなどに、数字が大きく飛んだときは鳴らさない
        {
            int i = Array.FindIndex(VoiceFiles, v => _lastValue > v.At && value <= v.At);
            if (i >= 0) { Sfx.Play(_voices[i]); if (Log) Console.WriteLine($"[timer] {_lastValue} → {value} {VoiceFiles[i].File} {(_voices[i] == null ? "なし" : "鳴らす")}"); }
        }
        _lastValue = value;
        double bt = Env.Now - _bumpAt;
        float k = bt < 0 || bt >= BumpUpSec + BumpDownSec ? 1f
            : bt < BumpUpSec ? 1f + (BumpScale - 1f) * (float)(bt / BumpUpSec)
            : BumpScale - (BumpScale - 1f) * (float)((bt - BumpUpSec) / BumpDownSec);
        var tint = (gray ? Tint : Color.White) * alpha;
        var circle = red ? _circleRed : _circle;
        var digits = red ? _digitsWhite : _digits;
        sb.Draw(circle, Center, null, tint, 0f, new Vector2(circle.Width / 2f, circle.Height / 2f), 1f, SpriteEffects.None, 0f);    // 丸の大きさは変えない。大きくなるのは、数字だけ (下の k)

        string s = Math.Clamp(value, 0, 100).ToString();
        float sx = s.Length >= 3 ? 0.75f : 1f;      // 3 けた (100) は、横を 0.75 にして、丸におさめる
        float adv = (_cellW - DigitTighten) * sx;   // 数字の送り幅 (参考に合わせて、少し詰める)
        float x = Center.X + DigitShiftX - s.Length * adv / 2f - (_cellW * sx - adv) / 2f, y = Center.Y - digits.Height / 2f;
        foreach (char ch in s)
        {
            var src = new Rectangle((ch - '0') * _cellW, 0, _cellW, digits.Height);
            sb.Draw(digits, Center + (new Vector2(x, y) - Center) * k, src, tint, 0f, Vector2.Zero, new Vector2(sx, 1f) * k, SpriteEffects.None, 0f);
            x += adv;
        }
    }

    /// <summary>残り時間が減るたびの光。丸の位置から、1.5 倍まで大きくなりながら、フェードで消える (progress = 0〜1)。</summary>
    public void DrawLight(SpriteBatch sb, float progress)
    {
        if (progress < 0 || progress >= 1) return;
        float scale = 1f + 0.5f * progress;
        sb.Draw(_light, Center, null, Color.White * (1f - progress), 0f, new Vector2(_light.Width / 2f, _light.Height / 2f), scale, SpriteEffects.None, 0f);
    }

    public void Dispose() { _circle.Dispose(); _circleRed.Dispose(); _light.Dispose(); _digits.Dispose(); _digitsWhite.Dispose(); }
}
