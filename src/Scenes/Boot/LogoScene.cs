using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 起動のロゴ画面 (タイトルの前)。
/// 黒フェードで出てきて、白い背景にロゴを置く。下の文字は「{n}コイン」だけ。
/// 2 秒ほどで、ロゴだけが 0.5 秒のフェードで消える。ロゴが消えた直後に、黒フェードで画面が真っ黒になる。
/// 真っ黒になったら、下の文字がいつもの文字になり、右上の札・IC・QR がフェードで出て、すぐにタイトル (25 周年アニメーション) へ入る。
/// 途中でコインかカードが入ったら、すぐに Entry へ向かう。
/// </summary>
public sealed class LogoScene : IScene
{
    // 時間 (最初の Update からの秒)
    private const double InFadeSec = 0.25;                       // 黒から出てくる
    private const double LogoHoldSec = 2.0;                      // ロゴを見せている時間 (黒フェードが晴れてから)
    private const double LogoFadeSec = 0.5;                      // ロゴだけが消える
    private const double OutFadeSec = 0.25;                      // 黒フェードで、画面が真っ黒になる
    private const double HudFadeSec = 0.25;                      // 右上の札・IC・QR が、黒の上に出てくる

    private const double LogoOutAt = InFadeSec + LogoHoldSec;                 // ロゴが消えはじめる
    private const double BlackAt = LogoOutAt + LogoFadeSec;                   // 黒フェードの始まり (ロゴが消えきった直後)
    private const double BlackDoneAt = BlackAt + OutFadeSec;                  // 真っ黒になった

    private readonly GameContext _ctx;
    private readonly Texture2D _logo;
    private readonly CoinPrompt _coinOnly, _coinNormal;
    private readonly ReaderStatus _reader;
    private TitleScreen? _title;
    private double _t0 = -1, _hudStart = -1;
    private bool _handedOff;

    public string? DevName => "logo";
    public double DevTime => _t0 < 0 ? 0 : Env.Now - _t0;

    public LogoScene(GameContext ctx)
    {
        _ctx = ctx;
        _logo = Gfx.LoadTexture(ctx.Gd, Path.Combine(Env.Default, "graphics", "00.title", "logo", "logo.png"));
        _coinOnly = new CoinPrompt(ctx, creditOnly: true);
        _coinOnly.PrepareCreditOnly(Credits.Coins);
        _coinNormal = new CoinPrompt(ctx);
        _reader = new ReaderStatus(ctx.Gd);
    }

    public void Update(GameContext ctx)
    {
        if (_t0 < 0) { _t0 = Env.Now; return; }      // 最初のフレームから、時間を数える (読み込みの時間は数えない)
        if (_handedOff) return;
        // ロゴのあいだも、タイトルと同じく、コインかカードで、すぐ Entry へ
        bool coin = ctx.Input.Pressed(Microsoft.Xna.Framework.Input.Keys.Insert), card = !coin && CardLoad.KeyNumber(ctx) > 0;
        if (coin || card) { GoToEntry(ctx, coin); return; }
        _coinNormal.Update(Credits.Coins);

        if (_title == null && Env.Now - _t0 >= BlackDoneAt)
        {
            // 真っ黒になった。次のタイトル (25 周年アニメーション) を、先に読んでおく。読み込みで止まっても、黒い画面のうちに済む
            _title = new TitleScreen(ctx);
            _title.Prepare();
            _hudStart = Env.Now;                     // 札などが出る時間は、読み込みが終わってから数える
        }
        if (_title != null && !_handedOff && Env.Now - _hudStart >= HudFadeSec)
        {
            _handedOff = true;
            ctx.Scenes.Change(_title);               // パッと、タイトルへ
        }
    }

    // タイトルの「コインが入ったあと」の流れ (即座に真っ暗 → S/N が消える → Entry) に、そのまま渡す
    private void GoToEntry(GameContext ctx, bool coin)
    {
        _title ??= new TitleScreen(ctx);
        if (coin) Credits.Insert(); else EntryScene.CardLoginPending = CardLoad.KeyNumber(ctx);
        _title.LeaveToEntry();
        _handedOff = true;
        ctx.Scenes.Change(_title);
    }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb;
        double t = _t0 < 0 ? 0 : Env.Now - _t0;
        bool black = _title != null;                 // 真っ黒になったあと

        // 白い背景とロゴ
        float logoAlpha = (float)Math.Clamp(1 - (t - LogoOutAt) / LogoFadeSec, 0, 1);
        Gfx.Begin(sb);
        sb.Draw(Gfx.Pixel, new Rectangle(0, 0, Gfx.W, Gfx.H), Color.White);
        sb.Draw(_logo, Vector2.Zero, Color.White * logoAlpha);
        sb.End();
        if (!black) _reader.Draw(ctx);                // 右上の札・IC・QR は、ロゴのときから出す (黒フェードより背面。一緒に暗くなる)

        // 黒フェード: 最初は晴れていき、ロゴが消えたあとは、黒くなる
        double fade = t < InFadeSec ? 1 - t / InFadeSec
                    : t < BlackAt ? 0
                    : Math.Clamp((t - BlackAt) / OutFadeSec, 0, 1);
        if (black) fade = 1;
        Gfx.Begin(sb);
        Gfx.FillBlack(sb, (float)fade);
        sb.End();

        // 右上の札・IC・QR: 真っ黒になったあと、フェードで出てくる (黒フェードより背面だが、黒の上にだけ出す)
        if (black) _reader.Draw(ctx, alpha: (float)Math.Clamp((Env.Now - _hudStart) / HudFadeSec, 0, 1));   // 真っ黒になったあとは、0.25 秒のフェードで出てくる

        // 下の文字: 真っ黒になるまでは「{n}コイン」だけ、そのあとは、いつもの文字
        if (black) _coinNormal.Draw(ctx); else _coinOnly.Draw(ctx);
        SerialDisplay.Draw(ctx);
    }

    public void Dispose()
    {
        _logo.Dispose(); _coinOnly.Dispose(); _coinNormal.Dispose(); _reader.Dispose();
        if (!_handedOff) _title?.Dispose();          // タイトルに渡さなかったときだけ、ここで片づける
    }
}
