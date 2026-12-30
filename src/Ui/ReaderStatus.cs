using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 画面の右上の「1プレイ ○曲」の札と、IC カード / QR コードの「OK / NG」。タイトルの参考画像 (1920x1080) に合わせた位置。
/// 画像は 99.global/{bg, Bana, QR, NG_Bana, NG_QR}.png。使える = 明るい絵 + 黒の「OK」/ 使えない = 暗い絵 + 白の「NG」。
/// </summary>
public sealed class ReaderStatus : IDisposable
{
    // 札 (bg.png 240x64) の左上 / 札の中の 2 行の文字の中心 / IC・QR (97x91) の左上 / 「OK・NG」の文字の中心の高さ
    private static readonly Vector2 PlatePos = new(1200, 45);
    private static readonly Vector2 PlateTextCenter = new(1319, 78.25f);
    private static readonly Vector2 IcPos = new(1465, 46), QrPos = new(1575, 46);
    private const float StatusTextY = 119.5f;

    private readonly Texture2D? _plate, _ic, _icNg, _qr, _qrNg;

    /// <summary>1 プレイで遊べる曲数 (札の「○曲」)。</summary>
    public int SongsPerPlay { get; set; } = 3;
    public bool IcOk { get; set; } = true;
    public bool QrOk { get; set; } = true;

    public ReaderStatus(GraphicsDevice gd)
    {
        string dir = Path.Combine(Env.Default, "graphics", "99.global");
        Texture2D? Load(string f)
        {
            string p = Path.Combine(dir, f);
            if (Skin.Exists(p)) return Gfx.LoadTexture(gd, p);
            Console.WriteLine($"[ReaderStatus] 画像がありません: {p}");
            return null;
        }
        _plate = Load("bg.png");
        _ic = Load("Bana.png"); _icNg = Load("NG_Bana.png");
        _qr = Load("QR.png"); _qrNg = Load("NG_QR.png");
    }

    /// <param name="ic">IC カードも出すか (false なら QR だけ。選曲画面など)。</param>
    public void Draw(GameContext ctx, bool ic = true, float alpha = 1f, bool plate = true)
    {
        if (alpha <= 0.002f) return;
        var sb = ctx.Sb;
        Gfx.Begin(sb);
        if (plate && _plate != null) sb.Draw(_plate, PlatePos, Color.White * alpha);
        if (ic) DrawIcon(sb, IcOk ? _ic : _icNg, IcPos, alpha);
        DrawIcon(sb, QrOk ? _qr : _qrNg, QrPos, alpha);
        sb.End();

        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);   // FontStashSharp の文字は乗算済みアルファ
        var f = ctx.Fonts.Get(FontRole.Sub, 24f);
        var black = Color.Black * alpha;
        if (plate)
        {
        DrawCentered(sb, f, "１ プレイ", PlateTextCenter + new Vector2(0, -14.5f), black);
        DrawCentered(sb, f, $"{FullWidth(SongsPerPlay)} 曲", PlateTextCenter + new Vector2(0, 13.5f), black);
        }
        var s = ctx.Fonts.Get(FontRole.Sub, 25);
        if (ic) DrawCentered(sb, s, IcOk ? "OK" : "NG", new Vector2(IcPos.X + 47f, StatusTextY), (IcOk ? Color.Black : Color.White) * alpha);
        DrawCentered(sb, s, QrOk ? "OK" : "NG", new Vector2(QrPos.X + 47f, StatusTextY), (QrOk ? Color.Black : Color.White) * alpha);
        sb.End();
    }

    /// <summary>数字を全角にする (3 → ３)。</summary>
    private static string FullWidth(int n)
    {
        var s = n.ToString().ToCharArray();
        for (int i = 0; i < s.Length; i++) if (s[i] >= '0' && s[i] <= '9') s[i] = (char)(s[i] + 0xFEE0);
        return new string(s);
    }

    private static void DrawIcon(SpriteBatch sb, Texture2D? tex, Vector2 pos, float alpha)
    {
        if (tex != null) sb.Draw(tex, pos, Color.White * alpha);
    }

    private static void DrawCentered(SpriteBatch sb, FontStashSharp.SpriteFontBase font, string text, Vector2 center, Color color)
    {
        var size = TextDraw.MeasureSpaced(font, text, FontRole.Sub);
        TextDraw.Spaced(sb, font, FontRole.Sub, text, center - size / 2f, color);
    }

    public void Dispose()
    {
        foreach (var t in new[] { _plate, _ic, _icNg, _qr, _qrNg }) t?.Dispose();
    }
}
