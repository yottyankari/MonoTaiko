using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>演奏画面の画像 (04.ensogame)。ないものは null のまま (描かないだけで、止まらない)。</summary>
public sealed class EnsoAssets : IDisposable
{
    public readonly Texture2D? Lane, Judge, ScoreBg, MiniTaiko, Bar, Boom, Spike, JudgeText, ComboNumber, Gleam, GaugeBase, GaugeLight, GaugeRainbow, SoulText, SoulFlame, ScoreNumber, BestGlow, BestBand, BestLight, BestGleam, ScrollBase, ScrollNumber, Balloon, BalloonBubble, BalloonNumber, Rainbow, ScoreRank, Fever, FeverStar;
    public readonly Texture2D?[] BestWhite = new Texture2D?[4];       // ベストスコア更新の帯の上を流れる、白い光
    public readonly Texture2D?[] Fan = new Texture2D?[5], RollNumber = new Texture2D?[10];        // 連打の扇 (閉じている 〜 開いている) と数字
    public readonly Texture2D?[] Petal = new Texture2D?[3], Disc = new Texture2D?[2];      // 音符が魂に着いたときの花と、白い丸 (小 / 大)
    public readonly Texture2D?[] MiniBg = new Texture2D?[2], Se = new Texture2D?[14];       // Se: 音符の下の文字 (SeNotes の番号)
    public readonly Texture2D? Course, SeLine, LaneGoGo, LevelUp, LevelDown, BranchBar; public readonly Texture2D?[] LaneBranch = new Texture2D?[3];       // LaneBranch: 玄人 (1)・達人 (2) の帯
    public readonly Texture2D?[] LaneFlash = new Texture2D?[3], Fire = new Texture2D?[8], Splash = new Texture2D?[30];       // LaneFlash: 赤 / 青 / 黄
    public readonly Texture2D?[] Notes = new Texture2D?[13 * 3];      // notes/Normal/{口パクの絵 0,1,2} の番号: 絵 * 13 + 番号
    public readonly Texture2D?[] Face = new Texture2D?[4];        // 小の良 / 大の良 / 小の可 / 大の可
    public readonly Texture2D?[] Flying = new Texture2D?[4], Spark = new Texture2D?[13];       // Flying: ドン / カッ / ドン(大) / カッ(大)
    public readonly EndingView Ending = null!;       // 曲の終わりの演出
    private readonly GraphicsDevice _gd;

    /// <summary>魂ゲージの画像だけ (リザルト用)。</summary>
    public static EnsoAssets GaugeOnly(GraphicsDevice gd) => new(gd, true);

    public EnsoAssets(GraphicsDevice gd, bool gaugeOnly = false)
    {
        _gd = gd;
        if (gaugeOnly) { GaugeBase = T("minitaiko/Gauge/Gauge_Base.png"); GaugeLight = T("minitaiko/Gauge/Gauge_Light.png"); GaugeRainbow = T("minitaiko/Gauge/Gauge_Rainbow.png"); SoulText = T("minitaiko/Gauge/Soul_Text.png"); SoulFlame = T("minitaiko/Gauge/Soul_Anime.png"); return; }
        Ending = new EndingView(gd);
        Lane = T("minitaiko/Lane/Lane_Base.png"); Judge = T("minitaiko/Lane/JudgementFrame.png");
        ScoreBg = T("minitaiko/score_bg.png"); MiniTaiko = T("minitaiko/minitaiko.png"); Bar = T("notes/Bar.png");
        Boom = T("Effects/Explosion.png"); Spike = T("Effects/Explosion_BigNotes.png"); JudgeText = T("Effects/Judge.png");
        ComboNumber = T("minitaiko/combo_number.png"); Gleam = T("minitaiko/gleam.png");
        GaugeBase = T("minitaiko/Gauge/Gauge_Base.png"); GaugeLight = T("minitaiko/Gauge/Gauge_Light.png"); GaugeRainbow = T("minitaiko/Gauge/Gauge_Rainbow.png");
        SoulText = T("minitaiko/Gauge/Soul_Text.png"); SoulFlame = T("minitaiko/Gauge/Soul_Anime.png");
        ScoreNumber = T("minitaiko/score.png"); BestGlow = T("minitaiko/bestscore/bestscore_effect.png"); BestBand = T("minitaiko/bestscore/bg.png"); BestLight = T("minitaiko/bestscore/light.png"); BestGleam = T("minitaiko/bestscore/gleam.png"); for (int i = 0; i < 4; i++) BestWhite[i] = T($"minitaiko/bestscore/{i}.png"); ScrollBase = T("popup/Combo_Base.png"); ScrollNumber = T("popup/Combo_Number.png");
        Balloon = T("popup/Balloon_Anime.png"); BalloonBubble = T("popup/Balloon_Popup.png"); BalloonNumber = T("popup/Balloon_Number.png"); Rainbow = T("Effects/rainbow.png");
        for (int i = 0; i < 5; i++) Fan[i] = T($"popup/RollPopup/Normal/Background/{i}.png");
        for (int i = 0; i < 10; i++) RollNumber[i] = T($"popup/RollPopup/Normal/Number/{i}.png");
        for (int i = 0; i < 3; i++) Petal[i] = T($"notes/Flying/soul_{i}.png");
        for (int i = 0; i < 2; i++) Disc[i] = T($"notes/Flying/white_{i}.png");
        string[] face = { "Good_Large", "Good_Big", "ok_Large", "ok_big" };
        for (int i = 0; i < 4; i++) Face[i] = T($"Effects/{face[i]}.png");
        for (int i = 0; i < 4; i++) Flying[i] = T($"notes/Flying/{i}.png");
        for (int i = 0; i < Spark.Length; i++) Spark[i] = T($"notes/Flying/effects/{i}.png");
        ScoreRank = T("minitaiko/scorerank.png"); Fever = T("Effects/Chara/FeverEffect.png"); FeverStar = T("Effects/Chara/Star.png");
        if (MiniTaiko != null) CleanGlowEdge(MiniTaiko);
        if (Bar != null) BranchBar = Whiten(Bar);
        for (int i = 0; i < Se.Length; i++) Se[i] = T($"senotes/{i}.png");
        Course = T("minitaiko/course_symbol.png");
        SeLine = T("senotes/rolling.png");
        LevelUp = T("minitaiko/levelup.png"); LevelDown = T("minitaiko/leveldown.png");
        LaneGoGo = T("minitaiko/Lane/GoGo.png"); LaneBranch[1] = T("minitaiko/branch_expert.png"); LaneBranch[2] = T("minitaiko/branch_master.png");
        string[] flash = { "Red", "Blue", "Yellow" };
        for (int i = 0; i < 3; i++) LaneFlash[i] = T($"minitaiko/Lane/Effect_{flash[i]}.png");
        for (int i = 0; i < Fire.Length; i++) Fire[i] = T($"minitaiko/Lane/FireEffect/{i}.png");
        for (int i = 0; i < Splash.Length; i++) Splash[i] = T($"Effects/GoGoSplash/{i}.png");
        for (int i = 0; i < 2; i++) MiniBg[i] = T($"minitaiko/minitaiko_bg_{i + 1}p.png");
        for (int i = 0; i < Notes.Length; i++) Notes[i] = T($"notes/Normal/{i / 13}/{i % 13}.png") ?? (i >= 13 ? T($"notes/Normal/0/{i % 13}.png") : null);
    }

    private Texture2D? T(string rel) { var p = Path.Combine(Env.Default, "graphics", "04.ensogame", rel); return Skin.Exists(p) ? Gfx.LoadTexture(_gd, p) : null; }

    // 小節線の、いちばん明るいところを白にしたもの (黄色い小節線は、これに色を掛ける)
    private Texture2D Whiten(Texture2D src)
    {
        var px = new Color[src.Width * src.Height]; src.GetData(px); int max = 1;
        foreach (var c in px) max = Math.Max(max, Math.Max(c.R, Math.Max(c.G, c.B)));
        for (int i = 0; i < px.Length; i++) px[i] = new Color(px[i].R * 255 / max, px[i].G * 255 / max, px[i].B * 255 / max, (int)px[i].A);
        var t = new Texture2D(_gd, src.Width, src.Height); t.SetData(px); return t;
    }

    // 太鼓の光の、半透明のふちは、素材の色が少し緑によっている。本体と同じ色にそろえる (透け具合はそのまま)。読んだ画像だけを変え、ファイルは変えない
    private static void CleanGlowEdge(Texture2D t)
    {
        int w = t.Width, h = t.Height / 5; var px = new Color[w * t.Height]; t.GetData(px);
        for (int part = 1; part < 5; part++)
        {
            var row = px.AsSpan(w * h * part, w * h); Color solid = default;
            for (int i = row.Length / 2; i < row.Length; i++) if (row[i].A == 255) { solid = row[i]; break; }
            if (solid.A == 0) continue;
            for (int i = 0; i < row.Length; i++) if (row[i].A is > 0 and < 255) row[i] = solid * (row[i].A / 255f);
        }
        t.SetData(px);
    }

    public void Dispose()
    {
        Ending?.Dispose();
        foreach (var t in new[] { Lane, Judge, ScoreBg, MiniTaiko, Bar, Boom, Spike, JudgeText, ComboNumber, Gleam, GaugeBase, GaugeLight, GaugeRainbow, SoulText, SoulFlame, ScoreNumber, BestGlow, BestBand, BestLight, BestGleam, ScrollBase, ScrollNumber, Balloon, BalloonBubble, BalloonNumber, Rainbow, LaneGoGo, LevelUp, LevelDown, BranchBar, SeLine, Course, ScoreRank, Fever, FeverStar }) t?.Dispose();
        foreach (var t in Se) t?.Dispose(); foreach (var t in BestWhite) t?.Dispose();
        foreach (var t in Fan) t?.Dispose();
        foreach (var t in RollNumber) t?.Dispose();
        foreach (var t in Petal) t?.Dispose();
        foreach (var t in Disc) t?.Dispose();
        foreach (var t in Face) t?.Dispose();
        foreach (var t in Flying) t?.Dispose();
        foreach (var t in Spark) t?.Dispose();
        foreach (var t in MiniBg) t?.Dispose();
        foreach (var t in LaneFlash) t?.Dispose(); foreach (var t in LaneBranch) t?.Dispose();
        foreach (var t in Fire) t?.Dispose();
        foreach (var t in Splash) t?.Dispose();
        foreach (var t in Notes) t?.Dispose();
    }
}
