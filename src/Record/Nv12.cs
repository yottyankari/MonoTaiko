using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace MonoTaiko;

/// <summary>画面の色 (R,G,B,A の順) を、動画の色 (NV12・BT.709・16〜235) に変える。</summary>
internal static class Nv12
{
    private const int Parts = 4;        // 横に 4 つに切って、同時に変える
    public static void From(byte[] rgba, byte[] dst, int w, int h) => System.Threading.Tasks.Parallel.For(0, Parts, p => Part(rgba, dst, w, h, h * p / Parts & ~1, h * (p + 1) / Parts & ~1));

    private static void Part(byte[] rgba, byte[] dst, int w, int h, int top, int bottom)
    {
        var src = MemoryMarshal.Cast<byte, uint>(rgba.AsSpan(top * w * 4, (bottom - top) * w * 4)); var luma = dst.AsSpan(top * w, (bottom - top) * w);
        // 明るさ: Y = 16 + 0.1826R + 0.6142G + 0.0620B (256 倍した整数で)
        int i = 0; var ff = Vector256.Create(255u); var add = Vector256.Create((16u << 8) + 128);
        ref uint s0 = ref MemoryMarshal.GetReference(src); ref byte d0 = ref MemoryMarshal.GetReference(luma);
        for (; i + 32 <= src.Length; i += 32)
        {
            var a = Luma(Vector256.LoadUnsafe(ref s0, (nuint)i), ff, add); var b = Luma(Vector256.LoadUnsafe(ref s0, (nuint)i + 8), ff, add);
            var c = Luma(Vector256.LoadUnsafe(ref s0, (nuint)i + 16), ff, add); var d = Luma(Vector256.LoadUnsafe(ref s0, (nuint)i + 24), ff, add);
            Vector256.Narrow(Vector256.Narrow(a, b), Vector256.Narrow(c, d)).StoreUnsafe(ref d0, (nuint)i);
        }
        for (; i < src.Length; i++) { uint v = src[i]; luma[i] = (byte)(((v & 255) * 47 + (v >> 8 & 255) * 157 + (v >> 16 & 255) * 16 + (16 << 8) + 128) >> 8); }

        // 色: 2x2 の平均から
        for (int y = 0; y < bottom - top; y += 2)
        {
            var r0 = src.Slice(y * w, w); var r1 = src.Slice((y + 1) * w, w); var o = dst.AsSpan(w * h + (top + y) / 2 * w, w);
            for (int x = 0; x + 1 < w; x += 2)
            {
                uint p = r0[x], q = r0[x + 1], m = r1[x], n = r1[x + 1];
                uint rb = (p & 0xFF00FF) + (q & 0xFF00FF) + (m & 0xFF00FF) + (n & 0xFF00FF), gg = (p >> 8 & 255) + (q >> 8 & 255) + (m >> 8 & 255) + (n >> 8 & 255);
                int r = (int)(rb & 0xFFFF), g = (int)gg, b = (int)(rb >> 16);        // 4 つの合計なので、最後に 1024 で割る
                o[x] = (byte)((-26 * r - 86 * g + 112 * b + (128 << 10) + 512) >> 10); o[x + 1] = (byte)((112 * r - 102 * g - 10 * b + (128 << 10) + 512) >> 10);
            }
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<uint> Luma(Vector256<uint> v, Vector256<uint> ff, Vector256<uint> add) => ((v & ff) * 47u + ((v >> 8) & ff) * 157u + ((v >> 16) & ff) * 16u + add) >> 8;
}
