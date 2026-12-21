using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DEOptimizer.Core
{
    public enum VerifyStatus { Ok, Pending, Failed, Off }

    public class VerifyItem
    {
        public Tweak T;
        public bool? Expected;   // null = o nível não mexe neste item
        public bool Actual;
        public VerifyStatus Status;
        public string How;
    }

    /// <summary>
    /// Conferência das otimizações: relê o estado real do Windows (registro, serviços, powercfg, bcdedit,
    /// tarefas agendadas) e compara com o nível escolhido. Também lembra o que só vale depois de reiniciar.
    /// </summary>
    public static class Verify
    {
        // ── Itens aplicados que só fazem efeito depois de reiniciar ──
        static string BootId()
        {
            var boot = DateTime.Now - TimeSpan.FromMilliseconds(Native.GetTickCount64());
            return boot.ToString("yyyyMMddHHmm").Substring(0, 11); // precisão de ~10 min, evita variação de segundos
        }

        static HashSet<string> Pending()
        {
            if (Reg.AppGet("PendingBoot") != BootId()) return new HashSet<string>();
            return new HashSet<string>((Reg.AppGet("PendingReboot") ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
        }

        public static void MarkPendingReboot(string id)
        {
            var set = Pending();
            set.Add(id);
            Reg.AppSet("PendingBoot", BootId());
            Reg.AppSet("PendingReboot", string.Join("|", set));
        }

        public static bool IsPendingReboot(string id) => Pending().Contains(id);
        public static int PendingCount => Pending().Count;

        // ── Como o usuário pode conferir sozinho, fora do app ──
        static readonly Dictionary<string, string> HowTo = new Dictionary<string, string>
        {
            ["powerplan"] = "Prompt: powercfg /getactivescheme  → deve mostrar Desempenho Máximo/Alto Desempenho",
            ["coreparking"] = "Gerenciador de Tarefas › Desempenho › CPU: nenhum núcleo 'estacionado' no Monitor de Recursos (resmon)",
            ["hibernate"] = "Prompt: powercfg /a  → 'Hibernação não foi habilitada'",
            ["gamemode"] = "Configurações › Jogos › Modo de Jogo = Ativado",
            ["gamedvr"] = "Configurações › Jogos › Capturas › gravação em segundo plano = Desativado",
            ["visualfx"] = "Win+R › sysdm.cpl › Avançado › Desempenho › Configurações",
            ["transparency"] = "Configurações › Personalização › Cores › Efeitos de transparência = Desativado",
            ["mouseaccel"] = "Win+R › main.cpl › Opções de ponteiro › 'Aumentar precisão' desmarcado",
            ["stickykeys"] = "Aperte Shift 5 vezes: a janela de Teclas de Aderência não deve abrir",
            ["sysmain"] = "Win+R › services.msc › SysMain = Desativado",
            ["wsearch"] = "Win+R › services.msc › Windows Search = Desativado",
            ["printspooler"] = "Win+R › services.msc › Spooler de Impressão = Desativado",
            ["fax"] = "Win+R › services.msc › Fax = Desativado",
            ["xbox"] = "Win+R › services.msc › serviços 'Xbox Live' = Desativado",
            ["maps"] = "Win+R › services.msc › Gerenciador de Mapas Baixados = Desativado",
            ["sensors"] = "Win+R › services.msc › Serviço de Sensor = Desativado",
            ["insider"] = "Win+R › services.msc › Serviço do Windows Insider = Desativado",
            ["retaildemo"] = "Win+R › services.msc › Serviço de Demonstração = Desativado",
            ["telemetry"] = "Win+R › services.msc › 'Experiências do Usuário Conectado e Telemetria' = Desativado",
            ["telemetrytasks"] = "Win+R › taskschd.msc › Microsoft › Windows › Application Experience: tarefas desabilitadas",
            ["vbs"] = "Win+R › msinfo32 › 'Segurança baseada em virtualização' = Não habilitada (após reiniciar)",
            ["dynamictick"] = "Prompt (admin): bcdedit /enum {current}  → disabledynamictick Yes",
            ["browsersbg"] = "No navegador: edge://policy ou chrome://policy  → BackgroundModeEnabled = false",
            ["searchbox"] = "Olhe a barra de tarefas: a caixa de pesquisa some (após reiniciar o Explorer)",
            ["taskview"] = "Olhe a barra de tarefas: o botão Visão de Tarefas some",
            ["widgets"] = "Olhe a barra de tarefas: o botão de Widgets some",
            ["onedrive"] = "O ícone do OneDrive não aparece mais na bandeja (após reiniciar)",
            ["coreparking"] = "Prompt: powercfg /qh scheme_current sub_processor CPMINCORES  → índice CA 0x00000064 (100%)",
            ["poweradv"] = "Prompt: powercfg /qh scheme_current sub_processor PROCTHROTTLEMIN  → índice CA 0x00000064",
            ["spectre"] = "Win+R › regedit › HKLM\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management › FeatureSettingsOverride = 3",
            ["hypervisor"] = "Prompt (admin): bcdedit /enum {current}  → hypervisorlaunchtype Off",
            ["nagle"] = "Win+R › regedit › Tcpip\\Parameters\\Interfaces\\{sua placa} › TcpAckFrequency = 1 e TCPNoDelay = 1",
            ["ntfs83"] = "Prompt (admin): fsutil behavior query disable8dot3  → 1",
            ["appcompat"] = "Win+R › services.msc › Serviço Assistente de Compatibilidade de Programas não roda mais após reiniciar",
            ["rareservices"] = "Win+R › services.msc › Registro Remoto, Serviço de Diagnóstico… = Desativado",
            ["thumbnails"] = "Abra uma pasta com fotos: aparecem ícones em vez de miniaturas",
            ["notifications"] = "Configurações › Sistema › Notificações = Desativado",
            ["wupause"] = "Configurações › Windows Update  → 'Atualizações pausadas até…'",
            ["recall"] = "Configurações › Privacidade › Recall e instantâneos: indisponível",
        };

        public static string HowToCheck(Tweak t) =>
            HowTo.TryGetValue(t.Id, out var h) ? h : "Conferido pelo app direto no registro do Windows";

        /// <summary>Relê tudo do Windows e compara com o nível. target null = só lista o que está ativo.</summary>
        public static List<VerifyItem> Run(Preset? target)
        {
            var pending = Pending();
            var list = new List<VerifyItem>();
            foreach (var t in Catalog.Available)
            {
                var it = new VerifyItem { T = t, Actual = t.SafeCheck(), How = HowToCheck(t) };
                it.Expected = target.HasValue ? t.Target(target.Value) : (bool?)null;
                if (it.Expected.HasValue && it.Actual != it.Expected.Value) it.Status = VerifyStatus.Failed;
                else if (it.Actual && pending.Contains(t.Id)) it.Status = VerifyStatus.Pending;
                else it.Status = it.Actual ? VerifyStatus.Ok : VerifyStatus.Off;
                list.Add(it);
            }
            return list;
        }

        public static string StatusText(VerifyItem i)
        {
            switch (i.Status)
            {
                case VerifyStatus.Ok: return "✓ Confirmada";
                case VerifyStatus.Pending: return "⟳ Ativa — reinicie o PC";
                case VerifyStatus.Failed: return i.Expected == true ? "✗ Não aplicou" : "✗ Ainda ativa";
                default: return "— Padrão do Windows";
            }
        }

        public static string SaveReport(List<VerifyItem> items, Preset? target, string extra)
        {
            var sb = new StringBuilder();
            sb.AppendLine("DE Optimizer — relatório de verificação");
            sb.AppendLine("Data: " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
            sb.AppendLine("Sistema: " + WinVer.Name);
            if (target.HasValue) sb.AppendLine("Nível conferido: " + Presets.Name(target.Value));
            sb.AppendLine($"Confirmadas: {items.Count(i => i.Status == VerifyStatus.Ok)}   Aguardando reinício: {items.Count(i => i.Status == VerifyStatus.Pending)}   " +
                          $"Com problema: {items.Count(i => i.Status == VerifyStatus.Failed)}   No padrão: {items.Count(i => i.Status == VerifyStatus.Off)}");
            if (!string.IsNullOrEmpty(extra)) sb.AppendLine(extra);
            sb.AppendLine(new string('─', 70));
            foreach (var g in items.OrderBy(i => i.Status == VerifyStatus.Failed ? 0 : i.Status == VerifyStatus.Pending ? 1 : 2).GroupBy(i => i.T.Cat))
            {
                sb.AppendLine();
                sb.AppendLine("[" + g.Key + "]");
                foreach (var i in g)
                {
                    sb.AppendLine($"  {StatusText(i),-26} {i.T.Title}");
                    sb.AppendLine($"  {"",-26} como conferir: {i.How}");
                }
            }
            sb.AppendLine();
            sb.AppendLine("Log técnico: " + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DEOptimizer", "log.txt"));
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "DE Optimizer - verificação " + DateTime.Now.ToString("yyyy-MM-dd HHmm") + ".txt");
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            return path;
        }
    }
}
