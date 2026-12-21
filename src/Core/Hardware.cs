using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;

namespace DEOptimizer.Core
{
    /// <summary>Coleta informações detalhadas do PC para a tela inicial.</summary>
    public static class Hardware
    {
        static IEnumerable<ManagementObject> Query(string wql, string scope = null)
        {
            ManagementObjectSearcher s = null;
            try { s = scope != null ? new ManagementObjectSearcher(scope, wql) : new ManagementObjectSearcher(wql); return s.Get().Cast<ManagementObject>().ToList(); }
            catch { return new List<ManagementObject>(); }
        }

        public static string Cpu()
        {
            string name = SysInfo.Cpu;
            int logical = Environment.ProcessorCount, physical = 0, clock = 0;
            try
            {
                foreach (var o in Query("SELECT NumberOfCores, MaxClockSpeed FROM Win32_Processor"))
                {
                    physical += Convert.ToInt32(o["NumberOfCores"] ?? 0);
                    clock = Math.Max(clock, Convert.ToInt32(o["MaxClockSpeed"] ?? 0));
                }
            }
            catch { }
            string cores = physical > 0 ? $"{physical} núcleos / {logical} threads" : $"{logical} threads";
            string ghz = clock > 0 ? $"  ·  {clock / 1000.0:0.0} GHz" : "";
            return $"{name}  ({cores}{ghz})";
        }

        public static string Ram()
        {
            double totalGB = SysInfo.Ram().totalGB;
            int speed = 0, sticks = 0; string type = null;
            try
            {
                foreach (var o in Query("SELECT Speed, SMBIOSMemoryType FROM Win32_PhysicalMemory"))
                {
                    sticks++;
                    speed = Math.Max(speed, Convert.ToInt32(o["Speed"] ?? 0));
                    type = type ?? MemType(Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0));
                }
            }
            catch { }
            string extra = "";
            if (type != null) extra += "  ·  " + type;
            if (speed > 0) extra += $"  ·  {speed} MHz";
            if (sticks > 0) extra += $"  ·  {sticks} pente(s)";
            return $"{totalGB:0.#} GB{extra}";
        }

        static string MemType(int t)
        {
            switch (t) { case 20: return "DDR"; case 21: return "DDR2"; case 24: return "DDR3"; case 26: return "DDR4"; case 34: case 35: return "DDR5"; default: return null; }
        }

        public static string Gpu() => SysInfo.Gpu;

        public static string Disk()
        {
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                string type = DiskType();
                return $"{type}{(type != "" ? "  ·  " : "")}{d.AvailableFreeSpace / 1073741824.0:0.#} GB livres de {d.TotalSize / 1073741824.0:0} GB";
            }
            catch { return "—"; }
        }

        static string DiskType()
        {
            try
            {
                foreach (var o in Query("SELECT MediaType FROM MSFT_PhysicalDisk", @"\\.\root\Microsoft\Windows\Storage"))
                {
                    int mt = Convert.ToInt32(o["MediaType"] ?? 0);
                    if (mt == 4) return "SSD";
                    if (mt == 3) return "HD (disco rígido)";
                    if (mt == 5) return "SCM";
                }
            }
            catch { }
            return "";
        }

        public static string Network()
        {
            try
            {
                var up = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                        && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .ToList();
                if (up.Count == 0) return "Sem conexão ativa";
                var n = up.OrderByDescending(x => x.Speed).First();
                string kind = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Cabo (Ethernet)";
                string spd = n.Speed > 0 ? $"  ·  {n.Speed / 1_000_000} Mbps" : "";
                string name = n.Name;
                return $"{kind}  ·  {name}{spd}";
            }
            catch { return "—"; }
        }

        public static string Uptime()
        {
            try
            {
                var ts = TimeSpan.FromMilliseconds(Native.GetTickCount64());
                if (ts.TotalDays >= 1) return $"{(int)ts.TotalDays}d {ts.Hours}h {ts.Minutes}min";
                return $"{ts.Hours}h {ts.Minutes}min";
            }
            catch { return "—"; }
        }

        public static int ProcessCount() { try { return System.Diagnostics.Process.GetProcesses().Length; } catch { return 0; } }

        /// <summary>Linhas (rótulo, valor) para exibir em "Este computador".</summary>
        public static List<(string, string)> Rows()
        {
            return new List<(string, string)>
            {
                ("Processador", Cpu()),
                ("Placa de vídeo", Gpu()),
                ("Memória RAM", Ram()),
                ("Disco do sistema", Disk()),
                ("Rede", Network()),
                ("Sistema", WinVer.Name),
                ("Ligado há", Uptime()),
                ("Processos em execução", ProcessCount().ToString()),
            };
        }
    }

    /// <summary>Um "quadro" do estado do PC, para comparar antes e depois das otimizações.</summary>
    public class Snapshot
    {
        public DateTime When;
        public int OptsActive, OptsTotal, StartupEnabled, Processes;
        public int RamUsedPct;
        public double FreeDiskGB;

        public static Snapshot Capture()
        {
            var s = new Snapshot { When = DateTime.Now };
            try
            {
                var tweaks = Catalog.Available.ToList();
                s.OptsTotal = tweaks.Count;
                s.OptsActive = tweaks.Count(t => t.SafeCheck());
            }
            catch { }
            try { s.StartupEnabled = Startup.List().Count(i => i.Enabled); } catch { }
            try { s.Processes = Hardware.ProcessCount(); } catch { }
            try { s.RamUsedPct = SysInfo.Ram().pct; } catch { }
            try { var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)); s.FreeDiskGB = d.AvailableFreeSpace / 1073741824.0; } catch { }
            return s;
        }

        public string Serialize() => string.Join("|", When.ToBinary(), OptsActive, OptsTotal, StartupEnabled, Processes, RamUsedPct, FreeDiskGB.ToString(System.Globalization.CultureInfo.InvariantCulture));

        public static Snapshot Load()
        {
            var raw = Reg.AppGet("Baseline");
            if (string.IsNullOrEmpty(raw)) return null;
            var p = raw.Split('|');
            if (p.Length < 7) return null;
            try
            {
                return new Snapshot
                {
                    When = DateTime.FromBinary(long.Parse(p[0])),
                    OptsActive = int.Parse(p[1]), OptsTotal = int.Parse(p[2]), StartupEnabled = int.Parse(p[3]),
                    Processes = int.Parse(p[4]), RamUsedPct = int.Parse(p[5]),
                    FreeDiskGB = double.Parse(p[6], System.Globalization.CultureInfo.InvariantCulture)
                };
            }
            catch { return null; }
        }

        public void Save() => Reg.AppSet("Baseline", Serialize());
        public static void Clear() => Reg.AppSet("Baseline", "");
    }
}
