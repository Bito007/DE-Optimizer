using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DEOptimizer.Core
{
    public enum Category { Desempenho, Servicos, Interface, Privacidade }
    public enum RestartKind { None = 0, Explorer = 1, Reboot = 2 }
    public enum Preset { MuitoBaixo, Baixo, Medio, Alto, MuitoAlto }

    /// <summary>Uma otimização com detecção do estado atual, aplicação e reversão ao padrão do Windows.</summary>
    public class Tweak
    {
        public string Id, Title, Desc, Warning;
        public Category Cat;
        public RestartKind Restart;
        /// <summary>Incluída no preset Baixo (máximo desempenho).</summary>
        public bool Low;
        /// <summary>Incluída no preset Médio (equilibrado).</summary>
        public bool Medium;
        /// <summary>O padrão do Windows já é "ligado": o preset Alto não mexe nela.</summary>
        public bool KeepOnHigh;
        /// <summary>Só entra no preset "Muito baixo" (máximo desempenho), mesmo sem aviso.</summary>
        public bool OnlyVeryLow;
        public Func<bool> Check;
        public Action Apply, Revert;
        public Func<bool> Available = () => true;

        public bool SafeCheck()
        {
            try { return Check(); } catch (Exception ex) { Log.Error("Check " + Id, ex); return false; }
        }

        /// <summary>
        /// Intensidade da otimização: 1 = muito leve/segura, 4 = agressiva/arriscada.
        /// Decide a partir de qual nível ela entra.
        /// </summary>
        public int Intensity
        {
            get
            {
                if (Warning != null || OnlyVeryLow) return 4;                 // perigosa → só no "Muito baixo"
                if (!Medium) return 3;                         // agressiva → a partir do "Baixo"
                if (Cat == Category.Privacidade || Id == "ads") return 1; // muito segura → a partir do "Alto"
                return 2;                                      // segura → a partir do "Médio"
            }
        }

        /// <summary>
        /// Estado desejado num nível; null = não mexer.
        /// Muito baixo = máximo desempenho (tudo); Muito alto = padrão do Windows (nada).
        /// </summary>
        public bool? Target(Preset p)
        {
            int thr = p == Preset.MuitoBaixo ? 4 : p == Preset.Baixo ? 3 : p == Preset.Medio ? 2 : p == Preset.Alto ? 1 : 0;
            if (Intensity <= thr) return true;
            return KeepOnHigh ? (bool?)null : false;
        }

        public bool Set(bool on)
        {
            try
            {
                if (on) Apply(); else Revert();
                Log.Info((on ? "Aplicado: " : "Revertido: ") + Id);
                return true;
            }
            catch (Exception ex) { Log.Error((on ? "Apply " : "Revert ") + Id, ex); return false; }
        }
    }

    public static class WinVer
    {
        public static int Build
        {
            get
            {
                var s = Reg.GetStr(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber");
                return int.TryParse(s, out var b) ? b : Environment.OSVersion.Version.Build;
            }
        }
        public static bool IsWin11 => Build >= 22000;
        public static bool IsSupported => Build >= 10240;

        public static string Name
        {
            get
            {
                string n = Reg.GetStr(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName") ?? "Windows";
                if (IsWin11) n = n.Replace("Windows 10", "Windows 11");
                string dv = Reg.GetStr(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion")
                            ?? Reg.GetStr(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ReleaseId");
                return n + (dv != null ? " " + dv : "") + " (build " + Build + ")";
            }
        }
    }

    /// <summary>Planos de energia e núcleos (powercfg).</summary>
    public static class Power
    {
        public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public const string High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        const string SubProc = "54533251-82be-4824-96c1-47b60b740d00";
        const string CpMinCores = "0cc5b647-c1df-4637-891a-dec35c318583";
        static readonly Regex GuidRx = new Regex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");

        public static string Active()
        {
            var m = GuidRx.Match(Shell.Run("powercfg.exe", "/getactivescheme"));
            return m.Success ? m.Value.ToLowerInvariant() : "";
        }

        static bool SchemeExists(string guid) =>
            !string.IsNullOrEmpty(guid) && Shell.Run("powercfg.exe", "/list").ToLowerInvariant().Contains(guid.ToLowerInvariant());

        // ── Modo de energia "Melhor desempenho" (overlay). Em PCs com Modern Standby o Windows só
        //    aceita o plano Equilibrado, então é a única forma de pedir desempenho máximo. ──
        public static readonly Guid OverlayBestPerf = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");
        [System.Runtime.InteropServices.DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid g);
        [System.Runtime.InteropServices.DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid g);

        public static Guid? ActiveOverlay()
        {
            try { return PowerGetEffectiveOverlayScheme(out var g) == 0 ? g : (Guid?)null; } catch { return null; }
        }
        static bool SetOverlay(Guid g) { try { return PowerSetActiveOverlayScheme(g) == 0; } catch { return false; } }

        public static bool IsPerformanceActive()
        {
            string a = Active();
            if (a == "") return false;
            string mine = (Reg.AppGet("UltimateGuid") ?? "").ToLowerInvariant();
            if (a == mine || a == High || a == Ultimate) return true;
            // Plano Equilibrado + modo "Melhor desempenho" conta como aplicado quando é o máximo que o PC aceita
            return Reg.AppGet("BalancedOnly") == "1" && ActiveOverlay() == OverlayBestPerf;
        }

        public static void ApplyPerformance()
        {
            string cur = Active();
            if (cur != "" && !IsPerformanceActive()) Reg.AppSet("PrevScheme", cur);

            string mine = Reg.AppGet("UltimateGuid");
            if (!SchemeExists(mine))
            {
                mine = null;
                foreach (var src in new[] { Ultimate, High })
                {
                    var m = GuidRx.Match(Shell.Run("powercfg.exe", "-duplicatescheme " + src));
                    if (m.Success && SchemeExists(m.Value)) { mine = m.Value.ToLowerInvariant(); break; }
                }
                if (mine != null) Reg.AppSet("UltimateGuid", mine);
            }
            Shell.Run("powercfg.exe", "/setactive " + (mine ?? High));
            string now = Active();
            if (now == "" || (now != (mine ?? "") && now != High && now != Ultimate))
            {
                // O Windows recusou (Modern Standby): usa o modo "Melhor desempenho" sobre o Equilibrado
                Reg.AppSet("BalancedOnly", "1");
                var prev = ActiveOverlay();
                if (prev.HasValue && prev.Value != OverlayBestPerf) Reg.AppSet("PrevOverlay", prev.Value.ToString());
                SetOverlay(OverlayBestPerf);
                Log.Info("Plano Alto Desempenho indisponível (Modern Standby) — modo Melhor desempenho ativado.");
            }
            else Reg.AppSet("BalancedOnly", "0");
        }

        public static void RevertPerformance()
        {
            string prev = Reg.AppGet("PrevScheme");
            if (string.IsNullOrEmpty(prev) || !SchemeExists(prev) || prev == High || prev == Ultimate) prev = Balanced;
            Shell.Run("powercfg.exe", "/setactive " + prev);
            if (ActiveOverlay() == OverlayBestPerf)
                SetOverlay(Guid.TryParse(Reg.AppGet("PrevOverlay") ?? "", out var po) ? po : Guid.Empty);
        }

        // ── Leitura/escrita de qualquer configuração do plano atual (inclusive as ocultas) ──
        public const string SubProcessor = SubProc, SubUsb = "2a737441-1930-4402-8d77-b2bebba308a3",
            SubPci = "501a4d13-42af-4429-9fd1-a8218c268e20", SubDisk = "0012ee47-9041-4b5d-9b77-535fba8b1442";
        public const string ProcMin = "893dee8e-2bef-41e0-89c6-b55d0929964c", UsbSuspend = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226",
            PcieAspm = "ee12f906-d277-404b-b6da-e5fa1a576df5", DiskOff = "6738e2c4-e8a5-4a42-b16a-e040e769756e";

        /// <summary>Valores (AC, DC) atuais de uma configuração; -1 se não existir. Usa /qh, que também mostra as ocultas.</summary>
        public static (int ac, int dc) Read(string sub, string setting)
        {
            string o = Shell.Run("powercfg.exe", "/qh scheme_current " + sub + " " + setting);
            if (o.IndexOf(setting, StringComparison.OrdinalIgnoreCase) < 0)
                o = Shell.Run("powercfg.exe", "/q scheme_current " + sub + " " + setting);
            int idx = o.IndexOf(setting, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return (-1, -1);
            // Só o bloco desta configuração: do GUID dela até o próximo GUID que aparecer.
            string block = o.Substring(idx + setting.Length);
            var next = GuidRx.Match(block);
            if (next.Success) block = block.Substring(0, next.Index);
            var hex = Regex.Matches(block, @"0x([0-9a-fA-F]+)").Cast<Match>().Select(x => x.Groups[1].Value).ToList();
            if (hex.Count < 2) return (-1, -1);
            try { return (Convert.ToInt32(hex[hex.Count - 2], 16), Convert.ToInt32(hex[hex.Count - 1], 16)); } catch { return (-1, -1); }
        }

        public static void Write(string sub, string setting, int ac, int dc)
        {
            if (ac >= 0) Shell.Run("powercfg.exe", "-setacvalueindex scheme_current " + sub + " " + setting + " " + ac);
            if (dc >= 0) Shell.Run("powercfg.exe", "-setdcvalueindex scheme_current " + sub + " " + setting + " " + dc);
        }

        public static void Commit() => Shell.Run("powercfg.exe", "/setactive scheme_current");

        /// <summary>Valor AC atual de "mínimo de núcleos não estacionados" (%), ou -1.</summary>
        // CPMINCORES é uma configuração OCULTA: "powercfg /query" não mostra — antes a leitura sempre falhava (-1)
        // e o app achava que a otimização nunca estava aplicada. Agora lê com /qh.
        public static int MinCoresAC() => Read(SubProc, CpMinCores).ac;

        public static void SetMinCores(int pct)
        {
            Shell.Run("powercfg.exe", "-setacvalueindex scheme_current " + SubProc + " " + CpMinCores + " " + pct);
            Shell.Run("powercfg.exe", "-setdcvalueindex scheme_current " + SubProc + " " + CpMinCores + " " + pct);
            Shell.Run("powercfg.exe", "/setactive scheme_current");
        }
    }

    public static class Bcd
    {
        public static bool HasYes(string option)
        {
            string o = Shell.Run("bcdedit.exe", "/enum {current}");
            foreach (var line in o.Split('\n'))
            {
                var l = line.Trim().ToLowerInvariant();
                if (l.StartsWith(option.ToLowerInvariant() + " ") || l.StartsWith(option.ToLowerInvariant() + "\t"))
                    return l.Contains("yes") || l.Contains("sim");
            }
            return false;
        }
        /// <summary>Valor de uma opção do boot atual (minúsculo), ou null.</summary>
        public static string Value(string option)
        {
            foreach (var line in Shell.Run("bcdedit.exe", "/enum {current}").Split('\n'))
            {
                var l = line.Trim();
                if (l.StartsWith(option + " ", StringComparison.OrdinalIgnoreCase) || l.StartsWith(option + "\t", StringComparison.OrdinalIgnoreCase))
                    return l.Substring(option.Length).Trim().ToLowerInvariant();
            }
            return null;
        }
        public static bool Has(string option) =>
            Shell.Run("bcdedit.exe", "/enum {current}").ToLowerInvariant().Contains(option.ToLowerInvariant());
    }

    public static class Tasks
    {
        public static bool Exists(string task) => Shell.Run("schtasks.exe", "/query /tn \"" + task + "\" /xml").Contains("<Task");
        public static bool IsDisabled(string task) =>
            Shell.Run("schtasks.exe", "/query /tn \"" + task + "\" /xml").Replace(" ", "").Contains("<Enabled>false</Enabled>");
        public static void SetEnabled(string task, bool enabled) =>
            Shell.Run("schtasks.exe", "/change /tn \"" + task + "\" " + (enabled ? "/enable" : "/disable"));
    }
}
