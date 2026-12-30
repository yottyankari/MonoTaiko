using System;
using Microsoft.Xna.Framework;

namespace MonoTaiko;

/// <summary>全画面と窓の切りかえ (Alt+Enter か、F2 の設定)。画面の解像度は変えず、枠のない窓を画面いっぱいに広げる。</summary>
public static class Display
{
    private const double CursorHideSec = 2;          // 全画面で、マウスをこの秒数動かさないと、矢印を消す
    private static Game? _game; private static GraphicsDeviceManager? _g;
    private static double _movedAt; private static Point _mouse;
    // 窓にもどすときの大きさ
    private static int _winW, _winH;

    public static bool Full => _g?.IsFullScreen == true;

    /// <summary>窓を作る前に呼ぶ。</summary>
    public static void Init(Game game, GraphicsDeviceManager g) { _game = game; _g = g; g.HardwareModeSwitch = false; _winW = g.PreferredBackBufferWidth; _winH = g.PreferredBackBufferHeight; }

    /// <summary>設定の値に合わせる。</summary>
    public static void Apply()
    {
        if (_g == null || _game == null || _g.IsFullScreen == Settings.Current.FullScreen) return;
        if (Settings.Current.FullScreen) { var b = _game.Window.ClientBounds; if (b.Width > 0 && b.Height > 0) (_winW, _winH) = (b.Width, b.Height); }
        else { _g.PreferredBackBufferWidth = _winW; _g.PreferredBackBufferHeight = _winH; }
        _g.IsFullScreen = Settings.Current.FullScreen;
        _g.ApplyChanges();
        var p = _g.GraphicsDevice.PresentationParameters;
        Console.WriteLine($"[display] {(Full ? "全画面" : "窓")} {p.BackBufferWidth}x{p.BackBufferHeight}");
    }

    public static void Toggle() { Settings.Current.FullScreen = !Settings.Current.FullScreen; Apply(); }

    /// <summary>毎フレーム: 全画面で、マウスを使っていないときは、矢印を消す。</summary>
    public static void Tick()
    {
        if (_game == null) return;
        var m = Microsoft.Xna.Framework.Input.Mouse.GetState().Position;
        if (m != _mouse) { _mouse = m; _movedAt = Env.Now; }
        _game.IsMouseVisible = !Full || Env.Now - _movedAt < CursorHideSec;
    }
}
