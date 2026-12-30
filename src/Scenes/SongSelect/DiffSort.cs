using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 「むずかしさからえらぶ」の板。フチ = 値を変える / 面 = 次の行へ。いちばん下の行で面を叩くと、条件に合う曲だけのリストを開く。
/// 画像は 02.songselect/diff_sort。場所とフェードは、参考の画像から測ったもの。
/// </summary>
public sealed class DiffSort : IDisposable
{
    private static readonly string[] Labels = { "むずかしさ", "★の数", "表示順" }, Courses = { "すべて", "かんたん", "ふつう", "むずかしい", "おに", "おに" };       // 最後は裏 (名前は「おに」のまま、絵が紫)
    private static readonly string[] Orders = { "いつもどおり", "未クリア優先", "未フルコンボ優先", "未ドンダフルコンボ優先" };       // 王冠が 1 (銀)・2 (金)・3 (虹) より下の曲が先
    private const int Rows = 3, Over = 11;                            // Over: ★10 より上は、まとめて「10+」(その曲があるときだけ)

    private const double FadeSec = 10 / 60.0;                         // 出るとき・消えるとき
    private const float RowCy = 410.5f, RowPitch = 141, LabelCx = 556, ValueCx = 1125, NumberRight = 9, TextUp = -3, ValueMaxW = 480;
    private static readonly Vector2 Box = new(341, -89), Value = new(728, -52), ArrowL = new(761, -27.5f), ArrowR = new(1437, -27.5f), Icon = new(822, -47), Guide = new(778, 779);
    private const float TitleX = 411, TitleCy = 287, CountRight = 1452;
    private const float Push = 12; private const double PushSec = 10 / 60.0;       // 押した側の矢印が、同じ速さで、外へ動いて、もどる (参考の連番から)
    /// <summary>矢印を押してから s 秒後の、外へのずれ (演奏オプションの板でも使う)。</summary>
    public static float Pushed(double s) => Push * (float)Math.Max(0, 1 - Math.Abs(2 * s / PushSec - 1));
    private static readonly Color TitleEdge = new(0x69, 0x1C, 0x2F);

    private readonly Texture2D? _back, _box, _value; private readonly Texture2D?[] _arrow = new Texture2D?[2], _icon = new Texture2D?[5];
    private readonly Task<List<SongLibrary.SongInfo>> _all = Task.Run(() => SongLibrary.LoadFolders().SelectMany(f => SongLibrary.LoadSongs(f.Dir)).ToList());       // 開く前に、うしろで読んでおく
    private readonly Texture2D? _board, _boardNum, _boardStar; private readonly Texture2D?[] _level = new Texture2D?[Over + 1];       // 左の ScorePanel のかわりに出す板
    private readonly int[]?[] _stat = new int[]?[2]; private readonly PlayRecords?[] _statOf = new PlayRecords?[2]; private (int, int) _statKey = (-1, -1);
    private int _course = -1, _star = 1, _order, _row, _count; private double _openAt = -1, _closeAt = -1; private readonly double[] _pushAt = { -10, -10 };

    public DiffSort(GraphicsDevice gd, string dir)
    {
        Texture2D? T(params string[] n) { var p = Path.Combine(dir, Path.Combine(n)) + ".png"; return Skin.Exists(p) ? Gfx.LoadTexture(gd, p) : null; }
        _back = T("board"); _box = T("box_highlight"); _value = T("box");
        _arrow[0] = T("arrow", "left"); _arrow[1] = T("arrow", "right");
        _board = T("..", "ScorePanel_diff_sort"); _boardNum = T("stat_num"); _boardStar = T("level", "star");
        for (int i = 1; i <= Over; i++) _level[i] = T("level", i >= Over ? "10+" : i.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < 5; i++) _icon[i] = T("diff", i.ToString(CultureInfo.InvariantCulture));
    }

    public bool HasBoard => _board != null && _course >= 0;       // 「すべて」の板の絵はないので、そのときは、いつもの板のまま (仮)
    /// <summary>0〜4 = かんたん〜裏、-1 = すべて。</summary>
    public int Course => _course;

    /// <summary>この側の、王冠の板。いまのむずかしさと★の曲の、王冠の数と曲数 (1 つの譜面は、いちばん良い王冠だけに数える。仮)。</summary>
    public void DrawBoard(SpriteBatch sb, int side, float turn)
    {
        var (course, star) = _statKey;       // 「すべて」にして裏返っている途中は、前の板のまま
        if (_board != null && course >= 0) ScoreBoardView.DrawSort(sb, _board, _boardNum, _boardStar, _level[star], side == 1, course, _stat[side] ?? new int[4], turn);
    }

    /// <summary>板の数字を、いまの条件と記録に合わせる (変わったときだけ、数え直す)。</summary>
    public void Count(PlayRecords?[] rec)
    {
        if (_course < 0 || !_all.IsCompletedSuccessfully) return;
        bool moved = _statKey != (_course, _star); _statKey = (_course, _star);
        for (int s = 0; s < 2; s++)
        {
            if (!moved && _stat[s] != null && ReferenceEquals(_statOf[s], rec[s])) continue;
            var n = new int[4]; _statOf[s] = rec[s]; _stat[s] = n;
            foreach (var m in Matches()) { n[3]++; if (rec[s]?.Crown(m.File, _course) is > 0 and var c) n[c - 1]++; }
        }
    }

    public bool Visible(double now) => _openAt >= 0 && (_closeAt < 0 || now - _closeAt < FadeSec);
    public int SongCount => _count;

    public void Open(double now) { _openAt = now; _closeAt = -1; _row = 0; _count = Matches().Count(); }
    public void Close(double now) { if (_closeAt < 0) _closeAt = now; }

    public void Change(int dir, double now)
    {
        _pushAt[dir < 0 ? 0 : 1] = now;
        switch (_row)
        {
            case 0: _course = Turn(_course + 1, dir, Courses.Length) - 1; break;
            case 1: int max = _all.Result.Exists(s => Array.Exists(s.Levels, v => v >= Over)) ? Over : 10; _star = Turn(_star - 1, dir, max) + 1; break;
            case 2: _order = Turn(_order, dir, Orders.Length); return;
        }
        _count = Matches().Count();

        static int Turn(int v, int d, int n) => ((v + d) % n + n) % n;       // 端まで行くと、反対の端へ (仮)
    }

    /// <summary>次の行へ。いちばん下なら true (曲があれば、開く。なければ、いちばん上の行にもどる。仮)。</summary>
    public bool Next()
    {
        if (++_row < Rows) return false;
        _row = _count > 0 ? Rows - 1 : 0;
        return _count > 0;
    }

    private IEnumerable<SongLibrary.SongInfo> Matches() => _all.Result.Where(s => !Rewards.Hides(s) && Charts(s).Any());
    // この曲の、条件に合うコース (「すべて」なら、どのコースでもよい。いくつ合っても、曲は 1 曲と数える。仮)
    private IEnumerable<int> Charts(SongLibrary.SongInfo s)
        => Enumerable.Range(0, 5).Where(c => (_course < 0 || c == _course) && (_star >= Over ? s.Levels[c] >= Over : s.Levels[c] == _star));

    /// <summary>条件に合う曲。「優先」は、まだの曲を前に出す (その中の順は、いつもどおり)。</summary>
    public List<SongLibrary.SongInfo> Songs(PlayRecords? rec)
        => rec == null || _order == 0 ? Matches().ToList() : Matches().OrderBy(s => Charts(s).All(c => rec.Crown(s.File, c) >= _order) ? 1 : 0).ToList();

    public void Draw(GameContext ctx, double now)
    {
        if (!Visible(now)) return;
        var sb = ctx.Sb;
        if (_back != null) sb.Draw(_back, Vector2.Zero, Color.White);
        Text(ctx, "むずかしさからえらぶ", 52, new Vector2(TitleX, TitleCy), 0, TitleEdge, 7);
        Text(ctx, _count.ToString(CultureInfo.InvariantCulture) + " 曲", 48, new Vector2(CountRight, TitleCy), 1, Color.Black, 5);
        for (int r = 0; r < Rows; r++)
        {
            var at = new Vector2(0, RowCy + RowPitch * r);
            if (r == _row)
            {
                if (_box != null) sb.Draw(_box, at + Box, Color.White);
                if (_value != null) sb.Draw(_value, at + Value, Color.White);
            }
            for (int i = 0; i < 2; i++)
                if (_arrow[i] is { } a) sb.Draw(a, at + (i == 0 ? ArrowL : ArrowR) + new Vector2(r == _row ? (i == 0 ? -1 : 1) * Pushed(now - _pushAt[i]) : 0, 0), Color.White);
            if (r == 0 && _course >= 0 && _icon[_course] is { } ic) sb.Draw(ic, at + Icon, Color.White);
            Text(ctx, Labels[r], 41, at + new Vector2(LabelCx, TextUp), 0.5f, Color.Black, 5);
            Text(ctx, r switch { 0 => Courses[_course + 1], 1 => _star >= Over ? "10+" : _star.ToString(CultureInfo.InvariantCulture), _ => Orders[_order] }, 41, at + new Vector2(ValueCx + (r == 1 ? NumberRight : 0), TextUp), 0.5f, Color.Black, 5);
        }
        DiffSelect.DrawGuide(ctx, Guide, now - _openAt);
    }
    /// <summary>板の濃さ (重なりが透けないように、1 枚の絵にしてから、うすくする)。</summary>
    public float Alpha(double now) => (float)Math.Clamp(_closeAt >= 0 ? 1 - (now - _closeAt) / FadeSec : (now - _openAt) / FadeSec, 0, 1);

    private static void Text(GameContext ctx, string s, int size, Vector2 at, float ax, Color edge, float w)
    {
        var f = ctx.Fonts.Get(FontRole.Main, size); var m = TextDraw.MeasureSpaced(f, s, FontRole.Main);
        int size0 = size;
        while (ax == 0.5f && m.X > ValueMaxW && size > 16) { size -= 2; f = ctx.Fonts.Get(FontRole.Main, size); m = TextDraw.MeasureSpaced(f, s, FontRole.Main); }
        TextDraw.OutlinedSpaced(ctx.Sb, f, FontRole.Main, s, new Vector2(MathF.Round(at.X - m.X * ax), MathF.Round(at.Y - m.Y / 2)), Color.White, edge, w * size / size0);
    }

    public void Dispose() { _board?.Dispose(); _boardNum?.Dispose(); _boardStar?.Dispose(); foreach (var t in _level) t?.Dispose(); _back?.Dispose(); _box?.Dispose(); _value?.Dispose(); foreach (var t in _arrow) t?.Dispose(); foreach (var t in _icon) t?.Dispose(); }
}
