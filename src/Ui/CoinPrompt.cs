using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 画面の下の「1人プレイ 1コイン / コインをいれてね! / 2人プレイ 2コイン」。MainFont の白文字に黒い縁 (16 点縁取り)。
/// 2 秒ごとに、すっと消えて、すっと戻る (点滅)。
/// 文字は最初に 1 枚の画像にしておき、点滅は、その画像の透明度で行う (縁と本体が重なって透けないように)。
/// </summary>
public sealed class CoinPrompt : IDisposable
{
    private const float Size = 41;
    private const float Outline = 4;

    // 点滅: BlinkPeriod 秒ごとに、FadeSec 秒かけて消え、HoldSec 秒消えたまま、FadeSec 秒かけて戻る
    private const double BlinkPeriod = 2.0, FadeSec = 0.25, HoldSec = 0.12;

    // 画像にする範囲 (画面の下の帯) と、(文字, 文字の中心 x)。参考画像 (1920x1080) の位置
    private const int BandY = 1000, BandH = Gfx.H - BandY;
    private const float CenterY = 1052;
    private static readonly (string Text, float X)[] Labels =
    {
        ("1人プレイ", 290), ("1コイン", 507),
        ("コインをいれてね!", 957),
        ("2人プレイ", 1435), ("2コイン", 1662),
    };

    // コインが入ったあと: 左右に「太鼓をたたいてスタート!」、中央に「{n}コイン」
    private const string StartText = "太鼓をたたいてスタート!";
    private const float CoinCountX = 969f;   // 「{n}コイン」の中心 x。どの表示でも、同じ位置
    private readonly RenderTarget2D? _band;
    private readonly System.Collections.Generic.Dictionary<int, RenderTarget2D> _only = new();   // 「{n}コイン」だけの画像
    /// <summary>true なら、「{n}コイン」だけを、点滅せずに出す (Insert のあと、Entry へ行く間)。</summary>
    public bool CreditOnly { get; set; }
    private readonly System.Collections.Generic.Dictionary<int, RenderTarget2D> _credited = new();   // コインの数 → 画像
    private const int PreRendered = 10;     // 10 枚までは、先に作っておく (入れたときに、文字の準備で止まらないように)
    private readonly GameContext _ctx;

    /// <summary>描画の途中で呼ばないこと (描画先を切り替えるため)。画面を作るとき (LoadContent など) に作る。</summary>
    public CoinPrompt(GameContext ctx, bool creditOnly = false)
    {
        _ctx = ctx;
        CreditOnly = creditOnly;
        if (creditOnly) return;     // 「{n}コイン」だけなら、ほかの画像はいらない
        _band = Render(ctx, Labels);
        for (int n = 1; n <= PreRendered; n++) _credited[n] = Render(ctx, CreditedLabels(n));
    }

    /// <summary>「{n}コイン」だけの画像を作っておく。描画の外 (Update) で呼ぶこと。</summary>
    public void PrepareCreditOnly(int coins)
    {
        if (!_only.ContainsKey(coins)) _only[coins] = Render(_ctx, new[] { (coins + "コイン", CoinCountX) });
    }

    /// <summary>文字を、下の帯 1 枚の画像にする。</summary>
    private static RenderTarget2D Render(GameContext ctx, (string Text, float X)[] labels)
    {
        var gd = ctx.Gd;
        var rt = new RenderTarget2D(gd, Gfx.W, BandH);
        gd.SetRenderTarget(rt);
        gd.Clear(Color.Transparent);

        var sb = ctx.Sb;
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);   // 透明な下地に重ねると、乗算済みの色になる
        var font = ctx.Fonts.Get(FontRole.Main, Size);
        foreach (var (text, x) in labels)
        {
            var size = TextDraw.MeasureSpaced(font, text, FontRole.Main);
            TextDraw.OutlinedSpaced(sb, font, FontRole.Main, text, new Vector2(x - size.X / 2f, CenterY - BandY - size.Y / 2f), Color.White, Color.Black, Outline);
        }
        sb.End();
        gd.SetRenderTarget(null);
        return rt;
    }

    /// <summary>枚数が変わったら (10 枚をこえたときだけ) 画像を作る。描画の外 (Update) で呼ぶこと。</summary>
    public void Update(int coins)
    {
        if (coins > 0 && !_credited.ContainsKey(coins)) _credited[coins] = Render(_ctx, CreditedLabels(coins));
    }

    private static (string Text, float X)[] CreditedLabels(int coins) => coins == 1
        ? new[] { (StartText, 386f), ("1コイン", CoinCountX), ("2人プレイ", 1333f), ("あと1コインいれてね!", 1652f) }   // 1 人ぶんだけ。もう 1 枚で 2 人プレイ
        : new[] { (StartText, 386f), (coins + "コイン", CoinCountX), (StartText, 1532f) };

    /// <summary>いまの点滅の濃さ (0 = 消えている / 1 = 見えている)。</summary>
    public static float BlinkAlpha(double now)
    {
        double t = now % BlinkPeriod;
        if (t < FadeSec) return (float)(1 - t / FadeSec);
        t -= FadeSec;
        if (t < HoldSec) return 0;
        t -= HoldSec;
        if (t < FadeSec) return (float)(t / FadeSec);
        return 1;
    }

    public void Draw(GameContext ctx, float alpha = 1f)
    {
        if (CreditOnly)
        {
            if (!_only.TryGetValue(Credits.Coins, out var only)) return;
            Gfx.Begin(ctx.Sb);
            ctx.Sb.Draw(only, new Vector2(0, BandY), Color.White * alpha);
            ctx.Sb.End();
            return;
        }
        alpha *= BlinkAlpha(Env.Now);
        if (alpha <= 0.002f) return;
        Gfx.Begin(ctx.Sb);
        ctx.Sb.Draw(Credits.Coins > 0 && _credited.TryGetValue(Credits.Coins, out var c) ? c : _band!, new Vector2(0, BandY), Color.White * alpha);
        ctx.Sb.End();
    }

    public void Dispose() { _band?.Dispose(); foreach (var c in _only.Values) c.Dispose(); foreach (var c in _credited.Values) c.Dispose(); }
}
