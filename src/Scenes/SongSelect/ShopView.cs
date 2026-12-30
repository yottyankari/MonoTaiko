using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>
/// どんメダルショップの窓: 「ゲットしますか?」→「通信中」→「ゲットだドン!」。場所と時間は、動画を測ったもの。
/// 画像は 02.songselect/shop (窓・錠・枚数の札・キャラ)。顔の回りかたと、キャラの跳ねかたは、カードの読み込みと同じ。
/// </summary>
public sealed class ShopView : IDisposable
{
    public enum Result { Open, Close, Bought }
    private enum Step { Ask, Connect, Got, Message }
    private const double InSec = 0.1, OutSec = 0.1, ConnectSec = 2.0, ClearAt = 2.05, ClearSec = 0.15, GotSec = 2.5, CharaAt = 0.1, FlashSec = 0.3, MessageMin = 0.3, MessageSec = 3 /* 仮 */;
    private const float ThinY = 0.16f, Dim = 0.5f;
    private const string Get = "ゲットしますか?";

    private readonly GameContext _ctx; private readonly bool _right; private readonly Func<bool> _buy; private readonly bool _enough;
    private readonly Texture2D? _ask, _connect, _got, _yes, _no, _glow, _chara, _fail, _failChara; private readonly Texture2D?[] _faces = new Texture2D?[8];
    private readonly float[]? _don, _ka, _loadSnd, _getSnd; private object? _playing;
    private Step _step; private double _at = Env.Now, _decideAt = -1, _closeAt = -1; private int _sel = 1; private string _message = ""; private bool _bought;       // はじめは「いいえ」

    /// <param name="right">右側 (2P) の人が買うか。窓が右に出る (仮)。</param>
    /// <param name="enough">メダルが足りているか。</param>
    /// <param name="buy">メダルを払って、もらう。できなければ false。</param>
    public ShopView(GameContext ctx, bool right, bool enough, Func<bool> buy, float[]? don, float[]? ka)
    {
        _ctx = ctx; _right = right; _buy = buy; _don = don; _ka = ka; _enough = enough;
        string shop = Path.Combine(Env.Default, "graphics", "02.songselect", "shop"), card = Path.Combine(Env.Default, "graphics", "01.entry", "card", "card_load"), snd = Path.Combine(Env.Default, "sounds", "entry");
        Texture2D? T(string dir, string n) { var p = Path.Combine(dir, n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(ctx.Gd, p) : null; }
        _ask = (right ? T(shop, "window_ask_2p") : null) ?? T(shop, "window_ask"); _connect = T(shop, "window_connect"); _got = T(shop, "window_get"); _yes = T(shop, "button_on"); _no = T(shop, "button_off"); _glow = T(shop, "button_glow");
        for (int i = 0; i < 8; i++) _faces[i] = T(Path.Combine(card, "loading"), $"face_{i}"); _chara = T(shop, "chara_get"); _fail = T(shop, "window_fail") ?? T(shop, "window_connect"); _failChara = T(shop, "chara_fail");
        float[]? S(string f) { var p = Path.GetFullPath(Path.Combine(snd, f)); return Skin.Exists(p) ? Sfx.Load(p) : null; }
        _loadSnd = S("Loading.ogg"); _getSnd = S("../songselect/shop_get.wav") ?? S("Success.ogg");
    }

    /// <summary>買ったけれど、まだ錠を見せておく間か (背景が明るくなるときに、はずれて見える)。</summary>
    public bool KeepLock => _bought && _step == Step.Got && Env.Now - _at < ClearAt;
    private void Go(Step s, double now) { _step = s; _at = now; }
    private void Say(string s, double now) { _message = s; Go(Step.Message, now); }

    /// <param name="move">縁 (-1 左 / +1 右 / 0 なし)。decide = 面、cancel = Esc。</param>
    public Result Update(double now, int move, bool decide, bool cancel)
    {
        double t = now - _at;
        if (_closeAt >= 0) return now - _closeAt < OutSec ? Result.Open : _bought ? Result.Bought : Result.Close;
        switch (_step)
        {
            case Step.Ask when _decideAt >= 0:
                if (now - _decideAt < FlashSec) break;
                if (_sel == 1) _closeAt = now; else if (!_enough) Say("どんメダルが\nたりないドン!", now);
                else { Go(Step.Connect, now); _playing = Sfx.PlayStoppable(_loadSnd); }
                break;
            case Step.Ask when t >= InSec:
                if (cancel) { Sfx.Play(_ka); _closeAt = now; }
                else if (decide) { Sfx.Play(_sel == 0 ? _don : _ka); _decideAt = now; }
                else if (move != 0) { int s = move < 0 ? 0 : 1; if (s != _sel) { _sel = s; Sfx.Play(_ka); } }
                break;
            case Step.Connect when t >= ConnectSec:
                Sfx.Stop(_playing); _playing = null; _bought = _buy();
                if (_bought) { Go(Step.Got, now); Sfx.Play(_getSnd); } else Say("保存できませんでした", now);
                break;
            case Step.Got when t >= GotSec: _closeAt = now; break;
            case Step.Message when t >= MessageSec || t >= MessageMin && (decide || cancel): if (decide || cancel) Sfx.Play(_ka); _closeAt = now; break;
        }
        return Result.Open;
    }

    // ---- 描画。場所は、左側の窓の、画面の座標 ----
    private const float Cx = 308.5f;
    private float X(float x) => _right ? x + (Gfx.W - 2 * Cx) : x;
    private float _k = 1;       // 窓全体の大きさ (消えるときに、少しちぢむ)
    /// <summary>左上を (x, y) に置く絵。</summary>
    private void Put(Texture2D? t, Vector2 at, Vector2 scale, float alpha) { if (t != null && alpha > 0) _ctx.Sb.Draw(t, new Vector2(X(Cx), 541) + (at - new Vector2(Cx, 541)) * _k, null, Color.White * alpha, 0, Vector2.Zero, scale * _k, SpriteEffects.None, 0); }
    private void Center(Texture2D? t, float x, float y, float alpha, float sy = 1) { if (t != null && alpha > 0) _ctx.Sb.Draw(t, new Vector2(X(x), y), null, Color.White * alpha, 0, new Vector2(t.Width / 2f, t.Height / 2f), new Vector2(_k, sy * _k), SpriteEffects.None, 0); }
    private void Label(FontRole role, string s, float size, float x, float y, float alpha, float edge)
    {
        var f = _ctx.Fonts.Get(role, size); var m = TextDraw.MeasureSpaced(f, s, role); var at = new Vector2(MathF.Round(X(x) - m.X / 2), MathF.Round(y - m.Y / 2));
        if (edge > 0) TextDraw.OutlinedSpaced(_ctx.Sb, f, role, s, at, Color.White * alpha, Color.Black * alpha, edge); else TextDraw.Spaced(_ctx.Sb, f, role, s, at, Color.Black * alpha);
    }

    public void Draw()
    {
        double now = Env.Now, t = now - _at; var sb = _ctx.Sb; float left = _closeAt < 0 ? 1 : 1 - (float)Math.Clamp((now - _closeAt) / OutSec, 0, 1);
        float u = (float)Math.Clamp(t / InSec, 0, 1), sy = MathHelper.Lerp(ThinY, 1, 1 - (1 - u) * (1 - u) * (1 - u)), a = u * left, ta = (float)Math.Clamp((t - 0.06) / 0.1, 0, 1) * left;
        Gfx.Begin(sb);
        _k = _step == Step.Got ? 0.8f + 0.2f * left : 1;
        Gfx.FillBlack(sb, Dim * left * (_step == Step.Ask ? u : _step == Step.Got ? 1 - (float)Math.Clamp((t - ClearAt) / ClearSec, 0, 1) : 1));
        switch (_step)
        {
            case Step.Ask:
                Center(_ask, Cx, 540, a, sy); Label(FontRole.Main, Get, 46, Cx, 450, ta, 6);
                for (int i = 0; i < 2; i++)
                {
                    float x = i == 0 ? 185 : 431, flash = _decideAt >= 0 && i == _sel && (now - _decideAt) % 0.15 < 0.09 ? 0.55f : 1;
                    if (i == _sel) Center(_glow, x, 535, ta * (0.75f + 0.25f * (float)Math.Cos((now - _at) * 2 * Math.PI / 1.2)));
                    Center(i == _sel ? _yes : _no, x, 535, ta * flash); Label(FontRole.Sub, i == 0 ? "はい" : "いいえ", 28, x, 535, ta * flash, 0);
                }
                if (ta >= 1) DiffSelect.DrawGuide(_ctx, new Vector2(X(Cx) - 184.5f, 597), t, flat: true);
                break;
            case Step.Connect:
                Center(_connect, Cx, 541, a, sy); Label(FontRole.Main, "通信中", 40, Cx, 494, ta, 6);
                for (int i = 0; i < 3; i++) if (_faces[CardLoad.FaceFrame(t - InSec, i, 3)] is { } f) sb.Draw(f, new Vector2(X(Cx) + (i - 1) * 91, 570), null, Color.White * ta, 0, new Vector2(f.Width / 2f, f.Height / 2f), 0.76f, SpriteEffects.None, 0);
                break;
            case Step.Got:             {
                // 通信中の窓と、そのまま入れかわる。キャラの大きさは、カードの読み込みの 0.76 倍
                Center(_got, Cx, 541, left); Label(FontRole.Main, "ゲットだドン!", 40, Cx + 6, 541, left, 6);
                var (move, scale, ca) = CardLoad.CharaPose(t - CharaAt); Put(_chara, new Vector2(-17, 551) + move * 0.76f, scale, ca * left); break;
            }
            case Step.Message: { var l = _message.Split('\n'); Center(_fail, Cx, 541, left); for (int i = 0; i < l.Length; i++) Label(FontRole.Main, l[i], 38, Cx, 523 + (i - (l.Length - 1) / 2f) * 56, left, 6); Put(_failChara, new Vector2(-8, 578), Vector2.One, left); break; }       // 場所は、仮
        }
        sb.End();
    }

    public void Dispose() { Sfx.Stop(_playing); foreach (var x in new[] { _ask, _connect, _got, _yes, _no, _glow, _chara, _fail, _failChara }) x?.Dispose(); foreach (var x in _faces) x?.Dispose(); }
}
