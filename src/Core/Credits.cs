using System;
using System.IO;

namespace MonoTaiko;

/// <summary>入れたコインの数と、コインの音。Insert キーで 1 枚入る。</summary>
public static class Credits
{
    public static int Coins { get; private set; }

    private static float[]? _coinSound;

    /// <summary>コインの音をメモリに読み、音の機器を開いておく (押したとき、すぐ鳴るように)。起動のときに呼ぶ。</summary>
    public static void Preload()
    {
        Sfx.Open();
        _coinSound = Sfx.Load(Path.Combine(Env.Default, "sounds", "coin.ogg"));
    }

    /// <summary>コインを 1 枚つかう。1 枚もなければ false。</summary>
    public static bool TryConsume()
    {
        if (Coins < 1) return false;
        Coins--;
        return true;
    }

    /// <summary>使ったコインを返す (選曲画面から Entry にもどるとき)。音は鳴らさない。</summary>
    public static void Refund(int coins) => Coins += Math.Max(0, coins);

    public static void Insert()
    {
        Coins++;
        Sfx.Play(_coinSound);
    }

    public static void Shutdown() => Sfx.Shutdown();
}
