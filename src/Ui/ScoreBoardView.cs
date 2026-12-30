using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>アカウントの板 (ScorePanel.png の 5 つのうちの 1 つ) と、スコアランク・王冠の数。Entry と選曲画面で使う。</summary>
public static class ScoreBoardView
{
    private const int CellH = 200;
    private static readonly Vector2 CellPos = new(15, 311);      // 1 つぶん (340x200) の左上。右側は、画面の左右対称の位置 (参考の画面に素材を重ねて、左右とも測った)
    // 数字の中心 (1 つぶんの中)。列 3 つ × 行 4 つ
    private static readonly float[] ColX = { 93.5f, 185.5f, 283.5f }, RowY = { 37.5f, 76.5f, 114.5f, 157.5f };
    private const float Scale = 0.6f, MaxW = 58f;                // MaxW: となりの絵に重ならない幅。4 けたから上は、横だけ縮める (仮)

    /// <summary>
    /// 板の数字 (行 × 3 + 列)。0 行目 = 極 (右だけ)、1 行目 = 雅 (金・桃・紫)、2 行目 = 粋 (白・銅・銀)、3 行目 = 王冠 (銀・金・虹)。
    /// board: 0〜3 = そのコース、4 = おにと裏の合計。1 つの譜面は、いちばん良い記録の 1 か所だけに数える (仮)。
    /// </summary>
    public static int[] Counts(int cardNo, int board)
    {
        var n = new int[12];
        if (cardNo <= 0) return n;
        var rec = new PlayRecords(cardNo);
        foreach (var (score, crown) in rec.All(board >= 4 ? new[] { 3, 4 } : new[] { board }))
        {
            int rank = ScoreRankView.RankOf(score);
            if (rank >= 6) n[2]++; else if (rank >= 3) n[rank]++; else if (rank >= 0) n[6 + rank]++;
            if (crown > 0) n[8 + crown]++;
        }
        return n;
    }

    /// <summary>SpriteBatch は、呼ぶ側で Begin / End する。</summary>
    public static void Draw(SpriteBatch sb, Texture2D panel, Texture2D num, bool right, int board, int[]? counts, float turn = 1f)
    {
        float x0 = Cell(sb, panel, right, board, turn), y0 = CellPos.Y;
        int dw = num.Width / 10, dh = num.Height;
        for (int i = 2; i < 12; i++)                             // 0 行目は、右の 1 つだけ (極)
        {
            string t = (counts?[i] ?? 0).ToString();
            float sx = Math.Min(Scale, MaxW / (t.Length * dw)), w = t.Length * dw * sx;
            float cx = x0 + ColX[i % 3] * turn, cy = y0 + RowY[i / 3];
            for (int k = 0; k < t.Length; k++)
                sb.Draw(num, new Vector2(cx + (k * dw * sx - w / 2f) * turn, cy - dh * Scale / 2f), new Rectangle((t[k] - '0') * dw, 0, dw, dh), Color.White, 0f, Vector2.Zero, new Vector2(sx * turn, Scale), SpriteEffects.None, 0f);
        }
    }

    // 板の絵。turn = 横のちぢみ (1 = 正面、0 = 真横)。返すのは、ちぢめたあとの左端
    private static float Cell(SpriteBatch sb, Texture2D panel, bool right, int board, float turn)
    {
        float x0 = (right ? Gfx.W - CellPos.X - panel.Width : CellPos.X) + panel.Width * (1 - turn) / 2f;
        sb.Draw(panel, new Vector2(x0, CellPos.Y), new Rectangle(0, board * CellH, panel.Width, CellH), Color.White, 0f, Vector2.Zero, new Vector2(turn, 1f), SpriteEffects.None, 0f);
        return x0;
    }

    // ---- 「むずかしさからえらぶ」の板 (ScorePanel_diff_sort)。銀・金・虹の行に、「王冠の数 / 曲数」。場所は、板の絵の空いている所から (仮)
    private static readonly float[] SortRowY = { 79.5f, 117.5f, 155.5f };
    private const float SortCountX = 141, SortTotalX = 246, SortScale = 0.6f, SortPitch = 23, StarX = 88, StarCy = 38, LevelX = 111;

    /// <summary>counts = 銀・金・虹・曲数。star / level = 星と、★の数の絵。</summary>
    public static void DrawSort(SpriteBatch sb, Texture2D panel, Texture2D? num, Texture2D? star, Texture2D? level, bool right, int course, int[] counts, float turn)
    {
        float x0 = Cell(sb, panel, right, course, turn);
        void Put(Texture2D? t, float x) { if (t != null) sb.Draw(t, new Vector2(x0 + x * turn, CellPos.Y + StarCy - t.Height / 2f), null, Color.White, 0f, Vector2.Zero, new Vector2(turn, 1f), SpriteEffects.None, 0f); }
        Put(star, StarX); Put(level, LevelX);
        if (num == null) return;
        int dw = num.Width / 10;
        void Number(int v, float cx, float cy)
        {
            string s = v.ToString();
            for (int k = 0; k < s.Length; k++)
                sb.Draw(num, new Vector2(x0 + (cx + (k - (s.Length - 1) / 2f) * SortPitch - dw * SortScale / 2f) * turn, CellPos.Y + cy - num.Height * SortScale / 2f), new Rectangle((s[k] - '0') * dw, 0, dw, num.Height), Color.White, 0f, Vector2.Zero, new Vector2(SortScale * turn, SortScale), SpriteEffects.None, 0f);
        }
        for (int r = 0; r < 3; r++) { Number(counts[r], SortCountX, SortRowY[r]); Number(counts[3], SortTotalX, SortRowY[r]); }
    }
}
