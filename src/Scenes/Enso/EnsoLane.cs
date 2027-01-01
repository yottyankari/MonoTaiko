using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>1 人分のレーン: 帯・判定枠・小節線・音符・太鼓。t は、譜面の頭からの秒。</summary>
public sealed class EnsoLane
{
    public const float Height = 264;
    private const float LaneX = 499, JudgeX = 520, JudgeY = 14;      // 判定枠 (195x195) の左上。y はレーンの上から (276 + 14 = 290)
    private const float Center = JudgeX + 97.5f;                     // 判定枠の中心
    private const float BarY = 12;                                   // 小節線の上の端
    private const float MeasurePx = 1422;                            // 4/4 の 1 小節の長さ (はやさ 1.0)。Sample.png の音符の間かく (はやさ 1.3 で 116px) から
    private const float SeX = -1, SeY = 213;                         // 音符の下の文字の左上 (音符の絵の左から / レーンの上から)
    private const float SeRollStart = 130, SeRollEnd = 70;           // 「連打」の絵の右の端と、「っ!!」の絵の左の端。この間を、線でつなぐ
    private const float SeRollCap = 66, SeBigRollCap = 102, SeRollEndRight = 120;       // 連打の終わりの丸の右の端。「っ!!」の右の端 (SeRollEndRight) を、そこにそろえる
    private const float BalloonTail = 176;                           // 風船の後ろ側は、頭から右へ

    private readonly double _speed; private readonly bool _doron, _voice;       // 演奏オプション: はやさ / ドロン (音符が見えない。下の文字と小節線は見える (仮)) / ボイスあり
    private readonly EnsoAssets _a; private readonly int _side; private readonly float _top;
    public readonly Chart Chart; public readonly MiniTaiko Taiko = new(); private readonly HitEffect _effect = new(); private readonly FlyingNotes _flying;
    private List<Note> _notes = new(), _order = new(), _hits = new(); private List<BarLine> _bars = new();
    private int _nextSound, _nextHit; private bool _right = true;
    public readonly SoulGauge Gauge; public readonly ScoreView Score; private readonly ComboScroll _scroll;
    public readonly LongNotes Long; private readonly RollPopup _roll; private readonly BalloonPopup _balloon; private readonly EnsoChara _chara; private readonly GoGoView _gogo; private readonly FeverView _fever; private readonly ScoreRankView _rank; private readonly BestView _best;
    private const int LongPoints = 100;                              // 連打・風船・くすだまの、1 打の点数
    // ---- 特訓モード: 点数・魂ゲージ・終わりの演出がなく、好きな所から、やりなおせる ----
    private readonly bool _training; private int _seen; private double _from = double.NegativeInfinity;       // _seen: 決まったことのある分岐の数
    /// <summary>from から、数えなおす。それより前の音符は、出さない。</summary>
    public void Restart(double from, double now)
    {
        Stop(); _from = from; int n = 0; while (n < _seen && Chart.Branches[n].Start <= from + 1e-6) n++;
        Turn(n, now); Judge.Restart(from); Long.Restart(from);
        while (_nextSound < _hits.Count && _hits[_nextSound].Time < from - 1e-6) _nextSound++; _nextHit = _nextSound;
        while (_longSound < _autoLong.Count && _autoLong[_longSound] < from - 1e-6) _longSound++; _longHit = _longSound;
    }
    /// <summary>止めて、通った所の音符を、全部見えるようにする。</summary>
    public void Freeze(double now) { Stop(); Turn(_seen, now); Judge.ShowAll(); Long.ShowAll(); }
    private void Stop() { _seen = Math.Max(_seen, _nextBranch); _nextSound = _nextHit = _longSound = _longHit = 0; _balloon.Cancel(); _chara.Calm(); _rollT = double.NegativeInfinity; }
    private void Turn(int next, double now)
    {
        _nextBranch = next; int b = next > 0 ? _picked[next - 1] : 0; if (b != _branch) { _branch = b; _view.Change(b, now); }
        Select(); Judge.SetHits(_hits); Long.SetNotes(_notes);
    }
    /// <summary>この時刻に判定枠にある連打を、止める前に叩いた数 (連打の途中でなければ -1)。</summary>
    public int RollAt(double t) { foreach (var n in _notes) if (!n.IsHit && n.Time <= t + 1e-3 && t < n.End - 1e-3) return Math.Max(0, Long.Of(n).Shown); return -1; }
    private void DrawMeasureNo(GameContext ctx, float x, double time)
    {
        int i = Chart.Measures.BinarySearch(time - 0.002); if (i < 0) i = ~i; if (i >= Chart.Measures.Count) return;
        TextDraw.OutlinedSpaced(ctx.Sb, ctx.Fonts.Get(FontRole.Main, 20), FontRole.Main, (i + 1).ToString(), new Vector2(MathF.Round(x) + 8, _top + 190), Color.White, Color.Black * 0.3f, 1.5f);
    }

    public readonly Judge Judge; private readonly ComboView _combo; private int _mouth;       // _mouth: いまの口パクの絵 (0,1,2)
    private static readonly int DevCombo = int.TryParse(Environment.GetEnvironmentVariable("MT_COMBO"), out var v) ? v : 0;       // 開発用: このコンボ数から始める

    // コースシンボル (course_symbol.png: 133x90 が縦に 6 つ) の左上と、その下の文字の真ん中。y はレーンの上から
    private const int CourseH = 90; private const float CourseX = 27, CourseY = 75, CourseTextX = 94, CourseTextY = 152.5f, CourseTextSize = 25, CourseTextEdge = 3;
    private const float CourseLowerShift = 26;                       // 仮: 2 人プレイの下の段は、点数が下に来るので、その分だけずらす
    private static readonly string[] CourseNames = { "かんたん", "ふつう", "むずかしい", "おに", "おに" };
    private readonly int _course; private readonly PlayOptions _options; private const float OptionX = 170, OptionY = 77;       // 演奏オプションのアイコンの左上
    /// <summary>この演奏のオプション。</summary>
    public PlayOptions Options => _options; public int Course => _course;
    private const float PlateX = -9, PlateY = 172, PlateLowerY = 18;         // ネームプレートの左上 (y はレーンの上から)。PlateLowerY (仮): 2 人プレイの下の段は、上のほう
    private readonly NamePlate? _plate; public NamePlate? Plate => _plate;
    /// <summary>これまでのベスト (なければ 0)。</summary>
    public readonly int Best;
    private void DrawCourse(GameContext ctx)
    {
        float y = _top + (_top > 276 ? CourseLowerShift : 0); int c = Math.Clamp(_course, 0, 4);
        string name = _dan != null ? "段位道場" : CourseNames[c]; float iconY = y + CourseY, textX = CourseTextX, px = CourseTextSize; if (_dan != null) { c = 5; iconY += 4; textX -= 1; px *= 0.925f; }       // 印の絵の 6 つめが、段位道場
        if (_a.Course is { } tex) ctx.Sb.Draw(tex, new Vector2(CourseX, iconY), new Rectangle(0, c * CourseH, tex.Width, CourseH), Color.White);
        OptionIcons.Draw(ctx.Sb, _options, new Vector2(OptionX, y + OptionY), EnsoScene.DevAuto, 3);       // 仮: 4 つめからは、太鼓に隠れるので、下の段に
        var font = ctx.Fonts.Get(FontRole.Main, px); var size = TextDraw.MeasureSpaced(font, name, FontRole.Main);
        TextDraw.OutlinedSpaced(ctx.Sb, font, FontRole.Main, name, new Vector2(textX, y + CourseTextY) - size / 2, Color.White, Color.Black, CourseTextEdge);
    }

    // ---- 譜面分岐 ----
    private int _branch, _nextBranch; private readonly BranchView _view; private readonly int[] _picked;       // _branch: いまの譜面 (0 普通 / 1 玄人 / 2 達人)、_picked: 分岐ごとに決まった譜面
    private static readonly Color BranchBar = new(240, 255, 80);     // 分かれるところの小節線は、黄色
    private static readonly string[]? DevBranch = Environment.GetEnvironmentVariable("MT_BRANCH")?.Split(',');       // 開発用: 成績に関係なく、この順に分岐する
    public List<Note> Hits => _hits;

    private bool On(int branch, int part) => branch < 0 || branch == (part < _nextBranch ? _picked[part] : _branch);
    /// <summary>t に流れている譜面 (分岐が決まってから、実際に分かれるまでは、前の譜面)。</summary>
    public int Playing(double t) { int b = 0; for (int i = 0; i < _nextBranch && Chart.Branches[i].Start <= t; i++) b = _picked[i]; return b; }

    private const double SameSpeed = 1.05;       // 仮: 速さの差がこれより小さければ、同じ速さとみなす
    private static double Speed(Note n) => n.Bpm * Math.Abs(n.Scroll);
    // 速さを遅い順に並べて、となりとの差が大きいところで段を分ける
    private static Dictionary<double, int> SpeedLevels(List<Note> notes)
    {
        var all = new SortedSet<double>(); foreach (var n in notes) all.Add(Speed(n));
        var r = new Dictionary<double, int>(); int k = 0; double last = -1;
        foreach (double v in all) { if (last >= 0 && v > last * SameSpeed) k++; r[v] = k; last = v; }
        return r;
    }

    /// <summary>いまの譜面の音符だけにする。</summary>
    private void Select()
    {
        _notes = Chart.Notes.FindAll(n => On(n.Branch, n.Part)); _bars = Chart.Bars.FindAll(b => On(b.Branch, b.Part)); _hits = _notes.FindAll(n => n.IsHit);
        _autoLong.Clear();
        foreach (var n in _notes)            // オートで、連打・風船を叩く時刻
            for (int i = 0; !n.IsHit && n.Time + i / AutoRoll < n.End && (n.Type is 5 or 6 || i < n.Hits) && AutoRoll > 0; i++) if (AutoRest == null || i / AutoRoll < AutoRest[0] || i / AutoRoll >= AutoRest[1]) _autoLong.Add(n.Time + i / AutoRoll);
        // 描く順: 速い音符が前。速さがほとんど同じなら (BPM が少しずつ変わる曲など)、先に来る音符が前
        _order = new List<Note>(_notes); var level = SpeedLevels(_notes);
        _order.Sort((x, y) => { int c = level[Speed(x)].CompareTo(level[Speed(y)]); return c != 0 ? c : y.Time.CompareTo(x.Time); });
    }

    /// <summary>分岐の 1 小節前に来たら、それまでの成績で、次の譜面を決める。最後の音符の判定が出るのを、少しだけ待つ。</summary>
    private void Decide(double t, double now)
    {
        while (_nextBranch < Chart.Branches.Count && Chart.Branches[_nextBranch] is var p && t >= p.JudgeAt)
        {
            if (_leader != null && _leader._nextBranch <= _nextBranch) return;       // 人のほうが決まるのを待つ
            bool wait = false; double v = p.Roll ? Long.Rolls(p.From, p.JudgeAt) : Judge.Accuracy(p.From, p.JudgeAt, out wait);
            if (wait && _leader == null && t < p.JudgeAt + Judge.Bad) return;
            bool hold = Chart.Holds.Exists(h => h.Time <= p.Start && (h.Branch < 0 || h.Branch == Playing(h.Time)));
            if (_training && _nextBranch < _seen && p.From < _from - 1e-6) hold = true;       // 特訓モード: 成績を見る所の途中から始めたら、前に決まった譜面のまま (仮)
            int pick = _training && _nextBranch < _seen && p.From < _from - 1e-6 ? _picked[_nextBranch]   : _leader != null ? _leader._picked[_nextBranch] : hold ? _branch : DevBranch != null ? int.Parse(DevBranch[_nextBranch % DevBranch.Length]) : p.Pick(v);
            if (Log) Console.WriteLine($"[branch] {_side + 1}P {t:0.00} {(p.Roll ? "連打" : "精度")} {v:0.00} (玄人 {p.Expert} 達人 {p.Master}) {_branch} → {pick}{(hold ? " 固定" : "")}");
            _picked[_nextBranch++] = pick;
            if (pick != _branch) { _branch = pick; _view.Change(pick, now); }
            Select(); Judge.SetHits(_hits); Long.SetNotes(_notes);
        }
    }
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";

    // ---- AIバトル演奏 ----
    private readonly AiView? _ai; private readonly EnsoLane? _rival, _leader;       // _leader: 分岐で、ついて行くレーン (ゴーストは、自分の成績で分かれるので、ついて行かない)
          // _ai: AIバトル演奏。_rival: 人のレーン (AIどんのレーンだけ)。AIどんは、同じ分岐に行く
    /// <summary>連打・風船を叩いた (AIどんも、同じだけ叩く)。</summary>
    public Action<bool, bool, double>? LongHit;
    public EnsoChara Chara => _chara;
    /// <summary>スコアランク (AIバトル演奏では、成績の板より前)。</summary>
    public void DrawRank(SpriteBatch sb, double now) => _rank.Draw(sb, _a, now);
    /// <summary>AIバトル演奏: バトルの終わりの演出のあと、フルコンボなら、その演出を始める (絵は AiView が描く)。</summary>
    public EndingView.Kind StartCombo()
    {
        if (!Gauge.Cleared || Judge.Count[2] > 0) return EndingView.Kind.None;
        var kind = Judge.Count[1] > 0 ? EndingView.Kind.FullCombo : EndingView.Kind.Donderful;
        Sound?.Invoke(null, EnsoSounds.Ending(kind)); return kind;
    }

    public EnsoLane(EnsoAssets a, Chart chart, int course, int side, float top, CharaSet chara, NamePlate? plate, int best, PlayOptions options, DanRun? dan = null, AiView? ai = null, EnsoLane? rival = null, bool training = false, bool ghost = false)
    {
        _training = training; _dan = dan; _ai = ai; _rival = rival; _leader = ghost ? null : rival;
        _options = options.Copy(); _speed = options.Speed; _doron = options.Doron; _voice = !options.NoVoice;
        if (options.Even && dan == null && !PlayerSession.Ai) PlayOptions.MakeEven(chart);       // 段位道場と AIバトル演奏では、使えない
        _combo = new ComboView(course);
        _a = a; Best = best; _course = course; _plate = plate; Chart = chart; _side = side; _top = top;
        _fever = new FeverView(top > 276); _rank = new ScoreRankView(top > 276);
        _gogo = new GoGoView(top); _view = new BranchView(top);
        _flying = new FlyingNotes(is2P: side == 1, lower: top > 276, ai: ai != null);
        foreach (var n in chart.Notes) _lastNote = Math.Max(_lastNote, n.IsHit ? n.Time : n.End);
        _picked = new int[chart.Branches.Count]; Select();
        int count = chart.Notes.FindAll(n => n.IsHit && n.Branch is < 0 or 2).Count;       // 仮: 魂ゲージと点数は、達人譜面の音符の数で決める
        Judge = new Judge(_hits, course) { Combo = DevCombo }; Gauge = new SoulGauge(course, chart.Level, count, side == 1, top > 276, dan) { InAi = ai != null };
        _chara = new EnsoChara(chara, chart, top > 276, Gauge, training ? () => null : dan == null ? null : () => !dan.SongOver ? null : dan.Final && dan.Verdict(Gauge.Fine) == 0);       // 段位道場: 次の曲があるあいだは、失敗にしない
        Score = new ScoreView(count, side, top > 276); _best = new BestView(best, top > 276); _scroll = new ComboScroll(side, top > 276);
        if (dan is { Index: > 0 }) { Judge.Combo = dan.Combo; Judge.MaxCombo = dan.MaxCombo; Score.Resume(dan.Score); }
        Long = new LongNotes(_notes); _roll = new RollPopup(top > 276, ai); _balloon = new BalloonPopup(top > 276);
    }

    private static readonly double[]? AutoRest = Environment.GetEnvironmentVariable("MT_AUTOREST") is { } rs ? Array.ConvertAll(rs.Split(','), x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)) : null;      // 開発用: MT_AUTOREST="0.4,0.9" オートの連打を、この間 (音符の頭からの秒) だけ休む
    private static readonly double? DevRoll = double.TryParse(Environment.GetEnvironmentVariable("MT_AUTOROLL"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var r) ? r : null;        // 開発用: 1 秒に何打か (0 = 叩かない)
    private double AutoRoll => DevRoll ?? _options.RollRate;
    /// <summary>オートプレイ (特殊演奏オプションか、開発用の MT_AUTO=1)。段位道場と AIバトル演奏では、使えない。</summary>
    public bool IsAuto => EnsoScene.DevAuto || _options.Auto && _dan == null && _ai == null;
    private readonly List<double> _autoLong = new(); private int _longSound, _longHit;
    /// <summary>オートプレイ。音は、少し先の分まで、鳴る時刻を決めて頼んでおく (sound: 時刻と、ドンかどうか)。</summary>
    public void Auto(double t, double now, Action<double, bool> sound)
    {
        for (; _nextSound < _hits.Count && _hits[_nextSound].Time < t + 0.25; _nextSound++) sound(_hits[_nextSound].Time, _hits[_nextSound].Type is 1 or 3);
        for (; _longSound < _autoLong.Count && _autoLong[_longSound] < t + 0.25; _longSound++) sound(_autoLong[_longSound], true);
        for (; _longHit < _autoLong.Count && _autoLong[_longHit] <= t; _longHit++) { Press(true, !_right, _autoLong[_longHit], now); _right = !_right; }
        for (; _nextHit < _hits.Count && _hits[_nextHit].Time <= t; _nextHit++)
        {
            var n = _hits[_nextHit]; bool don = n.Type is 1 or 3, big = n.Type >= 3;
            if (_right || big) Press(don, false, n.Time, now);
            if (!_right || big) Press(don, true, n.Time, now);
            _right = !_right;
        }
    }

    /// <summary>叩くたびに呼ぶ (LAN 対戦で、相手に送る)。</summary>
    public Action<bool, bool, double>? Pressed;
    /// <summary>リプレイ: 叩いた分を、ここに書きとめる (null なら、書きとめない)。</summary>
    public Replay? Record { get => _record; set { _record = value; Judge.Judged = value == null ? null : (n, r, d) => value.Marks.Add(new Replay.Mark((float)n.Time, (byte)r, (float)d)); } }
    private Replay? _record; private double _seenT = -1e9;       // _seenT: 見逃しを調べた、いちばん新しい時刻
    /// <summary>太鼓を叩いた。t = 叩いた時刻 (譜面の秒)。大音符は、片手でもよい。</summary>
    public void Press(bool don, bool left, double t, double now) { PressCore(don, left, t, now); _record?.Hits.Add(new Replay.Hit(t, _seenT, don, left, Score.Score)); }
    private void PressCore(bool don, bool left, double t, double now)
    {
        Pressed?.Invoke(don, left, t);
        Taiko.Hit(don ? left ? MiniTaiko.Part.DonLeft : MiniTaiko.Part.DonRight : left ? MiniTaiko.Part.KaLeft : MiniTaiko.Part.KaRight, now);
        _gogo.Tap(don, now);
        if (Long.At(don, t) is { } l && !Judge.Late(don, t, l.Time))
        {
            var s = Long.Hit(l, t); AddScore(LongPoints, now); LongHit?.Invoke(don, left, t);
            if (l.Type is 5 or 6) { RollHits++; _roll.Hit(s.Hits, now); _flying.Add(don, l.Type == 6, now); }
            else if (l.Type == 9) { _chara.KusudamaHit(now, _kusudamaNote != l); _kusudamaNote = l; KusudamaHit = now; }
            else { _balloon.Hit(l, s, now); _chara.BalloonHit(s.Popped, now); if (s.Popped) _flying.Add(true, true, now, rainbow: true); }      // 風船は、割れたときだけ、大きいドンが虹を引いて飛ぶ
            return;
        }
        if (Judge.Hit(don, left, t) is not { } h) return;
        bool big = h.Note.Type >= 3; if (!_training) Gauge.Add(h.Result); _chara.Hit(h.Result, Judge.Combo, Gauge);
        if (h.Result != Judge.Result.Bad) { _gogo.Good(now); _flying.Add(don, big, now + HitEffect.FlyDelay); _combo.Bump(now); _scroll.Bump(Judge.Combo, now); if (_voice && EnsoSounds.Speaks(_course, Judge.Combo)) Sound?.Invoke(null, EnsoSounds.Combo(_side, Judge.Combo)); AddScore(h.Result == Judge.Result.Good ? Score.GoodPoints : Score.OkPoints, now); }        // 不可は、飛ばない
        _effect.Hit(don, big, (int)h.Result, now);
    }

    // ---- くすだま (絵は KusudamaView) ----
    public int Side => _side;
    /// <summary>くすだまを、最後に叩いた時刻。</summary>
    public double KusudamaHit { get; private set; } = -99;
    public bool KusudamaAway { set => _chara.Away = value; }
    /// <summary>判定枠に来た、いちばん新しいくすだま。</summary>
    public Note? KusudamaAt(double t) { Note? r = null; foreach (var n in _notes) if (n.Type == 9 && n.Time <= t && (t < n.End || Long.Of(n).Hits > 0)) r = n; return r; }
    public bool HasKusudama(LongNotes.State s) { foreach (var n in _notes) if (n.Type == 9 && Long.Of(n) == s) return true; return false; }
    /// <summary>くすだまの loop の、いまのコマ (叩いている間だけ進む)。</summary>
    public int KusudamaFrame => _chara.KusudamaFrame; private Note? _kusudamaNote;
    public void DrawKusudamaChara(SpriteBatch sb, string name, int frame, Vector2 at, float scale, float alpha, bool flip) => _chara.DrawKusudama(sb, name, frame, at, scale, alpha, flip);

    // ---- 曲の終わり ----
    private static readonly string? DevEnd = Environment.GetEnvironmentVariable("MT_END");       // 開発用: fail / clear / fc / dfc を、成績に関係なく出す
    private EndingView.Kind _ending; private double _endAt = -1;
    /// <summary>終わりの演出が始まる時刻と、終わる時刻 (譜面の秒)。</summary>
    private double EndingStart => EndingView.StartOf(_lastNote);
    private readonly DanRun? _dan;
    /// <summary>最後の音符 (連打なら、その終わり) の時刻。</summary>
    public double LastNote => _lastNote;
    public double EndsAt => _ending == EndingView.Kind.None ? 0 : EndingStart + EndingView.Length;
    private readonly double _lastNote;
    /// <summary>音を鳴らす: 譜面の時刻 (null ならすぐ) と、sounds/ensogame のファイル。</summary>
    public Action<double?, string>? Sound;
    /// <summary>連打を叩いた数の合計 (風船・くすだまは、入れない)。</summary>
    public int RollHits { get; private set; }
    private double _rollT = double.NegativeInfinity;
    // 連打・風船・くすだまが判定枠に来たら、声が鳴る。かんたんだけ
    private void RollVoice(double t)
    {
        if (_course == 0 && _voice) foreach (var n in _notes) if (!n.IsHit && n.Time > _rollT && n.Time <= t) Sound?.Invoke(null, EnsoSounds.Roll(_side));
        _rollT = t;
    }
    private const double CueLead = 0.25;         // 終わりの音は、少し先に渡して、絵とぴったりの時刻に鳴らす
    private void CheckEnding(double t, double now)
    {
        if (_endAt >= 0 || _lastNote <= 0 || t < EndingStart - CueLead) return;
        if (_ai != null) return;                        // AIバトル演奏は、EnsoScene が決める
        if (_dan is { Final: false }) return;           // 段位道場は、3 曲めの終わりか、条件を落とした曲の終わりだけ
        _endAt = now - (t - EndingStart);
        int verdict = _dan?.Verdict(Gauge.Fine) ?? 0; if (_dan != null) _a.Ending.UseDan(_dan.View.EndText, verdict);
        int ok = _dan?.Total.Ok ?? Judge.Count[1], bad = _dan?.Total.Bad ?? Judge.Count[2];
        _ending = DevEnd switch { "fail" => EndingView.Kind.Fail, "clear" => EndingView.Kind.Clear, "fc" => EndingView.Kind.FullCombo, "dfc" => EndingView.Kind.Donderful,
            _ => (_dan != null ? verdict == 0 : !Gauge.Cleared) ? EndingView.Kind.Fail : bad > 0 ? EndingView.Kind.Clear : ok > 0 ? EndingView.Kind.FullCombo : EndingView.Kind.Donderful };
        Sound?.Invoke(EndingStart, EnsoSounds.Ending(_ending));
        if (_voice && EnsoSounds.EndVoice(_ending, _side) is { } voice) Sound?.Invoke(EndingStart + EndingView.VoiceAt, voice);
        if (Log) Console.WriteLine($"[end] {_side + 1}P {t:0.00} {_ending} 良{Judge.Count[0]} 可{Judge.Count[1]} 不可{Judge.Count[2]}");
    }

    private void AddScore(int points, double now) { if (_training) return; Score.Add(points, now); if (_dan != null) return; _rank.Check(Score.Score, now); _best.Check(Score.Score, now); }

    /// <summary>叩かれないまま過ぎた音符 (見逃し) を、不可に数える。文字は出さない。キーを全部調べたあとに呼ぶ。</summary>
    public void Miss(double t, double now) { _seenT = t; while (Long.Fail(t) != null) { _balloon.Fail(now); _chara.BalloonFail(); } for (int i = Judge.Miss(t); i > 0; i--) { if (!_training) Gauge.Add(Judge.Result.Bad); _chara.Miss(Gauge); } Decide(t, now); RollVoice(t); if (!_training) CheckEnding(t, now); }

    public void UpdateChara(double t, double now) { bool gogo = Chart.IsGogo(t, Playing(t)); _gogo.Update(gogo, now); _fever.Update(Gauge.Full, now); _chara.Update(t, now, gogo); }
    /// <summary>ゴーゴーの、背景のすぐ前に出るもの: スプラッシュと、レーンからはみ出した炎。レーンを描く前に、全員の分を描く。</summary>
    public void DrawBehind(SpriteBatch sb, bool splash, double now) { if (splash) _gogo.DrawSplash(sb, _a, now); if (_ai == null) _gogo.DrawFire(sb, _a, CenterPos, true, now); }

    // 判定枠の中心からの距離
    private float Dist(double time, double t, double bpm, double scroll) => (float)((time - t) * bpm / 240 * MeasurePx * scroll * _speed);

    public void Draw(GameContext ctx, double t, double now)
    {
        if (_rival == null) t -= _options.NoteShift;       // 音符位置調整: 見える位置だけ、少し前 (右) か先 (左) の時刻のものにする。AIどんのレーンは、ずらさない (仮)
        var sb = ctx.Sb; _mouth = _combo.Mouth(Judge.Combo, now);
        if (_ai == null) { _chara.Draw(sb, now); if (_dan == null) _fever.Draw(sb, _a, _chara.Alpha(now), now); }      // AIバトル演奏のキャラは、AiView が描く
        if (_ai == null) _rank.Draw(sb, _a, now);       // 光とランクは、どんちゃんの前・レーンの後ろ
        if ((_rival != null ? _ai!.Lane : null) is { } al) sb.Draw(al, new Vector2(LaneX, _top), Color.White); else if (_a.Lane != null) sb.Draw(_a.Lane, new Vector2(LaneX, _top), Color.White);
        if (Chart.HasBranch) _view.DrawLane(ctx, _a, LaneX, now);
        _gogo.DrawLane(sb, _a, LaneX, now);
        if (_a.Judge != null) sb.Draw(_a.Judge, new Vector2(JudgeX, _top + JudgeY), Color.White);
        if (_ai == null) _gogo.DrawFire(sb, _a, CenterPos, false, now);     // 炎は、判定枠の前・光る顔の後ろ。足し算なので、枠の輪が明るく透ける
        _effect.DrawFace(sb, _a, CenterPos, now);          // 光る顔は、小節線と音符の後ろ
        bool show = _dan is not { CloseAt: < 0, Movie: { } mv } || now >= mv.NotesAt;       // 段位道場の曲間の演出: 音符が見えはじめる時刻まで、小節線と音符は出さない
        if (show && _a.Bar != null)
            foreach (var b in _bars)
            {
                float x = Center + Dist(b.Time, t, b.Bpm, b.Scroll);
                bool split = b.Part >= 0 && Math.Abs(b.Time - Chart.Branches[b.Part].Start) < 1e-6;
                if (x is > 480 and < 1930) sb.Draw(split && _a.BranchBar is { } y ? y : _a.Bar, new Vector2(x - _a.Bar.Width / 2f, _top + BarY), split ? BranchBar : Color.White);
                if (_training && x is > 480 and < 1930) DrawMeasureNo(ctx, x, b.Time);
            }
        if (show) foreach (var n in _order) DrawNote(sb, n, t, now);
        InLane?.Invoke();
        if (_rival != null)         // AIどんのレーン: 点数・ゲージ・コースの印は出ない
        {
            if ((_ai!.MiniBack ?? _a.MiniBg[1]) is { } mb) sb.Draw(mb, new Vector2(0, _top), Color.White);
            Taiko.Draw(sb, _a.MiniTaiko, _top, now); _combo.Draw(ctx, _a, _top, Judge.Combo, now); return;
        }
        if (_training)
        {
            if (_a.MiniBg[_side] is { } tb) sb.Draw(tb, new Vector2(0, _top), Color.White);
            DrawCourse(ctx); _plate?.Draw(sb, new Vector2(PlateX, _top + PlateY));
            Taiko.Draw(sb, _a.MiniTaiko, _top, now); _combo.Draw(ctx, _a, _top, Judge.Combo, now); _view.DrawPopup(ctx, _a, now); return;
        }
        Score.DrawAdds(sb, _a, _top, now);
        if ((_dan?.View.MiniBg ?? _a.MiniBg[_side]) is { } bg) sb.Draw(bg, new Vector2(0, _top), Color.White);
        DrawCourse(ctx);
        _plate?.Draw(sb, new Vector2(PlateX, _top + (_top > 276 ? PlateLowerY : PlateY)));
        if (_a.ScoreBg is { } board)       // 2 人プレイの下の段は、上下を反対にして、下のふちに
            sb.Draw(board, new Vector2(0, _top > 276 ? _top + 264 - board.Height : _top), null, Color.White, 0, Vector2.Zero, 1, _top > 276 ? SpriteEffects.FlipVertically : SpriteEffects.None, 0);
        _best.DrawBehind(sb, _a, _top + Score.ShiftY, now);
        Score.Draw(sb, _a, _top, now);
        sb.End(); Gfx.Begin(sb, additive: true); Score.DrawGlow(sb, _a, _top, _best.DigitGlow(now)); sb.End(); Gfx.Begin(sb);
        _best.DrawBand(ctx, _a, _top, now);
        Taiko.Draw(sb, _a.MiniTaiko, _top, now);
        _combo.Draw(ctx, _a, _top, Judge.Combo, now);
        if (_dan == null)
        {
            if (_ai != null) { sb.End(); Gfx.BeginMoved(sb, AiView.GaugeScale, AiView.GaugeX, AiView.GaugeY); }        // AIバトル演奏の魂ゲージは、ひとまわり小さい
            Gauge.Draw(ctx, _a, now, _flying.Arriving(now)); if (_ai != null) { sb.End(); Gfx.Begin(sb); }
        }
        else { _dan.View.DrawGauge(ctx, _dan, Gauge, _a, now); Gauge.DrawSoul(sb, _a, now, _flying.Arriving(now)); }
        _view.DrawPopup(ctx, _a, now);
    }

    /// <summary>レーンの音符の前、太鼓の後ろに描くもの (段位道場の、曲名と襖)。</summary>
    public Action? InLane;
    private Vector2 CenterPos => new(Center, _top + JudgeY + 94.5f);

    /// <summary>レーンと太鼓の前に出るもの: 飛んでいく音符 → 巻物・連打の扇 → 爆発と判定の文字 → キラキラ (巻物・扇が出ている間は、その後ろ) → 風船とどんちゃん。SpriteBatch は Begin していない状態で呼ぶ。</summary>
    public void DrawFront(GameContext ctx, double now)
    {
        var sb = ctx.Sb;
        bool behind = _scroll.Visible(now) || _roll.Visible(now);
        Gfx.Begin(sb); _flying.DrawNotes(sb, _a, now); sb.End();
        if (behind) Sparks();
        Gfx.Begin(sb); _scroll.Draw(ctx, _a, now); _roll.Draw(ctx, _a, now); sb.End();
        _effect.DrawFront(sb, _a, CenterPos, now);
        if (!behind) Sparks();
        Gfx.Begin(sb); _chara.DrawBalloon(sb, now); _balloon.Draw(sb, _a, CenterPos, now); sb.End();
        if (_endAt >= 0) { Gfx.Begin(sb); _a.Ending.Draw(sb, _ending, _top, now - _endAt); sb.End(); }
        void Sparks() { Gfx.Begin(sb, additive: true); _flying.DrawSparks(sb, _a, now); sb.End(); }
    }

    private void DrawNote(SpriteBatch sb, Note n, double t, double now)
    {
        float x = JudgeX + Dist(n.Time, t, n.Bpm, n.Scroll), y = _top + JudgeY; if (_training && !n.IsHit && Long.Of(n).Hidden) return;
        if (n.IsHit) { if (Judge.Visible(n)) { Img(sb, n.Type - 1, x, y); Se(sb, n.Se, x); } return; }
        if (n.Type is 7 or 9)                       // 風船: 判定枠まで来たら、終わりまで、そこで止まる。割れなければ、そのあと流れていく
        {
            if (n.Type == 9 && t >= n.Time) return;       // くすだまは、判定枠に来たら、大きな玉にかわる
            var s = Long.Of(n); if (s.Popped || s.Hits > 0) return;       // 叩き始めたら、音符は消えて、ふくらむ風船にかわる
            if (t >= n.Time) x = JudgeX + (t < n.End ? 0 : Dist(n.End, t, n.Bpm, n.Scroll));
            if (n.Type == 7) Tail(sb, x + BalloonTail, y, now);
            Img(sb, n.Type == 7 ? 10 : 12, x, y); Se(sb, n.Se, x);
            return;
        }
        var red = Color.Lerp(Color.White, RollRed, Long.Red(n, t));       // 叩くほど、頭のほかが赤くなる
        int k = n.Type == 5 ? 4 : 7;                // 連打: 頭 k / 中 k+1 / 終わり k+2
        float xe = JudgeX + Dist(n.End, t, n.Bpm, n.EndScroll), a = x + 97.5f, b = xe + 97.5f;
        if (Math.Max(a, b) < 300 || Math.Min(a, b) > 2020) return;
        if (!_doron && _a.Notes[k + 1] is { } mid && b > a)
        {
            int l = (int)Math.Round(Math.Max(a, 300)), r = (int)Math.Round(Math.Min(b, 2020));
            if (r > l) sb.Draw(mid, new Rectangle(l, (int)y, r - l, mid.Height), red);
        }
        Img(sb, k + 2, (float)Math.Round(b), y, red); Img(sb, k, x, y);

        float end = b + (n.Type == 5 ? SeRollCap : SeBigRollCap) - SeRollEndRight - SeX;        // 「連打ーーーっ!!」
        int s0 = (int)Math.Round(Math.Max(x + SeX + SeRollStart, 300)), s1 = (int)Math.Round(Math.Min(end + SeX + SeRollEnd, 2020));
        if (s1 > s0 && _a.SeLine is { } line) sb.Draw(line, new Rectangle(s0, (int)(_top + SeY), s1 - s0, line.Height), Color.White);
        Se(sb, SeNotes.RollEnd, (float)Math.Round(end)); Se(sb, n.Se, x);
    }

    // 音符の下の文字。x = 音符の絵の左
    private void Se(SpriteBatch sb, int no, float x) { if (x is > 200 and < 1925 && _a.Se[no] is { } tex) sb.Draw(tex, new Vector2(x + SeX, _top + SeY), Color.White); }

    private static readonly Color RollRed = new(255, 70, 0);      // 仮

    // 風船の後ろ側: 左の端はそのままで、横に縮んで戻る (BalloonAnime.aup2。21 コマ止まり、8 コマで 0.8 倍、8 コマで戻る)
    private void Tail(SpriteBatch sb, float x, float y, double now)
    {
        double f = now * 60 % 37; float w = f < 21 ? 1 : f < 29 ? 1 - 0.2f * (float)((f - 21) / 8) : 0.8f + 0.2f * (float)((f - 29) / 8);
        if (!_doron && x is > 200 and < 1925 && _a.Notes[_mouth * 13 + 11] is { } tex) sb.Draw(tex, new Vector2(x, y), null, Color.White, 0, Vector2.Zero, new Vector2(w, 1), SpriteEffects.None, 0);
    }

    private void Img(SpriteBatch sb, int no, float x, float y, Color? color = null) { if (!_doron && x is > 200 and < 1925 && _a.Notes[_mouth * 13 + no] is { } tex) sb.Draw(tex, new Vector2(x, y), color ?? Color.White); }
}
