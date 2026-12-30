using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>設定画面 (F2)。項目は _items に足すだけで増やせる (切りかえ / 文字の入力)。</summary>
public sealed class SettingsMenu : IOverlay
{
    private sealed class Item
    {
        public string Label = "";
        public Func<string> Value = () => "";
        public Action? Toggle;                       // 切りかえの項目
        public Action<int>? Step;                    // 左右で、前後にえらぶ項目 (-1 / +1)
        public Func<string>? GetText;                // 文字の項目 (Enter で入力 → Enter で決定 / Esc でやめる)
        public Action<string>? SetText;
        public int MaxLength = 24;
        public Action<SettingsMenu>? Open;           // 別のページを開く項目
        public bool Hold;                            // 左右を押したままで、続けて動かす
    }

    private static Item CharaItem(int side) => new()
    {
        Label = $"{side + 1}P のキャラ",
        Value = () => PlayerSession.Sides[side] is { } s ? CharaFolder.NameOf(s.Chara) : "(選曲画面でえらべます)",
        Step = d => { if (PlayerSession.Sides[side] is { } s) PlayerSession.Sides[side] = s with { Chara = CharaFolder.Next(s.Chara, d) }; },
    };
    // 音量。左右を押したままだと、続けて動く。効果音にかかわるものは、変えるたびに「ドン」を鳴らす
    private static Item VolumeItem(string label, Func<int> get, Action<int> set, bool don) => new()
    {
        Label = label, Hold = true, Value = () => $"◀  {get()}%  ▶",
        Step = d => { int v = Math.Clamp(get() + d * VolumeStep, 0, 100); if (v == get()) return; set(v); Mix.Apply(); if (don) Sfx.Play(_don ??= Sfx.Load(System.IO.Path.Combine(Env.Default, "sounds", "Taiko", "0", "dong.ogg"))); },
    };
    private const int RowPitch = 64;          // 行の間 (px)
    private const int VolumeStep = 5; private const double HoldSec = 0.4, HoldStepSec = 0.06;
    private static float[]? _don; private double _holdAt; private KeyPage? _keys;
    private readonly int?[] _charaWas = new int?[2];      // 開いたときのキャラの番号

    private readonly List<Item> _items = new()
    {
        CharaItem(0),
        CharaItem(1),
        new Item
        {
            Label = "画面",
            Value = () => Settings.Current.FullScreen ? "全画面" : "窓",
            Toggle = Display.Toggle,
        },
        new Item { Label = "太鼓のキー", Value = () => "Enter で開く", Open = m => m._keys = new KeyPage() },
        VolumeItem("全体の音量", () => Settings.Current.VolumeMaster, v => Settings.Current.VolumeMaster = v, true),
        VolumeItem("曲の音量", () => Settings.Current.VolumeSong, v => Settings.Current.VolumeSong = v, false),
        VolumeItem("BGM の音量", () => Settings.Current.VolumeBgm, v => Settings.Current.VolumeBgm = v, false),
        VolumeItem("効果音の音量", () => Settings.Current.VolumeSe, v => Settings.Current.VolumeSe = v, true),
        new Item
        {
            Label = "25周年アニメーション",
            Value = () => Settings.Current.Anniversary25Animation ? "オン" : "オフ",
            Toggle = () => Settings.Current.Anniversary25Animation = !Settings.Current.Anniversary25Animation,
        },
        new Item
        {
            Label = "製造番号 (S/N)",
            GetText = () => Settings.Current.SerialNumber, SetText = s => Settings.Current.SerialNumber = s,
        },
        new Item
        {
            Label = "バージョン (G/V)",
            GetText = () => Settings.Current.GameVersion, SetText = s => Settings.Current.GameVersion = s,
        },
    };
    private int _index;
    private bool _onTitle; private string _skin = Skin.Current;        // えらんでいるスキン (閉じたときに変わる)
    /// <summary>スキンを変えたあとに呼ぶ (画面を作りなおす)。</summary>
    public Action? SkinChanged;

    public SettingsMenu() => _items.Insert(2, new Item
    {
        Label = "スキン",
        Value = () => _onTitle ? _skin : Skin.Current + " (タイトル画面で変えられます)",
        Step = d => { if (_onTitle) _skin = Skin.Next(_skin, d); },
    });
    private StringBuilder? _edit;   // 文字を入力している間だけ入っている

    public bool IsOpen { get; private set; }

    public void Toggle()
    {
        IsOpen = !IsOpen;
        _index = 0;
        _edit = null; _keys = null; _skin = Skin.Current;
        for (int i = 0; i < 2; i++)
        {
            var s = PlayerSession.Sides[i];
            if (IsOpen) _charaWas[i] = s?.Chara;
            else if (s is { Card: true } && _charaWas[i] is { } was && was != s.Chara) CharaFolder.SaveToCard(s.CardNo, s.Chara);      // ゲストは、おぼえない
        }
        if (!IsOpen) Settings.Save();
    }

    public void Update(GameContext ctx)
    {
        var k = ctx.Input; _onTitle = ctx.Scenes.Current is TitleScreen;
        if (_edit != null) { UpdateEdit(ctx); return; }
        if (_keys != null) { if (!_keys.Update(k)) _keys = null; return; }

        if (k.Pressed(Keys.F2) || k.Pressed(Keys.Escape))
        {
            string want = _skin; bool change = _onTitle && want != Skin.Current; Toggle();
            if (change) { Skin.Change(ctx, want); SkinChanged?.Invoke(); }
            return;
        }
        if (k.Pressed(Keys.Up)) _index = (_index + _items.Count - 1) % _items.Count;
        if (k.Pressed(Keys.Down)) _index = (_index + 1) % _items.Count;
        var item = _items[_index];
        if (item.Open != null) { if (k.Pressed(Keys.Enter)) item.Open(this); return; }
        if (item.Hold)
        {
            int d = k.IsDown(Keys.Left) || k.Pressed(Keys.Left) ? -1 : k.IsDown(Keys.Right) || k.Pressed(Keys.Right) ? 1 : 0;
            if (k.Pressed(Keys.Left) || k.Pressed(Keys.Right)) { item.Step!(d); _holdAt = Env.Now + HoldSec; }
            else if (d != 0 && Env.Now >= _holdAt) { item.Step!(d); _holdAt = Env.Now + HoldStepSec; }
            return;
        }
        if (item.Toggle != null && (k.Pressed(Keys.Enter) || k.Pressed(Keys.Space) || k.Pressed(Keys.Left) || k.Pressed(Keys.Right))) item.Toggle();
        else if (item.Step != null && k.Pressed(Keys.Left)) item.Step(-1);
        else if (item.Step != null && (k.Pressed(Keys.Right) || k.Pressed(Keys.Enter) || k.Pressed(Keys.Space))) item.Step(1);
        else if (item.GetText != null && k.Pressed(Keys.Enter)) _edit = new StringBuilder(item.GetText());
    }

    private void UpdateEdit(GameContext ctx)
    {
        var item = _items[_index];
        if (ctx.Input.Pressed(Keys.Escape)) { _edit = null; return; }   // やめる
        foreach (char c in ctx.Input.Typed)
        {
            if (c == '\b') { if (_edit!.Length > 0) _edit.Length--; }
            else if (c == InputState.Copy) Clip.Set(_edit!.ToString());
            else if (c == '\r' || c == '\n')
            {
                if (_edit!.ToString().Trim().Length > 0) item.SetText!(_edit.ToString().Trim());
                _edit = null; Settings.Save(); return;
            }
            else if (c == 27) { _edit = null; return; }   // Esc: やめる
            else if (c >= ' ' && c != 127 && _edit!.Length < item.MaxLength) _edit.Append(c);
        }
    }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb;
        Gfx.Begin(sb);
        sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.Black * 0.6f);
        sb.End();

        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);   // FontStashSharp の文字は乗算済みアルファ
        if (_keys != null) { _keys.Draw(ctx, sb); sb.End(); return; }
        ctx.Fonts.Get(FontRole.Sub, 64).DrawText(sb, "設定", new Vector2(360, 110), Color.White);
        var font = ctx.Fonts.Get(FontRole.Sub, 44);
        for (int i = 0; i < _items.Count; i++)
        {
            var it = _items[i];
            var col = i == _index ? new Color(255, 214, 64) : Color.White;
            float y = 210 + i * RowPitch;
            font.DrawText(sb, (i == _index ? "▶ " : "   ") + it.Label, new Vector2(360, y), col);
            string value = i == _index && _edit != null ? _edit + "_" : it.GetText != null ? it.GetText() : it.Value();
            font.DrawText(sb, value, new Vector2(1000, y), col);
        }
        string hint = _edit != null ? "文字を入力    Enter 決定    Esc やめる"
            : "↑↓ 選ぶ    Enter / ← → 切りかえ・入力    F2 / Esc 閉じる";
        ctx.Fonts.Get(FontRole.Sub, 32).DrawText(sb, hint, new Vector2(360, 226 + _items.Count * RowPitch), new Color(200, 200, 200));
        sb.End();
    }
}
