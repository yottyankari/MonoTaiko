using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>1 曲終わったときにもらったもの (リザルトで見せる)。</summary>
/// <param name="Titles">はじめてもらった称号。Crown = 0 クリア / 1 フルコンボ / 2 ドンダフルコンボ。</param>
/// <param name="Medal">どんメダル。店の商品を全部持っている人は null。</param>
public sealed record RewardInfo(List<(int Crown, string Title)> Titles, MedalGain? Medal);
/// <param name="Season">季節 (DonMedal の Key)。Full = 増える前から、残りの商品を全部もらえる枚数があった。Complete = いま、その枚数になった。</param>
public sealed record MedalGain(string Season, string Name, int From, int To, bool Full, bool Complete);

/// <summary>
/// どんメダル・店で手に入れた曲・もらった称号。Saves/{カード番号}/Rewards.json。ゲストには、ない。
/// 店の商品 = .tja に LOCK:枚数 と書いてある曲 (LOCK:60,Fall のように、季節も書ける)。だれも持っていない間は、ふつうのフォルダには出ない。
/// 称号は .tja の COURSE: の後に、REWARD_CLEAR: / REWARD_FULLCOMBO: / REWARD_DONDERFUL: で書く。
/// </summary>
public sealed class Rewards
{
    public const int PerPlay = 5;       // 1 回のプレイ (3 曲など) でもらえる枚数。最後の曲のリザルトで足す。成績に関係なく、いつも同じ (ユーザーの指定)
    public Dictionary<string, int> Medals { get; set; } = new();
    public List<string> Songs { get; set; } = new();
    public List<string> Titles { get; set; } = new();

    // ---- 読み書き。何度も見るので、覚えておく ----
    private static readonly Dictionary<int, Rewards?> _cache = new();
    /// <summary>覚えているものを捨てて、次に見るときに読み直す。</summary>
    public static void Reload() => _cache.Clear();
    private static string PathOf(int card) => Path.Combine(Favorites.SavesDir(card), "Rewards.json");
    /// <summary>ファイルがなければ空。読めなければ null (上書きしない)。</summary>
    public static Rewards? Of(int card)
    {
        if (card <= 0) return null;
        if (_cache.TryGetValue(card, out var r)) return r;
        string p = PathOf(card);
        try
        {
            r = File.Exists(p) ? JsonSerializer.Deserialize<Rewards>(File.ReadAllText(p)) ?? new() : new();
            r.Medals ??= new(); r.Songs ??= new(); r.Titles ??= new();
        }
        catch (Exception e) { Console.WriteLine($"[reward] {p} を読めませんでした ({e.Message})"); r = null; }
        return _cache[card] = r;
    }
    private bool Save(int card)
    {
        try
        {
            string p = PathOf(card), tmp = p + ".tmp"; Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            File.Move(tmp, p, true); return true;
        }
        catch (Exception e) { Console.WriteLine($"[reward] 保存できませんでした ({e.Message})"); _cache.Remove(card); return false; }
    }
    private static int CardOf(int side) => PlayerSession.Sides[side] is { Card: true } i ? i.CardNo : 0;

    // ---- 店 ----
    private bool Has(string tja) => BestScores.Key(tja) is { } k && Songs.Contains(k, StringComparer.OrdinalIgnoreCase);
    /// <summary>まだ手に入れていない曲か。2 人なら、どちらかが持っていれば遊べる (仮)。</summary>
    public static bool Locked(int price, string? tja) => price > 0 && tja != null && Of(CardOf(0))?.Has(tja) != true && Of(CardOf(1))?.Has(tja) != true;
    /// <summary>ふつうのフォルダ・検索などに出さない曲か。</summary>
    public static bool Hides(SongLibrary.SongInfo s) => Locked(s.Price, s.File);
    /// <summary>この季節の商品 (songs の並び順)。</summary>
    public static List<SongLibrary.SongInfo> Goods(string season) => SongLibrary.LoadFolders().SelectMany(f => SongLibrary.Songs(f.Dir)).Where(s => s.Price > 0 && (s.Season.Length == 0 || s.Season == season)).ToList();
    public static int Count(int side, string season) => Of(CardOf(side)) is { } r ? r.Medals.GetValueOrDefault(season) : 0;
    /// <summary>メダルを払って、曲をもらう。足りないか、保存できなければ false (何も減らない)。</summary>
    public static bool Buy(int side, string season, string tja, int price)
    {
        int card = CardOf(side); if (Of(card) is not { } r || BestScores.Key(tja) is not { } k || r.Has(tja) || r.Medals.GetValueOrDefault(season) < price) return false;
        r.Medals[season] = r.Medals.GetValueOrDefault(season) - price; r.Songs.Add(k);
        bool ok = r.Save(card); Console.WriteLine($"[reward] カード{card} {k} を {price} 枚で → {ok} のこり {r.Medals[season]}"); return ok;
    }

    // ---- 1 曲終わったとき ----
    /// <param name="crown">0 クリア / 1 フルコンボ / 2 ドンダフルコンボ / -1 なし。</param>
    /// <param name="titles">称号をもらえる遊びかたか (相手から借りた曲や、AI バトルでは、メダルだけ)。</param>
    /// <param name="last">プレイの最後の曲か。どんメダルは、最後の曲でだけもらえる。</param>
    public static RewardInfo? Award(int side, string tja, int course, int crown, bool titles, bool last)
    {
        int card = CardOf(side); if (Of(card) is not { } r) return null;
        var got = new List<(int, string)>();
        // 一度に何個ももらえるときは、ドンダフルコンボ → フルコンボ → クリアの順に見せる (ユーザーの指定)
        if (titles) for (int c = crown; c >= 0; c--) if (TitlesOf(tja, course)[c] is { Length: > 0 } t && !r.Titles.Contains(t)) { r.Titles.Add(t); got.Add((c, t)); }
        var (season, name) = DonMedal.Current; MedalGain? medal = null;
        int need = !last ? 0 : Goods(season).Where(s => !r.Has(s.File)).Sum(s => s.Price);       // 残りの商品を、全部もらうのに要る枚数
        if (need > 0)
        {
            int from = r.Medals.GetValueOrDefault(season), to = Math.Min(DonMedal.Max, from + PerPlay); r.Medals[season] = to;
            medal = new MedalGain(season, name, from, to, from >= need, from < need && to >= need);
        }
        if (got.Count == 0 && medal == null) return null;
        return r.Save(card) ? new RewardInfo(got, medal) : null;
    }

    /// <summary>この譜面でもらえる称号 [クリア, フルコンボ, ドンダフルコンボ]。書いていなければ ""。</summary>
    private static string[] TitlesOf(string tja, int course)
    {
        var r = new[] { "", "", "" }; int cur = 3;
        try
        {
            foreach (var raw in SongLibrary.ReadText(tja).Split('\n'))
            {
                var line = raw.Trim(); int c = line.IndexOf(':'); if (c < 0 || line[0] is '#' or '/') continue;
                string key = line[..c].Trim().ToUpperInvariant(), val = line[(c + 1)..].Trim();
                if (key == "COURSE") cur = SongLibrary.CourseIndex(val, cur);
                else if (cur == course && key switch { "REWARD_CLEAR" => 0, "REWARD_FULLCOMBO" => 1, "REWARD_DONDERFUL" => 2, _ => -1 } is >= 0 and var i) r[i] = val;
            }
        }
        catch (Exception e) { Console.WriteLine($"[reward] {tja} を読めませんでした ({e.Message})"); }
        return r;
    }

    /// <summary>開発用: MT_REWARD="0:称号|2:称号|M:15,20,1" (M = 前の枚数, 後の枚数, 1 でコンプリート / 2 で前から足りている)。</summary>
    public static RewardInfo? Dev()
    {
        if (Environment.GetEnvironmentVariable("MT_REWARD") is not { Length: > 0 } s) return null;
        var t = new List<(int, string)>(); MedalGain? m = null;
        foreach (var p in s.Split('|')) if (p[0] == 'M') { var v = p[2..].Split(',').Select(int.Parse).ToArray(); m = new(DonMedal.Current.Key, DonMedal.Current.Name, v[0], v[1], v[2] == 2, v[2] == 1); } else t.Add((p[0] - '0', p[2..]));
        return new RewardInfo(t, m);
    }
}
