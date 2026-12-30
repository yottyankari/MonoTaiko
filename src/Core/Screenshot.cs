using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;

namespace MonoTaiko;

/// <summary>F12 のスクリーンショット。仮想解像度 (1920x1080) の画面を、実行ファイルの横の Screenshots フォルダに PNG で保存する。</summary>
public static class Screenshot
{
    private static bool _requested;

    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Screenshots");

    public static void Request() => _requested = true;

    /// <summary>描き終えた画面 (仮想解像度の描画先) を、依頼があれば保存する。画素を読むところまでを描画のスレッドで、PNG にして書くのは別のスレッドで行う (止まらないように)。</summary>
    public static void SaveIfRequested(RenderTarget2D target)
    {
        if (!_requested) return;
        _requested = false;
        int w = target.Width, h = target.Height;
        var px = new Microsoft.Xna.Framework.Color[w * h];
        target.GetData(px);
        string path = Path.Combine(Folder, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");

        Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(Folder);
                using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                var bytes = new byte[w * h * 4];
                for (int i = 0; i < px.Length; i++)
                {
                    var c = px[i];
                    bytes[i * 4] = c.B; bytes[i * 4 + 1] = c.G; bytes[i * 4 + 2] = c.R; bytes[i * 4 + 3] = 255;   // 不透明で保存
                }
                System.Runtime.InteropServices.Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
                bmp.UnlockBits(data);
                bmp.Save(path, ImageFormat.Png);
                Console.WriteLine($"[Screenshot] {path}");
            }
            catch (Exception e) { Console.WriteLine($"[Screenshot] 保存できませんでした ({e.Message})"); }
        });
    }
}
