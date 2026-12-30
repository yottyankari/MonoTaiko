using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NAudio.Vorbis;
using NAudio.Wave;

namespace MonoTaiko;

public static class AudioUtil
{
    public const int OutRate = 48000;

    /// <summary>音のファイルを開く。拡張子ではなく、中身で決める (.ogg という名前の WAV もある)。</summary>
    public static WaveStream Open(string path)
    {
        path = Skin.PathOf(path);
        Span<byte> h = stackalloc byte[4];
        using (var fs = Skin.OpenRead(path)) fs.ReadAtLeast(h, 4, false);
        if (h.SequenceEqual("RIFF"u8)) return new WaveFileReader(path);
        if (h.SequenceEqual("OggS"u8)) return new VorbisWaveReader(path);
        return new MediaFoundationReader(path);      // mp3 など
    }

    /// <summary>頭出し。CurrentTime に直接入れず、かならずこれを使う。
    /// ogg を読む部品 (NVorbis 0.10.5) は、区切りの境目に当たると、内側の「はじめ」が「おわり」をこえてしまい、次の Read から永久にもどらない
    /// (音のスレッドが止まり、効果音を鳴らそうとした画面も固まる)。そうなったら、少し手前に頭出しして、そこから目当ての場所まで読み捨てる。</summary>
    public static void Seek(WaveStream s, TimeSpan to)
    {
        s.CurrentTime = to;
        if (s is not VorbisWaveReader v || !SeekBroken(v)) return;
        int rate = v.WaveFormat.SampleRate, ch = v.WaveFormat.Channels; long want = (long)(to.TotalSeconds * rate);
        var skip = new float[1024 * ch];
        foreach (int back in new[] { 3000, 5000, 9000, 17000, int.MaxValue })      // int.MaxValue = 曲の頭から
        {
            long from = Math.Max(0, want - back);
            v.Position = from * v.WaveFormat.BlockAlign;
            if (SeekBroken(v)) continue;
            for (long left = (want - from) * ch; left > 0;) { int n = v.Read(skip.AsSpan(0, (int)Math.Min(left, skip.Length))); if (n <= 0) break; left -= n; }
            return;
        }
        throw new InvalidDataException("頭出しできませんでした");
    }
    private static bool SeekBroken(VorbisWaveReader v)
    {
        if (Decoder(v, 3) is not { } d) return false;
        const BindingFlags f = BindingFlags.NonPublic | BindingFlags.Instance;
        return d.GetType().GetField("_prevPacketStart", f)?.GetValue(d) is int a && d.GetType().GetField("_prevPacketEnd", f)?.GetValue(d) is int b && a > b;
    }
    // VorbisWaveReader の中の NVorbis.StreamDecoder (外からは見えないので、たどって探す)
    private static object? Decoder(object o, int depth)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType)
            foreach (var x in t.GetFields(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (x.GetValue(o) is not { } v) continue;
                if (v.GetType().FullName == "NVorbis.StreamDecoder") return v;
                if (depth > 0 && v.GetType().Namespace is "NVorbis" or "NAudio.Vorbis" && Decoder(v, depth - 1) is { } r) return r;
            }
        return null;
    }

    /// <summary>ogg を、48kHz・ステレオの浮動小数にして、メモリに読む (直線で補間して変える)。</summary>
    public static float[] LoadStereo48k(string path)
    {
        path = Skin.PathOf(path);
        // 拡張子ではなく、中身で決める (.ogg という名前の WAV もある)。"RIFF" で始まれば WAV、そうでなければ ogg
        bool wav;
        using (var fs = Skin.OpenRead(path)) wav = fs.ReadByte() == 'R' && fs.ReadByte() == 'I' && fs.ReadByte() == 'F' && fs.ReadByte() == 'F';
        WaveStream stream = wav ? new WaveFileReader(path) : new VorbisWaveReader(path);
        using var _ = stream;
        ISampleProvider r = stream is ISampleProvider sp ? sp : stream.ToSampleProvider();
        var all = new List<float>();
        var buf = new float[16384];
        int n;
        while ((n = r.Read(buf.AsSpan())) > 0) for (int i = 0; i < n; i++) all.Add(buf[i]);
        int srcRate = r.WaveFormat.SampleRate, srcCh = r.WaveFormat.Channels;
        int frames = all.Count / srcCh;
        int outFrames = (int)((long)frames * OutRate / srcRate);
        var o = new float[outFrames * 2];
        for (int i = 0; i < outFrames; i++)
        {
            double pos = (double)i * srcRate / OutRate;
            int i0 = Math.Min((int)pos, frames - 1), i1 = Math.Min(i0 + 1, frames - 1);
            float f = (float)(pos - i0);
            for (int c = 0; c < 2; c++)
            {
                int sc = Math.Min(c, srcCh - 1);
                o[i * 2 + c] = all[i0 * srcCh + sc] * (1 - f) + all[i1 * srcCh + sc] * f;
            }
        }
        return o;
    }
}
