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
    // MT_FXTEST=pattern: 2 つの出方を、1 秒に 4 コマずつ。0〜5 コマ目 = いつも、6〜 = 音符が 1 コマ残る方 (それぞれ、12 コマ前にも叩いている)
    private void Pattern(GameContext c)
    {
        int n = (int)(DevTime * 4 + 1e-6), f = n % 6; bool late = n / 6 % 2 == 1; double now = 1 + f / 60.0; var p = new Vector2(617.5f, 384.5f);
        var e = new HitEffect(); var fly = new FlyingNotes(false, false, false); e.Hit(false, false, 0, 1 - 12 / 60.0, false); e.Hit(true, false, 0, 1, late); fly.Add(true, false, 1 + HitEffect.FlyDelay);
        Gfx.Begin(c.Sb); if (_a.Judge != null) c.Sb.Draw(_a.Judge, p - new Vector2(97.5f, 94.5f), Color.White); e.DrawFace(c.Sb, _a, p, now); fly.DrawNotes(c.Sb, _a, now); c.Sb.End();
        e.DrawFront(c.Sb, _a, p, now);
    }
    public void Draw(GameContext c)
    {
        c.Gd.Clear(new Color(40, 40, 40)); if (Environment.GetEnvironmentVariable("MT_FXTEST") == "pattern") { Pattern(c); return; }
        for (int i = 0; i < 10; i++)
        {
            var p = new Vector2(192 + 384 * (i % 5), 280 + 540 * (i / 5));
            Gfx.Begin(c.Sb); if (_a.Judge != null) c.Sb.Draw(_a.Judge, p - new Vector2(97.5f, 94.5f), Color.White);
            if (Stack)
            {
                var e = new HitEffect(); double now = ((int)DevTime * 10 + i) / 60.0;
                for (int k = 0; k < 3; k++) if (now >= k * 5 / 60.0 - 1e-9) e.Hit(true, big, k % 2, k * 5 / 60.0, false);
                e.DrawFace(c.Sb, _a, p, now); c.Sb.End(); e.DrawFront(c.Sb, _a, p, now); continue;
            }
            HitEffect.DrawFace(c.Sb, _a, p, (int)DevTime * 10 + i, big, 0); c.Sb.End();
            HitEffect.DrawFront(c.Sb, _a, p, (int)DevTime * 10 + i, big, 0);
        }
    }
    public void Dispose() => _a.Dispose();
}
