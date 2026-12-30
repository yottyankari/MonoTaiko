using System;
using System.IO;
using NAudio.Vorbis;
using NAudio.Wave;

namespace MonoTaiko;

/// <summary>1 つの音を鳴らす (ogg か、メモリ上の PCM)。Dispose で止める。</summary>
public sealed class OneShot : IDisposable
{
    private WaveOut? _out;
    private IDisposable? _src;

    private OneShot() { }

    public static OneShot? PlayFile(string path, double offsetSec = 0, bool se = false)
    {
        try
        {
            var r = new VorbisWaveReader(Skin.PathOf(path));
            if (offsetSec > 0) AudioUtil.Seek(r, TimeSpan.FromSeconds(offsetSec));
            return Start(r, r, se);
        }
        catch (Exception e) { Console.WriteLine($"[Audio] {path} を鳴らせませんでした ({e.Message})"); return null; }
    }

    /// <summary>16 ビット PCM (交互に並べたステレオ) を鳴らす。</summary>
    public static OneShot? PlayPcm(MemoryStream pcm, int rate, int channels)
    {
        try
        {
            pcm.Position = 0;
            var r = new RawSourceWaveStream(pcm, new WaveFormat(rate, 16, channels));
            return Start(r, r);
        }
        catch (Exception e) { Console.WriteLine($"[Audio] 鳴らせませんでした ({e.Message})"); return null; }
    }

    private static OneShot Start(IWaveProvider p, IDisposable src, bool se = false)
    {
        var o = new OneShot { _src = src, _out = new WaveOut { BufferMilliseconds = 60 } };
        o._out.Init(new Mix.Scaled(p as ISampleProvider ?? p.ToSampleProvider(), se));
        o._out.Play();
        return o;
    }

    public void Dispose()
    {
        try { _out?.Stop(); } catch { }
        _out?.Dispose();
        _src?.Dispose();
        _out = null; _src = null;
    }
}
