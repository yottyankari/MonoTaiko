using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// きせかえ画面 (F4。オリジナル)。キャラ・ネームプレートの帯・称号・名前を変える。タイトルか選曲画面の上に、黒いフェードをはさんで出る。
/// 画像は、全部 09.dressup/*.png を、そのままの大きさで使う (なければ、その部品は描かない)。並びは、難易度をえらぶ画面に似せた (仮)。
/// 太鼓: フチ = 動かす、面 = 決定。マウスでも押せる。Esc = 1 つもどる。文字は、キーボードで打つ。
/// </summary>
public sealed class DressUpView : IDisposable
{
    private enum Tab { Back, Chara, Plate, Title, Name }
    private enum Mode { Who, Tabs, List, Text }
    private static readonly string[] TabNames = { "もどる", "キャラ", "プレート", "しょうごう", "なまえ" }, TabIcons = { "icon_back", "icon_chara", "icon_plate", "icon_title", "icon_name" };

    // ---- 配置 (仮。素材の大きさに合わせてある) ----
    private static readonly Vector2 BoardPos = new(490, 40), SignPos = new(22, 36), RibbonPos = new(32, 176), StagePos = new(-3, 868), PlatePos = new(53, 921), GuidePos = new(1004, 930), InputPos = new(640, 420);
    private static readonly Vector2 Feet = new(217, 925), BodyInFrame = new(354, 524);
    private const float TabX = 540, TabY = 78, TabPitch = 264, GridTop = 212;
    private const double FadeSec = 0.2;
    private const int TitleMax = 20;       // なまえは、何文字でもいい
    private static readonly Color Brown = new(74, 40, 24);

    private readonly GameContext _ctx; private readonly Dictionary<string, Texture2D?> _tex = new(); private readonly float[]? _don, _ka;
    private readonly List<(SideInfo Info, int Side)> _people; private readonly bool _session;       // _session: 選曲画面から (いま遊んでいる人)。タイトルからなら、保存してあるカード全部
    private readonly List<NamePlate> _whoPlates = new(); private readonly List<(string Id, NamePlate Plate)> _plates = new(); private readonly List<(int No, string Name, Texture2D? Pic)> _charas = new();
    private int _who = -1, _at, _top; private Tab _tab = Tab.Chara; private Mode _mode; private SideInfo _info = null!, _saved = null!;
    private NamePlate? _plate; private CharaAnim? _anim, _nextAnim; private double _animAt; private int _animNo = -1;
    private readonly StringBuilder _text = new(); private double _textAt, _moveAt; private readonly double _openAt; private double _closeAt = -1;
    private readonly Action<int, SideInfo>? _changed;

    /// <param name="changed">保存したときに呼ぶ (左右の番号と、新しい内容)。</param>
    public DressUpView(GameContext ctx, IEnumerable<(SideInfo Info, int Side)> people, bool session, Action<int, SideInfo>? changed = null)
    {
        _ctx = ctx; _people = people.ToList(); _session = session; _changed = changed; (_don, _ka) = TaikoTone.Get(0);
        foreach (var f in Skin.DirExists(Dir) ? Skin.GetFiles(Dir, "*.png") : Enumerable.Empty<string>()) _tex[Path.GetFileNameWithoutExtension(f)] = Gfx.LoadTexture(ctx.Gd, f);
        foreach (var (no, _, dir) in CharaFolder.All()) _charas.Add((no, CharaFolder.NameOf(no), Thumb(ctx.Gd, dir)));
        if (_people.Count == 1) Enter(0); else { _mode = Mode.Who; MakeWho(); _at = _people.Count > 0 ? 0 : -1; }
        _openAt = Env.Now;       // 読み込みが終わってから、フェードを始める
    }
    private static string Dir => Path.Combine(Env.Default, "graphics", "09.dressup");

    /// <summary>画面を全部かくしているか (下の画面を描かなくてよい)。</summary>
    public bool Covers => Env.Now - _openAt >= FadeSec && (_closeAt < 0 || Env.Now - _closeAt < FadeSec);
    public bool Done => _closeAt >= 0 && Env.Now - _closeAt >= FadeSec * 2;
    private void Close() { if (_closeAt < 0) _closeAt = Env.Now; }

    // ---------------------------------------------------------------- 人

    private void MakeWho() { foreach (var p in _whoPlates) p.Dispose(); _whoPlates.Clear(); foreach (var (i, s) in _people) _whoPlates.Add(new NamePlate(_ctx, i, s, two: _people.Exists(x => x.Side != s))); }

    private void Enter(int who)
    {
        _who = who; _info = _saved = _people[who].Info; _mode = Mode.Tabs; _tab = Tab.Chara; _top = 0; _animNo = -1;
        MakePlates(); MakePreview();
    }
    private void MakePlates()       // 一覧の帯は、いまの名前と称号をつけて見せる
    {
        foreach (var p in _plates) p.Plate.Dispose(); _plates.Clear();
        if (!_info.Card) return;
        foreach (var id in new[] { PlateArt.Default }.Concat(PlateArt.All().Select(x => x.Id))) _plates.Add((id, new NamePlate(_ctx, _saved with { Plate = id }, _people[_who].Side, two: true)));
    }
    private void MakePreview()
    {
        _plate?.Dispose(); _plate = new NamePlate(_ctx, _info, _people[_who].Side, two: _people[_who].Side == 1 && _people.Count == 2);
        if (_animNo == _info.Chara) return;
        _animNo = _info.Chara; _nextAnim?.Dispose(); _nextAnim = new CharaAnim(_ctx.Gd, Path.Combine(CharaFolder.Get(_animNo), "songselect", "select_loop"));
    }

    private bool Usable(Tab t) => t is Tab.Back or Tab.Chara || _info.Card;       // ゲストは、キャラだけ

    private void Save()
    {
        if (_info == _saved) return;
        bool plates = _info.Name != _saved.Name || _info.Title != _saved.Title; _saved = _info; _people[_who] = (_info, _people[_who].Side);
        bool ok = !_info.Card || PlayerCard.Save(_info); if (Game1.FrameLog) Console.WriteLine($"[dress] 保存 {ok} カード{_info.CardNo} キャラ{_info.Chara} 帯「{_info.Plate}」 称号「{_info.Title}」 名前「{_info.Name}」");
        if (plates) MakePlates(); _changed?.Invoke(_people[_who].Side, _info);
    }

    // ---------------------------------------------------------------- 操作

    private int Cols => _mode == Mode.Who || _tab == Tab.Plate ? 3 : 5;
    private int Rows => _mode == Mode.Who || _tab == Tab.Plate ? 5 : 2;
    private int Count => _mode == Mode.Who ? _people.Count : _tab == Tab.Plate ? _plates.Count : _charas.Count;
    private string Card => _mode == Mode.Who || _tab == Tab.Plate ? "card_plate" : "card_chara";
    private Vector2 Cell(int i) => _mode == Mode.Who || _tab == Tab.Plate ? new(538 + i % 3 * 440, GridTop + (i / 3 - _top) * 126) : new(TabX + i % 5 * TabPitch, GridTop + (i / 5 - _top) * 316);
    private void Follow() { if (_at < 0) return; int row = _at / Cols; _top = Math.Clamp(_top, Math.Max(0, row - Rows + 1), row); }

    /// <summary>毎フレーム呼ぶ。下の画面には、キーを渡さないこと。</summary>
    public void Update()
    {
        double now = Env.Now; var k = _ctx.Input;
        _nextAnim?.Pump(); if (_nextAnim != null && (_nextAnim.Loaded || _anim == null)) { _anim?.Dispose(); _anim = _nextAnim; _nextAnim = null; _animAt = now; } _anim?.Pump();
        if (now - _openAt < FadeSec || _closeAt >= 0 || k.Taken) return;
        if (_mode == Mode.Text) { UpdateText(now); return; }
        if (k.Pressed(Keys.Escape) || k.Pressed(Keys.F4) && !k.IsDown(Keys.LeftAlt) && !k.IsDown(Keys.RightAlt)) { Cancel(); return; }
        if (k.MouseMoved || k.Clicked) Point(k.Mouse, k.Clicked);
        if (_closeAt >= 0 || _mode == Mode.Text) return;
        bool left = k.Pressed(Pad.KaL) || k.Pressed(Pad.KaL2) || !k.PadPressed && k.Pressed(Keys.Left), right = k.Pressed(Pad.KaR) || k.Pressed(Pad.KaR2) || !k.PadPressed && k.Pressed(Keys.Right);
        bool decide = k.Pressed(Pad.DonL) || k.Pressed(Pad.DonR) || k.Pressed(Pad.DonL2) || k.Pressed(Pad.DonR2) || k.Pressed(Keys.Enter);
        if (_mode != Mode.Tabs && k.Wheel != 0) { left |= k.Wheel > 0; right |= k.Wheel < 0; }
        if (left) Step(-1); else if (right) Step(+1); else if (decide) Decide();
    }

    private void Cancel()
    {
        Sfx.Play(_ka);
        if (_mode == Mode.List) { _info = _saved; _mode = Mode.Tabs; _top = 0; MakePreview(); }
        else Back();
    }
    private void Back() { if (_mode == Mode.Tabs && _people.Count > 1) { _mode = Mode.Who; _at = _who; _top = 0; MakeWho(); Follow(); } else Close(); }

    private void Step(int d)
    {
        Sfx.Play(_ka); _moveAt = Env.Now;
        if (_mode == Mode.Tabs) { do _tab = (Tab)(((int)_tab + d + 5) % 5); while (!Usable(_tab)); _top = 0; return; }
        int from = _mode == Mode.Who ? -1 : 0, n = Count - from; Put(from + ((_at - from + d) % n + n) % n);
    }
    private void Put(int i)
    {
        _at = i; Follow(); if (_mode != Mode.List || i < 0) return;
        _info = _tab == Tab.Chara ? _info with { Chara = _charas[i].No } : _info with { Plate = _plates[i].Id }; MakePreview();       // 合わせるだけで、左の見本が変わる
    }

    private void Decide()
    {
        Sfx.Play(_don);
        if (_mode == Mode.Who) { if (_at < 0) Close(); else Enter(_at); return; }
        if (_mode == Mode.List) { Save(); _mode = Mode.Tabs; _top = 0; return; }
        if (_tab == Tab.Back) { Back(); return; }
        if (_tab is Tab.Title or Tab.Name) { _mode = Mode.Text; _textAt = Env.Now; _text.Clear().Append(_tab == Tab.Title ? _info.Title : _info.Name); return; }
        _mode = Mode.List; _at = Math.Max(0, _tab == Tab.Chara ? _charas.FindIndex(x => x.No == _info.Chara) : _plates.FindIndex(x => x.Id == _info.Plate)); Follow();
    }

    private static bool In(Vector2 m, Vector2 p, Texture2D? t) => t != null && m.X >= p.X && m.Y >= p.Y && m.X < p.X + t.Width && m.Y < p.Y + t.Height;
    private void Point(Vector2 m, bool click)
    {
        for (int i = 0; i < 5; i++)
            if ((i == 0 || _mode != Mode.Who) && In(m, new(TabX + TabPitch * i, TabY), T("tab")))
            {
                if (_mode == Mode.Who) { if (_at != -1) { _at = -1; Sfx.Play(_ka); _moveAt = Env.Now; } if (click) Decide(); return; }
                if (!click || !Usable((Tab)i)) return;
                if (_mode == Mode.List) { _info = _saved; MakePreview(); }
                _mode = Mode.Tabs; _tab = (Tab)i; _top = 0; _moveAt = Env.Now; Decide(); return;       // 札を押したら、すぐ中へ
            }
        if (_mode == Mode.Tabs && _tab is Tab.Title or Tab.Name) { if (click && _mode == Mode.Tabs && In(m, InputPos, T("input"))) Decide(); return; }
        if (_mode == Mode.Tabs && _tab == Tab.Back) return;
        if (click && _top > 0 && In(m, UpPos, T("page_up"))) { Page(-1); return; }
        if (click && More && In(m, DownPos, T("page_down"))) { Page(+1); return; }
        for (int i = _top * Cols; i < Math.Min(Count, (_top + Rows) * Cols); i++)
            if (In(m, Cell(i), T(Card)))
            {
                if (_mode == Mode.Tabs) { if (!click) return; _mode = Mode.List; _at = -1; }       // 札だけ合っているときは、押したら、その場で決まる
                if (_at != i) { Sfx.Play(_ka); _moveAt = Env.Now; Put(i); }
                if (click) Decide(); return;
            }
    }
    private static readonly Vector2 UpPos = new(1154, 194), DownPos = new(1154, 838);
    private bool More => (_top + Rows) * Cols < Count;
    private void Page(int d) { Sfx.Play(_ka); if (_mode == Mode.Tabs) _top += d; else Put(Math.Clamp(_at + d * Cols, 0, Count - 1)); }

    // 文字を打つ。Enter = 決定 / Esc = やめる
    private void UpdateText(double now)
    {
        var k = _ctx.Input; bool busy = Ime.Use(InputPos.X + 40, InputPos.Y + 112);
        if (now - _textAt < 0.1) return;       // 決定に使ったキーの文字は、入れない
        if (!busy && k.Pressed(Keys.Escape)) { Sfx.Play(_ka); _info = _saved; _mode = Mode.Tabs; MakePreview(); return; }
        int max = _tab == Tab.Title ? TitleMax : int.MaxValue; bool changed = false, enter = k.Clicked && !In(k.Mouse, InputPos, T("input"));
        foreach (char c in k.Typed)
            if (c == '\b') { if (_text.Length > 0) { _text.Length -= _text.Length > 1 && char.IsLowSurrogate(_text[^1]) ? 2 : 1; changed = true; } }
            else if (c == InputState.Copy) Clip.Set(_text.ToString());
            else if (c == '\r') enter = true;
            else if (!char.IsControl(c) && _text.Length < max) { _text.Append(c); changed = true; }
        // もらった称号 (リザルト) は、上下の矢印で選べる
        if (_tab == Tab.Title && !busy && Rewards.Of(_info.CardNo)?.Titles is { Count: > 0 } own && (k.Pressed(Keys.Up) ? -1 : k.Pressed(Keys.Down) ? 1 : 0) is not 0 and var step)
        { int at = own.IndexOf(_text.ToString()); at = at < 0 ? (step > 0 ? 0 : own.Count - 1) : (at + step + own.Count) % own.Count; _text.Clear().Append(own[at]); changed = true; Sfx.Play(_ka); }
        string s = _text.ToString().Trim();
        if (changed) { _info = _tab == Tab.Title ? _info with { Title = s } : _info with { Name = s.Length > 0 ? s : _saved.Name }; MakePreview(); }
        if (enter) { Sfx.Play(_don); Save(); _mode = Mode.Tabs; }
    }

    // ---------------------------------------------------------------- 描画

    private Texture2D? T(string n) => _tex.GetValueOrDefault(n);
    private static void Put(SpriteBatch sb, Texture2D? t, Vector2 at, float alpha = 1) { if (t != null) sb.Draw(t, at, Color.White * alpha); }
    private void Label(string s, float size, Vector2 center, float maxW, Color c, Color edge, float line)
    {
        if (s.Length == 0) return; var f = _ctx.Fonts.Get(FontRole.Main, size); var m = TextDraw.MeasureSpaced(f, s, FontRole.Main);
        float size0 = size; while (m.X > maxW && size > 10) { f = _ctx.Fonts.Get(FontRole.Main, --size); m = TextDraw.MeasureSpaced(f, s, FontRole.Main); }
        var at = new Vector2(MathF.Round(center.X - m.X / 2), MathF.Round(center.Y - m.Y / 2));
        if (line > 0) TextDraw.OutlinedSpaced(_ctx.Sb, f, FontRole.Main, s, at, c, edge, line * size / size0); else TextDraw.Spaced(_ctx.Sb, f, FontRole.Main, s, at, c);
    }

    public void Draw()
    {
        double now = Env.Now; var sb = _ctx.Sb;
        if (Covers) DrawAll(sb, now);
        double a = now - _openAt, b = now - _closeAt; float black = _closeAt >= 0 ? (float)(b < FadeSec ? b / FadeSec : 2 - b / FadeSec) : (float)(a < FadeSec ? a / FadeSec : 2 - a / FadeSec);
        if (black > 0) { Gfx.Begin(sb); Gfx.FillBlack(sb, black); sb.End(); }
    }

    private void DrawAll(SpriteBatch sb, double now)
    {
        Gfx.Begin(sb);
        Put(sb, T("bg"), Vector2.Zero); Put(sb, T("sign"), SignPos); Label("きせかえ", 58, SignPos + new Vector2(208, 57), 360, Color.White, Color.Black, 6);
        Put(sb, T("board"), BoardPos);
        if (_mode != Mode.Who) DrawPreview(sb, now);
        float pulse = 0.75f + 0.25f * (float)Math.Cos((now - _moveAt) * 2 * Math.PI / 1.2);
        for (int i = 0; i < 5; i++)
        {
            if (_mode == Mode.Who && i > 0) break;
            bool on = _mode != Mode.Who && (int)_tab == i, can = _mode == Mode.Who || Usable((Tab)i); var p = new Vector2(TabX + TabPitch * i, TabY);
            Put(sb, T(!can ? "tab_off" : on ? "tab_on" : "tab"), p); Put(sb, T(TabIcons[i]), p + new Vector2(18, 17), can ? 1 : 0.5f);
            Label(TabNames[i], 32, p + new Vector2(149, 41), 140, Color.White, can ? Color.Black : new Color(70, 66, 62), 4);
            if (_mode == Mode.Who ? _at < 0 : on && _mode == Mode.Tabs) Put(sb, T("tab_cursor"), p - new Vector2(12, 12), pulse);
        }
        if (_mode == Mode.Who) Label(_people.Count > 0 ? "だれの きせかえをする？" : "カードが まだありません", 46, new(1330, TabY + 41), 900, Color.White, Color.Black, 5);
        if (_mode != Mode.Who && _tab is Tab.Title or Tab.Name) DrawText(sb, now);
        else if (_mode != Mode.Who && _tab == Tab.Back) Label(_people.Count > 1 ? "ほかの人を えらぶ" : "きせかえを おわる", 50, new(1190, 500), 1000, Brown, Color.White, 5);
        else DrawGrid(sb, pulse);
        if (_mode != Mode.Text) DiffSelect.DrawGuide(_ctx, GuidePos, now - _openAt);
        sb.End();
    }

    private void DrawPreview(SpriteBatch sb, double now)
    {
        Put(sb, T("ribbon"), RibbonPos); Label(CharaFolder.NameOf(_info.Chara), 32, RibbonPos + new Vector2(200, 33), 290, Brown, Color.White, 0);
        Put(sb, T("stage"), StagePos);
        _anim?.Draw(sb, Feet - BodyInFrame, now - _animAt, loop: true);
        _plate?.Draw(sb, PlatePos);
    }

    private void DrawGrid(SpriteBatch sb, float pulse)
    {
        for (int i = _top * Cols; i < Math.Min(Count, (_top + Rows) * Cols); i++)
        {
            var p = Cell(i); Put(sb, T(Card), p); bool worn = false;
            if (_mode == Mode.Who) _whoPlates[i].Draw(sb, p + new Vector2(42, 14));
            else if (_tab == Tab.Plate) { _plates[i].Plate.Draw(sb, p + new Vector2(42, 14)); worn = _plates[i].Id == _saved.Plate; }
            else
            {
                var (no, name, pic) = _charas[i]; worn = no == _saved.Chara;
                if (pic != null) sb.Draw(pic, p + new Vector2(121 - pic.Width / 2, 210 - pic.Height), Color.White);
                Label(name, 28, p + new Vector2(121, 257), 196, Color.White, Color.Black, 3.5f);
            }
            if (worn) Put(sb, T("worn"), p + new Vector2(T(Card)?.Width - 62 ?? 0, -8));
        }
        if (_mode is Mode.List or Mode.Who && _at >= 0) Put(sb, T(Card + "_cursor"), Cell(_at) - new Vector2(13, 14), pulse);       // カーソルは、となりの札より前
        if (_top > 0) Put(sb, T("page_up"), UpPos); if (More) Put(sb, T("page_down"), DownPos);
    }

    private void DrawText(SpriteBatch sb, double now)
    {
        bool edit = _mode == Mode.Text, title = _tab == Tab.Title; string s = edit ? _text.ToString() : title ? _info.Title : _info.Name;
        Label(title ? "しょうごうを きめよう！" : "なまえを きめよう！", 50, new(1190, 330), 1000, Color.White, Color.Black, 6);
        Put(sb, T(edit ? "input_on" : "input"), InputPos);
        const float maxW = 1000; string show = s.Length > 0 ? s : edit ? "" : "(なし)"; float size = Math.Max(26, PlayerNames.Fit(_ctx, FontRole.Main, show, 46, maxW)); var f = _ctx.Fonts.Get(FontRole.Main, size);       // 長いときは小さくして、それでも入らない分は、打っている間は頭を、ほかはおわりをかくす
        float W(string x) => TextDraw.MeasureSpaced(f, x, FontRole.Main).X;
        if (W(show) > maxW) { int n = show.Length; float w = W("…"); while (n > 0 && W(edit ? show[^n..] : show[..n]) + w > maxW) n--; show = edit ? "…" + show[^n..] : show[..n] + "…"; }
        var m = TextDraw.MeasureSpaced(f, show.Length > 0 ? show : "あ", FontRole.Main);
        var at = new Vector2(InputPos.X + 44, MathF.Round(InputPos.Y + 57 - m.Y / 2)); if (show.Length > 0) TextDraw.Spaced(sb, f, FontRole.Main, show, at, s.Length > 0 ? Color.Black : new Color(170, 160, 150));
        if (edit && (now - _textAt) % 1.0 < 0.5) Put(sb, T("caret"), new(at.X + (s.Length > 0 ? m.X + 4 : 0), InputPos.Y + 25));
        Label(title ? $"{s.Length} / {TitleMax} 文字" : $"{s.Length} 文字", 28, new(1640, InputPos.Y + 150), 300, Brown, Color.White, 0);
        Label(edit ? "キーボードで入力　Ctrl+V：貼りつけ　Enter：決定　Esc：やめる" : "面をたたくと 入力できます", 32, new(1190, 660), 1200, Brown, Color.White, 0);
        if (edit && title && Rewards.Of(_info.CardNo)?.Titles is { Count: > 0 } own) Label($"↑↓：もらった しょうごうから えらぶ ({own.IndexOf(s) + 1} / {own.Count})", 32, new(1190, 715), 1200, Brown, Color.White, 0);
    }

    // ---- 札の中の小さい絵: 1 コマめを、200x190 に入る大きさまで、きれいに縮めておく (大きくはしない) ----
    private static Texture2D? Thumb(GraphicsDevice gd, string dir)
    {
        string? file = new[] { Path.Combine(dir, "songselect", "select_loop"), Path.Combine(dir, "normal") }.Where(Skin.DirExists).SelectMany(d => Skin.GetFiles(d, "*.png")).FirstOrDefault(); if (file == null) return null;
        try
        {
            var src = AupAnimation.Picture.Read(file); var px = src.Px!; int x0 = src.W, y0 = src.H, x1 = -1, y1 = -1;
            for (int y = 0; y < src.H; y++) for (int x = 0; x < src.W; x++) if (px[(y * src.W + x) * 4 + 3] > 8) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            if (x1 < 0) return null;
            int sw = x1 - x0 + 1, sh = y1 - y0 + 1; float k = Math.Max(1, Math.Max(sw / 200f, sh / 190f)); int w = Math.Max(1, (int)(sw / k)), h = Math.Max(1, (int)(sh / k)); var o = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float fx0 = x * k, fx1 = Math.Min(sw, fx0 + k), fy0 = y * k, fy1 = Math.Min(sh, fy0 + k), n = 0; var v = Vector4.Zero;
                    for (int sy = (int)fy0; sy < fy1; sy++) for (int sx = (int)fx0; sx < fx1; sx++)
                        { float c = (Math.Min(fx1, sx + 1) - Math.Max(fx0, sx)) * (Math.Min(fy1, sy + 1) - Math.Max(fy0, sy)); int q = ((y0 + sy) * src.W + x0 + sx) * 4; v += new Vector4(px[q], px[q + 1], px[q + 2], px[q + 3]) * c; n += c; }
                    v /= n; o[y * w + x] = new Color((int)(v.X + .5f), (int)(v.Y + .5f), (int)(v.Z + .5f), (int)(v.W + .5f));
                }
            var t = new Texture2D(gd, w, h); t.SetData(o); return t;
        }
        catch (Exception e) { Console.WriteLine($"[dress] {file} を読めませんでした ({e.Message})"); return null; }
    }

    public void Dispose()
    {
        foreach (var t in _tex.Values) t?.Dispose(); foreach (var c in _charas) c.Pic?.Dispose(); foreach (var p in _plates) p.Plate.Dispose(); foreach (var p in _whoPlates) p.Dispose();
        _plate?.Dispose(); _anim?.Dispose(); _nextAnim?.Dispose();
    }
}
