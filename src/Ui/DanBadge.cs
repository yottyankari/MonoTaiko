using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// ネームプレートの左下の段位。段位道場で合格した、いちばん上の段位を出す (創作と外伝は出さない)。
/// 輪は合格の印 (白 = Silver・金 = Gold・虹 = Rainbow)、金合格は金の文字。文字の大きさと色は仮。
/// </summary>
public sealed class DanBadge : IDisposable
{
    private static readonly string[] Names = { "五級", "四級", "三級", "二級", "一級", "初段", "二段", "三段", "四段", "五段", "六段", "七段", "八段", "九段", "十段", "玄人", "名人", "超人", "達人" };
    /// <summary>段位があるときの、名前の真ん中と幅 (板の左上から)。</summary>
    public const float NameCx = 240, NameWidth = 150;
    private const float Cx = 116, Cy = 54, TextSize = 25, Edge = 2.2f;
    private static readonly BlendState Inside = new() { ColorSourceBlend = Blend.DestinationAlpha, ColorDestinationBlend = Blend.Zero, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };       // もう描いてある所だけに描く
    // 開発用: MT_DANBADGE="14|6" (段位の番号|合格の印) で、カードの人の段位を、これだったことにする
    private static readonly string[]? Dev = Environment.GetEnvironmentVariable("MT_DANBADGE")?.Split('|');

    private readonly RenderTarget2D _image;

    private static (int Plate, int Mark) Of(int cardNo) => Dev is { Length: 2 } ? (int.Parse(Dev[0]), int.Parse(Dev[1])) : cardNo > 0 ? new DanRecords(cardNo).Best() : (-1, 0);
    public static bool Has(int cardNo) => Of(cardNo).Plate >= 0;

    /// <summary>合格した段位がなければ null。描画の外で作ること。</summary>
    public static DanBadge? Make(GameContext ctx, int cardNo) => Of(cardNo) is { Plate: >= 0 } b && b.Plate < Names.Length ? new DanBadge(ctx, b.Plate, b.Mark) : null;

    private DanBadge(GameContext ctx, int plate, int mark)
    {
        string dir = Path.Combine(Env.Default, "graphics", "99.global", "nameplate"); var gd = ctx.Gd; var sb = ctx.Sb;
        using var back = Gfx.LoadTexture(gd, Path.Combine(dir, "dan_rankbg.png")); using var gold = Gfx.LoadTexture(gd, Path.Combine(dir, "Text_overlay.png"));
        using var ring = Gfx.LoadTexture(gd, Path.Combine(dir, ((mark - 1) % 3) switch { 1 => "Gold.png", 2 => "Rainbow.png", _ => "Silver.png" }));
        var f = ctx.Fonts.Get(FontRole.Main, TextSize); var m = TextDraw.MeasureSpaced(f, Names[plate], FontRole.Main); var at = new Vector2(MathF.Round(Cx - m.X / 2), MathF.Round(Cy - m.Y / 2));

        using var fill = new RenderTarget2D(gd, back.Width, back.Height);       // 文字の中身だけ。金合格は、金の模様を重ねる
        gd.SetRenderTarget(fill); gd.Clear(Color.Transparent);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp); TextDraw.Spaced(sb, f, FontRole.Main, Names[plate], at, Color.White); sb.End();
        if (mark >= 4) { sb.Begin(SpriteSortMode.Deferred, Inside, SamplerState.LinearClamp); sb.Draw(gold, new Rectangle((int)Cx - 40, (int)Cy - gold.Height / 2 - 2, 80, gold.Height + 4), Color.White); sb.End(); }

        _image = new RenderTarget2D(gd, back.Width, back.Height);
        gd.SetRenderTarget(_image); gd.Clear(Color.Transparent);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        sb.Draw(back, Vector2.Zero, Color.White); sb.Draw(ring, new Vector2(MathF.Round(Cx - ring.Width / 2f), MathF.Round(Cy - ring.Height / 2f)), Color.White);
        TextDraw.OutlinedSpaced(sb, f, FontRole.Main, Names[plate], at, Color.Black, Color.Black, Edge); sb.Draw(fill, Vector2.Zero, Color.White);
        sb.End(); gd.SetRenderTarget(null);
    }

    /// <summary>板の画像の左上に合わせて描く。</summary>
    public void Draw(SpriteBatch sb, Vector2 pos, Color c) => sb.Draw(_image, pos, c);
    public void Dispose() => _image.Dispose();
}
