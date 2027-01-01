using System;
using System.IO;
using System.Linq;

namespace MonoTaiko;

/// <summary>
/// 開発用 (環境変数)。
///   MT_ENSO="曲のファイル名の一部|3"     演奏画面から始める (|3|4 で 2 人。ファイルの場所そのものでもいい)。MT_DEVCARD=番号 で、左の人のカード。MT_ENSOSKIP=秒 で、曲の途中から
///   MT_DAN="初段"                         段位道場の演奏から始める。songs の中の、その名前のフォルダの dan.json (MT_DANDIR=フォルダ で、ほかの場所から)
///   MT_NAMES="どんちゃん,ゲスト"          MT_ENSO のときの、左と右の名前 (頭に * = ゲスト)
///   MT_SONGNO=3                          MT_ENSO のときの、何曲目か (3 曲のうち)
///   MT_BG="0,2,1,0,0"                    背景の番号 (上, 下, 踊り子, 下のクリア, 下の帯, モブ, 連打で飛ぶもの)。-1 はくじ
///   MT_SCORE=点 / MT_GAUGE=点             点数・魂ゲージの、始まりの値
///   MT_BEST=点                            自己ベストを、この点数だったことにする (記録はしない)
///   MT_BESTAT="3,9,16"                   ベスト更新の表示を、このコマで止める (0.8 秒ごとに次へ)
///   MT_RESULT="3|1008600|1003800|10000|985|0|0|39|985"   リザルトから始める: コース|点数|ベスト|ゲージ|良|可|不可|連打|最大コンボ。/ の後に 2P の分 (頭が / なら、2P だけ)
///   MT_DANRESULT="初段|9800|500,10,3,40,300,900000;…"   段位リザルトから始める: 段位|魂ゲージ (10000 で満タン)|曲ごとに 良,可,不可,連打,最大コンボ,点数 (曲が足りなければ、とちゅうで落ちた)
///   MT_RESULTAT="60,145"                 リザルトを、このコマで止める (0.5 秒ごとに次へ)
///   MT_REWARD="0:称号|2:称号|M:15,20,1"   リザルトで、もらったもの: 0 クリア / 1 フルコンボ / 2 ドンダフルの称号、M = どんメダルの前と後の枚数 (1 = コンプリート / 2 = 前から足りている)
///   MT_RESULTKEYS="1,3"                   リザルトで、この秒にドンを叩く
///   MT_SONGSELECT="98|1"                  選曲から始める: カードの番号 (0 = ゲスト) | 左右 (0 / 1)
///   MT_LAN=host / find / join:アドレス      選曲に入ったら、LAN 対戦の窓を開く。MT_LANKEYS="F@2,K@3" は、対戦の選曲での操作 (D K F T)
///   MT_SAVE=1                            オートなどで遊んでも、記録を保存する
///   MT_END=fail / clear / fc / dfc         曲の終わりの演出を、成績に関係なく出す
///   MT_BRANCH="2,1,0"                    譜面分岐を、成績に関係なく、この順にする
///   MT_REPLAY="番号|曲名の一部"           そのカードの、いちばん新しいリプレイを見る (MT_GHOST=1 なら、それとたたかう。MT_EXPORT=1 なら、動画にする)
///   MT_CHARTCHECK=1                      songs の全部の譜面を読んで、おかしいものを書き出す
/// </summary>
public static class EnsoDev
{
    public static IScene? Start(GameContext ctx)
    {
        if (Environment.GetEnvironmentVariable("MT_CHARTCHECK") == "1") { SoulGauge.Check(); Check(); }
        if (Environment.GetEnvironmentVariable("MT_AUP") is { Length: > 0 } aup) return new AupViewer(ctx, aup);
        if (Environment.GetEnvironmentVariable("MT_FXTEST") is { } fx) return new HitEffectTest(ctx, fx != "small");
        if (Environment.GetEnvironmentVariable("MT_RESULT") is { } res)
        {
            var infos = new System.Collections.Generic.List<ResultInfo>(); var both = res.Split('/');
            for (int s = 0; s < both.Length; s++)
            {
                if (both[s].Length == 0) continue;
                var v = both[s].Split('|').Select(int.Parse).ToArray(); var set = new CharaSet(ctx.Gd, s); set.NeedResult();
                infos.Add(new ResultInfo(s, v[0], SoulGauge.Of(v[0], v[3], s == 1), v[1], v[2], v[4], v[5], v[6], v[7], v[8], set, new NamePlate(ctx, new SideInfo(true, "どんちゃん", 0, 0), s, two: both.Length > 1 && both[0].Length > 0)) { Options = PlayOptions.Dev(s) ?? new(), Reward = Rewards.Dev() });
            }
            return new ResultScene(ctx, infos, Environment.GetEnvironmentVariable("MT_TITLE") ?? "KAИNABI", int.TryParse(Environment.GetEnvironmentVariable("MT_SONGNO"), out int no) ? no : 3, 3, new TitleScreen(ctx), () => { });
        }
        if (Environment.GetEnvironmentVariable("MT_SONGSELECT")?.Split('|') is { } ss)       // MT_SONGSELECT="カードの番号|左右 (0 / 1)": 選曲から始める (番号 0 = ゲスト)
        {
            int card = int.TryParse(ss[0], out int cn) ? cn : 0; PlayerSession.Sides[ss.Length > 1 && ss[1] == "1" ? 1 : 0] = card > 0 && PlayerCard.Read(card) is { } who ? who : new SideInfo(false, "どんちゃん", 0, 0); return new SongSelectScene(ctx);
        }
        if (Environment.GetEnvironmentVariable("MT_REPLAY")?.Split('|') is { } rp)
        {
            int card = int.Parse(rp[0]); var r = Replay.All(card).Find(x => rp.Length < 2 || x.Info.Title.Contains(rp[1]) || x.Info.Song.Contains(rp[1]));
            if (r?.Tja is not { } tja || !r.LoadBody()) { Console.WriteLine("[dev] リプレイがありません"); return null; }
            PlayerSession.Sides[0] = PlayerCard.Read(card) ?? new SideInfo(true, "どんちゃん", 0, 0, card);
            return new EnsoScene(ctx, tja, SongLibrary.LoadSong(tja).Wave, new int?[] { r.Info.Course, null }, new TitleScreen(ctx), () => { }, replay: Environment.GetEnvironmentVariable("MT_GHOST") == "1" ? null : r, foe: Environment.GetEnvironmentVariable("MT_GHOST") == "1" ? r : null, export: Environment.GetEnvironmentVariable("MT_EXPORT") == "1");
        }
        if (Environment.GetEnvironmentVariable("MT_DANSELECT") is { }) { PlayerSession.Sides[0] ??= new SideInfo(true, "どんちゃん", 0, 0, DevCard); return new DanSelectScene(ctx); }       // 段位をえらぶ画面から
        var res2 = Environment.GetEnvironmentVariable("MT_DANRESULT")?.Split('|');
        if ((res2?[0] ?? Environment.GetEnvironmentVariable("MT_DAN")) is { Length: > 0 } dan)
        {
            var root = Environment.GetEnvironmentVariable("MT_DANDIR") is { Length: > 0 } from ? from : SongLibrary.FindSongsDir();
            var file = root == null ? null : Directory.GetFiles(root, "dan.json", SearchOption.AllDirectories).FirstOrDefault(x => Path.GetFileName(Path.GetDirectoryName(x)) == dan);
            if (file == null) { Console.WriteLine($"[dev] 段位 {dan} がありません"); return null; }
            PlayerSession.Sides[0] ??= new SideInfo(true, "どんちゃん", 0, 0, DevCard);
            if (res2 != null)
            {
                var run = new DanRun(DanCourse.Load(file), null!); var songs = res2[2].Split(';');
                for (int i = 0; i < songs.Length; i++) { var v = songs[i].Split(',').Select(int.Parse).ToArray(); run.Index = i; run.SongOver = true; run.Now = new DanRun.Stat(v[0], v[1], v[2], v[3], v[4], v[5]); }
                return new DanResultScene(ctx, run, double.Parse(res2[1]), 0, new CharaSet(ctx.Gd, 0), new NamePlate(ctx, PlayerSession.Sides[0]!, 0, false), true, new TitleScreen(ctx));
            }
            return EnsoScene.Dan(ctx, DanCourse.Load(file), 0, new TitleScreen(ctx), () => { });
        }
        if (Environment.GetEnvironmentVariable("MT_ENSO") is not { } arg || SongLibrary.FindSongsDir() is not { } dir) return null;
        var p = arg.Split('|');
        var f = File.Exists(p[0]) ? p[0] : Directory.GetFiles(dir, "*.tja", SearchOption.AllDirectories).FirstOrDefault(x => Path.GetFileName(x).Contains(p[0]));
        if (f == null) { Console.WriteLine($"[dev] {p[0]} がありません"); return null; }
        int? C(int i) => p.Length > i && int.TryParse(p[i], out int c) ? c : null;
        var names = (Environment.GetEnvironmentVariable("MT_NAMES") ?? "").Split(',');
        for (int i = 0; i < 2 && i < names.Length; i++) if (names[i].Length > 0 && C(i + 1) != null) PlayerSession.Sides[i] = new SideInfo(names[i][0] != '*', names[i].TrimStart('*'), 0, 0, i == 0 ? DevCard : 0);
        if (TrainingScene.On(new[] { C(1), C(2) }) is >= 0 and var ts) return new TrainingScene(ctx, f, SongLibrary.LoadSong(f).Wave, C(ts + 1)!.Value, ts, new TitleScreen(ctx), () => { });
        return new EnsoScene(ctx, f, SongLibrary.LoadSong(f).Wave, new[] { C(1), C(2) }, new TitleScreen(ctx), () => { }, int.TryParse(Environment.GetEnvironmentVariable("MT_SONGNO"), out int nth) ? nth : 1);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    public static readonly System.Collections.Concurrent.ConcurrentQueue<char> Typed = new();
    private static bool _keyAt; private static volatile int _keyDown;
    public static Microsoft.Xna.Framework.Input.Keys DownKey => (Microsoft.Xna.Framework.Input.Keys)_keyDown;
    /// <summary>MT_KEYAT で、いま押していることにしているキーか。</summary>
    public static bool KeyDown(Microsoft.Xna.Framework.Input.Keys k) => _keyDown != 0 && _keyDown == (int)k;
    // MT_DEVCARD=番号: 段位を途中から始めるときの、カードの番号 (Saves/番号 に記録する)
    private static int DevCard => int.TryParse(Environment.GetEnvironmentVariable("MT_DEVCARD"), out var n) ? n : 0;
    /// <summary>MT_KEYAT="K@8,F4@9": 選曲画面か演奏画面ができてからの秒に、このゲームの中だけで、キーを押したことにする (Windows には送らないので、窓が後ろでもいい)。</summary>
    public static void KeyAt()
    {
        if (_keyAt || Environment.GetEnvironmentVariable("MT_KEYAT") is not { Length: > 0 } arg) return;
        _keyAt = true; double from = Env.Now;
        // MT_TYPE="8:なつ,9:<": その秒に、文字を打ったことにする (< = BackSpace、> = Enter)
        if (Environment.GetEnvironmentVariable("MT_TYPE") is { Length: > 0 } type)
            System.Threading.Tasks.Task.Run(() =>
            {
                foreach (var x in type.Split(','))
                {
                    int i = x.IndexOf(':'); double at = double.Parse(x[..i], System.Globalization.CultureInfo.InvariantCulture);
                    while (Env.Now - from < at) System.Threading.Thread.Sleep(2);
                    foreach (char c in x[(i + 1)..]) Typed.Enqueue(c == '<' ? '\b' : c == '>' ? '\r' : c);
                }
            });
        System.Threading.Tasks.Task.Run(() =>
        {
            foreach (var x in arg.Split(','))
            {
                int i = x.LastIndexOf((char)64); double at = double.Parse(x[(i + 1)..], System.Globalization.CultureInfo.InvariantCulture);
                while (Env.Now - from < at) System.Threading.Thread.Sleep(2);
                _keyDown = i > 1 && Enum.TryParse<Microsoft.Xna.Framework.Input.Keys>(x[..i], out var named) ? (int)named : x[0]; System.Threading.Thread.Sleep(50); _keyDown = 0; Console.WriteLine($"[key] 押した {x}");
            }
        });
    }

    /// <summary>MT_KEYTEST=1: 本物のキー入力として、F と K を 0.05 秒ごとに交互に 40 回押す。このゲームの窓が前にあるときだけ (ほかのアプリには送らない)。</summary>
    public static void KeyTest()
    {
        if (Environment.GetEnvironmentVariable("MT_KEYTEST") != "1") return;
        System.Threading.Tasks.Task.Run(() =>
        {
            System.Threading.Thread.Sleep(3000); int sent = 0;
            for (int i = 0; i < 40; i++)
            {
                GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
                if (pid != Environment.ProcessId) { Console.WriteLine("[key] 窓が前にないので、送らない"); break; }
                byte k = (byte)(i % 2 == 0 ? 0x46 : 0x4B); keybd_event(k, 0, 0, 0); System.Threading.Thread.Sleep(20); keybd_event(k, 0, 2, 0); sent++;
                System.Threading.Thread.Sleep(30);
            }
            Console.WriteLine($"[key] 送った {sent}");
        });
    }

    private static void Check()
    {
        int n = 0, bad = 0;
        foreach (var f in Directory.GetFiles(SongLibrary.FindSongsDir()!, "*.tja", SearchOption.AllDirectories))
        {
            var lv = SongLibrary.LoadSong(f).Levels;
            for (int k = 0; k < 15; k++)
            {
                int c = k % 5, part = k / 5 - 1; if (lv[c] == 0) continue;       // part: 0・1 = 双打の P1・P2
                n++; string why = "";
                try
                {
                    var ch = Chart.Load(f, c, part); if (part >= 0 && ch is not { Double: true }) { n--; continue; }
                    if (ch == null) why = "譜面がない";
                    else
                    {
                        int hits = ch.Notes.Count(x => x.IsHit);
                        if (hits == 0) why = "音符がない";
                        if (ch.Length is < 30 or > 600) why += $" 長さ {ch.Length:0.0}";
                        for (int i = 1; i < ch.Notes.Count; i++) if (ch.Notes[i].Branch == ch.Notes[i - 1].Branch && ch.Notes[i].Time < ch.Notes[i - 1].End - 1e-6) { why += $" 順番が逆 {ch.Notes[i].Time:0.00}"; break; }
                        var open = ch.Notes.Count(x => !x.IsHit && x.End <= x.Time); if (open > 0) why += $" 長さ 0 の連打 {open}";
                    }
                }
                catch (Exception e) { why = e.GetType().Name + " " + e.Message; }
                if (why.Length > 0) { bad++; Console.WriteLine($"[check] {Path.GetFileName(f)} コース{c}{(part < 0 ? "" : $" 双打P{part + 1}")}:{why}"); }
            }
        }
        Console.WriteLine($"[check] {n} 譜面、気になるもの {bad}");
    }
}
