using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;

namespace MonoTaiko;

/// <summary>
/// 開発用: .aup2 だけを再生する画面。
///   MT_AUP="ファイル"            くり返し再生する (画像は、その .aup2 と同じフォルダから。小さいものは、まん中に)
///   MT_AUPEND=1                  動きの最後の値を、そのオブジェクトの最後のコマにする (タイトルと同じ)
///   MT_AUPFRAMES="0,60,120"      そのコマを、止めて並べる (画面の半分より大きいものは、1 秒ずつ順に)
/// </summary>
public sealed class AupViewer : IScene
{
    private readonly AupAnimation _aup; private double _start = -1;
    private static readonly int[]? Stills = Environment.GetEnvironmentVariable("MT_AUPFRAMES")?.Split(',').Select(int.Parse).ToArray();

    public AupViewer(GameContext ctx, string file)
    {
        file = Path.GetFullPath(file); _aup = AupAnimation.Load(ctx.Gd, file, Environment.GetEnvironmentVariable("MT_AUPEND") == "1") ?? throw new FileNotFoundException("aup2 を読めません", file);
        Console.WriteLine($"[aup] {Path.GetFileName(file)} {_aup.Width}x{_aup.Height} {_aup.Rate}fps {_aup.Frames} コマ");
    }

    public string DevName => "aup";
    public double DevTime => _start < 0 ? 0 : Env.Now - _start;
    public void Update(GameContext ctx) { if (_start < 0) _start = Env.Now; }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; Gfx.Begin(sb);
        sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), new Color(90, 90, 90));
        if (Stills == null) _aup.Draw(sb, new Vector2((Gfx.W - _aup.Width) / 2, (Gfx.H - _aup.Height) / 2), DevTime, 1);
        else if (_aup.Width * 2 > Gfx.W)       // 大きいものは、1 秒ずつ、順に見せる
        {
            int f = Stills[Math.Min((int)DevTime, Stills.Length - 1)];
            _aup.Draw(sb, Vector2.Zero, (f + 0.5) / _aup.Rate, 1);
        }
        else
            for (int i = 0, cols = Math.Max(1, Gfx.W / Math.Max(1, _aup.Width)); i < Stills.Length; i++)
                _aup.Draw(sb, new Vector2(i % cols * _aup.Width, i / cols * _aup.Height), (Stills[i] + 0.5) / _aup.Rate, 1);
        sb.End();
    }

    public void Dispose() => _aup.Dispose();
}
