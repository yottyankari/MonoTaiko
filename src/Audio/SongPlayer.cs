using System;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MonoTaiko;

/// <summary>演奏する曲。効果音と同じ機器に混ぜ、「曲の頭が、機器の何番めのサンプルか」を決めて流すので、譜面とずれない。</summary>
public sealed class SongPlayer : IDisposable
{
    private readonly Task<Source?> _open;
    private Source? _playing; private bool _disposed;
    private readonly object _lock = new(); private long _zero; private bool _paused;

    /// <param name="path">null なら、音は出さない (譜面だけ流れる)。</param>
    public SongPlayer(string? path, float volume)
    {
        _open = path == null ? Task.FromResult<Source?>(null) : Task.Run(() =>
        {
            try { return new Source(path, volume); }
            catch (Exception e) { Console.WriteLine($"[song] {path} を流せませんでした ({e.Message})"); return null; }
        });
    }

    /// <summary>曲の 0 秒を、機器の zeroFrame 番めのサンプルに合わせる。もう過ぎていれば、その分だけ進んだ所から鳴る。</summary>
    public void Start(long zeroFrame)
    {
        lock (_lock) _zero = zeroFrame;
        _open.ContinueWith(t => Begin(t.Result));
    }
    private void Begin(Source? s)
    {
        if (s == null) return;
        lock (_lock)
        {
            s.Zero = _zero; s.Paused = _paused;
            if (_disposed || !Sfx.Add(s)) { s.Close(); return; }
            _playing = s;
        }
    }

    public void Pause() { lock (_lock) { _paused = true; if (_playing != null) _playing.Paused = true; } }
    /// <summary>止めていたサンプルの数だけ、曲の頭を後ろへずらして、続きから鳴らす。</summary>
    public void Resume(long frames) { lock (_lock) { _paused = false; _zero += frames; if (_playing != null) { _playing.Zero = _zero; _playing.Paused = false; } } }

    /// <summary>曲の 0 秒を、機器の zeroFrame 番めのサンプルに合わせなおして、そこから鳴らす (リプレイの、早送り・巻きもどし)。もう最後まで流れていて、できなければ false。</summary>
    public bool MoveTo(long zeroFrame) { lock (_lock) { if (_playing is { Closed: true }) return false; _paused = false; _zero = zeroFrame; if (_playing != null) { _playing.Zero = zeroFrame; _playing.Paused = false; } return true; } }

    public void FadeOut(double sec) { lock (_lock) _playing?.FadeOut(sec); }
    public float TakePeak() { lock (_lock) return _playing?.TakePeak() ?? 0; }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            if (_playing != null) _playing.Cut(); else _open.ContinueWith(t => t.Result?.Close());
        }
    }

    private sealed class Source : ISampleProvider
    {
        private readonly WaveStream _file; private readonly ISampleProvider _out; private readonly float _vol;
        public long Zero; public volatile bool Paused;
        private long _next;                 // 次に出す、曲のサンプル
        private float _gain = 1, _peak, _mix = Mix.Song; private volatile float _step; private volatile bool _cut; private volatile bool _closed; public bool Closed => _closed;
        public WaveFormat WaveFormat => _out.WaveFormat;

        public Source(string path, float vol)
        {
            _file = AudioUtil.Open(path); _vol = vol;
            ISampleProvider s = _file as ISampleProvider ?? _file.ToSampleProvider();
            if (s.WaveFormat.SampleRate != AudioUtil.OutRate) s = new WdlResamplingSampleProvider(s, AudioUtil.OutRate);
            if (s.WaveFormat.Channels == 1) s = new MonoToStereoSampleProvider(s);
            _out = s;
        }

        public void FadeOut(double sec) => _step = (float)(1 / (Math.Max(0.001, sec) * AudioUtil.OutRate));
        public void Cut() => _cut = true;
        public float TakePeak() { float p = _peak; _peak = 0; return p; }
        public void Close() { if (_closed) return; _closed = true; _file.Dispose(); }

        public int Read(Span<float> buffer)
        {
            if (_cut) Close();
            if (_closed) return 0;
            if (Paused) { buffer.Clear(); return buffer.Length; }
            long want = Sfx.BatchStart - Zero; int w = 0;
            if (want < 0)
            {
                w = (int)Math.Min(buffer.Length, -want * 2); buffer[..w].Clear();
                if (w == buffer.Length) return w;
                want = 0;
            }
            try
            {
                if (want != _next)          // 途中から始めるとき・機器が飛んだとき
                {
                    if (want >= _file.TotalTime.TotalSeconds * AudioUtil.OutRate) { Close(); return 0; }
                    AudioUtil.Seek(_file, TimeSpan.FromSeconds(want / (double)AudioUtil.OutRate)); _next = want;
                }
                int n = 0, r;
                while (w + n < buffer.Length && (r = _out.Read(buffer[(w + n)..])) > 0) n += r;
                for (int i = w; i + 1 < w + n; i += 2)
                {
                    if (_step > 0) _gain = Math.Max(0, _gain - _step);
                    float g = _gain * _vol; buffer[i] *= g; buffer[i + 1] *= g;
                    _peak = Math.Max(_peak, Math.Abs(buffer[i]));
                }
                float mix = Mix.Song; Mix.Scale(buffer.Slice(w, n), _mix, mix); _mix = mix;
                _next += n / 2;
                if (n == 0 || _gain <= 0) { Close(); return 0; }
                return w + n;
            }
            catch (Exception e) { Console.WriteLine($"[song] 途中で読めなくなりました ({e.Message})"); Close(); return 0; }
        }
    }
}
