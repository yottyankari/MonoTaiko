using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>LAN 対戦の窓 (選曲画面で F6)。部屋を作る・さがす・アドレスを入れる → つながったら、名前と曲の一覧を送りあう。見た目は、曲検索と同じ (仮)。</summary>
public sealed class LanView : IDisposable
{
    public enum Result { None, Close, Start }
    private enum Page { Menu, Host, Find, Address, Joining, Preparing }
    private const float Left = 300, Width = 1320, BoxY = 200, ListY = 330, Pitch = 84; private const int Rows = 7; private const double PrepareSec = 60;       // 仮
    private static readonly Color Selected = new(255, 214, 64), Weak = new(170, 170, 170);
    private static readonly string[] Menu = { "部屋をつくる", "部屋をさがす", "アドレスを入れてつなぐ" };

    private readonly SideInfo _me; private Page _page = Page.Menu; private int _sel; private double _pageAt = Env.Now;
    private LanRoom? _room; private Task<TcpClient>? _join; private string[] _mine = Array.Empty<string>(); private readonly StringBuilder _text = new(); private string _note = "";
    /// <summary>つながった相手。Start のあとは、受け取った側が片づける。</summary>
    public LanMatch? Match { get; private set; }

    /// <param name="dev">開発用: "host" か "join:アドレス" か "find"。</param>
    public LanView(SideInfo me, string? dev = null)
    {
        _me = me; _ = LanMatch.MyLibrary();       // 曲の一覧は、開いたときから作りはじめる (2 回目は、変わった曲だけ読むので速い)
        if (dev == "host") Host(); else if (dev == "find") Find(); else if (dev != null && dev.StartsWith("join:") && LanRoom.Parse(dev[5..]) is { } at) Join(at);
    }

    private void Go(Page p) { _page = p; _sel = 0; _pageAt = Env.Now; }
    private void Drop() { _room?.Dispose(); _room = null; Match?.Dispose(); Match = null; if (_join is { } j) j.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; }); _join = null; }
    private void Host() { Drop(); _room = LanRoom.Host(_me.Name.Length > 0 ? _me.Name : "MonoTaiko"); _mine = LanRoom.MyAddresses(); if (_room.Error is { } e) { _note = e; Go(Page.Menu); } else { _note = ""; Go(Page.Host); } }
    private void Find() { Drop(); _room = LanRoom.Find(); _note = _room.Error ?? ""; Go(Page.Find); }
    private void Join(IPEndPoint at) { Drop(); _note = ""; Console.WriteLine($"[lan] つなぐ {at}"); _join = LanRoom.Join(at); Go(Page.Joining); }
    private void Back(string note = "") { Drop(); _note = note; Go(Page.Menu); }

    /// <param name="sound">音を鳴らす (true = ドン)。</param>
    public Result Update(InputState k, Action<bool> sound)
    {
        if (Match is { } m)
        {
            m.Pump(); if (m.Prepared) { _room?.Dispose(); _room = null; return Result.Start; }
            if (m.Dead || Env.Now - _pageAt > PrepareSec) { if (m.IsHost) { Host(); if (_note.Length == 0) _note = "つながりませんでした。もう一度待っています"; } else Back("つながりませんでした"); }
        }
        else if (_page == Page.Host && _room?.Came() is { } c) { Match = new LanMatch(c, true, _me); sound(true); Go(Page.Preparing); }
        else if (_page == Page.Joining && _join is { IsCompleted: true } j)
        {
            _join = null;
            if (j.IsCompletedSuccessfully) { Match = new LanMatch(j.Result, false, _me); Go(Page.Preparing); }
            else { Console.WriteLine($"[lan] つなげません ({j.Exception?.InnerException?.Message})"); Back("つながりませんでした"); }
        }

        if (k.Taken) return Result.None;
        if (k.Pressed(Keys.F6)) return Result.Close;
        if (k.Pressed(Keys.Escape)) { sound(false); if (_page == Page.Menu) return Result.Close; Back(); return Result.None; }
        bool address = _page == Page.Address; bool P(Pad a, Pad b) => !address && (k.Pressed(a) || k.Pressed(b));
        int move = P(Pad.KaL, Pad.KaL2) ? -1 : P(Pad.KaR, Pad.KaR2) ? 1 : k.PadPressed && !address ? 0 : k.Pressed(Keys.Up) ? -1 : k.Pressed(Keys.Down) ? 1 : 0;
        bool ok = P(Pad.DonL, Pad.DonL2) || P(Pad.DonR, Pad.DonR2) || k.Pressed(Keys.Enter);
        int n = _page == Page.Menu ? Menu.Length : _page == Page.Find ? _room!.Rooms().Count : 0;
        if (n > 0 && move != 0) { _sel = ((_sel + move) % n + n) % n; sound(false); }
        if (address)
        {
            foreach (char ch in k.Typed)
                if (ch == '\b') { if (_text.Length > 0) _text.Length--; } else if ((char.IsAsciiDigit(ch) || ch is '.' or ':') && _text.Length < 21) _text.Append(ch);
            if (ok) { if (LanRoom.Parse(_text.ToString()) is { } at) { sound(true); Join(at); } else { sound(false); _note = "LAN のアドレスを入れてください (例: 192.168.0.5)"; } }
        }
        else if (ok && _page == Page.Menu) { sound(true); if (_sel == 0) Host(); else if (_sel == 1) Find(); else { _note = ""; Go(Page.Address); } }
        else if (ok && _page == Page.Find && _room!.Rooms() is { Count: > 0 } r) { sound(true); Join(r[Math.Min(_sel, r.Count - 1)].At); }
        return Result.None;
    }
    /// <summary>始めるので、相手を渡す。</summary>
    public LanMatch Take() { var m = Match!; Match = null; return m; }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; Gfx.Begin(sb); Gfx.FillBlack(sb, 0.75f);
        var big = ctx.Fonts.Get(FontRole.Sub, 48); var mid = ctx.Fonts.Get(FontRole.Sub, 40); var small = ctx.Fonts.Get(FontRole.Sub, 28);
        void Text(FontStashSharp.SpriteFontBase f, string s, float x, float y, Color c, float max = Width) { if (s.Length == 0) return; float w = f.MeasureString(s).X; f.DrawText(sb, s, new Vector2(x, y), c, scale: new Vector2(Math.Min(1, max / Math.Max(1, w)), 1)); }
        void Row(int i, string s, string right = "")
        {
            float y = ListY + i * Pitch; bool on = i == _sel; if (on) sb.Draw(Gfx.Pixel, new Rectangle((int)Left, (int)y - 8, (int)Width, (int)Pitch - 8), Color.White * 0.15f);
            Text(mid, s, Left + 24, y + 10, on ? Selected : Color.White, 900); if (right.Length > 0) Text(small, right, Left + Width - 24 - small.MeasureString(right).X, y + 18, Weak);
        }
        string dots = new('・', 1 + (int)(Env.Now * 2) % 3);
        Text(big, "LAN対戦", Left, BoxY - 80, Color.White); string help = "Esc もどる    F6 閉じる";
        switch (_page)
        {
            case Page.Menu:
                Text(small, "同じネットワークの中の人と、2人で演奏できます", Left, BoxY + 20, Weak); for (int i = 0; i < Menu.Length; i++) Row(i, Menu[i]); help = "カッ 選ぶ    ドン 決定    Esc 閉じる"; break;
            case Page.Host:
                Text(big, "相手を待っています" + dots, Left + 24, BoxY + 40, Color.White); Text(small, "相手の「部屋をさがす」に、あなたの部屋が出ます", Left + 24, BoxY + 130, Weak);
                Text(small, "出ないときは、相手にこのアドレスを入れてもらってください", Left + 24, ListY + 90, Weak);
                for (int i = 0; i < Math.Min(4, _mine.Length); i++) Text(mid, _mine[i] + (_room is { Port: not 47821 } r0 ? ":" + r0.Port : ""), Left + 60, ListY + 150 + i * 60, Color.White); break;
            case Page.Find:
                var rooms = _room!.Rooms(); if (_sel >= rooms.Count) _sel = Math.Max(0, rooms.Count - 1);
                Text(small, rooms.Count == 0 ? "さがしています" + dots : "部屋を選んでください", Left, BoxY + 20, Weak); for (int i = 0; i < Math.Min(Rows, rooms.Count); i++) Row(i, rooms[i].Name + " の部屋", rooms[i].At.Address.ToString()); help = "カッ 選ぶ    ドン 決定    Esc もどる"; break;
            case Page.Address:
                sb.Draw(Gfx.Pixel, new Rectangle((int)Left, (int)BoxY, (int)Width, 80), Color.White); sb.Draw(Gfx.Pixel, new Rectangle((int)Left + 4, (int)BoxY + 4, (int)Width - 8, 72), new Color(30, 30, 30));
                string s = _text.ToString(); float w = s.Length > 0 ? big.MeasureString(s).X : 0; if (s.Length > 0) Text(big, s, Left + 24, BoxY + 14, Color.White); else Text(mid, "部屋を作った人のアドレス (例: 192.168.0.5)", Left + 40, BoxY + 18, new Color(120, 120, 120));
                if ((Env.Now - _pageAt) % 1.0 < 0.5) sb.Draw(Gfx.Pixel, new Rectangle((int)(Left + 28 + w), (int)BoxY + 14, 4, 52), Color.White); help = "Enter つなぐ    Esc もどる"; break;
            case Page.Joining: Text(big, "つないでいます" + dots, Left + 24, BoxY + 40, Color.White); break;
            case Page.Preparing: Text(big, (Match is { PeerName: { Length: > 0 } name } ? name + " とつながりました" : "つながりました"), Left + 24, BoxY + 40, Color.White); Text(small, "曲の一覧を送りあっています" + dots, Left + 24, BoxY + 130, Weak); break;
        }
        Text(small, _note, Left, ListY + Rows * Pitch + 6, Selected, 760); Text(small, help, Left + Width - small.MeasureString(help).X, ListY + Rows * Pitch + 6, Weak);
        sb.End();
    }

    public void Dispose() => Drop();
}
