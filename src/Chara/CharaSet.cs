using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// キャラ 1 人の、演奏で使う動き全部。前から順に 1 本ずつ読む (たくさんのスレッドを、一度に動かさない)。
/// 曲が決まったところで Prepare しておくと、songloading のあいだに読めて、演奏画面がそれを受けとる。
/// </summary>
public sealed class CharaSet : IDisposable
{
    private static readonly string[] Common = { "normal", "10combo", "miss", "clear_in", "clear_loop", "full_in", "10combo_full", "miss6", "Revival", "clear_fail" };
    private static readonly string[] BalloonNames = { "Balloon/loop", "Balloon/success", "Balloon/failure" }, KusudamaNames = { "Kusudama/in", "Kusudama/loop", "Kusudama/success", "Kusudama/failure" }, GogoNames = { "gogo_in", "gogo_loop" };
    private static readonly bool Log = Environment.GetEnvironmentVariable("MT_FRAMELOG") == "1";

    private readonly GraphicsDevice _gd; private readonly Dictionary<string, CharaAnim> _anims = new(); private readonly List<string> _wait = new(Common);
    private CharaAnim? _now; private readonly double _start = Env.Now; private bool _done;
    public readonly int No;

    public CharaSet(GraphicsDevice gd, int no) { _gd = gd; No = no; }

    /// <summary>風船・くすだま・ゴーゴータイムのある譜面だけ、その動きも読む。</summary>
    public void Need(bool balloon, bool kusudama, bool gogo) { if (balloon) Add(BalloonNames); if (kusudama) Add(KusudamaNames); if (gogo) Add(GogoNames); }
    /// <summary>リザルトの動きも読む (演奏の分のあとで)。</summary>
    public void NeedResult() => Add(new[] { "result/clear", "result/failure_in", "result/failure_loop", "entry_ss_loop" });
    /// <summary>段位道場のリザルトで、待っているあいだの動きと、合格の 1 回転。</summary>
    public void NeedDan(bool pass) => Add(pass ? new[] { "songselect/select_loop", "dan_gold" } : new[] { "songselect/select_loop" });
    private void Add(string[] names) { foreach (var n in names) if (!_anims.ContainsKey(n) && !_wait.Contains(n)) { _wait.Add(n); _done = false; } }

    /// <summary>毎フレーム呼ぶ。</summary>
    public void Pump()
    {
        if (_now is { Loaded: false }) _now.Pump(10);
        if (_now is { Loaded: false } || _done) return;
        if (_wait.Count > 0) { string n = _wait[0]; _wait.RemoveAt(0); _anims[n] = _now = new CharaAnim(_gd, Path.Combine(CharaFolder.Get(No), n.Replace('/', Path.DirectorySeparatorChar))); return; }
        _done = true;
        if (Log) { long b = 0; foreach (var a in _anims.Values) b += a.Bytes; Console.WriteLine($"[Chara] {No}: {_anims.Count} 本を {Env.Now - _start:0.00} 秒で読んだ ({b / 1048576} MB)"); }
    }

    /// <summary>全部のコマを読めている動き。まだなら null。</summary>
    public CharaAnim? Get(string name) => _anims.TryGetValue(name, out var a) && a.Loaded && a.Count > 0 ? a : null;

    public void Dispose() { foreach (var a in _anims.Values) a.Dispose(); _anims.Clear(); _wait.Clear(); _now = null; }

    // ---- 先に読んでおく分 ----
    private static readonly Dictionary<int, CharaSet> _prepared = new();
    public static void Prepare(GraphicsDevice gd, IEnumerable<int> nos) { DropPrepared(); foreach (int n in nos) if (!_prepared.ContainsKey(n)) _prepared[n] = new CharaSet(gd, n); }
    public static void PumpPrepared() { foreach (var s in _prepared.Values) s.Pump(); }
    /// <summary>先に読んでおいた分を受けとる (なければ、いまから読む)。</summary>
    public static CharaSet Take(GraphicsDevice gd, int no) => _prepared.Remove(no, out var s) ? s : new CharaSet(gd, no);
    public static void DropPrepared() { foreach (var s in _prepared.Values) s.Dispose(); _prepared.Clear(); }
}
