using System;
using System.IO;

namespace MonoTaiko;

public static class FontUtil
{
    /// <summary>.ttc (フォントの詰め合わせ) から、最初の 1 書体だけの .ttf を作る (FontStashSharp は .ttc を読めないため)。</summary>
    public static byte[] FirstFontOfCollection(byte[] ttc)
    {
        if (ttc.Length < 16 || ttc[0] != 't' || ttc[1] != 't' || ttc[2] != 'c' || ttc[3] != 'f') return ttc;   // ふつうの ttf / otf
        int off = (int)ReadU32(ttc, 12);                  // 最初の書体の表の位置
        int n = (ttc[off + 4] << 8) | ttc[off + 5];       // 表の数
        int dirSize = 12 + 16 * n;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(ttc, off, 12);                            // 書体のヘッダ
        var recs = new (uint Tag, uint Sum, int Off, int Len)[n];
        int pos = dirSize;
        for (int i = 0; i < n; i++)
        {
            int r = off + 12 + 16 * i;
            recs[i] = (ReadU32(ttc, r), ReadU32(ttc, r + 4), (int)ReadU32(ttc, r + 8), (int)ReadU32(ttc, r + 12));
            w.Write(ttc, r, 4); w.Write(ttc, r + 4, 4);
            WriteU32(w, (uint)pos);
            WriteU32(w, (uint)recs[i].Len);
            pos += (recs[i].Len + 3) & ~3;
        }
        foreach (var r in recs)
        {
            w.Write(ttc, r.Off, r.Len);
            for (int pad = r.Len; (pad & 3) != 0; pad++) w.Write((byte)0);
        }
        return ms.ToArray();
    }

    private static uint ReadU32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
    private static void WriteU32(BinaryWriter w, uint v) { w.Write((byte)(v >> 24)); w.Write((byte)(v >> 16)); w.Write((byte)(v >> 8)); w.Write((byte)v); }
}
