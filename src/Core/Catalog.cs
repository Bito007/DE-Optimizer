using System;
using System.Collections.Generic;
using System.Linq;

namespace DEOptimizer.Core
{
    /// <summary>
    /// Catálogo de otimizações. Cada item lê o estado real do Windows (registro, serviços,
    /// powercfg, bcdedit, tarefas agendadas) e sabe voltar ao padrão do sistema.
    /// </summary>
    public static class Catalog
    {
        const string ADV = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string GCS = @"HKCU\System\GameConfigStore";
        const string MM = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        const string MMG = MM + @"\Tasks\Games";
        const string CDM = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        const string POL = @"HKLM\SOFTWARE\Policies\Microsoft\Windows";

        static bool Is(string p, string n, int v) => Reg.GetInt(p, n) == v;
        const string UXS = @"HKLM\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
        static bool IsHome => (Reg.GetStr(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID") ?? "").StartsWith("Core", StringComparison.OrdinalIgnoreCase);
        static DateTime PausedUntil() =>
            DateTime.TryParse(Reg.GetStr(UXS, "PauseUpdatesExpiryTime") ?? "", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.MinValue;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct ANIMATIONINFO { public uint cbSize; public int iMinAnimate; }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SystemParametersInfo(uint a, uint p, ref ANIMATIONINFO v, uint w);
        static void SetMinAnimate(bool on)
        {
            try { var ai = new ANIMATIONINFO { cbSize = 8, iMinAnimate = on ? 1 : 0 }; SystemParametersInfo(0x0049 /*SPI_SETANIMATION*/, 8, ref ai, SPIF); } catch { }
        }
        static bool IsS(string p, string n, string v) => Reg.GetStr(p, n) == v;
        static void D(string p, string n, int v) => Reg.SetDword(p, n, v);
        static void Del(string p, string n) => Reg.Delete(p, n);

        static void ServicesOff(params string[] s) { foreach (var x in s) Svc.Disable(x); }
        static bool ServicesAreOff(params string[] s)
        {
            var ex = s.Where(Svc.Exists).ToArray();
            return ex.Length > 0 && ex.All(Svc.IsDisabled);
        }
        static bool AnyService(params string[] s) => s.Any(Svc.Exists);

        static readonly string[] TelemetryTasks =
        {
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
            @"\Microsoft\Windows\Application Experience\PcaPatchDbTask",
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
            @"\Microsoft\Windows\Autochk\Proxy",
            @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
            @"\Microsoft\Windows\Feedback\Siuf\DmClient",
            @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
        };

        static readonly string[] XboxServices = { "XblAuthManager", "XblGameSave", "XboxNetApiSvc", "XboxGipSvc" };

        // Serviços pouco usados (preset Muito baixo). O tipo de inicialização original é guardado e restaurado.
        static readonly string[] RareServices =
        {
            "RemoteRegistry", "TrkWks", "WpcMonSvc", "PhoneSvc", "lfsvc", "diagnosticshub.standardcollector.service",
            "WMPNetworkSvc", "SEMgrSvc", "wercplsupport", "PcaSvc", "DPS", "WdiServiceHost", "WdiSystemHost"
        };

        static void ServicesOffSaved(string key, string[] list)
        {
            var saved = new List<string>();
            foreach (var x in list.Where(Svc.Exists))
            {
                int st = Svc.StartType(x) ?? Svc.Manual;
                if (st != Svc.Disabled) saved.Add(x + "=" + st + (Reg.GetInt(@"HKLM\SYSTEM\CurrentControlSet\Services\" + x, "DelayedAutostart") == 1 ? "d" : ""));
                Svc.Disable(x);
            }
            if (saved.Count > 0) Reg.AppSet(key, string.Join("|", saved));
        }

        static void ServicesRestoreSaved(string key, string[] list, int fallback)
        {
            var map = (Reg.AppGet(key) ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Split('=')).Where(a => a.Length == 2).ToDictionary(a => a[0], a => a[1], StringComparer.OrdinalIgnoreCase);
            foreach (var x in list.Where(Svc.Exists))
            {
                if (map.TryGetValue(x, out var v))
                {
                    bool delayed = v.EndsWith("d");
                    int st = int.TryParse(v.TrimEnd('d'), out var n) ? n : fallback;
                    Svc.SetStart(x, st, delayed, start: st == Svc.Auto);
                }
                else if (Svc.IsDisabled(x)) Svc.SetStart(x, fallback);
            }
        }

        // SystemParametersInfo: aplica na hora o que o registro só aplicaria no próximo login
        const uint SPIF = 3; // UPDATEINIFILE | SENDCHANGE
        static void Spi(uint action, uint param) { try { Native.SystemParametersInfo(action, param, IntPtr.Zero, SPIF); } catch { } }
        static void SpiBool(uint action, bool on) { try { Native.SystemParametersInfo(action, 0, on ? (IntPtr)1 : IntPtr.Zero, SPIF); } catch { } }
        /// <summary>Liga/desliga o atalho de teclado de um recurso de acessibilidade (Sticky/Toggle/FilterKeys).</summary>
        static void AccessHotkey(uint get, uint set, int structUInts, bool hotkeyOn)
        {
            var a = new uint[structUInts]; a[0] = (uint)(structUInts * 4);
            var h = System.Runtime.InteropServices.GCHandle.Alloc(a, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                if (!Native.SystemParametersInfo(get, (uint)(structUInts * 4), h.AddrOfPinnedObject(), 0)) return;
                a[1] = hotkeyOn ? (a[1] | 4u) : (a[1] & ~4u); // *_HOTKEYACTIVE = 4
                Native.SystemParametersInfo(set, (uint)(structUInts * 4), h.AddrOfPinnedObject(), SPIF);
            }
            catch { }
            finally { h.Free(); }
        }

        static IEnumerable<string> TcpInterfaces()
        {
            const string root = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
            foreach (var k in Reg.SubKeys(root))
            {
                string p = root + "\\" + k;
                string ip = Reg.GetStr(p, "DhcpIPAddress");
                var fixedIp = Reg.Get(p, "IPAddress") as string[];
                bool has = (!string.IsNullOrEmpty(ip) && ip != "0.0.0.0") || (fixedIp != null && fixedIp.Any(x => !string.IsNullOrEmpty(x) && x != "0.0.0.0"));
                if (has) yield return p;
            }
        }

        public static List<Tweak> All { get; } = Build();

        static List<Tweak> Build()
        {
            var L = new List<Tweak>();

            // ───────────────────────────── DESEMPENHO ─────────────────────────────
            L.Add(new Tweak
            {
                Id = "powerplan", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Plano de energia Desempenho Máximo",
                Desc = "Ativa o plano 'Desempenho Máximo' (ou Alto Desempenho). Em notebooks que só aceitam o plano Equilibrado, liga o modo 'Melhor desempenho'.",
                Check = Power.IsPerformanceActive, Apply = Power.ApplyPerformance, Revert = Power.RevertPerformance
            });
            L.Add(new Tweak
            {
                Id = "coreparking", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Desestacionar núcleos da CPU",
                Desc = "Mantém todos os núcleos acordados (como o Quick CPU), reduzindo travadas quando o jogo pede mais processamento.",
                Check = () => Power.MinCoresAC() == 100,
                Apply = () =>
                {
                    int cur = Power.MinCoresAC();
                    if (cur >= 0 && cur != 100) Reg.AppSet("PrevMinCores", cur.ToString());
                    Power.SetMinCores(100);
                },
                Revert = () =>
                {
                    int prev = int.TryParse(Reg.AppGet("PrevMinCores"), out var p) ? p : 10;
                    Power.SetMinCores(prev == 100 ? 10 : prev);
                }
            });
            L.Add(new Tweak
            {
                Id = "powerthrottling", Cat = Category.Desempenho, Low = true, Medium = true, Restart = RestartKind.Reboot,
                Title = "Desativar limitação de energia (Power Throttling)",
                Desc = "Impede o Windows de reduzir a CPU de programas em segundo plano, como launchers e o próprio jogo minimizado.",
                Check = () => Is(@"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1),
                Apply = () => D(@"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1),
                Revert = () => Del(@"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff")
            });
            L.Add(new Tweak
            {
                Id = "gamemode", Cat = Category.Desempenho, Low = true, Medium = true, KeepOnHigh = true,
                Title = "Modo de Jogo do Windows",
                Desc = "Dá prioridade ao jogo aberto e evita atualizações e notificações durante a partida.",
                Check = () => Reg.GetInt(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled") != 0,
                Apply = () => { D(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", 1); D(@"HKCU\Software\Microsoft\GameBar", "AllowAutoGameMode", 1); },
                Revert = () => { D(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", 0); D(@"HKCU\Software\Microsoft\GameBar", "AllowAutoGameMode", 0); }
            });
            L.Add(new Tweak
            {
                Id = "gamedvr", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Desativar Xbox Game Bar e gravação em segundo plano",
                Desc = "A gravação automática (Game DVR) consome GPU e disco o tempo todo enquanto você joga.",
                Check = () => Is(GCS, "GameDVR_Enabled", 0),
                Apply = () =>
                {
                    D(GCS, "GameDVR_Enabled", 0);
                    D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);
                    D(POL + @"\GameDVR", "AllowGameDVR", 0);
                    D(@"HKCU\Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0);
                },
                Revert = () =>
                {
                    D(GCS, "GameDVR_Enabled", 1);
                    Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
                    Del(POL + @"\GameDVR", "AllowGameDVR");
                    Del(@"HKCU\Software\Microsoft\GameBar", "UseNexusForGameBarEnabled");
                }
            });
            L.Add(new Tweak
            {
                Id = "fso", Cat = Category.Desempenho, Low = true, Restart = RestartKind.Reboot,
                Title = "Desativar otimizações de tela cheia",
                Desc = "Força a tela cheia exclusiva nos jogos. Em PCs fracos costuma reduzir o atraso de entrada e aumentar o FPS.",
                Check = () => Is(GCS, "GameDVR_FSEBehaviorMode", 2),
                Apply = () =>
                {
                    D(GCS, "GameDVR_FSEBehaviorMode", 2); D(GCS, "GameDVR_FSEBehavior", 2);
                    D(GCS, "GameDVR_HonorUserFSEBehaviorMode", 1); D(GCS, "GameDVR_DXGIHonorFSEWindowsCompatible", 1);
                },
                Revert = () =>
                {
                    D(GCS, "GameDVR_FSEBehaviorMode", 0); Del(GCS, "GameDVR_FSEBehavior");
                    D(GCS, "GameDVR_HonorUserFSEBehaviorMode", 0); Del(GCS, "GameDVR_DXGIHonorFSEWindowsCompatible");
                }
            });
            L.Add(new Tweak
            {
                Id = "mmcss", Cat = Category.Desempenho, Low = true, Medium = true, Restart = RestartKind.Reboot,
                Title = "Prioridade máxima para jogos (CPU e GPU)",
                Desc = "Ajusta o agendador multimídia do Windows para dar mais tempo de CPU e GPU aos jogos.",
                Check = () => Is(MMG, "Priority", 6) && IsS(MMG, "Scheduling Category", "High"),
                Apply = () =>
                {
                    D(MM, "SystemResponsiveness", 10);
                    D(MMG, "GPU Priority", 8); D(MMG, "Priority", 6);
                    Reg.SetStr(MMG, "Scheduling Category", "High"); Reg.SetStr(MMG, "SFIO Priority", "High");
                },
                Revert = () =>
                {
                    D(MM, "SystemResponsiveness", 20);
                    D(MMG, "GPU Priority", 8); D(MMG, "Priority", 2);
                    Reg.SetStr(MMG, "Scheduling Category", "Medium"); Reg.SetStr(MMG, "SFIO Priority", "Normal");
                }
            });
            L.Add(new Tweak
            {
                Id = "netthrottle", Cat = Category.Desempenho, Low = true, Medium = true, Restart = RestartKind.Reboot,
                Title = "Desativar limitação de rede",
                Desc = "Remove o limite que o Windows aplica à rede durante tarefas multimídia. Ajuda no ping em jogos online.",
                Check = () => Reg.GetInt(MM, "NetworkThrottlingIndex") == -1,
                Apply = () => Reg.SetDword(MM, "NetworkThrottlingIndex", 0xFFFFFFFFu),
                Revert = () => D(MM, "NetworkThrottlingIndex", 10)
            });
            L.Add(new Tweak
            {
                Id = "foreground", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Priorizar o programa em primeiro plano",
                Desc = "Dá fatias de tempo de CPU maiores para a janela ativa (o jogo) em vez dos programas em segundo plano.",
                Check = () => Is(@"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 0x26),
                Apply = () => D(@"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 0x26),
                Revert = () => D(@"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 2)
            });
            L.Add(new Tweak
            {
                Id = "visualfx", Cat = Category.Desempenho, Low = true, Restart = RestartKind.Explorer,
                Title = "Efeitos visuais no modo desempenho",
                Desc = "Desliga animações, sombras e transições do Windows. O visual fica mais simples e o PC, mais leve.",
                Check = () => Is(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2),
                Apply = () =>
                {
                    D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2);
                    Reg.Set(@"HKCU\Control Panel\Desktop", "UserPreferencesMask", new byte[] { 0x90, 0x12, 0x03, 0x80, 0x10, 0x00, 0x00, 0x00 }, Microsoft.Win32.RegistryValueKind.Binary);
                    Reg.SetStr(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", "0");
                    Reg.SetStr(@"HKCU\Control Panel\Desktop", "FontSmoothing", "2");
                    D(ADV, "TaskbarAnimations", 0); D(ADV, "ListviewShadow", 0);
                    D(@"HKCU\Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0);
                    Reg.SetStr(@"HKCU\Control Panel\Desktop", "DragFullWindows", "0");
                    // Antes só gravava no registro (valia no próximo login). Agora aplica na hora:
                    // BUG antigo: usava 0x1049, que é SPI_SETCLEARTYPE — desligava o ClearType (letras serrilhadas)
                    // em vez das animações. Animações da área cliente = 0x1043. O ClearType é religado aqui.
                    SpiBool(0x1049 /*SPI_SETCLEARTYPE*/, true);
                    foreach (uint a in new uint[] { 0x1043 /*CLIENTAREAANIMATION*/, 0x1003 /*MENUANIMATION*/, 0x1005 /*COMBOBOXANIMATION*/,
                        0x1007 /*LISTBOXSMOOTHSCROLLING*/, 0x1013 /*MENUFADE*/, 0x1015 /*SELECTIONFADE*/, 0x1017 /*TOOLTIPANIMATION*/,
                        0x1019 /*TOOLTIPFADE*/, 0x101B /*CURSORSHADOW*/, 0x1025 /*DROPSHADOW*/ })
                        SpiBool(a, false);
                    Spi(0x0025 /*SPI_SETDRAGFULLWINDOWS*/, 0);
                    SetMinAnimate(false);
                },
                Revert = () =>
                {
                    D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 0);
                    Reg.Set(@"HKCU\Control Panel\Desktop", "UserPreferencesMask", new byte[] { 0x9E, 0x1E, 0x07, 0x80, 0x12, 0x00, 0x00, 0x00 }, Microsoft.Win32.RegistryValueKind.Binary);
                    Reg.SetStr(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", "1");
                    D(ADV, "TaskbarAnimations", 1); D(ADV, "ListviewShadow", 1);
                    D(@"HKCU\Software\Microsoft\Windows\DWM", "EnableAeroPeek", 1);
                    Reg.SetStr(@"HKCU\Control Panel\Desktop", "DragFullWindows", "1");
                    SpiBool(0x1049, true);
                    foreach (uint a in new uint[] { 0x1043, 0x1003, 0x1005, 0x1007, 0x1013, 0x1015, 0x1017, 0x1019, 0x101B, 0x1025 })
                        SpiBool(a, true);
                    Spi(0x0025, 1);
                    SetMinAnimate(true);
                }
            });
            L.Add(new Tweak
            {
                Id = "transparency", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Desativar transparência",
                Desc = "O efeito de vidro da barra de tarefas e do menu Iniciar usa a GPU o tempo todo.",
                Check = () => Is(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0),
                Apply = () => { D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0); Native.BroadcastSettingChange(); },
                Revert = () => { D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1); Native.BroadcastSettingChange(); }
            });
            L.Add(new Tweak
            {
                Id = "menudelay", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Menus instantâneos",
                Desc = "Remove o atraso de 400 ms ao abrir menus e submenus.",
                Check = () => IsS(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "0"),
                Apply = () => { Reg.SetStr(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "0"); Spi(0x006B /*SPI_SETMENUSHOWDELAY*/, 0); },
                Revert = () => { Reg.SetStr(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "400"); Spi(0x006B, 400); }
            });
            L.Add(new Tweak
            {
                Id = "mouseaccel", Cat = Category.Desempenho, Low = true,
                Title = "Desativar aceleração do mouse",
                Desc = "A mira passa a responder 1:1 ao movimento da mão. Recomendado para jogos de tiro.",
                Check = () => IsS(@"HKCU\Control Panel\Mouse", "MouseSpeed", "0"),
                Apply = () =>
                {
                    Reg.SetStr(@"HKCU\Control Panel\Mouse", "MouseSpeed", "0");
                    Reg.SetStr(@"HKCU\Control Panel\Mouse", "MouseThreshold1", "0");
                    Reg.SetStr(@"HKCU\Control Panel\Mouse", "MouseThreshold2", "0");
                    var arr = new int[] { 0, 0, 0 };
                    var h = System.Runtime.InteropServices.GCHandle.Alloc(arr, System.Runtime.InteropServices.GCHandleType.Pinned);
                    try { Native.SystemParametersInfo(0x0004 /*SPI_SETMOUSE*/, 0, h.AddrOfPinnedObject(), 3); } finally { h.Free(); }
                },
                Revert = () =>
                {
                    Reg.SetStr(@"HKCU\Control Panel\Mouse", "MouseSpeed", "1");
                    Reg.SetStr(@"HKCU\Control Panel\Mouse", "MouseThreshold1", "6");
                    Reg.SetStr(@"HKCU\Control Panel\Mouse", "MouseThreshold2", "10");
                    var arr = new int[] { 6, 10, 1 };
                    var h = System.Runtime.InteropServices.GCHandle.Alloc(arr, System.Runtime.InteropServices.GCHandleType.Pinned);
                    try { Native.SystemParametersInfo(0x0004, 0, h.AddrOfPinnedObject(), 3); } finally { h.Free(); }
                }
            });
            L.Add(new Tweak
            {
                Id = "startupdelay", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Remover atraso dos programas de inicialização",
                Desc = "O Windows espera alguns segundos antes de abrir os programas de inicialização. Isso remove a espera.",
                Check = () => Is(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0),
                Apply = () => { D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0); D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState", 0); },
                Revert = () => { Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec"); Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState"); }
            });
            L.Add(new Tweak
            {
                Id = "bgapps", Cat = Category.Desempenho, Low = true,
                Title = "Bloquear apps da Microsoft Store em segundo plano",
                Desc = "Apps como Fotos, Clima e Mail deixam de rodar escondidos consumindo RAM e CPU.",
                Check = () => Is(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1)
                              || Is(POL + @"\AppPrivacy", "LetAppsRunInBackground", 2),
                Apply = () =>
                {
                    D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1);
                    D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", 0);
                    D(POL + @"\AppPrivacy", "LetAppsRunInBackground", 2);
                },
                Revert = () =>
                {
                    Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled");
                    Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle");
                    Del(POL + @"\AppPrivacy", "LetAppsRunInBackground");
                }
            });
            L.Add(new Tweak
            {
                Id = "browsersbg", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Impedir navegadores de rodar em segundo plano",
                Desc = "Edge e Chrome deixam de ficar abertos escondidos depois de fechados (Inicialização Turbo / segundo plano).",
                Check = () => Is(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0),
                Apply = () =>
                {
                    D(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0);
                    D(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0);
                    D(@"HKLM\SOFTWARE\Policies\Google\Chrome", "BackgroundModeEnabled", 0);
                },
                Revert = () =>
                {
                    Del(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled");
                    Del(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled");
                    Del(@"HKLM\SOFTWARE\Policies\Google\Chrome", "BackgroundModeEnabled");
                }
            });
            L.Add(new Tweak
            {
                Id = "browsertabs", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Navegadores mais leves (abas dormentes)",
                Desc = "Edge coloca abas paradas para dormir; Firefox para de atualizar e enviar telemetria em segundo plano; Brave não fica aberto escondido.",
                Check = () => Is(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "SleepingTabsEnabled", 1)
                              && Is(@"HKLM\SOFTWARE\Policies\Mozilla\Firefox", "DisableTelemetry", 1),
                Apply = () =>
                {
                    D(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "SleepingTabsEnabled", 1);
                    D(@"HKLM\SOFTWARE\Policies\Mozilla\Firefox", "DisableTelemetry", 1);
                    D(@"HKLM\SOFTWARE\Policies\Mozilla\Firefox", "BackgroundAppUpdate", 0);
                    D(@"HKLM\SOFTWARE\Policies\BraveSoftware\Brave", "BackgroundModeEnabled", 0);
                },
                Revert = () =>
                {
                    Del(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "SleepingTabsEnabled");
                    Del(@"HKLM\SOFTWARE\Policies\Mozilla\Firefox", "DisableTelemetry");
                    Del(@"HKLM\SOFTWARE\Policies\Mozilla\Firefox", "BackgroundAppUpdate");
                    Del(@"HKLM\SOFTWARE\Policies\BraveSoftware\Brave", "BackgroundModeEnabled");
                }
            });
            L.Add(new Tweak
            {
                Id = "hibernate", Cat = Category.Desempenho, Low = true, Medium = true,
                Title = "Desativar hibernação",
                Desc = "Libera vários GB no disco C: (hiberfil.sys). Também desliga a Inicialização Rápida.",
                Check = () => Is(@"HKLM\SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 0),
                Apply = () => Shell.Run("powercfg.exe", "-h off"),
                Revert = () => Shell.Run("powercfg.exe", "-h on")
            });
            L.Add(new Tweak
            {
                Id = "ntfsaccess", Cat = Category.Desempenho, Low = true, Medium = true, Restart = RestartKind.Reboot,
                Title = "Desativar registro de último acesso (NTFS)",
                Desc = "O disco deixa de gravar a data de cada arquivo lido. Menos escrita, disco mais livre — ótimo em HD.",
                Check = () => ((Reg.GetInt(@"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate") ?? 0) & 1) == 1,
                Apply = () => Shell.Run("fsutil.exe", "behavior set disablelastaccess 1"),
                Revert = () => Shell.Run("fsutil.exe", "behavior set disablelastaccess 2")
            });
            L.Add(new Tweak
            {
                Id = "svchost", Cat = Category.Desempenho, Low = true, Restart = RestartKind.Reboot,
                Title = "Agrupar processos do sistema (svchost)",
                Desc = "Junta os serviços do Windows em menos processos, economizando RAM em PCs com pouca memória.",
                Check = () => (Reg.GetInt(@"HKLM\SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB") ?? 0) >= (int)Math.Min(int.MaxValue, SysInfo.TotalRamKB),
                Apply = () => Reg.SetDword(@"HKLM\SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB", (uint)Math.Min(uint.MaxValue, SysInfo.TotalRamKB + 1024)),
                Revert = () => D(@"HKLM\SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB", 0x380000)
            });
            L.Add(new Tweak
            {
                Id = "sysmain", Cat = Category.Desempenho, Low = true, Restart = RestartKind.Reboot,
                Title = "Desativar SysMain (Superfetch)",
                Desc = "Evita o disco em 100% em PCs com HD comum. Em SSD a diferença é pequena.",
                Available = () => Svc.Exists("SysMain"),
                Check = () => Svc.IsDisabled("SysMain"),
                Apply = () => Svc.Disable("SysMain"),
                Revert = () => Svc.SetStart("SysMain", Svc.Auto, start: true)
            });
            L.Add(new Tweak
            {
                Id = "wsearch", Cat = Category.Desempenho, Low = true, Restart = RestartKind.Reboot,
                Title = "Desativar indexação da Pesquisa",
                Desc = "Para a indexação constante de arquivos. A busca continua funcionando, só um pouco mais lenta.",
                Available = () => Svc.Exists("WSearch"),
                Check = () => Svc.IsDisabled("WSearch"),
                Apply = () => Svc.Disable("WSearch"),
                Revert = () => Svc.SetStart("WSearch", Svc.Auto, delayed: true, start: true)
            });
            L.Add(new Tweak
            {
                Id = "dynamictick", Cat = Category.Desempenho, Low = true, Restart = RestartKind.Reboot,
                Title = "Temporizador do sistema otimizado (HPET / Dynamic Tick)",
                Desc = "Desliga o tick dinâmico e remove o relógio forçado da plataforma. Pode reduzir micro-travadas.",
                Warning = "Avançado: altera a configuração de boot (bcdedit).",
                Check = () => Bcd.HasYes("disabledynamictick") && !Bcd.Has("useplatformclock"),
                Apply = () => { Shell.Run("bcdedit.exe", "/set disabledynamictick yes"); Shell.Run("bcdedit.exe", "/deletevalue useplatformclock"); },
                Revert = () => Shell.Run("bcdedit.exe", "/deletevalue disabledynamictick")
            });
            L.Add(new Tweak
            {
                Id = "vbs", Cat = Category.Desempenho, Low = true, Restart = RestartKind.Reboot,
                Title = "Desativar Isolamento de Núcleo (VBS / HVCI)",
                Desc = "A virtualização de segurança pode custar 5–15% de FPS em CPUs fracas.",
                Warning = "Reduz a proteção contra malwares de baixo nível.",
                Check = () => Is(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0)
                              && Is(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0),
                Apply = () =>
                {
                    D(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0);
                    D(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0);
                },
                Revert = () =>
                {
                    Del(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity");
                    Del(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled");
                }
            });

            // ───────────────────────────── SERVIÇOS ─────────────────────────────
            L.Add(new Tweak
            {
                Id = "storeupdates", Cat = Category.Servicos, Low = true, Medium = true,
                Title = "Desativar atualização automática da Microsoft Store",
                Desc = "Evita downloads de apps em segundo plano no meio da partida.",
                Check = () => Is(@"HKLM\SOFTWARE\Policies\Microsoft\WindowsStore", "AutoDownload", 2),
                Apply = () => D(@"HKLM\SOFTWARE\Policies\Microsoft\WindowsStore", "AutoDownload", 2),
                Revert = () => Del(@"HKLM\SOFTWARE\Policies\Microsoft\WindowsStore", "AutoDownload")
            });
            L.Add(new Tweak
            {
                Id = "deliveryopt", Cat = Category.Servicos, Low = true, Medium = true,
                Title = "Desativar compartilhamento de atualizações (P2P)",
                Desc = "Seu PC para de enviar atualizações do Windows para outros PCs pela internet, liberando a rede.",
                Check = () => Is(POL + @"\DeliveryOptimization", "DODownloadMode", 0),
                Apply = () => D(POL + @"\DeliveryOptimization", "DODownloadMode", 0),
                Revert = () => Del(POL + @"\DeliveryOptimization", "DODownloadMode")
            });
            L.Add(new Tweak
            {
                Id = "wupause", Cat = Category.Servicos, Restart = RestartKind.Reboot,
                Title = "Atualizações do Windows só quando eu mandar",
                Desc = "O Windows Update avisa, mas não baixa nem instala sozinho. Você atualiza manualmente quando quiser.",
                Warning = "Lembre de atualizar de vez em quando para receber correções de segurança.",
                // A política NoAutoUpdate é ignorada no Windows Home. Por isso também pausa as atualizações por 1 ano
                // (o mesmo botão "Pausar" das Configurações, que funciona em todas as edições).
                Check = () => (Is(POL + @"\WindowsUpdate\AU", "NoAutoUpdate", 1) && !IsHome) || PausedUntil() > DateTime.UtcNow.AddDays(7),
                Apply = () =>
                {
                    D(POL + @"\WindowsUpdate\AU", "NoAutoUpdate", 1); D(POL + @"\WindowsUpdate\AU", "AUOptions", 2);
                    D(POL + @"\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1);
                    D(UXS, "FlightSettingsMaxPauseDays", 365);
                    string a = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture), b = DateTime.UtcNow.AddDays(364).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
                    foreach (var k in new[] { "PauseFeatureUpdatesStartTime", "PauseQualityUpdatesStartTime", "PauseUpdatesStartTime" }) Reg.SetStr(UXS, k, a);
                    foreach (var k in new[] { "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesEndTime", "PauseUpdatesExpiryTime" }) Reg.SetStr(UXS, k, b);
                },
                Revert = () =>
                {
                    Del(POL + @"\WindowsUpdate\AU", "NoAutoUpdate"); Del(POL + @"\WindowsUpdate\AU", "AUOptions"); Del(POL + @"\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers");
                    foreach (var k in new[] { "PauseFeatureUpdatesStartTime", "PauseQualityUpdatesStartTime", "PauseUpdatesStartTime",
                        "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesEndTime", "PauseUpdatesExpiryTime", "FlightSettingsMaxPauseDays" }) Del(UXS, k);
                }
            });
            L.Add(new Tweak
            {
                Id = "printspooler", Cat = Category.Servicos, Low = true, Restart = RestartKind.Reboot,
                Title = "Desativar serviço de impressão",
                Desc = "Libera memória se você não usa impressora.",
                Warning = "Impressoras deixam de funcionar até reativar.",
                Available = () => Svc.Exists("Spooler"),
                Check = () => Svc.IsDisabled("Spooler"),
                Apply = () => Svc.Disable("Spooler"),
                Revert = () => Svc.SetStart("Spooler", Svc.Auto, start: true)
            });
            L.Add(new Tweak
            {
                Id = "fax", Cat = Category.Servicos, Low = true, Medium = true,
                Title = "Desativar serviço de Fax",
                Desc = "Serviço antigo que quase ninguém usa.",
                Available = () => Svc.Exists("Fax"),
                Check = () => Svc.IsDisabled("Fax"),
                Apply = () => Svc.Disable("Fax"),
                Revert = () => Svc.SetStart("Fax", Svc.Manual)
            });
            L.Add(new Tweak
            {
                Id = "xbox", Cat = Category.Servicos, Low = true,
                Title = "Desativar serviços Xbox Live",
                Desc = "Libera recursos se você não joga pela Xbox app / Game Pass.",
                Warning = "Jogos do Game Pass e da Xbox app podem não abrir.",
                Available = () => AnyService(XboxServices),
                Check = () => ServicesAreOff(XboxServices),
                Apply = () => ServicesOff(XboxServices),
                Revert = () => { foreach (var s in XboxServices) Svc.SetStart(s, Svc.Manual); }
            });
            L.Add(new Tweak
            {
                Id = "maps", Cat = Category.Servicos, Low = true, Medium = true,
                Title = "Desativar download automático de mapas",
                Desc = "O app Mapas deixa de atualizar mapas offline em segundo plano.",
                Available = () => Svc.Exists("MapsBroker"),
                Check = () => Svc.IsDisabled("MapsBroker"),
                Apply = () => { Svc.Disable("MapsBroker"); D(@"HKLM\SYSTEM\Maps", "AutoUpdateEnabled", 0); },
                Revert = () => { Svc.SetStart("MapsBroker", Svc.Auto, delayed: true); Del(@"HKLM\SYSTEM\Maps", "AutoUpdateEnabled"); }
            });
            L.Add(new Tweak
            {
                Id = "sensors", Cat = Category.Servicos, Low = true,
                Title = "Desativar serviços de sensores",
                Desc = "Sensores de rotação e luz de tablets. Inútil em desktops.",
                Warning = "Em notebooks 2 em 1, a rotação automática da tela para.",
                Available = () => AnyService("SensorService", "SensrSvc", "SensorDataService"),
                Check = () => ServicesAreOff("SensorService", "SensrSvc", "SensorDataService"),
                Apply = () => ServicesOff("SensorService", "SensrSvc", "SensorDataService"),
                Revert = () => { foreach (var s in new[] { "SensorService", "SensrSvc", "SensorDataService" }) Svc.SetStart(s, Svc.Manual); }
            });
            L.Add(new Tweak
            {
                Id = "insider", Cat = Category.Servicos, Low = true, Medium = true,
                Title = "Desativar serviço do Windows Insider",
                Desc = "Só é necessário para quem testa versões beta do Windows.",
                Available = () => Svc.Exists("wisvc"),
                Check = () => Svc.IsDisabled("wisvc"),
                Apply = () => Svc.Disable("wisvc"),
                Revert = () => Svc.SetStart("wisvc", Svc.Manual)
            });
            L.Add(new Tweak
            {
                Id = "retaildemo", Cat = Category.Servicos, Low = true, Medium = true,
                Title = "Desativar modo demonstração de loja",
                Desc = "Serviço usado apenas em PCs de vitrine.",
                Available = () => Svc.Exists("RetailDemo"),
                Check = () => Svc.IsDisabled("RetailDemo"),
                Apply = () => Svc.Disable("RetailDemo"),
                Revert = () => Svc.SetStart("RetailDemo", Svc.Manual)
            });
            L.Add(new Tweak
            {
                Id = "onedrive", Cat = Category.Servicos, Low = true, Restart = RestartKind.Reboot,
                Title = "Desativar OneDrive",
                Desc = "Impede a sincronização do OneDrive, que consome rede, disco e RAM.",
                Warning = "Seus arquivos na nuvem deixam de sincronizar até reativar.",
                Check = () => Is(POL + @"\OneDrive", "DisableFileSyncNGSC", 1),
                Apply = () =>
                {
                    D(POL + @"\OneDrive", "DisableFileSyncNGSC", 1);
                    foreach (var p in System.Diagnostics.Process.GetProcessesByName("OneDrive")) { try { p.Kill(); } catch { } }
                },
                Revert = () => Del(POL + @"\OneDrive", "DisableFileSyncNGSC")
            });

            // ───────────────────────────── INTERFACE ─────────────────────────────
            L.Add(new Tweak
            {
                Id = "searchbox", Cat = Category.Interface, Low = true, Medium = true, Restart = RestartKind.Explorer,
                Title = "Ocultar caixa de pesquisa da barra de tarefas",
                Desc = "Tira a barra de pesquisa da barra de tarefas. A busca continua no menu Iniciar.",
                Check = () => Is(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 0),
                Apply = () => D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 0),
                Revert = () => D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", WinVer.IsWin11 ? 1 : 2)
            });
            L.Add(new Tweak
            {
                Id = "websearch", Cat = Category.Interface, Low = true, Medium = true, Restart = RestartKind.Explorer,
                Title = "Desativar pesquisa na web (Bing) no Iniciar",
                Desc = "A busca do menu Iniciar fica só local: abre mais rápido e não usa internet.",
                Check = () => Is(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1),
                Apply = () =>
                {
                    D(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1);
                    D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0);
                    D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0); // destaques da pesquisa
                },
                Revert = () =>
                {
                    Del(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions");
                    Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled");
                    Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled");
                }
            });
            L.Add(new Tweak
            {
                Id = "taskview", Cat = Category.Interface, Low = true, Medium = true, Restart = RestartKind.Explorer,
                Title = "Ocultar botão Visão de Tarefas",
                Desc = "Remove o botão de áreas de trabalho virtuais da barra de tarefas (Win+Tab continua funcionando).",
                Check = () => Is(ADV, "ShowTaskViewButton", 0),
                Apply = () => D(ADV, "ShowTaskViewButton", 0),
                Revert = () => D(ADV, "ShowTaskViewButton", 1)
            });
            L.Add(new Tweak
            {
                Id = "widgets", Cat = Category.Interface, Low = true, Medium = true, Restart = RestartKind.Explorer,
                Title = WinVer.IsWin11 ? "Desativar Widgets" : "Desativar Notícias e Interesses",
                Desc = "O painel de notícias e clima roda um navegador escondido que consome bastante RAM.",
                Check = () => Is(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0)
                              || Is(POL + @"\Windows Feeds", "EnableFeeds", 0),
                Apply = () =>
                {
                    D(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0);
                    D(POL + @"\Windows Feeds", "EnableFeeds", 0);
                    D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode", 2);
                },
                Revert = () =>
                {
                    Del(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests");
                    Del(POL + @"\Windows Feeds", "EnableFeeds");
                    Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode");
                }
            });
            L.Add(new Tweak
            {
                Id = "chat", Cat = Category.Interface, Low = true, Medium = true, Restart = RestartKind.Explorer,
                Title = "Ocultar ícone do Chat / Teams",
                Desc = "Remove o atalho do Teams da barra de tarefas do Windows 11.",
                Available = () => WinVer.IsWin11,
                Check = () => Is(POL + @"\Windows Chat", "ChatIcon", 3),
                Apply = () => { D(POL + @"\Windows Chat", "ChatIcon", 3); D(ADV, "TaskbarMn", 0); },
                Revert = () => { Del(POL + @"\Windows Chat", "ChatIcon"); Del(ADV, "TaskbarMn"); }
            });
            L.Add(new Tweak
            {
                Id = "copilot", Cat = Category.Interface, Low = true, Medium = true, Restart = RestartKind.Explorer,
                Title = "Desativar Copilot",
                Desc = "Remove o assistente de IA do Windows e o botão da barra de tarefas.",
                Check = () => Is(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                Apply = () =>
                {
                    D(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1);
                    D(POL + @"\WindowsCopilot", "TurnOffWindowsCopilot", 1);
                    D(ADV, "ShowCopilotButton", 0);
                },
                Revert = () =>
                {
                    Del(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot");
                    Del(POL + @"\WindowsCopilot", "TurnOffWindowsCopilot");
                    Del(ADV, "ShowCopilotButton");
                }
            });
            L.Add(new Tweak
            {
                Id = "cortana", Cat = Category.Interface, Low = true, Medium = true, Restart = RestartKind.Reboot,
                Title = "Desativar Cortana",
                Desc = "Desliga a assistente de voz da Microsoft.",
                Check = () => Is(POL + @"\Windows Search", "AllowCortana", 0),
                Apply = () => D(POL + @"\Windows Search", "AllowCortana", 0),
                Revert = () => Del(POL + @"\Windows Search", "AllowCortana")
            });
            L.Add(new Tweak
            {
                Id = "ads", Cat = Category.Interface, Low = true, Medium = true,
                Title = "Remover anúncios e apps sugeridos",
                Desc = "Impede o Windows de instalar jogos e apps patrocinados e de mostrar sugestões no Iniciar.",
                Check = () => Is(CDM, "SilentInstalledAppsEnabled", 0) && Is(CDM, "SystemPaneSuggestionsEnabled", 0),
                Apply = () =>
                {
                    foreach (var n in new[] { "SilentInstalledAppsEnabled", "SystemPaneSuggestionsEnabled", "SoftLandingEnabled",
                        "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-310093Enabled",
                        "SubscribedContent-353698Enabled", "PreInstalledAppsEnabled", "OemPreInstalledAppsEnabled" }) D(CDM, n, 0);
                    D(POL + @"\CloudContent", "DisableWindowsConsumerFeatures", 1);
                },
                Revert = () =>
                {
                    foreach (var n in new[] { "SilentInstalledAppsEnabled", "SystemPaneSuggestionsEnabled", "SoftLandingEnabled",
                        "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-310093Enabled",
                        "SubscribedContent-353698Enabled", "PreInstalledAppsEnabled", "OemPreInstalledAppsEnabled" }) D(CDM, n, 1);
                    Del(POL + @"\CloudContent", "DisableWindowsConsumerFeatures");
                }
            });
            L.Add(new Tweak
            {
                Id = "classicmenu", Cat = Category.Interface, Low = true, Medium = true, Restart = RestartKind.Explorer,
                Title = "Menu de contexto clássico",
                Desc = "O clique direito mostra todas as opções direto, sem o 'Mostrar mais opções'. Abre mais rápido.",
                Available = () => WinVer.IsWin11,
                Check = () => Reg.KeyExists(@"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32"),
                Apply = () => Reg.SetStr(@"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", ""),
                Revert = () => Reg.DeleteKey(@"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}")
            });
            L.Add(new Tweak
            {
                Id = "stickykeys", Cat = Category.Interface, Low = true, Medium = true,
                Title = "Desativar atalho das Teclas de Aderência",
                Desc = "Evita a janela que aparece ao apertar Shift 5 vezes no meio do jogo.",
                Check = () => IsS(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", "506"),
                Apply = () =>
                {
                    Reg.SetStr(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", "506");
                    Reg.SetStr(@"HKCU\Control Panel\Accessibility\ToggleKeys", "Flags", "58");
                    Reg.SetStr(@"HKCU\Control Panel\Accessibility\Keyboard Response", "Flags", "122");
                    // aplica já (antes só valia no próximo login)
                    AccessHotkey(0x003A, 0x003B, 2, false); AccessHotkey(0x0034, 0x0035, 2, false); AccessHotkey(0x0032, 0x0033, 6, false);
                },
                Revert = () =>
                {
                    Reg.SetStr(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", "510");
                    Reg.SetStr(@"HKCU\Control Panel\Accessibility\ToggleKeys", "Flags", "62");
                    Reg.SetStr(@"HKCU\Control Panel\Accessibility\Keyboard Response", "Flags", "126");
                    AccessHotkey(0x003A, 0x003B, 2, true); AccessHotkey(0x0034, 0x0035, 2, true); AccessHotkey(0x0032, 0x0033, 6, true);
                }
            });

            // ───────────────────────────── PRIVACIDADE ─────────────────────────────
            L.Add(new Tweak
            {
                Id = "telemetry", Cat = Category.Privacidade, Low = true, Medium = true, Restart = RestartKind.Reboot,
                Title = "Desativar telemetria do Windows",
                Desc = "Para o envio de dados de uso para a Microsoft e os serviços que coletam esses dados.",
                Check = () => Svc.IsDisabled("DiagTrack") && Is(POL + @"\DataCollection", "AllowTelemetry", 0),
                Apply = () =>
                {
                    D(POL + @"\DataCollection", "AllowTelemetry", 0);
                    D(POL + @"\DataCollection", "DoNotShowFeedbackNotifications", 1);
                    ServicesOff("DiagTrack", "dmwappushservice");
                },
                Revert = () =>
                {
                    Del(POL + @"\DataCollection", "AllowTelemetry");
                    Del(POL + @"\DataCollection", "DoNotShowFeedbackNotifications");
                    Svc.SetStart("DiagTrack", Svc.Auto, start: true);
                    Svc.SetStart("dmwappushservice", Svc.Manual);
                }
            });
            L.Add(new Tweak
            {
                Id = "telemetrytasks", Cat = Category.Privacidade, Low = true, Medium = true,
                Title = "Desativar tarefas agendadas de coleta de dados",
                Desc = "Inclui o 'Compatibility Appraiser', conhecido por usar muita CPU e disco do nada.",
                Check = () =>
                {
                    var ex = TelemetryTasks.Take(4).Where(Tasks.Exists).ToList();
                    return ex.Count > 0 && ex.All(Tasks.IsDisabled);
                },
                Apply = () => { foreach (var t in TelemetryTasks) Tasks.SetEnabled(t, false); },
                Revert = () => { foreach (var t in TelemetryTasks) Tasks.SetEnabled(t, true); }
            });
            L.Add(new Tweak
            {
                Id = "errorreport", Cat = Category.Privacidade, Low = true, Medium = true,
                Title = "Desativar relatório de erros",
                Desc = "O Windows para de gerar e enviar relatórios quando um programa trava.",
                Check = () => Is(@"HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1),
                Apply = () =>
                {
                    D(@"HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1);
                    D(POL + @"\Windows Error Reporting", "Disabled", 1);
                    Svc.Disable("WerSvc");
                },
                Revert = () =>
                {
                    Del(@"HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled");
                    Del(POL + @"\Windows Error Reporting", "Disabled");
                    Svc.SetStart("WerSvc", Svc.Manual);
                }
            });
            L.Add(new Tweak
            {
                Id = "adid", Cat = Category.Privacidade, Low = true, Medium = true,
                Title = "Desativar ID de publicidade",
                Desc = "Apps deixam de usar um identificador seu para mostrar anúncios personalizados.",
                Check = () => Is(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0),
                Apply = () => D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0),
                Revert = () => D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1)
            });
            L.Add(new Tweak
            {
                Id = "activity", Cat = Category.Privacidade, Low = true, Medium = true,
                Title = "Desativar histórico de atividades",
                Desc = "O Windows para de registrar quais programas e arquivos você abre.",
                Check = () => Is(POL + @"\System", "PublishUserActivities", 0),
                Apply = () =>
                {
                    D(POL + @"\System", "EnableActivityFeed", 0);
                    D(POL + @"\System", "PublishUserActivities", 0);
                    D(POL + @"\System", "UploadUserActivities", 0);
                },
                Revert = () =>
                {
                    Del(POL + @"\System", "EnableActivityFeed");
                    Del(POL + @"\System", "PublishUserActivities");
                    Del(POL + @"\System", "UploadUserActivities");
                }
            });
            L.Add(new Tweak
            {
                Id = "feedback", Cat = Category.Privacidade, Low = true, Medium = true,
                Title = "Desativar pedidos de feedback",
                Desc = "Acaba com as perguntas 'O que você acha do Windows?'.",
                Check = () => Is(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0),
                Apply = () => D(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0),
                Revert = () => Del(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod")
            });
            L.Add(new Tweak
            {
                Id = "tailored", Cat = Category.Privacidade, Low = true, Medium = true,
                Title = "Desativar experiências personalizadas",
                Desc = "A Microsoft deixa de usar seus dados de diagnóstico para dicas e ofertas.",
                Check = () => Is(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0),
                Apply = () => D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0),
                Revert = () => D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 1)
            });

            // ═════════════ NOVAS (v2.2) — só no preset "Muito baixo" ═════════════
            const string MMK = @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
            L.Add(new Tweak
            {
                Id = "poweradv", Cat = Category.Desempenho, OnlyVeryLow = true,
                Title = "Energia avançada: sem economia escondida",
                Desc = "Processador mínimo em 100% na tomada, sem suspender USB (mouse/controle não 'dormem'), PCI Express sem economia e disco nunca desliga.",
                Check = () => Power.Read(Power.SubProcessor, Power.ProcMin).ac == 100
                              && Power.Read(Power.SubUsb, Power.UsbSuspend).ac == 0
                              && Power.Read(Power.SubPci, Power.PcieAspm).ac == 0,
                Apply = () =>
                {
                    if (Reg.AppGet("PrevPowerAdv") == null)
                    {
                        var a = Power.Read(Power.SubProcessor, Power.ProcMin); var u = Power.Read(Power.SubUsb, Power.UsbSuspend);
                        var c = Power.Read(Power.SubPci, Power.PcieAspm); var d = Power.Read(Power.SubDisk, Power.DiskOff);
                        Reg.AppSet("PrevPowerAdv", string.Join(",", a.ac, u.ac, u.dc, c.ac, c.dc, d.ac, d.dc));
                    }
                    Power.Write(Power.SubProcessor, Power.ProcMin, 100, -1);   // só na tomada: na bateria não esquenta
                    Power.Write(Power.SubUsb, Power.UsbSuspend, 0, 0);
                    Power.Write(Power.SubPci, Power.PcieAspm, 0, -1);
                    Power.Write(Power.SubDisk, Power.DiskOff, 0, -1);
                    Power.Commit();
                },
                Revert = () =>
                {
                    var v = (Reg.AppGet("PrevPowerAdv") ?? "").Split(',').Select(x => int.TryParse(x, out var n) ? n : -1).ToArray();
                    int G(int i, int def) => i < v.Length && v[i] >= 0 ? v[i] : def;
                    Power.Write(Power.SubProcessor, Power.ProcMin, G(0, 5) == 100 ? 5 : G(0, 5), -1);
                    Power.Write(Power.SubUsb, Power.UsbSuspend, Math.Max(1, G(1, 1)), Math.Max(1, G(2, 1)));
                    Power.Write(Power.SubPci, Power.PcieAspm, G(3, 1) == 0 ? 1 : G(3, 1), G(4, 2));
                    Power.Write(Power.SubDisk, Power.DiskOff, G(5, 1200) == 0 ? 1200 : G(5, 1200), G(6, 600));
                    Power.Commit();
                    Reg.Delete(Reg.AppKey, "PrevPowerAdv");
                }
            });
            L.Add(new Tweak
            {
                Id = "spectre", Cat = Category.Desempenho, Restart = RestartKind.Reboot,
                Title = "Desativar mitigações Spectre/Meltdown",
                Desc = "Remove as correções de software para falhas de CPU de 2018. Em processadores antigos (Intel até a 8ª geração) pode devolver de 5% a 20% de desempenho.",
                Warning = "Deixa o PC vulnerável a ataques Spectre/Meltdown. Evite se usar o PC para banco ou dados sensíveis.",
                Check = () => Is(MMK, "FeatureSettingsOverride", 3) && Is(MMK, "FeatureSettingsOverrideMask", 3),
                Apply = () => { D(MMK, "FeatureSettingsOverride", 3); D(MMK, "FeatureSettingsOverrideMask", 3); },
                Revert = () => { Del(MMK, "FeatureSettingsOverride"); Del(MMK, "FeatureSettingsOverrideMask"); }
            });
            L.Add(new Tweak
            {
                Id = "hypervisor", Cat = Category.Desempenho, Restart = RestartKind.Reboot,
                Title = "Desligar o hipervisor do Windows",
                Desc = "Impede o Hyper-V de iniciar com o Windows. Desliga de vez a segurança baseada em virtualização, que o registro sozinho às vezes não consegue.",
                Warning = "WSL2, Hyper-V, Área Restrita, Android do Windows e emuladores que usam Hyper-V param de funcionar.",
                Check = () => Bcd.Value("hypervisorlaunchtype") == "off",
                Apply = () => Shell.Run("bcdedit.exe", "/set hypervisorlaunchtype off"),
                Revert = () => Shell.Run("bcdedit.exe", "/set hypervisorlaunchtype auto")
            });
            L.Add(new Tweak
            {
                Id = "nagle", Cat = Category.Desempenho, OnlyVeryLow = true, Restart = RestartKind.Reboot,
                Title = "Resposta de rede imediata (sem algoritmo de Nagle)",
                Desc = "Pacotes pequenos saem na hora em vez de serem agrupados. Pode reduzir o atraso em jogos online que usam TCP.",
                Available = () => TcpInterfaces().Any(),
                Check = () => { var l = TcpInterfaces().ToList(); return l.Count > 0 && l.All(p => Is(p, "TcpAckFrequency", 1) && Is(p, "TCPNoDelay", 1)); },
                Apply = () => { foreach (var p in TcpInterfaces()) { D(p, "TcpAckFrequency", 1); D(p, "TCPNoDelay", 1); } },
                Revert = () =>
                {
                    const string root = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
                    foreach (var k in Reg.SubKeys(root)) { Del(root + "\\" + k, "TcpAckFrequency"); Del(root + "\\" + k, "TCPNoDelay"); }
                }
            });
            L.Add(new Tweak
            {
                Id = "ntfs83", Cat = Category.Desempenho, OnlyVeryLow = true,
                Title = "Desativar nomes curtos 8.3 (NTFS)",
                Desc = "O disco deixa de criar um segundo nome antigo (estilo DOS) para cada arquivo novo. Menos escrita em pastas com muitos arquivos.",
                Check = () => Is(@"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation", 1),
                Apply = () => Shell.Run("fsutil.exe", "behavior set disable8dot3 1"),
                Revert = () => Shell.Run("fsutil.exe", "behavior set disable8dot3 2")
            });
            L.Add(new Tweak
            {
                Id = "appcompat", Cat = Category.Desempenho, OnlyVeryLow = true, Restart = RestartKind.Reboot,
                Title = "Desligar Assistente de Compatibilidade (política de grupo)",
                Desc = "Políticas de 'Compatibilidade de aplicativos': o Windows para de analisar cada programa que abre, de fazer inventário e de gravar passos.",
                Check = () => Is(POL + @"\AppCompat", "DisablePCA", 1) && Is(POL + @"\AppCompat", "DisableInventory", 1),
                Apply = () =>
                {
                    D(POL + @"\AppCompat", "DisablePCA", 1); D(POL + @"\AppCompat", "DisableInventory", 1);
                    D(POL + @"\AppCompat", "AITEnable", 0); D(POL + @"\AppCompat", "DisableUAR", 1);
                },
                Revert = () => { foreach (var n in new[] { "DisablePCA", "DisableInventory", "AITEnable", "DisableUAR" }) Del(POL + @"\AppCompat", n); }
            });
            L.Add(new Tweak
            {
                Id = "rareservices", Cat = Category.Servicos, Restart = RestartKind.Reboot,
                Title = "Desativar serviços que quase ninguém usa",
                Desc = "Registro Remoto, Rastreamento de Links, Controle dos Pais, Telefone, Localização, Coletor de Diagnóstico, compartilhamento do Media Player, Pagamentos NFC, Assistente de Compatibilidade e Diagnóstico.",
                Warning = "Os solucionadores de problemas do Windows, a localização e o Controle dos Pais param até reativar.",
                Available = () => AnyService(RareServices),
                Check = () => ServicesAreOff(RareServices.Where(x => x != "RemoteRegistry").ToArray()),
                Apply = () => ServicesOffSaved("PrevRareSvc", RareServices),
                Revert = () => ServicesRestoreSaved("PrevRareSvc", RareServices, Svc.Manual)
            });
            L.Add(new Tweak
            {
                Id = "thumbnails", Cat = Category.Interface, OnlyVeryLow = true, Restart = RestartKind.Explorer,
                Title = "Explorador sem miniaturas",
                Desc = "Pastas com fotos e vídeos mostram ícones em vez de gerar miniaturas. Abre mais rápido e usa menos disco e CPU.",
                Check = () => Is(ADV, "IconsOnly", 1),
                Apply = () => D(ADV, "IconsOnly", 1),
                Revert = () => D(ADV, "IconsOnly", 0)
            });
            L.Add(new Tweak
            {
                Id = "notifications", Cat = Category.Interface, Restart = RestartKind.Explorer,
                Title = "Desativar notificações",
                Desc = "Nenhum aviso pop-up de apps e do Windows no meio do jogo.",
                Warning = "Você não verá avisos de apps como Discord, WhatsApp e e-mail.",
                Check = () => Is(@"HKCU\Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 0),
                Apply = () => D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 0),
                Revert = () => D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 1)
            });
            L.Add(new Tweak
            {
                Id = "gpbackground", Cat = Category.Privacidade, OnlyVeryLow = true, Restart = RestartKind.Reboot,
                Title = "Menos recursos em segundo plano (políticas de grupo)",
                Desc = "Desliga por política: localização, experiências entre dispositivos, sincronização de configurações, Windows Spotlight/dicas da nuvem e download de metadados de dispositivos.",
                Check = () => Is(POL + @"\LocationAndSensors", "DisableLocation", 1) && Is(POL + @"\System", "EnableCdp", 0)
                              && Is(POL + @"\SettingSync", "DisableSettingSync", 2),
                Apply = () =>
                {
                    D(POL + @"\LocationAndSensors", "DisableLocation", 1);
                    D(POL + @"\System", "EnableCdp", 0);
                    D(POL + @"\SettingSync", "DisableSettingSync", 2); D(POL + @"\SettingSync", "DisableSettingSyncUserOverride", 1);
                    D(@"HKCU\Software\Policies\Microsoft\Windows\CloudContent", "DisableWindowsSpotlightFeatures", 1);
                    D(@"HKCU\Software\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData", 1);
                    D(POL + @"\CloudContent", "DisableSoftLanding", 1);
                    D(POL + @"\Device Metadata", "PreventDeviceMetadataFromNetwork", 1);
                },
                Revert = () =>
                {
                    Del(POL + @"\LocationAndSensors", "DisableLocation");
                    Del(POL + @"\System", "EnableCdp");
                    Del(POL + @"\SettingSync", "DisableSettingSync"); Del(POL + @"\SettingSync", "DisableSettingSyncUserOverride");
                    Del(@"HKCU\Software\Policies\Microsoft\Windows\CloudContent", "DisableWindowsSpotlightFeatures");
                    Del(@"HKCU\Software\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData");
                    Del(POL + @"\CloudContent", "DisableSoftLanding");
                    Del(POL + @"\Device Metadata", "PreventDeviceMetadataFromNetwork");
                }
            });
            L.Add(new Tweak
            {
                Id = "recall", Cat = Category.Privacidade, OnlyVeryLow = true, Restart = RestartKind.Reboot,
                Title = "Desativar Recall (política de grupo)",
                Desc = "Impede o Windows 11 24H2+ de tirar capturas da tela o tempo todo e de instalar o componente Recall.",
                Available = () => WinVer.Build >= 26100,
                Check = () => Is(POL + @"\WindowsAI", "AllowRecallEnablement", 0) && Is(POL + @"\WindowsAI", "DisableAIDataAnalysis", 1),
                Apply = () =>
                {
                    D(POL + @"\WindowsAI", "AllowRecallEnablement", 0); D(POL + @"\WindowsAI", "DisableAIDataAnalysis", 1);
                    D(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1);
                },
                Revert = () =>
                {
                    Del(POL + @"\WindowsAI", "AllowRecallEnablement"); Del(POL + @"\WindowsAI", "DisableAIDataAnalysis");
                    Del(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis");
                }
            });

            return L;
        }

        public static IEnumerable<Tweak> Available =>
            All.Where(t => { try { return t.Available(); } catch { return false; } });
    }
}
