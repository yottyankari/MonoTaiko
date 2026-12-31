using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// 重ねて再生する aup2: フォルダ/0/Anime.aup2, フォルダ/1/Anime.aup2, … 層ごとに、自分の長さでくり返す。
/// 仮: 番号が大きいほど手前 (aup2 の中のレイヤーと同じ)。番号は、抜けていてもよい。
/// </summary>
public static class AupLayers
{
    /// <summary>層の aup2 の場所を、後ろから順に。</summary>
    public static string[] Files(string dir) => !Skin.DirExists(dir) ? Array.Empty<string>()
        : Skin.GetSetDirs(dir).Select(d => (Dir: d, No: int.TryParse(Path.GetFileName(d), out int n) ? n : -1)).Where(d => d.No >= 0).OrderBy(d => d.No).Select(d => Path.Combine(d.Dir, "Anime.aup2")).Where(Skin.Exists).ToArray();
    /// <summary>全部、いますぐ読む。</summary>
    public static AupAnimation[] Load(GraphicsDevice gd, string dir) => Files(dir).Select(f => AupAnimation.Load(gd, f)).OfType<AupAnimation>().ToArray();
    /// <summary>まだ読めていない層は、とばす。</summary>
    public static void Draw(IEnumerable<AupAnimation?> layers, SpriteBatch sb, Vector2 at, double t, float alpha) { foreach (var a in layers) a?.Draw(sb, at, t, alpha); }
}
