using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>録画の設定 (F11)。録画中に F11 を押すと、止まる。録画中のしるしは、窓にだけ出て、動画には入らない。</summary>
public sealed class RecordMenu : IOverlay, IDisposable
{
    private static readonly string[] Quality = { "軽い", "ふつう", "きれい" }, Auto = { "しない", "演奏が終わったら", "リザルトが終わったら" };
    private readonly (string Label, Func<string> Value, Action<int>? Step)[] _items =
    {
        ("録画開始", () => "", null),
        ("1曲で自動で止める", () => Auto[Math.Clamp(Settings.Current.RecordAutoStop, 0, 2)], d => Settings.Current.RecordAutoStop = Turn(Settings.Current.RecordAutoStop, d, 3)),
        ("大きさ", () => Settings.Current.RecordHeight == 720 ? "1280 x 720" : "1920 x 1080", _ => Settings.Current.RecordHeight = Settings.Current.RecordHeight == 720 ? 1080 : 720),
        ("なめらかさ", () => (Settings.Current.RecordFps == 30 ? 30 : 60) + " fps", _ => Settings.Current.RecordFps = Settings.Current.RecordFps == 30 ? 60 : 30),
        ("画質", () => Quality[Math.Clamp(Settings.Current.RecordQuality, 0, 2)], d => Settings.Current.RecordQuality = Turn(Settings.Current.RecordQuality, d, 3)),
        ("保存したフォルダを開く", () => "", null),
    };
    private static int Turn(int v, int d, int n) => (Math.Clamp(v, 0, n - 1) + d + n) % n;

    private int _index; private Recorder? _rec, _closing; private string _note = ""; private double _noteAt = -99;
    public bool IsOpen { get; private set; }
    public bool Recording => _rec != null;

    /// <summary>F11: 録画中なら止める。そうでなければ、設定を開く。</summary>
    public void Key() { if (_rec != null) Stop(); else { IsOpen = true; _index = 0; } }
    private void Close() { IsOpen = false; Settings.Save(); }

    public void Update(GameContext ctx)
    {
        var k = ctx.Input;
        if (k.Pressed(Keys.F11) || k.Pressed(Keys.Escape)) { Close(); return; }
        if (k.Pressed(Keys.Up)) _index = (_index + _items.Length - 1) % _items.Length;
        if (k.Pressed(Keys.Down)) _index = (_index + 1) % _items.Length;
        bool enter = k.Pressed(Keys.Enter) || k.Pressed(Keys.Space); var step = _items[_index].Step;
        if (step != null) { if (k.Pressed(Keys.Left)) step(-1); else if (enter || k.Pressed(Keys.Right)) step(+1); }
        else if (enter && _index == 0) { Close(); Start(ctx); }
        else if (enter) try { Directory.CreateDirectory(Recorder.Folder); Process.Start(new ProcessStartInfo(Recorder.Folder) { UseShellExecute = true }); } catch (Exception e) { Console.WriteLine($"[rec] 開けませんでした ({e.Message})"); }
    }

    /// <param name="oneSong">設定に関係なく、演奏が終わったら止める (リプレイを動画にするとき)。</param>
    public void Start(GameContext ctx, bool oneSong = false)
    {
        if (_rec != null || _closing != null) return;
        try { _rec = new Recorder(ctx.Gd, ctx.Sb, Settings.Current, oneSong ? 1 : null); }
        catch (Exception e) { Console.WriteLine($"[rec] 始められませんでした ({e.Message})"); Note("録画を始められませんでした"); }
    }
    private void Stop() { _closing = _rec; _rec = null; _closing!.Stop(); Note("録画を保存しています…"); }
    private void Note(string s) { _note = s; _noteAt = Env.Now; }

    /// <summary>毎フレーム (開いていないときも)。</summary>
    public void Tick(GameContext ctx)
    {
        if (_rec != null && _rec.ShouldStop(ctx.Scenes.Current)) Stop();
        if (_closing is { Finished: true } c) { _closing = null; Note(c.Error == null ? $"録画を保存しました  Recordings/{Path.GetFileName(c.FilePath)}" : "録画を保存できませんでした"); }
    }
    /// <summary>画面を写す (設定の画面を重ねる前に呼ぶ)。</summary>
    public void Capture(RenderTarget2D target) => _rec?.Capture(target);

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb;
        Gfx.Begin(sb); sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.Black * 0.6f); sb.End();
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        ctx.Fonts.Get(FontRole.Sub, 64).DrawText(sb, "録画", new Vector2(360, 240), Color.White);
        var font = ctx.Fonts.Get(FontRole.Sub, 48);
        for (int i = 0; i < _items.Length; i++)
        {
            var col = i == _index ? new Color(255, 214, 64) : Color.White; float y = 380 + i * 80;
            font.DrawText(sb, (i == _index ? "▶ " : "   ") + _items[i].Label, new Vector2(360, y), col); font.DrawText(sb, _items[i].Value(), new Vector2(1000, y), col);
        }
        ctx.Fonts.Get(FontRole.Sub, 32).DrawText(sb, "↑↓ 選ぶ    ← → 切りかえ    Enter 決定    F11 / Esc 閉じる    (録画中は F11 で止まります)", new Vector2(360, 400 + _items.Length * 80), new Color(200, 200, 200));
        sb.End();
    }

    /// <summary>録画中のしるしと、保存のお知らせ。窓に直接描く (動画には入らない)。</summary>
    public void DrawSign(GameContext ctx, Matrix toWindow)
    {
        bool note = Env.Now - _noteAt < (_closing != null ? 60 : 4); if (_rec == null && !note) return;
        var sb = ctx.Sb; var f = ctx.Fonts.Get(FontRole.Sub, 28);
        string s = _rec != null ? $"● 録画中 {(int)_rec.Seconds / 60}:{(int)_rec.Seconds % 60:00}" : _note; var m = f.MeasureString(s);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, null, null, toWindow);
        sb.Draw(Gfx.Pixel, new Rectangle(12, Gfx.H - 52, (int)m.X + 24, 40), Color.Black * 0.6f);
        f.DrawText(sb, s, new Vector2(24, Gfx.H - 48), _rec != null ? new Color(255, 90, 80) : Color.White);
        sb.End();
    }

    public void Dispose() { _rec?.Dispose(); _closing?.Dispose(); }
}
