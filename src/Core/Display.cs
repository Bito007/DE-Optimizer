using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace DEOptimizer.Core
{
    public struct ScreenMode : IEquatable<ScreenMode>
    {
        public int W, H, Freq;
        public ScreenMode(int w, int h, int f) { W = w; H = h; Freq = f; }
        public bool Equals(ScreenMode o) => W == o.W && H == o.H;
        public override int GetHashCode() => W * 100000 + H;
        public override string ToString() => $"{W} × {H}";
        public string Ratio
        {
            get
            {
                int g = Gcd(W, H); int rw = W / g, rh = H / g;
                if (rw == 8 && rh == 5) { rw = 16; rh = 10; }
                return rw <= 32 ? $"{rw}:{rh}" : "";
            }
        }
        static int Gcd(int a, int b) { while (b != 0) { int t = b; b = a % b; a = t; } return a; }
    }

    /// <summary>Lê e troca a resolução da tela (como o QRes), com restauração segura.</summary>
    public static class Display
    {
        const uint CDS_FULLSCREEN = 0x4; // aplica de forma temporária (não grava no registro)
        const int ENUM_CURRENT = -1;

        public static ScreenMode Current()
        {
            var dm = new Native.DEVMODE { dmSize = (ushort)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.DEVMODE)) };
            try { if (Native.EnumDisplaySettings(null, ENUM_CURRENT, ref dm)) return new ScreenMode((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency); }
            catch { }
            return new ScreenMode(0, 0, 0);
        }

        /// <summary>Resoluções suportadas, da maior para a menor (melhor taxa de atualização por resolução).</summary>
        public static List<ScreenMode> Available()
        {
            var best = new Dictionary<long, ScreenMode>();
            try
            {
                var dm = new Native.DEVMODE { dmSize = (ushort)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.DEVMODE)) };
                int i = 0;
                while (Native.EnumDisplaySettings(null, i++, ref dm))
                {
                    if (dm.dmBitsPerPel < 32) continue;
                    int w = (int)dm.dmPelsWidth, h = (int)dm.dmPelsHeight, f = (int)dm.dmDisplayFrequency;
                    if (w < 640 || h < 480) continue;
                    long key = (long)w * 100000 + h;
                    if (!best.TryGetValue(key, out var cur) || f > cur.Freq) best[key] = new ScreenMode(w, h, f);
                }
            }
            catch (Exception ex) { Log.Error("Display.Available", ex); }
            return best.Values.OrderByDescending(m => m.W).ThenByDescending(m => m.H).ToList();
        }

        const int DISP_CHANGE_SUCCESSFUL = 0;
        const uint CDS_TEST = 0x2;

        /// <summary>Modo gravado no registro (o "padrão" que o Windows restaura).</summary>
        public static ScreenMode Registry()
        {
            var dm = new Native.DEVMODE { dmSize = (ushort)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.DEVMODE)) };
            try { if (Native.EnumDisplaySettings(null, -2 /*ENUM_REGISTRY_SETTINGS*/, ref dm)) return new ScreenMode((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency); }
            catch { }
            return new ScreenMode(0, 0, 0);
        }

        /// <summary>
        /// Troca a resolução. Tenta com a melhor taxa (Hz) suportada por ESSA resolução; se o monitor recusar,
        /// tenta sem fixar a taxa. (Antes mantinha os Hz atuais, e o Windows recusava quando a resolução nova não tinha essa taxa.)
        /// </summary>
        public static bool Set(ScreenMode m) => Set(m, false);

        const uint CDS_UPDATEREGISTRY = 0x1;
        const int DISP_CHANGE_RESTART = 1;

        static Native.DEVMODE NewDevMode() =>
            new Native.DEVMODE { dmSize = (ushort)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.DEVMODE)) };

        /// <summary>permanent = igual ao QRes: grava no registro (CDS_UPDATEREGISTRY), o Windows/jogo não desfaz.</summary>
        public static bool Set(ScreenMode m, bool permanent)
        {
            try
            {
                if (m.W <= 0 || m.H <= 0) return false;
                var cur = Current();
                if (cur.W == m.W && cur.H == m.H) return true;

                var freqs = new List<int>();
                if (m.Freq > 0) freqs.Add(m.Freq);
                var avail = Available().FirstOrDefault(x => x.W == m.W && x.H == m.H);
                if (avail.Freq > 0 && !freqs.Contains(avail.Freq)) freqs.Add(avail.Freq);
                if (cur.Freq > 0 && !freqs.Contains(cur.Freq)) freqs.Add(cur.Freq);
                freqs.Add(0); // 0 = deixa o Windows escolher

                foreach (int f in freqs)
                {
                    foreach (bool withBpp in new[] { true, false })
                    {
                        var dm = NewDevMode();
                        if (!Native.EnumDisplaySettings(null, ENUM_CURRENT, ref dm)) { Log.Info("EnumDisplaySettings(atual) falhou"); return false; }
                        dm.dmSize = (ushort)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.DEVMODE));
                        dm.dmDriverExtra = 0;
                        dm.dmPelsWidth = (uint)m.W; dm.dmPelsHeight = (uint)m.H;
                        dm.dmFields = 0x80000 | 0x100000; // PELSWIDTH | PELSHEIGHT
                        if (withBpp && dm.dmBitsPerPel > 0) dm.dmFields |= 0x40000; // BITSPERPEL
                        if (f > 0) { dm.dmDisplayFrequency = (uint)f; dm.dmFields |= 0x400000; } // DISPLAYFREQUENCY

                        int t = Native.ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
                        if (t != DISP_CHANGE_SUCCESSFUL) { Log.Info($"Resolução {m} @{f}Hz recusada no teste ({t})"); continue; }

                        int r = Native.ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, permanent ? CDS_UPDATEREGISTRY : CDS_FULLSCREEN, IntPtr.Zero);
                        if (r == DISP_CHANGE_RESTART) { Log.Info($"Resolução {m}: o Windows pede reinício para aplicar"); return false; }
                        if (r != DISP_CHANGE_SUCCESSFUL) { Log.Info($"ChangeDisplaySettingsEx devolveu {r} para {m} @{f}Hz"); continue; }

                        // Confere de verdade se a tela mudou
                        var now = Current();
                        if (now.W == m.W && now.H == m.H)
                        {
                            Log.Info($"Resolução trocada para {m} @{(f > 0 ? f + "Hz" : "auto")}{(permanent ? " (gravada, como o QRes)" : "")}");
                            return true;
                        }
                        Log.Info($"Windows aceitou {m} mas a tela continua em {now}; tentando de outro jeito");
                    }
                }
                Log.Info($"Não foi possível trocar para {m}");
                return false;
            }
            catch (Exception ex) { Log.Error("Display.Set", ex); return false; }
        }

        /// <summary>Volta à resolução que o Windows tem gravada (padrão).</summary>
        public static void Restore()
        {
            try { Native.ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero); }
            catch (Exception ex) { Log.Error("Display.Restore", ex); }
        }

        /// <summary>Sugere uma resolução menor (mesma proporção) para ganhar FPS em PC fraco.</summary>
        public static ScreenMode? RecommendForFps()
        {
            var cur = Current();
            var all = Available();
            if (cur.W == 0 || all.Count == 0) return null;
            string ratio = cur.Ratio;
            // Mesma proporção, ~70% da largura atual, a maior opção abaixo disso
            var sameRatio = all.Where(m => m.Ratio == ratio && m.W < cur.W).ToList();
            var pick = sameRatio.FirstOrDefault(m => m.W <= cur.W * 0.75);
            if (pick.W == 0) pick = sameRatio.FirstOrDefault();
            if (pick.W == 0)
            {
                // sem a mesma proporção: pega 1280×720 ou a menor disponível
                pick = all.FirstOrDefault(m => m.W == 1280 && m.H == 720);
                if (pick.W == 0) pick = all.LastOrDefault();
            }
            return pick.W == 0 || (pick.W == cur.W && pick.H == cur.H) ? (ScreenMode?)null : pick;
        }
    }

    /// <summary>
    /// Troca a resolução automaticamente quando um jogo configurado abre e restaura quando ele fecha.
    /// Entende launchers: o jogo pode abrir por um .exe e rodar em outro (Roblox: RobloxPlayerLauncher/Bloxstrap →
    /// RobloxPlayerBeta). Segue os processos filhos e aprende o .exe real do jogo para as próximas vezes.
    /// </summary>
    public static class ResolutionWatcher
    {
        /// <summary>Famílias conhecidas: o primeiro nome é o processo do jogo; os outros são launchers dele.</summary>
        static readonly string[][] Families =
        {
            new[] { "robloxplayerbeta", "robloxplayerlauncher", "robloxplayer", "bloxstrap", "fishstrap", "voidstrap", "roblox" },
        };

        static string[] FamilyOf(string exe) =>
            Families.FirstOrDefault(f => f.Contains(exe, StringComparer.OrdinalIgnoreCase));

        public static string Canonical(string exe)
        {
            exe = Clean(exe);
            var f = FamilyOf(exe);
            return f != null ? f[0] : exe;
        }

        public static string DisplayName(string key)
        {
            var f = FamilyOf(key);
            if (f != null && f[0] == "robloxplayerbeta") return "Roblox";
            return key + ".exe";
        }

        // exe (minúsculo, sem .exe) -> "LARGxALT"
        public static Dictionary<string, ScreenMode> Rules()
        {
            var d = new Dictionary<string, ScreenMode>(StringComparer.OrdinalIgnoreCase);
            bool migrated = false;
            foreach (var part in (Reg.AppGet("ResRules") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=');
                if (kv.Length != 2) continue;
                var wh = kv[1].Split('x');
                if (wh.Length == 2 && int.TryParse(wh[0], out var w) && int.TryParse(wh[1], out var h))
                {
                    string key = Canonical(kv[0]);
                    if (key != kv[0].ToLowerInvariant()) migrated = true; // ex.: regra antiga "robloxplayerlauncher"
                    d[key] = new ScreenMode(w, h, 0);
                }
            }
            if (migrated) SaveRules(d);
            return d;
        }

        static void SaveRules(Dictionary<string, ScreenMode> d) =>
            Reg.AppSet("ResRules", string.Join(";", d.Select(k => $"{k.Key}={k.Value.W}x{k.Value.H}")));

        public static void SetRule(string exe, ScreenMode m)
        {
            var d = Rules(); d[Canonical(exe)] = m; SaveRules(d);
        }
        public static void RemoveRule(string exe)
        {
            string key = Canonical(exe);
            Reg.AppSet("ResOn_" + key, ""); Reg.AppSet("ResOff_" + key, "");
            var d = Rules(); d.Remove(key); SaveRules(d);
            var a = Aliases(); foreach (var k in a.Where(x => x.Value == key).Select(x => x.Key).ToList()) a.Remove(k); SaveAliases(a);
        }
        static string Clean(string exe) => System.IO.Path.GetFileNameWithoutExtension(exe ?? "").ToLowerInvariant();

        // Aprendidos: processo real do jogo -> regra (quando a regra é um launcher)
        static Dictionary<string, string> Aliases()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (Reg.AppGet("ResAlias") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=');
                if (kv.Length == 2) d[kv[0]] = kv[1];
            }
            return d;
        }
        static void SaveAliases(Dictionary<string, string> d) => Reg.AppSet("ResAlias", string.Join(";", d.Select(k => k.Key + "=" + k.Value)));

        public static IEnumerable<string> WatchNames(string key)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { key };
            var f = FamilyOf(key); if (f != null) foreach (var n in f) set.Add(n);
            foreach (var a in Aliases()) if (string.Equals(a.Value, key, StringComparison.OrdinalIgnoreCase)) set.Add(a.Key);
            return set;
        }

        public static bool Enabled { get => Reg.AppGet("ResAuto") == "1"; set => Reg.AppSet("ResAuto", value ? "1" : "0"); }

        // ── Scripts por jogo (.bat/.cmd/.exe), ex.: QRes.exe /x:640 /y:480 ──
        public static string ScriptOn(string key) => Reg.AppGet("ResOn_" + Canonical(key));
        public static string ScriptOff(string key) => Reg.AppGet("ResOff_" + Canonical(key));
        public static void SetScripts(string key, string on, string off)
        {
            key = Canonical(key);
            if (on != null) Reg.AppSet("ResOn_" + key, on);
            if (off != null) Reg.AppSet("ResOff_" + key, off);
        }

        public static bool RunScript(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                if (!System.IO.File.Exists(path)) { Log.Info("Script de resolução não encontrado: " + path); return false; }
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                var psi = ext == ".bat" || ext == ".cmd"
                    ? new ProcessStartInfo("cmd.exe", "/c \"\"" + path + "\"\"")
                    : new ProcessStartInfo(path);
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.WorkingDirectory = System.IO.Path.GetDirectoryName(path);
                using (var p = Process.Start(psi)) p?.WaitForExit(15000);
                Log.Info("Script de resolução executado: " + path);
                return true;
            }
            catch (Exception ex) { Log.Error("RunScript " + path, ex); return false; }
        }

        /// <summary>Aplica a regra do jogo agora: o .bat "ao abrir" se houver, senão troca gravando como o QRes.</summary>
        public static bool ApplyRule(string key, ScreenMode m)
        {
            string on = ScriptOn(key);
            if (!string.IsNullOrEmpty(on)) return RunScript(on);
            return Display.Set(m, true);
        }

        // ── Opções por jogo ──
        /// <summary>true = só fica na resolução do jogo enquanto ele está em primeiro plano.</summary>
        public static bool ForegroundOnly(string key) => Reg.AppGet("ResFg_" + Canonical(key)) == "1";
        public static void SetForegroundOnly(string key, bool on) => Reg.AppSet("ResFg_" + Canonical(key), on ? "1" : "0");

        /// <summary>Resolução de volta. W=0 = automático (a que estava antes do jogo; se não der, a maior do monitor).</summary>
        public static ScreenMode BackMode(string key)
        {
            var wh = (Reg.AppGet("ResBack_" + Canonical(key)) ?? "").Split('x');
            if (wh.Length == 2 && int.TryParse(wh[0], out var w) && int.TryParse(wh[1], out var h)) return new ScreenMode(w, h, 0);
            return new ScreenMode(0, 0, 0);
        }
        public static void SetBackMode(string key, ScreenMode? m) =>
            Reg.AppSet("ResBack_" + Canonical(key), m.HasValue && m.Value.W > 0 ? $"{m.Value.W}x{m.Value.H}" : "");

        /// <summary>Usa scripts .bat (true) ou a troca automática embutida (false).</summary>
        public static bool UsesScripts(string key) => !string.IsNullOrEmpty(ScriptOn(key)) || !string.IsNullOrEmpty(ScriptOff(key));

        /// <summary>Resolução "normal" para voltar: a escolhida, ou a de antes do jogo, ou a maior do monitor.</summary>
        public static ScreenMode ResolveBack(string key, ScreenMode original, ScreenMode target)
        {
            var b = key != null ? BackMode(key) : new ScreenMode(0, 0, 0);
            if (b.W > 0) return b;
            if (original.W > 0 && !(original.W == target.W && original.H == target.H)) return original;
            var all = Display.Available();
            return all.Count > 0 ? all[0] : original;
        }

        /// <summary>Volta ao normal: o .bat "ao fechar" se houver, senão grava a resolução normal.</summary>
        public static void RevertRule(string key, ScreenMode original) => RevertRule(key, original, new ScreenMode(0, 0, 0));
        public static void RevertRule(string key, ScreenMode original, ScreenMode target)
        {
            string off = key != null ? ScriptOff(key) : null;
            if (!string.IsNullOrEmpty(off)) { RunScript(off); return; }
            var back = ResolveBack(key, original, target);
            if (back.W > 0) { if (!Display.Set(back, true)) Display.Restore(); }
            else Display.Restore();
        }

        /// <summary>Se o app fechou/caiu com um jogo aberto, devolve a resolução na próxima vez que abrir.</summary>
        public static void RecoverAfterCrash()
        {
            try
            {
                string saved = Reg.AppGet("ResRestoreTo");
                if (string.IsNullOrEmpty(saved)) return;
                var parts = saved.Split('|');
                var wh = parts[0].Split('x');
                if (wh.Length != 2 || !int.TryParse(wh[0], out var w) || !int.TryParse(wh[1], out var h)) { Reg.AppSet("ResRestoreTo", ""); return; }
                string key = parts.Length > 1 ? parts[1] : null;
                if (key != null && Running(GameNames(key)).Count > 0) return; // jogo ainda aberto: o Poll cuida
                RevertRule(key, new ScreenMode(w, h, 0));
                Reg.AppSet("ResRestoreTo", "");
                Log.Info("Resolução recuperada após o app fechar com o jogo aberto");
            }
            catch (Exception ex) { Log.Error("RecoverAfterCrash", ex); }
        }

        /// <summary>Avisos para a interface (trocou, restaurou, falhou).</summary>
        public static event Action<string, bool> Notice;

        static string _activeKey;
        static ScreenMode _original, _target;
        static readonly HashSet<int> _pids = new HashSet<int>();
        static int _missing, _fails, _fgVotes;
        static bool _gameSeen, _applied;
        static DateTime _start;
        public static string ActiveExe => _activeKey;
        public static bool ActiveApplied => _applied;

        /// <summary>Processos que SÃO o jogo (não o launcher). É por eles que se sabe se o jogo fechou.</summary>
        public static HashSet<string> GameNames(string key)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { key };
            var launchers = LauncherNames(key);
            foreach (var a in Aliases())
                if (string.Equals(a.Value, key, StringComparison.OrdinalIgnoreCase) && !launchers.Contains(a.Key) && !Ignore.Contains(a.Key)) set.Add(a.Key);
            return set;
        }

        /// <summary>Launchers conhecidos do jogo (Roblox: RobloxPlayerLauncher, Bloxstrap…).</summary>
        static HashSet<string> LauncherNames(string key)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var f = FamilyOf(key); if (f != null) foreach (var n in f.Skip(1)) set.Add(n);
            return set;
        }

        static List<Process> Running(IEnumerable<string> names)
        {
            var list = new List<Process>();
            foreach (var n in names)
                try { list.AddRange(Process.GetProcessesByName(n)); } catch { }
            // Roblox da Microsoft Store roda como Windows10Universal.exe
            if (names.Contains("robloxplayerbeta", StringComparer.OrdinalIgnoreCase))
                foreach (var p in Process.GetProcessesByName("Windows10Universal"))
                {
                    try { if ((p.MainModule?.FileName ?? "").IndexOf("ROBLOX", StringComparison.OrdinalIgnoreCase) >= 0) { list.Add(p); continue; } } catch { }
                    p.Dispose();
                }
            return list;
        }

        /// <summary>Launchers que acabaram de abrir (Bloxstrap fica aberto na bandeja; só conta se abriu agora).</summary>
        static List<Process> FreshLaunchers(string key)
        {
            var list = new List<Process>();
            foreach (var p in Running(LauncherNames(key)))
            {
                bool fresh = false;
                try { fresh = (DateTime.Now - p.StartTime).TotalSeconds < 45; } catch { }
                if (fresh) list.Add(p); else p.Dispose();
            }
            return list;
        }

        static int ForegroundPid()
        {
            try { return Native.ForegroundProcessId(out _); } catch { return 0; }
        }

        /// <summary>Chamada a cada 1 s. Verifica jogo aberto/fechado e, se pedido, primeiro plano.</summary>
        public static void Poll()
        {
            if (!Enabled) { if (_activeKey != null) StopActive(); return; }
            var rules = Rules();
            if (rules.Count == 0) { if (_activeKey != null) StopActive(); return; }

            if (_activeKey != null)
            {
                if (!rules.ContainsKey(_activeKey)) { StopActive(); return; }
                _target = rules[_activeKey];
                if (!_gameSeen && (DateTime.Now - _start).TotalSeconds < 90) TrackChildren();

                var game = Running(GameNames(_activeKey));
                var gamePids = new HashSet<int>(game.Select(p => p.Id));
                foreach (var p in game) p.Dispose();
                if (gamePids.Count > 0) _gameSeen = true;

                bool alive;
                if (_gameSeen) alive = gamePids.Count > 0;                       // o jogo é quem manda: fechou o jogo, acabou
                else alive = (DateTime.Now - _start).TotalSeconds < 90 && _pids.Any(IsAlive); // ainda no launcher

                if (!alive)
                {
                    // tolerância curta (troca launcher → jogo, ou o jogo reiniciando ao entrar em outro servidor)
                    if (++_missing >= (_gameSeen ? 3 : 6)) StopActive();
                    return;
                }
                _missing = 0;

                if (ForegroundOnly(_activeKey) && _gameSeen)
                {
                    int fg = ForegroundPid();
                    bool front = gamePids.Contains(fg);
                    // 2 leituras seguidas para não piscar ao trocar de janela
                    if (front != _applied) { if (++_fgVotes >= 2) { _fgVotes = 0; if (front) Apply(true); else Revert(true); } }
                    else _fgVotes = 0;
                }
                else if (!_applied) Apply(false);
                else if (!UsesScripts(_activeKey))
                {
                    // O jogo (ou o Windows) pode ter devolvido a resolução: reaplica.
                    var cur = Display.Current();
                    if ((cur.W != _target.W || cur.H != _target.H) && _fails < 3) { if (!Display.Set(_target, true)) _fails++; }
                }
                return;
            }

            foreach (var r in rules)
            {
                var procs = Running(GameNames(r.Key));
                bool isGame = procs.Count > 0;
                if (!isGame) procs = FreshLaunchers(r.Key);
                if (procs.Count == 0) continue;
                _original = Display.Current();
                _activeKey = r.Key; _target = r.Value; _missing = 0; _fails = 0; _fgVotes = 0; _start = DateTime.Now;
                _gameSeen = isGame; _applied = false;
                _pids.Clear(); foreach (var p in procs) { _pids.Add(p.Id); p.Dispose(); }
                var back = ResolveBack(r.Key, _original, r.Value);
                if (back.W > 0) Reg.AppSet("ResRestoreTo", $"{back.W}x{back.H}|{r.Key}");
                // Em "só primeiro plano", espera o jogo aparecer na frente; senão troca já (antes da janela do jogo abrir).
                if (!ForegroundOnly(r.Key)) Apply(false);
                return;
            }
        }

        static void Apply(bool fromFocus)
        {
            bool ok = ApplyRule(_activeKey, _target);
            _applied = ok;
            if (!ok) _fails++;
            Log.Info($"Resolução do jogo {_activeKey}: {(ok ? "aplicada" : "falhou")}{(fromFocus ? " (voltou ao primeiro plano)" : "")}");
            string how = UsesScripts(_activeKey) ? "script executado (" + System.IO.Path.GetFileName(ScriptOn(_activeKey)) + ")" : $"resolução {_target}";
            Notice?.Invoke(ok ? $"{DisplayName(_activeKey)} {(fromFocus ? "em primeiro plano" : "aberto")}: {how}." :
                                $"{DisplayName(_activeKey)} aberto, mas o monitor recusou {_target}. Escolha outra resolução para ele.", ok);
        }

        static void Revert(bool fromFocus)
        {
            RevertRule(_activeKey, _original, _target);
            _applied = false;
            if (fromFocus)
            {
                Log.Info($"Resolução normal: {_activeKey} foi para segundo plano");
                Notice?.Invoke($"{DisplayName(_activeKey)} em segundo plano: resolução normal ({Display.Current()}).", true);
            }
        }

        static bool IsAlive(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) return !p.HasExited; } catch { return false; }
        }

        /// <summary>Segue processos abertos pelo launcher (filhos/netos) e aprende o nome do jogo real.</summary>
        static void TrackChildren()
        {
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, Name FROM Win32_Process"))
                {
                    var rows = s.Get().Cast<System.Management.ManagementObject>()
                        .Select(o => (pid: Convert.ToInt32(o["ProcessId"]), ppid: Convert.ToInt32(o["ParentProcessId"]), name: Clean(o["Name"]?.ToString())))
                        .ToList();
                    bool grew = true;
                    while (grew)
                    {
                        grew = false;
                        foreach (var r in rows)
                            if (!_pids.Contains(r.pid) && _pids.Contains(r.ppid) && !Ignore.Contains(r.name)) { _pids.Add(r.pid); grew = true; Learn(r.pid, r.name); }
                    }
                }
            }
            catch (Exception ex) { Log.Error("ResolutionWatcher.TrackChildren", ex); }
        }

        static readonly HashSet<string> Ignore = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "conhost", "werfault", "crashpad_handler", "robloxcrashhandler", "cmd", "powershell", "msedgewebview2", "explorer", "dllhost" };

        static void Learn(int pid, string name)
        {
            if (string.IsNullOrEmpty(name) || _activeKey == null || name == _activeKey) return;
            if (FamilyOf(_activeKey) != null) return; // jogo conhecido (Roblox): não precisa aprender nada
            try
            {
                using (var p = Process.GetProcessById(pid))
                    if (p.MainWindowHandle == IntPtr.Zero) return; // só aprende processos com janela (o jogo)
                var a = Aliases();
                if (!a.ContainsKey(name)) { a[name] = _activeKey; SaveAliases(a); Log.Info($"Resolução: aprendido que {_activeKey} abre o jogo {name}"); }
            }
            catch { }
        }

        /// <summary>Chamado ao sair do app: não deixa o PC preso na resolução do jogo.</summary>
        public static void Shutdown() { if (_activeKey != null) StopActive(); }

        static void StopActive()
        {
            string key = _activeKey;
            if (_applied || !ForegroundOnly(key ?? "")) RevertRule(key, _original, _target);
            Reg.AppSet("ResRestoreTo", "");
            Log.Info("Resolução restaurada (jogo " + key + " fechou ou app saiu)");
            Notice?.Invoke(DisplayName(key ?? "") + " fechado: resolução normal (" + Display.Current() + ").", true);
            _activeKey = null; _pids.Clear(); _applied = false; _gameSeen = false;
        }

    }
}
