using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace DEOptimizer.Core
{
    /// <summary>Acesso ao registro sempre na visão nativa (64 bits em sistemas 64 bits).</summary>
    public static class Reg
    {
        static RegistryView View => Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;

        static RegistryKey Root(string path, out string sub)
        {
            int i = path.IndexOf('\\');
            string hive = i < 0 ? path : path.Substring(0, i);
            sub = i < 0 ? "" : path.Substring(i + 1);
            switch (hive.ToUpperInvariant())
            {
                case "HKLM": return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, View);
                case "HKCU": return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, View);
                case "HKCR": return RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, View);
                case "HKU": return RegistryKey.OpenBaseKey(RegistryHive.Users, View);
                default: throw new ArgumentException("Hive inválida: " + hive);
            }
        }

        public static object Get(string path, string name)
        {
            try
            {
                using (var root = Root(path, out var sub))
                using (var k = root.OpenSubKey(sub, false))
                    return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            }
            catch (Exception ex) { Log.Error("Reg.Get " + path + "\\" + name, ex); return null; }
        }

        public static int? GetInt(string path, string name)
        {
            var v = Get(path, name);
            if (v == null) return null;
            try
            {
                if (v is int i) return i;
                if (v is long l) return unchecked((int)l);
                if (v is string s && int.TryParse(s, out var p)) return p;
            }
            catch { }
            return null;
        }

        public static string GetStr(string path, string name) => Get(path, name)?.ToString();

        public static bool KeyExists(string path)
        {
            try
            {
                using (var root = Root(path, out var sub))
                using (var k = root.OpenSubKey(sub, false)) return k != null;
            }
            catch { return false; }
        }

        public static void SetDword(string path, string name, int value) => Set(path, name, value, RegistryValueKind.DWord);
        public static void SetDword(string path, string name, uint value) => Set(path, name, unchecked((int)value), RegistryValueKind.DWord);
        public static void SetStr(string path, string name, string value) => Set(path, name, value, RegistryValueKind.String);

        public static void Set(string path, string name, object value, RegistryValueKind kind)
        {
            try
            {
                using (var root = Root(path, out var sub))
                using (var k = root.CreateSubKey(sub, true))
                    k.SetValue(name ?? "", value, kind);
            }
            catch (Exception ex) { Log.Error("Reg.Set " + path + "\\" + name, ex); }
        }

        public static void Delete(string path, string name)
        {
            try
            {
                using (var root = Root(path, out var sub))
                using (var k = root.OpenSubKey(sub, true))
                    k?.DeleteValue(name, false);
            }
            catch (Exception ex) { Log.Error("Reg.Delete " + path + "\\" + name, ex); }
        }

        public static void DeleteKey(string path)
        {
            try
            {
                using (var root = Root(path, out var sub))
                    root.DeleteSubKeyTree(sub, false);
            }
            catch (Exception ex) { Log.Error("Reg.DeleteKey " + path, ex); }
        }

        public static string[] ValueNames(string path)
        {
            try
            {
                using (var root = Root(path, out var sub))
                using (var k = root.OpenSubKey(sub, false))
                    return k?.GetValueNames() ?? new string[0];
            }
            catch { return new string[0]; }
        }

        public static string[] SubKeys(string path)
        {
            try
            {
                using (var root = Root(path, out var sub))
                using (var k = root.OpenSubKey(sub, false))
                    return k?.GetSubKeyNames() ?? new string[0];
            }
            catch { return new string[0]; }
        }

        // Armazena dados do próprio app (backup de valores, configurações)
        public const string AppKey = @"HKCU\Software\DEOptimizer";
        public static string AppGet(string name) => GetStr(AppKey, name);
        public static void AppSet(string name, string value) => SetStr(AppKey, name, value);
    }

    /// <summary>Serviços do Windows: lê/grava o tipo de inicialização pelo registro (independe de idioma).</summary>
    public static class Svc
    {
        public const int Auto = 2, Manual = 3, Disabled = 4;
        static string P(string name) => @"HKLM\SYSTEM\CurrentControlSet\Services\" + name;

        public static bool Exists(string name) => Reg.KeyExists(P(name));
        public static int? StartType(string name) => Reg.GetInt(P(name), "Start");

        public static bool IsDisabled(string name) => !Exists(name) || StartType(name) == Disabled;

        public static void Disable(string name)
        {
            if (!Exists(name)) return;
            Shell.Run("sc.exe", "stop \"" + name + "\"", 15000);
            Shell.Run("sc.exe", "config \"" + name + "\" start= disabled", 15000);
            if (StartType(name) != Disabled) Reg.SetDword(P(name), "Start", Disabled);
        }

        public static void SetStart(string name, int type, bool delayed = false, bool start = false)
        {
            if (!Exists(name)) return;
            string t = type == Auto ? (delayed ? "delayed-auto" : "auto") : type == Manual ? "demand" : "disabled";
            Shell.Run("sc.exe", "config \"" + name + "\" start= " + t, 15000);
            if (StartType(name) != type) Reg.SetDword(P(name), "Start", type);
            if (start) Shell.Run("sc.exe", "start \"" + name + "\"", 15000);
        }
    }

    public static class Shell
    {
        /// <summary>Executa um programa oculto e devolve a saída padrão.</summary>
        public static string Run(string file, string args, int timeoutMs = 30000)
        {
            try
            {
                string exe = file;
                if (!Path.IsPathRooted(file))
                {
                    // Em app 32 bits, System32 é redirecionado; usa Sysnative quando existir.
                    string sys = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
                        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative")
                        : Environment.SystemDirectory;
                    string cand = Path.Combine(sys, file);
                    if (File.Exists(cand)) exe = cand;
                }
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.GetEncoding(GetOemCp()),
                    StandardErrorEncoding = Encoding.GetEncoding(GetOemCp()),
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                    string o = outTask.Wait(2000) ? outTask.Result : "";
                    string e = errTask.Wait(1000) ? errTask.Result : "";
                    if (p.HasExited && p.ExitCode != 0) Log.Info(file + " " + args + " => " + p.ExitCode + " " + e.Trim());
                    return o;
                }
            }
            catch (Exception ex) { Log.Error("Shell.Run " + file + " " + args, ex); return ""; }
        }

        static int GetOemCp()
        {
            try { int cp = Native.GetOEMCP(); return cp > 0 ? cp : 850; } catch { return 850; }
        }

        public static string PowerShell(string command, int timeoutMs = 120000) =>
            Run("WindowsPowerShell\\v1.0\\powershell.exe", "-NoProfile -NonInteractive -Command \"" + command.Replace("\"", "\\\"") + "\"", timeoutMs);

        public static void RestartExplorer()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("explorer")) { try { p.Kill(); p.WaitForExit(5000); } catch { } }
                System.Threading.Thread.Sleep(800);
                if (Process.GetProcessesByName("explorer").Length == 0)
                    Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            }
            catch (Exception ex) { Log.Error("RestartExplorer", ex); }
        }

        public static void Reboot() => Run("shutdown.exe", "/r /t 5 /c \"DE Optimizer: reiniciando para aplicar as otimizações\"");
    }

    public static class Log
    {
        static readonly object L = new object();
        public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DEOptimizer");
        static void W(string s)
        {
            try
            {
                lock (L)
                {
                    Directory.CreateDirectory(Dir);
                    string f = Path.Combine(Dir, "log.txt");
                    if (File.Exists(f) && new FileInfo(f).Length > 2_000_000) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + Environment.NewLine);
                }
            }
            catch { }
        }
        public static void Info(string s) => W("INFO  " + s);
        public static void Error(string s, Exception ex) => W("ERRO  " + s + " :: " + ex.GetType().Name + ": " + ex.Message);
    }

    public static class Native
    {
        [DllImport("kernel32.dll")] public static extern int GetOEMCP();

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public class MEMORYSTATUSEX
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        [DllImport("psapi.dll")] public static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("ntdll.dll")] public static extern uint NtSetSystemInformation(int infoClass, ref int info, int length);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool LookupPrivilegeValue(string sys, string name, out long luid);
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct TOKEN_PRIVILEGES { public int Count; public long Luid; public int Attr; }
        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES nw, int len, IntPtr prev, IntPtr retLen);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);

        public static bool EnablePrivilege(string name)
        {
            try
            {
                if (!OpenProcessToken(System.Diagnostics.Process.GetCurrentProcess().Handle, 0x0020 | 0x0008, out var tok)) return false;
                try
                {
                    if (!LookupPrivilegeValue(null, name, out var luid)) return false;
                    var tp = new TOKEN_PRIVILEGES { Count = 1, Luid = luid, Attr = 2 };
                    return AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
                }
                finally { CloseHandle(tok); }
            }
            catch { return false; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern bool SystemParametersInfo(uint action, uint param, IntPtr vparam, uint winIni);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

        public static void BroadcastSettingChange()
        {
            try { SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 1000, out _); } catch { }
            try { SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "Policy", 2, 1000, out _); } catch { }
        }

        [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

        /// <summary>Processo da janela em primeiro plano, e se ela ocupa a tela quase toda (jogo em tela cheia).</summary>
        public static int ForegroundProcessId(out bool fullscreen)
        {
            fullscreen = false;
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return 0;
                GetWindowThreadProcessId(h, out uint pid);
                if (GetWindowRect(h, out var r))
                {
                    int w = r.Right - r.Left, ht = r.Bottom - r.Top;
                    var sb = System.Windows.Forms.Screen.FromHandle(h).Bounds;
                    fullscreen = w >= sb.Width * 0.92 && ht >= sb.Height * 0.92;
                }
                return (int)pid;
            }
            catch { return 0; }
        }
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr hWnd, string app, string idList);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, int w, int l);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc;
            [MarshalAs(UnmanagedType.LPTStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPTStr)] public string pTo;
            public ushort fFlags; public bool fAnyOperationsAborted; public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPTStr)] public string lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Auto)] public static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        /// <summary>Manda arquivos para a Lixeira (reversível), não apaga de vez.</summary>
        public static bool Recycle(System.Collections.Generic.IEnumerable<string> paths)
        {
            var list = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
            if (list.Length == 0) return true;
            var op = new SHFILEOPSTRUCT
            {
                wFunc = 3 /*FO_DELETE*/,
                pFrom = string.Join("\0", list) + "\0\0",
                fFlags = 0x40 /*ALLOWUNDO*/ | 0x10 /*NOCONFIRMATION*/ | 0x4 /*SILENT*/ | 0x400 /*NOERRORUI*/
            };
            return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
        }

        // IMPORTANTE: tudo em Unicode (W). Antes ChangeDisplaySettings não tinha CharSet e caía na versão ANSI (A),
        // que recebia um DEVMODE Unicode (220 bytes) e lia os campos no lugar errado: o Windows recusava a troca.
        [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param);
        [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettingsEx(string device, IntPtr dm, IntPtr hwnd, uint flags, IntPtr param);
        [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsW", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettings(ref DEVMODE dm, uint flags);
        [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsW", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettings(IntPtr dm, uint flags);
        [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public uint dmFields;
            public int dmPositionX, dmPositionY; public uint dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels; public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
    }
}
