using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 演奏オプションのアイコン (99.global/option/*.png)。変えてあるものだけを、板の行の順に、左から並べる。なければ、描かない。
/// 選曲 (ネームプレートの下)・演奏 (コースの印の右)・リザルト (コース名の右) に出る。場所と間隔は、参考の録画から測った。
/// </summary>
public static class OptionIcons
{
    public const float Pitch = 45;
    private static readonly Dictionary<string, Texture2D?> _tex = new();

    public static void DropCache() { foreach (var t in _tex.Values) t?.Dispose(); _tex.Clear(); }
    /// <summary>先に読んでおく (1 回だけ)。</summary>
    public static void Load(GraphicsDevice gd)
    {
        string dir = Path.Combine(Env.Default, "graphics", "99.global", "option");
        if (_tex.Count > 0 || !Skin.DirExists(dir)) return;
        foreach (var f in Skin.GetFiles(dir, "*.png")) _tex[Path.GetFileNameWithoutExtension(f)] = Gfx.LoadTexture(gd, f);
    }

    private static IEnumerable<Texture2D> Of(PlayOptions o, bool auto)
    {
        if (o.SpeedNo != 0 && Get(o.Speed.ToString("0.0", CultureInfo.InvariantCulture)) is { } speed) yield return speed;
        if (o.Doron && Get("doron") is { } doron) yield return doron;
        if (o.Abekobe && Get("abekobe") is { } abekobe) yield return abekobe;
        if (o.Random != 0 && Get("random_" + (o.Random - 1)) is { } random) yield return random;
        if (o.AdjustOn && Get("adjust") is { } adjust) yield return adjust;       // 音符位置調整を「する」にしたとき (0 でも出す = 仮)
        if (o.Even && Get("even") is { } even) yield return even;       // 素材があれば
        if ((auto || o.Auto) && Get("auto") is { } a) yield return a;       // 並びの最後 (仮)
        static Texture2D? Get(string n) => _tex.TryGetValue(n, out var t) ? t : null;
    }

    public static int Count(PlayOptions o, bool auto = false) { int n = 0; foreach (var _ in Of(o, auto)) n++; return n; }

    /// <summary>at = 1 つめの左上。row 個ごとに、下の段へ。</summary>
    public static void Draw(SpriteBatch sb, PlayOptions o, Vector2 at, bool auto = false, int row = 99)
    {
        int n = 0; foreach (var t in Of(o, auto)) { sb.Draw(t, at + new Vector2(n % row, n / row) * Pitch, Color.White); n++; }
    }
}
