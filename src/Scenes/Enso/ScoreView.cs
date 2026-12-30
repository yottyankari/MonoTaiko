using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>
/// スコアと、入った点数の表示。位置と動きは、参考の連番 (60fps) を、数字 1 つずつ測ったもの。
/// 入った点数は、右からすべって来て止まり、右の桁から順に、少し跳ねてスコアへ飛びこむ。2 人プレイの下の段は、上下が反対。
/// </summary>
public sealed class ScoreView
{
    /// <summary>良・可の 1 個の点数。良は 100 万点 ÷ 音符の数を 10 点単位に切り上げ、可はその半分 (1 の位は切り捨て)。</summary>
    public readonly int GoodPoints, OkPoints;
    public int Score { get; private set; } = DevScore;
    private static readonly int DevScore = int.TryParse(Environment.GetEnvironmentVariable("MT_SCORE"), out var v) ? v : 0;       // 開発用: この点数から始める

    private const int CellW = 39, CellH = 50;                                   // minitaiko/score.png: 1 段目 スコア / 2 段目 1P の点数 / 3 段目 2P の点数
    private const float LastX = 234, ScoreStep = 30.2f, AddStep = 29.5f;        // いちばん右の桁の左端と、桁の間隔
    private const float ScoreY = 10, AddY = -47, LowerScoreY = 200, LowerAddY = 258;        // コマの上端 (レーンの上端から)
    // 点数が入ったとき、スコアは、下端はそのままで上に伸びて戻る (1 コマごとの高さ)
    private static readonly float[] Stretch = { 1.09f, 1.18f, 1.15f, 1.12f, 1.09f, 1.06f, 1.03f };
    // 入った点数: 右からのずれと濃さ (1 コマごと。少し行きすぎて戻る)
    private static readonly float[] SlideX = { 98, 77, 56, 35, 14, -8, -5, -2.5f }, SlideAlpha = { 0.15f, 0.35f, 0.55f, 0.75f, 0.94f };
    private const int AddDigits = 6;                                              // 入った点数は、下 6 桁 (10 万の位) だけ出す。1000000 は 000000 (スコアには、そのまま全部入る)
    private const int JumpAt = 17;                                              // 跳ねはじめるコマ
    private const float JumpHeight = 12, Fall = 2.75f;
    private static readonly float[] FallAlpha = { 1, 0.97f, 0.78f, 0.46f, 0.15f };

    private readonly int _side; private readonly bool _lower;
    private readonly List<(int Points, double At)> _adds = new(); private double _at = -9;

    public ScoreView(int notes, int side, bool lower)
    {
        _side = side; _lower = lower;
        GoodPoints = notes > 0 ? (int)((1_000_000L + notes * 10L - 1) / (notes * 10L)) * 10 : 0;
        OkPoints = GoodPoints / 20 * 10;
    }

    /// <summary>段位道場: 前の曲までの点数から始める。</summary>
    public void Resume(int score) => Score = score;
    public void Add(int points, double now)
    {
        if (points <= 0) return;
        Score += points; _at = now; _adds.Add((points, now));
    }

    /// <summary>入った点数。太鼓の板より後ろに描く (飛びこむと、板に隠れる)。</summary>
    public void DrawAdds(SpriteBatch sb, EnsoAssets a, float top, double now)
    {
        _adds.RemoveAll(x => Frame(now, x.At) > 60);
        if (a.ScoreNumber is not { } tex) return;
        foreach (var (points, at) in _adds)
        {
            int f = Frame(now, at); string s = points.ToString(); if (s.Length > AddDigits) s = s[^AddDigits..];
            float dx = f < SlideX.Length ? SlideX[Math.Max(f, 0)] : 0, y = top + (_lower ? LowerAddY : AddY);
            for (int i = 0; i < s.Length; i++)
            {
                int fromRight = s.Length - 1 - i, j = f - JumpAt + 1, rise = 4 + fromRight;       // 左の桁ほど、ゆっくり上がる
                float up = 0, alpha = f < SlideAlpha.Length ? SlideAlpha[Math.Max(f, 0)] : 1;
                if (j > rise)
                {
                    int m = j - rise; if (m >= FallAlpha.Length) continue;
                    up = JumpHeight - Fall * m * m; alpha = FallAlpha[m];
                }
                else if (j > 0) { float r = 1 - j / (float)rise; up = JumpHeight * (1 - r * r); }
                sb.Draw(tex, new Vector2(LastX - fromRight * AddStep + dx, y + (_lower ? up : -up)), Cell(s[i], 1 + _side), Color.White * alpha);
            }
        }
    }

    /// <summary>スコア。太鼓の板の前に描く。</summary>
    public void Draw(SpriteBatch sb, EnsoAssets a, float top, double now)
    {
        if (a.ScoreNumber is not { } tex) return;
        int f = Frame(now, _at); float h = f >= 0 && f < Stretch.Length ? Stretch[f] : 1, bottom = top + (_lower ? LowerScoreY : ScoreY) + CellH;
        string s = Score.ToString();
        for (int i = 0; i < s.Length; i++)
            sb.Draw(tex, new Vector2(LastX - (s.Length - 1 - i) * ScoreStep, bottom), Cell(s[i], 0), Color.White, 0, new Vector2(0, CellH), new Vector2(1, h), SpriteEffects.None, 0);
    }

    // 自己ベストの光 (加算): 数字の 1 つずつに、丸い光を重ねる
    private const int GlowRow = 1, GlowH = 70;                                   // bestscore_effect.png: 1 段目 横長の光 / 2 段目 丸い光
    private const float GlowX = 18.5f, GlowY = 30, GlowScale = 1.2f;             // 数字のコマの左上から、光の真ん中まで
    public void DrawGlow(SpriteBatch sb, EnsoAssets a, float top, float alpha)
    {
        if (alpha <= 0 || a.BestGlow is not { } tex) return;
        var src = new Rectangle(0, GlowRow * GlowH, tex.Width, GlowH); int n = Score.ToString().Length; float y = top + (_lower ? LowerScoreY : ScoreY) + GlowY;
        for (int i = 0; i < n; i++) sb.Draw(tex, new Vector2(LastX - i * ScoreStep + GlowX, y), src, Color.White * alpha, 0, new Vector2(src.Width / 2f, GlowH / 2f + 3), GlowScale, SpriteEffects.None, 0);
    }
    /// <summary>1 人プレイの段と比べた、数字の場所のずれ。</summary>
    public float ShiftY => _lower ? LowerScoreY - ScoreY : 0;

    private static int Frame(double now, double at) => (int)Math.Floor((now - at) * 60 + 1e-6);
    private static Rectangle Cell(char c, int row) => new((c - '0') * CellW, row * CellH, CellW, CellH);
}
