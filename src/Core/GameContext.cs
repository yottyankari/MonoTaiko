using System;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>画面や部品が使う共通の道具。Game1 が 1 つ作って、Update / Draw のたびに渡す。</summary>
public sealed class GameContext
{
    public GraphicsDevice Gd { get; }
    public SpriteBatch Sb { get; }
    public FontProvider Fonts { get; internal set; }       // スキンを変えると、作りなおす
    public InputState Input { get; } = new();
    public SceneManager Scenes { get; } = new();
    public Action Exit { get; }
    public RecordMenu? Record { get; internal set; }

    public GameContext(GraphicsDevice gd, SpriteBatch sb, FontProvider fonts, Action exit)
    {
        Gd = gd; Sb = sb; Fonts = fonts; Exit = exit;
    }
}
