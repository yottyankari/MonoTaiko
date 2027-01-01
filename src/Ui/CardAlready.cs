using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// もう使っているカードを、もう一度読んだときの知らせ (Entry)。箱の出かた・消えかたは、「通信に成功しました」(CardLoad) と同じ。
/// 参考の映像がないので、文言・たこ焼きと汗の場所と動き・時間は、すべて仮。音は出さない (仮)。
/// </summary>
public sealed class CardAlready : IDisposable
{
    private const string Text = "このカードは もう読み込んでいます";
    private const double HoldSec = 2.0, OutSec = 0.1, ClearSec = 0.25, SweatSec = 0.15, ShakeSec = 0.1;
    private static readonly Vector2 Takoyaki = new(962, 617), Sweat = new(232, -52);       // たこ焼きの真ん中 / そこから、右の汗の真ん中まで (左は、左右対称)
    private const float Shake = 3;

    private readonly Texture2D? _box, _tako; private readonly Texture2D?[] _sweat = new Texture2D?[2]; private readonly RenderTarget2D _text; private readonly double _t0;

    /// <summary>描画の途中で呼ばないこと (描画先を切り替えるため)。</summary>
    public CardAlready(GameContext ctx, double now)
    {
        _t0 = now; string dir = Path.Combine(Env.Default, "graphics", "01.entry", "card", "card_load", "error");
        Texture2D? T(string n) { string p = Path.Combine(dir, n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
        _box = T("box"); _tako = T("takoyaki"); _sweat[0] = T("sweat_0"); _sweat[1] = T("sweat_1"); _text = CardLoad.TitleText(ctx, Text);
    }

    public bool Finished(double now) => now - _t0 >= HoldSec + OutSec + ClearSec;

    /// <summary>sb は、Gfx.Begin 済みであること。</summary>
    public void Draw(SpriteBatch sb, double now)
    {
        double s = now - _t0; float dim = 0.5f * (float)Math.Clamp(Math.Min(s / OutSec, 1 - (s - HoldSec - OutSec) / ClearSec), 0, 1);
        sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.Black * dim);
        float all = 1 - (float)Math.Clamp((s - HoldSec) / OutSec, 0, 1); if (all <= 0) return;
        CardLoad.DrawOpening(sb, _box, _text, s, all);
        if (s < CardLoad.ScaleSec) return;
        float dy = (int)(s / ShakeSec) % 2 == 0 ? 0 : -Shake; var tint = Color.White * (all * CardLoad.BoxAlpha(s));       // 箱と一緒に、フェードで出る
        if (_tako != null) sb.Draw(_tako, Takoyaki + new Vector2(-_tako.Width / 2f, dy - _tako.Height / 2f), tint);
        if (_sweat[(int)(s / SweatSec) % 2] is not { } w) return;
        for (int i = -1; i <= 1; i += 2) sb.Draw(w, Takoyaki + new Vector2(Sweat.X * i, Sweat.Y), null, tint, 0, new Vector2(w.Width / 2f, w.Height / 2f), 1, i < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
    }

    public void Dispose() { _box?.Dispose(); _tako?.Dispose(); foreach (var t in _sweat) t?.Dispose(); _text.Dispose(); }
}
