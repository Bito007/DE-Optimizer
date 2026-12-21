using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Win32;

namespace DEOptimizer.Core
{
    public class InstalledApp
    {
        public string Name, Publisher, Version, UninstallCmd, QuietUninstallCmd, Location, Key;
        public long SizeKB;
        public DateTime? Installed;
        public bool Is64;
        public string SizeText => SizeKB > 0 ? (SizeKB >= 1048576 ? (SizeKB / 1048576.0).ToString("0.0") + " GB" : (SizeKB / 1024.0).ToString("0") + " MB") : "";
    }

    /// <summary>Lista e desinstala programas, no estilo do Geek Uninstaller.</summary>
    public static class Programs
    {
        public static List<InstalledApp> List()
        {
            var apps = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
            void Scan(RegistryHive hive, RegistryView view)
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(hive, view))
                    using (var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (uninstall == null) return;
                        foreach (var sub in uninstall.GetSubKeyNames())
                        {
                            try
                            {
                                using (var k = uninstall.OpenSubKey(sub))
                                {
                                    if (k == null) continue;
                                    string name = k.GetValue("DisplayName") as string;
                                    if (string.IsNullOrWhiteSpace(name)) continue;
                                    if ((k.GetValue("SystemComponent") as int?) == 1) continue;
                                    if (!string.IsNullOrEmpty(k.GetValue("ParentKeyName") as string)) continue;
                                    string uninst = k.GetValue("UninstallString") as string;
                                    if (string.IsNullOrWhiteSpace(uninst)) continue;
                                    if (apps.ContainsKey(name)) continue;

                                    var app = new InstalledApp
                                    {
                                        Name = name.Trim(),
                                        Publisher = (k.GetValue("Publisher") as string)?.Trim(),
                                        Version = (k.GetValue("DisplayVersion") as string)?.Trim(),
                                        UninstallCmd = uninst,
                                        QuietUninstallCmd = k.GetValue("QuietUninstallString") as string,
                                        Location = k.GetValue("InstallLocation") as string,
                                        Key = (hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM") + @"\...\Uninstall\" + sub,
                                        Is64 = view == RegistryView.Registry64,
                                        SizeKB = (k.GetValue("EstimatedSize") as int?) ?? 0
                                    };
                                    string d = k.GetValue("InstallDate") as string;
                                    if (!string.IsNullOrEmpty(d) && d.Length == 8 && DateTime.TryParseExact(d, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt))
                                        app.Installed = dt;
                                    apps[name] = app;
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
            Scan(RegistryHive.LocalMachine, RegistryView.Registry64);
            Scan(RegistryHive.LocalMachine, RegistryView.Registry32);
            Scan(RegistryHive.CurrentUser, RegistryView.Registry64);
            return apps.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Executa o desinstalador do programa (abre o assistente do próprio programa).</summary>
        public static bool Uninstall(InstalledApp app)
        {
            try
            {
                string cmd = app.UninstallCmd;
                if (string.IsNullOrWhiteSpace(cmd)) return false;
                string file, args;
                if (cmd.StartsWith("\""))
                {
                    int end = cmd.IndexOf('"', 1);
                    file = cmd.Substring(1, end - 1);
                    args = cmd.Substring(end + 1).Trim();
                }
                else if (cmd.StartsWith("MsiExec", StringComparison.OrdinalIgnoreCase))
                {
                    file = "msiexec.exe";
                    args = cmd.Substring(cmd.IndexOf(' ') + 1);
                }
                else
                {
                    int sp = cmd.IndexOf(".exe ", StringComparison.OrdinalIgnoreCase);
                    if (sp > 0) { file = cmd.Substring(0, sp + 4); args = cmd.Substring(sp + 5); }
                    else { file = cmd; args = ""; }
                }
                var psi = new ProcessStartInfo(file, args) { UseShellExecute = true };
                Process.Start(psi);
                Log.Info("Desinstalando " + app.Name);
                return true;
            }
            catch (Exception ex) { Log.Error("Uninstall " + app.Name, ex); return false; }
        }
    }

    public class Leftover
    {
        public bool IsFolder;
        public string Path;        // pasta no disco, ou chave de registro (HKCU\..., HKLM\...)
        public long SizeKB;
        public bool Selected = true;
        public string Display => (IsFolder ? "📁 " : "🔑 ") + Path + (IsFolder && SizeKB > 0 ? "   (" + (SizeKB >= 1048576 ? (SizeKB / 1048576.0).ToString("0.0") + " GB" : (SizeKB / 1024.0).ToString("0") + " MB") + ")" : "");
    }

    /// <summary>Procura e remove resquícios deixados por um programa (pastas e chaves de registro).</summary>
    public static class Leftovers
    {
        static string Env(string v) => Environment.ExpandEnvironmentVariables(v);

        static long FolderSizeKB(string d)
        {
            long s = 0;
            try
            {
                foreach (var f in System.IO.Directory.EnumerateFiles(d, "*", System.IO.SearchOption.AllDirectories))
                { try { s += new System.IO.FileInfo(f).Length; } catch { } }
            }
            catch { }
            return s / 1024;
        }

        static string Token(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            foreach (var w in s.Split(new[] { ' ', ',', '.', '-', '_', '(', ')' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string c = new string(w.Where(char.IsLetterOrDigit).ToArray());
                if (c.Length >= 4 && !c.Equals("inc", StringComparison.OrdinalIgnoreCase) && !IsVersion(c)) return c.ToLowerInvariant();
            }
            return null;
        }
        static bool IsVersion(string s) => s.All(c => char.IsDigit(c) || c == 'v');

        /// <summary>Fecha processos que estão rodando de dentro da pasta de instalação do programa.</summary>
        public static void KillProcesses(InstalledApp app)
        {
            string loc = app.Location?.TrimEnd('\\', '"').Trim('"');
            if (string.IsNullOrWhiteSpace(loc)) return;
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcesses())
                {
                    try
                    {
                        string path = p.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(path) && path.StartsWith(loc, StringComparison.OrdinalIgnoreCase))
                        { p.Kill(); p.WaitForExit(4000); }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch (Exception ex) { Log.Error("KillProcesses " + app.Name, ex); }
        }

        public static List<Leftover> Scan(InstalledApp app)
        {
            var found = new List<Leftover>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddFolder(string path)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                path = path.TrimEnd('\\', '"').Trim('"');
                try { if (!System.IO.Directory.Exists(path)) return; } catch { return; }
                // segurança: nunca a raiz de um disco nem pastas de sistema inteiras
                var low = path.ToLowerInvariant();
                string[] forbidden = { @"c:\windows", @"c:\program files", @"c:\program files (x86)", @"c:\programdata", @"c:\users" };
                if (path.Length < 8 || forbidden.Any(f => low == f) || low.EndsWith(":\\")) return;
                if (seen.Add(low)) found.Add(new Leftover { IsFolder = true, Path = path, SizeKB = FolderSizeKB(path) });
            }
            void AddKey(string path)
            {
                if (Reg.KeyExists(path) && seen.Add(path.ToLowerInvariant())) found.Add(new Leftover { IsFolder = false, Path = path });
            }

            // 1) Pasta de instalação declarada
            AddFolder(app.Location);

            string nameTok = Token(app.Name);
            string pubTok = Token(app.Publisher);

            // 2) Procura pastas que combinam com o nome/fabricante nos locais comuns
            var roots = new[]
            {
                Env(@"%ProgramFiles%"), Env(@"%ProgramFiles(x86)%"),
                Env(@"%ProgramData%"), Env(@"%LocalAppData%"), Env(@"%AppData%"),
                Env(@"%LocalAppData%\Programs")
            };
            foreach (var root in roots.Distinct())
            {
                try
                {
                    if (!System.IO.Directory.Exists(root)) continue;
                    foreach (var dir in System.IO.Directory.GetDirectories(root))
                    {
                        string n = System.IO.Path.GetFileName(dir).ToLowerInvariant();
                        bool match = (nameTok != null && n.Contains(nameTok)) || (pubTok != null && n.Contains(pubTok) && pubTok.Length >= 4);
                        if (!match) continue;
                        AddFolder(dir);
                        // pasta do fabricante → procura a subpasta do programa
                        if (pubTok != null && n.Contains(pubTok) && nameTok != null)
                            try { foreach (var sub in System.IO.Directory.GetDirectories(dir)) if (System.IO.Path.GetFileName(sub).ToLowerInvariant().Contains(nameTok)) AddFolder(sub); }
                            catch { }
                    }
                }
                catch { }
            }

            // 3) Chaves de registro do programa/fabricante
            foreach (var hive in new[] { "HKCU", "HKLM" })
            {
                foreach (var bas in new[] { hive + @"\Software", hive + @"\Software\WOW6432Node" })
                {
                    if (app.Publisher != null) { AddKey(bas + "\\" + app.Publisher + "\\" + app.Name); AddKey(bas + "\\" + app.Publisher); }
                    AddKey(bas + "\\" + app.Name);
                }
            }
            // 4) A própria chave de desinstalação (pode sobrar se a desinstalação falhar)
            if (app.Key != null)
            {
                string sub = app.Key.Substring(app.Key.LastIndexOf('\\') + 1);
                AddKey($@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{sub}");
                AddKey($@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{sub}");
                AddKey($@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{sub}");
            }
            return found;
        }

        /// <summary>Remove os resquícios selecionados. Pastas vão para a Lixeira; o registro é exportado antes de apagar.</summary>
        public static (int folders, int keys) Remove(IEnumerable<Leftover> items, string appName)
        {
            var list = items.Where(i => i.Selected).ToList();
            var folders = list.Where(i => i.IsFolder).Select(i => i.Path).ToList();
            var keys = list.Where(i => !i.IsFolder).Select(i => i.Path).ToList();

            // Backup do registro antes de apagar
            if (keys.Count > 0)
            {
                try
                {
                    string dir = Log.Dir;
                    System.IO.Directory.CreateDirectory(dir);
                    string file = System.IO.Path.Combine(dir, "backup_" + Sanitize(appName) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".reg");
                    foreach (var k in keys)
                        Shell.Run("reg.exe", $"export \"{k}\" \"{file}\" /y", 20000);
                }
                catch (Exception ex) { Log.Error("Backup registro", ex); }
            }

            int f = 0;
            if (folders.Count > 0) { try { Native.Recycle(folders); } catch { } }
            foreach (var path in folders)
            {
                try { if (System.IO.Directory.Exists(path)) System.IO.Directory.Delete(path, true); } catch { }
                if (!System.IO.Directory.Exists(path)) f++;
            }
            int kk = 0;
            foreach (var k in keys) { Reg.DeleteKey(k); if (!Reg.KeyExists(k)) kk++; }
            Log.Info($"Desinstalação profunda de {appName}: {f} pastas, {kk} chaves removidas");
            return (f, kk);
        }

        static string Sanitize(string s) => new string((s ?? "app").Where(c => char.IsLetterOrDigit(c)).ToArray());
    }

    /// <summary>Recomendação de preset a partir de uma análise simples da máquina.</summary>
    public static class Recommendation
    {
        public static Preset Compute(out string reason)
        {
            double ramGB = SysInfo.Ram().totalGB;
            int cores = Environment.ProcessorCount;
            string ramTxt = ramGB > 0 ? ramGB.ToString("0.#") + " GB de RAM" : "pouca RAM";
            if ((ramGB > 0 && ramGB <= 3.2) || cores <= 2)
            {
                reason = "Seu PC tem " + ramTxt + " e " + cores + " núcleos — vale desativar o máximo possível.";
                return Preset.MuitoBaixo;
            }
            if ((ramGB > 0 && ramGB <= 4.5))
            {
                reason = "Seu PC tem " + ramTxt + " e " + cores + " núcleos — um modo bem leve ajuda bastante.";
                return Preset.Baixo;
            }
            reason = "Seu PC tem " + ramTxt + " e " + cores + " núcleos — o modo equilibrado já ajuda sem desativar recursos úteis.";
            return Preset.Medio;
        }
    }
}
