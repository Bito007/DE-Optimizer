using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DEOptimizer.Core
{
    public class PingResult
    {
        public int Sent, Lost; public double Avg, Jitter;
        public bool Answered => Sent > Lost;
        public int LossPct => Sent == 0 ? 0 : (int)Math.Ceiling(100.0 * Lost / Sent);
    }

    public class DnsResult
    {
        public string Name; public IPAddress Address; public string Second; public bool Current;
        /// <summary>Tempo de resposta típico em ms; nulo se não respondeu.</summary>
        public double? Ms;
    }

    /// <summary>Teste de rede. Só mede: não muda nenhuma configuração do Windows.</summary>
    public static class NetTest
    {
        static NetworkInterface ActiveNic()
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .FirstOrDefault(n => Gateway(n) != null);
        }
        static IPAddress Gateway(NetworkInterface n) =>
            n?.GetIPProperties().GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));

        public static bool Connected { get { try { return ActiveNic() != null; } catch { return false; } } }
        public static bool IsWifi { get { try { return ActiveNic()?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211; } catch { return false; } } }

        static PingResult PingMany(IPAddress host, int count, Action step)
        {
            var r = new PingResult(); var times = new List<long>();
            using (var p = new Ping())
                for (int i = 0; i < count; i++)
                {
                    long wait = 200;
                    try
                    {
                        r.Sent++;
                        var a = p.Send(host, 1000);
                        if (a.Status == IPStatus.Success) { times.Add(a.RoundtripTime); wait -= a.RoundtripTime; } else r.Lost++;
                    }
                    catch { r.Lost++; }
                    step?.Invoke();
                    if (wait > 0) Thread.Sleep((int)wait);
                }
            if (times.Count > 0) r.Avg = times.Average();
            if (times.Count > 1) r.Jitter = times.Zip(times.Skip(1), (a, b) => (double)Math.Abs(a - b)).Average();
            return r;
        }

        /// <summary>Mede ao mesmo tempo o roteador e a internet, para saber de quem é o problema.</summary>
        public static (PingResult internet, PingResult router) Ping(Action<int> progress)
        {
            const int n = 30; int done = 0;
            Action step = () => progress?.Invoke(Interlocked.Increment(ref done) * 100 / n);
            var gw = Gateway(ActiveNic());
            var a = Task.Run(() => PingMany(IPAddress.Parse("1.1.1.1"), n, step));
            var b = Task.Run(() => PingMany(IPAddress.Parse("8.8.8.8"), n, null));
            var c = Task.Run(() => gw == null ? new PingResult() : PingMany(gw, n, null));
            Task.WaitAll(a, b, c);
            // Se um dos dois servidores estiver ruim ou bloqueado, o outro mostra como a internet está de verdade
            var best = new[] { a.Result, b.Result }.OrderBy(x => x.LossPct).ThenBy(x => x.Avg).First();
            return (best, c.Result);
        }

        // ───────────── DNS ─────────────
        static readonly string[] Sites = { "google.com", "youtube.com", "roblox.com", "steampowered.com", "discord.com", "epicgames.com", "instagram.com", "globo.com", "microsoft.com" };

        public static List<DnsResult> Dns()
        {
            var list = new List<DnsResult>
            {
                new DnsResult { Name = "Cloudflare", Address = IPAddress.Parse("1.1.1.1"), Second = "1.0.0.1" },
                new DnsResult { Name = "Google", Address = IPAddress.Parse("8.8.8.8"), Second = "8.8.4.4" },
                new DnsResult { Name = "Quad9", Address = IPAddress.Parse("9.9.9.9"), Second = "149.112.112.112" },
                new DnsResult { Name = "OpenDNS", Address = IPAddress.Parse("208.67.222.222"), Second = "208.67.220.220" },
            };
            try
            {
                var cur = ActiveNic()?.GetIPProperties().DnsAddresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).FirstOrDefault();
                if (cur != null)
                {
                    var same = list.FirstOrDefault(d => d.Address.Equals(cur) || d.Second == cur.ToString());
                    if (same != null) same.Current = true; else list.Insert(0, new DnsResult { Name = "O que você usa hoje", Address = cur, Current = true });
                }
            }
            catch (Exception ex) { Log.Error("DNS atual", ex); }
            Task.WaitAll(list.Select(d => Task.Run(() => d.Ms = Measure(d.Address))).ToArray());
            return list.OrderBy(d => d.Ms ?? double.MaxValue).ToList();
        }

        static double? Measure(IPAddress server)
        {
            Ask(server, Sites[0]); // a primeira pergunta "acorda" o caminho e não conta
            var t = new List<double>(); int fail = 0;
            foreach (var s in Sites) { var ms = Ask(server, s); if (ms != null) t.Add(ms.Value); else if (++fail >= 3) return null; }
            t.Sort();
            return t[t.Count / 2];
        }

        /// <summary>Faz uma pergunta DNS simples (tipo A) direto ao servidor e mede o tempo.</summary>
        static double? Ask(IPAddress server, string host)
        {
            try
            {
                int id = Guid.NewGuid().GetHashCode() & 0xFFFF;
                var q = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
                foreach (var part in host.Split('.')) { q.Add((byte)part.Length); q.AddRange(Encoding.ASCII.GetBytes(part)); }
                q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
                using (var u = new UdpClient(server.AddressFamily))
                {
                    u.Client.ReceiveTimeout = 1000; u.Connect(server, 53);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    u.Send(q.ToArray(), q.Count);
                    IPEndPoint from = null; var a = u.Receive(ref from);
                    double ms = sw.Elapsed.TotalMilliseconds;
                    return a.Length > 12 && a[0] == q[0] && a[1] == q[1] && (a[3] & 15) == 0 ? ms : (double?)null;
                }
            }
            catch { return null; }
        }
    }
}
