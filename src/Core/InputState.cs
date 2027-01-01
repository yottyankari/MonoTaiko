using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>キーボードの状態 (押した瞬間の判定つき) と、打たれた文字。Game1 が毎フレーム Poll する。</summary>
public sealed class InputState
{
    private KeyboardState _cur, _prev;
    /// <summary>Ctrl+C / Ctrl+V で来る文字。</summary>
    public const char Copy = (char)3, Paste = (char)22;
    private readonly List<char> _pending = new();
    private readonly List<char> _typed = new();

    public void Poll()
    {
        _prev = _cur; _cur = Keyboard.GetState();
        _devPrev = _dev; _dev = EnsoDev.DownKey;
        _typed.Clear(); _typed.AddRange(_pending); _pending.Clear();
        while (EnsoDev.Typed.TryDequeue(out char c)) _typed.Add(c);
        for (int i = _typed.IndexOf(Paste); i >= 0; i = _typed.IndexOf(Paste)) { _typed.RemoveAt(i); _typed.InsertRange(i, Clip.Get()); }       // Ctrl+V は、貼りつける文字に置きかえる
    }

    /// <summary>このフレームは、設定の画面がキーを使っている (Esc で設定を閉じたとき、下の画面も反応しないように)。</summary>
    public bool Taken { get; set; }

    // ---- マウス (仮想解像度 1920x1080 の場所) ----
    private MouseState _mouse; private static readonly string[] DevClicks = (System.Environment.GetEnvironmentVariable("MT_CLICKAT") ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries); private int _devClick;       // 開発用: MT_CLICKAT="640:300@12.5" (起動からの秒)
    public Microsoft.Xna.Framework.Vector2 Mouse { get; private set; } = new(-1, -1);
    public bool MouseMoved { get; private set; } public bool Clicked { get; private set; } public int Wheel { get; private set; }
    /// <param name="active">窓が前にあるか (後ろのときは、押したことにしない)。</param>
    public void PollMouse(bool active, int w, int h)
    {
        var old = _mouse; _mouse = Microsoft.Xna.Framework.Input.Mouse.GetState(); float k = System.Math.Min(w / (float)Gfx.W, h / (float)Gfx.H);
        bool inside = active && _mouse.X >= 0 && _mouse.Y >= 0 && _mouse.X < w && _mouse.Y < h; MouseMoved = inside && _mouse.Position != old.Position;
        if (k > 0 && MouseMoved) Mouse = new((_mouse.X - (w - Gfx.W * k) / 2) / k, (_mouse.Y - (h - Gfx.H * k) / 2) / k);
        Clicked = inside && _mouse.LeftButton == ButtonState.Pressed && old.LeftButton == ButtonState.Released; Wheel = inside ? System.Math.Sign(_mouse.ScrollWheelValue - old.ScrollWheelValue) : 0;
        if (_devClick < DevClicks.Length && DevClicks[_devClick].Split(':', '@') is { Length: 3 } c && Env.Now >= double.Parse(c[2], System.Globalization.CultureInfo.InvariantCulture)) { _devClick++; Mouse = new(int.Parse(c[0]), int.Parse(c[1])); MouseMoved = Clicked = true; }
    }

    /// <summary>Window.TextInput から呼ぶ。</summary>
    public void AddChar(char c) => _pending.Add(c);

    public bool IsDown(Keys k) => _cur.IsKeyDown(k);
    private Keys _dev, _devPrev;       // 開発用 (MT_KEYAT)
    private bool Alt => _cur.IsKeyDown(Keys.LeftAlt) || _cur.IsKeyDown(Keys.RightAlt);
    /// <summary>Alt+Enter が、このフレームで押された (全画面の切りかえ)。このときの Enter は、ほかでは使わない。</summary>
    public bool AltEnter => Alt && _cur.IsKeyDown(Keys.Enter) && _prev.IsKeyUp(Keys.Enter);
    /// <summary>このフレームで押された。</summary>
    public bool Pressed(Keys k) => !(k == Keys.Enter && Alt) && _cur.IsKeyDown(k) && _prev.IsKeyUp(k) || k != Keys.None && k == _dev && k != _devPrev;
    /// <summary>太鼓の、その場所のキーが、このフレームで押された。</summary>
    public bool Pressed(Pad p) { foreach (var k in PadKeys.Played(p)) if (Pressed(k)) return true; return false; }
    /// <summary>どこかの太鼓のキーが、このフレームで押された。</summary>
    public bool PadPressed { get { foreach (var p in System.Enum.GetValues<Pad>()) if (Pressed(p)) return true; return false; } }
    /// <summary>このフレームで押されたキーのどれか (なければ None)。キー設定で使う。</summary>
    public Keys AnyPressed() { foreach (var k in _cur.GetPressedKeys()) if (Pressed(k)) return k; return Pressed(_dev) ? _dev : Keys.None; }
    /// <summary>このフレームで打たれた文字 (IME 変換前や、BackSpace・Enter などの制御文字も含む)。</summary>
    public IReadOnlyList<char> Typed => _typed;
}
