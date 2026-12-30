using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

// どんメダルショップ: フォルダを開くと、商品の曲が並ぶ。まだ持っていない曲には錠がかかっていて、決めると、窓が出る
public sealed partial class SongSelectScene
{
    private readonly Dictionary<string, List<SongLibrary.SongInfo>> _goods = new();       // 季節 → 商品。演奏からもどったら、読み直す
    private List<SongLibrary.SongInfo> Goods(string season) => _goods.TryGetValue(season, out var l) ? l : _goods[season] = Rewards.Goods(season);
    private bool Locked(Item it) => it.Kind == Kind.Song && _lan == null && (Rewards.Locked(it.Price, it.File) || _shop is { KeepLock: true } && ReferenceEquals(it, _cur.Items[_cur.Sel]));
    private string SeasonOf(Item it) => it.Season ?? DonMedal.Current.Key;

    private ShopView? _shop; private double _shopLast; private int _hitSide;       // _hitSide: 最後に面を叩いた側
    private void OpenShop(Item it, double now)
    {
        // 買うのは、叩いた人。その人がゲストなら、もう 1 人のカードの人 (仮)
        int side = PlayerSession.Sides[_hitSide] is { Card: true } ? _hitSide : PlayerSession.Sides[1 - _hitSide] is { Card: true } ? 1 - _hitSide : -1; if (side < 0) return;
        string season = SeasonOf(it); Sfx.Play(_dong); _shopLast = now;
        _shop = new ShopView(_shopCtx!, side == 1, Rewards.Count(side, season) >= it.Price, () => Rewards.Buy(side, season, it.File!, it.Price), _dong, _ka);
    }
    private GameContext? _shopCtx;
    private bool UpdateShop(GameContext ctx, double now)
    {
        _shopCtx = ctx; if (_shop == null) return false;
        if (_timerStop < 0) _timerAt += now - _shopLast;       // 窓が出ている間は、タイマーを止めておく (仮)
        _shopLast = now; int move = 0; foreach (var (_, dir, _) in _edges) move = dir;
        if (DevKey('D')) move = -1; if (DevKey('K')) move = 1;
        _edges.Clear(); _hud.Update(); EnsureText(ctx, _cur); UpdateDemo(now);
        if (ctx.Input.Taken) return true;
        bool P(Pad a, Pad b, int s) => PlayerSession.Uses(s) && (ctx.Input.Pressed(a) || ctx.Input.Pressed(b));
        var r = _shop.Update(now, move, P(Pad.DonL, Pad.DonR, 0) || P(Pad.DonL2, Pad.DonR2, 1) || DevKey('F'), ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.Escape));
        if (r == ShopView.Result.Open) return true;
        if (r == ShopView.Result.Bought) { int at = _openIdx; _resume.Clear(); if (!_cur.IsFolders) _resume[at] = _cur.Sel; }       // ふつうのフォルダの並びも、1 曲増えて変わる
        _shop.Dispose(); _shop = null; _skipAt = _edgeAt[0] = _edgeAt[1] = -10; return true;
    }

    // ---- 錠と、「60 どんメダル【冬】でゲット!」の札 ----
    private Texture2D? _lockTex; private bool _lockTried; private readonly Dictionary<string, Texture2D?> _labelTex = new(); private RenderTarget2D? _priceText; private (int, string) _priceOf;
    private static readonly Vector2 LockAt = new(42, 61), PriceAt = new(962, 367), PriceTextAt = new(985, 360);       // 錠: バーの見える部分の左上から / 札と文字の真ん中: 画面
    private Texture2D? ShopTex(string n) { var p = Path.Combine(_dir, "shop", n + ".png"); return Skin.Exists(p) ? Gfx.LoadTexture(_ctxGd, p) : null; }
    private void EnsurePrice(GameContext ctx)
    {
        var it = _cur.Items[_cur.Sel]; if (!Locked(it)) return;
        string season = SeasonOf(it); if (_priceText != null && _priceOf == (it.Price, season)) return;
        _priceText?.Dispose(); _priceOf = (it.Price, season); string name = Array.Find(new[] { ("Winter", "冬"), ("Spring", "春"), ("Summer", "夏"), ("Fall", "秋") }, x => x.Item1 == season).Item2;
        _priceText = ResultPlayer.Text(ctx, FontRole.Main, $"{it.Price} どんメダル【{name}】でゲット!", 33, 4, EdgeOf("shop_" + season));
        if (!_labelTex.ContainsKey(season)) _labelTex[season] = ShopTex("label_" + season);
    }
    private void DrawLock(SpriteBatch sb, Item it, Vector2 cc, float visH, float sx)
    {
        if (!Locked(it)) return;
        if (!_lockTried) { _lockTried = true; _lockTex = ShopTex("lock"); }
        if (_lockTex is { } t) sb.Draw(t, new Vector2(cc.X + (LockAt.X - VisW / 2) * sx, cc.Y - visH / 2 + LockAt.Y), null, Color.White, 0, new Vector2(t.Width / 2f, t.Height / 2f), new Vector2(sx, 1), SpriteEffects.None, 0);
    }
    private void DrawPrice(SpriteBatch sb, Item it, float alpha)
    {
        if (alpha <= 0.002f || !Locked(it) || _priceText is not { } t || _priceOf != (it.Price, SeasonOf(it))) return;
        if (_labelTex.GetValueOrDefault(SeasonOf(it)) is { } l) sb.Draw(l, PriceAt, null, Color.White * alpha, 0, new Vector2(l.Width / 2f, l.Height / 2f), 1, SpriteEffects.None, 0);
        sb.Draw(t, PriceTextAt, null, Color.White * alpha, 0, new Vector2(t.Width / 2f, t.Height / 2f), Math.Min(1, 530f / t.Width), SpriteEffects.None, 0);
    }
    private void DisposeShop() { _shop?.Dispose(); _lockTex?.Dispose(); _priceText?.Dispose(); foreach (var t in _labelTex.Values) t?.Dispose(); }
}
