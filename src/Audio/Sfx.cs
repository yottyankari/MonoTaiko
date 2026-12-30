using System;
using System.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MonoTaiko;

/// <summary>
/// 効果音。音の機器を開いたままにして、そこに音を混ぜる (押してから鳴るまでが短い。重ねて鳴らせる)。
/// 音は、あらかじめ Load でメモリに読んでおく。
/// </summary>
public static class Sfx
{
    private static MixingSampleProvider? _mixer;
    private static IWavePlayer? _out; private static bool _wave32, _closing;       // _wave32: 位置が 32bit で 1 周する (WaveOut)
    private static Counter? _counter;

    /// <summary>音の機器を開く。起動のときに、1 回だけ呼ぶ。</summary>
    public static void Open()
    {
        if (_mixer != null) return;
        try
        {
            _mixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(AudioUtil.OutRate, 2)) { ReadFully = true };
            _counter = new Counter(_mixer);
            OpenDevice();
        }
        catch (Exception e) { Console.WriteLine($"[Audio] 効果音の機器を開けませんでした ({e.Message})"); _mixer = null; }
    }

    // ---- 機器の時計 (演奏で、譜面と音を合わせる) ----
    /// <summary>いま混ぜているかたまりの、最初のサンプルの番号 (機器を開いてからの通し番号)。ISampleProvider.Read の中で使う。</summary>
    public static long BatchStart { get; private set; }
    /// <summary>これまでに混ぜたサンプルの数。</summary>
    public static long Written => Interlocked.Read(ref _written);
    private static long _written, _posBase; private static long _posLast; private static double _zero = double.NaN;

    /// <summary>0 番めのサンプルが聞こえた時刻 (Env.Now の時計)。毎フレーム呼ぶと、少しずつならして、正確になる。機器がなければ NaN。</summary>
    public static double StreamZero()
    {
        if (_out == null || _mixer == null || Env.Speed != 1) return double.NaN;
        long raw;
        try { raw = ((IWavePosition)_out).GetPosition(); } catch { return _zero; }
        if (_wave32) { raw = (uint)raw; if (raw < _posLast && _posLast - raw > uint.MaxValue / 2) _posBase += 1L << 32; }      // 約 3 時間で、1 周する
        _posLast = raw;
        double z = Env.Now - (_posBase + raw) / (double)_out.OutputWaveFormat.AverageBytesPerSecond - _startFrame / (double)AudioUtil.OutRate;
        if (double.IsNaN(_zero) || Math.Abs(z - _zero) > 0.1) _zero = z; else _zero += (z - _zero) * 0.02;
        return _zero;
    }

    /// <summary>frame 番めのサンプルから鳴らす (過ぎていれば、すぐ)。</summary>
    public static void PlayAt(float[]? samples, long frame, float gain = 1f)
    {
        if (samples == null || _mixer == null) return;
        _mixer.AddMixerInput(new Once(samples, _mixer.WaveFormat) { At = frame, Gain = gain, Song = frame > 0, Shift = Interlocked.Read(ref _songShift), Gen = _songGen });
    }

    // ---- 演奏のポーズ: 時刻を決めて鳴らす音 (frame > 0) だけを止める。すぐ鳴らす打音などは、止めない ----
    private static long _songShift; private static volatile int _songGen; private static volatile bool _songPaused;
    public static void PauseSong() => _songPaused = true;
    /// <summary>止めていたサンプルの数だけ、あとの音を遅らせて、続ける。</summary>
    public static void ResumeSong(long frames) { Interlocked.Add(ref _songShift, frames); _songPaused = false; }
    /// <summary>演奏をやめる: 止めている音と、まだ鳴っていない音を捨てる。</summary>
    public static void DropSong() { _songGen++; _songPaused = false; }

    private sealed class Counter(ISampleProvider inner) : ISampleProvider
    {
        public WaveFormat WaveFormat => inner.WaveFormat;
        public int Read(Span<float> buffer)
        {
            BatchStart = Written;
            int n = inner.Read(buffer);
            Interlocked.Add(ref _written, n / 2);
            return n;
        }
    }

    // 遅れの短い WASAPI で開く。だめなら、WaveOut (約 0.05 秒おくれる)
    private static void OpenDevice()
    {
        _zero = double.NaN; _posBase = 0; _posLast = 0; long start = Written;
        if (Environment.GetEnvironmentVariable("MT_WAVEOUT") != "1")
        {
            try
            {
                var w = new WasapiPlayerBuilder().WithSharedMode().WithEventSync().WithLowLatency().Build();
                w.Init(_counter!.ToWaveProvider());
                w.PlaybackStopped += (_, e) => { if (!_closing && e.Exception != null) System.Threading.Tasks.Task.Run(() => { Thread.Sleep(300); Reopen(w); }); };      // 機器が抜かれたら、開き直す
                _out = w; _wave32 = false; _startFrame = start; w.Play(); WatchDevice();
                Console.WriteLine($"[Audio] WASAPI 遅れ {w.LatencyMilliseconds}ms 低遅延 {w.LowLatencyActive} {w.LowLatencyUnavailableReason}");
                return;
            }
            catch (Exception e) { Console.WriteLine($"[Audio] WASAPI で開けませんでした ({e.Message})"); }
        }
        var o = new WaveOut { BufferMilliseconds = 40 };
        o.Init(_counter!);
        try { o.Volume = 1f; } catch { }   // 前の起動で、アプリの音量が 0 のまま残っていても、戻す
        _out = o; _wave32 = true; _startFrame = start; o.Play();
    }
    // Windows の「既定の出力」が変わったら、そちらで開き直す
    private static Timer? _watch; private static string? _deviceId;
    private static string? DefaultId() { try { using var e = new NAudio.CoreAudioApi.MMDeviceEnumerator(); using var d = e.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia); return d.ID; } catch { return null; } }
    private static void WatchDevice()
    {
        _deviceId = DefaultId();
        _watch ??= new Timer(_ =>
        {
            if (_closing || _wave32 || DefaultId() is not { } id || id == _deviceId) return;
            Reopen(_out);
        }, null, 2000, 2000);
    }
    private static readonly object _openLock = new();
    // old を閉じて、開き直す。ほかで、もう開き直していれば、何もしない
    private static void Reopen(IWavePlayer? old)
    {
        lock (_openLock)
        {
            if (_closing || _out != old) return;
            try { old?.Dispose(); } catch { }
            OpenDevice();
        }
    }
    private static long _startFrame;       // いまの機器を開いたときの、サンプルの番号

    /// <summary>ogg をメモリに読む。読めなければ null。</summary>
    public static float[]? Load(string path)
    {
        try { return AudioUtil.LoadStereo48k(path); }
        catch (Exception e) { Console.WriteLine($"[Audio] {path} を読めませんでした ({e.Message})"); return null; }
    }

    /// <summary>音の高さを rate 倍にしたもの (0.8 = 20% 低い)。再生の速さを変えるので、長さは 1 / rate 倍になる。</summary>
    public static float[]? Repitch(float[]? s, float rate)
    {
        if (s == null || rate == 1 || s.Length < 4) return s;
        int n = s.Length / 2, m = (int)(n / (double)rate); var o = new float[m * 2];
        for (int i = 0; i < m; i++)
        {
            double p = i * (double)rate; int k = (int)p; float u = (float)(p - k);
            for (int c = 0; c < 2; c++)
            {
                float At(int j) => s[Math.Clamp(j, 0, n - 1) * 2 + c];
                float a = At(k - 1), b = At(k), d = At(k + 1), e = At(k + 2);       // 前後 4 つのサンプルを通る、なめらかな曲線
                o[i * 2 + c] = b + 0.5f * u * (d - a + u * (2 * a - 5 * b + 4 * d - e + u * (3 * (b - d) + e - a)));
            }
        }
        return o;
    }

    public static void Play(float[]? samples)
    {
        if (samples == null || _mixer == null) return;
        _mixer.AddMixerInput(new Once(samples, _mixer.WaveFormat));
    }

    /// <summary>声など、途中で止めたい音。返したものを Stop に渡すと、止まる。</summary>
    public static object? PlayStoppable(float[]? samples)
    {
        if (samples == null || _mixer == null) return null;
        var o = new Once(samples, _mixer.WaveFormat);
        _mixer.AddMixerInput(o);
        return o;
    }
    /// <summary>長い音 (曲のデモなど) を、同じ機器に混ぜる。48kHz・ステレオであること。Read が 0 を返すと、外れる。</summary>
    public static bool Add(ISampleProvider s) { if (_mixer == null) return false; _mixer.AddMixerInput(s); return true; }
    public static void Stop(object? playing) { if (playing is Once o) o.Stopped = true; }

    public static void Shutdown() { _closing = true; try { _out?.Stop(); } catch { } _out?.Dispose(); _out = null; _mixer = null; }

    /// <summary>メモリ上の音を、1 回だけ流す。</summary>
    private sealed class Once : ISampleProvider
    {
        private readonly float[] _s; private int _pos; public volatile bool Stopped; public long At, Shift; public float Gain = 1f; public bool Song; public int Gen; private float _mix = Mix.Se;
        public WaveFormat WaveFormat { get; }
        public Once(float[] s, WaveFormat f) { _s = s; WaveFormat = f; }
        public int Read(Span<float> buffer)
        {
            if (Stopped || Song && Gen != _songGen) return 0;
            if (Song && _songPaused) { buffer.Clear(); return buffer.Length; }
            long at = Song ? At + Interlocked.Read(ref _songShift) - Shift : At;
            int w = _pos == 0 && at > BatchStart ? (int)Math.Min(buffer.Length, (at - BatchStart) * 2) : 0;      // まだ先なら、それまで無音
            buffer[..w].Clear();
            int n = Math.Min(buffer.Length - w, _s.Length - _pos);
            _s.AsSpan(_pos, n).CopyTo(buffer[w..]);
            float mix = Mix.Se; Mix.Scale(buffer.Slice(w, n), Gain * _mix, Gain * mix); _mix = mix;
            _pos += n;
            return w + n;
        }
    }
}
