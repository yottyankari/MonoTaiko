using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>演奏のポーズ画面と、選曲画面の「Entryにもどる」の窓。項目を縦に並べて、カッで選び、ドンで決める (矢印キーと Enter でも)。Esc は「もどる」と同じ。</summary>
public sealed class PauseMenu
{
    public enum Choice { None, Resume, Restart, Quit }
    public static readonly (string Text, Choice Do)[] Entry = { ("選曲をつづける", Choice.Resume), ("Entryにもどる", Choice.Quit) };       // 選曲画面で Esc を押したとき
    public static readonly (string Text, Choice Do)[] Lan = { ("つづける", Choice.Resume), ("LAN対戦をやめる", Choice.Quit) };       // LAN 対戦 (選曲・演奏)
    private static readonly (string Text, Choice Do)[] Play = { ("もどる", Choice.Resume), ("最初からやりなおす", Choice.Restart), ("選曲画面にもどる", Choice.Quit) };
    private const float Size = 68, Outline = 7, Pitch = 130, DimAlpha = 0.6f;      // 仮: 文字の大きさ・縁の太さ・行の間隔・うしろの暗さ
    private static readonly Color Selected = new(255, 214, 0), Normal = Color.White;
    private int _sel; private readonly (string Text, Choice Do)[] Items;
    public PauseMenu((string Text, Choice Do)[]? items = null) => Items = items ?? Play;

    /// <param name="hit">音を鳴らす (true = ドン)。</param>
    public Choice Update(InputState k, bool left, bool right, Action<bool> hit)
    {
        if (k.Pressed(Keys.Escape)) return Choice.Resume;
        bool P(Pad l, Pad r) => left && k.Pressed(l) || right && k.Pressed(r);       // 遊んでいる側の太鼓だけ
        int move = P(Pad.KaL, Pad.KaL2) ? -1 : P(Pad.KaR, Pad.KaR2) ? 1 : k.PadPressed ? 0 : k.Pressed(Keys.Up) ? -1 : k.Pressed(Keys.Down) ? 1 : 0;      // 矢印キーを太鼓に使っているときは、太鼓のほう
        if (move != 0) { _sel = (_sel + move + Items.Length) % Items.Length; hit(false); }
        else if (P(Pad.DonL, Pad.DonL2) || P(Pad.DonR, Pad.DonR2) || k.Pressed(Keys.Enter)) { hit(true); return Items[_sel].Do; }
        return Choice.None;
    }

    public void Draw(GameContext ctx)
    {
        Gfx.Begin(ctx.Sb);
        Gfx.FillBlack(ctx.Sb, DimAlpha);
        var font = ctx.Fonts.Get(FontRole.Main, Size);
        for (int i = 0; i < Items.Length; i++)
        {
            var m = TextDraw.MeasureSpaced(font, Items[i].Text, FontRole.Main);
            var pos = new Vector2(Gfx.W / 2f - m.X / 2f, Gfx.H / 2f + (i - (Items.Length - 1) / 2f) * Pitch - m.Y / 2f);
            TextDraw.OutlinedSpaced(ctx.Sb, font, FontRole.Main, Items[i].Text, pos, i == _sel ? Selected : Normal, Color.Black, Outline);
        }
        ctx.Sb.End();
    }
}
