using System;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using DEOptimizer.Core;

[assembly: System.Reflection.AssemblyTitle("DE Optimizer")]
[assembly: System.Reflection.AssemblyProduct("DE Optimizer")]
[assembly: System.Reflection.AssemblyDescription("Otimizador de Windows para PCs fracos rodarem jogos")]
[assembly: System.Reflection.AssemblyCompany("Dias Experience")]
[assembly: System.Reflection.AssemblyCopyright("Copyright © 2026 Dias Experience")]
[assembly: System.Reflection.AssemblyVersion("2.4.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.4.0.0")]

namespace DEOptimizer
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            using (var mtx = new Mutex(true, "DEOptimizer_SingleInstance", out bool first))
            {
                if (!first) { MessageBox.Show("O DE Optimizer já está aberto (veja a bandeja do relógio).", "DE Optimizer"); return; }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.AddMessageFilter(new UI.WheelFilter());
                Application.ThreadException += (s, e) => { Log.Error("UI", e.Exception); MessageBox.Show("Erro inesperado: " + e.Exception.Message, "DE Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Error); };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Error("Fatal", e.ExceptionObject as Exception ?? new Exception("?"));

                bool test = Environment.GetEnvironmentVariable("DEOPT_TEST") == "1";
                if (!test && Environment.OSVersion.Platform == PlatformID.Win32NT)
                {
                    if (!WinVer.IsSupported)
                    {
                        MessageBox.Show("O DE Optimizer funciona apenas no Windows 10 ou superior.", "DE Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Stop);
                        return;
                    }
                    if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
                    {
                        MessageBox.Show("Execute o DE Optimizer como administrador.", "DE Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }
                Log.Info("Iniciado em " + WinVer.Name);
                Application.Run(new UI.MainForm(args.Contains("--tray")));
            }
        }
    }
}
