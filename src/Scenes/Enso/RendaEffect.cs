using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 連打を叩くと、1 打に 1 つ、背景のすぐ前を飛んでいくもの (background/renda/番号/*.png)。踊り子とレーンの後ろ。
/// 矢と鳥は、下の背景から、右上へ斜めに、レーンの後ろを通って、上の背景へ。手裏剣は、上と下の背景を (レーンの高さは避けて)、左から右へ。
/// 矢の場所と速さは、参考の画面 1 枚から: 飛んでいる音符の場所で叩いた時刻がわかるので、0〜8 コマ前と 20〜28 コマ前の 8 本ずつの、高さの差で決めた。
/// </summary>
public sealed class RendaEffect
{
    private const float Step = 8.7f;                                 // 斜め: 1 コマ (1/60 秒) に、右と上へ、これだけずつ
    private const float FromX = 215, ToX = 1120, FromUp = 145;       // 斜め: 出てくる場所 (絵の中心)。高さは、画面の下の端から、FromUp まで
    private const float Across = 17.3f;                     // 手裏剣: 1 コマに、右へこれだけ (参考の連番から。回る速さも)
    private const double TurnSec = 1;                              // 手裏剣が 1 回まわる時間
    private const int Max = 25;                                      // 同時に出るのは、ここまで。次が出ると、いちばん古いものが、パッと消える (参考の連番: 26 打めで、1 打めの手裏剣が消える)
    private const float UpH = 276, DownY = 540, DownH = 474;         // 上の背景の高さと、下の背景 (下の帯まで)

    private readonly List<(double At, Vector2 From, int Pic)> _list = new();
    private AupAnimation.Picture[] _pics = Array.Empty<AupAnimation.Picture>(); private bool _across;

    /// <summary>絵を読む (別のスレッドから)。</summary>
    public void Read(string dir, string? move)
    {
        _across = move == "across";
        _pics = Skin.GetSet(dir, "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Select(AupAnimation.Picture.Read).OfType<AupAnimation.Picture>().ToArray();
    }
    public void Upload(GraphicsDevice gd) { foreach (var p in _pics) p.Upload(gd); }

    public void Hit(double now)
    {
        if (_pics.Length == 0) return;
        while (_list.Count >= Max) _list.RemoveAt(0);
        var r = Random.Shared; float y = r.NextSingle() * (UpH + DownH);
        _list.Add((now, _across ? new Vector2(-64, y < UpH ? y : y - UpH + DownY) : new Vector2(FromX + r.NextSingle() * (ToX - FromX), Gfx.H - r.NextSingle() * FromUp), r.Next(_pics.Length)));       // 色は、くじ (仮)
    }

    public void Draw(SpriteBatch sb, double now)
    {
        Vector2 At((double At, Vector2 From, int Pic) e) { float f = (float)((now - e.At) * 60); return e.From + (_across ? new Vector2(Across, 0) : new Vector2(Step, -Step)) * f; }
        _list.RemoveAll(e => At(e) is var p && (p.X > Gfx.W + 150 || !_across && p.Y < -150));       // 画面の外へ、すっかり出たら終わり (矢と鳥は、レーンの後ろを通って、上の背景へ抜ける)
        foreach (var e in _list)
        {
            if (_pics[e.Pic].Tex is not { } tex) continue;
            sb.Draw(tex, At(e), null, Color.White, _across ? (float)((now - e.At) / TurnSec * MathHelper.TwoPi) : 0, new Vector2(tex.Width, tex.Height) / 2, 1, SpriteEffects.None, 0);
        }
    }

    public void Clear() => _list.Clear();
    public void Dispose() { foreach (var p in _pics) p.Tex?.Dispose(); _pics = Array.Empty<AupAnimation.Picture>(); }
}
