using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using FontStashSharp;

namespace MonoTaiko;

/// <summary>
/// 選曲画面の曲検索 (F3)。曲名の一部を打つと、当てはまる曲が並ぶ。↑↓ で選んで、Enter で、その曲のあるフォルダが開く。
/// ひらがな・カタカナ、大文字・小文字、全角・半角、すき間と記号の違いは、気にしない。
/// ★・コース・ジャンル・王冠・スコアランク・点数の条件も書ける (SongQuery)。
/// </summary>
public sealed class SongSearch
{
    public sealed record Hit(int Folder, string FolderTitle, SongLibrary.SongInfo Song, string Genre = "", string Chart = "");       // Chart: 条件に当てはまった譜面 (「おに★10」)
    public enum Result { None, Close, Open, Keep, Delete }
    public sealed record Mine(MyFolders.Entry My, int MySide);

    // ---- マイフォルダ: Tab で名前をつけて、いまの条件を取っておく。マイフォルダの上で開いたときは、書きかえる・消す ----
    /// <summary>取っておけるか (カードの人がいる)。</summary>
    public bool CanKeep; public Mine? Editing { get; } public string Text => _text.ToString().Trim(); public string FolderName => _name?.ToString().Trim() ?? "";
    /// <summary>2 人ともカードのとき、Shift を押しながらなら、2P の人のほう。</summary>
    public bool Second { get; private set; }
    private StringBuilder? _name; private bool _sure; private const int NameMax = 24;
    private Result UpdateName(InputState k)
    {
        bool busy = Ime.Use(Left + 24, NameY + 84);
        if (!busy && k.Pressed(Keys.Escape)) { _name = null; return Result.None; }
        if (!busy && Editing != null && k.Pressed(Keys.Delete)) { if (_sure) return Result.Delete; _sure = true; return Result.None; }
        foreach (char c in k.Typed)
        {
            if (c == '\b') { if (_name!.Length > 0) _name.Length -= _name.Length > 1 && char.IsLowSurrogate(_name[^1]) ? 2 : 1; _sure = false; }
            else if (c == '\r') { if (FolderName.Length > 0) return Result.Keep; }
            else if (!char.IsControl(c) && _name!.Length < NameMax) { _name.Append(c); _sure = false; }
        }
        return Result.None;
    }
    private const float NameY = 470;
    private void DrawName(GameContext ctx)
    {
        var sb = ctx.Sb; Gfx.FillBlack(sb, 0.9f); var big = ctx.Fonts.Get(FontRole.Sub, 48); var small = ctx.Fonts.Get(FontRole.Sub, 28);
        big.DrawText(sb, Editing == null ? "マイフォルダの名前" : "マイフォルダを直す", new Vector2(Left, NameY - 80), Color.White);
        sb.Draw(Gfx.Pixel, new Rectangle((int)Left, (int)NameY, (int)Width, 80), Color.White); sb.Draw(Gfx.Pixel, new Rectangle((int)Left + 4, (int)NameY + 4, (int)Width - 8, 72), new Color(30, 30, 30));
        string s = _name!.ToString(); float w = s.Length > 0 ? big.MeasureString(s).X : 0; if (s.Length > 0) big.DrawText(sb, s, new Vector2(Left + 24, NameY + 14), Color.White);
        if ((Env.Now - _openAt) % 1.0 < 0.5) sb.Draw(Gfx.Pixel, new Rectangle((int)(Left + 28 + w), (int)NameY + 14, 4, 52), Color.White);
        small.DrawText(sb, $"条件: {Text}   ({_hits.Count} 曲)", new Vector2(Left, NameY + 104), Weak);
        small.DrawText(sb, _sure ? "もう一度 Delete を押すと、このフォルダを消します (曲は消えません)" : Editing == null ? "Enter 決定    Esc もどる" : "Enter 決定    Delete フォルダを消す    Esc もどる", new Vector2(Left, NameY + 150), _sure ? Selected : Color.White);
    }

    /// <summary>条件に合う曲 (マイフォルダの中身)。</summary>
    public static List<SongLibrary.SongInfo> Find(IEnumerable<(int Index, string Title, string Dir, string Genre)> folders, IEnumerable<PlayRecords?> records, string text)
    { var s = new SongSearch(folders, records, null); s._text.Append(text); s.Find(sort: false); return s._hits.ConvertAll(h => h.Song); }

    private const int Rows = 9, MaxLength = 100;                              // 一度に見える数 (このへんの大きさは、すべて仮)
    private const float Left = 300, Width = 1320, BoxY = 200, ListY = 330, Pitch = 72;
    private static readonly Color Selected = new(255, 214, 64), Weak = new(170, 170, 170);

    private readonly List<(string Key, Hit Hit)> _all = new(); private List<Hit> _hits = new();
    private readonly StringBuilder _text = new(); private int _sel, _top; private readonly double _openAt = Env.Now;
    public Hit? Picked { get; private set; }
    private readonly PlayRecords[] _records;       // カードの人の記録 (ゲストだけなら、空)
    private (int, int, int)[] RecordOf(string file, int course) => _records.Length == 0 ? new[] { (0, -1, 0) } : Array.ConvertAll(_records, r => (r.Crown(file, course), r.Rank(file, course), r.Score(file, course)));

    public SongSearch(IEnumerable<(int Index, string Title, string Dir, string Genre)> folders, IEnumerable<PlayRecords?> records, Mine? editing)
    {
        Editing = editing;
        _records = records.OfType<PlayRecords>().ToArray();
        foreach (var (i, title, dir, genre) in folders)
            foreach (var s in SongLibrary.Songs(dir)) if (!Rewards.Hides(s)) _all.Add((Simple(s.Title), new Hit(i, title, s, genre)));
        if (editing != null) { _text.Append(editing.My.Query); Find(); }
    }

    private static string Simple(string s)
    {
        var b = new StringBuilder();
        foreach (char c in s.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
            if (c is >= 'ァ' and <= 'ヶ') b.Append((char)(c - 0x60)); else if (char.IsLetterOrDigit(c) || c == 'ー') b.Append(c);
        return b.Length > 0 ? b.ToString() : s.Normalize(NormalizationForm.FormKC).Trim();       // 記号だけの曲名は、そのまま
    }

    private void Find(bool sort = true)
    {
        _sel = _top = 0; var query = new SongQuery(_text.ToString()); string q = Simple(query.Title); var from = _all;
        if (query.HasFilter) from = _all.Select(x => (x.Key, x.Hit, M: query.Match(x.Hit.Song.Levels, x.Hit.Genre, x.Hit.FolderTitle, c => RecordOf(x.Hit.Song.File, c)))).Where(x => x.M.Course >= 0).Select(x => (x.Key, x.Hit with { Chart = query.Label(x.Hit.Song.Levels, x.M.Course, x.M.Score) })).ToList();
        _hits = q.Length == 0 && !query.HasFilter ? new() : from.Where(x => x.Key.Contains(q, StringComparison.Ordinal)).OrderBy(x => !sort ? 0 : x.Key == q ? 0 : x.Key.StartsWith(q, StringComparison.Ordinal) ? 1 : 2).Select(x => x.Hit).ToList();
    }

    public Result Update(InputState k)
    {
        if (_name != null) return UpdateName(k);
        bool busy = Ime.Use(Left + 24, BoxY + 84);       // 変換中は、Esc や矢印を使わない
        if (!busy && (k.Pressed(Keys.Escape) || k.Pressed(Keys.F3))) return Result.Close;
        bool changed = false, enter = false;
        foreach (char c in k.Typed)          // Enter は、文字として来たものだけ (変換を決める Enter では、曲を決めない)
        {
            if (c == '\b') { if (_text.Length > 0) { int n = _text.Length > 1 && char.IsLowSurrogate(_text[^1]) ? 2 : 1; _text.Length -= n; changed = true; } }
            else if (c == InputState.Copy) Clip.Set(_text.ToString());
            else if (c == '\r') enter = true;
            else if (!char.IsControl(c) && _text.Length < MaxLength) { _text.Append(c); changed = true; }
        }
        if (changed) Find();
        if (busy || _hits.Count == 0) return Result.None;
        if (CanKeep && k.Pressed(Keys.Tab)) { _name = new StringBuilder(Editing?.My.Name ?? (Text.Length > NameMax ? Text[..NameMax] : Text)); _sure = false; Second = k.IsDown(Keys.LeftShift) || k.IsDown(Keys.RightShift); return Result.None; }
        int move = k.Pressed(Keys.Up) ? -1 : k.Pressed(Keys.Down) ? 1 : k.Pressed(Keys.PageUp) ? -Rows : k.Pressed(Keys.PageDown) ? Rows : 0;
        if (Math.Abs(move) == 1) _sel = (_sel + move + _hits.Count) % _hits.Count; else _sel = Math.Clamp(_sel + move, 0, _hits.Count - 1);
        _top = Math.Clamp(_top, Math.Max(0, _sel - Rows + 1), _sel);
        if (!enter) return Result.None;
        Picked = _hits[_sel]; return Result.Open;
    }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; Gfx.Begin(sb); Gfx.FillBlack(sb, 0.75f);
        var big = ctx.Fonts.Get(FontRole.Sub, 48); var mid = ctx.Fonts.Get(FontRole.Sub, 40); var small = ctx.Fonts.Get(FontRole.Sub, 28);
        big.DrawText(sb, "曲をさがす", new Vector2(Left, BoxY - 80), Color.White);
        sb.Draw(Gfx.Pixel, new Rectangle((int)Left, (int)BoxY, (int)Width, 80), Color.White); sb.Draw(Gfx.Pixel, new Rectangle((int)Left + 4, (int)BoxY + 4, (int)Width - 8, 72), new Color(30, 30, 30));
        string s = _text.ToString(); float w = s.Length > 0 ? big.MeasureString(s).X : 0, fit = Math.Min(1, (Width - 60) / Math.Max(1, w));
        if (s.Length > 0) big.DrawText(sb, s, new Vector2(Left + 24, BoxY + 14), Color.White, scale: new Vector2(fit, 1));
        else mid.DrawText(sb, "曲名か条件を入力してください  (例: ★10 おに ナムコ)", new Vector2(Left + 40, BoxY + 18), new Color(120, 120, 120));
        if ((Env.Now - _openAt) % 1.0 < 0.5) sb.Draw(Gfx.Pixel, new Rectangle((int)(Left + 28 + w * fit), (int)BoxY + 14, 4, 52), Color.White);
        for (int i = 0; i < Rows && _top + i < _hits.Count; i++)
        {
            var h = _hits[_top + i]; bool on = _top + i == _sel; float y = ListY + i * Pitch;
            if (on) sb.Draw(Gfx.Pixel, new Rectangle((int)Left, (int)y - 6, (int)Width, (int)Pitch - 6), Color.White * 0.15f);
            float tw = mid.MeasureString(h.Song.Title).X;
            mid.DrawText(sb, h.Song.Title, new Vector2(Left + 24, y + 6), on ? Selected : Color.White, scale: new Vector2(Math.Min(1, (h.Chart.Length > 0 ? 730 : 900) / Math.Max(1, tw)), 1));
            if (h.Chart.Length > 0) small.DrawText(sb, h.Chart, new Vector2(Left + 775, y + 14), on ? Selected : Color.White);
            float fw = small.MeasureString(h.FolderTitle).X, fk = Math.Min(1, (h.Chart.Length > 8 ? 270 : 340) / Math.Max(1, fw));
            small.DrawText(sb, h.FolderTitle, new Vector2(Left + Width - 24 - fw * fk, y + 14), Weak, scale: new Vector2(fk, 1));
        }
        string note = s.Length == 0 ? "" : _hits.Count == 0 ? "見つかりませんでした" : $"{_sel + 1} / {_hits.Count} 曲";
        small.DrawText(sb, note, new Vector2(Left, ListY + Rows * Pitch + 6), Color.White);
        string help = "↑↓ 選ぶ    Enter 決定    " + (CanKeep && _hits.Count > 0 ? "Tab マイフォルダにする    " : "") + "F3 / Esc 閉じる";
        small.DrawText(sb, help, new Vector2(Left + Width - small.MeasureString(help).X, ListY + Rows * Pitch + 6), Weak);
        if (_name != null) DrawName(ctx);
        sb.End();
    }

}
