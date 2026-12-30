using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>どんメダルの季節と、枚数の板 (DonMedal.png。上から 春・夏・秋・冬)。選曲画面で、王冠の板の下に出す。</summary>
public static class DonMedal
{
    public const int Max = 999;
    private static readonly (string Key, string Name)[] All = { ("Winter", "冬"), ("Spring", "春"), ("Summer", "夏"), ("Fall", "秋") };
    private static readonly string? Dev = Environment.GetEnvironmentVariable("MT_SEASON");       // 開発用: MT_SEASON=Fall で、その季節 / all で、店のバーを 4 つとも出す

    // 今の季節 (All の番号): 3〜5 月 = 春、6〜8 月 = 夏、9〜11 月 = 秋、12〜2 月 = 冬 (仮)
    private static int Now => Array.FindIndex(All, x => x.Key == Dev) is >= 0 and var i ? i : DateTime.Now.Month % 12 / 3;

    /// <summary>どんメダルショップのバーに出す季節。</summary>
    public static (string Key, string Name)[] Shops() => Dev == "all" ? All : new[] { All[Now] };

    /// <summary>いまの季節。</summary>
    public static (string Key, string Name) Current => All[Now];
    /// <summary>LOCK: に書く季節の名前 (「Fall」「秋」など) → Key。知らない名前は "" (いつでも)。</summary>
    public static string KeyOf(string s) => Array.Find(All, x => x.Key.Equals(s, StringComparison.OrdinalIgnoreCase) || x.Name == s || s.Equals("Autumn", StringComparison.OrdinalIgnoreCase) && x.Key == "Fall").Key ?? "";

    /// <summary>持っている枚数 (いまの季節)。ゲストは 0 (開発用: MT_MEDAL="40/80" で、1P / 2P の枚数)。</summary>
    public static int Count(int side) => DevCount[side] > 0 ? DevCount[side] : Rewards.Count(side, All[Now].Key);
    private static readonly int[] DevCount = ReadDev();
    private static int[] ReadDev()
    {
        var p = (Environment.GetEnvironmentVariable("MT_MEDAL") ?? "").Split('/');
        int At(int i) => i < p.Length && int.TryParse(p[i], out int v) ? v : 0;
        return new[] { At(0), At(1) };
    }

    // 参考の画面に素材を重ねて測った。板は素材と同じ大きさ
    private const int CellH = 80;
    private static readonly Vector2 Pos = new(22, 501);
    private const float RightX = 1572f;                           // 右側 (2P)。左右対称ではなく、王冠の板の左にそろう (参考の画面から測った)
    private const float NumX = 119.9f, NumY = 39.4f, NumScale = 0.77f, NumPitch = 19.4f;     // 数字は右ぞろえ: 最後の数字の中心 (板の左上から)

    /// <summary>SpriteBatch は、呼ぶ側で Begin / End する。</summary>
    public static void Draw(SpriteBatch sb, Texture2D plate, Texture2D num, bool right, int count)
    {
        var at = new Vector2(right ? RightX : Pos.X, Pos.Y);
        int row = (Now + 3) % 4;                                  // 板は 春・夏・秋・冬 の順
        sb.Draw(plate, at, new Rectangle(0, row * CellH, plate.Width, CellH), Color.White);
        string t = Math.Clamp(count, 0, Max).ToString();
        int dw = num.Width / 10, dh = num.Height;
        for (int k = 0; k < t.Length; k++)
        {
            var p = at + new Vector2(NumX - (t.Length - 1 - k) * NumPitch, NumY);
            sb.Draw(num, p, new Rectangle((t[k] - '0') * dw, 0, dw, dh), Color.White, 0f, new Vector2(dw / 2f, dh / 2f), NumScale, SpriteEffects.None, 0f);
        }
    }
}
