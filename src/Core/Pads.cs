using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Input;

namespace MonoTaiko;

/// <summary>太鼓のたたく場所。1P (左の太鼓) が先の 4 つ、2P (右の太鼓) があとの 4 つ。4 つの並びは、左の面・右の面・左のフチ・右のフチ。</summary>
public enum Pad { DonL, DonR, KaL, KaR, DonL2, DonR2, KaL2, KaR2 }

/// <summary>たたく場所ごとのキー。1 つの場所に MaxKeys 個まで。同じキーは、2 つの場所には入らない。Config.json の「Keys」に保存する。</summary>
public static class PadKeys
{
    public const int MaxKeys = 3;
    private static readonly Keys[] Defaults = { Keys.F, Keys.J, Keys.D, Keys.K, Keys.V, Keys.N, Keys.C, Keys.M };
    private static volatile Keys[][] _table = Default();       // 変えるときは、丸ごと入れかえる (KeyWatcher が、別のスレッドから見ている)
    private static Keys[][] Default() => Defaults.Select(k => new[] { k }).ToArray();

    public static Keys[] Of(Pad p) => _table[(int)p];
    /// <summary>1P と 2P の太鼓を入れかえる (AIバトル演奏で、2P から 1P に移った人が、2P の太鼓のまま叩くとき)。キー設定の画面には、関係ない。</summary>
    public static volatile bool Swap;
    /// <summary>叩いたときに見るキー (Swap を入れたもの)。</summary>
    public static Keys[] Played(Pad p) => _table[Swap ? (int)p ^ 4 : (int)p];
    public static void Reset() { _table = Default(); Store(); }

    /// <summary>ほかの機能が使うキー (Esc・Enter・Tab・Insert・数字・F1〜F24・Alt・Windows など) は、太鼓には使えない。</summary>
    public static bool Allowed(Keys k) => k is not (Keys.None or Keys.Escape or Keys.Enter or Keys.Tab or Keys.Insert or Keys.LeftAlt or Keys.RightAlt or Keys.LeftWindows or Keys.RightWindows or Keys.Apps
        or Keys.CapsLock or Keys.PrintScreen or Keys.ImeConvert or Keys.ImeNoConvert or Keys.Kana or Keys.Kanji or Keys.ProcessKey or Keys.OemAuto or Keys.OemEnlW) && k is not (>= Keys.F1 and <= Keys.F24) and not (>= Keys.D0 and <= Keys.D9) and not (>= Keys.NumPad0 and <= Keys.NumPad9) && Enum.IsDefined(k);

    /// <summary>キーを決める。add なら、前のキーを残して足す。ほかの場所で使っていたキーなら、そこからは外す (そこが空になるなら、こちらの前のキーと入れかえる)。</summary>
    public static bool Set(Pad p, Keys k, bool add)
    {
        if (!Allowed(k)) return false;
        var t = _table.Select(x => x.ToList()).ToArray(); var mine = t[(int)p]; if (mine.Contains(k)) { if (!add) t[(int)p] = new() { k }; Put(t); return true; }
        if (add && mine.Count >= MaxKeys) return false;
        int other = Array.FindIndex(t, x => x.Contains(k));
        if (other >= 0)
        {
            if (t[other].Count == 1 && add) return false;       // 足すだけのときは、入れかえるキーがない
            int at = t[other].IndexOf(k); if (t[other].Count == 1) t[other][at] = mine[0]; else t[other].RemoveAt(at);
        }
        if (add) mine.Add(k); else t[(int)p] = new() { k };
        Put(t); return true;
    }
    private static void Put(List<Keys>[] t) { _table = t.Select(x => x.ToArray()).ToArray(); Store(); }
    private static void Store() => Settings.Current.Keys = Enum.GetValues<Pad>().ToDictionary(p => p.ToString(), p => Of(p).Select(k => k.ToString()).ToArray());

    /// <summary>Config.json から読む。書きまちがい・使えないキー・重なっているキーは飛ばして、空になった場所は、はじめのキー。</summary>
    public static void Load()
    {
        var t = new Keys[8][]; var used = new HashSet<Keys>();
        foreach (var p in Enum.GetValues<Pad>())
            t[(int)p] = (Settings.Current.Keys?.GetValueOrDefault(p.ToString()) ?? Array.Empty<string>()).Select(s => Enum.TryParse<Keys>(s, true, out var k) ? k : Keys.None).Where(k => Allowed(k) && used.Add(k)).Take(MaxKeys).ToArray();
        for (int i = 0; i < 8; i++)
            if (t[i].Length == 0)
            {
                if (!used.Add(Defaults[i])) { Console.WriteLine("[keys] キーが重なっているので、はじめの設定にもどします"); _table = Default(); return; }
                t[i] = new[] { Defaults[i] };
            }
        _table = t;
    }

    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint type);
    /// <summary>画面に出す名前。記号は、つないでいるキーボードの刻印どおり。</summary>
    public static string Name(Keys k) => k switch
    {
        Keys.Space => "スペース", Keys.Back => "BackSpace", Keys.Up => "↑", Keys.Down => "↓", Keys.Left => "←", Keys.Right => "→",
        Keys.LeftShift => "左Shift", Keys.RightShift => "右Shift", Keys.LeftControl => "左Ctrl", Keys.RightControl => "右Ctrl",
        Keys.Add => "テンキー +", Keys.Subtract => "テンキー -", Keys.Multiply => "テンキー *", Keys.Divide => "テンキー /", Keys.Decimal => "テンキー .",
        _ => k.ToString().StartsWith("Oem", StringComparison.Ordinal) && (MapVirtualKeyW((uint)k, 2) & 0x7FFF) is > 32 and var c ? ((char)c).ToString() : k.ToString(),
    };
    public static string Names(Pad p) => string.Join("  /  ", Of(p).Select(Name));
}
