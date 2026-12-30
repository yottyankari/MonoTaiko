using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StbImageSharp;

namespace MonoTaiko;

/// <summary>
/// キャラ (どんちゃん) の連番 1 本分。フォルダの 0.png, 1.png … を、60fps で流す (720x640)。
/// 読み込みは別のスレッドで行い (画面は止まらない)、できたコマから使える。
/// 透明な余白は切りとって、位置を覚えておく (メモリを減らす)。切りとっても、描く位置は、元の 720x640 のまま変わらない。
/// </summary>
public sealed class CharaAnim : IDisposable
{
    public const int Fps = 60;
    public const int FrameW = 720, FrameH = 640;

    private sealed class Decoded { public int Index, X, Y, W, H; public byte[]? Px; }   // Px = 乗算済み RGBA (空のコマは null)

    private readonly GraphicsDevice _gd;
    private readonly Texture2D?[] _tex;
    private readonly Texture2D?[] _grayTex;     // グレーアウト用 (使うときに作る)
    private readonly Point[] _off;
    private readonly ConcurrentQueue<Decoded> _ready = new();
    private readonly CancellationTokenSource _cts = new();
    private int _uploaded;

    public string Folder { get; }
    public int Count { get; }
    public double Duration => Count / (double)Fps;
    /// <summary>すべてのコマが、描ける状態か。</summary>
    public bool Loaded => _uploaded >= Count;
    /// <summary>メモリ上の画像の大きさ (バイト)。</summary>
    public long Bytes { get; private set; }

    public CharaAnim(GraphicsDevice gd, string folder, int maxFrames = int.MaxValue)
    {
        _gd = gd; Folder = folder;
        var files = !Skin.Has(folder + ".png") && Skin.DirExists(folder)
            ? Skin.GetSet(folder, "*.png").Select(f => (f, ok: int.TryParse(Path.GetFileNameWithoutExtension(f), out int n), n))
                .Where(x => x.ok).OrderBy(x => x.n).Select(x => x.f).Take(maxFrames).ToArray()
            : Skin.Exists(folder + ".png") ? new[] { folder + ".png" }       // 1 枚だけのもの
            : Array.Empty<string>();
        Count = files.Length;
        _tex = new Texture2D?[Count];
        _grayTex = new Texture2D?[Count];
        _off = new Point[Count];
        if (Count == 0) Console.WriteLine($"[Chara] コマがありません: {folder}");
        var token = _cts.Token;
        // 前のコマから先に読む (流しはじめが早い)。2 本のスレッドで読む
        int next = -1;
        for (int w = 0; w < Math.Min(2, Count); w++)
            new Thread(() =>
            {
                int i;
                while (!token.IsCancellationRequested && (i = Interlocked.Increment(ref next)) < files.Length)
                {
                    try { _ready.Enqueue(Decode(i, files[i])); }
                    catch (Exception e) { Console.WriteLine($"[Chara] {files[i]} を読めませんでした ({e.Message})"); _ready.Enqueue(new Decoded { Index = i }); }
                }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
    }

    private static Decoded Decode(int index, string path)
    {
        ImageResult img;
        using (var fs = Skin.OpenRead(path)) img = ImageResult.FromStream(fs, ColorComponents.RedGreenBlueAlpha);
        int w = img.Width, h = img.Height; var d = img.Data;
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (d[(y * w + x) * 4 + 3] != 0) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        if (x1 < 0) return new Decoded { Index = index };     // 全部透明
        int cw = x1 - x0 + 1, ch = y1 - y0 + 1;
        var px = new byte[cw * ch * 4];
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++)
            {
                int s = ((y + y0) * w + x + x0) * 4, t = (y * cw + x) * 4;
                int a = d[s + 3];
                px[t] = (byte)(d[s] * a / 255); px[t + 1] = (byte)(d[s + 1] * a / 255); px[t + 2] = (byte)(d[s + 2] * a / 255); px[t + 3] = (byte)a;
            }
        return new Decoded { Index = index, X = x0, Y = y0, W = cw, H = ch, Px = px };
    }

    /// <summary>読めたコマを、画面の機器に渡す (主スレッドで、毎フレーム呼ぶ。1 回に、最大 maxPerCall コマ)。</summary>
    public void Pump(int maxPerCall = 6)
    {
        while (maxPerCall-- > 0 && _ready.TryDequeue(out var d))
        {
            if (d.Px != null)
            {
                var t = new Texture2D(_gd, d.W, d.H);
                t.SetData(d.Px);
                _tex[d.Index] = t; _off[d.Index] = new Point(d.X, d.Y);
                Bytes += d.Px.Length;
            }
            _uploaded++;
        }
    }

    /// <summary>全部のコマを読み終わるまで待つ (長くても maxSec 秒)。画面が出る前だけに使う。</summary>
    public void Finish(double maxSec)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true) { Pump(int.MaxValue); if (Loaded || sw.Elapsed.TotalSeconds >= maxSec) break; Thread.Sleep(1); }
        if (Game1.FrameLog) Console.WriteLine($"[Chara] 読み終わるのを待った {sw.ElapsedMilliseconds}ms {_uploaded}/{Count} {Path.GetFileName(Folder)}");
    }

    /// <summary>流しはじめてから seconds 秒のコマを、pos (720x640 の左上) に描く。loop なら、くり返す。コマが、まだ読めていなければ、描かない。</summary>
    public void Draw(SpriteBatch sb, Vector2 pos, double seconds, bool loop, float alpha = 1f, float scale = 1f, bool flip = false, bool gray = false)
    {
        if (Count == 0) return;
        int i = (int)(seconds * Fps);
        i = loop ? ((i % Count) + Count) % Count : Math.Clamp(i, 0, Count - 1);
        var t = _tex[i];
        if (Game1.FrameLog) LogFirst(t != null);
        if (t == null) return;
        if (gray) t = _grayTex[i] ??= MakeGray(t);
        float ox = flip ? FrameW - _off[i].X - t.Width : _off[i].X;   // 左右反転のときは、720 の幅の中で、位置も反転
        sb.Draw(t, pos + new Vector2(ox, _off[i].Y) * scale, null, Color.White * alpha, 0f, Vector2.Zero, scale, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
    }

    // 開発用: はじめて描こうとした時刻と、はじめて本当に出た時刻
    private double _askedAt = -1; private bool _shown; private int _holes;
    private void LogFirst(bool ok)
    {
        if (_shown) { if (!ok) _holes++; else if (_holes > 0) { Console.WriteLine($"[Chara] とちゅうで {_holes} コマ抜けた {Path.GetRelativePath(Env.Default, Folder)}"); _holes = 0; } return; }
        if (_askedAt < 0) _askedAt = Env.Now; if (!ok) return;
        _shown = true; Console.WriteLine($"[Chara] 出た {Env.Now:0.000} 秒 (描こうとしてから {(Env.Now - _askedAt) * 1000:0}ms) {Path.GetRelativePath(Env.Default, Folder)}");
    }

    /// <summary>体の真ん中を center に合わせて、回して描く (turn はラジアン)。</summary>
    public void DrawTurned(SpriteBatch sb, Vector2 center, double seconds, float turn, bool flip)
    {
        if (Count == 0 || _tex[(int)(seconds * Fps) % Count] is not { } t) return;
        var body = new Vector2(367, 377) - _off[(int)(seconds * Fps) % Count].ToVector2(); if (flip) body.X = t.Width - body.X;
        sb.Draw(t, center, null, Color.White, turn, body, 1, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
    }

    /// <summary>色をぬいた (白黒の) 画像。透明さは、そのまま。</summary>
    private Texture2D MakeGray(Texture2D src)
    {
        var px = new Color[src.Width * src.Height];
        src.GetData(px);
        for (int k = 0; k < px.Length; k++)
        {
            var c = px[k];                                   // 乗算済みアルファ
            byte l = (byte)Math.Min(255, (int)(c.R * 0.299f + c.G * 0.587f + c.B * 0.114f));
            px[k] = new Color(l, l, l, c.A);
        }
        var g = new Texture2D(_gd, src.Width, src.Height);
        g.SetData(px);
        return g;
    }

    public void Dispose()
    {
        _cts.Cancel();
        foreach (var t in _grayTex) t?.Dispose();
        foreach (var t in _tex) t?.Dispose();
    }
}
