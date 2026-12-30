using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>タイトルで流す 1 本 (aup2 のアニメーションか、mp4 の動画)。</summary>
public interface IClip : IDisposable
{
    string Name { get; }
    double Duration { get; }
    /// <summary>流し始める (音があれば鳴らす)。</summary>
    void Start();
    /// <summary>t = 流し始めてからの秒。</summary>
    void Update(double t);
    void Draw(SpriteBatch sb, double t);

    /// <summary>この動画では、最初と最後に黒フェードをかけるか。</summary>
    bool UsesBlackFade => true;
    /// <summary>終わったあと、真っ暗な画面で、右上の札・IC・QR が消えていくのを待つ秒数 (0 = 待たない)。</summary>
    double HudFadeAfterEnd => 0;
}

/// <summary>00.title/N/Anime.aup2。</summary>
public sealed class AupClip : IClip
{
    private readonly AupAnimation _movie;
    private readonly string _dir;
    private OneShot? _audio;
    private int _soundsStarted;

    public string Name { get; }
    public double Duration => _movie.Duration;

    private AupClip(string name, AupAnimation movie, string dir) { Name = name; _movie = movie; _dir = dir; }

    public static AupClip? Load(GraphicsDevice gd, string dir, string name)
    {
        var m = AupAnimation.Load(gd, Path.Combine(dir, "Anime.aup2"), endOnLast: true);
        return m == null ? null : new AupClip(name, m, dir);
    }

    public void Start() { }

    public void Update(double t)
    {
        // 音声ファイルのオブジェクト: 始まりのコマになったら鳴らす
        var snd = _movie.Sounds;
        while (_soundsStarted < snd.Count && _movie.FrameAt(t) >= snd[_soundsStarted].Start)
        {
            var s = snd[_soundsStarted++];
            string p = Path.Combine(_dir, s.File);
            if (Skin.Exists(p)) { _audio?.Dispose(); _audio = OneShot.PlayFile(p, s.Offset); }
        }
    }

    public void Draw(SpriteBatch sb, double t) => _movie.DrawFrame(sb, Vector2.Zero, _movie.FrameAt(t));

    public void Dispose() { _audio?.Dispose(); _movie.Dispose(); }
}

/// <summary>
/// 00.title/25th/video.mp4 (Media Foundation で読む)。
/// 1080p の 120fps は、描画の合間には読み切れないので、別のスレッドで先読みする (間に合わないコマは飛ばす)。
/// </summary>
public sealed class VideoClip : IClip
{
    /// <summary>25 周年アニメーションは、黒フェードをかけない。終わると画面が暗くなり、そのあとで右上の札・IC・QR が 0.25 秒かけて消える。</summary>
    public bool UsesBlackFade => false;
    public double HudFadeAfterEnd => 0.25;

    private const int Buffers = 6;

    private readonly MfReader _video;
    private readonly Texture2D _tex;
    private readonly MemoryStream? _pcm;
    private readonly ConcurrentQueue<(double Time, uint[] Pix)> _ready = new();   // 読めたコマ (時刻の順)
    private readonly ConcurrentQueue<uint[]> _free = new();                       // 空いている入れ物
    private readonly Thread _thread;
    private volatile bool _stop;
    private OneShot? _audio;
    private int _shown;
    private int _decoded; private long _decodeMs;

    public string Name { get; }
    public double Duration { get; }

    private VideoClip(string name, MfReader v, MemoryStream? pcm, GraphicsDevice gd)
    {
        Name = name; _video = v; _pcm = pcm;
        _tex = new Texture2D(gd, v.Width, v.Height, false, SurfaceFormat.Bgr32);   // 読んだ並び (B,G,R,X) のまま送る
        Duration = v.DurationSec > 0.1 ? v.DurationSec : 5;
        for (int i = 0; i < Buffers; i++) _free.Enqueue(new uint[v.Width * v.Height]);
        Console.WriteLine($"[Video] {v.Width}x{v.Height} {v.Fps:0.##}fps {v.DurationSec:0.00}s 音={(pcm == null ? "なし" : pcm.Length + "バイト")}");
        _thread = new Thread(Decode) { IsBackground = true, Name = "VideoClip" };
        _thread.Start();   // 流し始める前から読んでおく
    }

    public static VideoClip? Load(GraphicsDevice gd, string path, string name)
    {
        if (!Skin.Exists(path)) return null;
        path = Skin.PathOf(path);
        MfReader? v = null;
        try
        {
            v = new MfReader(path, video: true);
            return new VideoClip(name, v, ReadAllAudio(path), gd);
        }
        catch (Exception e)
        {
            Console.WriteLine($"[Video] {path} を読めませんでした ({e.Message})");
            v?.Dispose();
            return null;
        }
    }

    /// <summary>音を全部メモリに読む (音の無い動画なら null)。</summary>
    private static MemoryStream? ReadAllAudio(string path)
    {
        try
        {
            using var a = new MfReader(path, video: false);
            var ms = new MemoryStream();
            short[] buf = new short[4096];
            while (a.ReadAudio(ref buf, out int count, out _))
            {
                var bytes = new byte[count * 2];
                Buffer.BlockCopy(buf, 0, bytes, 0, bytes.Length);
                ms.Write(bytes, 0, bytes.Length);
            }
            return ms.Length > 0 ? ms : null;
        }
        catch { return null; }
    }

    private void Decode()
    {
        try
        {
            while (!_stop)
            {
                if (!_free.TryDequeue(out var buf)) { Thread.Sleep(2); continue; }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (!_video.ReadVideo(buf, out long ts, raw: true)) break;   // 終わり
                _decodeMs += sw.ElapsedMilliseconds; _decoded++;
                _ready.Enqueue((ts / 1e7, buf));
            }
        }
        catch (Exception e) { if (!_stop) Console.WriteLine($"[Video] 読み込み中に失敗 ({e.Message})"); }
    }

    /// <summary>1 コマ目が、白い画面か (読めるまで待つ)。</summary>
    public bool StartsWhite
    {
        get
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); while (!_ready.TryPeek(out _) && sw.ElapsedMilliseconds < 1500) Thread.Sleep(1);
            if (!_ready.TryPeek(out var f)) return false; uint p = f.Pix[f.Pix.Length / 2 + _video.Width / 2]; return (p & 255) > 200 && (p >> 8 & 255) > 200 && (p >> 16 & 255) > 200;
        }
    }

    public void Start()
    {
        // 1 コマ目を先に画面へ送っておく (初回の転送は時間がかかるので、フェードの途中で引っかからないように)
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!_ready.TryPeek(out _) && sw.ElapsedMilliseconds < 1500) Thread.Sleep(1);
        if (_ready.TryPeek(out var first)) _tex.SetData(first.Pix);
        if (_pcm != null) _audio = OneShot.PlayPcm(_pcm, MfReader.AudioRate, MfReader.AudioChannels);
    }

    public void Update(double t)
    {
        // 時刻に来たコマのうち、いちばん新しいものだけを画面に送る (遅れていれば、途中のコマは飛ばす)
        (double Time, uint[] Pix)? latest = null;
        while (_ready.TryPeek(out var f) && f.Time <= t)
        {
            _ready.TryDequeue(out f);
            if (latest != null) _free.Enqueue(latest.Value.Pix);
            latest = f;
        }
        if (latest == null) return;
        _tex.SetData(latest.Value.Pix);
        _free.Enqueue(latest.Value.Pix);
        _shown++;
    }

    public void Draw(SpriteBatch sb, double t)
    {
        float k = Math.Min(Gfx.W / (float)_tex.Width, Gfx.H / (float)_tex.Height);   // 画面に収める
        int w = (int)(_tex.Width * k), h = (int)(_tex.Height * k);
        sb.Draw(_tex, new Rectangle((Gfx.W - w) / 2, (Gfx.H - h) / 2, w, h), null, Color.White, 0f, Vector2.Zero, _video.Flipped ? SpriteEffects.FlipVertically : SpriteEffects.None, 0f);
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(2000);
        Console.WriteLine($"[Video] {_shown} コマを表示 / {_decoded} コマを読んだ (1 コマ平均 {(_decoded > 0 ? (double)_decodeMs / _decoded : 0):0.0}ms)");
        _audio?.Dispose();
        _video.Dispose();
        _tex.Dispose();
    }
}
