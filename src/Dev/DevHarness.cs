using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MonoTaiko;

/// <summary>
/// 開発用の動作確認 (環境変数。ふだんは何もしない)。
///   MT_SPEED=8              時計を速める (音はずれる)           → Env.Speed
///   MT_EXIT=秒              その時刻に終了
///   MT_SHOTS=フォルダ       スクリーンショットの保存先
///   MT_SHOTAT="0:1.5,1:0.1" 撮る時刻 (画面の DevName:その中の秒)
///   MT_MENU=1               起動時に設定を開く
///   MT_FADELOG=1            タイトルのフェードの値を出力
/// 注意: 撮影は 1 コマに 0.2 秒ほどかかるので、フェードなど短い動きの確認には、MT_FADELOG のほうを使う。
/// </summary>
public sealed class DevHarness
{
    private readonly string? _shotDir = Environment.GetEnvironmentVariable("MT_SHOTS");
    private readonly Queue<(string Name, double Sec)> _shotAt = new();
    private readonly double _exitAt = double.TryParse(Environment.GetEnvironmentVariable("MT_EXIT"), out var e) ? e : -1;

    public bool OpenMenuAtStart { get; } = Environment.GetEnvironmentVariable("MT_MENU") == "1";

    public DevHarness()
    {
        if (_shotDir != null) Directory.CreateDirectory(_shotDir);
        string? at = Environment.GetEnvironmentVariable("MT_SHOTAT");
        if (at == null) return;
        foreach (var s in at.Split(','))
        {
            var p = s.Split(':');
            if (p.Length == 2 && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) _shotAt.Enqueue((p[0], d));
        }
    }

    private double _f12At = double.TryParse(Environment.GetEnvironmentVariable("MT_F12"), out var f) ? f : -1;
    /// <summary>MT_F12=秒: その時刻に F12 (スクリーンショット) を押したことにする。</summary>
    public bool PressF12()
    {
        if (_f12At < 0 || Env.Now < _f12At) return false;
        _f12At = -1; return true;
    }

    public bool ShouldExit => _exitAt >= 0 && Env.Now >= _exitAt;

    private double _winAt = double.TryParse(Environment.GetEnvironmentVariable("MT_WINSHOT"), out var ws) ? ws : -1;
    /// <summary>MT_WINSHOT=秒: その時刻の、窓の絵 (録画中のしるしも入る) を、MT_SHOTS に window.png で保存する。</summary>
    public void WindowShot(Microsoft.Xna.Framework.Graphics.GraphicsDevice gd)
    {
        if (_winAt < 0 || _shotDir == null || Env.Now < _winAt) return;
        _winAt = -1; int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight; var px = new Microsoft.Xna.Framework.Color[w * h];
        gd.GetBackBufferData(px); using var t = new Microsoft.Xna.Framework.Graphics.Texture2D(gd, w, h); t.SetData(px);
        using var fs = File.Create(Path.Combine(_shotDir, "window.png")); t.SaveAsPng(fs, w, h);
    }

    /// <summary>描き終えた後に呼ぶ。撮る時刻になっていれば、仮想解像度の画面を PNG にする。</summary>
    public void AfterDraw(IScene? scene, Presenter presenter)
    {
        if (_shotDir == null || _shotAt.Count == 0 || scene == null) return;
        var next = _shotAt.Peek();
        if (scene.DevName != next.Name || scene.DevTime < next.Sec) return;
        _shotAt.Dequeue();
        using var fs = File.Create(Path.Combine(_shotDir, $"shot_{next.Name}_{next.Sec:000.00}.png"));
        presenter.Target.SaveAsPng(fs, Gfx.W, Gfx.H);
    }
}

