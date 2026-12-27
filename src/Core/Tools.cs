using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace DEOptimizer.Core
{
    // ───────────────────────────── Informações do sistema ─────────────────────────────
    public static class SysInfo
    {
        public static ulong TotalRamKB
        {
            get { try { var m = new Native.MEMORYSTATUSEX(); return Native.GlobalMemoryStatusEx(m) ? m.ullTotalPhys / 1024 : 4UL * 1024 * 1024; } catch { return 4UL * 1024 * 1024; } }
        }

        public static (double usedGB, double totalGB, int pct) Ram()
        {
            var m = new Native.MEMORYSTATUSEX();
            try { if (!Native.GlobalMemoryStatusEx(m)) return (0, 0, 0); } catch { return (0, 0, 0); }
            double t = m.ullTotalPhys / 1073741824.0, a = m.ullAvailPhys / 1073741824.0;
            return (t - a, t, (int)m.dwMemoryLoad);
        }

        static long _pi, _pk, _pu;
        /// <summary>Uso total da CPU desde a última chamada (0–100).</summary>
        public static int CpuPct()
        {
            long i, k, u;
            try { if (!Native.GetSystemTimes(out i, out k, out u)) return 0; } catch { return 0; }
            long di = i - _pi, dk = k - _pk, du = u - _pu;
            _pi = i; _pk = k; _pu = u;
            long tot = dk + du;
            if (tot <= 0) return 0;
            return (int)Math.Max(0, Math.Min(100, (tot - di) * 100 / tot));
        }

        public static string Cpu =>
            (Reg.GetStr(@"HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") ?? "CPU").Trim();

        public static string Gpu
        {
            get
            {
                try
                {
                    var names = new List<string>();
                    using (var s = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                        foreach (var o in s.Get()) { var n = o["Name"]?.ToString(); if (!string.IsNullOrWhiteSpace(n)) names.Add(n.Trim()); }
                    return names.Count > 0 ? string.Join(" + ", names.Distinct()) : "Desconhecida";
                }
                catch { return "Desconhecida"; }
            }
        }

        public static string Disk
        {
            get
            {
                try
                {
                    var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                    return $"{d.AvailableFreeSpace / 1073741824.0:0.#} GB livres de {d.TotalSize / 1073741824.0:0} GB";
                }
                catch { return "—"; }
            }
        }
    }

    // ───────────────────────────── Ponto de restauração ─────────────────────────────
    public static class RestorePoint
    {
        public static bool Create()
        {
            Reg.SetDword(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestorePointCreationFrequency", 0);
            string drive = Path.GetPathRoot(Environment.SystemDirectory);
            // Compara o número do último ponto antes e depois: um ponto antigo não conta como novo
            string o = Shell.PowerShell("Enable-ComputerRestore -Drive '" + drive + "' -ErrorAction SilentlyContinue; " +
                             "$a = (Get-ComputerRestorePoint | Select-Object -Last 1).SequenceNumber; " +
                             "Checkpoint-Computer -Description 'DE Optimizer' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop; " +
                             "$b = (Get-ComputerRestorePoint | Select-Object -Last 1).SequenceNumber; if ($b -gt $a) { 'PONTO_' + 'NOVO' }", 300000);
            return o.Contains("PONTO_NOVO");
        }
    }

    // ───────────────────────────── Aplicação de presets ─────────────────────────────
    public static class Presets
    {
        public static string Name(Preset p)
        {
            switch (p)
            {
                case Preset.MuitoBaixo: return "Muito baixo";
                case Preset.Baixo: return "Baixo";
                case Preset.Medio: return "Médio";
                case Preset.Alto: return "Alto";
                default: return "Muito alto";
            }
        }

        public static string Tagline(Preset p)
        {
            switch (p)
            {
                case Preset.MuitoBaixo: return "Máximo desempenho";
                case Preset.Baixo: return "Bem leve";
                case Preset.Medio: return "Equilibrado";
                case Preset.Alto: return "Leve e seguro";
                default: return "Padrão do Windows";
            }
        }

        public static readonly Preset[] Levels = { Preset.MuitoBaixo, Preset.Baixo, Preset.Medio, Preset.Alto, Preset.MuitoAlto };

        /// <summary>Calcula o que muda: (tweak, novoEstado).</summary>
        public static List<(Tweak t, bool on)> Plan(Preset p, Dictionary<string, bool> state)
        {
            var r = new List<(Tweak, bool)>();
            foreach (var t in Catalog.Available)
            {
                var target = t.Target(p);
                if (target == null) continue;
                bool cur = state.TryGetValue(t.Id, out var s) ? s : t.SafeCheck();
                if (cur != target.Value) r.Add((t, target.Value));
            }
            return r;
        }

        /// <summary>
        /// Descobre em qual nível o PC está, lendo o estado real.
        /// diff = quantos itens estão diferentes do nível (0 = exatamente nele).
        /// Antes exigia bater 100%: se um único item falhava, nenhum nível aparecia e a tela mostrava o recomendado (Médio).
        /// </summary>
        public static Preset Detect(Dictionary<string, bool> state, out int diff)
        {
            Preset last = Enum.TryParse(Reg.AppGet("LastPreset") ?? "", out Preset lp) ? lp : (Preset)(-1);
            Preset best = Preset.MuitoAlto; diff = int.MaxValue;
            foreach (var p in Levels)
            {
                int d = Plan(p, state).Count;
                if (d < diff || (d == diff && p == last)) { best = p; diff = d; }
            }
            return best;
        }

        public static RestartKind Run(List<(Tweak t, bool on)> plan, Action<int, int, string> progress)
        {
            var rk = RestartKind.None;
            int i = 0;
            foreach (var (t, on) in plan)
            {
                progress?.Invoke(i++, plan.Count, t.Title);
                if (t.Set(on) && t.Restart > rk) rk = t.Restart;
                if (t.Restart == RestartKind.Reboot) Verify.MarkPendingReboot(t.Id);
            }
            progress?.Invoke(plan.Count, plan.Count, "");
            Native.BroadcastSettingChange();
            return rk;
        }
    }

    // ───────────────────────────── Limpeza ─────────────────────────────
    public enum CleanGroup { Recomendados, Sistema, Apps, Rastreadores, Lixeira }

    public class CleanTarget
    {
        public string Id, Name, Desc;
        public CleanGroup Group = CleanGroup.Recomendados;
        public bool DefaultOn = true;
        /// <summary>Aviso exibido quando o item apaga algo sensível (histórico, sessões, logins).</summary>
        public string Risk;
        public Func<IEnumerable<string>> Folders = () => new string[0];
        public Func<IEnumerable<string>> Files = () => new string[0];
        public Func<long> CustomSize;
        public Action CustomClean;
        public long LastSize;

        /// <summary>O usuário marcou este item como "nunca limpar".</summary>
        public bool Protected
        {
            get => CleanProtection.Contains(Id);
            set => CleanProtection.Set(Id, value);
        }
    }

    /// <summary>Lista de itens que o usuário protegeu ("nunca limpar"), guardada no registro.</summary>
    public static class CleanProtection
    {
        // Itens perigosos que já vêm bloqueados (cadeado fechado). O usuário precisa desbloquear para limpar.
        static readonly string[] DefaultProtected = { "br-history", "windowsold" };

        static System.Collections.Generic.HashSet<string> _set;
        static System.Collections.Generic.HashSet<string> Load()
        {
            if (_set != null) return _set;
            _set = new System.Collections.Generic.HashSet<string>(
                (Reg.AppGet("CleanProtected") ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries),
                StringComparer.OrdinalIgnoreCase);
            // Na primeira vez, bloqueia os itens perigosos por padrão.
            if (Reg.AppGet("ProtectSeeded") != "1")
            {
                foreach (var id in DefaultProtected) _set.Add(id);
                Reg.AppSet("ProtectSeeded", "1");
                Reg.AppSet("CleanProtected", string.Join("|", _set));
            }
            return _set;
        }
        public static bool Contains(string id) => id != null && Load().Contains(id);
        public static void Set(string id, bool on)
        {
            Load();
            if (on) _set.Add(id); else _set.Remove(id);
            Reg.AppSet("CleanProtected", string.Join("|", _set));
        }
    }

    public static class Cleaner
    {
        static string Env(string v) => Environment.ExpandEnvironmentVariables(v);
        static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static string Roam => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        static IEnumerable<string> ChromiumCaches(string userData)
        {
            if (!Directory.Exists(userData)) yield break;
            string[] profiles;
            try { profiles = Directory.GetDirectories(userData); } catch { yield break; }
            foreach (var p in profiles)
                foreach (var c in new[] { @"Cache\Cache_Data", "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage" })
                {
                    var d = Path.Combine(p, c);
                    if (Directory.Exists(d)) yield return d;
                }
            foreach (var c in new[] { "ShaderCache", "GrShaderCache" })
                if (Directory.Exists(Path.Combine(userData, c))) yield return Path.Combine(userData, c);
        }

        // Rastreadores de navegador: histórico, cookies, sessões (fecha o login e apaga o histórico)
        static IEnumerable<string> ChromiumTrackers(string userData)
        {
            if (!Directory.Exists(userData)) yield break;
            string[] profiles;
            try { profiles = Directory.GetDirectories(userData).Where(d => { var n = Path.GetFileName(d); return n == "Default" || n.StartsWith("Profile"); }).ToArray(); }
            catch { yield break; }
            foreach (var p in profiles)
            {
                foreach (var f in new[] { "History", "History-journal", "Visited Links", "Top Sites", @"Network\Cookies", "Cookies" })
                    yield return Path.Combine(p, f);
                var sess = Path.Combine(p, "Sessions");
                if (Directory.Exists(sess)) yield return sess;
            }
        }

        static IEnumerable<string> ExistingFiles(IEnumerable<string> paths) => paths.Where(File.Exists);

        public static List<CleanTarget> Targets { get; } = new List<CleanTarget>
        {
            // ── Recomendados ──
            new CleanTarget { Id="temp-user", Group=CleanGroup.Recomendados, Name = "Arquivos temporários do usuário", Desc = "%TEMP%", Folders = () => new[] { Path.GetTempPath() } },
            new CleanTarget { Id="temp-win", Group=CleanGroup.Recomendados, Name = "Arquivos temporários do Windows", Desc = @"C:\Windows\Temp", Folders = () => new[] { Path.Combine(Win, "Temp") } },
            new CleanTarget { Id="thumbs", Group=CleanGroup.Recomendados, Name = "Cache de miniaturas", Desc = "Recriado automaticamente pelo Explorer",
                Files = () => { var d = Path.Combine(Local, @"Microsoft\Windows\Explorer"); return Directory.Exists(d) ? Directory.GetFiles(d, "thumbcache_*.db") : new string[0]; } },
            new CleanTarget { Id="wer", Group=CleanGroup.Recomendados, Name = "Relatórios de erro e despejos de memória", Desc = "WER, minidumps e crash dumps",
                Folders = () => new[] { Env(@"%ProgramData%\Microsoft\Windows\WER\ReportArchive"), Env(@"%ProgramData%\Microsoft\Windows\WER\ReportQueue"),
                    Path.Combine(Win, "Minidump"), Path.Combine(Local, "CrashDumps") },
                Files = () => new[] { Path.Combine(Win, "MEMORY.DMP") } },

            // ── Outros itens do sistema ──
            new CleanTarget { Id="wu", Group=CleanGroup.Sistema, Name = "Cache do Windows Update", Desc = "Instaladores de atualizações já aplicadas",
                Folders = () => new[] { Path.Combine(Win, @"SoftwareDistribution\Download") } },
            new CleanTarget { Id="deliv", Group=CleanGroup.Sistema, Name = "Otimização de Entrega", Desc = "Cache de atualizações compartilhadas",
                Folders = () => new[] { Path.Combine(Win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") } },
            new CleanTarget { Id="prefetch", Group=CleanGroup.Sistema, Name = "Prefetch", Desc = "Dados de pré-carregamento de programas (recriados sozinhos)", DefaultOn = false,
                Folders = () => new[] { Path.Combine(Win, "Prefetch") } },
            new CleanTarget { Id="fontcache", Group=CleanGroup.Sistema, Name = "Cache de fontes", Desc = "Recriado pelo serviço de fontes", DefaultOn = false,
                Files = () => { var d = Path.Combine(Local, @"..\..\ServiceProfiles\LocalService\AppData\Local\FontCache"); return Directory.Exists(d) ? Directory.GetFiles(d, "*.dat") : new string[0]; } },
            new CleanTarget { Id="dxshader", Group=CleanGroup.Sistema, Name = "Cache de shaders (DirectX)", Desc = "Jogos recriam no próximo uso (pode travar na 1ª vez)", DefaultOn = false,
                Folders = () => new[] { Path.Combine(Local, "D3DSCache"), Path.Combine(Local, @"NVIDIA\DXCache"), Path.Combine(Local, @"NVIDIA\GLCache"), Path.Combine(Local, @"AMD\DxCache") } },
            new CleanTarget { Id="windowsold", Group=CleanGroup.Sistema, Name = "Instalação anterior do Windows", Desc = "Pasta Windows.old (vários GB após atualizar o Windows)", DefaultOn = false,
                Risk = "Você não poderá mais voltar para a versão anterior do Windows.",
                Folders = () => { var d = Path.Combine(Path.GetPathRoot(Win), "Windows.old"); return Directory.Exists(d) ? new[] { d } : new string[0]; } },

            // ── Outros itens de aplicativos ──
            new CleanTarget { Id="chrome", Group=CleanGroup.Apps, Name = "Cache do Google Chrome", Desc = "Feche o navegador antes", Folders = () => ChromiumCaches(Path.Combine(Local, @"Google\Chrome\User Data")) },
            new CleanTarget { Id="edge", Group=CleanGroup.Apps, Name = "Cache do Microsoft Edge", Desc = "Feche o navegador antes", Folders = () => ChromiumCaches(Path.Combine(Local, @"Microsoft\Edge\User Data")) },
            new CleanTarget { Id="brave", Group=CleanGroup.Apps, Name = "Cache do Brave", Desc = "Feche o navegador antes", Folders = () => ChromiumCaches(Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data")) },
            new CleanTarget { Id="opera", Group=CleanGroup.Apps, Name = "Cache do Opera", Desc = "Feche o navegador antes",
                Folders = () => ChromiumCaches(Path.Combine(Roam, @"Opera Software")).Concat(ChromiumCaches(Path.Combine(Local, @"Opera Software"))) },
            new CleanTarget { Id="firefox", Group=CleanGroup.Apps, Name = "Cache do Firefox", Desc = "Feche o navegador antes",
                Folders = () => { var d = Path.Combine(Local, @"Mozilla\Firefox\Profiles"); return Directory.Exists(d) ? Directory.GetDirectories(d).Select(p => Path.Combine(p, "cache2")).Where(Directory.Exists) : new string[0]; } },
            new CleanTarget { Id="discord", Group=CleanGroup.Apps, Name = "Cache do Discord", Desc = "Feche o Discord antes",
                Folders = () => new[] { Path.Combine(Roam, @"discord\Cache"), Path.Combine(Roam, @"discord\Code Cache"), Path.Combine(Roam, @"discord\GPUCache") } },
            new CleanTarget { Id="spotify", Group=CleanGroup.Apps, Name = "Cache do Spotify", Desc = "Músicas baixadas para ouvir offline NÃO são apagadas",
                Folders = () => new[] { Path.Combine(Local, @"Spotify\Data"), Path.Combine(Local, @"Spotify\Storage") } },
            new CleanTarget { Id="nvcache", Group=CleanGroup.Apps, Name = "Cache do NVIDIA", Desc = "Logs e cache do driver/GeForce Experience", DefaultOn = false,
                Folders = () => new[] { Path.Combine(Local, @"NVIDIA Corporation\NvTelemetry"), Path.Combine(Local, @"NVIDIA\NvBackend") } },

            // ── Rastreadores de uso ──
            new CleanTarget { Id="recent", Group=CleanGroup.Rastreadores, Name = "Itens recentes do Windows", Desc = "Lista de arquivos abertos recentemente e Jump Lists",
                Folders = () => new[] { Path.Combine(Roam, @"Microsoft\Windows\Recent") } },
            new CleanTarget { Id="runmru", Group=CleanGroup.Rastreadores, Name = "Histórico da caixa Executar", Desc = "O que você digitou em Win+R",
                CustomClean = () => Reg.DeleteKey(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU") },
            new CleanTarget { Id="explorer-typed", Group=CleanGroup.Rastreadores, Name = "Caminhos e buscas digitados no Explorer", Desc = "Endereços e pesquisas recentes do Explorer",
                CustomClean = () => { Reg.DeleteKey(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\TypedPaths"); Reg.DeleteKey(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\WordWheelQuery"); } },
            new CleanTarget { Id="br-history", Group=CleanGroup.Rastreadores, Name = "Histórico e sessões dos navegadores", Desc = "Chrome, Edge, Brave e Opera", DefaultOn = false,
                Risk = "Apaga o histórico de navegação, desconecta você dos sites e fecha as abas abertas. Senhas salvas NÃO são apagadas.",
                Files = () => ExistingFiles(
                    ChromiumTrackers(Path.Combine(Local, @"Google\Chrome\User Data"))
                    .Concat(ChromiumTrackers(Path.Combine(Local, @"Microsoft\Edge\User Data")))
                    .Concat(ChromiumTrackers(Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data")))
                    .Concat(ChromiumTrackers(Path.Combine(Roam, @"Opera Software\Opera Stable")))) },

            // ── Lixeira ──
            new CleanTarget { Id="recyclebin", Group=CleanGroup.Lixeira, Name = "Lixeira", Desc = "Esvazia a lixeira de todos os discos",
                Risk = "Os arquivos na lixeira serão apagados de vez.",
                CustomSize = () => { var i = new Native.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.SHQUERYRBINFO)) }; return Native.SHQueryRecycleBin(null, ref i) == 0 ? i.i64Size : 0; },
                CustomClean = () => Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4) },
        };

        public static IEnumerable<CleanTarget> InGroup(CleanGroup g) => Targets.Where(t => t.Group == g);

        public static string GroupName(CleanGroup g)
        {
            switch (g)
            {
                case CleanGroup.Recomendados: return "Itens recomendados";
                case CleanGroup.Sistema: return "Outros itens do sistema";
                case CleanGroup.Apps: return "Outros itens de aplicativos";
                case CleanGroup.Rastreadores: return "Rastreadores de uso";
                default: return "Lixeira";
            }
        }

        static long FolderSize(string d)
        {
            long s = 0;
            try
            {
                foreach (var f in Directory.EnumerateFiles(d)) { try { s += new FileInfo(f).Length; } catch { } }
                foreach (var sd in Directory.EnumerateDirectories(d))
                {
                    try { if ((new DirectoryInfo(sd).Attributes & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    s += FolderSize(sd);
                }
            }
            catch { }
            return s;
        }

        public static long Measure(CleanTarget t)
        {
            long s = 0;
            try
            {
                if (t.CustomSize != null) s = t.CustomSize();
                foreach (var d in t.Folders()) if (Directory.Exists(d)) s += FolderSize(d);
                foreach (var f in t.Files()) if (File.Exists(f)) { try { s += new FileInfo(f).Length; } catch { } }
            }
            catch (Exception ex) { Log.Error("Measure " + t.Name, ex); }
            t.LastSize = s;
            return s;
        }

        static long DeleteContents(string d)
        {
            long freed = 0;
            try
            {
                foreach (var f in Directory.EnumerateFiles(d))
                {
                    try { var fi = new FileInfo(f); long len = fi.Length; fi.Attributes = FileAttributes.Normal; fi.Delete(); freed += len; } catch { }
                }
                foreach (var sd in Directory.EnumerateDirectories(d))
                {
                    try
                    {
                        var di = new DirectoryInfo(sd);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) { di.Delete(); continue; }
                        freed += DeleteContents(sd);
                        di.Delete(false);
                    }
                    catch { }
                }
            }
            catch { }
            return freed;
        }

        public static long Clean(CleanTarget t)
        {
            long freed = 0;
            try
            {
                if (t.CustomClean != null) { long before = t.CustomSize?.Invoke() ?? 0; t.CustomClean(); freed += before; }
                foreach (var d in t.Folders()) if (Directory.Exists(d)) freed += DeleteContents(d);
                foreach (var f in t.Files())
                    if (File.Exists(f)) { try { long len = new FileInfo(f).Length; File.Delete(f); freed += len; } catch { } }
            }
            catch (Exception ex) { Log.Error("Clean " + t.Name, ex); }
            return freed;
        }

        public static string Fmt(long b)
        {
            if (b >= 1073741824) return (b / 1073741824.0).ToString("0.00") + " GB";
            if (b >= 1048576) return (b / 1048576.0).ToString("0.0") + " MB";
            if (b >= 1024) return (b / 1024.0).ToString("0") + " KB";
            return b + " B";
        }
    }

    // ───────────────────────────── Inicialização ─────────────────────────────
    public class StartupItem
    {
        public string Name, Command, Source, ApprovedKey, ApprovedName;
        public bool Enabled;
    }

    /// <summary>Gerencia programas de inicialização pelo mesmo mecanismo do Gerenciador de Tarefas (StartupApproved).</summary>
    public static class Startup
    {
        const string APP = @"\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        static bool IsEnabled(string approvedKey, string name)
        {
            var v = Reg.Get(approvedKey, name) as byte[];
            return v == null || v.Length == 0 || (v[0] & 1) == 0;
        }

        public static List<StartupItem> List()
        {
            var r = new List<StartupItem>();
            void FromRun(string runKey, string approvedKey, string source)
            {
                foreach (var n in Reg.ValueNames(runKey))
                {
                    if (string.IsNullOrEmpty(n)) continue;
                    r.Add(new StartupItem { Name = n, Command = Reg.GetStr(runKey, n), Source = source, ApprovedKey = approvedKey, ApprovedName = n, Enabled = IsEnabled(approvedKey, n) });
                }
            }
            FromRun(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", "HKCU" + APP + "Run", "Usuário");
            FromRun(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM" + APP + "Run", "Todos os usuários");
            if (Environment.Is64BitOperatingSystem)
                FromRun(@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM" + APP + "Run32", "Todos os usuários (32 bits)");

            void FromFolder(string folder, string approvedKey, string source)
            {
                try
                {
                    if (!Directory.Exists(folder)) return;
                    foreach (var f in Directory.GetFiles(folder))
                    {
                        var fn = Path.GetFileName(f);
                        if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        r.Add(new StartupItem { Name = Path.GetFileNameWithoutExtension(f), Command = f, Source = source, ApprovedKey = approvedKey, ApprovedName = fn, Enabled = IsEnabled(approvedKey, fn) });
                    }
                }
                catch { }
            }
            FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "HKCU" + APP + "StartupFolder", "Pasta Inicializar");
            FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "HKLM" + APP + "StartupFolder", "Pasta Inicializar (todos)");
            return r.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static void SetEnabled(StartupItem it, bool on)
        {
            var data = new byte[12];
            data[0] = (byte)(on ? 0x02 : 0x03);
            if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
            Reg.Set(it.ApprovedKey, it.ApprovedName, data, RegistryValueKind.Binary);
            it.Enabled = on;
        }
    }

    // ───────────────────────────── Memória RAM (estilo Firemin / PC Manager) ─────────────────────────────
    public static class RamBooster
    {
        public static readonly string[] Browsers = { "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "discord", "spotify", "msedgewebview2" };

        /// <summary>Libera o working set de todos os processos e limpa a lista de espera. Retorna MB liberados.</summary>
        public static double BoostAll(bool purgeStandby = true)
        {
            var before = SysInfo.Ram();
            Native.EnablePrivilege("SeDebugPrivilege");
            int self = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try { if (p.Id > 4 && p.Id != self) Native.EmptyWorkingSet(p.Handle); } catch { }
                finally { p.Dispose(); }
            }
            if (purgeStandby) PurgeStandby();
            System.Threading.Thread.Sleep(400);
            var after = SysInfo.Ram();
            return Math.Max(0, (before.usedGB - after.usedGB) * 1024);
        }

        public static void PurgeStandby()
        {
            try
            {
                Native.EnablePrivilege("SeProfileSingleProcessPrivilege");
                int cmd = 4; // MemoryPurgeStandbyList
                Native.NtSetSystemInformation(80 /*SystemMemoryListInformation*/, ref cmd, sizeof(int));
            }
            catch (Exception ex) { Log.Error("PurgeStandby", ex); }
        }

        /// <summary>Firemin: reduz o consumo de RAM de navegadores e apps Electron.</summary>
        public static void TrimNames(IEnumerable<string> names)
        {
            var set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try { if (set.Contains(p.ProcessName)) Native.EmptyWorkingSet(p.Handle); } catch { }
                finally { p.Dispose(); }
            }
        }
    }

    // ───────────────────────────── Modo Jogo (estilo Process Lasso) ─────────────────────────────
    public static class GameBooster
    {
        /// <summary>Processos de segundo plano que recebem prioridade baixa durante o jogo.</summary>
        public static readonly string[] Background =
        {
            "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "msedgewebview2",
            "OneDrive", "Teams", "ms-teams", "Spotify", "Dropbox", "GoogleDriveFS", "SearchIndexer", "SearchApp", "SearchHost",
            "Widgets", "WidgetService", "PhoneExperienceHost", "YourPhone", "CompPkgSrv", "MoUsoCoreWorker", "TiWorker",
            "MsMpEngCP", "SkypeApp", "Cortana", "EpicWebHelper", "steamwebhelper", "EADesktop", "Battle.net", "upc",
            "AdobeARM", "AdobeIPCBroker", "CCXProcess", "OfficeClickToRun", "GameBarPresenceWriter", "GameBar"
        };

        static readonly Dictionary<int, ProcessPriorityClass> _changed = new Dictionary<int, ProcessPriorityClass>();
        public static Process Target { get; private set; }
        public static bool Active => Target != null;

        // Processos do sistema/shell que NÃO são jogos (não aparecem na lista)
        static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "ApplicationFrameHost", "TextInputHost", "SystemSettings", "ShellExperienceHost",
            "SearchHost", "SearchApp", "StartMenuExperienceHost", "dwm", "sihost", "ctfmon", "RuntimeBroker",
            "LockApp", "WidgetBoard", "Widgets", "PhoneExperienceHost", "TextInputApp", "smartscreen",
            "Taskmgr", "mmc", "SndVol", "backgroundTaskHost"
        };

        public static List<Process> Candidates()
        {
            int self = Process.GetCurrentProcess().Id;
            var list = new List<Process>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    // Aceita qualquer processo com janela principal (mesmo sem título — jogos como o Minecraft Java entram aqui)
                    if (p.Id == self || p.Id <= 4 || p.MainWindowHandle == IntPtr.Zero) { p.Dispose(); continue; }
                    if (NotGames.Contains(p.ProcessName)) { p.Dispose(); continue; }
                    list.Add(p);
                }
                catch { p.Dispose(); }
            }
            return list.OrderByDescending(p => { try { return p.WorkingSet64; } catch { return 0L; } }).ToList();
        }

        public static string TitleOf(Process p)
        {
            try { var t = p.MainWindowTitle; return string.IsNullOrWhiteSpace(t) ? p.ProcessName : t; } catch { return p.ProcessName; }
        }

        public static bool AutoDetect { get => Reg.AppGet("GameAuto") != "0"; set => Reg.AppSet("GameAuto", value ? "1" : "0"); }

        /// <summary>Detecta um jogo em tela cheia em primeiro plano. Devolve o processo ou null.</summary>
        public static Process DetectForegroundGame()
        {
            try
            {
                int pid = Native.ForegroundProcessId(out bool full);
                if (pid <= 0 || !full) return null;
                int self = Process.GetCurrentProcess().Id;
                if (pid == self) return null;
                var p = Process.GetProcessById(pid);
                if (NotGames.Contains(p.ProcessName) || p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
                { p.Dispose(); return null; }
                // ignora navegadores em tela cheia (vídeo), não são jogos
                if (Background.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase)) { p.Dispose(); return null; }
                return p;
            }
            catch { return null; }
        }

        public static void Start(Process game, bool trimRam)
        {
            Stop();
            Target = game;
            try { game.PriorityClass = ProcessPriorityClass.High; } catch (Exception ex) { Log.Error("Prioridade do jogo", ex); }
            Enforce();
            if (trimRam)
            {
                RamBooster.TrimNames(Background);
                RamBooster.PurgeStandby();
            }
            Log.Info("Modo Jogo iniciado: " + game.ProcessName);
        }

        /// <summary>Reaplica as prioridades (processos novos que abriram depois). Chamado por timer.</summary>
        public static void Enforce()
        {
            if (Target == null) return;
            try { if (Target.HasExited) { Stop(); return; } } catch { }
            var bg = new HashSet<string>(Background, StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (!bg.Contains(p.ProcessName) || _changed.ContainsKey(p.Id)) continue;
                    var orig = p.PriorityClass;
                    if (orig == ProcessPriorityClass.Normal || orig == ProcessPriorityClass.AboveNormal)
                    {
                        p.PriorityClass = ProcessPriorityClass.BelowNormal;
                        _changed[p.Id] = orig;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        public static void Stop()
        {
            foreach (var kv in _changed)
            {
                try { using (var p = Process.GetProcessById(kv.Key)) p.PriorityClass = kv.Value; } catch { }
            }
            _changed.Clear();
            if (Target != null)
            {
                try { if (!Target.HasExited) Target.PriorityClass = ProcessPriorityClass.Normal; } catch { }
                Log.Info("Modo Jogo encerrado");
            }
            Target = null;
        }

        // ── Fluxo completo de turbinar (prioridade + RAM + energia + FPS), usado pela UI e pela detecção automática ──
        public static event Action Changed;
        static bool _powerApplied;
        public static bool AutoStarted { get; private set; }
        public static string TargetName { get { try { return Target?.ProcessName; } catch { return null; } } }

        public static void BeginBoost(Process game, bool autoStarted)
        {
            bool usePower = Reg.AppGet("GamePower") != "0";
            bool useRam = Reg.AppGet("GameRam") != "0";
            bool fps = Reg.AppGet("OvFps") != "0";
            _powerApplied = false;
            string name = "jogo";
            try { name = game.ProcessName; } catch { }
            if (usePower)
            {
                try { var perf = Catalog.All.First(t => t.Id == "powerplan"); if (!perf.SafeCheck()) { perf.Set(true); _powerApplied = true; } } catch { }
            }
            Start(game, useRam);
            AutoStarted = autoStarted;
            if (fps) { try { FpsMeter.Start(name); } catch { } }
            try { Changed?.Invoke(); } catch { }
        }

        // PID que o usuário parou manualmente: não é turbinado de novo até fechar.
        static int _skipPid;

        public static void EndBoost(bool byUser = false)
        {
            if (byUser) { try { _skipPid = Target?.Id ?? 0; } catch { _skipPid = 0; } }
            FpsMeter.Stop();
            if (_powerApplied) { try { Catalog.All.First(t => t.Id == "powerplan").Set(false); } catch { } _powerApplied = false; }
            Stop();
            AutoStarted = false;
            try { Changed?.Invoke(); } catch { }
        }

        /// <summary>Chamada por timer. Detecta/mantém o jogo automaticamente e encerra quando ele fecha.</summary>
        public static void AutoPoll()
        {
            if (Active)
            {
                try { if (Target.HasExited) { EndBoost(); return; } } catch { EndBoost(); return; }
                Enforce();
                return;
            }
            if (_skipPid != 0) { try { using (var sp = Process.GetProcessById(_skipPid)) if (sp.HasExited) _skipPid = 0; } catch { _skipPid = 0; } }

            // 1) Jogos cadastrados na lista: turbina sempre que abrirem (tela cheia ou não)
            var listed = FindListedRunning();
            if (listed != null) { BeginBoost(listed, true); return; }

            // 2) Detecção automática de jogo em tela cheia
            if (!AutoDetect) return;
            var g = DetectForegroundGame();
            if (g != null && g.Id != _skipPid) BeginBoost(g, true);
            else g?.Dispose();
        }

        // ── Lista "Meus jogos": turbinados automaticamente sempre que abrirem ──
        public class GameEntry { public string Exe; public string Path; public string Name => System.IO.Path.GetFileNameWithoutExtension(Exe); }

        static List<GameEntry> _games;
        public static event Action GamesChanged;

        public static List<GameEntry> Games
        {
            get
            {
                if (_games != null) return _games;
                var list = new List<GameEntry>();
                foreach (var part in (Reg.AppGet("BoostGames") ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = part.Split(new[] { '*' }, 2);
                    string exe = kv[0].Trim(); if (exe.Length == 0) continue;
                    if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
                    if (!list.Any(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)))
                        list.Add(new GameEntry { Exe = exe, Path = kv.Length > 1 && kv[1].Length > 0 ? kv[1] : null });
                }
                // migra os jogos da antiga "Prioridade alta permanente"
                if (Reg.AppGet("BoostGamesMigrated") != "1")
                {
                    foreach (var exe in PermanentList())
                        if (!list.Any(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))) list.Add(new GameEntry { Exe = exe });
                    _games = list; SaveGames(); Reg.AppSet("BoostGamesMigrated", "1");
                }
                return _games = list;
            }
        }

        static void SaveGames() =>
            Reg.AppSet("BoostGames", string.Join("|", _games.Select(g => g.Exe + "*" + (g.Path ?? ""))));

        public static bool IsListed(string processName) =>
            !string.IsNullOrEmpty(processName) && Games.Any(g => g.Name.Equals(processName, StringComparison.OrdinalIgnoreCase));

        public static void AddGame(string exeOrName, string path = null)
        {
            if (string.IsNullOrWhiteSpace(exeOrName)) return;
            string exe = System.IO.Path.GetFileName(exeOrName.Trim());
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
            var g = Games.FirstOrDefault(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
            if (g == null) Games.Add(new GameEntry { Exe = exe, Path = path });
            else if (path != null) g.Path = path;
            SaveGames();
            try { SetPermanentHigh(exe, true); } catch { } // já abre em prioridade Alta, antes mesmo do turbo
            Log.Info("Jogo adicionado à lista de turbo: " + exe);
            try { GamesChanged?.Invoke(); } catch { }
        }

        public static void RemoveGame(string exe)
        {
            Games.RemoveAll(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
            SaveGames();
            try { SetPermanentHigh(exe, false); } catch { }
            Log.Info("Jogo removido da lista de turbo: " + exe);
            try { GamesChanged?.Invoke(); } catch { }
        }

        public static bool IsRunning(GameEntry g)
        {
            var ps = Process.GetProcessesByName(g.Name);
            bool r = ps.Length > 0;
            foreach (var p in ps) p.Dispose();
            return r;
        }

        /// <summary>Procura um jogo da lista que esteja aberto. Prefere o processo com janela e mais RAM.</summary>
        static Process FindListedRunning()
        {
            foreach (var g in Games)
            {
                Process best = null; long bestScore = -1;
                foreach (var p in Process.GetProcessesByName(g.Name))
                {
                    try
                    {
                        if (p.Id == _skipPid || p.HasExited) { p.Dispose(); continue; }
                        long score = p.WorkingSet64 + (p.MainWindowHandle != IntPtr.Zero ? (1L << 40) : 0);
                        if (score > bestScore) { best?.Dispose(); best = p; bestScore = score; } else p.Dispose();
                    }
                    catch { p.Dispose(); }
                }
                if (best != null) return best;
            }
            return null;
        }

        public static bool IsNotGame(string processName) =>
            NotGames.Contains(processName) || Background.Contains(processName, StringComparer.OrdinalIgnoreCase)
            || processName.Equals("explorer", StringComparison.OrdinalIgnoreCase);

        // Prioridade permanente via Image File Execution Options (vale sempre que o jogo abrir)
        const string IFEO = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\";

        public static void SetPermanentHigh(string exeName, bool on)
        {
            if (string.IsNullOrWhiteSpace(exeName)) return;
            if (!exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exeName += ".exe";
            if (on) { Reg.SetDword(IFEO + exeName + @"\PerfOptions", "CpuPriorityClass", 3); }
            else Reg.DeleteKey(IFEO + exeName + @"\PerfOptions");
            var list = PermanentList();
            if (on && !list.Contains(exeName, StringComparer.OrdinalIgnoreCase)) list.Add(exeName);
            if (!on) list.RemoveAll(x => x.Equals(exeName, StringComparison.OrdinalIgnoreCase));
            Reg.AppSet("PermanentGames", string.Join("|", list));
        }

        public static List<string> PermanentList() =>
            (Reg.AppGet("PermanentGames") ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(x => Reg.GetInt(IFEO + x + @"\PerfOptions", "CpuPriorityClass") == 3).ToList();
    }
}
