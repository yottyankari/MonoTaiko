using System;
using System.IO;
using System.Threading.Tasks;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MonoTaiko;

/// <summary>
/// 曲のデモ (試聴)。WAVE: のファイルを、DEMOSTART: の場所から流す。曲の終わりまで行くと、また DEMOSTART: から。
/// 開くのは別のスレッドで行う (選んでいるバーを動かしたとき、止まらないように)。出るとき・消えるときは、FadeSec のフェード。
/// </summary>
public sealed class DemoPlayer : IDisposable
{
    public const double FadeSec = 0.15;
    private Source? _cur;
    private int _req;              // 新しく頼むたびに増える (読み終わったとき、もう古い頼みなら、流さない)
    private readonly object _lock = new();

    public void Play(string path, double startSec, string logName = "")
    {
        int req;
        lock (_lock) { req = ++_req; _cur?.FadeOut(); _cur = null; }
        Task.Run(() =>
        {
            Source s;
            try { s = new Source(path, startSec); }
            catch (Exception e) { Console.WriteLine($"[demo] {path} を流せませんでした ({e.Message})"); return; }
            lock (_lock)
            {
                if (req != _req || !Sfx.Add(s)) { s.Close(); return; }
                _cur = s;
            }
            if (logName.Length > 0) Console.WriteLine($"[demo] {Env.Now:0.00} 開始 {logName} ({startSec:0.00} 秒から)");
        });
    }

    /// <summary>止める。fade = false なら、フェードせずに、すぐ切る。</summary>
    public void Stop(bool fade = true) { lock (_lock) { _req++; if (fade) _cur?.FadeOut(); else _cur?.Cut(); _cur = null; } }

    /// <summary>開発用: 最後に流した分の、いちばん大きい音 (読むと 0 にもどる)。</summary>
    public float TakePeak() { lock (_lock) return _cur?.TakePeak() ?? 0; }

    public void Dispose() => Stop();

    private sealed class Source : ISampleProvider
    {
        private readonly WaveStream _file;
        private readonly ISampleProvider _out;
        private volatile bool _fadeOut, _cut; private bool _closed;
        private float _gain, _peak, _mix = Mix.Song;
        public WaveFormat WaveFormat => _out.WaveFormat;

        public Source(string path, double startSec)
        {
            _file = AudioUtil.Open(path);
            try
            {
                double len = _file.TotalTime.TotalSeconds;
                var start = TimeSpan.FromSeconds(startSec > 0 && startSec < len ? startSec : 0);
                AudioUtil.Seek(_file, start);
                ISampleProvider s = new Looper(_file, start);
                if (s.WaveFormat.SampleRate != AudioUtil.OutRate) s = new WdlResamplingSampleProvider(s, AudioUtil.OutRate);
                if (s.WaveFormat.Channels == 1) s = new MonoToStereoSampleProvider(s);
                _out = s;
            }
            catch { _file.Dispose(); throw; }
        }

        public void FadeOut() => _fadeOut = true;
        public void Cut() => _cut = true;
        public float TakePeak() { float p = _peak; _peak = 0; return p; }
        public void Close() { if (_closed) return; _closed = true; _file.Dispose(); }

        public int Read(Span<float> buffer)
        {
            if (_cut) Close();
            if (_closed) return 0;
            int n;
            try { n = _out.Read(buffer); }
            catch (Exception e) { Console.WriteLine($"[demo] 途中で読めなくなりました ({e.Message})"); Close(); return 0; }
            const float step = (float)(1 / (FadeSec * AudioUtil.OutRate));
            for (int i = 0; i + 1 < n; i += 2)
            {
                _gain = _fadeOut ? Math.Max(0, _gain - step) : Math.Min(1, _gain + step);
                buffer[i] *= _gain; buffer[i + 1] *= _gain;
                _peak = Math.Max(_peak, Math.Abs(buffer[i]));
            }
            float mix = Mix.Song; Mix.Scale(buffer[..n], _mix, mix); _mix = mix;
            if (n == 0 || _fadeOut && _gain <= 0) { Close(); return 0; }       // 0 を返すと、ミキサーから外れる
            return n;
        }
    }

    // 終わりまで行くと、start にもどる
    private sealed class Looper : ISampleProvider
    {
        private readonly WaveStream _file; private readonly ISampleProvider _s; private readonly TimeSpan _start;
        public WaveFormat WaveFormat => _s.WaveFormat;
        public Looper(WaveStream f, TimeSpan start) { _file = f; _start = start; _s = f as ISampleProvider ?? f.ToSampleProvider(); }
        public int Read(Span<float> buffer)
        {
            int w = 0; bool rewound = false;
            while (w < buffer.Length)
            {
                int n = _s.Read(buffer[w..]);
                if (n > 0) { w += n; rewound = false; continue; }
                if (rewound) break;
                AudioUtil.Seek(_file, _start); rewound = true;
            }
            return w;
        }
    }
}
