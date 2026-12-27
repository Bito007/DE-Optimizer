using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Reflection;

namespace DEOptimizer.Core
{
    public class DriverUpdate
    {
        public string Name, Maker, HardwareId, OldVersion;
        public DateTime? OldDate, NewDate;
        public double Mb;
        /// <summary>BIOS/firmware: aparece na lista, mas o app não instala.</summary>
        public bool Firmware;
        /// <summary>Tem contrato de licença para aceitar: fica para o Windows Update.</summary>
        public bool NeedsTerms;
        public bool CanInstall => !Firmware && !NeedsTerms;
        /// <summary>Objeto do Windows Update, usado para baixar e instalar.</summary>
        internal object Com;
    }

    /// <summary>
    /// Atualização de drivers pelo próprio Windows Update (drivers assinados e escolhidos para este PC).
    /// Procura sozinho, mas só baixa e instala o que o usuário confirmou.
    /// </summary>
    public static class Drivers
    {
        // Os objetos do Windows Update são chamados pelo nome, para o projeto não precisar de referência extra.
        static object Get(object o, string p, params object[] a) => o.GetType().InvokeMember(p, BindingFlags.GetProperty, null, o, a);
        static void Set(object o, string p, object v) => o.GetType().InvokeMember(p, BindingFlags.SetProperty, null, o, new[] { v });
        static object Call(object o, string m, params object[] a) => o.GetType().InvokeMember(m, BindingFlags.InvokeMethod, null, o, a);
        static string Str(object o, string p) { try { return Get(o, p)?.ToString().Trim() ?? ""; } catch { return ""; } }
        static object New(string progId) => Activator.CreateInstance(Type.GetTypeFromProgID(progId, true));
        static Exception Inner(Exception ex) => ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;

        class Installed { public string Name, Version; public DateTime? Date; }

        /// <summary>Resultado da última busca. Nulo enquanto não procurou.</summary>
        public static List<DriverUpdate> Last { get; private set; }
        public static event Action Changed;
        static readonly object _one = new object();

        public static List<DriverUpdate> Search()
        {
            lock (_one)
            {
                try
                {
                    var session = New("Microsoft.Update.Session");
                    try { Set(session, "ClientApplicationID", "DE Optimizer"); } catch { }
                    var result = Call(Call(session, "CreateUpdateSearcher"), "Search", "IsInstalled=0 and IsHidden=0 and Type='Driver'");
                    int code = Convert.ToInt32(Get(result, "ResultCode"));
                    if (code != 2 && code != 3) throw new InvalidOperationException("O Windows Update não terminou a busca (código " + code + ").");
                    var ups = Get(result, "Updates");
                    int n = Convert.ToInt32(Get(ups, "Count"));
                    var present = n > 0 ? ReadInstalled() : new Dictionary<string, Installed>();
                    var list = new List<DriverUpdate>();
                    for (int i = 0; i < n; i++)
                    {
                        var u = Get(ups, "Item", i);
                        string id = Str(u, "DriverHardwareID").ToLowerInvariant(), model = Str(u, "DriverModel"), title = Str(u, "Title");
                        DateTime? date = null; try { date = Convert.ToDateTime(Get(u, "DriverVerDate")).Date; } catch { }
                        double mb = 0; try { mb = Convert.ToDouble(Get(u, "MaxDownloadSize")) / 1048576.0; } catch { }
                        bool eula = true; try { eula = Convert.ToBoolean(Get(u, "EulaAccepted")); } catch { }
                        present.TryGetValue(id, out var old);
                        if (!Useful(old != null, old?.Date, date)) { Log.Info("Driver ignorado (aparelho ausente ou versão não é mais nova): " + title); continue; }
                        list.Add(new DriverUpdate
                        {
                            Name = model.Length > 0 ? model : title, Maker = Str(u, "DriverManufacturer"), HardwareId = id,
                            OldDate = old.Date, OldVersion = old.Version, NewDate = date, Mb = mb,
                            Firmware = IsFirmware(Str(u, "DriverClass"), id), NeedsTerms = !eula, Com = u
                        });
                    }
                    // O mesmo aparelho pode ter mais de uma oferta: fica a mais nova
                    list = list.GroupBy(d => d.HardwareId).Select(g => g.OrderByDescending(d => d.NewDate).First()).OrderBy(d => !d.CanInstall).ThenBy(d => d.Name).ToList();
                    Reg.AppSet("DriverCheck", DateTime.Now.ToString("yyyy-MM-dd"));
                    Last = list;
                }
                catch (Exception ex) { ex = Inner(ex); Log.Error("Drivers.Search", ex); throw new InvalidOperationException(Explain(ex), ex); }
            }
            Changed?.Invoke();
            return Last;
        }

        /// <summary>Só vale oferecer se o aparelho está ligado ao PC e o driver é mais novo que o atual.</summary>
        public static bool Useful(bool present, DateTime? old, DateTime? offered) => present && offered != null && (old == null || offered > old);
        public static bool IsFirmware(string cls, string id) => cls.Equals("Firmware", StringComparison.OrdinalIgnoreCase) || id.StartsWith("uefi\\", StringComparison.OrdinalIgnoreCase);

        /// <summary>Aparelhos presentes agora, pela identificação de hardware, com a versão do driver atual.</summary>
        static Dictionary<string, Installed> ReadInstalled()
        {
            var ver = new Dictionary<string, Installed>(StringComparer.OrdinalIgnoreCase);
            using (var s = new ManagementObjectSearcher("SELECT DeviceID, DriverDate, DriverVersion FROM Win32_PnPSignedDriver"))
                foreach (ManagementObject o in s.Get())
                {
                    string id = o["DeviceID"]?.ToString(); if (id == null) continue;
                    DateTime? d = null; try { d = ManagementDateTimeConverter.ToDateTime(o["DriverDate"].ToString()).ToUniversalTime().Date; } catch { }
                    ver[id] = new Installed { Date = d, Version = o["DriverVersion"]?.ToString() };
                }
            var r = new Dictionary<string, Installed>(StringComparer.OrdinalIgnoreCase);
            using (var s = new ManagementObjectSearcher("SELECT Name, PNPDeviceID, HardwareID, CompatibleID FROM Win32_PnPEntity"))
                foreach (ManagementObject o in s.Get())
                {
                    ver.TryGetValue(o["PNPDeviceID"]?.ToString() ?? "", out var v);
                    var it = new Installed { Name = o["Name"]?.ToString(), Version = v?.Version, Date = v?.Date };
                    foreach (var id in ((o["HardwareID"] as string[]) ?? new string[0]).Concat((o["CompatibleID"] as string[]) ?? new string[0]))
                        // Dois aparelhos iguais: vale o que tem o driver mais antigo
                        if (!r.TryGetValue(id, out var cur) || (it.Date ?? DateTime.MinValue) < (cur.Date ?? DateTime.MinValue)) r[id] = it;
                }
            return r;
        }

        public class InstallResult { public List<string> Ok = new List<string>(), Failed = new List<string>(); public bool Reboot; }

        /// <summary>Baixa e instala, um por um, só os drivers recebidos. Nunca reinicia o PC.</summary>
        public static InstallResult Install(List<DriverUpdate> chosen, Action<int, int, string> progress)
        {
            var r = new InstallResult();
            lock (_one)
                for (int i = 0; i < chosen.Count; i++)
                {
                    var d = chosen[i];
                    if (!d.CanInstall || d.Com == null) continue;
                    try
                    {
                        progress?.Invoke(i + 1, chosen.Count, "Baixando " + d.Name);
                        var session = New("Microsoft.Update.Session");
                        try { Set(session, "ClientApplicationID", "DE Optimizer"); } catch { }
                        var one = New("Microsoft.Update.UpdateColl");
                        Call(one, "Add", d.Com);
                        var down = Call(session, "CreateUpdateDownloader");
                        Set(down, "Updates", one);
                        int code = Convert.ToInt32(Get(Call(down, "Download"), "ResultCode"));
                        if (code != 2 && code != 3) throw new InvalidOperationException("Download não terminou (código " + code + ").");

                        progress?.Invoke(i + 1, chosen.Count, "Instalando " + d.Name);
                        var inst = Call(session, "CreateUpdateInstaller");
                        if (Convert.ToBoolean(Get(inst, "IsBusy"))) throw new InvalidOperationException("O Windows já está instalando outra atualização.");
                        Set(inst, "Updates", one);
                        var res = Call(inst, "Install");
                        code = Convert.ToInt32(Get(res, "ResultCode"));
                        if (Convert.ToBoolean(Get(res, "RebootRequired"))) r.Reboot = true;
                        if (code != 2) throw new InvalidOperationException("Instalação não terminou (código " + code + ", 0x" + Convert.ToInt32(Get(res, "HResult")).ToString("X8") + ").");
                        r.Ok.Add(d.Name);
                        Log.Info($"Driver instalado: {d.Name} ({d.OldVersion}, {d.OldDate:dd/MM/yyyy} => {d.NewDate:dd/MM/yyyy})");
                    }
                    catch (Exception ex) { ex = Inner(ex); Log.Error("Driver " + d.Name, ex); r.Failed.Add(d.Name + ": " + Explain(ex)); }
                }
            return r;
        }

        static string Explain(Exception ex)
        {
            switch ((uint)ex.HResult)
            {
                case 0x80070422: return "O serviço Windows Update está desligado neste PC.";
                case 0x80240044: case 0x80070005: return "O Windows negou o acesso. Abra o app como administrador.";
                case 0x8024402C: case 0x80072EE7: case 0x80072EE2: case 0x80072EFD: case 0x8024401C: return "Não deu para falar com o Windows Update. Confira a internet.";
                case 0x80240016: return "O Windows já está instalando outra atualização, ou espera reiniciar.";
                default: return ex is InvalidOperationException ? ex.Message : "O Windows Update respondeu com erro 0x" + ex.HResult.ToString("X8") + ".";
            }
        }

        // ───────────── Procura automática ─────────────
        public static bool Auto { get => Reg.AppGet("DriverAuto") != "0"; set => Reg.AppSet("DriverAuto", value ? "1" : "0"); }

        /// <summary>Uma busca por semana. Devolve quantos drivers novos existem; não baixa nem instala nada.</summary>
        public static int AutoCheck()
        {
            if (!Auto || !Due(Reg.AppGet("DriverCheck"), DateTime.Today)) return 0;
            try { return Search().Count(d => d.CanInstall); } catch { return 0; }
        }
        public static bool Due(string last, DateTime today) =>
            !DateTime.TryParseExact(last, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d) || (today - d).TotalDays >= 7 || d > today;
    }
}
