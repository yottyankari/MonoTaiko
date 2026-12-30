using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>設定 (F2) の中の、太鼓のキーを決めるページ。場所をえらんで Enter → 使いたいキーを押す。押しているキーの場所は、右に「●」が光る (ちゃんと届いているか、ここで確かめられる)。</summary>
public sealed class KeyPage
{
    private static readonly (string Label, Pad Pad)[] Rows =
    {
        ("1P  左のフチ", Pad.KaL), ("1P  左の面", Pad.DonL), ("1P  右の面", Pad.DonR), ("1P  右のフチ", Pad.KaR),
        ("2P  左のフチ", Pad.KaL2), ("2P  左の面", Pad.DonL2), ("2P  右の面", Pad.DonR2), ("2P  右のフチ", Pad.KaR2),
    };
    private int _index; private bool _wait, _add; private string _note = "";

    /// <summary>false を返したら、ページを閉じる。</summary>
    public bool Update(InputState k)
    {
        if (_wait) { Wait(k); return true; }
        if (k.Pressed(Keys.Escape) || k.Pressed(Keys.F2)) return false;
        int n = Rows.Length + 1;
        if (k.Pressed(Keys.Up)) { _index = (_index + n - 1) % n; _note = ""; }
        if (k.Pressed(Keys.Down)) { _index = (_index + 1) % n; _note = ""; }
        if (_index == Rows.Length) { if (k.Pressed(Keys.Enter)) { PadKeys.Reset(); _note = "はじめの設定にもどしました"; } return true; }
        if (k.Pressed(Keys.Enter)) { _wait = true; _add = false; _note = ""; }
        else if (k.Pressed(Keys.Insert))
        {
            if (PadKeys.Of(Rows[_index].Pad).Length >= PadKeys.MaxKeys) _note = $"1 か所に {PadKeys.MaxKeys} 個までです";
            else { _wait = _add = true; _note = ""; }
        }
        return true;
    }

    private void Wait(InputState k)
    {
        var key = k.AnyPressed(); if (key == Keys.None) return;
        if (key == Keys.Escape) { _wait = false; return; }
        if (!PadKeys.Allowed(key)) { _note = $"{PadKeys.Name(key)} は、ほかで使うので選べません"; return; }
        var pad = Rows[_index].Pad; var other = Rows.Where(r => r.Pad != pad && PadKeys.Of(r.Pad).Contains(key)).Select(r => r.Label.Replace("  ", " の ")).FirstOrDefault();
        bool only = other != null && Rows.First(r => PadKeys.Of(r.Pad).Contains(key)) is var o && PadKeys.Of(o.Pad).Length == 1;
        _wait = false;
        if (!PadKeys.Set(pad, key, _add)) { _note = $"{PadKeys.Name(key)} は、{other} のただ 1 つのキーなので、足せません"; return; }
        _note = other == null ? "" : only ? $"{other} と入れかえました" : $"{other} から外しました";
        Settings.Save();
    }

    public void Draw(GameContext ctx, SpriteBatch sb)
    {
        ctx.Fonts.Get(FontRole.Sub, 64).DrawText(sb, "太鼓のキー", new Vector2(360, 110), Color.White);
        var font = ctx.Fonts.Get(FontRole.Sub, 44); var on = new Color(255, 214, 64);
        for (int i = 0; i <= Rows.Length; i++)
        {
            var col = i == _index ? on : Color.White; float y = 230 + i * 74 + (i >= 4 ? 24 : 0) + (i == Rows.Length ? 24 : 0);
            font.DrawText(sb, (i == _index ? "▶ " : "   ") + (i < Rows.Length ? Rows[i].Label : "はじめの設定にもどす"), new Vector2(360, y), col);
            if (i == Rows.Length) continue;
            bool wait = _wait && i == _index;
            font.DrawText(sb, wait ? (_add ? PadKeys.Names(Rows[i].Pad) + "  /  " : "") + "キーを押してください" : PadKeys.Names(Rows[i].Pad), new Vector2(860, y), col);
            if (!_wait && PadKeys.Of(Rows[i].Pad).Any(ctx.Input.IsDown)) font.DrawText(sb, "●", new Vector2(1500, y), (i & 3) is 1 or 2 ? new Color(255, 90, 60) : new Color(90, 200, 230));
        }
        var small = ctx.Fonts.Get(FontRole.Sub, 32);
        if (_note.Length > 0) small.DrawText(sb, _note, new Vector2(360, 952), on);
        small.DrawText(sb, _wait ? "Esc やめる" : "↑↓ 選ぶ    Enter 変える    Insert キーを足す    F2 / Esc もどる", new Vector2(360, 1004), new Color(200, 200, 200));
    }
}
