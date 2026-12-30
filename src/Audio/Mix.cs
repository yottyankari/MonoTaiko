using System;
using NAudio.Wave;

namespace MonoTaiko;

/// <summary>設定の音量を、音の信号にかける大きさ (0〜1) にしたもの。機器の音量は、さわらない (Windows の音量ミキサーに残るため)。</summary>
public static class Mix
{
    public static volatile float Song = 1, Bgm = 1, Se = 1;

    /// <summary>設定を読んだとき・変えたときに呼ぶ。鳴っている音にも、すぐ効く。</summary>
    public static void Apply()
    {
        var s = Settings.Current; float P(int v) => Math.Clamp(v, 0, 100) / 100f; float all = P(s.VolumeMaster);
        Song = all * P(s.VolumeSong); Bgm = all * P(s.VolumeBgm); Se = all * P(s.VolumeSe);
    }

    /// <summary>g0 から g へ、なめらかに変えながら、かける (段々にすると、プツプツ鳴る)。</summary>
    public static void Scale(Span<float> b, float g0, float g) { if (g0 == 1 && g == 1) return; for (int i = 0; i < b.Length; i++) b[i] *= g0 + (g - g0) * i / b.Length; }

    /// <summary>BGM (タイトルの動画の音など) か、効果音の音量をかけて流す。</summary>
    public sealed class Scaled(ISampleProvider inner, bool se) : ISampleProvider
    {
        private float _g = se ? Se : Bgm;
        public WaveFormat WaveFormat => inner.WaveFormat;
        public int Read(Span<float> buffer) { int n = inner.Read(buffer); float g = se ? Se : Bgm; Scale(buffer[..n], _g, g); _g = g; return n; }
    }
}
