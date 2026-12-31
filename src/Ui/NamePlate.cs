using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 1 人分のネームプレート: 板・称号の帯 (カードの人だけ)・1P / 2P の丸・名前。選曲画面と演奏画面で使う。
/// 作るときに名前を画像にするので、描画の外で作ること。
/// </summary>
public sealed class NamePlate : IDisposable
{
    private static readonly Vector2 TextOffset = new(160 + 17 - 9, 36 + 1), CircleOffset = new(8, 0);       // 板の左上から
    public const float NameWidth = 230;       // 名前が入る幅 (長い名前は、文字を小さくする)
    private const float TextSize = 30, TextOutline = 3f, TitledTextScale = 0.85f, TitledTextDownPx = 15f, NameDx = 25;

    private readonly Texture2D _base, _circle; private readonly PlateArt? _band; private readonly RenderTarget2D _name;

    /// <param name="side">0 = 左側、1 = 右側。</param>
    /// <param name="two">2 人プレイか (右側の丸が、2P になる)。</param>
    public NamePlate(GameContext ctx, SideInfo info, int side, bool two)
    {
        string np = Path.Combine(Env.Default, "graphics", "99.global", "nameplate");
        _base = Gfx.LoadTexture(ctx.Gd, Path.Combine(np, "NamePlate_Base.png"));
        _circle = Gfx.LoadTexture(ctx.Gd, Path.Combine(np, side == 0 ? "1P_Left.png" : two ? "2P_Right.png" : "1P_Right.png"));
        if (info.Card) _band = new PlateArt(ctx, info.Plate, side, info.CardNo);
        _name = RenderName(ctx, info.Name, info.Card, info.Title, info.Card && DanBadge.Has(info.CardNo));
    }

    private RenderTarget2D RenderName(GameContext ctx, string name, bool titled, string title, bool dan)
    {
        var gd = ctx.Gd;
        var rt = new RenderTarget2D(gd, _base.Width, _base.Height);
        gd.SetRenderTarget(rt);
        gd.Clear(Color.Transparent);
        ctx.Sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        var c = TextOffset + new Vector2(NameDx, titled ? TitledTextDownPx : 0); if (dan) c.X = DanBadge.NameCx;
        PlayerNames.DrawOnPlate(ctx, name, c, titled ? TextSize * TitledTextScale : TextSize, TextOutline, dan ? DanBadge.NameWidth : NameWidth);
        if (titled) PlateArt.DrawTitle(ctx, title);
        ctx.Sb.End();
        gd.SetRenderTarget(null);
        return rt;
    }

    /// <param name="pos">板の画像の左上。</param>
    public void Draw(SpriteBatch sb, Vector2 pos)
    {
        sb.Draw(_base, pos, Color.White);
        _band?.Draw(sb, pos, Color.White);
        sb.Draw(_circle, pos + CircleOffset, Color.White);
        sb.Draw(_name, pos, Color.White);
    }

    public void Dispose() { _base.Dispose(); _circle.Dispose(); _band?.Dispose(); _name.Dispose(); }
}
