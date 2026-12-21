using System;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace DEOptimizer.Core
{
    /// <summary>
    /// Inicia o DE Optimizer com o Windows, escondido na bandeja (--tray).
    /// Usa o Agendador de Tarefas (e não a chave Run do registro) porque o app exige
    /// administrador: a chave Run mostraria o aviso do UAC a cada logon; a tarefa com
    /// "privilégios mais altos" abre direto, sem perguntar.
    /// </summary>
    public static class AutoStart
    {
        public const string TaskName = "DEOptimizer";
        /// <summary>Espera após o logon para não pesar na inicialização de PCs fracos.</summary>
        const string Delay = "PT20S";

        /// <summary>Disparado quando o estado muda (para sincronizar os toggles das telas e da bandeja).</summary>
        public static event Action<bool> Changed;

        static string Exe => Application.ExecutablePath;

        public static bool IsEnabled()
        {
            string xml = Shell.Run("schtasks.exe", $"/query /tn \"{TaskName}\" /xml");
            bool on = xml.Contains("<Task") && !xml.Replace(" ", "").Contains("<Enabled>false</Enabled>");
            Reg.AppSet("AutoStart", on ? "1" : "0");
            return on;
        }

        public static bool Enable()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "DEOptimizer-task.xml");
            try
            {
                File.WriteAllText(tmp, BuildXml(), Encoding.Unicode); // schtasks exige UTF-16
                string outp = Shell.Run("schtasks.exe", $"/create /tn \"{TaskName}\" /xml \"{tmp}\" /f");
                Log.Info("AutoStart.Enable: " + outp.Trim());
            }
            catch (Exception ex) { Log.Error("AutoStart.Enable", ex); }
            finally { try { File.Delete(tmp); } catch { } }

            bool ok = IsEnabled();
            Reg.AppSet("AutoStart", ok ? "1" : "0");
            Changed?.Invoke(ok);
            return ok;
        }

        public static bool Disable()
        {
            Shell.Run("schtasks.exe", $"/delete /tn \"{TaskName}\" /f");
            bool on = IsEnabled();
            Reg.AppSet("AutoStart", on ? "1" : "0");
            Changed?.Invoke(on);
            return !on;
        }

        public static bool Set(bool on) => on ? Enable() : Disable();

        /// <summary>
        /// Chamado a cada abertura do app:
        /// - 1ª execução: liga a inicialização automática (o usuário pode desligar depois);
        /// - se a tarefa aponta para outro .exe (ex.: versão antiga) ou foi criada pela
        ///   versão anterior (sem as correções de bateria/tempo limite), recria apontando para este .exe.
        /// </summary>
        public static void EnsureAndRepair()
        {
            try
            {
                if (Reg.AppGet("AutoStartInit") != "1")
                {
                    Reg.AppSet("AutoStartInit", "1");
                    if (!IsEnabled()) { Enable(); return; }
                }

                string xml = Shell.Run("schtasks.exe", $"/query /tn \"{TaskName}\" /xml");
                if (!xml.Contains("<Task")) return;                       // usuário desligou: respeita
                if (xml.Replace(" ", "").Contains("<Enabled>false</Enabled>")) return;

                bool samePath = xml.IndexOf(SecurityElement.Escape(Exe), StringComparison.OrdinalIgnoreCase) >= 0
                             || xml.IndexOf(Exe, StringComparison.OrdinalIgnoreCase) >= 0;
                bool oldFormat = !xml.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>")
                              || !xml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>");
                if (!samePath || oldFormat)
                {
                    Log.Info("AutoStart: atualizando tarefa (caminho ou formato antigo).");
                    Enable();
                }
            }
            catch (Exception ex) { Log.Error("AutoStart.EnsureAndRepair", ex); }
        }

        static string BuildXml()
        {
            string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
            string exe = SecurityElement.Escape(Exe);
            string dir = SecurityElement.Escape(Path.GetDirectoryName(Exe));
            return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>DE Optimizer</Author>
    <Description>Abre o DE Optimizer na bandeja quando o Windows inicia.</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{user}</UserId>
      <Delay>{Delay}</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{user}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>5</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>""{exe}""</Command>
      <Arguments>--tray</Arguments>
      <WorkingDirectory>{dir}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";
        }
    }
}
