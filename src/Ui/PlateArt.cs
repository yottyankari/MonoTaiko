using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// ネームプレートの上の帯。99.global/nameplate/ の番号のフォルダ (その中に、もう 1 段あってもよい。例「5/twcs」) に、Base.png (なければ 0.png) を入れると、一覧に増える。
/// Anime.aup2 があれば、その上で動かす。番号がない・フォルダがないときは、はじめの帯 (NewPlayerPlate)。
/// </summary>
public sealed class PlateArt : IDisposable
{
    public const string Default = "";       // はじめの帯
    private const int LineH = 4;
    private const int Bottom = 34, Tall = 60;       // ふつうの帯 (338x41) の、いちばん下の見える行 / これより背の高い絵 (384x120 など) は、上に余白があるものとして、下の端を合わせる
    // 称号 (帯の真ん中の、黒い文字。場所と大きさは仮)
    private const float TitleCx = 193, TitleCy = 19, TitleSize = 21, TitleMaxW = 210;
    private static string Root => Path.Combine(Env.Default, "graphics", "99.global", "nameplate");

    private readonly Texture2D _band, _line; private readonly AupAnimation? _anime; private readonly int _lift; private readonly DanBadge? _dan;

    public PlateArt(GameContext ctx, string id, int side, int cardNo)
    {
        var gd = ctx.Gd; _dan = DanBadge.Make(ctx, cardNo);
        string? dir = Dir(id);
        _band = Gfx.LoadTexture(gd, dir != null ? Picture(dir)! : Path.Combine(Root, side == 0 ? "NewPlayerPlate_1P.png" : "NewPlayerPlate_2P.png"));
        _line = EntryScene.MakeBottomLine(gd, _band, LineH);
        bool tall = _band.Height > Tall; if (tall) { _lift = EntryScene.BandBottom - Bottom; EntryScene.BandBottom = Bottom; }
        if (dir != null) _anime = AupAnimation.Load(gd, Path.Combine(dir, "Anime.aup2"));
        if (_anime != null) { _anime.Clip = true; _anime.WideClip = (36, tall ? _anime.Width : 322); }       // 流れる模様は、丸の下から、右端の線の内側まで (背の高い絵は、右にはみ出す飾りも描く)
    }

    /// <summary>帯の絵のファイル (なければ null)。</summary>
    public static string? PictureOf(string dir) => Picture(dir);
    private static string? Picture(string dir) => new[] { "Base.png", "0.png" }.Select(n => Path.Combine(dir, n)).FirstOrDefault(Skin.Exists);
    private static string? Dir(string id) => id == LanMatch.BorrowedPlate ? LanMatch.PlateDir : All().FirstOrDefault(x => x.Id == id).Dir;

    /// <summary>えらべる帯 (はじめの帯のほか)。</summary>
    public static List<(string Id, string Dir)> All()
    {
        var r = new List<(string Id, string Dir)>(); if (!Skin.DirExists(Root)) return r;
        foreach (var d in Skin.GetDirs(Root).Where(d => int.TryParse(Path.GetFileName(d), NumberStyles.None, CultureInfo.InvariantCulture, out _)).OrderBy(d => int.Parse(Path.GetFileName(d), CultureInfo.InvariantCulture)))
        {
            string n = Path.GetFileName(d); if (Picture(d) != null) r.Add((n, d));
            foreach (var s in Skin.GetDirs(d).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) if (Picture(s) != null) r.Add((n + "/" + Path.GetFileName(s), s));
        }
        return r;
    }

    /// <summary>板の画像の左上に合わせて描く。</summary>
    public void Draw(SpriteBatch sb, Vector2 pos, Color c)
    {
        if (_anime == null) sb.Draw(_band, pos - new Vector2(0, _lift), c);       // 動画には、帯の絵も入っている
        else _anime.Draw(sb, pos + new Vector2(0, _band.Height - _anime.Height - _lift), Env.Now % _anime.Duration, c.A / 255f);
        sb.Draw(_line, pos + new Vector2(0, EntryScene.BandBottom - 2), c);       // 帯と、白い部分の間の、黒い線
        _dan?.Draw(sb, pos, c);
    }

    /// <summary>名前と同じ画像に、称号を描く。</summary>
    public static void DrawTitle(GameContext ctx, string title)
    {
        if (title.Length == 0) return;
        float size = TitleSize; var f = ctx.Fonts.Get(FontRole.Main, size); var m = TextDraw.MeasureSpaced(f, title, FontRole.Main);
        while (m.X > TitleMaxW && size > 9) { f = ctx.Fonts.Get(FontRole.Main, --size); m = TextDraw.MeasureSpaced(f, title, FontRole.Main); }
        TextDraw.Spaced(ctx.Sb, f, FontRole.Main, title, new Vector2(MathF.Round(TitleCx - m.X / 2), MathF.Round(TitleCy - m.Y / 2)), Color.Black);
    }

    public void Dispose() { _band.Dispose(); _line.Dispose(); _anime?.Dispose(); _dan?.Dispose(); }
}

/// <summary>カードの PlayerData.json (Saves/番号)。</summary>
public static class PlayerCard
{
    /// <summary>カードの人 (名前がなければ null)。</summary>
    public static SideInfo? Read(int cardNo)
    {
        try
        {
            if (Load(cardNo, out _) is not { } o) return null;
            string S(string k) => o[k] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out string? s) ? s ?? "" : ""; int N(string k) => o[k] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out int n) ? n : 0;
            return S("Name").Length == 0 ? null : new SideInfo(true, S("Name"), Math.Clamp(N("ScoreBoard"), 0, 4), Math.Max(0, N("Chara")), cardNo) { Plate = PlateId(S("Nameplate")), Title = S("Title") };
        }
        catch (Exception e) { Console.WriteLine($"[card] {cardNo} を読めませんでした ({e.Message})"); return null; }
    }
    /// <summary>「default_p1」「default_p2」は、はじめの帯。</summary>
    public static string PlateId(string s) => s.StartsWith("default", StringComparison.Ordinal) ? PlateArt.Default : s;

    private static System.Text.Json.Nodes.JsonObject? Load(int cardNo, out string path)
    {
        path = Path.Combine(Favorites.SavesDir(cardNo), "PlayerData.json");
        return File.Exists(path) ? System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)) as System.Text.Json.Nodes.JsonObject : null;
    }

    /// <summary>名前・称号・帯・キャラだけを書きかえる (ほかの項目は、そのまま)。書けたら true。</summary>
    public static bool Save(SideInfo i)
    {
        try
        {
            if (!i.Card || i.CardNo <= 0 || Load(i.CardNo, out var path) is not { } o) return false;
            o["Name"] = i.Name; o["Title"] = i.Title; o["Chara"] = i.Chara;
            if (i.Plate != PlateArt.Default) o["Nameplate"] = i.Plate; else if (PlateId(o["Nameplate"]?.ToString() ?? "") != PlateArt.Default || o["Nameplate"] == null) o["Nameplate"] = "default_p1";
            var opt = new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            File.WriteAllText(path + ".tmp", o.ToJsonString(opt)); File.Move(path + ".tmp", path, true);       // 書いている途中で止まっても、もとのファイルがこわれないように
            return true;
        }
        catch (Exception e) { Console.WriteLine($"[card] 保存できませんでした ({e.Message})"); return false; }
    }
}
