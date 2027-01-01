using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 曲の読み込み画面。虹の幕が左右から閉じて (前の画面の上)、曲名とヒントを出し、幕が開いて次の画面になる。
/// 動きの数字は、03.songloading/参考 の連番 (60fps) から測った。画面の切りかえは、幕が閉じている間に行う (SceneManager.Transition)。
/// </summary>
public sealed class SongLoading : ITransition
{
    private const int InFrames = 50, CloseAt = 29, OutFrames = 50;       // 入り: 0〜29 で幕が閉じる → 50 で全部出そろう / 出: 0〜19 で消えて → 20〜50 で幕が開く
    private const double HoldSec = 1.5;
    private const float CloseSpeed = 33.1f, OpenSpeed = 31.9f;           // 幕の速さ (px / コマ)
    private static readonly float[] CharaInY = { -45, -63, -80, -93, -105, -115, -123, -129, -132, -130, -126, -122, -117, -108, -96, -83, -69, -54, -39, -19, 0 };      // 30 コマ目から
    private static readonly float[] CharaInX = { -337, -320, -303, -286, -269, -252, -233, -213, -193, -173, -152, -133, -113, -95, -78, -62, -47, -34, -19, -9, 0 };
    private static readonly float[] CharaOutY = { 0, 7, 13, 17, 19, 20, 0, -25, -46, -72, -102, -133, -164, -200, -238, -278, -323, -371, -420 };
    private static float Tab(float[] t, double f) { if (f <= 0) return t[0]; if (f >= t.Length - 1) return t[^1]; int i = (int)f; return MathHelper.Lerp(t[i], t[i + 1], (float)(f - i)); }
    private static float U(double v) => (float)Math.Clamp(v, 0, 1);

    private static Texture2D? _bg, _curtain, _light, _chara, _songBg, _wash, _skipBar;      // 1 度読んだら、ずっと持っておく
    private static bool _loaded;
    private static string Dir => Path.Combine(Env.Default, "graphics", "03.songloading");
    public static void DropCache() { foreach (var t in new[] { _bg, _curtain, _light, _chara, _songBg, _wash, _skipBar }) t?.Dispose(); _bg = _curtain = _light = _chara = _songBg = _wash = _skipBar = null; _loaded = false; }
    /// <summary>画像を先に読んでおく (幕が閉じはじめるときに、カクッとならないように)。</summary>
    public static void Preload(GraphicsDevice gd)
    {
        if (_loaded) return;
        _loaded = true;
        Texture2D? T(string n) { var p = Path.Combine(Dir, n); return Skin.Exists(p) ? Gfx.LoadTexture(gd, p) : null; }
        _bg = T("bg.png"); _curtain = T("bg_fade.png"); _light = T("bg_light.png"); _chara = T("Chara.png"); _songBg = T("song_bg.png"); _wash = T("WashHand.png"); _skipBar = T("EnsoSkip.png");
    }
    private const double CoinHoldSec = 0.25, CoinFadeSec = 0.25;          // 「{n}コイン」: 曲名が出てから CoinHoldSec 後に消えはじめる / 消える長さは仮
    private readonly RenderTarget2D _text; private readonly CoinPrompt _coin;
    private readonly Action<GameContext> _swap;
    private readonly Func<bool>? _hold; private readonly bool _skip, _last;                                          // 最後の曲 (3 曲目): どんかつの代わりに、最後の曲の板を、フェードなしで出す
    private readonly double _start = Env.Now;
    private double _outAt = -1;
    private bool _swapped;
    public bool Done { get; private set; }
    /// <summary>幕が、画面を全部かくしているか (下の画面は、描かなくてよい)。</summary>
    public bool Covers => (Env.Now - _start) * 60 >= CloseAt + 1 && (_outAt < 0 || (Env.Now - _outAt) * 60 < 20);

    /// <param name="swap">幕が閉じている間 (開く直前) に、1 回だけ呼ぶ。ここで、下の画面を入れかえる。</param>
    /// <param name="last">1 コインの最後の曲か。</param>
    /// <param name="skip">「演奏スキップON」の帯を出すか。</param>
    /// <param name="hold">true の間は、幕を開かずに待つ (LAN 対戦で、相手の用意ができるまで)。</param>
    public SongLoading(GameContext ctx, string title, string sub, Action<GameContext> swap, bool last = false, bool skip = false, Func<bool>? hold = null)
    {
        _swap = swap; _hold = hold;
        Preload(ctx.Gd);
        _skip = skip; _last = last && _wash != null;                                    // 画像がなければ、いつもの、どんかつ
        _coin = new CoinPrompt(ctx, creditOnly: true); if (Credits.Coins >= 1) _coin.PrepareCreditOnly(Credits.Coins);
        _text = new RenderTarget2D(ctx.Gd, Gfx.W, 1000 - TextTop);
        ctx.Gd.SetRenderTarget(_text); ctx.Gd.Clear(Color.Transparent);
        Gfx.Begin(ctx.Sb);
        Line(ctx, FontRole.Main, title, 65, 393, Color.White, 8f);
        Line(ctx, FontRole.Main, sub, 40, 472, Color.Black, 0);
        if (_skip) Line(ctx, FontRole.Sub, "演奏スキップON", 30, 107, Color.Black, 0, cx: 350);        // 場所は、参考の画像から
        var hint = _last ? Array.Empty<string>() : PickHint(Path.Combine(Dir, "hint.txt"));        // 最後の曲の板と重なるので、ヒントは出さない (仮)
        if (hint.Length > 0) Line(ctx, FontRole.Sub, "ゲームのヒント", 32, 750, Color.White, 4f);
        for (int i = 0; i < hint.Length; i++) Line(ctx, FontRole.Sub, hint[i], 32, 813 + 53 * i, Color.Black, 0);
        if (_last && PickHint(Path.Combine(Dir, "last.txt")) is { Length: > 0 } words) Line(ctx, FontRole.Sub, words[0], 40, 640, Color.White, 4f, new Color(36, 167, 194));        // 場所・色は、参考の画像から
        ctx.Sb.End(); ctx.Gd.SetRenderTarget(null);
    }

    internal const int TextTop = 60;
    internal static void Line(GameContext ctx, FontRole role, string s, int size, float cy, Color fill, float edge, Color? edgeColor = null, float cx = Gfx.W / 2f)
    {
        if (s.Length == 0) return;
        if (s.Contains('\n')) { var l = s.Split('\n'); for (int i = 0; i < l.Length; i++) Line(ctx, role, l[i], size, cy + 56 * (i - (l.Length - 1) / 2f), fill, edge, edgeColor, cx); return; }      // サブタイトルが 2 行: 元の場所を中心に、上下に分ける (間隔は、参考の画面から)
        var f = ctx.Fonts.Get(role, size); var m = TextDraw.MeasureSpaced(f, s, role);
        int size0 = size;
        while (m.X > 1400 && size > 16) { size -= 2; f = ctx.Fonts.Get(role, size); m = TextDraw.MeasureSpaced(f, s, role); }
        edge = edge * size / size0;       // 小さくしたら、縁も細く
        var pos = new Vector2(cx - m.X / 2f, cy - TextTop - m.Y / 2f);
        if (edge > 0) TextDraw.OutlinedSpaced(ctx.Sb, f, role, s, pos, fill, edgeColor ?? Color.Black, edge); else TextDraw.Spaced(ctx.Sb, f, role, s, pos, fill);
    }

    /// <summary>hint.txt: 空の行で区切った、1 つずつのヒント。1 つを、くじで選ぶ。ファイルがなければ、出さない。</summary>
    internal static string[] PickHint() => PickHint(Path.Combine(Dir, "hint.txt"));
    private static string[] PickHint(string path)
    {
        if (!Skin.Exists(path)) return Array.Empty<string>();
        var all = new List<string[]>(); var cur = new List<string>();
        foreach (var raw in Skin.ReadAllLines(path, Encoding.UTF8))
        {
            if (raw.Trim().Length > 0) cur.Add(raw.Trim());
            else if (cur.Count > 0) { all.Add(cur.ToArray()); cur.Clear(); }
        }
        if (cur.Count > 0) all.Add(cur.ToArray());
        return all.Count == 0 ? Array.Empty<string>() : all[Random.Shared.Next(all.Count)];
    }

    public void Update(GameContext ctx)
    {
        CharaSet.PumpPrepared(); EnsoBackground.PumpPrepared();
        if (Credits.Coins >= 1) _coin.PrepareCreditOnly(Credits.Coins);
        double now = Env.Now, f = (now - _start) * 60;
        if (_outAt < 0)
        {
            if (f / 60 < InFrames / 60.0 + HoldSec) return;
            if (!_swapped) { _swapped = true; _swap(ctx); return; }      // 次のフレームの頭で、下の画面が入れかわる
            if (_hold?.Invoke() == true) return;
            _outAt = Env.Now;
        }
        else if ((now - _outAt) * 60 >= OutFrames) Done = true;
    }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; double now = Env.Now, f = (now - _start) * 60, o = _outAt < 0 ? -1 : (now - _outAt) * 60;
        Gfx.Begin(sb);
        if (o >= 20) Curtain(sb, (float)(4 + OpenSpeed * (o - 19)));
        else if (f < CloseAt + 1) Curtain(sb, (float)Math.Max(0, CloseSpeed * (CloseAt - f) + 4));
        else
        {
            if (_bg != null) sb.Draw(_bg, Vector2.Zero, Color.White);
            bool outing = o >= 0, full = !outing && f >= InFrames;
            float light = outing ? 1 - U(o / 9) : U((f - 30) / 20);
            if (_light != null) sb.Draw(_light, Vector2.Zero, Color.White * light);
            // 曲名の帯: 入りは、横に伸びながら出る。出は、横に広がりながら、縦につぶれて消える
            float ba = outing ? 1 - U(o / 10) : U((f - 40) / 10), sx = outing ? 1 + 0.06f * (float)o : 0.125f + 0.0875f * (float)Math.Clamp(f - 40, 0, 10), sy = outing ? 1 - U(o / 10) : 1;
            if (_songBg != null && ba > 0 && sy > 0) sb.Draw(_songBg, new Vector2(960, 400), null, Color.White * ba, 0f, new Vector2(_songBg.Width / 2f, _songBg.Height / 2f), new Vector2(sx, sy), SpriteEffects.None, 0f);
            if (_last) { if (full) sb.Draw(_wash!, Vector2.Zero, Color.White); }      // 曲名の文字と、同じときに、出て、消える (仮)
            else DrawChara(sb, outing ? 0 : Tab(CharaInX, f - 30), outing ? Tab(CharaOutY, o) : Tab(CharaInY, f - 30), outing ? 1 - U((o - 8) / 11) : U((f - 30) / 20));
            if (full && _skip && _skipBar != null) sb.Draw(_skipBar, Vector2.Zero, Color.White);
            if (full) sb.Draw(_text, new Vector2(0, TextTop), Color.White);        // 文字は、出そろった 1.5 秒だけ
        }
        sb.End();
        float coin = 1 - U((now - _start - InFrames / 60.0 - CoinHoldSec) / CoinFadeSec);       // 選曲画面から、幕の上に出したままにして、曲名のあとで消す
        if (coin > 0 && Credits.Coins >= 1) _coin.Draw(ctx, coin);
    }

    // 幕: 左半分は左へ、右半分は右へ、open px だけ開いている
    private void Curtain(SpriteBatch sb, float open)
    {
        if (_curtain == null || open >= 960 + 400) return;
        sb.Draw(_curtain, new Vector2(-open, 0), new Rectangle(0, 0, 960, 1080), Color.White);
        sb.Draw(_curtain, new Vector2(960 + open, 0), new Rectangle(960, 0, 960, 1080), Color.White);
    }

    // どん (左) とかつ (右)。右は、左右対称に動く
    private void DrawChara(SpriteBatch sb, float dx, float dy, float alpha)
    {
        if (_chara == null || alpha <= 0.002f) return;
        sb.Draw(_chara, new Vector2(dx, dy), new Rectangle(0, 0, 960, 1080), Color.White * alpha);
        sb.Draw(_chara, new Vector2(960 - dx, dy), new Rectangle(960, 0, 960, 1080), Color.White * alpha);
    }

    public void Dispose()
    {
        _text.Dispose(); _coin.Dispose();
    }
}
