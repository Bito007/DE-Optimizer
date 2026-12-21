using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DEOptimizer.Core
{
    public class BrowserInfo
    {
        public string Exe, Name;
        public bool Installed;
        public int Processes;
        public double RamMB;
        public bool Foreground;
        public bool IsApp; // Discord, Spotify… (Electron/WebView)
    }

    /// <summary>
    /// Otimizador de navegadores (técnica do Firemin, para QUALQUER navegador):
    /// • libera a RAM (working set) dos processos do navegador em intervalos;
    /// • navegador fora de foco: prioridade abaixo do normal + Modo Eficiência (EcoQoS) do Windows;
    /// • volta tudo ao normal quando você clica no navegador ou desliga a função.
    /// Navegadores são descobertos pela lista oficial do Windows (StartMenuInternet) + uma lista conhecida.
    /// </summary>
    public static class BrowserOptimizer
    {
        static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["chrome"] = "Google Chrome", ["msedge"] = "Microsoft Edge", ["firefox"] = "Mozilla Firefox",
            ["brave"] = "Brave", ["opera"] = "Opera / Opera GX", ["vivaldi"] = "Vivaldi", ["browser"] = "Yandex",
            ["waterfox"] = "Waterfox", ["librewolf"] = "LibreWolf", ["floorp"] = "Floorp", ["zen"] = "Zen Browser",
            ["thorium"] = "Thorium", ["chromium"] = "Chromium", ["arc"] = "Arc", ["whale"] = "Naver Whale",
            ["palemoon"] = "Pale Moon", ["seamonkey"] = "SeaMonkey", ["maxthon"] = "Maxthon", ["duckduckgo"] = "DuckDuckGo",
            ["iridium"] = "Iridium", ["cent"] = "Cent Browser", ["slimjet"] = "Slimjet", ["mercury"] = "Mercury",
        };

        static readonly Dictionary<string, string> Apps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["discord"] = "Discord", ["spotify"] = "Spotify", ["msedgewebview2"] = "WebView2 (widgets, apps)",
            ["ms-teams"] = "Microsoft Teams", ["teams"] = "Microsoft Teams (clássico)", ["slack"] = "Slack",
            ["whatsapp"] = "WhatsApp", ["steamwebhelper"] = "Steam (navegador interno)", ["epicwebhelper"] = "Epic Games (navegador interno)",
        };

        // ── Configurações (registro do app) ──
        public static bool Enabled { get => Reg.AppGet("BrOpt") == "1" || Reg.AppGet("RamBrowsers") == "1"; set { Reg.AppSet("BrOpt", value ? "1" : "0"); Reg.AppSet("RamBrowsers", "0"); if (!value) RestoreAll(); } }
        public static bool Background { get => Reg.AppGet("BrBg") != "0"; set { Reg.AppSet("BrBg", value ? "1" : "0"); if (!value) RestoreAll(); } }
        public static bool SkipActive { get => Reg.AppGet("BrSkipActive") != "0"; set => Reg.AppSet("BrSkipActive", value ? "1" : "0"); }
        public static bool IncludeApps { get => Reg.AppGet("BrApps") == "1"; set => Reg.AppSet("BrApps", value ? "1" : "0"); }
        public static int IntervalSec
        {
            get => int.TryParse(Reg.AppGet("BrInterval"), out var s) && s >= 5 ? s : 30;
            set => Reg.AppSet("BrInterval", value.ToString());
        }

        public static double TotalFreedMB { get; private set; }
        public static DateTime LastTrim { get; private set; } = DateTime.MinValue;

        // ── Navegadores instalados (lista oficial do Windows) ──
        static Dictionary<string, string> _installed;
        public static Dictionary<string, string> Installed
        {
            get
            {
                if (_installed != null) return _installed;
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
                    foreach (var path in new[] { @"SOFTWARE\Clients\StartMenuInternet", @"SOFTWARE\WOW6432Node\Clients\StartMenuInternet" })
                    {
                        try
                        {
                            using (var k = root.OpenSubKey(path))
                            {
                                if (k == null) continue;
                                foreach (var sub in k.GetSubKeyNames())
                                {
                                    try
                                    {
                                        using (var b = k.OpenSubKey(sub))
                                        using (var cmd = b?.OpenSubKey(@"shell\open\command"))
                                        {
                                            string exe = ExeName(cmd?.GetValue("") as string);
                                            if (string.IsNullOrEmpty(exe) || exe.Equals("iexplore", StringComparison.OrdinalIgnoreCase)) continue;
                                            string name = (b.GetValue("") as string) ?? sub;
                                            if (!d.ContainsKey(exe)) d[exe] = Known.TryGetValue(exe, out var kn) ? kn : name;
                                        }
                                    }
                                    catch { }
                                }
                            }
                        }
                        catch { }
                    }
                return _installed = d;
            }
        }

        static string ExeName(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            string c = command.Trim();
            string path = c.StartsWith("\"") ? c.Substring(1, Math.Max(0, c.IndexOf('"', 1) - 1)) : c.Split(' ')[0];
            try { return Path.GetFileNameWithoutExtension(path); } catch { return null; }
        }

        static HashSet<string> Targets()
        {
            var s = new HashSet<string>(Known.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var k in Installed.Keys) s.Add(k);
            if (IncludeApps) foreach (var a in Apps.Keys) s.Add(a);
            return s;
        }

        public static string NameOf(string exe) =>
            Installed.TryGetValue(exe, out var n) ? n : Known.TryGetValue(exe, out var k) ? k : Apps.TryGetValue(exe, out var a) ? a : exe;

        // ── Leitura do que está aberto ──
        public static List<BrowserInfo> Snapshot()
        {
            var targets = Targets();
            foreach (var a in Apps.Keys) targets.Add(a); // sempre mostra os apps na lista (só otimiza se marcado)
            string fg = ForegroundName();
            var map = new Dictionary<string, BrowserInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (!targets.Contains(p.ProcessName)) continue;
                    if (!map.TryGetValue(p.ProcessName, out var bi))
                        map[p.ProcessName] = bi = new BrowserInfo
                        {
                            Exe = p.ProcessName, Name = NameOf(p.ProcessName), Installed = Installed.ContainsKey(p.ProcessName),
                            IsApp = Apps.ContainsKey(p.ProcessName),
                            Foreground = string.Equals(fg, p.ProcessName, StringComparison.OrdinalIgnoreCase)
                        };
                    bi.Processes++;
                    bi.RamMB += p.WorkingSet64 / 1048576.0;
                }
                catch { }
                finally { p.Dispose(); }
            }
            // navegadores instalados mas fechados também aparecem
            foreach (var kv in Installed)
                if (!map.ContainsKey(kv.Key)) map[kv.Key] = new BrowserInfo { Exe = kv.Key, Name = kv.Value, Installed = true };
            return map.Values.OrderByDescending(b => b.RamMB).ThenBy(b => b.Name).ToList();
        }

        static string ForegroundName()
        {
            try
            {
                int pid = Native.ForegroundProcessId(out _);
                if (pid <= 0) return null;
                using (var p = Process.GetProcessById(pid)) return p.ProcessName;
            }
            catch { return null; }
        }

        // ── Otimizar agora ──
        /// <summary>Libera a RAM dos navegadores. Retorna MB liberados (soma do working set antes - depois).</summary>
        public static double TrimNow(bool respectActive)
        {
            var targets = Targets();
            string fg = respectActive ? ForegroundName() : null;
            Native.EnablePrivilege("SeDebugPrivilege");
            double before = 0, after = 0;
            var touched = new List<int>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (!targets.Contains(p.ProcessName)) continue;
                    if (fg != null && string.Equals(fg, p.ProcessName, StringComparison.OrdinalIgnoreCase)) continue;
                    before += p.WorkingSet64;
                    if (Native.EmptyWorkingSet(p.Handle)) touched.Add(p.Id);
                }
                catch { }
                finally { p.Dispose(); }
            }
            System.Threading.Thread.Sleep(250);
            foreach (int id in touched)
            {
                try { using (var p = Process.GetProcessById(id)) after += p.WorkingSet64; } catch { }
            }
            // processos que falharam contam igual antes/depois
            double mb = Math.Max(0, (before - after) / 1048576.0);
            if (touched.Count == 0) mb = 0;
            TotalFreedMB += mb;
            LastTrim = DateTime.Now;
            return mb;
        }

        // ── Monitor em segundo plano (chamado a cada ~3 s pelo app) ──
        static volatile bool _polling;
        static readonly Dictionary<int, ProcessPriorityClass> _lowered = new Dictionary<int, ProcessPriorityClass>();
        static readonly HashSet<int> _eco = new HashSet<int>();

        public static void Poll()
        {
            if (!Enabled || _polling) return;
            _polling = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (Background && !GameBooster.Active) ManageBackground();
                    if ((DateTime.Now - LastTrim).TotalSeconds >= IntervalSec) TrimNow(SkipActive);
                }
                catch (Exception ex) { Log.Error("BrowserOptimizer.Poll", ex); }
                finally { _polling = false; }
            });
        }

        static void ManageBackground()
        {
            var targets = Targets();
            string fg = ForegroundName();
            var alive = new HashSet<int>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (!targets.Contains(p.ProcessName)) continue;
                    alive.Add(p.Id);
                    bool active = string.Equals(fg, p.ProcessName, StringComparison.OrdinalIgnoreCase);
                    lock (_lowered)
                    {
                        if (!active)
                        {
                            if (!_lowered.ContainsKey(p.Id) && p.PriorityClass == ProcessPriorityClass.Normal)
                            {
                                _lowered[p.Id] = p.PriorityClass;
                                p.PriorityClass = ProcessPriorityClass.BelowNormal;
                            }
                            if (!_eco.Contains(p.Id) && SetEco(p.Handle, true)) _eco.Add(p.Id);
                        }
                        else
                        {
                            if (_lowered.TryGetValue(p.Id, out var prev)) { p.PriorityClass = prev; _lowered.Remove(p.Id); }
                            if (_eco.Remove(p.Id)) SetEco(p.Handle, false);
                        }
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            lock (_lowered)
            {
                foreach (var dead in _lowered.Keys.Where(k => !alive.Contains(k)).ToList()) _lowered.Remove(dead);
                _eco.RemoveWhere(k => !alive.Contains(k));
            }
        }

        /// <summary>Desfaz prioridade baixa e Modo Eficiência de tudo que o otimizador mexeu.</summary>
        public static void RestoreAll()
        {
            lock (_lowered)
            {
                foreach (var kv in _lowered.ToList())
                    try { using (var p = Process.GetProcessById(kv.Key)) p.PriorityClass = kv.Value; } catch { }
                foreach (var id in _eco.ToList())
                    try { using (var p = Process.GetProcessById(id)) SetEco(p.Handle, false); } catch { }
                _lowered.Clear(); _eco.Clear();
            }
        }

        public static int ManagedCount { get { lock (_lowered) return Math.Max(_lowered.Count, _eco.Count); } }

        // ── Modo Eficiência (EcoQoS) — Windows 10 1709+ / Windows 11 ──
        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetProcessInformation(IntPtr h, int infoClass, ref PROCESS_POWER_THROTTLING_STATE info, int size);

        static bool SetEco(IntPtr handle, bool on)
        {
            try
            {
                var s = new PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = 1 /*EXECUTION_SPEED*/, StateMask = on ? 1u : 0u };
                return SetProcessInformation(handle, 4 /*ProcessPowerThrottling*/, ref s, Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
            }
            catch { return false; }
        }
    }
}
