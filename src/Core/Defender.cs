using System;
using System.IO;
using System.Linq;

namespace DEOptimizer.Core
{
    /// <summary>
    /// Lida com o Microsoft Defender: verifica se a pasta do app já está na lista de exclusões
    /// e, com permissão de administrador, adiciona a exclusão para o antivírus parar de bloquear.
    /// </summary>
    public static class Defender
    {
        /// <summary>Pasta onde o .exe está rodando (sem a barra final).</summary>
        public static string AppFolder
        {
            get
            {
                try { return Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location).TrimEnd('\\'); }
                catch { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); }
            }
        }

        public static string ExePath
        {
            get { try { return System.Reflection.Assembly.GetExecutingAssembly().Location; } catch { return ""; } }
        }

        /// <summary>O Defender está presente e ligado neste PC?</summary>
        public static bool IsActive()
        {
            try
            {
                string o = Shell.PowerShell("try { (Get-MpComputerStatus).RealTimeProtectionEnabled } catch { 'erro' }", 30000).Trim();
                return o.Equals("True", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>A pasta do app já está excluída da verificação?</summary>
        public static bool IsExcluded()
        {
            try
            {
                string o = Shell.PowerShell("try { (Get-MpPreference).ExclusionPath } catch { '' }", 30000);
                string folder = AppFolder.TrimEnd('\\');
                return o.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Any(line => line.Trim().TrimEnd('\\').Equals(folder, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) { Log.Error("Defender.IsExcluded", ex); return false; }
        }

        /// <summary>Verifica se a Proteção contra Adulteração (Tamper Protection) está ligada — ela bloqueia a exclusão automática.</summary>
        public static bool TamperProtectionOn()
        {
            try
            {
                string o = Shell.PowerShell("try { (Get-MpComputerStatus).IsTamperProtected } catch { 'erro' }", 30000).Trim();
                return o.Equals("True", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // v2.3: o app NÃO adiciona mais a si mesmo nas exclusões do Defender. Um programa sem assinatura que
        // roda PowerShell para se excluir do antivírus é exatamente o que vírus fazem — o Defender encerrava o
        // processo. Agora o usuário adiciona a exclusão pela própria Segurança do Windows (o app só guia).

        /// <summary>Abre a tela de Segurança do Windows (proteção contra vírus).</summary>
        public static void OpenSecurity()
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("windowsdefender://threatsettings") { UseShellExecute = true }); }
            catch { try { System.Diagnostics.Process.Start("windowsdefender:"); } catch { } }
        }
    }
}
