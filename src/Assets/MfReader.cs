using System;
using System.Runtime.InteropServices;

namespace MonoTaiko;

/// <summary>
/// Windows の Media Foundation (Source Reader) で、mp4 から映像 (RGBA) と音 (16 ビット・2ch・48000Hz) を読む。
/// COM のメソッドは、MfWriter と同じく関数表 (vtable) の番号で直接呼ぶ。映像用・音用に 1 つずつ作って使う。
/// </summary>
internal sealed unsafe class MfReader : IDisposable
{
    private const uint FirstVideo = 0xFFFFFFFC, FirstAudio = 0xFFFFFFFD, MediaSource = 0xFFFFFFFF;
    public const int AudioRate = 48000, AudioChannels = 2;
    private const int EndOfStream = 2;   // MF_SOURCE_READERF_ENDOFSTREAM

    private IntPtr _reader;
    private readonly bool _video;
    private bool _flip;   // 映像が下の行から並んでいる

    public int Width { get; private set; }
    public int Height { get; private set; }
    public double Fps { get; private set; } = 60;
    public double DurationSec { get; private set; }
    /// <summary>映像が下の行から並んでいる (raw で読んだときは、描くときに上下を返す)。</summary>
    public bool Flipped => _flip;

    /// <param name="video">true = 映像を読む / false = 音を読む。</param>
    public MfReader(string path, bool video)
    {
        _video = video;
        Check(MFStartup(MF_VERSION, 0), "MFStartup");
        IntPtr attrs = IntPtr.Zero;
        try
        {
            Check(MFCreateAttributes(out attrs, 3), "MFCreateAttributes");
            SetUInt32(attrs, MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, 1);   // 映像を RGB32 に変えてもらう
            SetUInt32(attrs, MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, 1);        // 可能なら、ハードウェアで復号する
            Check(MFCreateSourceReaderFromURL(path, attrs, out _reader), "MFCreateSourceReaderFromURL");
        }
        finally { Release(attrs); }

        uint use = video ? FirstVideo : FirstAudio, other = video ? FirstAudio : FirstVideo;
        ((delegate* unmanaged<IntPtr, uint, int, int>)Fn(_reader, 4))(_reader, other, 0);   // 読まない方は、選ばない (たまっていかないように)

        var t = NewType();
        if (video)
        {
            SetGuid(t, MF_MT_MAJOR_TYPE, MFMediaType_Video);
            SetGuid(t, MF_MT_SUBTYPE, MFVideoFormat_RGB32);
        }
        else
        {
            SetGuid(t, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
            SetGuid(t, MF_MT_SUBTYPE, MFAudioFormat_PCM);
            SetUInt32(t, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            SetUInt32(t, MF_MT_AUDIO_SAMPLES_PER_SECOND, AudioRate);
            SetUInt32(t, MF_MT_AUDIO_NUM_CHANNELS, AudioChannels);
        }
        int hr = ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, int>)Fn(_reader, 7))(_reader, use, IntPtr.Zero, t);   // SetCurrentMediaType
        Release(t);
        Check(hr, video ? "SetCurrentMediaType(video)" : "SetCurrentMediaType(audio)");

        if (video)
        {
            IntPtr cur;
            Check(((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Fn(_reader, 6))(_reader, use, &cur), "GetCurrentMediaType");
            long size = GetUInt64(cur, MF_MT_FRAME_SIZE);
            Width = (int)(size >> 32);
            Height = (int)(size & 0xFFFFFFFF);
            long rate = GetUInt64(cur, MF_MT_FRAME_RATE);
            int num = (int)(rate >> 32), den = (int)(rate & 0xFFFFFFFF);
            if (num > 0 && den > 0) Fps = (double)num / den;
            // 行の向き: 下へ向かう幅 (stride) がマイナスなら、下の行から並んでいる
            uint stride; Guid strideKey = MF_MT_DEFAULT_STRIDE;
            if (((delegate* unmanaged<IntPtr, Guid*, uint*, int>)Fn(cur, 7))(cur, &strideKey, &stride) >= 0) _flip = (int)stride < 0;
            Release(cur);
        }

        byte* pv = stackalloc byte[24];
        new Span<byte>(pv, 24).Clear();
        Guid pd = MF_PD_DURATION;
        if (((delegate* unmanaged<IntPtr, uint, Guid*, byte*, int>)Fn(_reader, 12))(_reader, MediaSource, &pd, pv) >= 0)
            DurationSec = *(long*)(pv + 8) / 10_000_000.0;
    }

    /// <summary>映像を 1 コマ読む。pixels = RGBA (MonoGame の並び。上の行から)。終わりなら false。</summary>
    public bool ReadVideo(uint[] pixels, out long time100ns, bool raw = false)
    {
        time100ns = 0;
        while (true)
        {
            var sample = Read(FirstVideo, out int flags, out time100ns);
            if (sample != IntPtr.Zero)
            {
                try
                {
                    CopyFrame(sample, pixels, raw);
                    return true;
                }
                finally { Release(sample); }
            }
            if ((flags & EndOfStream) != 0) return false;
        }
    }

    /// <summary>音を 1 かたまり読む。pcm は 16 ビット・2ch を交互に並べたもの (足りなければ作り直す)。終わりなら false。</summary>
    public bool ReadAudio(ref short[] pcm, out int count, out long time100ns)
    {
        count = 0;
        time100ns = 0;
        while (true)
        {
            var sample = Read(FirstAudio, out int flags, out time100ns);
            if (sample != IntPtr.Zero)
            {
                try
                {
                    IntPtr buf;
                    Check(((delegate* unmanaged<IntPtr, IntPtr*, int>)Fn(sample, 41))(sample, &buf), "ConvertToContiguousBuffer");
                    try
                    {
                        byte* data; int max, len;
                        Check(((delegate* unmanaged<IntPtr, byte**, int*, int*, int>)Fn(buf, 3))(buf, &data, &max, &len), "Lock");
                        count = len / 2;
                        if (pcm.Length < count) pcm = new short[count];
                        fixed (short* d = pcm) Buffer.MemoryCopy(data, d, len, len);
                        ((delegate* unmanaged<IntPtr, int>)Fn(buf, 4))(buf);
                    }
                    finally { Release(buf); }
                    return true;
                }
                finally { Release(sample); }
            }
            if ((flags & EndOfStream) != 0) return false;
        }
    }

    /// <summary>位置 (100 ナノ秒) へ移す。そのすぐ前のキーフレームから読み直すので、読み始めは、指定より前のコマのことがある。</summary>
    public void Seek(long time100ns)
    {
        byte* pv = stackalloc byte[24];
        new Span<byte>(pv, 24).Clear();
        *(ushort*)pv = 20;   // VT_I8
        *(long*)(pv + 8) = time100ns;
        Guid none = Guid.Empty;
        Check(((delegate* unmanaged<IntPtr, Guid*, byte*, int>)Fn(_reader, 8))(_reader, &none, pv), "SetCurrentPosition");
    }

    private IntPtr Read(uint stream, out int flags, out long time)
    {
        uint actual, sflags; long ts; IntPtr sample;
        Check(((delegate* unmanaged<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)Fn(_reader, 9))(_reader, stream, 0, &actual, &sflags, &ts, &sample), "ReadSample");
        flags = (int)sflags;
        time = ts;
        return sample;
    }

    private void CopyFrame(IntPtr sample, uint[] pixels, bool raw)
    {
        IntPtr buf;
        Check(((delegate* unmanaged<IntPtr, IntPtr*, int>)Fn(sample, 41))(sample, &buf), "ConvertToContiguousBuffer");
        try
        {
            byte* data; int max, len;
            Check(((delegate* unmanaged<IntPtr, byte**, int*, int*, int>)Fn(buf, 3))(buf, &data, &max, &len), "Lock");
            int w = Width, h = Height;
            if (len >= w * h * 4 && raw)
            {
                fixed (uint* d = pixels) Buffer.MemoryCopy(data, d, (long)pixels.Length * 4, (long)w * h * 4);   // B,G,R,X のまま (GPU の Bgr32 で読む)
            }
            else if (len >= w * h * 4)
            {
                fixed (uint* d = pixels)
                {
                    for (int y = 0; y < h; y++)
                    {
                        uint* s = (uint*)data + (long)(_flip ? h - 1 - y : y) * w;
                        uint* o = d + (long)y * w;
                        for (int x = 0; x < w; x++)
                        {
                            uint v = s[x];   // メモリ上 B,G,R,X → R,G,B,A (RB を入れ替えて、不透明に)
                            o[x] = 0xFF000000u | (v & 0xFF00u) | ((v >> 16) & 0xFFu) | ((v & 0xFFu) << 16);
                        }
                    }
                }
            }
            ((delegate* unmanaged<IntPtr, int>)Fn(buf, 4))(buf);
        }
        finally { Release(buf); }
    }

    public void Dispose()
    {
        Release(_reader);
        _reader = IntPtr.Zero;
        MFShutdown();
    }

    // ---------------------------------------------------------------- COM の下回り

    private static IntPtr Fn(IntPtr obj, int slot) => (*(IntPtr**)obj)[slot];

    private static IntPtr NewType()
    {
        Check(MFCreateMediaType(out var t), "MFCreateMediaType");
        return t;
    }

    private static void SetUInt32(IntPtr a, Guid key, int v) => Check(((delegate* unmanaged<IntPtr, Guid*, int, int>)Fn(a, 21))(a, &key, v), "SetUINT32");
    private static void SetGuid(IntPtr a, Guid key, Guid v) => Check(((delegate* unmanaged<IntPtr, Guid*, Guid*, int>)Fn(a, 24))(a, &key, &v), "SetGUID");
    private static long GetUInt64(IntPtr a, Guid key)
    {
        long v = 0;
        ((delegate* unmanaged<IntPtr, Guid*, long*, int>)Fn(a, 8))(a, &key, &v);
        return v;
    }

    private static void Release(IntPtr p)
    {
        if (p != IntPtr.Zero) ((delegate* unmanaged<IntPtr, uint>)Fn(p, 2))(p);
    }

    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new COMException($"{what} に失敗しました (0x{hr:X8})", hr);
    }

    private const int MF_VERSION = 0x00020070;

    [DllImport("mfplat.dll")] private static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IntPtr attributes, int initialSize);
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr mediaType);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    private static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr sourceReader);

    private static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");
    private static readonly Guid MF_PD_DURATION = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00AA00389B71");
}
