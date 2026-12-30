using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;

namespace MonoTaiko;

/// <summary>演奏中の声と、曲の終わりの音。sounds/ensogame のファイルを、裏で先に読んでおく。ファイルがなければ鳴らさない。</summary>
public sealed class EnsoSounds
{
    private readonly ConcurrentDictionary<string, float[]?> _loaded = new();

    /// <param name="sides">遊んでいる側 (0 = 1P)。</param>
    /// <param name="notes">いちばん多い音符の数。コンボの声は、届く分だけ読む。</param>
    public EnsoSounds(int[] sides, int notes) => Task.Run(() =>
    {
        Get(Kusudama);
        foreach (int s in sides)
        {
            Get(Roll(s)); foreach (int c in new[] { 10, 30, 50 }) Get(Combo(s, c));
            for (int c = 100; c <= notes; c += 100) Get(Combo(s, c));
        }
        foreach (var k in new[] { EndingView.Kind.Fail, EndingView.Kind.Clear, EndingView.Kind.FullCombo, EndingView.Kind.Donderful })
        {
            Get(Ending(k));
            foreach (int s in sides) if (EndVoice(k, s) is { } v) Get(v);
        }
    });

    /// <summary>コンボの声が鳴る数か。おに・裏は 50 と 100 ごと、むずかしいまでは 10 と 30 も。</summary>
    public static bool Speaks(int course, int combo) => combo is 50 || combo > 0 && combo % 100 == 0 || course < 3 && combo is (10 or 30);
    public const string Kusudama = "kusudama.ogg";       // くすだまが割れた
    public static string Roll(int side) => $"Voice/Renda_{side + 1}P.wav";
    public static string Combo(int side, int combo) => $"ComboVoice/{side + 1}P/{combo}.wav";
    public static string Ending(EndingView.Kind k) => k switch { EndingView.Kind.Fail => "fail.wav", EndingView.Kind.Clear => "Clear.wav", EndingView.Kind.FullCombo => "FullCombo.wav", _ => "DondaFullCombo.wav" };
    public static string? EndVoice(EndingView.Kind k, int side) => k is EndingView.Kind.FullCombo or EndingView.Kind.Donderful ? $"Voice/End/{(k == EndingView.Kind.FullCombo ? "FullCombo" : "DondaFullCombo")}_{side + 1}P.wav" : null;

    /// <summary>音。ファイルがなければ null。</summary>
    public float[]? Get(string rel) => _loaded.GetOrAdd(rel, r =>
    {
        var p = Path.Combine(Env.Default, "sounds", "ensogame", r);
        try { return Skin.Exists(p) ? Sfx.Load(p) : null; } catch (Exception e) { Console.WriteLine($"[enso] {r} を読めませんでした ({e.Message})"); return null; }
    });
}
