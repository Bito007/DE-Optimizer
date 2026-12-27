using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DEOptimizer.Core
{
    public enum ProcKind { Background, Open, Protected }

    /// <summary>Um programa aberto (todos os processos do mesmo .exe contam como um só).</summary>
    public class ProcGroup
    {
        public string Path, Key, Exe, Name, Company, What;
        /// <summary>Aviso quando encerrar pode atrapalhar algo (som, vídeo, jogos on-line…).</summary>
        public string Caution;
        /// <summary>Por que não dá para encerrar; nulo quando pode.</summary>
        public string WhyProtected;
        public ProcKind Kind;
        public List<int> Pids = new List<int>();
        public long Ram;
    }

    /// <summary>Programa que o usuário encerrou "para sempre", com o que é preciso para desfazer.</summary>
    public class BlockedApp
    {
        public string Id, Key, Exe, Name, Path, What;
        /// <summary>O que foi desligado, uma linha por item, com o valor antigo.</summary>
        public List<string> Undo = new List<string>();
        public int Stopped;
        /// <summary>Desde quando ele está aberto escondido, sem uso.</summary>
        internal DateTime? HiddenSince;
    }

    /// <summary>
    /// Processos em segundo plano: mostra o que é cada um, encerra e impede que volte sozinho.
    /// "Impedir" usa só mecanismos comuns do Windows (os mesmos do Gerenciador de Tarefas): desliga a inicialização
    /// automática, a tarefa agendada e o serviço do programa. Não usa "Image File Execution Options\Debugger" nem
    /// políticas de bloqueio: vírus usam esses truques e o Defender poderia barrar o app.
    /// </summary>
    public static class Background
    {
        // ───────────── Windows: processos e janelas ─────────────
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] static extern bool Process32First(IntPtr h, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] static extern bool Process32Next(IntPtr h, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long created, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool IsProcessCritical(IntPtr h, out bool critical);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);

        class Proc { public int Pid, Parent; public string Path; public long Created; public bool Critical; }

        static Proc Query(int pid, int parent)
        {
            var p = new Proc { Pid = pid, Parent = parent };
            IntPtr h = OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, pid);
            if (h == IntPtr.Zero) return p;
            try
            {
                var sb = new StringBuilder(1024); int n = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref n)) p.Path = sb.ToString();
                if (GetProcessTimes(h, out var c, out _, out _, out _)) p.Created = c;
                if (IsProcessCritical(h, out var crit)) p.Critical = crit;
            }
            catch { }
            finally { Native.CloseHandle(h); }
            return p;
        }

        static Dictionary<int, Proc> Snapshot()
        {
            var d = new Dictionary<int, Proc>();
            IntPtr h = CreateToolhelp32Snapshot(2 /*SNAPPROCESS*/, 0);
            if (h == (IntPtr)(-1)) return d;
            try
            {
                var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                if (Process32First(h, ref e))
                    do { int pid = (int)e.th32ProcessID; if (pid > 4) d[pid] = Query(pid, (int)e.th32ParentProcessID); } while (Process32Next(h, ref e));
            }
            finally { Native.CloseHandle(h); }
            return d;
        }

        /// <summary>Processos com uma janela que o usuário enxerga (ou minimizou).</summary>
        static HashSet<int> WithWindow()
        {
            var r = new HashSet<int>();
            EnumProc child = (w, l) => { Native.GetWindowThreadProcessId(w, out var pid); r.Add((int)pid); return true; };
            EnumWindows((w, l) =>
            {
                if (!IsWindowVisible(w)) return true;
                if ((GetWindowLong(w, -20) & 0x80 /*TOOLWINDOW*/) != 0) return true;
                if (DwmGetWindowAttribute(w, 14 /*CLOAKED*/, out var cloaked, 4) == 0 && cloaked != 0) return true;
                if (!IsIconic(w) && Native.GetWindowRect(w, out var rc) && (rc.Right - rc.Left < 40 || rc.Bottom - rc.Top < 40)) return true;
                Native.GetWindowThreadProcessId(w, out var pid);
                r.Add((int)pid);
                EnumChildWindows(w, child, IntPtr.Zero); // apps da Store: a janela é do ApplicationFrameHost e o app fica dentro dela
                return true;
            }, IntPtr.Zero);
            return r;
        }

        // ───────────── Identidade do programa ─────────────
        static readonly Regex VersionRx = new Regex(@"\d+(\.\d+)+|(?=[a-f]*\d)[0-9a-f]{8,}", RegexOptions.Compiled);
        /// <summary>Caminho sem números de versão: o programa continua o mesmo depois de se atualizar.</summary>
        public static string KeyOf(string path)
        {
            string p = path.ToLowerInvariant();
            int i = p.LastIndexOf('\\');
            return i < 0 ? p : VersionRx.Replace(p.Substring(0, i), "#") + p.Substring(i);
        }
        static string DirOf(string key) { int i = key.LastIndexOf('\\'); return i < 0 ? "" : key.Substring(0, i); }

        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f).ToLowerInvariant();
        static string _win;
        static string Win => _win ?? (_win = Folder(Environment.SpecialFolder.Windows) + "\\");

        static HashSet<string> _generic;
        /// <summary>Pastas que juntam programas diferentes: estar nelas não quer dizer ser do mesmo programa.</summary>
        static bool IsGeneric(string dir)
        {
            if (_generic == null)
            {
                string pf = (Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)).ToLowerInvariant();
                string pf86 = Folder(Environment.SpecialFolder.ProgramFilesX86), user = Folder(Environment.SpecialFolder.UserProfile);
                string local = Folder(Environment.SpecialFolder.LocalApplicationData), roam = Folder(Environment.SpecialFolder.ApplicationData);
                _generic = new HashSet<string>
                {
                    pf, pf86, pf + @"\common files", pf86 + @"\common files", pf + @"\windowsapps", Folder(Environment.SpecialFolder.CommonApplicationData),
                    user, user + @"\appdata", local, local + @"\programs", local + @"\temp", local + @"\microsoft", roam, user + @"\downloads",
                    Folder(Environment.SpecialFolder.DesktopDirectory), Folder(Environment.SpecialFolder.MyDocuments),
                    Folder(Environment.SpecialFolder.Startup), Folder(Environment.SpecialFolder.CommonStartup)
                };
            }
            return dir.Length < 4 || _generic.Contains(dir);
        }

        /// <summary>Uma pasta dentro da outra (ou a mesma), sem contar as pastas gerais.</summary>
        static bool SameApp(string dirA, string dirB)
        {
            string s = dirA.Length <= dirB.Length ? dirA : dirB, l = s == dirA ? dirB : dirA;
            return !IsGeneric(s) && (l + "\\").StartsWith(s + "\\", StringComparison.Ordinal);
        }

        // ───────────── O que não pode ser encerrado ─────────────
        static readonly string[] AvNames = { "avast", "avg technologies", "kaspersky", "eset", "mcafee", "norton", "symantec", "gen digital", "bitdefender", "malwarebytes",
            "avira", "trend micro", "sophos", "f-secure", "withsecure", "panda security", "comodo", "360 security", "qihoo", "crowdstrike", "sentinelone", "g data", "webroot", "psafe" };

        static List<string> _avDirs;
        static List<string> AvDirs()
        {
            if (_avDirs != null) return _avDirs;
            var r = new List<string>();
            try
            {
                foreach (var cls in new[] { "AntiVirusProduct", "FirewallProduct" })
                    using (var s = new System.Management.ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT * FROM " + cls))
                        foreach (var o in s.Get())
                            foreach (var prop in new[] { "pathToSignedProductExe", "pathToSignedReportingExe" })
                            {
                                string p = Environment.ExpandEnvironmentVariables(o[prop]?.ToString() ?? "").Trim('"').ToLowerInvariant();
                                if (p.Length < 4 || p[1] != ':') continue;
                                string d = DirOf(p);
                                if (!IsGeneric(d) && !r.Contains(d)) r.Add(d);
                            }
            }
            catch (Exception ex) { Log.Error("AvDirs", ex); }
            return _avDirs = r;
        }

        /// <summary>Motivo para não deixar encerrar, ou nulo. Na dúvida, protege.</summary>
        static string WhyProtected(string path, string company, bool critical)
        {
            if (string.IsNullOrEmpty(path)) return "O Windows não deixa identificar este processo.";
            string p = path.ToLowerInvariant(), c = (company ?? "").ToLowerInvariant();
            if (p.Equals(System.Windows.Forms.Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) || System.IO.Path.GetFileName(p).StartsWith("deoptimizer")) return "É o próprio DE Optimizer.";
            if (critical) return "O Windows desliga na hora se este processo fechar.";
            if (p.Contains(@"\windows defender") || p.Contains(@"\microsoft.sechealthui") || AvNames.Any(c.Contains) || AvDirs().Any(d => (p + "\\").StartsWith(d + "\\")))
                return "É do antivírus e protege o PC.";
            if (p.StartsWith(Win)) return "Faz parte do Windows.";
            if (p.Contains(@"\windowsapps\microsoftwindows.") && !p.Contains("webexperience")) return "Faz parte do Windows.";
            return null;
        }

        // ───────────── O que é cada um ─────────────
        const string Hw = "Faz parte do driver. Sem ele, algum recurso de som, vídeo, teclado ou touchpad pode parar.";
        const string Ac = "Jogos on-line que usam esta proteção não abrem sem ela.";
        static readonly Dictionary<string, (string what, string caution)> Known = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            { "chrome.exe", ("Navegador Google Chrome", null) }, { "msedge.exe", ("Navegador Microsoft Edge", null) }, { "firefox.exe", ("Navegador Firefox", null) },
            { "brave.exe", ("Navegador Brave", null) }, { "opera.exe", ("Navegador Opera", null) }, { "vivaldi.exe", ("Navegador Vivaldi", null) },
            { "msedgewebview2.exe", ("Mostra páginas da internet dentro de outros aplicativos", "Vários aplicativos usam este componente e podem parar de abrir.") },
            { "discord.exe", ("Conversa por voz e texto", null) }, { "spotify.exe", ("Música", null) }, { "steam.exe", ("Loja e biblioteca de jogos", null) },
            { "steamwebhelper.exe", ("Parte da Steam que mostra a loja e a biblioteca", null) }, { "epicgameslauncher.exe", ("Loja e biblioteca de jogos da Epic", null) },
            { "epicwebhelper.exe", ("Parte do launcher da Epic Games", null) }, { "eadesktop.exe", ("Loja e biblioteca de jogos da EA", null) }, { "eabackgroundservice.exe", ("Serviço do aplicativo da EA", null) },
            { "battle.net.exe", ("Launcher dos jogos da Blizzard", null) }, { "upc.exe", ("Launcher dos jogos da Ubisoft", null) }, { "riotclientservices.exe", ("Launcher dos jogos da Riot", null) },
            { "robloxplayerbeta.exe", ("Jogo Roblox. Ele pode ficar na bandeja depois de fechado", null) },
            { "teams.exe", ("Reuniões e conversa do Microsoft Teams", null) }, { "ms-teams.exe", ("Reuniões e conversa do Microsoft Teams", null) },
            { "whatsapp.exe", ("Conversa do WhatsApp", null) }, { "telegram.exe", ("Conversa do Telegram", null) }, { "skype.exe", ("Chamadas do Skype", null) }, { "zoom.exe", ("Reuniões do Zoom", null) },
            { "onedrive.exe", ("Guarda seus arquivos na nuvem da Microsoft", "Seus arquivos deixam de sincronizar com a nuvem.") },
            { "googledrivefs.exe", ("Guarda seus arquivos no Google Drive", "Seus arquivos deixam de sincronizar com a nuvem.") },
            { "dropbox.exe", ("Guarda seus arquivos no Dropbox", "Seus arquivos deixam de sincronizar com a nuvem.") },
            { "googleupdate.exe", ("Atualiza os programas do Google", "O Chrome pode deixar de receber correções de segurança.") }, { "updater.exe", ("Procura atualizações de um programa", null) },
            { "microsoftedgeupdate.exe", ("Atualiza o Microsoft Edge", "O Edge deixa de receber correções de segurança.") }, { "braveupdate.exe", ("Atualiza o navegador Brave", "O Brave deixa de receber correções de segurança.") },
            { "jusched.exe", ("Procura atualizações do Java", null) }, { "ccxprocess.exe", ("Ajudante dos programas da Adobe", null) }, { "adobearm.exe", ("Atualiza o leitor de PDF da Adobe", null) },
            { "adobeipcbroker.exe", ("Ajudante dos programas da Adobe", null) }, { "creative cloud.exe", ("Central de programas da Adobe", null) }, { "adobeupdateservice.exe", ("Atualiza os programas da Adobe", null) },
            { "officeclicktorun.exe", ("Mantém o Microsoft Office funcionando e atualizado", "Word, Excel e PowerPoint podem não abrir.") },
            { "phoneexperiencehost.exe", ("Vincular ao Celular: mostra o celular no PC", null) }, { "widgets.exe", ("Painel de notícias e clima do Windows", null) }, { "widgetservice.exe", ("Painel de notícias e clima do Windows", null) },
            { "gamebar.exe", ("Barra de jogos do Xbox (Win+G)", null) }, { "xboxpcapp.exe", ("Aplicativo Xbox", null) },
            { "gamingservices.exe", ("Serviço dos jogos da Microsoft Store e do Xbox", "Jogos da Microsoft Store e do Game Pass podem não abrir.") },
            { "gamingservicesnet.exe", ("Serviço dos jogos da Microsoft Store e do Xbox", "Jogos da Microsoft Store e do Game Pass podem não abrir.") },
            { "gameinputredistservice.exe", ("Faz controles e volantes funcionarem nos jogos", "Controles podem parar de funcionar em alguns jogos.") },
            { "gameinputrawinputproxy.exe", ("Faz controles e volantes funcionarem nos jogos", "Controles podem parar de funcionar em alguns jogos.") },
            { "xboxservice.exe", ("Faz os controles do Xbox funcionarem", "Controles podem parar de funcionar em alguns jogos.") },
            { "easyanticheat.exe", ("Proteção contra trapaça em jogos", Ac) }, { "easyanticheat_eos.exe", ("Proteção contra trapaça em jogos", Ac) }, { "beservice.exe", ("Proteção contra trapaça em jogos", Ac) },
            { "vgc.exe", ("Proteção contra trapaça do Valorant e do LoL", Ac) }, { "vgtray.exe", ("Ícone da proteção contra trapaça da Riot", Ac) },
            { "lghub.exe", ("Configura mouse, teclado e fone Logitech", null) }, { "razercentralservice.exe", ("Configura acessórios da Razer", null) },
            { "icue.exe", ("Luzes e acessórios da Corsair", null) }, { "nvcontainer.exe", ("Ajudante do driver da NVIDIA", Hw) }, { "anydesk.exe", ("Acesso ao PC à distância", null) }, { "teamviewer_service.exe", ("Acesso ao PC à distância", null) },
            { "wallpaper32.exe", ("Papel de parede animado", null) }, { "wallpaper64.exe", ("Papel de parede animado", null) }, { "obs64.exe", ("Grava e transmite a tela", null) },
        };
        static readonly string[] HwCompanies = { "intel", "nvidia", "advanced micro devices", "realtek", "synaptics", "elan micro", "dolby", "conexant", "lenovo", "dell inc", "hewlett", "hp inc", "asustek", "acer inc", "micro-star", "qualcomm", "broadcom" };

        static readonly Dictionary<string, (string name, string company)> _info = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        static (string name, string company) Info(string path)
        {
            lock (_info)
            {
                if (_info.TryGetValue(path, out var v)) return v;
                string name = null, company = null;
                try { var f = FileVersionInfo.GetVersionInfo(path); name = f.FileDescription?.Trim(); company = f.CompanyName?.Trim(); } catch { }
                if (string.IsNullOrEmpty(name) || name.Length < 2) name = System.IO.Path.GetFileNameWithoutExtension(path);
                return _info[path] = (name, string.IsNullOrEmpty(company) ? null : company);
            }
        }

        static void Describe(ProcGroup g)
        {
            string low = g.Path.ToLowerInvariant(), c = (g.Company ?? "").ToLowerInvariant();
            if (Known.TryGetValue(g.Exe, out var k)) { g.What = k.what; g.Caution = k.caution; return; }
            if (low.StartsWith(Win)) g.What = "Parte do Windows";
            else if (Regex.IsMatch(g.Exe, "updat", RegexOptions.IgnoreCase)) g.What = "Procura atualizações" + (g.Company != null ? " dos programas da " + g.Company : " de um programa");
            else if (g.Company == null) g.What = "O arquivo não diz quem fez. Pesquise antes de encerrar";
            else g.What = "Programa feito por " + g.Company;
            if (g.WhyProtected == null && HwCompanies.Any(c.Contains)) g.Caution = Hw;
        }

        // ───────────── Lista ─────────────
        /// <summary>Descobre quem está em uso: tem janela, é da mesma família de quem tem, ou é do mesmo programa.</summary>
        class Usage
        {
            readonly Dictionary<int, Proc> _all;
            readonly HashSet<int> _used = new HashSet<int>();
            readonly HashSet<string> _dirs = new HashSet<string>();

            public Usage(Dictionary<int, Proc> all)
            {
                _all = all;
                foreach (int pid in WithWindow())
                {
                    if (!all.TryGetValue(pid, out var p) || !Mine(p)) continue;
                    _dirs.Add(DirOf(KeyOf(p.Path)));
                    foreach (var a in Chain(p)) _used.Add(a.Pid); // quem abriu um programa em uso também está em uso (launcher de um jogo)
                }
            }
            static bool Mine(Proc p) => p.Path != null && !p.Path.ToLowerInvariant().StartsWith(Win);
            /// <summary>O processo e quem o abriu, até chegar no Windows.</summary>
            IEnumerable<Proc> Chain(Proc p)
            {
                for (int i = 0; p != null && Mine(p) && i < 20; i++)
                {
                    yield return p;
                    if (!_all.TryGetValue(p.Parent, out var up) || up.Created > p.Created) yield break; // número de processo reaproveitado
                    p = up;
                }
            }
            public bool InUse(string key, IEnumerable<int> pids)
            {
                string dir = DirOf(key);
                if (_dirs.Any(d => SameApp(d, dir))) return true;
                return pids.Any(id => _all.TryGetValue(id, out var p) && Chain(p).Any(a => _used.Contains(a.Pid)));
            }
        }

        public static List<ProcGroup> List()
        {
            var all = Snapshot();
            var use = new Usage(all);
            var ram = new Dictionary<int, long>();
            foreach (var p in Process.GetProcesses()) { try { ram[p.Id] = p.WorkingSet64; } catch { } finally { p.Dispose(); } }

            var r = new List<ProcGroup>();
            foreach (var g in all.Values.Where(p => p.Path != null).GroupBy(p => p.Path, StringComparer.OrdinalIgnoreCase))
            {
                var (name, company) = Info(g.Key);
                var x = new ProcGroup { Path = g.Key, Key = KeyOf(g.Key), Exe = System.IO.Path.GetFileName(g.Key), Name = name, Company = company, Pids = g.Select(p => p.Pid).ToList() };
                x.Ram = x.Pids.Sum(id => ram.TryGetValue(id, out var m) ? m : 0);
                x.WhyProtected = WhyProtected(x.Path, company, g.Any(p => p.Critical));
                Describe(x);
                x.Kind = x.WhyProtected != null ? ProcKind.Protected : use.InUse(x.Key, x.Pids) ? ProcKind.Open : ProcKind.Background;
                r.Add(x);
            }
            return r.OrderByDescending(x => x.Ram).ToList();
        }

        // ───────────── Encerrar ─────────────
        /// <summary>Encerra todos os processos do programa. Confere de novo o caminho e a proteção antes de cada um.</summary>
        public static bool End(string key)
        {
            Native.EnablePrivilege("SeDebugPrivilege");
            bool ok = true;
            foreach (var q in Snapshot().Values.Where(p => p.Path != null && KeyOf(p.Path) == key))
            {
                if (WhyProtected(q.Path, Info(q.Path).company, q.Critical) != null) { ok = false; continue; }
                try
                {
                    using (var p = Process.GetProcessById(q.Pid))
                    {
                        var now = Query(q.Pid, 0);
                        if (now.Created != q.Created) continue; // já fechou, e o número passou para outro processo
                        p.Kill();
                        if (!p.WaitForExit(4000)) ok = false;
                    }
                }
                catch (ArgumentException) { }          // já tinha fechado
                catch (InvalidOperationException) { }  // idem
                catch (Exception ex) { ok = false; Log.Error("Encerrar " + q.Path, ex); }
            }
            return ok;
        }

        // ───────────── Impedir que volte ─────────────
        /// <summary>Lê o .exe de uma linha de comando ("C:\a b\x.exe" -arg, ou sem aspas).</summary>
        static string ExeIn(string cmd)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd ?? "").Trim();
            if (cmd.StartsWith("\"")) { int e = cmd.IndexOf('"', 1); cmd = e > 0 ? cmd.Substring(1, e - 1) : cmd.Substring(1); }
            else { int e = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); if (e > 0) cmd = cmd.Substring(0, e + 4); }
            if (cmd.StartsWith(@"\??\")) cmd = cmd.Substring(4);
            if (cmd.Contains("~")) try { cmd = System.IO.Path.GetFullPath(cmd); } catch { }
            return cmd;
        }

        /// <summary>A linha de comando abre este programa? Direto, ou por um ajudante da mesma pasta (Update.exe --processStart Discord.exe).</summary>
        static bool Opens(string cmd, string key, string exe)
        {
            string file = KeyOf(ExeIn(cmd));
            if (file == key) return true;
            return Regex.IsMatch(cmd ?? "", @"(^|[\\/""\s=])" + Regex.Escape(exe) + @"($|[""\s])", RegexOptions.IgnoreCase) && SameApp(DirOf(file), DirOf(key));
        }

        static bool ShortcutOpens(string lnk, string exe)
        {
            try
            {
                if (!lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return false;
                var b = File.ReadAllBytes(lnk);
                return Encoding.Unicode.GetString(b).IndexOf("\\" + exe, StringComparison.OrdinalIgnoreCase) >= 0
                    || Encoding.Unicode.GetString(b, 1, b.Length - 1).IndexOf("\\" + exe, StringComparison.OrdinalIgnoreCase) >= 0
                    || Encoding.Default.GetString(b).IndexOf("\\" + exe, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        const string Uwp = @"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\";
        const string SvcKey = @"HKLM\SYSTEM\CurrentControlSet\Services\";
        const char T = '\t';

        /// <summary>Acha tudo que abre o programa sozinho. Só lê; cada linha guarda também como desfazer.</summary>
        public static List<string> Plan(string path)
        {
            string key = KeyOf(path), exe = System.IO.Path.GetFileName(path);
            var r = new List<string>();
            // 1) Inicialização do Windows
            foreach (var it in Startup.List().Where(i => i.Enabled && (Opens(i.Command, key, exe) || ShortcutOpens(i.Command ?? "", exe))))
                r.Add(string.Join(T.ToString(), "run", it.ApprovedKey, it.ApprovedName, Reg.Get(it.ApprovedKey, it.ApprovedName) is byte[] b ? Convert.ToBase64String(b) : ""));
            // 2) Aplicativos da Microsoft Store
            var m = Regex.Match(path, @"\\WindowsApps\\([^_\\]+)_[^\\]*_([^_\\]+)\\", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                string fam = Uwp + m.Groups[1].Value + "_" + m.Groups[2].Value;
                foreach (var task in Reg.SubKeys(fam)) if (Reg.GetInt(fam + "\\" + task, "State") == 2) r.Add("store" + T + fam + "\\" + task);
            }
            // 3) Tarefas agendadas (as do próprio Windows ficam de fora)
            foreach (Match t in Regex.Matches(Shell.Run("schtasks.exe", "/query /xml ONE"), @"<!--\s*(\\.+?)\s*-->\s*(<Task\b[\s\S]*?</Task>)"))
            {
                string name = t.Groups[1].Value, xml = t.Groups[2].Value;
                if (name.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase) || name.Equals("\\" + AutoStart.TaskName, StringComparison.OrdinalIgnoreCase)) continue;
                var set = Regex.Match(xml, @"<Settings>[\s\S]*?</Settings>").Value;
                if (Regex.IsMatch(set, @"<Enabled>\s*false\s*</Enabled>")) continue;
                foreach (Match x in Regex.Matches(xml, @"<Command>([\s\S]*?)</Command>(\s*<Arguments>([\s\S]*?)</Arguments>)?"))
                    if (Opens("\"" + WebUtility.HtmlDecode(x.Groups[1].Value).Trim().Trim('"') + "\" " + WebUtility.HtmlDecode(x.Groups[3].Value), key, exe)) { r.Add("task" + T + name); break; }
            }
            // 4) Serviços
            foreach (var s in Reg.SubKeys(SvcKey.TrimEnd('\\')))
            {
                int type = Reg.GetInt(SvcKey + s, "Type") ?? 0, start = Svc.StartType(s) ?? Svc.Disabled;
                if ((type & 0x30) == 0 || (start != Svc.Auto && start != Svc.Manual)) continue;
                if (KeyOf(ExeIn(Reg.GetStr(SvcKey + s, "ImagePath"))) != key) continue;
                r.Add(string.Join(T.ToString(), "svc", s, start, Reg.GetInt(SvcKey + s, "DelayedAutostart") == 1 ? 1 : 0));
            }
            return r;
        }

        /// <summary>Explica em uma linha o que o item do plano faz.</summary>
        public static string Explain(string line)
        {
            var p = line.Split(T);
            switch (p[0])
            {
                case "run": return "Não abre mais junto com o Windows";
                case "store": return "Não abre mais junto com o Windows";
                case "task": return "Tarefa agendada desligada: " + p[1].Substring(p[1].LastIndexOf('\\') + 1);
                default: return "Serviço desligado: " + (Reg.GetStr(SvcKey + p[1], "DisplayName") is string d && !d.StartsWith("@") ? d : p[1]);
            }
        }

        static void Apply(string line)
        {
            var p = line.Split(T);
            if (p[0] == "run") Startup.SetEnabled(new StartupItem { ApprovedKey = p[1], ApprovedName = p[2] }, false);
            else if (p[0] == "store") Reg.SetDword(p[1], "State", 1);
            else if (p[0] == "task") Tasks.SetEnabled(p[1], false);
            else if (p[0] == "svc") Svc.Disable(p[1]);
        }

        /// <summary>Volta um item ao que era. Se alguém já religou por outro caminho, não mexe.</summary>
        static bool Restore(string line)
        {
            var p = line.Split(T);
            if (p[0] == "run")
            {
                if (!(Reg.Get(p[1], p[2]) is byte[] now) || now.Length == 0 || (now[0] & 1) == 0) return true;
                if (p[3] == "") Reg.Delete(p[1], p[2]); else Reg.Set(p[1], p[2], Convert.FromBase64String(p[3]), RegistryValueKind.Binary);
                return !(Reg.Get(p[1], p[2]) is byte[] b) || (b[0] & 1) == 0;
            }
            if (p[0] == "store") { if (Reg.GetInt(p[1], "State") == 1) Reg.SetDword(p[1], "State", 2); return Reg.GetInt(p[1], "State") != 1; }
            if (p[0] == "task") { if (!Tasks.Exists(p[1])) return true; Tasks.SetEnabled(p[1], true); return !TaskOff(p[1]); }
            if (!Svc.Exists(p[1]) || Svc.StartType(p[1]) != Svc.Disabled) return true;
            int type = int.Parse(p[2]);
            Svc.SetStart(p[1], type, p[3] == "1", type == Svc.Auto);
            return Svc.StartType(p[1]) == type;
        }

        static bool TaskOff(string name) =>
            Regex.IsMatch(Regex.Match(Shell.Run("schtasks.exe", "/query /tn \"" + name + "\" /xml"), @"<Settings>[\s\S]*?</Settings>").Value, @"<Enabled>\s*false\s*</Enabled>");

        // ───────────── Lista de bloqueados (guardada no registro do app) ─────────────
        const string Store = Reg.AppKey + @"\Blocked";
        static readonly object L = new object();
        static List<BlockedApp> _blocked;

        static List<BlockedApp> Load()
        {
            if (_blocked != null) return _blocked;
            var r = new List<BlockedApp>();
            foreach (var id in Reg.SubKeys(Store))
            {
                string k = Store + "\\" + id, path = Reg.GetStr(k, "Path");
                if (string.IsNullOrEmpty(path)) continue;
                r.Add(new BlockedApp
                {
                    Id = id, Path = path, Key = KeyOf(path), Exe = System.IO.Path.GetFileName(path), Name = Reg.GetStr(k, "Name") ?? id, What = Reg.GetStr(k, "What") ?? "",
                    Undo = (Reg.GetStr(k, "Undo") ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList(), Stopped = Reg.GetInt(k, "Stopped") ?? 0
                });
            }
            return _blocked = r;
        }
        static void Save(BlockedApp a)
        {
            string k = Store + "\\" + a.Id;
            Reg.SetStr(k, "Path", a.Path); Reg.SetStr(k, "Name", a.Name); Reg.SetStr(k, "What", a.What ?? ""); Reg.SetStr(k, "Undo", string.Join("\n", a.Undo)); Reg.SetDword(k, "Stopped", a.Stopped);
        }

        public static List<BlockedApp> Blocked { get { lock (L) return Load().ToList(); } }
        public static bool Any { get { lock (L) return Load().Count > 0; } }
        public static bool IsBlocked(string key) { lock (L) return Load().Any(b => b.Key == key); }

        /// <summary>Encerra e desliga tudo que abre o programa sozinho. O registro para desfazer é salvo antes de mudar qualquer coisa.</summary>
        public static bool Block(ProcGroup g, List<string> plan)
        {
            if (g.WhyProtected != null) return false;
            BlockedApp a;
            lock (L)
            {
                a = Load().FirstOrDefault(b => b.Key == g.Key);
                if (a == null) Load().Add(a = new BlockedApp { Id = Guid.NewGuid().ToString("N"), Key = g.Key, Exe = g.Exe, Name = g.Name, Path = g.Path, What = g.What });
                foreach (var line in plan) if (!a.Undo.Contains(line)) a.Undo.Add(line);
                Save(a);
            }
            foreach (var line in plan) Apply(line);
            Log.Info("Encerrado para sempre: " + g.Path + " (" + plan.Count + " itens de inicialização)");
            return End(g.Key);
        }

        /// <summary>Desfaz o bloqueio. O que não voltar continua na lista, para tentar de novo.</summary>
        public static bool Unblock(string id)
        {
            BlockedApp a;
            lock (L) a = Load().FirstOrDefault(b => b.Id == id);
            if (a == null) return true;
            var left = new List<string>();
            foreach (var line in a.Undo) { bool ok = false; try { ok = Restore(line); } catch (Exception ex) { Log.Error("Desbloquear " + line, ex); } if (!ok) left.Add(line); }
            lock (L)
            {
                if (left.Count > 0) { a.Undo = left; Save(a); Log.Info("Desbloqueio incompleto: " + a.Path); return false; }
                Load().Remove(a);
                Reg.DeleteKey(Store + "\\" + a.Id);
            }
            Log.Info("Desbloqueado: " + a.Path);
            return true;
        }

        /// <summary>Tempo que o programa pode ficar escondido antes de ser encerrado (dá tempo de abrir a janela em PC lento).</summary>
        public static TimeSpan Grace = TimeSpan.FromSeconds(60);
        static int _busy;

        /// <summary>
        /// Chamado por timer: se um bloqueado voltou e está escondido há mais de um minuto, encerra de novo.
        /// Se o usuário abriu o programa (há janela), ele funciona normalmente.
        /// </summary>
        public static void Poll()
        {
            var list = Blocked;
            if (list.Count == 0 || System.Threading.Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var names = new HashSet<string>(list.Select(b => System.IO.Path.GetFileNameWithoutExtension(b.Exe)), StringComparer.OrdinalIgnoreCase);
                bool any = false;
                foreach (var p in Process.GetProcesses()) { try { any |= names.Contains(p.ProcessName); } catch { } finally { p.Dispose(); } }
                if (!any) { foreach (var b in list) b.HiddenSince = null; return; }

                var all = Snapshot(); var use = new Usage(all);
                foreach (var b in list)
                {
                    var pids = all.Values.Where(p => p.Path != null && KeyOf(p.Path) == b.Key).Select(p => p.Pid).ToList();
                    if (pids.Count == 0 || use.InUse(b.Key, pids)) { b.HiddenSince = null; continue; }
                    if (b.HiddenSince == null) { b.HiddenSince = DateTime.UtcNow; continue; }
                    if (DateTime.UtcNow - b.HiddenSince < Grace) continue;
                    b.HiddenSince = null;
                    if (!IsBlocked(b.Key)) continue; // desbloqueado enquanto conferia
                    End(b.Key);
                    lock (L) if (Load().Contains(b)) { b.Stopped++; Save(b); }
                    Log.Info("Voltou escondido e foi encerrado: " + b.Path);
                }
            }
            catch (Exception ex) { Log.Error("Background.Poll", ex); }
            finally { System.Threading.Interlocked.Exchange(ref _busy, 0); }
        }
    }
}
