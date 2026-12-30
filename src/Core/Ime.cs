using System;
using System.Runtime.InteropServices;

namespace MonoTaiko;

/// <summary>
/// 日本語入力 (IME)。ゲームの窓 (WinForms の Form) は、IME を切った状態にされるので、文字を打つ間だけつなぐ。
/// 打っていないときは切ったままにする (半角/全角が入っていても、太鼓のキーが変換に取られないように)。
/// </summary>
public static class Ime
{
    private static IntPtr _window; private static bool _asked, _busy;

    /// <summary>文字を打つ画面が、毎フレーム呼ぶ。x, y = 変換中の文字を出す場所 (仮想解像度)。変換中 (直前まで変換中だったときも) なら true: Esc や矢印は IME のものなので、使わないこと。</summary>
    public static bool Use(float x, float y)
    {
        _asked = true; bool was = _busy; _busy = false;
        var h = GetActiveWindow(); if (h == IntPtr.Zero || !GetClientRect(h, out var r)) return was;
        var c = ImmGetContext(h);
        if (c == IntPtr.Zero) { ImmAssociateContextEx(h, IntPtr.Zero, 0x10); c = ImmGetContext(h); if (c == IntPtr.Zero) return was; }       // 0x10 = IACE_DEFAULT。窓が前に来るたびに切られるので、そのつどつなぐ
        if (_window != h) { _window = h; SetWindowSubclass(h, Hook, 1, 0); }
        float k = Math.Min(r.R / (float)Gfx.W, r.B / (float)Gfx.H);
        var f = new Form { Style = 2, X = (int)((r.R - Gfx.W * k) / 2 + x * k), Y = (int)((r.B - Gfx.H * k) / 2 + y * k) };       // 2 = CFS_POINT
        ImmSetCompositionWindow(c, ref f);
        _busy = ImmGetCompositionStringW(c, 8, IntPtr.Zero, 0) > 0;       // 8 = GCS_COMPSTR
        ImmReleaseContext(h, c); return was || _busy;
    }

    // 決まった文字は WM_IME_CHAR で届く。そのまま流すと、同じ文字が WM_CHAR でもう 1 回来て、2 回入ってしまう (WinForms の数えまちがい)。ここで受け取って、先へは流さない
    /// <summary>決まった文字を渡す先 (Game1 が InputState につなぐ)。</summary>
    public static Action<char>? Decided;
    private static readonly SubclassProc Hook = (h, msg, w, l, id, data) =>
    {
        if (msg != 0x286) return DefSubclassProc(h, msg, w, l);
        Decided?.Invoke((char)w); return IntPtr.Zero;
    };

    /// <summary>Game1 が、毎フレームの最後に呼ぶ。Use が呼ばれなくなったら切る。</summary>
    public static void Tick()
    {
        if (!_asked && _window != IntPtr.Zero)
        {
            var c = ImmGetContext(_window);
            if (c != IntPtr.Zero) { ImmNotifyIME(c, 0x15, 4, 0); ImmReleaseContext(_window, c); }       // 変換中の文字は、すてる
            ImmAssociateContextEx(_window, IntPtr.Zero, 0); _window = IntPtr.Zero; _busy = false;
        }
        _asked = false;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Form { public int Style, X, Y, L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }
    private delegate IntPtr SubclassProc(IntPtr h, uint msg, IntPtr w, IntPtr l, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr h, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out Rect r);
    [DllImport("imm32.dll")] private static extern IntPtr ImmGetContext(IntPtr h);
    [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(IntPtr h, IntPtr c);
    [DllImport("imm32.dll")] private static extern bool ImmAssociateContextEx(IntPtr h, IntPtr c, uint flags);
    [DllImport("imm32.dll")] private static extern bool ImmSetCompositionWindow(IntPtr c, ref Form f);
    [DllImport("imm32.dll")] private static extern int ImmGetCompositionStringW(IntPtr c, uint index, IntPtr buf, uint len);
    [DllImport("imm32.dll")] private static extern bool ImmNotifyIME(IntPtr c, uint action, uint index, uint value);
}
