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
/// </summary>
public sealed class SongSearch
{
    public sealed record Hit(int Folder, string FolderTitle, SongLibrary.SongInfo Song);
    public enum Result { None, Close, Open }

    private const int Rows = 9;                              // 一度に見える数 (このへんの大きさは、すべて仮)
    private const float Left = 300, Width = 1320, BoxY = 200, ListY = 330, Pitch = 72;
    private static readonly Color Selected = new(255, 214, 64), Weak = new(170, 170, 170);

    private readonly List<(string Key, Hit Hit)> _all = new(); private List<Hit> _hits = new();
    private readonly StringBuilder _text = new(); private int _sel, _top; private readonly double _openAt = Env.Now;
    public Hit? Picked { get; private set; }

    public SongSearch(IEnumerable<(int Index, string Title, string Dir)> folders)
    {
        foreach (var (i, title, dir) in folders)
            foreach (var s in SongLibrary.Songs(dir)) if (!Rewards.Hides(s)) _all.Add((Simple(s.Title), new Hit(i, title, s)));
    }

    private static string Simple(string s)
    {
        var b = new StringBuilder();
        foreach (char c in s.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
            if (c is >= 'ァ' and <= 'ヶ') b.Append((char)(c - 0x60)); else if (char.IsLetterOrDigit(c) || c == 'ー') b.Append(c);
        return b.Length > 0 ? b.ToString() : s.Normalize(NormalizationForm.FormKC).Trim();       // 記号だけの曲名は、そのまま
    }

    private void Find()
    {
        _sel = _top = 0; string q = Simple(_text.ToString());
        _hits = q.Length == 0 ? new() : _all.Where(x => x.Key.Contains(q, StringComparison.Ordinal)).OrderBy(x => x.Key == q ? 0 : x.Key.StartsWith(q, StringComparison.Ordinal) ? 1 : 2).Select(x => x.Hit).ToList();
    }

    public Result Update(InputState k)
    {
        bool busy = Ime.Use(Left + 24, BoxY + 84);       // 変換中は、Esc や矢印を使わない
        if (!busy && (k.Pressed(Keys.Escape) || k.Pressed(Keys.F3))) return Result.Close;
        bool changed = false, enter = false;
        foreach (char c in k.Typed)          // Enter は、文字として来たものだけ (変換を決める Enter では、曲を決めない)
        {
            if (c == '\b') { if (_text.Length > 0) { int n = _text.Length > 1 && char.IsLowSurrogate(_text[^1]) ? 2 : 1; _text.Length -= n; changed = true; } }
            else if (c == InputState.Copy) Clip.Set(_text.ToString());
            else if (c == '\r') enter = true;
            else if (!char.IsControl(c) && _text.Length < 40) { _text.Append(c); changed = true; }
        }
        if (changed) Find();
        if (busy || _hits.Count == 0) return Result.None;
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
        else mid.DrawText(sb, "曲名を入力してください", new Vector2(Left + 40, BoxY + 18), new Color(120, 120, 120));
        if ((Env.Now - _openAt) % 1.0 < 0.5) sb.Draw(Gfx.Pixel, new Rectangle((int)(Left + 28 + w * fit), (int)BoxY + 14, 4, 52), Color.White);
        for (int i = 0; i < Rows && _top + i < _hits.Count; i++)
        {
            var h = _hits[_top + i]; bool on = _top + i == _sel; float y = ListY + i * Pitch;
            if (on) sb.Draw(Gfx.Pixel, new Rectangle((int)Left, (int)y - 6, (int)Width, (int)Pitch - 6), Color.White * 0.15f);
            float tw = mid.MeasureString(h.Song.Title).X;
            mid.DrawText(sb, h.Song.Title, new Vector2(Left + 24, y + 6), on ? Selected : Color.White, scale: new Vector2(Math.Min(1, 900 / Math.Max(1, tw)), 1));
            float fw = small.MeasureString(h.FolderTitle).X, fk = Math.Min(1, 340 / Math.Max(1, fw));
            small.DrawText(sb, h.FolderTitle, new Vector2(Left + Width - 24 - fw * fk, y + 14), Weak, scale: new Vector2(fk, 1));
        }
        string note = s.Length == 0 ? "" : _hits.Count == 0 ? "見つかりませんでした" : $"{_sel + 1} / {_hits.Count} 曲";
        small.DrawText(sb, note, new Vector2(Left, ListY + Rows * Pitch + 6), Color.White);
        const string help = "↑↓ 選ぶ    Enter 決定    F3 / Esc 閉じる";
        small.DrawText(sb, help, new Vector2(Left + Width - small.MeasureString(help).X, ListY + Rows * Pitch + 6), Weak);
        sb.End();
    }

}
