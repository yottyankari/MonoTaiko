using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MonoTaiko;

/// <summary>部屋を作る・さがす。作った人は、1 秒ごとに LAN の全体へ「ここにいます」と知らせ (UDP)、さがす人は、それを聞く。つなぐのは TCP。</summary>
public sealed class LanRoom : IDisposable
{
    private const int FindPort = 47820, RoomPort = 47821, PortTries = 10; private const string App = "MonoTaikoLAN";
    public sealed record Room(string Id, string Name, IPEndPoint At, double Seen);
    private sealed class Notice { public string App { get; set; } = ""; public int Ver { get; set; } public string Id { get; set; } = ""; public string Name { get; set; } = ""; public int Port { get; set; } }

    private readonly CancellationTokenSource _stop = new(); private TcpListener? _listener; private UdpClient? _udp;
    private readonly ConcurrentDictionary<string, Room> _rooms = new(); private readonly ConcurrentQueue<TcpClient> _came = new();
    /// <summary>うまくいかなかったわけ (なければ null)。</summary>
    public string? Error { get; private set; }
    public int Port { get; private set; }

    public static LanRoom Host(string name)
    {
        var r = new LanRoom();
        for (int i = 0; i < PortTries && r._listener == null; i++)
            try { var l = new TcpListener(IPAddress.Any, RoomPort + i); l.ExclusiveAddressUse = true; l.Start(2); r._listener = l; r.Port = RoomPort + i; } catch (SocketException) { }
        if (r._listener == null) { r.Error = "部屋を作れませんでした"; return r; }
        Task.Run(r.Accept); Task.Run(() => r.Announce(name)); Console.WriteLine($"[lan] 部屋を作った ポート {r.Port}");
        return r;
    }
    public static LanRoom Find()
    {
        var r = new LanRoom();
        try
        {
            r._udp = new UdpClient(AddressFamily.InterNetwork); r._udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            r._udp.Client.Bind(new IPEndPoint(IPAddress.Any, FindPort)); Task.Run(r.Listen);
        }
        catch (Exception e) { Console.WriteLine($"[lan] さがせません ({e.Message})"); r.Error = "部屋をさがせませんでした"; }
        return r;
    }

    /// <summary>LAN か VPN のアドレスか。インターネットごしの対戦では曲を送らないと決めたので、それ以外とはつながない。</summary>
    public static bool IsLan(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (a.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = a.GetAddressBytes();
        return b[0] is 10 or 127 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] is >= 64 and < 128 || b[0] is 25 or 26;       // 100.64〜 = Tailscale、25 = Hamachi、26 = Radmin VPN
    }

    private static IEnumerable<UnicastIPAddressInformation> Addresses()
        => NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && IsLan(a.Address));
    /// <summary>この PC の、LAN でのアドレス (相手に、手で入れてもらうとき用)。</summary>
    public static string[] MyAddresses() { try { return Addresses().Select(a => a.Address).Where(a => !IPAddress.IsLoopback(a) && a.GetAddressBytes()[0] != 169).Select(a => a.ToString()).Distinct().ToArray(); } catch { return Array.Empty<string>(); } }

    private async Task Accept()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var c = await _listener!.AcceptTcpClientAsync(_stop.Token);
                if (c.Client.RemoteEndPoint is IPEndPoint p && IsLan(p.Address)) _came.Enqueue(c); else c.Close();
            }
        }
        catch { }
    }

    private async Task Announce(string name)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new Notice { App = App, Ver = LanMatch.Version, Id = Guid.NewGuid().ToString("N"), Name = name, Port = Port });
        using var u = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        while (!_stop.IsCancellationRequested)
        {
            var to = new HashSet<IPAddress> { IPAddress.Loopback };
            try { foreach (var a in Addresses()) { var ip = a.Address.GetAddressBytes(); var m = a.IPv4Mask.GetAddressBytes(); to.Add(new IPAddress(ip.Select((x, i) => (byte)(x | ~m[i])).ToArray())); } } catch { }
            foreach (var ip in to) try { await u.SendAsync(data, new IPEndPoint(ip, FindPort)); } catch { }
            try { await Task.Delay(1000, _stop.Token); } catch { }
        }
    }

    private async Task Listen()
    {
        while (!_stop.IsCancellationRequested)
            try
            {
                var r = await _udp!.ReceiveAsync(_stop.Token); if (r.Buffer.Length > 2000 || !IsLan(r.RemoteEndPoint.Address) || _rooms.Count > 50) continue;
                var n = JsonSerializer.Deserialize<Notice>(r.Buffer); if (n == null || n.App != App || n.Ver != LanMatch.Version || n.Port is < 1 or > 65535 || n.Id is not { Length: 32 }) continue;
                var at = _rooms.TryGetValue(n.Id, out var old) && !IPAddress.IsLoopback(old.At.Address) ? old.At : new IPEndPoint(r.RemoteEndPoint.Address, n.Port);
                _rooms[n.Id] = new Room(n.Id, LanMatch.Clean(n.Name, 40), at, Env.Now);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch { }
    }

    /// <summary>いま見えている部屋 (4 秒知らせがなければ、消える)。</summary>
    public List<Room> Rooms() { foreach (var r in _rooms.Values) if (Env.Now - r.Seen > 4) _rooms.TryRemove(r.Id, out _); return _rooms.Values.OrderBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.Id, StringComparer.Ordinal).ToList(); }

    /// <summary>だれかが来ていれば、その線。</summary>
    public TcpClient? Came() => _came.TryDequeue(out var c) ? c : null;

    public static async Task<TcpClient> Join(IPEndPoint at)
    {
        if (!IsLan(at.Address)) throw new InvalidOperationException("LAN のアドレスではありません");
        var c = new TcpClient(AddressFamily.InterNetwork);
        try { using var t = new CancellationTokenSource(TimeSpan.FromSeconds(5)); await c.ConnectAsync(at, t.Token); return c; } catch { c.Dispose(); throw; }
    }
    /// <summary>「192.168.0.5」か「192.168.0.5:47821」。</summary>
    public static IPEndPoint? Parse(string s)
    {
        var p = s.Trim().Split(':'); if (p.Length > 2 || p[0].Split('.').Length != 4 || !IPAddress.TryParse(p[0], out var ip) || !IsLan(ip)) return null;
        int port = RoomPort; if (p.Length == 2 && (!int.TryParse(p[1], out port) || port is < 1 or > 65535)) return null;
        return new IPEndPoint(ip, port);
    }

    public void Dispose() { _stop.Cancel(); try { _listener?.Stop(); } catch { } _udp?.Dispose(); while (_came.TryDequeue(out var c)) c.Dispose(); }
}
