using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MonoTaiko;

/// <summary>
/// 曲検索 (F3) に打った文字を、条件 (★・コース・ジャンル・王冠・スコアランク・点数) と曲名に分けたもの。
///   Level=10 &amp;&amp; Course=Oni*Ura &amp;&amp; Genre=Namco  /  ★10 おに 裏 ナムコ  /  ★8-10 "おに"  /  Crown=Clear &amp;&amp; Scorerank=miyabi_pink  /  Score=800000-900000
/// すき間と &amp;&amp; は「どちらも」、* は「どちらか」。" " で囲むと、曲名として探す。
/// 「おに」「ナムコ」などの言葉だけのときは、曲名として探す (★ か = の条件が、1 つでもあるときだけ、条件になる)。
/// </summary>
public sealed class SongQuery
{
    private static readonly string[] CourseNames = { "かんたん", "ふつう", "むずかしい", "おに", "裏" };
    private static readonly string[][] Courses =
    {
        new[] { "easy", "かんたん", "簡単" }, new[] { "normal", "ふつう", "普通" }, new[] { "hard", "むずかしい", "難しい" }, new[] { "oni", "おに", "鬼" }, new[] { "ura", "うら", "裏", "edit" },
    };
    // 並びは、SongLibrary.GenreNumber の 1〜8
    private static readonly string[][] Genres =
    {
        new[] { "pops", "ぽっぷす", "j-pop", "jpop" }, new[] { "kids", "きっず", "どうよう" }, new[] { "anime", "あにめ" }, new[] { "vocaloid", "ぼーかろいど", "ぼかろ" },
        new[] { "game", "げーむ", "げーむみゅーじっく" }, new[] { "variety", "ばらえてぃ" }, new[] { "namco", "なむこ", "なむこおりじなる", "なむおり" }, new[] { "classic", "classical", "くらしっく" },
    };
    private static readonly string[] All = { "all", "ぜんぶ", "全部", "すべて", "全て" };       // Course=All など: しぼりこまない
    // 番号は、PlayRecords.Crown と同じ
    private static readonly (string[] Names, int Min, int Max)[] Crowns =
    {
        (new[] { "none", "なし", "みくりあ", "未くりあ" }, 0, 0), (new[] { "clear", "silver", "くりあ", "銀" }, 1, 1), (new[] { "fullcombo", "fc", "gold", "ふるこんぼ", "金" }, 2, 2), (new[] { "donderfulcombo", "dfc", "rainbow", "どんだふるこんぼ", "全良", "虹" }, 3, 3),
    };
    // 番号は、ScoreRankView.RankOf と同じ (-1 = なし)。_ や かっこ は、あってもなくてもいい
    private static readonly (string[] Names, int Min, int Max)[] Ranks =
    {
        (new[] { "none", "なし" }, -1, -1), (new[] { "iki", "粋" }, 0, 2), (new[] { "miyabi", "雅" }, 3, 5), (new[] { "kiwami", "極" }, 6, 6),
        (new[] { "ikiwhite", "粋白" }, 0, 0), (new[] { "ikibronze", "粋銅" }, 1, 1), (new[] { "ikisilver", "粋銀" }, 2, 2), (new[] { "miyabigold", "雅金" }, 3, 3), (new[] { "miyabipink", "雅桃", "雅ぴんく" }, 4, 4), (new[] { "miyabipurple", "雅紫" }, 5, 5),
    };
    private const RegexOptions Opt = RegexOptions.CultureInvariant;
    private static readonly Regex Spaces = new(@"\s*(>=|<=|==|=|>|<|\*|\|)\s*", Opt), KeyTerm = new(@"^(level|lv|★|☆|星|れべる|course|こーす|genre|じゃんる|crown|王冠|scorerank|rank|すこあらんく|らんく|score|すこあ|点数)(>=|<=|==|=|>|<)(.*)$", Opt),
        StarTerm = new(@"^(?:level|lv|★|☆|星)(\d.*)$", Opt), Points = new(@"^(\d{1,7})(万?)(?:([-~〜ー])(?:(\d{1,7})(万?))?)?点?$", Opt), Range = new(@"^(\d{1,3})(?:(\+)|[-~〜ー](\d{0,3}))?$", Opt);

    private readonly List<(int Min, int Max)[]> _levels = new(), _crowns = new(), _ranks = new(), _scores = new(); private readonly HashSet<int> _courses = new(), _genres = new(); private readonly List<string> _folders = new();
    private bool _never, _allGenres;
    /// <summary>曲名として探す文字 (まだ、そのまま)。</summary>
    public string Title { get; private set; } = "";
    /// <summary>★・コース・ジャンルの条件が、1 つでもあるか。</summary>
    public bool HasFilter => _never || _allGenres || _levels.Count + _crowns.Count + _ranks.Count + _scores.Count > 0 || _courses.Count > 0 || _genres.Count > 0 || _folders.Count > 0;

    public SongQuery(string text)
    {
        var words = new List<(string Raw, string Key, bool Quoted)>(); var part = text.Normalize(NormalizationForm.FormKC).Replace('“', '"').Replace('”', '"').Split('"');
        for (int i = 0; i < part.Length; i++)
            if (i % 2 == 1) words.Add((part[i], "", true));
            else foreach (var w in Spaces.Replace(part[i].Replace("&&", " "), "$1").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) words.Add((w, Fold(w), false));

        bool explicitTerm = words.Any(w => !w.Quoted && (KeyTerm.IsMatch(w.Key) || StarTerm.IsMatch(w.Key))); var title = new List<string>();
        foreach (var (raw, key, quoted) in words)
        {
            if (quoted) { title.Add(raw); continue; }
            if (KeyTerm.Match(key) is { Success: true } m) { Add(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value); continue; }
            if (StarTerm.Match(key) is { Success: true } s && Range.IsMatch(s.Groups[1].Value)) { AddLevel("=", s.Groups[1].Value); continue; }
            if (explicitTerm && Array.FindIndex(Courses, x => x.Contains(key)) is >= 0 and var c) { _courses.Add(c); continue; }
            if (explicitTerm && Array.FindIndex(Genres, x => x.Contains(key)) is >= 0 and var g) { _genres.Add(g + 1); continue; }
            title.Add(raw);
        }
        Title = string.Join(" ", title);
    }

    // 大文字 → 小文字、カタカナ → ひらがな
    private static string Fold(string s) { var b = new StringBuilder(); foreach (char c in s.ToLowerInvariant()) b.Append(c is >= 'ァ' and <= 'ヶ' ? (char)(c - 0x60) : c); return b.ToString(); }

    private void Add(string key, string op, string value)
    {
        if (value.Length == 0) return;       // まだ打っているとちゅう
        if (key is "score" or "すこあ" or "点数") { AddScore(op, value); return; }
        if (key is "crown" or "王冠") { AddNamed(_crowns, Crowns, op, value); return; }
        if (key.EndsWith("rank", StringComparison.Ordinal) || key.EndsWith("らんく", StringComparison.Ordinal)) { AddNamed(_ranks, Ranks, op, value); return; }
        bool course = key is "course" or "こーす";
        if (!course && key is not ("genre" or "じゃんる")) { AddLevel(op, value); return; }
        if (op is not ("=" or "==")) { _never = true; return; }
        foreach (var v in value.Split(new[] { '*', '|', ',', '、' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (All.Contains(v)) { if (course) _courses.UnionWith(Enumerable.Range(0, 5)); else _allGenres = true; continue; }
            var table = course ? Courses : Genres; int n = Array.FindIndex(table, x => x.Contains(v)); if (n < 0) n = Array.FindIndex(table, x => x.Any(y => y.StartsWith(v, StringComparison.Ordinal)));       // とちゅうまででもいい
            if (n >= 0) { if (course) _courses.Add(n); else _genres.Add(n + 1); } else if (course) _never = true; else _folders.Add(v);       // 知らないジャンルは、フォルダの名前から探す
        }
    }

    // 名前のついた番号 (王冠・ランク)。「雅」のように幅のあるものは、>= なら下の端から、> なら上の端より上
    private void AddNamed(List<(int, int)[]> to, (string[] Names, int Min, int Max)[] table, string op, string value)
    {
        var l = new List<(int, int)>();
        foreach (var x in value.Split(new[] { '*', '|', ',', '、' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (All.Contains(x)) { l.Add((-1, 999)); continue; }
            string v = string.Concat(x.Where(c => c is not ('_' or '-' or '(' or ')'))); if (v.Length == 0) continue;
            int n = Array.FindIndex(table, t => t.Names.Contains(v)); if (n < 0) n = Array.FindIndex(table, t => t.Names.Any(y => y.StartsWith(v, StringComparison.Ordinal)));
            if (n < 0) { _never = true; return; }
            var (_, a, b) = table[n]; l.Add(op switch { ">=" => (a, 999), ">" => (b + 1, 999), "<=" => (-1, b), "<" => (-1, a - 1), _ => (a, b) });
        }
        if (l.Count > 0) to.Add(l.ToArray());
    }

    // 点数。800,000 や 80万 でもいい。記録のない譜面 (0 点) は、Score=0 か、0 からの範囲のときだけ (仮)
    private void AddScore(string op, string value)
    {
        var l = new List<(int, int)>(); static int N(Group n, Group man) => int.Parse(n.Value) * (man.Length > 0 ? 100 : 1) * (man.Length > 0 ? 100 : 1);
        foreach (var x in value.Split(new[] { '*', '|' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (All.Contains(x)) { l.Add((0, int.MaxValue)); continue; }
            if (Points.Match(x.Replace(",", "")) is not { Success: true } m) { _never = true; return; }
            bool range = m.Groups[3].Success, end = m.Groups[4].Success; if (m.Groups[2].Length > 0 && m.Groups[1].Length > 3 || m.Groups[5].Length > 0 && m.Groups[4].Length > 3) { _never = true; return; }
            int b = end ? N(m.Groups[4], m.Groups[5]) : 0, a = int.Parse(m.Groups[1].Value) * (m.Groups[2].Length > 0 || end && m.Groups[5].Length > 0 && m.Groups[1].Length <= 3 ? 10_000 : 1);       // 80-90万 = 80万-90万
            if (!range) b = a; else if (!end) b = int.MaxValue;
            l.Add(op switch { ">=" => (a, int.MaxValue), ">" => (a + 1, int.MaxValue), "<=" => (1, b), "<" => (1, a - 1), _ => (Math.Min(a, b), Math.Max(a, b)) });
        }
        if (l.Count > 0) _scores.Add(l.ToArray());
    }

    private void AddLevel(string op, string value)
    {
        var l = new List<(int, int)>();
        foreach (var v in value.Split(new[] { '*', '|', ',', '、' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (All.Contains(v)) { l.Add((1, 999)); continue; }
            if (Range.Match(v) is not { Success: true } m) { _never = true; return; }
            int a = int.Parse(m.Groups[1].Value); bool plus = m.Groups[2].Success, range = m.Groups[3].Success; int b = range ? int.TryParse(m.Groups[3].Value, out int e) ? e : 999 : a;
            if (plus) { a++; b = 999; }       // 10+ = 11 から上 (選曲画面の書き方と同じ)
            l.Add(op switch { ">=" => (a, 999), ">" => (a + 1, 999), "<=" => (1, b), "<" => (1, a - 1), _ => (Math.Min(a, b), Math.Max(a, b)) });
        }
        if (l.Count > 0) _levels.Add(l.ToArray());
    }

    /// <summary>条件に当てはまる譜面のうち、いちばん上のコース (0〜4) と、その点数。当てはまらなければ -1。★・コース・王冠・ランク・点数は、同じ 1 つの譜面で見る。</summary>
    /// <param name="records">コース → 遊んでいる人ごとの、王冠とランクと点数。2 人のときは、どちらか 1 人が当てはまればいい (仮)。</param>
    public (int Course, int Score) Match(int[] levels, string genre, string folder, Func<int, (int Crown, int Rank, int Score)[]> records)
    {
        if (_never) return (-1, 0);
        if (!_allGenres && _genres.Count + _folders.Count > 0)
        {
            string no = SongLibrary.GenreNumber(genre.Length > 0 ? genre : folder), name = Fold(folder.Normalize(NormalizationForm.FormKC));
            if (!(int.TryParse(no, out int g) && _genres.Contains(g)) && !_folders.Any(f => name.Contains(f, StringComparison.Ordinal))) return (-1, 0);
        }
        bool rec = _crowns.Count + _ranks.Count + _scores.Count > 0;
        for (int c = Math.Min(levels.Length, 5) - 1; c >= 0; c--)
        {
            if (levels[c] <= 0 || _courses.Count > 0 && !_courses.Contains(c) || !In(_levels, levels[c])) continue;
            if (!rec) return (c, 0);
            foreach (var r in records(c)) if (In(_crowns, r.Crown) && In(_ranks, r.Rank) && In(_scores, r.Score)) return (c, r.Score);
        }
        return (-1, 0);
    }
    private static bool In(List<(int Min, int Max)[]> all, int v) => all.TrueForAll(any => Array.Exists(any, r => v >= r.Min && v <= r.Max));

    /// <summary>一覧に出す、当てはまった譜面 (「おに★10」。点数の条件があれば、点数も)。ジャンルのほかの条件がなければ、出さない。</summary>
    public string Label(int[] levels, int course, int score) => course < 0 || _levels.Count + _courses.Count + _crowns.Count + _ranks.Count + _scores.Count == 0 ? "" : $"{CourseNames[course]}★{(levels[course] > 10 ? "10+" : levels[course].ToString())}{(_scores.Count > 0 && score > 0 ? "  " + score : "")}";
}
