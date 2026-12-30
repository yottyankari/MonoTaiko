using System;
using Microsoft.Xna.Framework;

namespace MonoTaiko;

/// <summary>開発用 (MT_FXTEST=1): 大音符の良のエフェクトを、1 コマずつ並べる。10 コマで 1 ページ、1 秒ごとに次のページ。</summary>
public sealed class HitEffectTest(GameContext ctx, bool big) : IScene
{
    private static readonly bool Stack = Environment.GetEnvironmentVariable("MT_FXTEST") == "stack";      // 5 コマおきに 良 → 可 → 良 と叩いたときの、文字の重なり
    private readonly EnsoAssets _a = new(ctx.Gd); private readonly double _start = Env.Now;
    public string DevName => "fx";
    public double DevTime => Env.Now - _start;
    public void Update(GameContext c) { }
    public void Draw(GameContext c)
    {
        c.Gd.Clear(new Color(40, 40, 40));
        for (int i = 0; i < 10; i++)
        {
            var p = new Vector2(192 + 384 * (i % 5), 280 + 540 * (i / 5));
            Gfx.Begin(c.Sb); if (_a.Judge != null) c.Sb.Draw(_a.Judge, p - new Vector2(97.5f, 94.5f), Color.White);
            if (Stack)
            {
                var e = new HitEffect(); double now = ((int)DevTime * 10 + i) / 60.0;
                for (int k = 0; k < 3; k++) if (now >= k * 5 / 60.0 - 1e-9) e.Hit(big, k % 2, k * 5 / 60.0);
                e.DrawFace(c.Sb, _a, p, now); c.Sb.End(); e.DrawFront(c.Sb, _a, p, now); continue;
            }
            HitEffect.DrawFace(c.Sb, _a, p, (int)DevTime * 10 + i, big, 0); c.Sb.End();
            HitEffect.DrawFront(c.Sb, _a, p, (int)DevTime * 10 + i, big, 0);
        }
    }
    public void Dispose() => _a.Dispose();
}
