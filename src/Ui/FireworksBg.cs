using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 背景の花火 (Background_Fireworks.png)。横に 2 つ並んだ画像のどちらかを、ランダムな位置に出し、
/// 減速しながら大きくなり、最後の 0.25 秒でフェードして消える。
/// </summary>
public sealed class FireworksBg : IDisposable
{
    // 調整用
    private const double SpawnMin = 0.5, SpawnMax = 1.2;     // つぎの花火までの間隔 (秒)
    private const int MaxCount = 1;                       // 画面に同時に出る花火の数
    private const double Life = 1.5;                          // 出てから消えるまで (秒)
    private const double FadeOutSec = 0.25;                   // 終わりの、フェードで消える時間 (秒)
    private const float StartScale = 0.3f;                    // 出たときの大きさ (そこから、減速しながら大きくなる)
    private const float ScaleMin = 0.7f, ScaleMax = 1.0f;     // 最終的な大きさ (ランダム)
    private const float YMin = 40, YMax = 260;                // 出る位置 (画面の上からの px)。空のところ (ぼかしが透けている所)
    private const float XMin = 60, XMax = 1860;

    private struct Fw { public int Kind; public Vector2 Pos; public float Scale; public double Born; }

    private readonly Texture2D _tex;
    private readonly int _half;
    private readonly List<Fw> _list = new();
    private readonly Random _rng = new();
    private double _nextAt = -1;

    public FireworksBg(GraphicsDevice gd, string path)
    {
        _tex = Gfx.LoadTexture(gd, path);
        _half = _tex.Width / 2;      // 横に 2 分割
    }

    /// <summary>now = 経過秒 (Env.Now などの時計)。</summary>
    public void Update(double now)
    {
        _list.RemoveAll(f => now - f.Born >= Life);
        if (_nextAt < 0) _nextAt = now;
        if (_list.Count < MaxCount && now >= _nextAt)   // 画面に出ているのが MaxCount 個なら、消えるまで出さない
        {
            _list.Add(new Fw
            {
                Kind = _rng.Next(2),                                          // どちらの花火か
                Pos = new Vector2(XMin + (float)(_rng.NextDouble() * (XMax - XMin)), YMin + (float)(_rng.NextDouble() * (YMax - YMin))),
                Scale = ScaleMin + (float)_rng.NextDouble() * (ScaleMax - ScaleMin),
                Born = now,
            });
            _nextAt = now + SpawnMin + _rng.NextDouble() * (SpawnMax - SpawnMin);
        }
    }

    /// <summary>SpriteBatch は、呼ぶ側で Begin / End する (通常のアルファ)。</summary>
    public void Draw(SpriteBatch sb, double now)
    {
        foreach (var f in _list)
        {
            double age = now - f.Born;
            if (age < 0) continue;
            float u = (float)Math.Clamp(age / Life, 0, 1);
            float ease = 1 - (1 - u) * (1 - u) * (1 - u);                      // 減速 (はじめは速く、だんだん遅く)
            float scale = f.Scale * (StartScale + (1 - StartScale) * ease);
            float alpha = (float)Math.Clamp((Life - age) / FadeOutSec, 0, 1);   // 終わりの 0.25 秒で、消える
            var src = new Rectangle(f.Kind * _half, 0, _half, _tex.Height);
            sb.Draw(_tex, f.Pos, src, Color.White * alpha, 0, new Vector2(_half / 2f, _tex.Height / 2f), scale, SpriteEffects.None, 0);
        }
    }

    public void Dispose() => _tex.Dispose();
}
