using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// 演奏中のキーを、画面のコマ (約 16ms) と関係なく、約 1ms ごとに見る。押した時刻が正確に分かるので、判定がコマの分だけ粗くならない。
/// onPress は、見ている側のスレッドから、すぐ呼ばれる (打音を、待たずに鳴らすため)。
/// </summary>
public sealed class KeyWatcher : IDisposable
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);

    private readonly ConcurrentQueue<(Pad Key, double At)> _queue = new();
    private readonly Thread _thread; private volatile bool _stop;
    /// <summary>設定を開いているときなど、キーを受けつけない。</summary>
    public volatile bool Paused;
    /// <summary>設定・録画の画面が開いている間は、どの画面でも受けつけない。</summary>
    public static volatile bool Blocked;

    public KeyWatcher(Pad[] pads, Action<Pad> onPress)
    {
        _thread = new Thread(() =>
        {
            var down = new bool[256]; uint me = (uint)Environment.ProcessId;
            for (int i = 1; i < 256; i++) down[i] = GetAsyncKeyState(i) < 0;      // はじめから押されているキーは、数えない
            timeBeginPeriod(1);
            try
            {
                while (!_stop)
                {
                    GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
                    foreach (var p in pads)
                    foreach (var key in PadKeys.Played(p))       // キー設定を変えたら、すぐ効く
                    {
                        int i = (int)key; bool dev = EnsoDev.KeyDown(key), d = dev || GetAsyncKeyState(i) < 0;
                        if (d && !down[i] && (pid == me || dev) && !Paused && !Blocked) { double at = Env.Now; onPress(p); _queue.Enqueue((p, at)); }
                        down[i] = d;
                    }
                    Thread.Sleep(1);
                }
            }
            finally { timeEndPeriod(1); }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "KeyWatcher" };
        _thread.Start();
    }

    /// <summary>押されたキーを、押した順に 1 つ取り出す。</summary>
    public bool TryNext(out Pad key, out double at) { bool ok = _queue.TryDequeue(out var q); key = q.Key; at = q.At; return ok; }

    public void Dispose() { _stop = true; _thread.Join(200); }
}
