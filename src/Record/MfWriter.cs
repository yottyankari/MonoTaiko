using System;
using System.Runtime.InteropServices;

namespace MonoTaiko;

/// <summary>
/// Windows の Media Foundation (Sink Writer) で、mp4 (H.264 + AAC) を書く。映像は NV12、音は 16 ビット・2ch・48000Hz で渡す。
/// 圧縮は、使えればグラフィックボードの機能 (ハードウェア) で行う。COM のメソッドは、関数表 (vtable) の番号で直接呼ぶ。
/// </summary>
internal sealed unsafe class MfWriter : IDisposable
{
    private IntPtr _writer; private readonly uint _video, _audio;
    private readonly int _w, _h;

    public MfWriter(string path, int w, int h, int fps, int bitrate)
    {
        _w = w; _h = h;
        Check(MFStartup(0x00020070, 0), "MFStartup");
        try
        {
            Check(MFCreateAttributes(out var attrs, 1), "MFCreateAttributes");
            U32(attrs, HardwareTransforms, Environment.GetEnvironmentVariable("MT_RECSW") == "1" ? 0 : 1);
            int hr = MFCreateSinkWriterFromURL(path, IntPtr.Zero, attrs, out _writer); Release(attrs); Check(hr, "MFCreateSinkWriterFromURL");

            var vo = Video(H264, fps); U32(vo, AvgBitrate, bitrate); U32(vo, Profile, 100); _video = Add(vo);       // 100 = High
            var vi = Video(Nv12, fps); Input(_video, vi, "映像", bitrate, fps);
            var ao = Audio(Aac); U32(ao, AudioBytesPerSec, 24000); _audio = Add(ao);       // 192kbps
            var ai = Audio(Pcm); U32(ai, AudioBytesPerSec, 48000 * 4); U32(ai, AudioBlock, 4); Input(_audio, ai, "音");
            Check(((delegate* unmanaged<IntPtr, int>)Fn(_writer, 5))(_writer), "BeginWriting");
        }
        catch { Dispose(); throw; }
    }

    private IntPtr Video(Guid sub, int fps)
    {
        var t = NewType(MajorVideo, sub);
        U64(t, FrameSize, ((long)_w << 32) | (uint)_h); U64(t, FrameRate, ((long)fps << 32) | 1); U64(t, PixelAspect, (1L << 32) | 1);
        U32(t, Interlace, 2);                                                                       // 2 = 順次
        U32(t, Primaries, 2); U32(t, Transfer, 5); U32(t, Matrix, 1); U32(t, Range, 2);            // BT.709・16〜235
        return t;
    }
    private static IntPtr Audio(Guid sub)
    {
        var t = NewType(MajorAudio, sub);
        U32(t, AudioBits, 16); U32(t, AudioRate, 48000); U32(t, AudioChannels, 2);
        return t;
    }
    private uint Add(IntPtr type) { uint i; int hr = ((delegate* unmanaged<IntPtr, IntPtr, uint*, int>)Fn(_writer, 3))(_writer, type, &i); Release(type); Check(hr, "AddStream"); return i; }
    private void Input(uint i, IntPtr type, string what, int bitrate = 0, int fps = 0)
    {
        IntPtr p = IntPtr.Zero;        // 圧縮のしかた: 量を守る (決めないと、頼んだ量の 2 倍になる機種があった)。2 秒ごとに、頭出しできるコマ
        if (bitrate > 0) { Check(MFCreateAttributes(out p, 3), "MFCreateAttributes"); U32(p, RateControl, 0); U32(p, MeanBitRate, bitrate); U32(p, GopSize, fps * 2); }
        int hr = ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, int>)Fn(_writer, 4))(_writer, i, type, p); Release(p); Release(type); Check(hr, $"SetInputMediaType({what})");
    }

    /// <summary>映像を 1 コマ書く (NV12: 明るさ w*h、つづけて色 w*h/2)。時刻は 100 ナノ秒。</summary>
    public void WriteVideo(byte[] nv12, long time, long duration) { fixed (byte* p = nv12) Write(_video, p, _w * _h * 3 / 2, time, duration); }
    /// <summary>音を書く。start = 最初から何番めのサンプルか。</summary>
    public void WriteAudio(short[] pcm, int frames, long start) { fixed (short* p = pcm) Write(_audio, p, frames * 4, start * 10_000_000 / 48000, frames * 10_000_000L / 48000); }

    private void Write(uint stream, void* data, int bytes, long time, long duration)
    {
        Check(MFCreateMemoryBuffer(bytes, out var buf), "MFCreateMemoryBuffer");
        IntPtr sample = IntPtr.Zero;
        try
        {
            byte* d; int max, len;
            Check(((delegate* unmanaged<IntPtr, byte**, int*, int*, int>)Fn(buf, 3))(buf, &d, &max, &len), "Lock");
            Buffer.MemoryCopy(data, d, bytes, bytes);
            ((delegate* unmanaged<IntPtr, int>)Fn(buf, 4))(buf);
            Check(((delegate* unmanaged<IntPtr, int, int>)Fn(buf, 6))(buf, bytes), "SetCurrentLength");
            Check(MFCreateSample(out sample), "MFCreateSample");
            Check(((delegate* unmanaged<IntPtr, IntPtr, int>)Fn(sample, 42))(sample, buf), "AddBuffer");
            Check(((delegate* unmanaged<IntPtr, long, int>)Fn(sample, 36))(sample, time), "SetSampleTime");
            Check(((delegate* unmanaged<IntPtr, long, int>)Fn(sample, 38))(sample, duration), "SetSampleDuration");
            Check(((delegate* unmanaged<IntPtr, uint, IntPtr, int>)Fn(_writer, 6))(_writer, stream, sample), "WriteSample");
        }
        finally { Release(sample); Release(buf); }
    }

    /// <summary>ファイルを閉じて、見られる mp4 にする。</summary>
    public void Finish() => Check(((delegate* unmanaged<IntPtr, int>)Fn(_writer, 11))(_writer), "Finalize");

    private bool _closed;
    public void Dispose() { if (_closed) return; _closed = true; Release(_writer); _writer = IntPtr.Zero; MFShutdown(); }

    // ---------------------------------------------------------------- COM の下回り
    private static IntPtr Fn(IntPtr obj, int slot) => (*(IntPtr**)obj)[slot];
    private static IntPtr NewType(Guid major, Guid sub) { Check(MFCreateMediaType(out var t), "MFCreateMediaType"); Id(t, MajorType, major); Id(t, SubType, sub); return t; }
    private static void U32(IntPtr a, Guid key, int v) => Check(((delegate* unmanaged<IntPtr, Guid*, int, int>)Fn(a, 21))(a, &key, v), "SetUINT32");
    private static void U64(IntPtr a, Guid key, long v) => Check(((delegate* unmanaged<IntPtr, Guid*, long, int>)Fn(a, 22))(a, &key, v), "SetUINT64");
    private static void Id(IntPtr a, Guid key, Guid v) => Check(((delegate* unmanaged<IntPtr, Guid*, Guid*, int>)Fn(a, 24))(a, &key, &v), "SetGUID");
    private static void Release(IntPtr p) { if (p != IntPtr.Zero) ((delegate* unmanaged<IntPtr, uint>)Fn(p, 2))(p); }
    private static void Check(int hr, string what) { if (hr < 0) throw new COMException($"{what} に失敗しました (0x{hr:X8})", hr); }

    [DllImport("mfplat.dll")] private static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IntPtr attributes, int initialSize);
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr mediaType);
    [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(int size, out IntPtr buffer);
    [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IntPtr sample);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] private static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr writer);

    private static readonly Guid HardwareTransforms = new("a634a91c-822b-41b9-a494-4de4643612b0");
    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), PixelAspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid AvgBitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    private static readonly Guid Primaries = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935"), Transfer = new("5fb0fce9-be5c-4935-a811-ec838f8eed93"), Matrix = new("3e23d450-2c75-4d25-a00e-b91670d12327"), Range = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    private static readonly Guid RateControl = new("1c0608e9-370c-4710-8a58-cb6181c42423"), MeanBitRate = new("f7222374-2144-4815-b550-a37f8e12ee52"), GopSize = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    private static readonly Guid AudioChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), AudioRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), AudioBits = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid AudioBytesPerSec = new("1aab75c8-cfef-451c-ab95-ac034b8e1731"), AudioBlock = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    private static readonly Guid MajorVideo = new("73646976-0000-0010-8000-00AA00389B71"), MajorAudio = new("73647561-0000-0010-8000-00AA00389B71");
    private static readonly Guid H264 = new("34363248-0000-0010-8000-00AA00389B71"), Nv12 = new("3231564E-0000-0010-8000-00AA00389B71"), Aac = new("00001610-0000-0010-8000-00AA00389B71"), Pcm = new("00000001-0000-0010-8000-00AA00389B71");
}
