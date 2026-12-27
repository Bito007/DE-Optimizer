using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;

namespace DEOptimizer.Core
{
    public enum HealthLevel { Good, Unknown, Warn, Bad }

    public class HealthItem
    {
        public string Id, Title, Text; public HealthLevel Level;
        /// <summary>Site oficial do driver, quando houver.</summary>
        public string Url, UrlName;
    }

    /// <summary>Saúde do PC: discos, temperatura e driver de vídeo. Só lê sensores que o próprio Windows oferece (sem instalar driver).</summary>
    public static class Health
    {
        static List<ManagementObject> Query(string wql, string scope = @"root\cimv2")
        {
            try { using (var s = new ManagementObjectSearcher(scope, wql)) return s.Get().Cast<ManagementObject>().ToList(); }
            catch { return new List<ManagementObject>(); }
        }
        static long? Num(ManagementBaseObject o, string p) { try { var v = o[p]; return v == null ? (long?)null : Convert.ToInt64(v); } catch { return null; } }

        // ───────────── Discos ─────────────
        const string Storage = @"root\Microsoft\Windows\Storage";

        public static List<HealthItem> Disks()
        {
            var r = new List<HealthItem>();
            var letters = Query("SELECT DiskNumber, DriveLetter FROM MSFT_Partition", Storage).Where(o => (Num(o, "DriveLetter") ?? 0) > 0)
                .GroupBy(o => Num(o, "DiskNumber")).ToDictionary(g => g.Key ?? -1, g => string.Join(" ", g.Select(o => (char)Num(o, "DriveLetter").Value + ":").OrderBy(x => x)));
            // Aviso de falha do próprio disco (SMART), nos modelos em que o Windows oferece
            var failing = Query("SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus", @"root\wmi")
                .Where(o => { try { return (bool)o["PredictFailure"]; } catch { return false; } }).Select(o => (o["InstanceName"]?.ToString() ?? "").ToUpperInvariant()).ToList();
            var pnp = Query("SELECT Index, PNPDeviceID FROM Win32_DiskDrive").ToDictionary(o => Num(o, "Index") ?? -1, o => (o["PNPDeviceID"]?.ToString() ?? "").ToUpperInvariant());

            foreach (var d in Query("SELECT * FROM MSFT_PhysicalDisk", Storage))
            {
                long num = long.TryParse(d["DeviceId"]?.ToString(), out var n) ? n : -1;
                long health = Num(d, "HealthStatus") ?? 5, media = Num(d, "MediaType") ?? 0;
                bool predict = pnp.TryGetValue(num, out var id) && id.Length > 0 && failing.Any(f => f.StartsWith(id));
                long? wear = null, temp = null, errors = null, hours = null;
                try
                {
                    foreach (ManagementObject c in d.GetRelated("MSFT_StorageReliabilityCounter"))
                    { wear = Num(c, "Wear"); temp = Num(c, "Temperature"); errors = Num(c, "ReadErrorsUncorrected"); hours = Num(c, "PowerOnHours"); }
                }
                catch { }
                var it = new HealthItem
                {
                    Id = "disk" + num,
                    Title = (media == 4 ? "SSD " : media == 3 ? "HD " : "Disco ") + (d["FriendlyName"]?.ToString() ?? "").Trim() + (letters.TryGetValue(num, out var l) ? " (" + l + ")" : "")
                };
                Judge(it, health, predict, wear, errors);
                var extra = new List<string>();
                if (wear > 0 && wear <= 100) extra.Add((100 - wear) + "% de vida útil");
                if (temp > 0 && temp < 120) extra.Add(temp + " °C");
                if (hours > 0) extra.Add($"{hours:N0} horas de uso");
                if (extra.Count > 0) it.Text += "  ·  " + string.Join("  ·  ", extra);
                r.Add(it);
            }
            return r;
        }

        /// <summary>Transforma os números do disco em uma resposta. Público para poder ser testado.</summary>
        public static void Judge(HealthItem it, long health, bool predict, long? wear, long? errors)
        {
            if (health == 2 || predict) { it.Level = HealthLevel.Bad; it.Text = "Possível falha. Copie seus arquivos importantes para outro lugar hoje"; }
            else if (health == 1) { it.Level = HealthLevel.Warn; it.Text = "O Windows encontrou sinais de problema. Faça uma cópia dos seus arquivos"; }
            else if (wear >= 90 && wear <= 100) { it.Level = HealthLevel.Warn; it.Text = "Perto do fim da vida útil. Faça uma cópia dos seus arquivos"; }
            else if (errors > 0) { it.Level = HealthLevel.Warn; it.Text = $"Já teve {errors} erros de leitura. Faça uma cópia dos seus arquivos"; }
            else if (health == 0) { it.Level = HealthLevel.Good; it.Text = "Saudável"; }
            else { it.Level = HealthLevel.Unknown; it.Text = "Este disco não informa a saúde ao Windows"; }
        }

        // ───────────── Temperatura ─────────────
        /// <summary>Temperatura mais alta que o Windows enxerga e se ele está reduzindo o desempenho por calor.</summary>
        public static (int? celsius, bool throttling) Temperature()
        {
            int? max = null; bool slow = false;
            foreach (var o in Query("SELECT Temperature, PercentPassiveLimit, ThrottleReasons FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation"))
            {
                int c = (int)((Num(o, "Temperature") ?? 0) - 273);
                if (c < 10 || c > 125) continue; // sensor sem leitura de verdade
                if (max == null || c > max) max = c;
                long lim = Num(o, "PercentPassiveLimit") ?? 100;
                if ((Num(o, "ThrottleReasons") & 1) == 1 || (lim > 0 && lim < 100)) slow = true;
            }
            return (max, slow);
        }

        public const int Hot = 95;

        public static HealthItem TemperatureItem((int? celsius, bool throttling) t)
        {
            var it = new HealthItem { Id = "temp", Title = "Temperatura" + (t.celsius != null ? $": {t.celsius} °C" : "") };
            if (t.celsius == null) { it.Level = HealthLevel.Unknown; it.Text = "Este PC não informa a temperatura ao Windows"; }
            else if (t.throttling) { it.Level = HealthLevel.Bad; it.Text = "O calor está reduzindo o desempenho. Limpe as saídas de ar e use o PC em mesa firme"; }
            else if (t.celsius >= Hot) { it.Level = HealthLevel.Warn; it.Text = "Muito quente. O Windows pode reduzir o desempenho a qualquer momento"; }
            else { it.Level = HealthLevel.Good; it.Text = "Normal, sem redução de desempenho por calor"; }
            return it;
        }

        public static bool HeatAlert { get => Reg.AppGet("HeatAlert") != "0"; set => Reg.AppSet("HeatAlert", value ? "1" : "0"); }
        /// <summary>Calor reduzindo o desempenho (ou perto disso). O texto vai para o aviso perto do relógio.</summary>
        public static event Action<string> HeatWarning;
        static int _hotCount; static DateTime _lastHeat = DateTime.MinValue;

        /// <summary>Chamado a cada 30 s. Avisa só depois de duas leituras seguidas, e no máximo a cada 30 minutos.</summary>
        public static void PollHeat() { if (HeatAlert) CheckHeat(Temperature(), DateTime.Now); }

        public static void CheckHeat((int? celsius, bool throttling) t, DateTime now)
        {
            var it = TemperatureItem(t);
            if (it.Level != HealthLevel.Bad && it.Level != HealthLevel.Warn) { _hotCount = 0; return; }
            if (++_hotCount < 2 || (now - _lastHeat).TotalMinutes < 30) return;
            _lastHeat = now;
            Log.Info("Alerta de calor: " + it.Title);
            HeatWarning?.Invoke($"{t.celsius} °C. {it.Text}.");
        }

        // ───────────── Driver de vídeo ─────────────
        public static List<HealthItem> Gpus()
        {
            var r = new List<HealthItem>();
            foreach (var o in Query("SELECT Name, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController"))
            {
                string pnp = (o["PNPDeviceID"]?.ToString() ?? "").ToUpperInvariant();
                if (!pnp.StartsWith("PCI\\")) continue; // telas virtuais não têm site de driver
                DateTime? date = null;
                try { date = ManagementDateTimeConverter.ToDateTime(o["DriverDate"].ToString()).ToUniversalTime().Date; } catch { }
                r.Add(GpuItem((o["Name"]?.ToString() ?? "Placa de vídeo").Trim(), pnp, o["DriverVersion"]?.ToString() ?? "", date, DateTime.Today));
            }
            return r;
        }

        public static HealthItem GpuItem(string name, string pnp, string version, DateTime? date, DateTime today)
        {
            var it = new HealthItem { Id = "gpu" + version, Title = name };
            if (pnp.Contains("VEN_10DE")) { it.UrlName = "NVIDIA"; it.Url = "https://www.nvidia.com/pt-br/drivers/"; }
            else if (pnp.Contains("VEN_1002") || pnp.Contains("VEN_1022")) { it.UrlName = "AMD"; it.Url = "https://www.amd.com/pt/support/download/drivers.html"; }
            else if (pnp.Contains("VEN_8086")) { it.UrlName = "Intel"; it.Url = "https://www.intel.com/content/www/us/en/support/articles/000090440.html"; }

            if (name.IndexOf("Microsoft Basic", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Vídeo Básico", StringComparison.OrdinalIgnoreCase) >= 0)
            { it.Level = HealthLevel.Bad; it.Text = "Sem o driver da placa de vídeo: os jogos ficam muito lentos. Instale pelo site oficial"; return it; }
            if (date == null) { it.Level = HealthLevel.Unknown; it.Text = "O driver não informa a data. Versão " + version; return it; }

            int months = (today.Year - date.Value.Year) * 12 + today.Month - date.Value.Month;
            string when = $"Driver de {date:MM/yyyy}";
            if (months < 12) { it.Level = HealthLevel.Good; it.Text = when + ", recente"; }
            else if (Reg.AppGet("GpuChecked") == version) { it.Level = HealthLevel.Good; it.Text = when + ". Você já conferiu que não há versão mais nova"; }
            else { it.Level = HealthLevel.Warn; it.Text = when + (months >= 24 ? $", com mais de {months / 12} anos" : ", com mais de 1 ano") + ". Veja se há um mais novo no site oficial"; }
            return it;
        }

        /// <summary>O fabricante pode ter parado de lançar drivers para a placa: o aviso some até o driver mudar.</summary>
        public static void MarkGpuChecked(HealthItem gpu) => Reg.AppSet("GpuChecked", gpu.Id.Substring(3));

        // ───────────── Resumo ─────────────
        public static List<HealthItem> Last { get; private set; }
        public static event Action Changed;
        public static void Check()
        {
            var l = new List<HealthItem>();
            try { l.AddRange(Disks()); } catch (Exception ex) { Log.Error("Health.Disks", ex); }
            try { l.Add(TemperatureItem(Temperature())); } catch (Exception ex) { Log.Error("Health.Temperature", ex); }
            try { l.AddRange(Gpus()); } catch (Exception ex) { Log.Error("Health.Gpus", ex); }
            Last = l;
            Changed?.Invoke();
        }
    }
}
