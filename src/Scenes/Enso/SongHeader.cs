using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 右上の曲名と、その下の「ジャンル」⇔「○曲目 / ○曲」。
/// 入れかわりの時間は Genre.aup2、場所と文字の大きさは参考の画面から。ジャンルの色は、選曲のバーの色。
/// </summary>
public sealed class SongHeader : IDisposable
{
    private const float TitleRight = 1868.5f, TitleY = 66, TitleSize = 52, TitleKatakana = 0.925f, TitleHiragana = 0.95f, TitleEdge = 7, TitleMax = 994;      // 縁の右の端 / 真ん中の高さ。TitleKatakana: 間隔 (カタカナは、あまり詰めない)。TitleMax (仮): これより長い曲名は、横に縮める
    private const int ShortTitle = 5; private const float GenreX = 147;       // この文字数までの曲名は、右揃えではなく、ジャンルの文字の真ん中 (プレートの左から GenreX) に合わせる
    private const float PlateX = 1586, PlateY = 100, PlateTextY = 20, PlateTextSize = 21.25f, PlateEdge = 3;
    private const float SongNoX = 86, SongTotalX = 227;                                                       // 「○曲目」「○曲」の真ん中 (プレートの左から)
    // Genre.aup2 (コマ): ジャンル 0〜89 そのまま、90〜104 消える / 曲数 103〜117 出る、118〜207 そのまま、208〜222 消える / ジャンル 221〜235 出る → くり返し
    private const int Loop = 236, GenreOut = 90, CountIn = 103, CountOut = 208, GenreIn = 221, FadeFrames = 15;

    private static readonly Dictionary<string, Color> Colors = new()
    {
        ["0"] = new(230, 224, 216), ["1"] = new(66, 192, 209), ["2"] = new(254, 192, 0), ["3"] = new(255, 144, 210), ["4"] = new(204, 207, 222),
        ["5"] = new(203, 138, 232), ["6"] = new(27, 199, 57), ["7"] = new(253, 112, 37), ["8"] = new(199, 192, 0),
    };

    private readonly RenderTarget2D _title, _genre, _count; private readonly Rectangle _ink; private readonly bool _short; private double _from = double.NaN;       // _ink: 曲名の、見えているところ

    public SongHeader(GameContext ctx, string title, string genre, int songNo, int songs)
    {
        var sb = ctx.Sb;
        _title = MakeTitle(ctx, title);
        _ink = Ink(_title); _short = new System.Globalization.StringInfo(title.Trim()).LengthInTextElements <= ShortTitle;
        _genre = Plate("Genre.png", Colors.GetValueOrDefault(SongLibrary.GenreNumber(genre), Colors["0"]), (genre, GenreX));
        _count = songs == LanMatch.NoCount ? Plate("Song.png", Color.White, ($"{songNo} 曲目", (SongNoX + SongTotalX) / 2)) : Plate("Song.png", Color.White, ($"{songNo} 曲目", SongNoX), ($"{songs} 曲", SongTotalX));

        RenderTarget2D Plate(string file, Color color, params (string Text, float X)[] texts)
        {
            string path = Path.Combine(Env.Default, "graphics", "04.ensogame", file); using var tex = Skin.Exists(path) ? Gfx.LoadTexture(ctx.Gd, path) : null;
            return Make(ctx, 296, 40, () =>
            {
                if (tex != null) sb.Draw(tex, Vector2.Zero, color);
                foreach (var (text, x) in texts)
                {
                    float px = PlateTextSize; var f = ctx.Fonts.Get(FontRole.Sub, px); var s = TextDraw.MeasureSpaced(f, text, FontRole.Sub);
                    while (s.X > 270 && px > 10) { f = ctx.Fonts.Get(FontRole.Sub, --px); s = TextDraw.MeasureSpaced(f, text, FontRole.Sub); }       // 仮: 長いジャンル名は、小さくする
                    TextDraw.OutlinedSpaced(sb, f, FontRole.Sub, text, new Vector2(x, PlateTextY) - s / 2, Color.White, Color.Black, PlateEdge * px / PlateTextSize);
                }
            });
        }
    }

    /// <summary>縁つきの曲名を、1 枚の画像にする。</summary>
    public static RenderTarget2D MakeTitle(GameContext ctx, string title)
    {
        var sb = ctx.Sb;
        var font = ctx.Fonts.Get(FontRole.Main, TitleSize); float Step(char c) => font.MeasureString(c.ToString()).X * (c is >= (char)0x30A0 and <= (char)0x30FF or '〆' ? TitleKatakana : c is >= (char)0x3040 and <= (char)0x309F ? TitleHiragana : 1);
        float width = 0; foreach (char c in title) width += Step(c);
        float top = 60 - font.MeasureString(title).Y / 2;
        var rt = Make(ctx, (int)Math.Ceiling(width + TitleEdge * 2 + 40), 120, () =>
        {
            for (int pass = 0; pass < 2; pass++)        // 縁を全部描いてから、文字
            {
                float x = TitleEdge + 12;
                foreach (char c in title) { TextDraw.Outlined(sb, font, c.ToString(), new Vector2(x, top), pass == 0 ? Color.Black : Color.White, pass == 0 ? Color.Black : Color.Transparent, TitleEdge); x += Step(c); }
            }
        });
        FillPinholes(rt); return rt;
    }

    // となり合う文字の縁のあいだに残った、小さな穴をふさぐ (うしろの背景が、点になって透けるため)。「で」の輪のような、大きな穴は残す
    private const int PinholePx = 30;       // 仮: これより小さい穴だけ
    private static void FillPinholes(RenderTarget2D rt)
    {
        int w = rt.Width, h = rt.Height; var px = new Color[w * h]; rt.GetData(px);
        var seen = new bool[px.Length]; var area = new List<int>(); bool changed = false;
        for (int s = 0; s < px.Length; s++)
        {
            if (seen[s] || px[s].A >= 252) continue;
            area.Clear(); area.Add(s); seen[s] = true; bool outside = false;
            for (int k = 0; k < area.Count; k++)
            {
                int i = area[k], x = i % w, y = i / w;
                if (x == 0 || y == 0 || x == w - 1 || y == h - 1) { outside = true; continue; }
                Go(i - 1); Go(i + 1); Go(i - w); Go(i + w);
            }
            if (outside || area.Count > PinholePx) continue;
            foreach (int i in area) px[i].A = 255;       // 乗算済みの絵なので、濃さだけ上げると、黒の上に置いたのと同じになる
            changed = true;
        }
        if (changed) rt.SetData(px);
        void Go(int i) { if (!seen[i] && px[i].A < 252) { seen[i] = true; area.Add(i); } }
    }

    // 縁を重ねた文字を、そのまま薄くすると濃さがそろわないので、先に 1 枚の絵にしておく
    private static RenderTarget2D Make(GameContext ctx, int w, int h, Action draw)
    {
        var rt = new RenderTarget2D(ctx.Gd, Math.Clamp(w, 1, 4096), h);
        ctx.Gd.SetRenderTarget(rt); ctx.Gd.Clear(Color.Transparent);
        ctx.Sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp); draw(); ctx.Sb.End();
        ctx.Gd.SetRenderTarget(null); return rt;
    }

    // 左右の、何もないところを除いた範囲
    private static Rectangle Ink(RenderTarget2D rt)
    {
        var px = new Color[rt.Width * rt.Height]; rt.GetData(px); int l = rt.Width, r = -1;
        for (int i = 0; i < px.Length; i++) if (px[i].A > 100) { l = Math.Min(l, i % rt.Width); r = Math.Max(r, i % rt.Width); }
        return r < l ? new Rectangle(0, 0, 1, rt.Height) : new Rectangle(l, 0, r - l + 1, rt.Height);
    }

    /// <summary>縁つきの曲名の絵 (段位道場で、レーンの真ん中にも出す)。</summary>
    public Texture2D Title => _title;
    /// <param name="dx">ふだんの場所 (右上) からのずれ。</param>
    public void Draw(SpriteBatch sb, double now, float dx = 0, float dy = 0)
    {
        if (double.IsNaN(_from)) _from = now;
        int f = (int)((now - _from) * 60) % Loop;
        float count = Math.Min(Ramp(f - CountIn), 1 - Ramp(f - CountOut)), genre = Math.Max(1 - Ramp(f - GenreOut), Ramp(f - GenreIn));
        if (genre > 0) sb.Draw(_genre, new Vector2(PlateX + dx, PlateY + dy), Color.White * genre);
        if (count > 0) sb.Draw(_count, new Vector2(PlateX + dx, PlateY + dy), Color.White * count);
        float w = Math.Min(_ink.Width, TitleMax), k = w / _ink.Width;       // 長い曲名は、横につぶさず、全体を小さくする (参考の画面から)
        float left = TitleRight - w; if (_short) left = Math.Min(left, PlateX + GenreX - w / 2);
        sb.Draw(_title, new Vector2(left + dx, TitleY + dy), _ink, Color.White, 0, new Vector2(0, 60), k, SpriteEffects.None, 0);
        static float Ramp(int k) => Math.Clamp(k / (float)(FadeFrames - 1), 0, 1);
    }

    public void Dispose() { _title.Dispose(); _genre.Dispose(); _count.Dispose(); }
}
