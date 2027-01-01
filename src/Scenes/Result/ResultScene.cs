using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>リザルト。黒から明けて、成績 → スコアランク → 王冠 → キャラの反応、の順に出る。</summary>
public sealed class ResultScene : IScene
{
    private const float FadeIn = 19.5f, TitleX = 958, TitleY = 97, TitleMax = 1300;
    // 仮: 出そろう前にドンを叩くと、キャラの反応まで飛ばす。反応が終わったあとにドンか、時間で、次へ
    private const int SkipTo = ResultPlayer.React, LeaveFrom = 290; private const double AutoSec = 40 /* 仮 */, FadeOutSec = 0.5, BlackSec = 0.9;       // 暗くなる長さ / 真っ黒のままの長さ (選曲へもどるとき)。参考の動画から

    public string DevName => "result";
    public double DevTime => _t0 <= NotYet ? -1 : Env.Now - _t0;

    private readonly ResultAssets _a; private readonly List<ResultPlayer> _players = new(); private readonly List<ResultBackground> _bg = new(); private readonly List<ResultInfo> _infos;
    private readonly RenderTarget2D _title; private readonly int _songNo, _songs; private readonly CoinPrompt _coin; private readonly LoopBgm? _bgm; private readonly ResultSounds _sounds; private readonly IScene _back; private readonly Action _onBack;
    private readonly AiResultView? _ai; private int LeaveAt => _ai != null ? _ai.LeaveAt : LeaveFrom;
    private const double NotYet = -1e6;       // まだ始まっていない (起動してすぐに飛ばすと、_t0 はマイナスにもなる)
    private double _t0 = NotYet, _leaveAt = -1; private bool _returned;
    private readonly Ending? _ending; private bool _ended; private readonly bool _last;      // 最後の曲なら、選曲にもどらずに「おしまい」を出して、タイトルへ
    private static readonly Pad[] Don = { Pad.DonL, Pad.DonR, Pad.DonL2, Pad.DonR2 };

    /// <param name="infos">成績 (左の人から)。中の Chara と Plate は、この画面が片づける。</param>
    /// <param name="back">終わったら、もどる画面 (その前に onBack を呼ぶ)。</param>
    public ResultScene(GameContext ctx, List<ResultInfo> infos, string title, int songNo, int songs, IScene back, Action onBack)
    {
        _infos = infos; _back = back; _onBack = onBack; var random = new Random();
        _a = new ResultAssets(ctx.Gd, infos.Exists(i => i.Side == 0), infos.Exists(i => i.Side == 1), infos.Exists(i => i.Cleared));
        foreach (var i in infos) { _players.Add(new ResultPlayer(ctx, _a, i, random)); _bg.Add(new ResultBackground(_a, i.Side, i.Cleared, infos.Count > 1)); }
        if (infos[0].Ai is { } ai) _ai = new AiResultView(ctx, ai, infos[0].Side);
        _title = SongHeader.MakeTitle(ctx, title);
        _songNo = songNo; _songs = songs;
        _coin = new CoinPrompt(ctx, creditOnly: true); _coin.PrepareCreditOnly(Credits.Coins);
        _last = songNo >= songs;
        _bgm = LoopBgm.Prepare("result"); _sounds = new ResultSounds(infos, random, _last);
        if (_last) { _ending = new Ending(ctx); if (!_ending.Ready) { _ending.Dispose(); _ending = null; } }
    }

    private static readonly float[]? DevAt = Environment.GetEnvironmentVariable("MT_RESULTAT")?.Split(',').Select(float.Parse).ToArray();      // 開発用: このコマで止める (0.5 秒ごとに次へ)
    private static readonly System.Collections.Generic.List<double> DevKeys = (Environment.GetEnvironmentVariable("MT_RESULTKEYS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(double.Parse).ToList();      // 開発用: この秒 (実際の時間) にドンを叩く
    private double _from = -1; private bool DevHit(double now) { if (_from < 0) _from = now; if (DevKeys.Count == 0 || now - _from < DevKeys[0]) return false; DevKeys.RemoveAt(0); return true; }
    private float F(double now) => DevAt is { } d ? d[Math.Clamp((int)((now - _t0) / 0.5), 0, d.Length - 1)] : (float)((now - _t0) * 60);

    public void Update(GameContext ctx)
    {
        double now = Env.Now;
        if (_t0 <= NotYet) { _t0 = now; _bgm?.Start(); }
        foreach (var i in _infos) i.Chara.Pump();
        _sounds.Update(F(now)); foreach (var p in _players) { p.StillAt = _sounds.StillAt; p.Reward?.Update(F(now)); }
        if (ctx.Input.Pressed(Keys.Insert)) Credits.Insert();
        _coin.PrepareCreditOnly(Credits.Coins);
        if (_leaveAt < 0)
        {
            bool dev = DevHit(now), hit = dev, again = false;
            for (int n = 0; n < Don.Length; n++) if ((LanMatch.Current != null || _infos.Any(i => i.Side == n / 2)) && ctx.Input.Pressed(Don[n])) hit = true;
            bool Mine(int i) => dev || LanMatch.Current != null && i == 0 || LanMatch.Current == null && (ctx.Input.Pressed(Don[_infos[i].Side * 2]) || ctx.Input.Pressed(Don[_infos[i].Side * 2 + 1]));
            if (hit && F(now) >= LeaveAt)       // もらったものを見せている間は、1 人ずつ、先へ進める。全部見終わってから叩くと、次へ
                for (int i = 0; i < _players.Count; i++) if (_players[i].Reward is { } r && !r.Done(F(now))) { again = true; if (F(now) >= RewardView.From && Mine(i)) { r.Hit(F(now)); _sounds.Hit(); } }
            bool jump = again && F(now) < RewardView.From, busy = _players.Exists(p => p.Reward is { } r && !r.Idle(F(now)));
            if (jump) { _t0 = now - RewardView.From / 60.0; _sounds.Hit(); }
            if (hit && F(now) is > FadeIn and < SkipTo) { _t0 = now - SkipTo / 60.0; _sounds.Skip(); }
            else if (hit && !again && F(now) >= LeaveAt || now - _t0 >= AutoSec && !busy) { _leaveAt = now; if (Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1") Console.WriteLine($"[result] {now - _t0:0.0} 秒で次へ ({(hit ? "ドン" : "時間")})"); }
        }
        else
        {
            if (_bgm != null) _bgm.Volume = (float)(1 - (now - _leaveAt) / FadeOutSec);
            if (_ending != null) { if (!_ended) { _ended = true; _ending.Start(ctx); } return; }      // この画面の上に、幕がかぶさる
            if (now - _leaveAt >= FadeOutSec && _last) { if (!_ended) { _ended = true; ctx.Scenes.Change(new TitleScreen(ctx)); } return; }      // 幕の画像がないときは、黒くなって、そのままタイトルへ
            if (now - _leaveAt >= FadeOutSec + BlackSec && !_returned) { _returned = true; _onBack(); ctx.Scenes.Change(_back); }
        }
    }

    public void Draw(GameContext ctx)
    {
        var sb = ctx.Sb; double now = Env.Now; float f = _t0 <= NotYet ? 0 : (float)Math.Floor(F(now) + 1e-3);
        if (_ai != null) { Gfx.Begin(sb); _ai.DrawBack(sb, f); sb.End(); }
        else for (int i = 0; i < _bg.Count; i++)          // 2 人なら、左右で半分ずつ (仮)
        {
            Gfx.BeginClip(sb, _bg.Count == 1 ? new Rectangle(0, 0, Gfx.W, Gfx.H) : new Rectangle(_infos[i].Side * 960, 0, 960, Gfx.H));
            _bg[i].Draw(sb, f); sb.End();
        }
        Gfx.Begin(sb);
        if (_ai == null && _a.Header is { } h) sb.Draw(h, Vector2.Zero, Color.White);
        float k = Math.Min(1, TitleMax / _title.Width);
        sb.Draw(_title, new Vector2(TitleX, TitleY), null, Color.White, 0, new Vector2(_title.Width / 2f - 8, _title.Height / 2f), k, SpriteEffects.None, 0);
        if (_songs != LanMatch.NoCount) SongCountView.Result.Draw(ctx, _a.SongCount, _songNo, _songs);       // LAN 対戦は、何曲でも続けられるので、出さない
        sb.End();
        foreach (var p in _players) p.Draw(ctx, f, now);
        if (_ai != null) { _ai.Begin(sb, f); _ai.Draw(sb, f); sb.End(); }
        Gfx.Begin(sb);
        Gfx.FillBlack(sb, 1 - f / FadeIn); if (_leaveAt >= 0 && _ending == null) Gfx.FillBlack(sb, (float)((now - _leaveAt) / FadeOutSec));
        sb.End();
        _coin.Draw(ctx);
    }

    public void Dispose()
    {
        foreach (var p in _players) p.Dispose(); foreach (var i in _infos) i.Chara.Dispose();
        _ai?.Dispose(); _a.Dispose(); _title.Dispose(); _coin.Dispose(); _bgm?.Dispose(); _sounds.Dispose(); if (!_returned) _back.Dispose(); if (!_ended) _ending?.Dispose();
    }
}
