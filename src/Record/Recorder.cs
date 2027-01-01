using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using D3D = SharpDX.Direct3D11;

namespace MonoTaiko;

/// <summary>
/// 録画 (F11)。ゲームの画面 (仮想解像度) と、このゲームの音だけを、Recordings/ に mp4 で保存する。
/// 画面は、GPU の中で写しておいて、2〜3 コマあとに受けとる (描画を待たせない)。色の変換と圧縮は、うしろのスレッド。
/// </summary>
public sealed class Recorder : IDisposable
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Recordings");
    private const int Ring = 4, MaxWaiting = 36;            // GPU の中の写し / 圧縮を待っているコマ。こえたら、そのコマは捨てる (前のコマで、うめる)

    private readonly GraphicsDevice _gd; private readonly SpriteBatch _sb; private readonly int _w, _h, _fps, _autoStop; private readonly string _path;
    private readonly long _t0 = Stopwatch.GetTimestamp();
    private readonly int _bitrate; private MfWriter? _mf; private readonly Thread _worker; private readonly BlockingCollection<Job> _jobs = new();
    private readonly ConcurrentBag<byte[]> _free = new(); private int _made;
    private WasapiRecorder? _audio; private volatile bool _stopped; private volatile string? _error;
    private RenderTarget2D? _small;
    private readonly D3D.DeviceContext _dc; private readonly D3D.Texture2D[] _stage = new D3D.Texture2D[Ring]; private readonly long[] _stageN = new long[Ring]; private int _head, _count;
    private long _last = -1; private int _dropped, _filled, _calls; private double _copy, _copyMost; private volatile float _costMs, _writeMs;

    private readonly record struct Job(byte[]? Pixels, long N, short[]? Pcm, int Frames, long Start);

    public string FilePath => _path;
    public double Seconds => Stopwatch.GetElapsedTime(_t0).TotalSeconds;
    /// <summary>止めたあと、ファイルを書き終えたか。</summary>
    public bool Finished => !_worker.IsAlive;
    public string? Error => _error;

    private bool Cut(string what) => DevCut == what && Seconds is > 5 and < 15;
    private static readonly string? DevCut = Environment.GetEnvironmentVariable("MT_RECCUT");       // 開発用: audio / video が、録画の 5〜15 秒の間、来ないことにする
    private static readonly double[] Mbps = { 8, 16, 30 };      // 1080p・60fps のとき (軽い・ふつう・きれい)

    public Recorder(GraphicsDevice gd, SpriteBatch sb, Settings s, int? autoStop = null)
    {
        _gd = gd; _sb = sb; _h = s.RecordHeight == 720 ? 720 : 1080; _w = _h * 16 / 9; _fps = s.RecordFps == 30 ? 30 : 60; _autoStop = autoStop ?? s.RecordAutoStop;
        Directory.CreateDirectory(Folder); _path = Path.Combine(Folder, $"{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
        const BindingFlags f = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var dev = (D3D.Device)(typeof(GraphicsDevice).GetField("_d3dDevice", f)?.GetValue(gd) ?? throw new NotSupportedException("画面を受けとれません"));
        _dc = (D3D.DeviceContext)(typeof(GraphicsDevice).GetField("_d3dContext", f)?.GetValue(gd) ?? throw new NotSupportedException("画面を受けとれません"));
        _bitrate = (int)(Mbps[Math.Clamp(s.RecordQuality, 0, 2)] * 1e6 * (_h == 720 ? 0.5 : 1) * (_fps == 30 ? 0.6 : 1));
        for (int i = 0; i < Ring; i++)
            _stage[i] = new D3D.Texture2D(dev, new D3D.Texture2DDescription
            {
                Width = _w, Height = _h, MipLevels = 1, ArraySize = 1, Format = SharpDX.DXGI.Format.R8G8B8A8_UNorm, SampleDescription = new SharpDX.DXGI.SampleDescription(1, 0),
                Usage = D3D.ResourceUsage.Staging, CpuAccessFlags = D3D.CpuAccessFlags.Read,
            });
        if (_h != Gfx.H) _small = new RenderTarget2D(gd, _w, _h);
        _worker = new Thread(Work) { IsBackground = true, Name = "Recorder", Priority = ThreadPriority.BelowNormal }; _worker.Start();
        System.Threading.Tasks.Task.Run(StartAudio);
        Console.WriteLine($"[rec] 開始 {_w}x{_h} {_fps}fps {_path}");
    }

    // ---------------------------------------------------------------- 音 (このゲームの音だけ。使えない Windows では、パソコンの音全部)
    private long _wrote;
    private async System.Threading.Tasks.Task StartAudio()
    {
        WasapiRecorderBuilder New() => new WasapiRecorderBuilder().WithFormat(new WaveFormat(48000, 16, 2));
        try { Begin(await New().WithProcessLoopback((uint)Environment.ProcessId, ProcessLoopbackMode.IncludeTargetProcessTree).BuildAsync()); }
        catch (Exception e)
        {
            Console.WriteLine($"[rec] このゲームだけの音を録れないので、パソコンの音を録ります ({e.Message})");
            try { Begin(New().WithLoopbackCapture().Build()); } catch (Exception x) { Console.WriteLine($"[rec] 音を録れません ({x.Message})"); }
        }
        void Begin(WasapiRecorder r) { r.DataAvailable += OnAudio; r.StartRecording(); lock (_jobs) { _audio = r; if (_stopped) CloseAudio(); } }
    }
    private void CloseAudio() { var a = _audio; _audio = null; if (a != null) System.Threading.Tasks.Task.Run(() => { try { a.StopRecording(); a.Dispose(); } catch { } }); }

    private void OnAudio(ReadOnlySpan<byte> data, AudioClientBufferFlags flags, long devicePosition, long qpc)
    {
        int n = data.Length / 4; if (n == 0 || _stopped || Cut("audio")) return;
        double at = qpc > 0 ? qpc / 1e7 - _t0 / (double)Stopwatch.Frequency : Seconds - n / 48000.0;       // このかたまりの、頭の時刻 (録画を始めてから)
        if (at < -1 || at > Seconds + 1) at = Seconds - n / 48000.0;
        long want = (long)(at * 48000); int skip = 0;
        if (_wrote == 0 && want < 0) skip = (int)Math.Min(n, -want);
        else if (want - _wrote > (_wrote == 0 ? 0 : 2400)) { long gap = want - _wrote; while (gap > 0) { int g = (int)Math.Min(gap, 48000); Push(new short[g * 2], g); gap -= g; } }       // 音の来なかった間は、無音
        if (skip >= n) return;
        var pcm = new short[(n - skip) * 2];
        if ((flags & AudioClientBufferFlags.Silent) == 0) System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(data)[(skip * 2)..(n * 2)].CopyTo(pcm);
        Push(pcm, n - skip);
        void Push(short[] p, int frames) { Add(new Job(null, 0, p, frames, _wrote)); _wrote += frames; }
    }
    private void Add(Job j) { try { if (!_jobs.IsAddingCompleted) _jobs.Add(j); } catch (InvalidOperationException) { } }

    // ---------------------------------------------------------------- 画面 (描画のスレッド)
    /// <summary>描き終えた画面を写す。呼んだあとも、target が描画先のまま。</summary>
    public void Capture(RenderTarget2D target)
    {
        if (_stopped || Cut("video")) return;
        long c = Stopwatch.GetTimestamp(); Copy(target); double ms = Stopwatch.GetElapsedTime(c).TotalMilliseconds;
        _calls++; _copy += ms; _copyMost = Math.Max(_copyMost, ms);
        if (Game1.FrameLog && _calls % 60 == 0) Console.WriteLine($"[rec] {Seconds:0.0}s 待ち {_jobs.Count} 入れ物 {_made} GC {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)} 止まった {GC.GetTotalPauseDuration().TotalMilliseconds:0}ms CPU {Environment.CpuUsage.TotalTime.TotalSeconds:0.0}s 写す {_copy / _calls:0.00}ms 色 {_costMs:0.0}ms 書く {_writeMs:0.0}ms");
    }
    private void Copy(RenderTarget2D target)
    {
        Receive(false);
        double at = Seconds * _fps; long n = _last + 1;
        if (at < n - 0.7) return;                      // 画面のほうが速い (144Hz など)
        if (at > n + 1.5) n = (long)at;                // おくれた分は、あとで前のコマでうめる
        RenderTarget2D from = target;
        if (_small != null)
        {
            _gd.SetRenderTarget(_small); _sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp); _sb.Draw(target, new Rectangle(0, 0, _w, _h), Color.White); _sb.End();
            _gd.SetRenderTarget(target); from = _small;
        }
        if (_count == Ring) Receive(true);
        int i = (_head + _count) % Ring;
        lock (_dc) _dc.CopyResource(Native(from), _stage[i]);
        _stageN[i] = _last = n; _count++;
    }
    private static readonly MethodInfo? GetTexture = typeof(Texture).GetMethod("GetTexture", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static D3D.Resource Native(Texture t) => (D3D.Resource)GetTexture!.Invoke(t, null)!;

    // 写し終わったものを、古い順に受けとる。wait = 1 つは、かならず
    private void Receive(bool wait)
    {
        while (_count > 0)
        {
            lock (_dc)
            {
                var box = _dc.MapSubresource(_stage[_head], 0, D3D.MapMode.Read, wait ? D3D.MapFlags.None : D3D.MapFlags.DoNotWait);
                if (box.IsEmpty) return;
                try
                {
                    if (_free.TryTake(out var px) || _made < MaxWaiting && (px = new byte[_w * _h * 4]) != null && ++_made > 0)
                    {
                        if (box.RowPitch == _w * 4) System.Runtime.InteropServices.Marshal.Copy(box.DataPointer, px!, 0, px!.Length);
                        else for (int y = 0; y < _h; y++) System.Runtime.InteropServices.Marshal.Copy(box.DataPointer + y * box.RowPitch, px!, y * _w * 4, _w * 4);
                        Add(new Job(px, _stageN[_head], null, 0, 0));
                    }
                    else _dropped++;
                }
                finally { _dc.UnmapSubresource(_stage[_head], 0); }
            }
            _head = (_head + 1) % Ring; _count--; wait = false;
        }
    }

    // ---------------------------------------------------------------- 圧縮と保存 (うしろのスレッド)
    private void Work()
    {
        var yuv = new byte[_w * _h * 3 / 2]; long done = -1; long frame = 10_000_000L / _fps; double cost = 0; long T(long n) => n * 10_000_000 / _fps;
        Array.Fill(yuv, (byte)16, 0, _w * _h); Array.Fill(yuv, (byte)128, _w * _h, _w * _h / 2);        // 1 コマめが来るまでは、黒
        // 絵か音の片方だけが 2.5 秒ほど来ないと (窓を最小化した・音の出る先が変わった など)、Windows の書きこみは、来ないほうを待って、止まったままになる。
        // なので、1 秒おくれたら、おくれたほうを、前の絵か無音でうめる
        long heard = 0; var quiet = new short[4800 * 2];
        void Hush(long to) { while (heard < to) { int n = (int)Math.Min(4800, to - heard); _mf!.WriteAudio(quiet, n, heard); heard += n; } }
        void Still(long to) { while (done + 1 < to) { done++; _filled++; _mf!.WriteVideo(yuv, T(done), frame); if (heard < (done - _fps) * 48000 / _fps) Hush((done - _fps / 2) * 48000 / _fps); } }
        void Sound(Job j)
        {
            long end = j.Start + j.Frames;
            for (long at = heard; at < end; at += 4800) if (done < (at / 48000.0 - 1) * _fps) Still((long)((at / 48000.0 - 0.5) * _fps));
            Hush(j.Start); int skip = (int)Math.Min(j.Frames, heard - j.Start); if (skip == j.Frames) return;        // もう無音でうめた分は、捨てる
            _mf!.WriteAudio(skip == 0 ? j.Pcm! : j.Pcm![(skip * 2)..], j.Frames - skip, heard); heard = end;
        }
        try { _mf = new MfWriter(_path, _w, _h, _fps, _bitrate); }        // 用意に 0.7 秒ほどかかるので、描画を止めないように、ここで
        catch (Exception e) { _error = e.Message; Console.WriteLine($"[rec] 始められませんでした ({e.Message})"); }
        try
        {
            foreach (var j in _jobs.GetConsumingEnumerable())
            {
                if (_error != null) { if (j.Pixels != null) _free.Add(j.Pixels); continue; }
                try
                {
                    if (j.Pcm != null) { Sound(j); continue; }
                    if (j.N <= done) { _free.Add(j.Pixels!); continue; }        // もう、うめたコマ
                    if (done >= 0) Still(j.N);       // とんだコマ
                    long c = Stopwatch.GetTimestamp(); Nv12.From(j.Pixels!, yuv, _w, _h); cost += Stopwatch.GetElapsedTime(c).TotalMilliseconds; _costMs = (float)Stopwatch.GetElapsedTime(c).TotalMilliseconds; _free.Add(j.Pixels!);
                    if (done < 0) Still(j.N);
                    c = Stopwatch.GetTimestamp();
                    _mf!.WriteVideo(yuv, T(j.N), frame); done = j.N; if (heard < (done - _fps) * 48000 / _fps) Hush((done - _fps / 2) * 48000 / _fps); _writeMs = (float)Stopwatch.GetElapsedTime(c).TotalMilliseconds;
                }
                catch (Exception e) { _error = e.Message; Console.WriteLine($"[rec] 書けませんでした ({e.Message})"); }
            }
            if (_error == null && done >= 0) { long c = Stopwatch.GetTimestamp(); _mf!.Finish(); Console.WriteLine($"[rec] 閉じるのに {Stopwatch.GetElapsedTime(c).TotalSeconds:0.00} 秒"); }
        }
        catch (Exception e) { _error ??= e.Message; Console.WriteLine($"[rec] 閉じられませんでした ({e.Message})"); }
        finally { _mf?.Dispose(); }
        Console.WriteLine($"[rec] 終了 {done + 1} コマ (うめた {_filled}・受けとれなかった {_dropped}) 画面を写す {_copy / Math.Max(1, _calls):0.00}ms (最大 {_copyMost:0.0}) 色の変換 {cost / Math.Max(1, done + 1):0.0}ms 音 {_wrote / 48000.0:0.00} 秒");
    }

    /// <summary>止める。ファイルは、うしろで書き終える (Finished)。</summary>
    public void Stop()
    {
        if (_stopped) return;
        lock (_jobs) { _stopped = true; CloseAudio(); }
        while (_count > 0) Receive(true);
        _jobs.CompleteAdding();
        foreach (var t in _stage) t.Dispose(); _small?.Dispose();
    }
    /// <summary>止めて、書き終えるまで待つ (ゲームを終わるとき)。</summary>
    public void Dispose() { Stop(); _worker.Join(15000); }

    // ---------------------------------------------------------------- 1 曲で止める
    private bool _played, _result;
    /// <summary>自動で止めるときか。毎フレーム、いまの画面で調べる。</summary>
    public bool ShouldStop(IScene? now)
    {
        if (_error != null) return true;
        if (_autoStop == 0) return false;
        if (now is EnsoScene) { _played = true; _result = false; return false; }      // 段位道場は、3 曲で 1 回。やりなおしても、つづける
        if (!_played) return false;
        if (_autoStop == 1) return true;                                              // 演奏が終わったら
        if (now is ResultScene or DanResultScene) { _result = true; return false; }
        return true;                                                                  // リザルトを出たら (とちゅうでやめたときも)
    }
}
