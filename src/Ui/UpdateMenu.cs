using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>更新の画面 (タイトルで F9)。新しいバージョンがあるときだけ開く。</summary>
public sealed class UpdateMenu : IOverlay
{
    public bool IsOpen { get; private set; }
    private static readonly Color Yellow = new(255, 214, 64), Gray = new(200, 200, 200);
    public void Toggle() { if (IsOpen || Updater.State != Updater.Phase.None) IsOpen = !IsOpen; }

    public void Update(GameContext ctx)
    {
        var k = ctx.Input; bool ok = k.Pressed(Keys.Enter), no = k.Pressed(Keys.Escape) || k.Pressed(Keys.F9);
        switch (Updater.State)
        {
            case Updater.Phase.Downloading: if (no) Updater.Cancel(); return;
            case Updater.Phase.Ready: if (Updater.Launch()) ctx.Exit(); return;
        }
        if (no) IsOpen = false; else if (ok) Updater.Download();
    }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; Gfx.Begin(sb); sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.Black * 0.85f); sb.End();
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        void T(string s, int size, float y, Color c) => ctx.Fonts.Get(FontRole.Sub, size).DrawText(sb, s, new Vector2(360, y), c);
        T("新しいバージョンがあります", 64, 170, Color.White);
        T($"いま  {Updater.Current}    →    新しいバージョン  {Updater.Latest}", 44, 300, Yellow);
        switch (Updater.State)
        {
            case Updater.Phase.Downloading or Updater.Phase.Ready:
                T(Updater.State == Updater.Phase.Ready ? "入れかえて、もう一度開きます" : $"ダウンロードしています  {(int)(Updater.Progress * 100)}%", 44, 420, Color.White);
                sb.Draw(Gfx.Pixel, new Rectangle(360, 500, 1200, 20), Color.White * 0.2f); sb.Draw(Gfx.Pixel, new Rectangle(360, 500, (int)(1200 * Updater.Progress), 20), Yellow);
                T("Esc やめる", 32, 560, Gray); break;
            case Updater.Phase.Failed:
                T("更新できませんでした", 44, 420, Color.White); T(Updater.Error, 32, 490, Gray); T("Enter もう一度    Esc 閉じる", 32, 580, Gray); break;
            default:
                T("更新すると、ダウンロードのあと、MonoTaiko を開きなおします。", 36, 420, Color.White);
                T("曲・記録・設定は、そのまま残ります。", 36, 480, Color.White);
                T("変わったファイルは、「前のバージョン」フォルダに残ります。", 36, 540, Color.White);
                T("Enter 更新する    Esc あとで", 40, 640, Yellow); break;
        }
        sb.End();
    }

    /// <summary>タイトルの上に出す、お知らせ (右上の札に、重ならない所)。</summary>
    public static void DrawNotice(GameContext ctx)
    {
        if (Updater.State == Updater.Phase.None) return;
        var sb = ctx.Sb; var f = ctx.Fonts.Get(FontRole.Sub, 32); string s = $"新しいバージョン {Updater.Latest} があります    F9 で更新"; var m = f.MeasureString(s);
        var box = new Rectangle(1170 - (int)m.X - 56, 16, (int)m.X + 56, 58);
        Gfx.Begin(sb); sb.Draw(Gfx.Pixel, box, Color.Black * 0.75f); sb.End();
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp); f.DrawText(sb, s, new Vector2(box.X + 28, box.Center.Y - m.Y / 2), Yellow); sb.End();
    }
}
