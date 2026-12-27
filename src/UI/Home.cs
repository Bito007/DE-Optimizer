using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using DEOptimizer.Core;

namespace DEOptimizer.UI
{
    // ───────────────────────────── INÍCIO ─────────────────────────────
    /// <summary>Diz como o PC está e oferece uma ação principal: aplicar o nível escolhido.</summary>
    public class HomePage : Page
    {
        readonly MainForm M;
        readonly Timer _timer;
        readonly Segments _levels;
        readonly Lbl _levelInfo;
        readonly FlatBtn _apply, _verify;
        readonly Tile _ram, _disk, _cpu;
        readonly Row _health;
        Preset _sel, _reco;
        Preset? _cur; int _curDiff; bool _synced;

        public HomePage(MainForm m) : base("Lendo o seu PC…", "")
        {
            M = m;
            _reco = Recommendation.Compute(out var why);
            _sel = _reco;

            // ── Nível de otimização ──
            Section("Nível de otimização");
            var card = new Card { Height = Theme.S(162), Margin = new Padding(0, 0, 0, Theme.S(12)) };
            _levels = new Segments(Presets.Levels.Select(Presets.Name).ToArray(), Presets.Levels.Select(Presets.Tagline).ToArray())
            { Location = new Point(Theme.S(12), Theme.S(12)), AccessibleDescription = why };
            _levels.Changed += i => SelectLevel(Presets.Levels[i]);
            _levelInfo = new Lbl("", Theme.Body, Theme.Muted, false) { Location = new Point(Theme.S(16), Theme.S(118)), AutoEllipsis = true, Height = Theme.S(22) };
            _verify = new FlatBtn("Conferir");
            _verify.Click += async (s, e) => await M.VerifyNow(_cur ?? _sel);
            new ToolTip().SetToolTip(_verify, "Relê o Windows item por item e mostra o que está aplicado, o que falhou e o que espera reiniciar.");
            _apply = new FlatBtn("Aplicar", true) { Width = Theme.S(120) };
            _apply.Click += async (s, e) => await M.ApplyPreset(_sel);
            card.Controls.AddRange(new Control[] { _levels, _levelInfo, _verify, _apply });
            card.Resize += (s, e) =>
            {
                _levels.Width = card.Width - Theme.S(24);
                _apply.Location = new Point(card.Width - _apply.Width - Theme.S(12), Theme.S(111));
                _verify.Location = new Point(_apply.Left - _verify.Width - Theme.S(8), Theme.S(111));
                _levelInfo.Width = Math.Max(50, _verify.Left - Theme.S(28));
            };
            Body.Controls.Add(card);

            // ── Ações rápidas, cada uma junto do número que ela melhora ──
            Section("Ações rápidas");
            _ram = new Tile("Memória RAM", "Liberar memória", async () =>
            {
                M.SetStatus("Liberando memória…");
                double mb = await Task.Run(() => RamBooster.BoostAll());
                M.SetStatus($"{mb:0} MB de RAM liberados.", Theme.Good);
                Tick();
            });
            _disk = new Tile("Disco do Windows", "Limpar arquivos", () => M.GoTo("Limpeza rápida"));
            _cpu = new Tile("Processador", "Abrir Modo Jogo", () => M.GoTo("Modo Jogo"));
            var tiles = new Panel { Height = Theme.S(168), BackColor = Theme.Bg, Margin = new Padding(0) };
            var all = new[] { _ram, _disk, _cpu };
            tiles.Controls.AddRange(all);
            tiles.Resize += (s, e) =>
            {
                int gap = Theme.S(12), w = (tiles.Width - gap * 2) / 3;
                for (int i = 0; i < 3; i++) all[i].SetBounds(i * (w + gap), 0, i == 2 ? tiles.Width - 2 * (w + gap) : w, tiles.Height);
            };
            Body.Controls.Add(tiles);

            var see = new FlatBtn("Ver detalhes");
            see.Click += (s, e) => M.GoTo("Saúde do PC");
            _health = new Row("Saúde do PC", "Verificando discos, temperatura e driver de vídeo…", see) { Margin = new Padding(0, Theme.S(12), 0, 0) };
            Body.Controls.Add(_health);
            Health.Changed += () => { try { if (IsHandleCreated) BeginInvoke((Action)ShowHealth); } catch { } };

            _timer = new Timer { Interval = 1500 };
            _timer.Tick += (s, e) => Tick();
            _timer.Start();
            Tick();
            SelectLevel(_sel);
            M.StateChanged += OnState;
        }

        /// <summary>Estado do Windows foi (re)lido: descobre o nível real e marca na tela.</summary>
        void OnState()
        {
            if (InvokeRequired) { BeginInvoke((Action)OnState); return; }
            if (!M.StateLoaded) return;
            _cur = Presets.Detect(M.State, out _curDiff);
            // Na primeira leitura (e depois de aplicar), a seleção acompanha o nível real do PC — não o recomendado.
            if (!_synced) { _sel = _cur.Value; _synced = true; }
            else if (!M.Busy && _curDiff == 0) _sel = _cur.Value;
            SelectLevel(_sel);
            Tick();
        }

        /// <summary>Mostra o problema mais importante, ou que está tudo certo.</summary>
        void ShowHealth()
        {
            if (Health.Last == null) return;
            var worst = Health.Last.OrderByDescending(i => i.Level == HealthLevel.Bad ? 2 : i.Level == HealthLevel.Warn ? 1 : 0).FirstOrDefault();
            bool ok = worst == null || worst.Level == HealthLevel.Good || worst.Level == HealthLevel.Unknown;
            _health.TitleL.Text = ok ? "Saúde do PC: nenhum problema encontrado" : "Saúde do PC: " + worst.Title;
            _health.TitleL.ForeColor = ok ? Theme.Text : HealthPage.ColorOf(worst.Level);
            _health.DescL.Text = ok ? string.Join("  ·  ", Health.Last.Where(i => i.Level == HealthLevel.Good).Select(i => i.Id == "temp" ? i.Title : i.Id.StartsWith("disk") ? "Disco saudável" : "Driver de vídeo em dia").Distinct()) : worst.Text;
            _health.PerformLayout();
        }

        /// <summary>Deixa escolhido o nível que o assistente sugeriu.</summary>
        public void Suggest(Preset p) { _synced = true; SelectLevel(p); }

        void SelectLevel(Preset p)
        {
            _sel = p;
            for (int i = 0; i < Presets.Levels.Length; i++)
            {
                var l = Presets.Levels[i];
                bool now = _cur == l, reco = l == _reco;
                _levels.SetBadge(i, now && reco ? "Atual e recomendado" : now ? "Atual" : reco ? "Recomendado" : null, now ? Theme.Good : Theme.AccentText);
            }
            _levels.SelectedIndex = Array.IndexOf(Presets.Levels, p);

            if (!M.StateLoaded)
            {
                _levelInfo.Text = "Lendo as configurações atuais do Windows…";
                _apply.Enabled = _verify.Enabled = false;
                return;
            }
            int on = M.State.Values.Count(v => v);
            TitleL.Text = "Seu PC está no nível " + Presets.Name(_cur.Value);
            SubL.Text = $"{on} de {M.State.Count} otimizações ativas" + (_curDiff > 0 ? $", {_curDiff} {(_curDiff == 1 ? "pendente" : "pendentes")} para completar o nível" : "");

            int n = Presets.Plan(p, M.State).Count;
            bool isCur = _cur == p;
            string items = n == 1 ? "1 ajuste" : n + " ajustes";
            _levelInfo.Text = n == 0 ? "Tudo aplicado neste nível."
                : isCur ? (n == 1 ? "Falta 1 ajuste neste nível." : $"Faltam {n} ajustes neste nível.")
                : $"Mudar para {Presets.Name(p)} altera {items}. Dá para desfazer depois.";
            _levelInfo.ForeColor = n > 0 && isCur ? Theme.Warn : Theme.Muted;
            _apply.Text = n > 0 && isCur ? "Completar" : "Aplicar";
            _apply.Enabled = n > 0 && !M.Busy;
            _verify.Enabled = !M.Busy;
        }

        void Tick()
        {
            if (!Visible) return;
            var r = SysInfo.Ram();
            _ram.Set(r.pct + "%", $"{r.usedGB:0.0} de {r.totalGB:0.0} GB em uso", r.pct);
            _cpu.Set(SysInfo.CpuPct() + "%", GameBooster.Active ? "Turbinando " + (GameBooster.TargetName ?? "o jogo") : "Modo Jogo dá prioridade ao jogo", null);
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                double free = d.AvailableFreeSpace / 1073741824.0, tot = d.TotalSize / 1073741824.0;
                _disk.Set($"{free:0.#} GB livres", $"de {tot:0} GB no disco {d.Name.TrimEnd('\\')}", (int)Math.Round(100 * (tot - free) / tot));
            }
            catch { _disk.Set("—", "", 0); }
        }

        public override void OnShown() { SelectLevel(_sel); Tick(); ShowHealth(); }

        /// <summary>Um número do PC e o botão que melhora esse número.</summary>
        class Tile : Card
        {
            readonly Lbl _v, _s; readonly Meter _m; readonly FlatBtn _b;
            public Tile(string name, string action, Action onClick)
            {
                Controls.Add(new Lbl(name, Theme.Small, Theme.Muted) { Location = new Point(Theme.S(16), Theme.S(14)) });
                _v = new Lbl("—", Theme.H1, Theme.Text) { Location = new Point(Theme.S(13), Theme.S(32)) };
                _s = new Lbl("", Theme.Small, Theme.Muted, false) { Location = new Point(Theme.S(16), Theme.S(68)), Height = Theme.S(18), AutoEllipsis = true };
                _m = new Meter { Location = new Point(Theme.S(18), Theme.S(94)) };
                _b = new FlatBtn(action) { Location = new Point(Theme.S(16), Theme.S(116)) };
                _b.Click += (s, e) => onClick();
                Controls.AddRange(new Control[] { _v, _s, _m, _b });
            }
            /// <summary>pct nulo: usa o próprio valor ("19%") na barra.</summary>
            public void Set(string v, string s, int? pct) { _v.Text = v; _s.Text = s; _m.Value = pct ?? (int.TryParse(v.TrimEnd('%'), out var n) ? n : 0); }
            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e);
                if (_b == null) return;
                _s.Width = _m.Width = Math.Max(10, Width - Theme.S(34));
            }
        }
    }

    // ───────────────────────────── CONFIGURAÇÕES › GERAL ─────────────────────────────
    public class SettingsPage : Page
    {
        readonly MainForm M;
        readonly Card _compare;
        readonly Lbl[] _info;

        public SettingsPage(MainForm m) : base("Geral", "O próprio aplicativo e os dados deste computador")
        {
            M = m;
            Body.Controls.Add(new Row("Abrir sozinho ao ligar o PC",
                "Fica escondido perto do relógio e mantém RAM, navegador, Modo Jogo e resolução otimizados.", RamPage.AutoStartToggle(M)));

            var ask = new FlatBtn("Responder");
            ask.Click += (s, e) => M.RunWizard();
            Body.Controls.Add(new Row("Descobrir o nível ideal", "Três perguntas rápidas sobre como você usa o PC. Nada muda sem você confirmar.", ask));

            Section("Comparar antes e depois");
            _compare = new Card { Height = Theme.S(70), Margin = new Padding(0, 0, 0, Theme.S(12)), Padding = new Padding(Theme.S(8)) };
            Body.Controls.Add(_compare);
            BuildCompare();

            Section("Este computador");
            var keys = new[] { "Processador", "Memória", "Disco", "Sistema" };
            var card = new Card { Height = Theme.S(24 + keys.Length * 26), Margin = new Padding(0, 0, 0, Theme.S(8)) };
            _info = new Lbl[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                card.Controls.Add(new Lbl(keys[i], Theme.Body, Theme.Muted) { Location = new Point(Theme.S(14), Theme.S(14 + i * 26)) });
                _info[i] = new Lbl("…", Theme.Body, Theme.Text) { Location = new Point(Theme.S(140), Theme.S(14 + i * 26)) };
                card.Controls.Add(_info[i]);
            }
            Body.Controls.Add(card);
        }

        void LoadInfo()
        {
            Task.Run(() => new[] { Hardware.Cpu(), Hardware.Ram(), Hardware.Disk(), WinVer.Name }).ContinueWith(t =>
            {
                if (IsDisposed || t.IsFaulted || t.Result == null) return;
                try { BeginInvoke((Action)(() => { for (int i = 0; i < _info.Length && i < t.Result.Length; i++) _info[i].Text = t.Result[i]; })); } catch { }
            });
        }

        void BuildCompare()
        {
            foreach (Control c in _compare.Controls.Cast<Control>().ToList()) c.Dispose();
            _compare.Controls.Clear();
            var baseline = Snapshot.Load();
            if (baseline == null)
            {
                _compare.Height = Theme.S(70);
                _compare.Controls.Add(new Lbl("Salve um \"antes\" para comparar depois de otimizar", Theme.Bold, Theme.Text) { Location = new Point(Theme.S(16), Theme.S(14)) });
                _compare.Controls.Add(new Lbl("Guarda o estado do PC para você ver o que mudou.", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(16), Theme.S(38)) });
                var actions0 = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, BackColor = Theme.Card, WrapContents = false, Padding = new Padding(0, Theme.S(9), Theme.S(8), 0) };
                var save = new FlatBtn("Salvar \"antes\"");
                save.Click += (s, e) => { Snapshot.Capture().Save(); M.SetStatus("Estado salvo. Otimize e volte para comparar.", Theme.Good); BuildCompare(); };
                actions0.Controls.Add(save);
                _compare.Controls.Add(actions0);
                return;
            }
            _compare.Height = Theme.S(70);
            var loading = new Lbl("Comparando…", Theme.Body, Theme.Muted) { Location = new Point(Theme.S(16), Theme.S(16)) };
            _compare.Controls.Add(loading);
            Task.Run(() => Snapshot.Capture()).ContinueWith(t =>
            {
                if (IsDisposed) return;
                try { BeginInvoke((Action)(() => RenderCompare(baseline, t.Result))); } catch { }
            });
        }

        void RenderCompare(Snapshot baseline, Snapshot now)
        {
            foreach (Control c in _compare.Controls.Cast<Control>().ToList()) c.Dispose();
            _compare.Controls.Clear();
            var rows = new (string label, string before, string after, double delta, string unit, bool higherBetter)[]
            {
                ("Otimizações ativas", $"{baseline.OptsActive}", $"{now.OptsActive}", now.OptsActive - baseline.OptsActive, "", true),
                ("Na inicialização", baseline.StartupEnabled.ToString(), now.StartupEnabled.ToString(), now.StartupEnabled - baseline.StartupEnabled, "", false),
                ("Processos", baseline.Processes.ToString(), now.Processes.ToString(), now.Processes - baseline.Processes, "", false),
                ("RAM em uso", baseline.RamUsedPct + "%", now.RamUsedPct + "%", now.RamUsedPct - baseline.RamUsedPct, "%", false),
                ("Disco livre", $"{baseline.FreeDiskGB:0.#} GB", $"{now.FreeDiskGB:0.#} GB", Math.Round(now.FreeDiskGB - baseline.FreeDiskGB, 1), " GB", true),
            };
            _compare.Height = Theme.S(44 + rows.Length * 24 + 12);
            _compare.Controls.Add(new Lbl("Antes (" + baseline.When.ToString("dd/MM HH:mm") + ")  →  Agora", Theme.Bold, Theme.Text) { Location = new Point(Theme.S(16), Theme.S(12)) });
            int colL = Theme.S(16), colB = Theme.S(260), colA = Theme.S(360), colD = Theme.S(450);
            int y = Theme.S(42);
            foreach (var r in rows)
            {
                _compare.Controls.Add(new Lbl(r.label, Theme.Small, Theme.Text) { Location = new Point(colL, y) });
                _compare.Controls.Add(new Lbl(r.before, Theme.Small, Theme.Muted) { Location = new Point(colB, y) });
                _compare.Controls.Add(new Lbl(r.after, Theme.Small, Theme.Text) { Location = new Point(colA, y) });
                string arrow; Color col;
                if (Math.Abs(r.delta) < 0.05) { arrow = "="; col = Theme.Muted; }
                else { bool good = r.higherBetter ? r.delta > 0 : r.delta < 0; string num = (r.delta > 0 ? "+" : "") + (r.unit == " GB" ? r.delta.ToString("0.#") : ((int)r.delta).ToString()) + r.unit; arrow = (r.delta > 0 ? "▲ " : "▼ ") + num; col = good ? Theme.Good : Theme.Danger; }
                _compare.Controls.Add(new Lbl(arrow, Theme.Small, col) { Location = new Point(colD, y) });
                y += Theme.S(24);
            }
            var actions = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, BackColor = Theme.Card, WrapContents = false, Padding = new Padding(0, Theme.S(4), Theme.S(8), 0) };
            var refresh = new FlatBtn("Atualizar") { Margin = new Padding(0, 0, Theme.S(8), 0) };
            var clear = new FlatBtn("Limpar") { Margin = new Padding(0) };
            refresh.Click += (s, e) => BuildCompare();
            clear.Click += (s, e) => { Snapshot.Clear(); BuildCompare(); };
            actions.Controls.Add(clear); actions.Controls.Add(refresh);
            _compare.Controls.Add(actions); actions.BringToFront();
        }

        public override void OnShown() { LoadInfo(); BuildCompare(); }
    }
}
