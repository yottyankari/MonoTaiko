using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;

namespace MonoTaiko;

/// <summary>LAN 対戦で送るものの種類。</summary>
public enum LanMsg : byte { Hello = 1, Library, Pad, Op, Want, FileHead, FileData, FileEnd, FileFail, Ready, Loaded, Play, Final, Back, Bye, Ping }

/// <summary>
/// 2 台の PC をつなぐ線 (TCP)。1 つの便り = 長さ (4 バイト) + 種類 (1 バイト) + 中身。
/// 読むのと書くのは、べつのスレッド。ファイルは、ほかの便りがないときに少しずつ送るので、曲を送っている間も操作は遅れない。
/// </summary>
public sealed class LanLink : IDisposable
{
    public const int Chunk = 64 * 1024; private const int MaxFrame = 32 * 1024 * 1024;
    private const double PingSec = 1, DeadSec = 8;       // 何も来ない時間がこれだけ続いたら、切れたことにする (仮)

    private readonly TcpClient _tcp; private readonly NetworkStream _io;
    private readonly ConcurrentQueue<(LanMsg Type, byte[] Data)> _in = new();
    private readonly object _gate = new(); private readonly Queue<(LanMsg, byte[])> _out = new(); private readonly Queue<IEnumerator<(LanMsg, byte[])>> _files = new();
    private volatile bool _dead; private double _heard = Env.Now;
    /// <summary>読むスレッドから、すぐ呼ぶ (ファイルの中身)。true なら、受け取りずみ。</summary>
    public Func<LanMsg, byte[], bool>? OnRead;
    public bool Dead => _dead;
    public string Remote { get; }

    public LanLink(TcpClient tcp)
    {
        _tcp = tcp; _tcp.NoDelay = true; _tcp.SendTimeout = 10000; _io = tcp.GetStream(); Remote = (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
    }
    /// <summary>OnRead を決めてから呼ぶ。</summary>
    public void Start()
    {
        new Thread(ReadLoop) { IsBackground = true, Name = "LanRead" }.Start();
        new Thread(WriteLoop) { IsBackground = true, Name = "LanWrite" }.Start();
    }

    public void Send(LanMsg type, byte[]? data = null) { lock (_gate) { if (_dead) return; _out.Enqueue((type, data ?? Array.Empty<byte>())); Monitor.Pulse(_gate); } }
    public void Send<T>(LanMsg type, T value) => Send(type, JsonSerializer.SerializeToUtf8Bytes(value));
    /// <summary>ファイルを送る便りを、ほかの便りの合間に、順に送る。</summary>
    public void SendFiles(IEnumerable<(LanMsg, byte[])> parts) { lock (_gate) { if (_dead) return; _files.Enqueue(parts.GetEnumerator()); Monitor.Pulse(_gate); } }
    public bool TryNext(out LanMsg type, out byte[] data) { bool ok = _in.TryDequeue(out var m); type = m.Type; data = m.Data; return ok; }

    private void WriteLoop()
    {
        try
        {
            var head = new byte[5];
            while (true)
            {
                (LanMsg Type, byte[] Data) m; IEnumerator<(LanMsg, byte[])>? file = null;
                lock (_gate)
                {
                    if (_out.Count == 0 && _files.Count == 0 && !_dead) Monitor.Wait(_gate, (int)(PingSec * 1000));
                    if (_dead && _out.Count == 0) return;
                    if (_out.Count > 0) m = _out.Dequeue();
                    else if (_files.Count > 0) { file = _files.Peek(); m = default; }
                    else m = (LanMsg.Ping, Array.Empty<byte>());
                }
                if (file != null)
                {
                    if (!file.MoveNext()) { lock (_gate) _files.Dequeue(); file.Dispose(); continue; }
                    m = file.Current;
                }
                BitConverter.TryWriteBytes(head, m.Data.Length); head[4] = (byte)m.Type;
                _io.Write(head); _io.Write(m.Data);
                if (m.Type == LanMsg.Bye) { _io.Flush(); return; }
                if (Env.Now - Volatile.Read(ref _heard) > DeadSec * Env.Speed) { Kill("返事がない"); return; }
            }
        }
        catch (Exception e) { Kill(e.Message); }
        finally { lock (_gate) while (_files.Count > 0) _files.Dequeue().Dispose(); }
    }

    private void ReadLoop()
    {
        try
        {
            var head = new byte[5];
            while (!_dead)
            {
                _io.ReadExactly(head); int n = BitConverter.ToInt32(head, 0); var type = (LanMsg)head[4];
                if (n < 0 || n > MaxFrame) { Kill("おかしな長さの便り"); return; }
                var data = n == 0 ? Array.Empty<byte>() : new byte[n]; _io.ReadExactly(data); Volatile.Write(ref _heard, Env.Now);
                if (type == LanMsg.Ping) continue;
                if (OnRead?.Invoke(type, data) == true) continue;
                _in.Enqueue((type, data)); if (type == LanMsg.Bye) { Kill("相手が部屋を出た"); return; }
            }
        }
        catch (Exception e) { Kill(e.Message); }
    }

    private void Kill(string why)
    {
        lock (_gate) { if (_dead) return; _dead = true; Monitor.PulseAll(_gate); }
        Console.WriteLine($"[lan] 切れた: {why}"); try { _tcp.Close(); } catch { }
    }

    /// <summary>さよならを送ってから、切る。</summary>
    public void Dispose()
    {
        lock (_gate) { if (_dead) return; _out.Clear(); _out.Enqueue((LanMsg.Bye, Array.Empty<byte>())); Monitor.PulseAll(_gate); }
        new Thread(() => { Thread.Sleep(300); Kill("自分が部屋を出た"); }) { IsBackground = true }.Start();
    }
}
