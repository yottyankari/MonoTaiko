using System;
using System.Collections.Generic;
using System.Linq;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// 選曲画面のリプレイの窓 (F7)。左に一覧、右に、えらんだ 1 回の成績と、叩いたずれのグラフ・苦手なところ。
/// ↑↓ (フチ) でえらんで、Enter (面) で、見る・たたかう・動画にする。Tab で、えらんでいる曲だけ ⇔ 全部。大きさや場所は、すべて仮。
/// </summary>
public sealed class ReplayList
{
    public enum Result { None, Close, Watch, Battle, Export }
    private sealed record Row(Replay R, int Side);

    private const int Rows = 9; private const float ListX = 70, ListY = 190, ListW = 840, Pitch = 88, PanelX = 960, PanelW = 890;
    private static readonly Color Selected = new(255, 214, 64), Weak = new(170, 170, 170), GoodC = new(255, 170, 60), OkC = new(225, 225, 225), BadC = new(110, 160, 255), Panel = new(38, 38, 46);
    private static readonly string[] Courses = { "かんたん", "ふつう", "むずかしい", "おに", "裏" }, Crowns = { "", "クリア", "フルコンボ", "ドンダフルコンボ" };

    private readonly List<Row> _all = new(), _song; private List<Row> _rows; private readonly string? _songKey; private readonly bool _two; private int _sel, _top; private bool _onlySong;
    private readonly Dictionary<Replay, string> _why = new(); private readonly Dictionary<Replay, (List<(double From, double To, int Ok, int Bad)> Weak, double Avg, double Spread)> _study = new();
    public Replay? Picked { get; private set; } public int PickedSide { get; private set; }

    /// <param name="song">えらんでいる曲 (.tja)。なければ null。</param>
    public ReplayList(string? song)
    {
        for (int s = 0; s < 2; s++) if (PlayerSession.Sides[s] is { Card: true, CardNo: > 0 } i) foreach (var r in Replay.All(i.CardNo)) _all.Add(new Row(r, s));
        _all = _all.OrderByDescending(x => x.R.Info.Date).ToList(); _two = _all.Exists(x => x.Side == 0) && _all.Exists(x => x.Side == 1);
        _songKey = song == null ? null : BestScores.Key(song);
        _song = _songKey == null ? new() : _all.FindAll(x => x.R.Info.Song.Equals(_songKey, StringComparison.OrdinalIgnoreCase));
        _onlySong = _song.Count > 0; _rows = _onlySong ? _song : _all;
    }

    /// <summary>見られない理由 (見られるなら空)。</summary>
    private string Why(Replay r)
    {
        if (_why.TryGetValue(r, out var w)) return w;
        return _why[r] = r.Tja is not { } tja ? "曲が見つかりません" : Replay.HashOf(tja) != r.Info.Hash ? "譜面が変わったので、見られません" : !r.LoadBody() ? "読めませんでした" : "";
    }

    // えらんだあとの、3 つの中から 1 つ
    private static readonly string[] Ways = { "見る", "たたかう", "動画にする" };
    private static readonly string[] About = { "この演奏を見ます", "この演奏と、同じ曲で勝負します", "この演奏を流しながら、動画にします (曲と同じだけ時間がかかります)" };
    private int _way = -1; private static bool Alone => PlayerSession.Sides[0] == null || PlayerSession.Sides[1] == null;
    /// <summary>このフレームで、面をたたいた。</summary>
    public bool Hit { get; private set; }

    private Result Choose(InputState k, Func<Pad, Pad, bool> p)
    {
        if (k.Pressed(Keys.Escape) || k.Pressed(Keys.F7)) { _way = -1; Moved = true; return Result.None; }
        bool pad = k.PadPressed; int move = p(Pad.KaL, Pad.KaL2) ? -1 : p(Pad.KaR, Pad.KaR2) ? 1 : pad ? 0 : k.Pressed(Keys.Left) || k.Pressed(Keys.Up) ? -1 : k.Pressed(Keys.Right) || k.Pressed(Keys.Down) ? 1 : 0;
        if (move != 0) { _way = (_way + move + Ways.Length) % Ways.Length; Moved = true; }
        if (!(p(Pad.DonL, Pad.DonL2) || p(Pad.DonR, Pad.DonR2) || !pad && k.Pressed(Keys.Enter)) || _way == 1 && !Alone) return Result.None;
        int way = _way; _way = -1; Picked = _rows[_sel].R; PickedSide = _rows[_sel].Side; return way switch { 0 => Result.Watch, 1 => Result.Battle, _ => Result.Export };
    }

    public Result Update(InputState k, bool left, bool right)
    {
        Moved = Hit = false; if (_way >= 0) return Choose(k, (a, b) => left && k.Pressed(a) || right && k.Pressed(b));
        if (k.Pressed(Keys.Escape) || k.Pressed(Keys.F7)) return Result.Close;
        if (k.Pressed(Keys.Tab) && _song.Count > 0) { var on = _rows.Count > 0 ? _rows[_sel] : null; _onlySong = !_onlySong; _rows = _onlySong ? _song : _all; _sel = Math.Max(0, on == null ? 0 : _rows.IndexOf(on)); }
        if (_rows.Count == 0) return Result.None;
        bool P(Pad a, Pad b) => left && k.Pressed(a) || right && k.Pressed(b); bool pad = k.PadPressed;
        int move = P(Pad.KaL, Pad.KaL2) ? -1 : P(Pad.KaR, Pad.KaR2) ? 1 : pad ? 0 : k.Pressed(Keys.Up) ? -1 : k.Pressed(Keys.Down) ? 1 : k.Pressed(Keys.PageUp) ? -Rows : k.Pressed(Keys.PageDown) ? Rows : 0;
        _sel = Math.Abs(move) == 1 ? (_sel + move + _rows.Count) % _rows.Count : Math.Clamp(_sel + move, 0, _rows.Count - 1);
        _top = Math.Clamp(_top, Math.Max(0, _sel - Rows + 1), _sel); Moved = move != 0;
        if (!(P(Pad.DonL, Pad.DonL2) || P(Pad.DonR, Pad.DonR2) || !pad && k.Pressed(Keys.Enter)) || Why(_rows[_sel].R).Length > 0) return Result.None;
        _way = 0; Hit = true; return Result.None;
    }
    /// <summary>このフレームで、えらんでいるものが変わった。</summary>
    public bool Moved { get; private set; }

    private static string Clock(double t) { int s = (int)Math.Max(0, t); return $"{s / 60}:{s % 60:00}"; }

    private void DrawWays(SpriteBatch sb, SpriteFontBase big, SpriteFontBase small)
    {
        Gfx.FillBlack(sb, 0.9f); const int w = 400, h = 120, gap = 40; int x0 = (Gfx.W - Ways.Length * w - (Ways.Length - 1) * gap) / 2, y = 450;
        string title = _rows[_sel].R.Info.Title; big.DrawText(sb, title, new Vector2((Gfx.W - big.MeasureString(title).X) / 2, y - 110), Color.White);
        for (int i = 0; i < Ways.Length; i++)
        {
            bool on = i == _way, can = i != 1 || Alone; int x = x0 + i * (w + gap); sb.Draw(Gfx.Pixel, new Rectangle(x, y, w, h), on ? Selected : Panel); var m = big.MeasureString(Ways[i]);
            big.DrawText(sb, Ways[i], new Vector2(x + (w - m.X) / 2, y + (h - m.Y) / 2), (on ? Color.Black : Color.White) * (can ? 1 : 0.4f));
        }
        string s = _way == 1 && !Alone ? "1人のときだけ、たたかえます" : About[_way]; small.DrawText(sb, s, new Vector2((Gfx.W - small.MeasureString(s).X) / 2, y + h + 36), Color.White);
        const string help = "← → / フチ えらぶ    Enter / 面 決定    Esc もどる"; small.DrawText(sb, help, new Vector2((Gfx.W - small.MeasureString(help).X) / 2, y + h + 90), Weak);
    }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; Gfx.Begin(sb); Gfx.FillBlack(sb, 0.93f);
        var big = ctx.Fonts.Get(FontRole.Sub, 48); var mid = ctx.Fonts.Get(FontRole.Sub, 34); var small = ctx.Fonts.Get(FontRole.Sub, 26);
        big.DrawText(sb, "リプレイ", new Vector2(ListX, 60), Color.White);
        string which = _rows.Count == 0 ? "" : (_onlySong ? "えらんでいる曲" : "全部") + $"   {_sel + 1} / {_rows.Count}"; small.DrawText(sb, which, new Vector2(ListX + 230, 80), Weak);
        const string help = "↑↓ / フチ えらぶ    Enter / 面 決定    Tab この曲・全部    F7 / Esc 閉じる"; small.DrawText(sb, help, new Vector2(ListX, 1012), Weak);
        if (_rows.Count == 0) mid.DrawText(sb, "まだありません。次に遊んだ曲から、残ります", new Vector2(ListX, ListY + 20), Color.White);
        for (int i = 0; i < Rows && _top + i < _rows.Count; i++)
        {
            var (r, side) = _rows[_top + i]; var h = r.Info; bool on = _top + i == _sel; float y = ListY + i * Pitch; var c = on ? Selected : Color.White;
            if (on) sb.Draw(Gfx.Pixel, new Rectangle((int)ListX - 14, (int)y - 6, (int)ListW + 28, (int)Pitch - 6), Color.White * 0.14f);
            float w = mid.MeasureString(h.Title).X; mid.DrawText(sb, h.Title, new Vector2(ListX, y), c, scale: new Vector2(Math.Min(1, (ListW - 180) / Math.Max(1, w)), 1));
            string score = h.Score.ToString("#,0"); mid.DrawText(sb, score, new Vector2(ListX + ListW - mid.MeasureString(score).X, y), c);
            small.DrawText(sb, $"{(_two ? side + 1 + "P   " : "")}{h.Date:yyyy/MM/dd HH:mm}   {Courses[Math.Clamp(h.Course, 0, 4)]}", new Vector2(ListX, y + 42), Weak);
            string cr = Crowns[Math.Clamp(h.Crown, 0, 3)]; small.DrawText(sb, cr, new Vector2(ListX + ListW - small.MeasureString(cr).X, y + 42), Weak);
        }
        if (_rows.Count > 0) DrawDetail(sb, _rows[_sel].R, mid, small);
        if (_way >= 0) DrawWays(sb, big, small);
        sb.End();
    }

    private void DrawDetail(SpriteBatch sb, Replay r, SpriteFontBase mid, SpriteFontBase small)
    {
        var h = r.Info; string why = Why(r); r.LoadBody();
        sb.Draw(Gfx.Pixel, new Rectangle((int)PanelX, 60, (int)PanelW, 930), Panel); float x = PanelX + 34, y = 80, w = PanelW - 68;
        void Label(string s, float px, float py, Color c, SpriteFontBase f, float align = 0) => f.DrawText(sb, s, new Vector2(px - f.MeasureString(s).X * align, py), c);
        var t = new (string, int, Color)[] { ("良", h.Good, GoodC), ("可", h.Ok, OkC), ("不可", h.Bad, BadC), ("連打", h.Roll, Color.White), ("コンボ", h.Combo, Color.White) };
        for (int i = 0; i < t.Length; i++) { Label(t[i].Item1, x + i * w / 5, y, Weak, small); Label(t[i].Item2.ToString(), x + i * w / 5, y + 30, t[i].Item3, mid); }
        var o = h.Options(); var opt = new List<string>(); if (o.Speed != 1) opt.Add($"はやさ {o.Speed:0.0}"); if (o.Doron) opt.Add("ドロン"); if (o.Abekobe) opt.Add("あべこべ"); if (o.Even) opt.Add("等速"); if (o.Random > 0) opt.Add(o.Random == 1 ? "きまぐれ" : "でたらめ");
        if (opt.Count > 0) Label("オプション: " + string.Join("・", opt), x, y + 84, Weak, small);
        if (r.Marks.Count == 0) { Label(why, x, y + 140, Color.White, mid); return; }
        if (!_study.TryGetValue(r, out var st)) _study[r] = st = (r.Weak(3), r.Average, r.Spread);

        // ---- 早い・遅い: 5 ミリ秒ごとの数
        const int Bin = 5, Span = 110, N = Span * 2 / Bin; var count = new int[N, 3];
        foreach (var m in r.Marks) if (m.Result < 3) count[Math.Clamp((int)Math.Floor((m.Diff * 1000 + Span) / Bin), 0, N - 1), m.Result]++;
        int top = 1; for (int i = 0; i < N; i++) top = Math.Max(top, count[i, 0] + count[i, 1] + count[i, 2]);
        float gy = 210, gh = 230, bw = w / N; Label("叩いたタイミング", x, gy, Color.White, small); float baseY = gy + 44 + gh;
        for (int i = 0; i < N; i++) { float yy = baseY; for (int q = 0; q < 3; q++) if (count[i, q] > 0) { float bh = Math.Max(2, gh * count[i, q] / top); yy -= bh; sb.Draw(Gfx.Pixel, new Rectangle((int)(x + i * bw) + 1, (int)yy, (int)bw - 2, (int)MathF.Ceiling(bh)), q == 0 ? GoodC : q == 1 ? OkC : BadC); } }
        sb.Draw(Gfx.Pixel, new Rectangle((int)x, (int)baseY, (int)w, 2), Weak); sb.Draw(Gfx.Pixel, new Rectangle((int)(x + w / 2) - 1, (int)(baseY - gh), 2, (int)gh), Color.White * 0.35f);
        Label("← 早い", x, baseY + 8, Weak, small); Label("遅い →", x + w, baseY + 8, Weak, small, 1); Label("ぴったり", x + w / 2, baseY + 8, Weak, small, 0.5f);
        string lean = Math.Abs(st.Avg) < 3 ? "ずれは、ほとんどありません" : $"平均 {Math.Abs(st.Avg):0} ミリ秒 {(st.Avg < 0 ? "早い" : "遅い")}";
        Label($"{lean}   ばらつき ±{st.Spread:0} ミリ秒   早め {r.Early} 個・遅め {r.Late} 個", x, baseY + 46, Color.White, small);

        // ---- 曲のどこで、可と不可が出たか
        float ty = 610, th = 150; Label("可・不可の出たところ", x, ty, Color.White, small); float by = ty + 44 + th; const int Cells = 60; double end = Math.Max(1, r.Marks[^1].Time + 1); var part = new int[Cells, 2]; int most = 4;
        foreach (var m in r.Marks) if (m.Result > 0) { int i = Math.Clamp((int)(m.Time / end * Cells), 0, Cells - 1); part[i, m.Result == 1 ? 0 : 1]++; most = Math.Max(most, part[i, 0] + part[i, 1]); }
        foreach (var (from, to, _, _) in st.Weak) sb.Draw(Gfx.Pixel, new Rectangle((int)(x + w * from / end), (int)(by - th), Math.Max(4, (int)(w * (to - from) / end)), (int)th), Selected * 0.2f);
        for (int i = 0; i < Cells; i++) { float yy = by, cw = w / Cells; for (int q = 1; q >= 0; q--) if (part[i, q] > 0) { float bh = th * part[i, q] / most; yy -= bh; sb.Draw(Gfx.Pixel, new Rectangle((int)(x + i * cw) + 1, (int)yy, (int)cw - 2, (int)MathF.Ceiling(bh)), q == 0 ? OkC : BadC); } }
        sb.Draw(Gfx.Pixel, new Rectangle((int)x, (int)by, (int)w, 2), Weak); Label("0:00", x, by + 8, Weak, small); Label(Clock(end), x + w, by + 8, Weak, small, 1);
        string weak = st.Weak.Count == 0 ? "苦手なところは、ありません" : "苦手なところ:  " + string.Join("    ", st.Weak.Select(z => $"{Clock(z.From)}〜 " + string.Join("・", new[] { z.Bad > 0 ? $"不可 {z.Bad}" : "", z.Ok > 0 ? $"可 {z.Ok}" : "" }.Where(s => s.Length > 0))));
        float ww = small.MeasureString(weak).X; small.DrawText(sb, weak, new Vector2(x, by + 48), Color.White, scale: new Vector2(Math.Min(1, w / ww), 1));
        if (why.Length > 0) Label(why, x, by + 90, Selected, small);
    }
}
