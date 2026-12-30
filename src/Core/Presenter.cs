using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>仮想解像度 1920x1080 の描画先を持ち、窓に縦横比を保って収める。</summary>
public sealed class Presenter : IDisposable
{
    private readonly GraphicsDevice _gd;
    public RenderTarget2D Target { get; }

    public Presenter(GraphicsDevice gd)
    {
        _gd = gd;
        Target = new RenderTarget2D(gd, Gfx.W, Gfx.H, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);       // 録画で、とちゅうに別の所へ描いても消えないように
    }

    public void BeginScene()
    {
        _gd.SetRenderTarget(Target);
        _gd.Clear(Color.Black);
    }

    /// <summary>描画先を窓へ拡大して出す (余りは黒)。</summary>
    public void Present(SpriteBatch sb, Action<Matrix>? onWindow = null)
    {
        _gd.SetRenderTarget(null);
        _gd.Clear(Color.Black);
        int bw = _gd.PresentationParameters.BackBufferWidth, bh = _gd.PresentationParameters.BackBufferHeight;
        float k = Math.Min(bw / (float)Gfx.W, bh / (float)Gfx.H);
        int w = (int)(Gfx.W * k), h = (int)(Gfx.H * k);
        sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp);
        sb.Draw(Target, new Rectangle((bw - w) / 2, (bh - h) / 2, w, h), Color.White);
        sb.End();
        onWindow?.Invoke(Matrix.CreateScale(k) * Matrix.CreateTranslation((bw - w) / 2, (bh - h) / 2, 0));
    }

    public void Dispose() => Target.Dispose();
}
