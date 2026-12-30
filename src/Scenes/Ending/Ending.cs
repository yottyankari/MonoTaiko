using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 最後の曲のリザルトのあとの「おしまい」。お面の子が、右から幕を引いてきて、上から文字が落ちてくる。そのあと、黒くなって、タイトルへ。
/// 動きの数字は、参考の録画 (30fps) を、コマごとに測ったもの。コマは 60fps で数える。
/// </summary>
public sealed class Ending : ITransition
{
    // 幕の左の端: はやく入って、だんだんおそくなって止まる (測った点との差は、平均 1 px)
    private const float CurtainEnd = -817, CurtainStop = 205;
    private static float CurtainX(float f) => CurtainEnd + 0.251053f * MathF.Pow(Math.Max(0, CurtainStop - f) / 2, 2.02f);
    // お面の子: 幕の左の端から見た場所。1 枚 5 コマで、この順にくり返す
    private const float RunnerX = -137, RunnerY = 646, RunnerFrom = 12;
    private static readonly int[] RunOrder = { 8, 9, 4, 5, 6, 0, 1, 7, 2, 3 };
    // 文字の上の端 (2 コマごと): 落ちて、2 回はずむ
    private const float TextX = 430, TextFrom = 87;
    private static readonly float[] TextY = { -205, -195, -179, -153, -117, -75, -21, 39, 107, 185, 171, 159, 151, 147, 145, 147, 151, 159, 171, 185, 183, 179, 175, 179, 183, 185 };
    private const float CharaFrom = 85, CharaFade = 20;                     // 泡とキャラは、その場で、うかび出る
    private const float SoundAt = 6 /* 仮 */, HoldTo = 420 /* 仮 (録画は、動きが終わったあと、367 コマ目まで) */, OutFrames = 30 /* 仮 */;

    private readonly Texture2D? _curtain, _roll, _text, _chara; private readonly Texture2D?[] _run; private readonly CoinPrompt _coin; private readonly float[]? _sound;
    private double _t0 = -1, _swapAt = -1; private bool _played; private TitleScreen? _title;
    /// <summary>幕の画像があるか。なければ、この演出は出さない。</summary>
    public bool Ready => _curtain != null && _roll != null;
    public bool Done { get; private set; }
    public bool Covers => _t0 >= 0 && F >= CurtainStop;
    private float F => _t0 < 0 ? 0 : (float)((Env.Now - _t0) * 60);

    /// <summary>画像と音を読む。描画の途中で呼ばないこと。</summary>
    public Ending(GameContext ctx)
    {
        string dir = Path.Combine(Env.Default, "graphics", "06.ending"), snd = Path.Combine(Env.Default, "sounds", "Ending", "ending.ogg");
        Texture2D? T(string n) { var p = Path.Combine(dir, n); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
        _curtain = T("fade.png"); _roll = T("roll.png"); _text = T("finish.png"); _chara = T("chara.png");
        _run = Enumerable.Range(0, 10).Select(i => T(Path.Combine("runner", i + ".png"))).ToArray();
        _sound = Skin.Exists(snd) ? Sfx.Load(snd) : null;
        _coin = new CoinPrompt(ctx, creditOnly: true); _coin.PrepareCreditOnly(Credits.Coins);
    }

    public void Start(GameContext ctx) { _t0 = Env.Now; ctx.Scenes.StartTransition(this); }

    public void Update(GameContext ctx)
    {
        _coin.PrepareCreditOnly(Credits.Coins);
        float f = F;
        if (!_played && f >= SoundAt) { _played = true; Sfx.Play(_sound); }
        if (_title == null) { if (f >= HoldTo + OutFrames + 1) { _title = new TitleScreen(ctx); _title.Prepare(); ctx.Scenes.Change(_title); } return; }      // 真っ暗な間に読む。次のフレームの頭で、入れかわる
        if (_swapAt < 0) _swapAt = Env.Now; else Done = true;
    }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; float f = MathF.Floor(F + 1e-3f), x = MathF.Round(CurtainX(f));
        Gfx.Begin(sb);
        int step = (int)MathF.Floor((f - RunnerFrom) / 5);
        if (_run[RunOrder[(step % 10 + 10) % 10]] is { } r) sb.Draw(r, new Vector2(x + RunnerX, RunnerY), Color.White);
        for (float rx = x + _curtain!.Width; rx < Gfx.W; rx += _roll!.Width) if (rx + _roll.Width > 0) sb.Draw(_roll, new Vector2(rx, 0), Color.White);
        sb.Draw(_curtain, new Vector2(x, 0), Color.White);
        if (_chara != null && f > CharaFrom) sb.Draw(_chara, new Vector2(0, Gfx.H - _chara.Height), Color.White * Math.Min(1, (f - CharaFrom) / CharaFade));
        if (_text != null && f >= TextFrom)
        {
            float k = (f - TextFrom) / 2; int i = Math.Min((int)k, TextY.Length - 1), j = Math.Min(i + 1, TextY.Length - 1);
            sb.Draw(_text, new Vector2(TextX, MathHelper.Lerp(TextY[i], TextY[j], k - (int)k)), Color.White);
        }
        sb.End();
        _coin.Draw(ctx);
        if (f <= HoldTo) return;
        Gfx.Begin(sb); Gfx.FillBlack(sb, Math.Min(1, (f - HoldTo) / OutFrames)); sb.End();
    }

    public void Dispose()
    {
        _curtain?.Dispose(); _roll?.Dispose(); _text?.Dispose(); _chara?.Dispose(); foreach (var r in _run) r?.Dispose(); _coin.Dispose();
    }
}
