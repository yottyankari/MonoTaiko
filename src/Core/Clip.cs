using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MonoTaiko;

/// <summary>クリップボードの文字。WinForms の Clipboard は、このゲームのスレッドでは使えないので、Windows を直接呼ぶ。</summary>
public static class Clip
{
    private const int Max = 1000;          // 貼りつける文字の数の上限 (まちがえて長い文章を貼ったとき用。仮)
    private const uint UnicodeText = 13;

    /// <summary>貼りつける文字。改行やタブは、空白 1 つにする。文字がなければ空。</summary>
    public static string Get()
    {
        if (!Open()) return "";
        try
        {
            var h = GetClipboardData(UnicodeText); if (h == IntPtr.Zero) return ""; var p = GlobalLock(h); if (p == IntPtr.Zero) return "";
            string s; try { s = Marshal.PtrToStringUni(p) ?? ""; } finally { GlobalUnlock(h); }
            var b = new StringBuilder();
            foreach (char c in s.Trim())
            {
                if (b.Length >= Max) break;
                if (!char.IsControl(c)) b.Append(c); else if (b.Length > 0 && b[^1] != ' ') b.Append(' ');
            }
            if (b.Length > 0 && char.IsHighSurrogate(b[^1])) b.Length--;
            return b.ToString();
        }
        finally { CloseClipboard(); }
    }

    public static void Set(string s)
    {
        if (s.Length == 0 || !Open()) return;
        try
        {
            var h = GlobalAlloc(2, (nuint)((s.Length + 1) * 2)); if (h == IntPtr.Zero) return;       // 2 = GMEM_MOVEABLE
            var p = GlobalLock(h); if (p == IntPtr.Zero) { GlobalFree(h); return; }
            Marshal.Copy((s + "\0").ToCharArray(), 0, p, s.Length + 1); GlobalUnlock(h);
            if (!EmptyClipboard() || SetClipboardData(UnicodeText, h) == IntPtr.Zero) GlobalFree(h);       // うまくいったら、中身は Windows のもの
        }
        finally { CloseClipboard(); }
    }

    // ほかのアプリが使っている間は開けないので、少しだけ待つ
    private static bool Open() { for (int i = 0; i < 5; i++) { if (OpenClipboard(GetActiveWindow())) return true; Thread.Sleep(2); } return false; }

    [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint f);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint f, IntPtr h);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, nuint n);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr h);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
}
