using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DEOptimizer.Core
{
    /// <summary>Contadores de desempenho para o overlay: CPU, RAM, GPU, disco e (opcional) FPS.</summary>
    public static class Perf
    {
        static PerformanceCounter _disk;
        static bool _gpuTried, _gpuOk;
        static List<PerformanceCounter> _gpuCounters;

        public static int Cpu() => SysInfo.CpuPct();

        public static (double usedGB, double totalGB, int pct) Ram() => SysInfo.Ram();

        public static int Disk()
        {
            try
            {
                if (_disk == null) _disk = new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total", true);
                return (int)Math.Max(0, Math.Min(100, _disk.NextValue()));
            }
            catch { return -1; }
        }

        /// <summary>Uso total da GPU (%). Usa os contadores "GPU Engine" do Windows. -1 se indisponível.</summary>
        public static int Gpu()
        {
            try
            {
                if (!_gpuTried)
                {
                    _gpuTried = true;
                    var cat = new PerformanceCounterCategory("GPU Engine");
                    var names = cat.GetInstanceNames().Where(n => n.Contains("engtype_3D") || n.Contains("engtype_Graphics")).ToArray();
                    _gpuCounters = names.Select(n => { try { return new PerformanceCounter("GPU Engine", "Utilization Percentage", n, true); } catch { return null; } })
                                        .Where(c => c != null).ToList();
                    foreach (var c in _gpuCounters) { try { c.NextValue(); } catch { } }
                    _gpuOk = _gpuCounters.Count > 0;
                }
                if (!_gpuOk) return -1;
                float sum = 0;
                foreach (var c in _gpuCounters) { try { sum += c.NextValue(); } catch { } }
                return (int)Math.Max(0, Math.Min(100, sum));
            }
            catch { _gpuOk = false; return -1; }
        }

        public static string CpuTemp() => null; // temperatura exige driver/WMI específico; omitido por segurança
    }

    /// <summary>
    /// Mede o FPS de um jogo usando o PresentMon, se o PresentMon.exe estiver na pasta do app.
    /// É a forma oficial e segura (não injeta nada no jogo).
    /// </summary>
    public static class FpsMeter
    {
        static Process _proc;
        static double _fps;
        static readonly object _l = new object();
        public static bool Running { get; private set; }

        // v2.3: o PresentMon NÃO vem mais embutido (extrair e rodar um .exe escondido parece "dropper" para antivírus).
        // Fica como arquivo separado ao lado do DEOptimizer.exe; versões antigas podem ter deixado uma cópia na pasta de dados.
        static string ExtractedPath => Path.Combine(Log.Dir, "PresentMon.exe");

        static string PresentMonPath
        {
            get
            {
                try
                {
                    // 1) se o usuário colocou um PresentMon.exe ao lado do app, usa ele
                    string dir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                    foreach (var n in new[] { "PresentMon.exe", "presentmon.exe" })
                    {
                        string p = Path.Combine(dir, n);
                        if (File.Exists(p)) return p;
                    }
                }
                catch { }
                return ExtractedPath; // 2) senão, o extraído do recurso embutido
            }
        }

        static bool? _extracted;
        /// <summary>Garante que o PresentMon.exe embutido esteja disponível em disco.</summary>
        public static bool EnsureExtracted()
        {
            if (_extracted == true) return true;
            try
            {
                string path = PresentMonPath;
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (var res = asm.GetManifestResourceStream("PresentMon.exe"))
                {
                    if (res == null) { _extracted = File.Exists(path); return _extracted.Value; }
                    long want = res.Length;
                    if (File.Exists(path) && new FileInfo(path).Length == want) { _extracted = true; return true; }
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var fs = File.Create(path)) res.CopyTo(fs);
                    _extracted = true;
                    return true;
                }
            }
            catch (Exception ex) { Log.Error("FpsMeter.EnsureExtracted", ex); return File.Exists(ExtractedPath); }
        }

        public static bool Available => EnsureExtracted();

        public static double Fps { get { lock (_l) return _fps; } }

        /// <summary>Nome do processo medido agora (sem .exe), ou null.</summary>
        public static string CurrentName { get; private set; }

        public static void Start(string processName)
        {
            Stop();
            if (!Available) return;
            CurrentName = processName;
            try
            {
                var psi = new ProcessStartInfo(PresentMonPath,
                    $"--process_name {processName}.exe --output_stdout --stop_existing_session --terminate_on_proc_exit")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                _proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                _proc.OutputDataReceived += (s, e) => Parse(e.Data);
                _proc.Start();
                _proc.BeginOutputReadLine();
                Running = true;
                Log.Info("FPS (PresentMon) iniciado para " + processName);
            }
            catch (Exception ex) { Log.Error("FpsMeter.Start", ex); Running = false; }
        }

        static int _idxMs = -1;
        static void Parse(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            try
            {
                var cols = line.Split(',');
                if (_idxMs < 0)
                {
                    // Cabeçalho CSV: acha a coluna de intervalo entre quadros
                    for (int i = 0; i < cols.Length; i++)
                        if (cols[i].IndexOf("msBetweenPresents", StringComparison.OrdinalIgnoreCase) >= 0) { _idxMs = i; return; }
                    if (cols.Any(c => c.Contains("Application"))) return; // era cabeçalho sem a coluna esperada
                    return;
                }
                if (_idxMs < cols.Length && double.TryParse(cols[_idxMs], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var ms) && ms > 0)
                    lock (_l) _fps = _fps <= 0 ? 1000.0 / ms : _fps * 0.85 + (1000.0 / ms) * 0.15; // suaviza
            }
            catch { }
        }

        public static void Stop()
        {
            Running = false; _idxMs = -1; CurrentName = null;
            lock (_l) _fps = 0;
            try { if (_proc != null && !_proc.HasExited) _proc.Kill(); } catch { }
            _proc = null;
        }
    }
}
