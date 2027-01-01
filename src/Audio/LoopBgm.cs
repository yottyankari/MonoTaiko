using System;
using System.IO;
using NAudio.Wave;

namespace MonoTaiko;

/// <summary>BGM。xxx_in.ogg を 1 回流し、途切れずに xxx_loop.ogg をくり返す。Prepare で読み、Start で鳴らす。Dispose で止める。</summary>
public sealed class LoopBgm : IDisposable
{
    private readonly WaveOut _out;

    private readonly Source _src;

    private LoopBgm(WaveOut o, Source s) { _out = o; _src = s; }

    /// <summary>鳴らしはじめる (Prepare で、読み込みは済ませてある)。</summary>
    public void Start() => _out.Play();

    /// <summary>音の大きさ (0〜1)。フェードで小さくするときに使う。
    /// 注意: WaveOut.Volume は、Windows の音量ミキサーの、このアプリの音量を変えて、次の起動にも残る (0 にすると、次は、全部の音が消える)。
    /// なので、機器の音量はさわらず、BGM の信号に、かけ算する。</summary>
    public float Volume { set { _src.Gain = Math.Clamp(value, 0f, 1f); } }

    /// <summary>読み込んだだけの BGM (あとで、別の BGM の、同じ場所から、鳴らしはじめるために)。</summary>
    public sealed class Loaded { internal float[] In = Array.Empty<float>(), Loop = Array.Empty<float>(); }

    public static Loaded? Load(string name)
    {
        try
        {
            string dir = Path.Combine(Env.Default, "sounds", "Bgm");
            string first = Path.Combine(dir, name + "_in.ogg");      // in がなければ、loop だけ
            return new Loaded { In = Skin.Exists(first) ? AudioUtil.LoadStereo48k(first) : Array.Empty<float>(), Loop = AudioUtil.LoadStereo48k(Path.Combine(dir, name + "_loop.ogg")) };
        }
        catch (Exception e) { Console.WriteLine($"[Audio] BGM {name} を読めませんでした ({e.Message})"); return null; }
    }

    /// <summary>いま鳴っている BGM (from) の、同じ場所から鳴らす。from が in の途中なら in の同じ場所から、loop に入っていれば、loop の同じ場所から。</summary>
    public static LoopBgm? Continue(Loaded l, LoopBgm from)
    {
        try
        {
            var src = new Source(l.In, l.Loop);
            src.StartAt(from._src);
            var o = new WaveOut { BufferMilliseconds = 80 };
            o.Init(src);
            return new LoopBgm(o, src);
        }
        catch (Exception e) { Console.WriteLine($"[Audio] BGM を切りかえられませんでした ({e.Message})"); return null; }
    }

    /// <summary>name = "entry" なら、sounds/Bgm/entry_in.ogg と entry_loop.ogg。読めなければ null。</summary>
    public static LoopBgm? Prepare(string name)
    {
        try
        {
            string dir = Path.Combine(Env.Default, "sounds", "Bgm");
            string first = Path.Combine(dir, name + "_in.ogg"); var intro = Skin.Exists(first) ? AudioUtil.LoadStereo48k(first) : Array.Empty<float>();      // in がなければ、loop だけ
            var loop = AudioUtil.LoadStereo48k(Path.Combine(dir, name + "_loop.ogg"));
            var o = new WaveOut { BufferMilliseconds = 80 };
            var src = new Source(intro, loop);
            o.Init(src);
            return new LoopBgm(o, src);
        }
        catch (Exception e) { Console.WriteLine($"[Audio] BGM {name} を鳴らせませんでした ({e.Message})"); return null; }
    }

    /// <summary>1 本の流れとして、in のあとに loop をつなぐ (つなぎ目で、音が途切れない)。</summary>
    internal sealed class Source : NAudio.Wave.ISampleProvider
    {
        private readonly float[] _in, _loop;
        private int _pos;                 // in の位置 (_in.Length をこえたら、loop の中)
        private int _loopPos;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AudioUtil.OutRate, 2);
        public volatile float Gain = 1f; private float _gainNow = -1;
        public int InPos => _pos; public int LoopPos => _loopPos; public int InLen => _in.Length; public int LoopLen => _loop.Length;
        /// <summary>別の Source の、いまの場所から、はじめる (in の途中なら in の同じ場所、loop に入っていれば loop の同じ場所)。</summary>
        public void StartAt(Source o)
        {
            if (o.InPos < o.InLen) { _pos = Math.Min(o.InPos, _in.Length); _loopPos = 0; }
            else { _pos = _in.Length; _loopPos = _loop.Length > 0 ? (o.LoopPos % _loop.Length) : 0; }
        }
        public Source(float[] i, float[] l) { _in = i; _loop = l; }

        public int Read(Span<float> buffer)
        {
            int n0 = ReadRaw(buffer);
            float g = Gain * Mix.Bgm, g0 = _gainNow < 0 ? g : _gainNow;      // 前の大きさから、なめらかに変える (段々にすると、プツプツ鳴る)
            _gainNow = g;
            Mix.Scale(buffer[..n0], g0, g);
            return n0;
        }

        private int ReadRaw(Span<float> buffer)
        {
            int w = 0;
            while (w < buffer.Length)
            {
                if (_pos < _in.Length)
                {
                    int n = Math.Min(buffer.Length - w, _in.Length - _pos);
                    _in.AsSpan(_pos, n).CopyTo(buffer.Slice(w)); _pos += n; w += n;
                }
                else
                {
                    if (_loop.Length == 0) { buffer.Slice(w).Clear(); return buffer.Length; }
                    int n = Math.Min(buffer.Length - w, _loop.Length - _loopPos);
                    _loop.AsSpan(_loopPos, n).CopyTo(buffer.Slice(w)); _loopPos += n; w += n;
                    if (_loopPos >= _loop.Length) _loopPos = 0;
                }
            }
            return buffer.Length;
        }
    }

    public void Dispose() { try { _out.Stop(); } catch { } _out.Dispose(); }
}
