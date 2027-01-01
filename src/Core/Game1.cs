using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko
{
    /// <summary>
    /// 土台だけ。窓・時計・入力・画面の切り替えを回すだけで、ゲームの中身は持たない。
    /// 画面は src/Scenes/、重ねる部品は src/Ui/、開発用の確認は src/Dev/ へ。
    /// </summary>
    public class Game1 : Game
    {
        private readonly GraphicsDeviceManager _graphics;
        private GameContext _ctx = null!;
        private Presenter _presenter = null!;
        private NetStatusIcon? _net;
        private const double EscHoldSec = 1.0;   // Esc をこの秒数、押しつづけると終了
        private double _escHeld;
        private readonly SettingsMenu _settings = new();
        private readonly RecordMenu _record = new();
        private readonly UpdateMenu _update = new();
        private DevHarness _dev = null!;

        public Game1()
        {
            _graphics = new GraphicsDeviceManager(this)
            {
                PreferredBackBufferWidth = 1280,
                PreferredBackBufferHeight = 720,
                SynchronizeWithVerticalRetrace = System.Environment.GetEnvironmentVariable("MT_NOVSYNC") != "1",      // 開発用: 描画にかかる時間を測るとき、切る
                GraphicsProfile = Microsoft.Xna.Framework.Graphics.GraphicsProfile.HiDef,   // 操作ガイドの画像は 4096px より大きい (最大 8192px)
            };
            Display.Init(this, _graphics);
            Content.RootDirectory = "Content";   // mgcb は使わない (Content.Load は呼ばない)
            IsFixedTimeStep = false;      // 動きは、全部 Env.Now (時計) で決まる。固定にすると、1 度おくれたあと、垂直同期とかみ合って、30fps のままになる
            IsMouseVisible = true;
            Window.AllowUserResizing = true;
            Window.Title = "MonoTaiko";
        }

        protected override void Initialize()
        {
            Settings.Load(); PeakLog.Start(); LanMatch.CleanTemp();
            Skin.Load();
            Updater.Start();
            _dev = new DevHarness();
            if (_dev.OpenMenuAtStart) _settings.Toggle();
            base.Initialize();
            Display.Apply();
        }

        private CharaAnim? _charaTest; private System.Diagnostics.Stopwatch? _charaSw;

        protected override void LoadContent()
        {
            Gfx.Init(GraphicsDevice);
            Credits.Preload();
            SongLibrary.Refresh();        // 曲は、選曲画面に行く前に、うしろで読んでおく
            _presenter = new Presenter(GraphicsDevice);
            _ctx = new GameContext(GraphicsDevice, new SpriteBatch(GraphicsDevice), new FontProvider(), Exit) { Record = _record };
            Window.TextInput += (_, e) => _ctx.Input.AddChar(e.Character); Ime.Decided = _ctx.Input.AddChar;
            _net = new NetStatusIcon(GraphicsDevice);
            _settings.SkinChanged = () => { _net?.Dispose(); _net = new NetStatusIcon(GraphicsDevice); _ctx.Scenes.Change(new TitleScreen(_ctx)); };
            var ct = System.Environment.GetEnvironmentVariable("MT_CHARATEST");   // 開発用: 連番の読み込みを測る
            if (ct != null) { _charaSw = System.Diagnostics.Stopwatch.StartNew(); _charaTest = new CharaAnim(GraphicsDevice, System.IO.Path.Combine(Env.Default, "graphics", "99.global", "chara", "default", "00.kumamon", ct)); }
            if (EnsoDev.Start(_ctx) is { } dev) _ctx.Scenes.Change(dev);            // 開発用: 演奏画面から始める
            else if (System.Environment.GetEnvironmentVariable("MT_SKIPLOGO") == "1") _ctx.Scenes.Change(new TitleScreen(_ctx));   // 開発用: ロゴを飛ばす
            else _ctx.Scenes.Change(new LogoScene(_ctx));
        }

        protected override void Update(GameTime gameTime)
        {
            if (_charaTest != null) { _charaTest.Pump(); if (_charaTest.Loaded) { System.Console.WriteLine($"[Chara] {_charaTest.Count} コマ  {_charaSw!.ElapsedMilliseconds}ms  {_charaTest.Bytes / 1048576.0:0.0}MB (元 {_charaTest.Count * 720 * 640 * 4 / 1048576.0:0.0}MB)"); _charaTest.Dispose(); _charaTest = null; } }
            _ctx.Input.Poll(); _ctx.Input.PollMouse(IsActive, GraphicsDevice.PresentationParameters.BackBufferWidth, GraphicsDevice.PresentationParameters.BackBufferHeight);
            if (_ctx.Input.AltEnter) { Display.Toggle(); Settings.Save(); }
            Display.Tick();
            if (_ctx.Input.Pressed(Keys.F12) || _dev.PressF12()) Screenshot.Request();
            if (_dev.ShouldExit) Exit();

            _ctx.Input.Taken = _settings.IsOpen || _record.IsOpen || _update.IsOpen;
            if (_settings.IsOpen) _settings.Update(_ctx);
            else if (_record.IsOpen) _record.Update(_ctx);
            else if (_update.IsOpen) _update.Update(_ctx);
            else if (_ctx.Input.Pressed(Keys.F2)) _settings.Toggle();
            else if (_ctx.Input.Pressed(Keys.F9) && _ctx.Scenes.Current is TitleScreen { Idle: true }) _update.Toggle();
            else if (_ctx.Input.Pressed(Keys.F11)) _record.Key();
            KeyWatcher.Blocked = _settings.IsOpen || _record.IsOpen || _update.IsOpen;
            _record.Tick(_ctx);
            InactiveSleepTime = _record.Recording || FrameLog ? System.TimeSpan.Zero : System.TimeSpan.FromMilliseconds(20);       // 窓が後ろにあると、1 コマごとに 20ms 休む (MonoGame の標準)。録画中は、動画がカクつくので休まない
            if (!_settings.IsOpen && !_record.IsOpen && !_update.IsOpen && _ctx.Input.IsDown(Keys.Escape))   // Esc は、長押しで終了
            {
                _escHeld += gameTime.ElapsedGameTime.TotalSeconds;
                if (_escHeld >= EscHoldSec) Exit();
            }
            else _escHeld = 0;

            LanMatch.Current?.Pump(); _ctx.Scenes.Update(_ctx); Ime.Tick();
            base.Update(gameTime);
        }

        internal static readonly bool FrameLog = System.Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";   // 開発用: カクッとしたコマを書き出す
        private double _lastDraw = -1, _fpsAt; private long _drawN;
        protected override void Draw(GameTime gameTime)
        {
            if (FrameLog && Env.Now - _fpsAt >= 1) { System.Console.WriteLine($"[fps] {Env.Now:0.0}s {_drawN / (Env.Now - _fpsAt):0} {_ctx.Scenes.Current?.DevName}"); _fpsAt = Env.Now; _drawN = 0; }
            _drawN++;
            if (FrameLog) { double t0 = Env.Now; if (_lastDraw > 0 && t0 - _lastDraw > 0.025) System.Console.WriteLine($"[Frame] {t0:0.00}s  間隔 {(t0 - _lastDraw) * 1000:0}ms  {_ctx.Scenes.Current?.DevName}"); _lastDraw = t0; }
            _presenter.BeginScene();
            _ctx.Scenes.Draw(_ctx);
            _net?.Draw(_ctx);     // 通信アイコンは、どの画面のフェードよりも前面
            _record.Capture(_presenter.Target);       // 設定の画面は、録画に入れない
            if (_settings.IsOpen) _settings.Draw(_ctx);
            if (_ctx.Scenes.Current is TitleScreen { Idle: true } && !_update.IsOpen && !_settings.IsOpen) UpdateMenu.DrawNotice(_ctx);
            if (_record.IsOpen) _record.Draw(_ctx);
            if (_update.IsOpen) _update.Draw(_ctx);
            Screenshot.SaveIfRequested(_presenter.Target);
            _presenter.Present(_ctx.Sb, m => _record.DrawSign(_ctx, m));
            _dev.WindowShot(GraphicsDevice);
            _dev.AfterDraw(_ctx.Scenes.Current, _presenter);
            if (FrameLog) { double dt = (Env.Now - _lastDraw) * 1000; if (dt > 12) System.Console.WriteLine($"[Draw] {Env.Now:0.00}s  描画 {dt:0}ms  {_ctx.Scenes.Current?.DevName}"); }
            base.Draw(gameTime);
        }

        protected override void UnloadContent()
        {
            _record.Dispose();        // 録画中なら、書き終えてから終わる
            _ctx.Scenes.Dispose();
            Credits.Shutdown();
            _net?.Dispose();
            _presenter.Dispose();
            base.UnloadContent();
        }
    }
}
