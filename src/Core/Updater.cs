using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MonoTaiko;

/// <summary>
/// 新しいバージョンの確認と、更新。
/// 起動したときに GitHub の Release の番号を見る (送るのは「MonoTaiko」という名前だけ)。ダウンロードするのは、遊ぶ人が決めたときだけ。
/// zip を _update に展開 → 新しい exe を --apply-update で起動 → 前の exe が終わるのを待って、ファイルを入れかえ → 起動しなおす。
/// Saves・Config.json には、さわらない。入れかえる前のファイルは「前のバージョン」に残す。
/// </summary>
public static class Updater
{
    public enum Phase { None, Found, Downloading, Ready, Failed }
    private const string Repo = "https://github.com/yottyankari/MonoTaiko/", ApplyArg = "--apply-update", WorkName = "_update", BackupName = "前のバージョン";
    private const long MaxZip = 1L << 30;
    // 開発用: MT_UPDATEAPI で、自分の PC の中のサーバーに変える (ほかの場所は使えない)
    private static readonly string? Dev = Environment.GetEnvironmentVariable("MT_UPDATEAPI") is { } d && Uri.TryCreate(d, UriKind.Absolute, out var u) && u.IsLoopback ? d : null;
    public static readonly string PageUrl = Repo + "releases/latest";

    private static string App => Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
    private static string Work => Path.Combine(App, WorkName);
    public static Version Current { get; } = Trim(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0));
    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static Phase State { get; private set; }
    public static string Latest { get; private set; } = "";
    public static double Progress { get; private set; }
    public static string Error { get; private set; } = "";
    private static string _url = "", _hash = ""; private static long _size; private static CancellationTokenSource? _cancel;

    /// <summary>ソースからビルドしたものは、更新しない (作っている途中のファイルを、上書きしないように)。</summary>
    private static bool FromSource()
    {
        for (var d = new DirectoryInfo(App); d != null; d = d.Parent) if (File.Exists(Path.Combine(d.FullName, "MonoTaiko.csproj"))) return true;
        return false;
    }

    /// <summary>起動したとき: 前の更新のあとかたづけと、新しいバージョンの確認。うしろでするので、つながらなくても待たない。</summary>
    public static void Start()
    {
        if (FromSource()) return;
        Task.Run(async () =>
        {
            for (int i = 0; i < 10 && Directory.Exists(Work); i++) { try { Directory.Delete(Work, true); } catch { await Task.Delay(1000); } }      // 入れかえた exe が終わるまで、消せない
            if (!Settings.Current.CheckUpdate) return;
            try
            {
                using var http = Client(TimeSpan.FromSeconds(15));
                using var doc = JsonDocument.Parse(await http.GetStringAsync(Dev ?? "https://api.github.com/repos/yottyankari/MonoTaiko/releases/latest"));
                var r = doc.RootElement; string tag = r.GetProperty("tag_name").GetString() ?? "";
                if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v) || Trim(v) <= Current) { Console.WriteLine($"[update] 最新 ({Current})"); return; }
                foreach (var a in r.GetProperty("assets").EnumerateArray())
                {
                    string name = a.GetProperty("name").GetString() ?? "", url = a.GetProperty("browser_download_url").GetString() ?? "", hash = a.TryGetProperty("digest", out var h) ? h.GetString() ?? "" : "";
                    if (!name.StartsWith("MonoTaiko", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!url.StartsWith(Repo + "releases/download/", StringComparison.Ordinal) && !(Dev != null && new Uri(url).IsLoopback)) continue;
                    _url = url; _size = a.GetProperty("size").GetInt64(); _hash = hash.StartsWith("sha256:") ? hash[7..] : ""; break;
                }
                Latest = Trim(v).ToString(); State = Phase.Found; Console.WriteLine($"[update] {Current} → {Latest}");
            }
            catch (Exception e) { Console.WriteLine($"[update] 確認できませんでした ({e.Message})"); }
        });
    }
    private static HttpClient Client(TimeSpan timeout) { var c = new HttpClient { Timeout = timeout }; c.DefaultRequestHeaders.UserAgent.ParseAdd("MonoTaiko"); return c; }

    /// <summary>ダウンロードして、展開する。できたら State が Ready になる。</summary>
    public static void Download()
    {
        if (State is not (Phase.Found or Phase.Failed)) return;
        State = Phase.Downloading; Progress = 0; var cts = _cancel = new CancellationTokenSource();
        Task.Run(async () =>
        {
            try
            {
                if (_url.Length == 0 || _hash.Length == 0 || _size is <= 0 or > MaxZip) throw new InvalidDataException("更新のファイルが見つかりません");
                if (Directory.Exists(Work)) Directory.Delete(Work, true);
                Directory.CreateDirectory(Work); string zip = Path.Combine(Work, "download.zip");
                using (var http = Client(TimeSpan.FromMinutes(30)))
                using (var res = await http.GetAsync(_url, HttpCompletionOption.ResponseHeadersRead, cts.Token))
                {
                    res.EnsureSuccessStatusCode();
                    using var from = await res.Content.ReadAsStreamAsync(cts.Token); using var to = File.Create(zip);
                    var buf = new byte[1 << 16]; long n = 0;
                    for (int c; (c = await from.ReadAsync(buf, cts.Token)) > 0;) { n += c; if (n > _size) throw new InvalidDataException("ファイルの大きさが違います"); to.Write(buf, 0, c); Progress = 0.9 * n / _size; }
                }
                using (var s = File.OpenRead(zip)) if (!Convert.ToHexString(SHA256.HashData(s)).Equals(_hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("ダウンロードしたファイルが、こわれています");
                System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                ZipFile.ExtractToDirectory(zip, Path.Combine(Work, "new"), System.Text.Encoding.GetEncoding(932));      // UTF-8 の印がない zip は、日本語の Windows で作ったもの
                File.Delete(zip); cts.Token.ThrowIfCancellationRequested();
                if (NewExe() == null) throw new InvalidDataException("zip の中に MonoTaiko.exe がありません");
                Progress = 1; State = Phase.Ready;
            }
            catch (OperationCanceledException) { State = Phase.Found; Clean(); }
            catch (Exception e) { Error = e.Message; State = Phase.Failed; Console.WriteLine($"[update] {e}"); Clean(); }
        });
        static void Clean() { try { if (Directory.Exists(Work)) Directory.Delete(Work, true); } catch { } }
    }
    public static void Cancel() => _cancel?.Cancel();
    private static string? NewExe()
    {
        string root = Path.Combine(Work, "new");
        return new[] { root }.Concat(Directory.GetDirectories(root)).Select(x => Path.Combine(x, "MonoTaiko.exe")).FirstOrDefault(File.Exists);
    }

    /// <summary>新しいほうの exe を起動する。このあと、すぐに終わること。</summary>
    public static bool Launch()
    {
        try
        {
            var p = new ProcessStartInfo(NewExe()!) { UseShellExecute = false }; p.ArgumentList.Add(ApplyArg); p.ArgumentList.Add(App); p.ArgumentList.Add(Environment.ProcessId.ToString());
            return Process.Start(p) != null;
        }
        catch (Exception e) { Error = e.Message; State = Phase.Failed; return false; }
    }

    // ---- ここからは、新しいほうの exe (_update の中) がする ----
    /// <summary>更新のために起動されたのなら、ファイルを入れかえて true。</summary>
    public static bool TryApply(string[] args)
    {
        if (args.Length != 3 || args[0] != ApplyArg) return false;
        string to = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[1])), from = App;
        if (!from.StartsWith(Path.Combine(to, WorkName) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(to, "MonoTaiko.exe"))) return true;      // 自分がいる _update の、親だけ
        if (int.TryParse(args[2], out int pid)) try { using var p = Process.GetProcessById(pid); if (!p.WaitForExit(60000)) return true; } catch (ArgumentException) { }
        try { Replace(from, to); }
        catch (Exception e)
        {
            System.Windows.Forms.MessageBox.Show($"更新できなかったので、前のバージョンにもどしました。\n{e.Message}\n\n{PageUrl} から、手で入れてください。", "MonoTaiko");
        }
        Process.Start(new ProcessStartInfo(Path.Combine(to, "MonoTaiko.exe")) { UseShellExecute = false, WorkingDirectory = to });
        return true;
    }
    private static void Replace(string from, string to)
    {
        string old = Path.Combine(to, BackupName); if (Directory.Exists(old)) Directory.Delete(old, true);
        var added = new List<string>(); var moved = new List<(string Old, string Path)>();
        try
        {
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(from, f), dst = Path.Combine(to, rel), top = rel.Split(Path.DirectorySeparatorChar)[0]; bool has = File.Exists(dst);
                if (top.Equals("Saves", StringComparison.OrdinalIgnoreCase) || rel.Equals("Config.json", StringComparison.OrdinalIgnoreCase) || rel.Equals("skinconfig.json", StringComparison.OrdinalIgnoreCase)) continue;      // 記録と設定
                if (top.Equals("songs", StringComparison.OrdinalIgnoreCase) && !has) continue;      // 消したサンプルの曲は、もどさない
                if (has)
                {
                    if (Same(f, dst)) continue;
                    string b = Path.Combine(old, rel); Directory.CreateDirectory(Path.GetDirectoryName(b)!); Retry(() => File.Move(dst, b)); moved.Add((b, dst));
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!); added.Add(dst); File.Copy(f, dst, true);
            }
        }
        catch
        {
            foreach (var a in added) try { File.Delete(a); } catch { }
            foreach (var (b, p) in moved) try { File.Move(b, p, true); } catch { }
            throw;
        }
        static void Retry(Action a) { for (int i = 0; ; i++) try { a(); return; } catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(250); } }      // ウイルス対策ソフトなどが、少しのあいだ開いていることがある
        static bool Same(string a, string b) => new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }
}
