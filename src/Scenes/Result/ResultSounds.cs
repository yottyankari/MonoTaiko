using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace MonoTaiko;

/// <summary>リザルトの音: 数字が出るときのドン・スコアランク・王冠・キャラの声・歓声。sounds/Result のファイルを、裏で先に読んでおく。ファイルがなければ鳴らさない。</summary>
public sealed class ResultSounds : IDisposable
{
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";
    private const float Late = 6;           // これより過ぎた音は鳴らさない (ドンで飛ばしたとき、ランクと王冠の音が、声と重ならないように。仮)

    private sealed class Cue { public float At; public string File = ""; public Task<float[]?> Sound = null!; }
    /// <summary>「まだ遊べる」の声が鳴りはじめたコマ (まだなら -1)。</summary>
    public float StillAt { get; private set; } = -1;
    private const string Still = "can_still_play.wav"; private readonly bool _stillPlay;
    private readonly List<Cue> _cues = new(); private readonly List<object> _playing = new();

    /// <param name="last">最後の曲か (「まだ遊べる」は言わない)。</param>
    public ResultSounds(List<ResultInfo> infos, Random random, bool last)
    {
        _stillPlay = !last && infos.TrueForAll(i => !i.Cleared && i.Ai == null);         // 2 人のときは、両方が失敗したときだけ。AIバトル演奏では言わない
        Add(ResultPlayer.ShowSound, "dong.ogg", "Taiko", "0");      // 点数・良可不可・ゲージが、いっぺんに出るとき
        foreach (var i in infos)
        {
            if (i.Gain > 0) Add(ResultPlayer.BestSound, $"best{i.Side + 1}p.wav");      // ベスト更新の文字が出るとき (仮)
            if (ScoreRankView.RankOf(i.Score) >= 0) Add(ResultPlayer.RankSound, "ScoreRank.ogg");
            if (i.Crown >= 0) Add(ResultPlayer.CrownSound, i.Crown switch { 0 => "Crown_Clear.ogg", 1 => "Crown_fullcombo.ogg", _ => "Crown_donda_fullcombo.ogg" });
            if (!i.Cleared) { if (i.Ai == null) Add(ResultPlayer.React, $"Sad_{i.Side + 1}P.ogg"); continue; }        // クリア失敗。AIバトル演奏では、がっかりしない
            Add(ResultPlayer.React, "Cheers.ogg");
            Add(ResultPlayer.React, $"Glad_{i.Side * 3 + random.Next(3) + 1}.wav");       // 1〜3 = 1P、4〜6 = 2P。3 つのうちどれかは、くじ (仮)
        }
        if (_stillPlay) Add(ResultPlayer.React, Still);
    }

    /// <summary>ドンを叩いて、反応まで飛ばしたとき。</summary>
    public void Skip() { Sfx.Play(_don); if (Log) Console.WriteLine("[result] 飛ばした → dong"); }
    /// <summary>もらったものの画面で、ドンを叩いたとき。</summary>
    public void Hit() => Sfx.Play(_don);
    private readonly float[]? _don = Sfx.Load(Path.Combine(Env.Default, "sounds", "Taiko", "0", "dong.ogg"));

    // 2 人とも同じ音なら、1 回だけ
    private void Add(float at, string file, params string[] dir)
    {
        if (_cues.Exists(c => c.File == file)) return;
        var p = Path.Combine(Env.Default, "sounds", dir.Length > 0 ? Path.Combine(dir) : "Result", file);
        _cues.Add(new Cue { At = at, File = file, Sound = Task.Run(() => Skin.Exists(p) ? Sfx.Load(p) : null) });
        if (file.StartsWith("Sad_")) _sads.Add(_cues[^1].Sound);
    }

    /// <param name="f">画面が出てからのコマ (60fps)。</param>
    public void Update(float f)
    {
        for (int i = _cues.Count - 1; i >= 0; i--)
        {
            var c = _cues[i]; if (f < c.At) continue;
            if (c.File == Still && !_sadWaited) { _sadWaited = true; c.At = f + SadLength() * 60; continue; }      // がっかりの声が終わってから (仮)
            _cues.RemoveAt(i); bool play = f - c.At < Late && c.Sound.IsCompletedSuccessfully;
            if (Log) Console.WriteLine($"[result] {f:0.0} コマ {c.File} {(play ? "鳴らす" : "飛ばす")} {Shape(c.Sound)}");
            if (play && c.File == Still && c.Sound.Result != null) StillAt = f;
            if (play && Sfx.PlayStoppable(c.Sound.Result) is { } o) _playing.Add(o);
        }
    }

    private bool _sadWaited; private readonly List<Task<float[]?>> _sads = new();
    private float SadLength() { float m = 0; foreach (var t in _sads) if (t.IsCompletedSuccessfully && t.Result is { } s) m = Math.Max(m, s.Length / 96000f); return m; }

    // 開発用: 長さと、いちばん大きいところの時刻、鳴りはじめ (秒)
    private static string Shape(Task<float[]?> t)
    {
        if (!t.IsCompletedSuccessfully || t.Result is not { } s) return "(音なし)";
        int top = 0, on = -1; for (int i = 0; i < s.Length; i++) { if (Math.Abs(s[i]) > Math.Abs(s[top])) top = i; }
        for (int i = 0; i < s.Length && on < 0; i++) if (Math.Abs(s[i]) > Math.Abs(s[top]) * 0.1f) on = i;
        return $"長さ {s.Length / 96000.0:0.00} 始まり {on / 96000.0:0.000} 最大 {top / 96000.0:0.000}";
    }

    /// <summary>画面を出るとき。歓声が、次の画面に残らないように。</summary>
    public void Dispose() { foreach (var o in _playing) Sfx.Stop(o); _playing.Clear(); }
}
