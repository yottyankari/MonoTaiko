using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 使っていない側に出る、雲 (99.global/cloud.png) の案内。「2人プレイ / あと1コイン」(コインが入っていれば「2人プレイ / 太鼓をたたいてスタート!」)。
/// 3 秒ごとに、0.5 秒で消えて、0.5 秒で戻る。文字は、先に画像にしておき、透明度で出し入れする (縁と本体が透けて重ならないように)。
/// </summary>
public sealed class CloudPrompt : IDisposable
{
    private const float Size = 41, Outline = 4, LineGap = 53;
    private const double Period = 3.0, FadeSec = 0.25, OutSec = 0.25;
    // 参考画像 (1920x1080) の雲の中心 (見えている部分の真ん中)。cloud.png の中では、(208,142) の点
    private static readonly Vector2 CloudCenter = new(1701, 780), InnerCenter = new(208, 142);
    private const float CloudOpacity = 0.7f;     // 雲の濃さ (参考画像の色から、見て決めた)
    private const int Pad = 80;               // 文字が雲より広いので、画像の左右に余白をとる (はみ出して切れないように)
    private const float TextDx = -4;           // 文字の真ん中は、雲の真ん中より、左へ 4px

    private readonly Texture2D? _cloud;
    private readonly RenderTarget2D? _needCoin, _ready;

    /// <summary>描画の途中で呼ばないこと (描画先を切り替えるため)。画面を作るときに作る。cloud.png がなければ、何も出さない。</summary>
    public CloudPrompt(GameContext ctx)
    {
        string p = Path.Combine(Env.Default, "graphics", "99.global", "cloud.png");
        if (!Skin.Exists(p)) return;
        _cloud = Gfx.LoadTexture(ctx.Gd, p);
        _needCoin = Render(ctx, "あと1コイン");
        _ready = Render(ctx, "太鼓をたたいてスタート!");
    }

    private RenderTarget2D Render(GameContext ctx, string line2)
    {
        var gd = ctx.Gd;
        var rt = new RenderTarget2D(gd, _cloud!.Width + Pad * 2, _cloud.Height);
        gd.SetRenderTarget(rt);
        gd.Clear(Color.Transparent);
        ctx.Sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        string[] lines = { "2人プレイ", line2 };
        for (int i = 0; i < 2; i++)
        {
            var f = ctx.Fonts.Get(FontRole.Main, Size);
            var sz = TextDraw.MeasureSpaced(f, lines[i], FontRole.Main);
            float cy = InnerCenter.Y + (i == 0 ? -LineGap / 2f : LineGap / 2f);
            TextDraw.OutlinedSpaced(ctx.Sb, f, FontRole.Main, lines[i], new Vector2(Pad + InnerCenter.X + TextDx - sz.X / 2f, cy - sz.Y / 2f), Color.White, Color.Black, Outline);
        }
        ctx.Sb.End();
        gd.SetRenderTarget(null);
        return rt;
    }

    /// <summary>出ているあいだの濃さ。since = 出はじめた時刻。3 秒のうち、はじめの 2 秒は、そのまま。つぎの 0.25 秒で消えて、0.25 秒で戻る。</summary>
    public static float Alpha(double now, double since)
    {
        double t = (now - since) % Period;
        if (t < Period - OutSec - FadeSec) return 1f;
        t -= Period - OutSec - FadeSec;
        return t < OutSec ? (float)(1 - t / OutSec) : (float)((t - OutSec) / FadeSec);
    }

    /// <summary>right = 右側 (2P の側) に出す。左は、左右対称の位置。描画は、呼ぶ側で Begin / End する。</summary>
    public void Draw(SpriteBatch sb, bool right, float alpha, int coins)
    {
        if (_cloud == null || alpha <= 0.002f) return;
        float cx = right ? CloudCenter.X : Gfx.W - CloudCenter.X;
        var pos = new Vector2(cx, CloudCenter.Y) - InnerCenter;
        sb.Draw(_cloud, pos, Color.White * (alpha * CloudOpacity));      // 参考画像の雲は、うしろが透けている
        sb.Draw(coins >= 1 ? _ready! : _needCoin!, pos - new Vector2(Pad, 0), Color.White * alpha);
    }

    public void Dispose() { _cloud?.Dispose(); _needCoin?.Dispose(); _ready?.Dispose(); }
}
