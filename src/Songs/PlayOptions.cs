using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace MonoTaiko;

/// <summary>演奏オプション (1 人分)。1 曲終わるごとに、もとにもどる (段位道場は、3 曲終わるまで)。</summary>
public sealed class PlayOptions
{
    /// <summary>はやさの段階。</summary>
    public static readonly double[] Speeds = { 1.0, 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 1.7, 1.8, 1.9, 2.0, 2.5, 3.0, 3.5, 4.0 };
    public int SpeedNo;
    public bool Doron, Abekobe, NoVoice;
    /// <summary>演奏スキップ。1 人のときだけ (使っていない側の太鼓で、操作するので)。</summary>
    public bool Skip;
    /// <summary>0 なし / 1 きまぐれ / 2 でたらめ。</summary>
    public int Random;
    /// <summary>音色 (sounds/Taiko/{番号})。</summary>
    public int Tone;
    /// <summary>音符位置調整: する (AdjustOn) のとき、音符・小節線・下の文字の、見える位置だけをずらす (判定枠と、判定の時刻は、そのまま)。-5 (左5) 〜 +5 (右5)。1 曲ごとにはもどらず、Entry から入りなおすと、もどる。</summary>
    public int NoteAdjust; public bool AdjustOn;
    /// <summary>1 段のずれ (秒)。左5 と 右5 が並んでいる画面の録画で、同じ音符の間が、速さ 1421 px/秒で 28.4px、720 px/秒で 14.2px = どちらも 20.0 ミリ秒 (10 段分)。</summary>
    public const double NoteAdjustSec = 0.002; public const int NoteAdjustMax = 5;
    public double NoteShift => AdjustOn ? NoteAdjust * NoteAdjustSec : 0;
    // ---- 特殊演奏オプション (難易度をえらぶ画面の「もどる」で、左のフチを 10 回)。1 曲ごとにはもどらず、Entry にもどると切れる ----
    /// <summary>オートプレイ。記録は残さない。</summary>
    public bool Auto;
    /// <summary>オートの連打の速さ (1 秒に何打か。仮)。</summary>
    public static readonly int[] RollRates = { 5, 10, 15, 20, 30, 60 };
    public int RollNo = 2; public double RollRate => RollRates[Math.Clamp(RollNo, 0, RollRates.Length - 1)];
    /// <summary>特訓モード。1 人のときだけ (使っていない側の太鼓で、操作するので)。記録は残さず、曲数も進まない。</summary>
    public bool Training;
    /// <summary>等速。BPM や #SCROLL が変わっても、音符と小節線が、ずっと同じ速さで流れる (はやさは、その上にかかる)。見た目だけなので、記録は残す (仮)。</summary>
    public bool Even;
    public void ResetSpecial() { Auto = Training = Even = false; RollNo = 2; }
    /// <summary>もとにもどす (音符位置調整と特殊演奏オプションは、そのまま)。</summary>
    public void Reset() { SpeedNo = Random = Tone = 0; Doron = Abekobe = NoVoice = Skip = false; }
    public PlayOptions Copy() => (PlayOptions)MemberwiseClone();
    public double Speed => Speeds[Math.Clamp(SpeedNo, 0, Speeds.Length - 1)];

    private const double Whimsy = 0.2, Mess = 0.5;       // きまぐれ・でたらめで、ドンとカッが入れ替わる割合 (仮)

    /// <summary>あべこべ・ランダム: 譜面のドンとカッを入れ替えて、下の文字を決め直す。</summary>
    /// <param name="rnd">並びを決めるくじ (LAN 対戦では、2 台で同じ並びにするため、同じ種のものを渡す)。</param>
    public void Apply(Chart c, Random? rnd = null)
    {
        if (!Abekobe && Random == 0) return;
        rnd ??= new Random(); double rate = Random switch { 1 => Whimsy, 2 => Mess, _ => 0 };
        foreach (var n in c.Notes) if (n.IsHit && Abekobe != rnd.NextDouble() < rate) n.Type = n.Type % 2 == 1 ? n.Type + 1 : n.Type - 1;
        SeNotes.Assign(c);
    }

    /// <summary>等速: その譜面の音符の、まん中の速さ (中央値。仮) に、ぜんぶそろえる。左から来る音符 (負の #SCROLL) も、右から来る。</summary>
    public static void MakeEven(Chart c)
    {
        var v = c.Notes.FindAll(n => n.IsHit).ConvertAll(n => n.Bpm * Math.Abs(n.Scroll)).FindAll(x => x > 0); if (v.Count == 0) return;
        v.Sort(); double mid = v[v.Count / 2];
        foreach (var n in c.Notes) { n.Bpm = n.EndBpm = mid; n.Scroll = n.EndScroll = 1; }
        for (int i = 0; i < c.Bars.Count; i++) c.Bars[i] = c.Bars[i] with { Bpm = mid, Scroll = 1 };
        if (Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1") Console.WriteLine($"[even] 速さ {v[0]:0.#}〜{v[^1]:0.#} → {mid:0.#}");
    }

    /// <summary>開発用: MT_OPT="はやさの番号,ドロン,あべこべ,ランダム,ボイスなし,音色,演奏スキップ,オート,音符位置調整,特訓モード,等速|2P の分" (例 "10,1,0,2,0,3|0,0,1,0,1,0")。なければ null。</summary>
    public static PlayOptions? Dev(int side)
    {
        if (Environment.GetEnvironmentVariable("MT_OPT")?.Split('|') is not { } a || a.Length <= side || a[side].Length == 0) return null;
        var v = Array.ConvertAll(a[side].Split(','), x => int.Parse(x, CultureInfo.InvariantCulture));
        int At(int i) => i < v.Length ? v[i] : 0;
        return new PlayOptions { SpeedNo = At(0), Doron = At(1) != 0, Abekobe = At(2) != 0, Random = At(3), NoVoice = At(4) != 0, Tone = At(5), Skip = At(6) != 0, Auto = At(7) != 0, NoteAdjust = At(8), AdjustOn = At(8) != 0, Training = At(9) != 0, Even = At(10) != 0 };
    }
}

/// <summary>音色 (sounds/Taiko/{番号}/dong.ogg と ka.ogg)。名前は、sounds/Taiko/Neiro.json ({"番号": "名前"})。なければ「音色 番号」。</summary>
public static class TaikoTone
{
    private static readonly Dictionary<int, (float[]? Dong, float[]? Ka)> _cache = new();
    private static string Dir(int no) => Path.Combine(Env.Default, "sounds", "Taiko", no.ToString(CultureInfo.InvariantCulture));
    /// <summary>0 から続いている番号の数 (少なくとも 1)。</summary>
    public static int Count { get; private set; } = CountDirs();
    private static int CountDirs() { int n = 0; while (Skin.Exists(Path.Combine(Dir(n), "dong.ogg"))) n++; return Math.Max(1, n); }
    public static void DropCache() { _cache.Clear(); Count = CountDirs(); _names = LoadNames(); }
    public static (float[]? Dong, float[]? Ka) Get(int no)
    {
        if (!_cache.TryGetValue(no, out var t)) _cache[no] = t = (Sfx.Load(Path.Combine(Dir(no), "dong.ogg")), Sfx.Load(Path.Combine(Dir(no), "ka.ogg")));
        return t;
    }
    private static Dictionary<string, string> _names = LoadNames();
    private static Dictionary<string, string> LoadNames()
    {
        string p = Path.Combine(Env.Default, "sounds", "Taiko", "Neiro.json");
        try { if (Skin.Exists(p)) return JsonSerializer.Deserialize<Dictionary<string, string>>(Skin.ReadAllText(p), new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) ?? new(); }
        catch (Exception e) { Console.WriteLine($"[tone] {p} を読めませんでした ({e.Message})"); }
        return new();
    }
    public static string Name(int no) => _names.TryGetValue(no.ToString(CultureInfo.InvariantCulture), out var s) && !string.IsNullOrWhiteSpace(s) ? s : no == 0 ? "太鼓" : $"音色 {no}";
}
