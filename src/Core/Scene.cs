using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>画面 (タイトル・エントリー・選曲・演奏 …)。1 つの画面 = 1 クラス。</summary>
public interface IScene : IDisposable
{
    void Update(GameContext ctx);
    /// <summary>仮想解像度 (1920x1080) の描画先に描く。SpriteBatch は Begin していない状態で渡される。</summary>
    void Draw(GameContext ctx);

    /// <summary>開発用 (Dev): スクリーンショットの目印になる名前と、その中の経過秒。</summary>
    string? DevName => null;
    double DevTime => 0;
}

/// <summary>画面の上に重ねる部品 (設定など)。開いている間は、下の画面にキーを渡さない。</summary>
public interface IOverlay
{
    bool IsOpen { get; }
    void Update(GameContext ctx);
    void Draw(GameContext ctx);
}

/// <summary>画面の上に重なって、下の画面を入れかえる演出 (曲の読み込みの、虹の幕)。</summary>
public interface ITransition : IDisposable
{
    bool Done { get; }
    /// <summary>画面を全部かくしているか。</summary>
    bool Covers { get; }
    void Update(GameContext ctx);
    void Draw(GameContext ctx);
}

/// <summary>いまの画面を持ち、切り替える。</summary>
public sealed class SceneManager : IDisposable
{
    private IScene? _current;
    private IScene? _next; private bool _keep;
    /// <summary>画面の上に重ねている演出 (なければ null)。終わると、自分で消える。</summary>
    public ITransition? Transition { get; private set; }
    public void StartTransition(ITransition t) { Transition?.Dispose(); Transition = t; }

    public IScene? Current => _current;

    /// <summary>次のフレームの頭で切り替える (Update の途中で画面が入れ替わらないように)。</summary>
    public void Change(IScene scene, bool keep = false) { _next = scene; _keep = keep; }      // keep: いまの画面は捨てない (あとで、もどってくる)

    public void Update(GameContext ctx)
    {
        if (_next != null)
        {
            if (!_keep) _current?.Dispose();
            _keep = false;
            _current = _next;
            _next = null;
        }
        _current?.Update(ctx);
        Transition?.Update(ctx);
        if (Transition is { Done: true }) { Transition.Dispose(); Transition = null; }
    }

    public void Draw(GameContext ctx)
    {
        if (Transition is not { Covers: true }) _current?.Draw(ctx);
        Transition?.Draw(ctx);
    }

    public void Dispose() { Transition?.Dispose(); _current?.Dispose(); _next?.Dispose(); }
}
