using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using DEOptimizer.Core;

namespace DEOptimizer.UI
{
    public class MainForm : Form
    {
        public readonly Dictionary<string, bool> State = new Dictionary<string, bool>();
        public bool StateLoaded { get; private set; }
        public event Action StateChanged;
        public bool Busy { get; private set; }

        readonly Panel _side, _content, _status, _titleBar;
        readonly Lbl _statusL;
        readonly FlatBtn _restartBtn;
        RestartKind _pending = RestartKind.None;
        Timer _resTimer;
        Timer _bg, _guard, _heat, _drv;
        readonly HomePage _home;
        readonly List<(NavItem nav, Page page)> _pages = new List<(NavItem, Page)>();
        public NotifyIcon Tray;
        public bool StartInTray;
        bool _reallyExit;

        public MainForm(bool tray)
        {
            StartInTray = tray;
            using (var g = CreateGraphics()) Theme.Scale = g.DpiX / 96f;
            Text = "DE Optimizer";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.Body;
            ClientSize = new Size(Theme.S(1080), Theme.S(700));
            MinimumSize = new Size(Theme.S(900), Theme.S(600));
            DoubleBuffered = true;
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            ToolStripManager.Renderer = new DarkMenu();
            MouseEventHandler drag = (s, e) => { if (e.Button == MouseButtons.Left) { Native.ReleaseCapture(); Native.SendMessage(Handle, 0xA1, 2, 0); } };

            // Barra de título própria (só os botões; o nome já está na lateral)
            _titleBar = new Panel { Dock = DockStyle.Top, Height = Theme.S(36), BackColor = Theme.Bg };
            var close = TitleBtn("\uE8BB", "Fechar", () => Close(), Color.FromArgb(196, 43, 48));
            var min = TitleBtn("\uE921", "Minimizar", () => WindowState = FormWindowState.Minimized, null);
            close.Dock = DockStyle.Right; min.Dock = DockStyle.Right;
            _titleBar.Controls.Add(min); _titleBar.Controls.Add(close);
            _titleBar.MouseDown += drag;

            // Barra lateral
            _side = new Panel { Dock = DockStyle.Left, Width = Theme.S(204), BackColor = Theme.Side };
            var logo = new Panel { Dock = DockStyle.Top, Height = Theme.S(84), BackColor = Theme.Side };
            logo.MouseDown += drag;
            logo.Paint += (s, e) =>
            {
                var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var r = new Rectangle(Theme.S(18), Theme.S(22), Theme.S(34), Theme.S(34));
                using (var p = Theme.Round(r, Theme.S(8))) using (var b = new SolidBrush(Theme.Accent)) g.FillPath(b, p);
                TextRenderer.DrawText(g, "DE", Theme.Bold, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, "Optimizer", Theme.H2, new Rectangle(Theme.S(60), r.Y, Theme.S(140), r.Height), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            };
            _side.Controls.Add(logo);

            // Área de conteúdo + status
            _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            _status = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(46), BackColor = Theme.Bg };
            _statusL = new Lbl("Lendo as configurações atuais do Windows…", Theme.Small, Theme.Muted, false) { Location = new Point(Theme.S(28), Theme.S(14)), Height = Theme.S(20), AutoEllipsis = true };
            _restartBtn = new FlatBtn("Reiniciar agora", true) { Anchor = AnchorStyles.Right | AnchorStyles.Top };
            _restartBtn.Click += (s, e) => DoRestart();
            _status.Controls.Add(_statusL);
            _status.Resize += (s, e) => PlaceStatus();

            Controls.Add(_content); Controls.Add(_status); Controls.Add(_titleBar); Controls.Add(_side);

            var ver = new Lbl("v2.7  ·  Windows " + (WinVer.IsWin11 ? "11" : "10"), Theme.Small, Color.FromArgb(120, 125, 135), false)
            { Dock = DockStyle.Bottom, Padding = new Padding(Theme.S(18), 0, 0, 0), Height = Theme.S(32) };

            AddPage("\uE80F", "Início", _home = new HomePage(this));
            AddPage("\uE74D", "Limpeza", new Hub("Limpeza",
                ("Limpeza rápida", new CleanPage(this)), ("Arquivos", new FilesPage(this)), ("Programas", new ProgramsPage(this))));
            AddPage("\uE964", "Memória", new Hub("Memória",
                ("Memória RAM", new RamPage(this)), ("Navegadores", new BrowserPage(this)), ("Segundo plano", new BackgroundPage(this))));
            AddPage("\uE7FC", "Jogos", new Hub("Jogos",
                ("Modo Jogo", new GamePage(this)), ("Resolução", new ResolutionPage(this)), ("Internet", new NetPage(this))));
            AddPage("\uE945", "Ajustes", new Hub("Ajustes",
                ("Desempenho", new TweakPage(this, Category.Desempenho, "Energia, processador e placa de vídeo")),
                ("Interface", new TweakPage(this, Category.Interface, "Barra de tarefas e visual do Windows")),
                ("Serviços", new TweakPage(this, Category.Servicos, "O que roda em segundo plano")),
                ("Privacidade", new TweakPage(this, Category.Privacidade, "Telemetria e coleta de dados")),
                ("Inicialização", new StartupPage(this))));
            AddPage("\uE713", "Configurações", new Hub("Configurações",
                ("Geral", new SettingsPage(this)), ("Saúde do PC", new HealthPage(this)), ("Drivers", new DriversPage(this)), ("Antivírus", new GuardPage(this))), true);
            _side.Controls.Add(ver); ver.SendToBack();

            Select(0);
            SetupTray();

            // Monitor em segundo plano: troca de resolução por jogo
            try { ResolutionWatcher.RecoverAfterCrash(); } catch { }
            _resTimer = new Timer { Interval = 1000 };
            _resTimer.Tick += (s, e) => { try { ResolutionWatcher.Poll(); } catch (Exception ex) { Log.Error("ResolutionWatcher.Poll", ex); } };
            _resTimer.Start();
            Application.ApplicationExit += (s, e) => { try { ResolutionWatcher.Shutdown(); } catch { } };
            ResolutionWatcher.Notice += (msg, ok) =>
            {
                SetStatus(msg, ok ? Theme.Good : Theme.Warn);
                try { if (!Visible && Tray != null) Tray.ShowBalloonTip(2500, "DE Optimizer", msg, ok ? ToolTipIcon.Info : ToolTipIcon.Warning); } catch { }
            };
            _bg = new Timer { Interval = 3000 };
            _bg.Tick += (s, e) => { try { GameBooster.AutoPoll(); } catch { } try { BrowserOptimizer.Poll(); } catch { } };
            _bg.Start();
            // Programas encerrados "para sempre": se voltarem escondidos, encerra de novo
            _guard = new Timer { Interval = 10000 };
            _guard.Tick += (s, e) => { if (Background.Any) Task.Run(() => Background.Poll()); };
            _guard.Start();
            Health.HeatWarning += msg => { try { BeginInvoke((Action)(() => Balloon("O PC está muito quente", msg, "Saúde do PC"))); } catch { } };
            _heat = new Timer { Interval = 30000 };
            _heat.Tick += (s, e) => Task.Run(() => { try { Health.PollHeat(); } catch (Exception ex) { Log.Error("Health.PollHeat", ex); } });
            _heat.Start();
            _drv = new Timer { Interval = 6 * 3600 * 1000 };
            _drv.Tick += async (s, e) => await CheckDrivers();
            _drv.Start();
            if (Reg.AppGet("Overlay") == "1") { try { OverlayForm.Toggle(true); OverlayForm.Instance?.Relayout(); } catch { } }
            Load += async (s, e) =>
            {
                int dark = 1; try { Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4); } catch { }
                var pg = Environment.GetEnvironmentVariable("DEOPT_PAGE");
                if (int.TryParse(pg, out var pi) && pi >= 0 && pi < _pages.Count) Select(pi); else if (!string.IsNullOrEmpty(pg)) GoTo(pg);
                await Task.Run(() => AutoStart.EnsureAndRepair());
                await RefreshState();
                if (Visible) await FirstRun();
                await Task.Run(() => Health.Check());
                WarnDisk();
                await CheckDrivers();
            };
        }

        bool _firstRunDone;
        /// <summary>Boas-vindas: as 3 perguntas (só para quem ainda não aplicou um nível) e depois o aviso do antivírus.</summary>
        async Task FirstRun()
        {
            if (_firstRunDone) return;
            _firstRunDone = true;
            bool chose = Wizard.ShouldShow && RunWizard();
            await CheckDefenderFirstRun();
            if (chose) Select(0);
        }

        /// <summary>Abre o assistente e leva o nível sugerido para o Início. Não aplica nada.</summary>
        public bool RunWizard()
        {
            using (var d = new WizardDialog(Recommendation.Compute(out _)))
            {
                var r = d.ShowDialog(this);
                Wizard.Done();
                if (r != DialogResult.OK) return false;
                Select(0);
                _home.Suggest(d.Result);
                SetStatus("Nível sugerido: " + Presets.Name(d.Result) + ". Clique em Aplicar para continuar.");
                return true;
            }
        }

        string _balloonPage;
        /// <summary>Aviso perto do relógio; clicar nele abre a tela indicada.</summary>
        void Balloon(string title, string text, string page, ToolTipIcon icon = ToolTipIcon.Warning)
        {
            _balloonPage = page;
            Tray.ShowBalloonTip(8000, title, text, icon);
        }

        /// <summary>Disco com sinal de falha: avisa uma vez por dia.</summary>
        void WarnDisk()
        {
            var bad = Health.Last?.FirstOrDefault(i => i.Id.StartsWith("disk") && (i.Level == HealthLevel.Bad || i.Level == HealthLevel.Warn));
            string today = DateTime.Today.ToString("yyyy-MM-dd");
            if (bad == null || Reg.AppGet("DiskWarned") == today) return;
            Reg.AppSet("DiskWarned", today);
            Balloon("Problema no disco", bad.Title + ". " + bad.Text + ".", "Saúde do PC");
        }

        /// <summary>Uma vez por semana procura drivers novos e avisa. Instalar é sempre com a confirmação do usuário.</summary>
        async Task CheckDrivers()
        {
            if (Busy || GameBooster.Active) return;
            int n = await Task.Run(() => Drivers.AutoCheck());
            if (n > 0) Balloon(n == 1 ? "1 driver para atualizar" : n + " drivers para atualizar", "Clique para ver a lista. Nada é instalado sem a sua confirmação.", "Drivers", ToolTipIcon.Info);
        }

        /// <summary>Pede a confirmação, cria o ponto de restauração e instala os drivers escolhidos.</summary>
        public bool InstallingDrivers { get; private set; }
        public async Task InstallDrivers(List<DriverUpdate> chosen)
        {
            if (Busy || chosen.Count == 0) return;
            if (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline)
            {
                MessageBox.Show(this, "Ligue o carregador antes de atualizar os drivers. Se a bateria acabar no meio, o aparelho pode parar de funcionar.", "Atualizar drivers", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string list = string.Join("\n", chosen.Select(d => "• " + d.Name));
            if (MessageBox.Show(this, (chosen.Count == 1 ? "Atualizar este driver?" : "Atualizar estes " + chosen.Count + " drivers?") + "\n\n" + list +
                    "\n\nAntes, o app cria um ponto de restauração do Windows. Durante a instalação, a tela pode piscar e o som ou a internet podem parar por alguns segundos.",
                    "Atualizar drivers", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { SetStatus("Cancelado. Nenhum driver foi alterado."); return; }
            Busy = true; StateChanged?.Invoke();
            Drivers.InstallResult r;
            try
            {
                SetStatus("Criando ponto de restauração (pode levar 1 minuto)…");
                if (!await Task.Run(() => RestorePoint.Create()) && MessageBox.Show(this, "Não foi possível criar o ponto de restauração. Sem ele, fica mais difícil desfazer se um driver der problema.\n\nContinuar mesmo assim?",
                        "Atualizar drivers", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                { SetStatus("Cancelado. Nenhum driver foi alterado."); return; }
                InstallingDrivers = true;
                r = await Task.Run(() => Drivers.Install(chosen, (i, n, text) => SetStatus($"Driver {i} de {n}: {text}…")));
                if (r.Reboot) NeedRestart(RestartKind.Reboot);
            }
            catch (Exception ex) { Log.Error("InstallDrivers", ex); SetStatus("Não deu para atualizar os drivers. O detalhe ficou no log.", Theme.Danger); return; }
            finally { InstallingDrivers = false; Busy = false; StateChanged?.Invoke(); }
            string end = (r.Ok.Count == 1 ? "1 driver atualizado." : r.Ok.Count + " drivers atualizados.") + (r.Reboot ? " Reinicie o PC para terminar." : "");
            if (r.Failed.Count > 0)
                MessageBox.Show(this, end + "\n\nNão deu certo:\n" + string.Join("\n", r.Failed.Select(f => "• " + f)), "Atualizar drivers", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            SetStatus(end + (r.Failed.Count > 0 ? $" {r.Failed.Count} não deram certo." : ""), r.Failed.Count > 0 ? Theme.Warn : Theme.Good);
            Reg.AppSet("DriverCheck", "");
        }

        async Task CheckDefenderFirstRun()
        {
            // Mostra a tela Antivírus uma vez, se o Defender estiver ativo e a pasta ainda não estiver excluída.
            if (Reg.AppGet("DefenderPrompted") == "1") return;
            bool offer = await Task.Run(() => Defender.IsActive() && !Defender.IsExcluded());
            Reg.AppSet("DefenderPrompted", "1");
            if (!offer) return;
            MessageBox.Show(this,
                "O antivírus do Windows (Defender) pode bloquear o DE Optimizer por engano, por ele ser um app novo e sem assinatura digital.\n\n" +
                "Na próxima tela há um passo a passo de 1 minuto para liberar a pasta do app na Segurança do Windows.",
                "Proteção do Windows", MessageBoxButtons.OK, MessageBoxIcon.Information);
            GoTo("Antivírus");
        }

        Control TitleBtn(string glyph, string name, Action a, Color? hover)
        {
            var b = new Label
            {
                Text = glyph, AccessibleName = name, Font = Theme.IconSmall, ForeColor = Theme.Muted, BackColor = Theme.Bg,
                Width = Theme.S(46), TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand
            };
            b.MouseEnter += (s, e) => { b.BackColor = hover ?? Theme.Card; b.ForeColor = Color.White; };
            b.MouseLeave += (s, e) => { b.BackColor = Theme.Bg; b.ForeColor = Theme.Muted; };
            b.Click += (s, e) => a();
            return b;
        }

        void AddPage(string glyph, string text, Page page, bool bottom = false)
        {
            var n = new NavItem(glyph, text) { Dock = bottom ? DockStyle.Bottom : DockStyle.Top };
            int idx = _pages.Count;
            n.Click += (s, e) => Select(idx);
            _side.Controls.Add(n);
            n.BringToFront();
            _pages.Add((n, page));
        }

        public void Select(int i)
        {
            for (int k = 0; k < _pages.Count; k++) _pages[k].nav.Selected = k == i;
            _content.SuspendLayout();
            _content.Controls.Clear();
            _content.Controls.Add(_pages[i].page);
            _content.ResumeLayout();
            _pages[i].page.OnShown();
        }

        /// <summary>Em que área do menu fica cada aba.</summary>
        static readonly Dictionary<string, string> AreaOf = new Dictionary<string, string>
        {
            { "Limpeza rápida", "Limpeza" }, { "Arquivos", "Limpeza" }, { "Programas", "Limpeza" },
            { "Memória RAM", "Memória" }, { "Navegadores", "Memória" }, { "Segundo plano", "Memória" },
            { "Modo Jogo", "Jogos" }, { "Resolução", "Jogos" }, { "Internet", "Jogos" },
            { "Desempenho", "Ajustes" }, { "Interface", "Ajustes" }, { "Serviços", "Ajustes" }, { "Privacidade", "Ajustes" }, { "Inicialização", "Ajustes" },
            { "Geral", "Configurações" }, { "Saúde do PC", "Configurações" }, { "Drivers", "Configurações" }, { "Antivírus", "Configurações" },
        };

        /// <summary>Abre uma área ou uma aba pelo nome.</summary>
        public void GoTo(string name)
        {
            string area = AreaOf.TryGetValue(name, out var a) ? a : name;
            int i = _pages.FindIndex(p => p.nav.Text == area);
            if (i < 0) return;
            _pages[i].page.Open(name);
            Select(i);
        }

        // ───────────── Estado ─────────────
        public async Task RefreshState()
        {
            SetStatus("Lendo as configurações atuais do Windows…");
            var tweaks = Catalog.Available.ToList();
            var res = await Task.Run(() =>
            {
                var d = new Dictionary<string, bool>();
                foreach (var t in tweaks) d[t.Id] = t.SafeCheck();
                return d;
            });
            State.Clear();
            foreach (var kv in res) State[kv.Key] = kv.Value;
            StateLoaded = true;
            StateChanged?.Invoke();
            int on = State.Values.Count(v => v);
            SetStatus($"Pronto. {on} de {State.Count} otimizações estão ativas neste PC.");
        }

        public async Task<bool> SetTweak(Tweak t, bool on)
        {
            if (Busy) return false;
            Busy = true;
            SetStatus((on ? "Aplicando: " : "Revertendo: ") + t.Title + "…");
            bool ok = await Task.Run(() => t.Set(on));
            if (ok && t.Restart == RestartKind.Reboot) Verify.MarkPendingReboot(t.Id);
            bool now = await Task.Run(() => t.SafeCheck());
            State[t.Id] = now;
            Busy = false;
            if (ok && now == on)
            {
                SetStatus((on ? "Ativado: " : "Restaurado ao padrão: ") + t.Title);
                NeedRestart(t.Restart);
            }
            else SetStatus("Não foi possível confirmar a mudança em \"" + t.Title + "\". Veja o log para detalhes.", Theme.Warn);
            StateChanged?.Invoke();
            return now == on;
        }

        public async Task ApplyPreset(Preset p)
        {
            if (Busy || !StateLoaded) return;
            var plan = Presets.Plan(p, State);
            if (plan.Count == 0) { SetStatus("O PC já está no modo " + Presets.Name(p) + ". Nada a mudar."); return; }

            var dlg = new ConfirmDialog(p, plan);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            Busy = true;
            StateChanged?.Invoke();
            if (dlg.CreateRestore)
            {
                SetStatus("Criando ponto de restauração (pode levar 1 minuto)…");
                bool rp = await Task.Run(() => RestorePoint.Create());
                if (!rp && MessageBox.Show(this, "Não foi possível criar o ponto de restauração (a Restauração do Sistema pode estar desativada).\n\nContinuar mesmo assim?",
                        "DE Optimizer", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                { Busy = false; StateChanged?.Invoke(); SetStatus("Cancelado."); return; }
            }
            var rk = await Task.Run(() => Presets.Run(plan, (i, n, name) =>
                BeginInvoke((Action)(() => SetStatus($"Modo {Presets.Name(p)}: {i}/{n}  {name}")))));
            Busy = false;
            Reg.AppSet("LastPreset", p.ToString());
            await RefreshState();
            NeedRestart(rk);
            // Confere item por item se o Windows aceitou cada mudança.
            int failed = plan.Count(x => !(State.TryGetValue(x.t.Id, out var st) && st == x.on));
            if (failed == 0)
                SetStatus($"Modo {Presets.Name(p)} aplicado e conferido: {plan.Count} de {plan.Count} mudanças confirmadas no Windows.", Theme.Good);
            else
            {
                SetStatus($"Modo {Presets.Name(p)}: {plan.Count - failed} de {plan.Count} confirmadas, {failed} não aplicaram. Veja a verificação.", Theme.Warn);
                await VerifyNow(p, false);
            }
        }

        /// <summary>Relê o Windows e mostra, item por item, o que está aplicado.</summary>
        public async Task VerifyNow(Preset target, bool reread = true)
        {
            if (Busy) return;
            if (reread) await RefreshState();
            SetStatus("Conferindo cada otimização no Windows…");
            var items = await Task.Run(() => Verify.Run(target));
            int ok = items.Count(i => i.Status == VerifyStatus.Ok), pend = items.Count(i => i.Status == VerifyStatus.Pending),
                bad = items.Count(i => i.Status == VerifyStatus.Failed);
            SetStatus($"Verificação do modo {Presets.Name(target)}: {ok + pend} certas" + (pend > 0 ? $" ({pend} esperam reiniciar)" : "") + (bad > 0 ? $", {bad} com problema." : ". Tudo certo."),
                bad > 0 ? Theme.Warn : Theme.Good);
            var dlg = new VerifyDialog(target, items);
            var r = dlg.ShowDialog(this);
            if (r == DialogResult.Retry)
            {
                var plan = items.Where(i => i.Status == VerifyStatus.Failed && i.Expected.HasValue).Select(i => (i.T, i.Expected.Value)).ToList();
                if (plan.Count == 0) return;
                Busy = true; StateChanged?.Invoke();
                var rk = await Task.Run(() => Presets.Run(plan, (i, n, name) => BeginInvoke((Action)(() => SetStatus($"Reaplicando {i}/{n}  {name}")))));
                Busy = false;
                await RefreshState();
                NeedRestart(rk);
                int still = plan.Count(x => !(State.TryGetValue(x.Item1.Id, out var st) && st == x.Item2));
                if (still == 0) SetStatus($"Reaplicado: as {plan.Count} otimizações agora estão confirmadas.", Theme.Good);
                else SetStatus($"{still} item(ns) continuam sem aplicar — o Windows (ou antivírus/política) está bloqueando. Detalhes no log.", Theme.Warn);
            }
            else if (r == DialogResult.Yes) { _pending = RestartKind.Reboot; DoRestart(); }
        }

        public void SetStatus(string s, Color? c = null)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => SetStatus(s, c))); return; }
            _statusL.Text = s; _statusL.ForeColor = c ?? Theme.Muted;
        }

        public void NeedRestart(RestartKind k)
        {
            if (k <= _pending) return;
            _pending = k;
            _restartBtn.Text = k == RestartKind.Reboot ? "Reiniciar o PC" : "Reiniciar Explorer";
            _restartBtn.FitWidth();
            if (!_status.Controls.Contains(_restartBtn)) _status.Controls.Add(_restartBtn);
            _restartBtn.BringToFront();
            PlaceStatus();
        }

        void PlaceStatus()
        {
            _restartBtn.Location = new Point(_status.Width - _restartBtn.Width - Theme.S(32), Theme.S(4));
            _statusL.Width = Math.Max(50, (_status.Controls.Contains(_restartBtn) ? _restartBtn.Left : _status.Width) - Theme.S(44));
        }

        void DoRestart()
        {
            if (_pending == RestartKind.Reboot)
            {
                if (MessageBox.Show(this, "Salve seus arquivos. O PC será reiniciado em 5 segundos.", "Reiniciar", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK)
                    Shell.Reboot();
            }
            else
            {
                Shell.RestartExplorer();
                _pending = RestartKind.None; _status.Controls.Remove(_restartBtn); PlaceStatus();
                SetStatus("Explorer reiniciado.", Theme.Good);
            }
        }

        // ───────────── Bandeja ─────────────
        void SetupTray()
        {
            Tray = new NotifyIcon { Text = "DE Optimizer", Icon = Icon ?? SystemIcons.Application, Visible = true };
            var m = new ContextMenuStrip();
            m.Items.Add("Abrir", null, (s, e) => ShowFromTray());
            m.Items.Add("Liberar memória RAM", null, async (s, e) =>
            {
                double mb = await Task.Run(() => RamBooster.BoostAll());
                Tray.ShowBalloonTip(2500, "DE Optimizer", $"{mb:0} MB de RAM liberados.", ToolTipIcon.Info);
            });
            var fpsItem = new ToolStripMenuItem("Mostrar FPS");
            fpsItem.Click += (s, e) =>
            {
                if (OverlayForm.Visible2 && OverlayForm.ShowFps) OverlayForm.Toggle(false);
                else OverlayForm.ShowWithFps();
            };
            m.Items.Add(fpsItem);
            m.Opening += (s, e) => fpsItem.Checked = OverlayForm.Visible2 && OverlayForm.ShowFps;
            var bootItem = new ToolStripMenuItem("Abrir com o Windows");
            bootItem.Click += async (s, e) =>
            {
                bool want = !bootItem.Checked;
                bool ok = await Task.Run(() => AutoStart.Set(want));
                Tray.ShowBalloonTip(2500, "DE Optimizer", ok
                    ? (want ? "Vou abrir sozinho na bandeja quando o PC ligar." : "Não abro mais com o Windows.")
                    : "Não foi possível alterar a inicialização automática.", ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
            };
            m.Items.Add(bootItem);
            m.Opening += (s, e) => bootItem.Checked = Reg.AppGet("AutoStart") == "1";
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Sair", null, (s, e) => { _reallyExit = true; Close(); });
            Tray.ContextMenuStrip = m;
            Tray.DoubleClick += (s, e) => ShowFromTray();
            Tray.BalloonTipClicked += (s, e) => { if (_balloonPage == null) return; ShowFromTray(); GoTo(_balloonPage); _balloonPage = null; };
            Tray.BalloonTipClosed += (s, e) => _balloonPage = null;
        }

        async void ShowFromTray()
        {
            Show(); WindowState = FormWindowState.Normal; ShowInTaskbar = true; Activate();
            if (StateLoaded) try { await FirstRun(); } catch (Exception ex) { Log.Error("FirstRun", ex); }
        }

        protected override void SetVisibleCore(bool value)
        {
            if (StartInTray && !IsHandleCreated) { CreateHandle(); value = false; StartInTray = false; OnLoad(EventArgs.Empty); }
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            bool background = RamPage.AutoActive || GameBooster.Active || OverlayForm.Visible2 || ResolutionWatcher.Enabled || BrowserOptimizer.Enabled || Background.Any || Health.HeatAlert || Drivers.Auto;
            if (!_reallyExit && background && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; Hide();
                Tray.ShowBalloonTip(2500, "DE Optimizer", "Continuo aqui na bandeja, cuidando do PC. Para fechar de vez, clique com o botão direito no ícone e escolha Sair.", ToolTipIcon.Info);
                return;
            }
            if (InstallingDrivers && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; _reallyExit = false;
                MessageBox.Show(this, "Espere os drivers terminarem de instalar para fechar o app.", "Atualizar drivers", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            GameBooster.EndBoost();
            try { BrowserOptimizer.RestoreAll(); } catch { }
            try { ResolutionWatcher.Shutdown(); } catch { }
            FpsMeter.Stop();
            try { if (OverlayForm.Visible2) OverlayForm.Instance.Close(); } catch { }
            Tray.Visible = false;
            base.OnFormClosing(e);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.Style |= 0x20000 /*WS_MINIMIZEBOX*/; cp.ClassStyle |= 0x20000 /*CS_DROPSHADOW*/; return cp; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    /// <summary>Confirmação de preset com a lista do que vai mudar.</summary>
    public class ConfirmDialog : Form
    {
        public bool CreateRestore => _rp.On;
        readonly Toggle _rp;

        public ConfirmDialog(Preset p, List<(Tweak t, bool on)> plan)
        {
            Text = "Confirmar"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Card; ForeColor = Theme.Text; ClientSize = new Size(Theme.S(520), Theme.S(470)); ShowInTaskbar = false;
            Paint += (s, e) => { using (var pen = new Pen(Theme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1); };

            var title = new Lbl("Aplicar modo " + Presets.Name(p) + "?", Theme.H2, Theme.Text) { Location = new Point(Theme.S(24), Theme.S(20)) };
            var sub = new Lbl($"{plan.Count(x => x.on)} otimizações serão ativadas e {plan.Count(x => !x.on)} voltarão ao padrão do Windows.",
                Theme.Small, Theme.Muted) { Location = new Point(Theme.S(24), Theme.S(50)) };

            var list = new ListBox
            {
                Location = new Point(Theme.S(24), Theme.S(80)), Size = new Size(Theme.S(472), Theme.S(250)),
                BackColor = Theme.Bg, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = Theme.Small,
                IntegralHeight = false, SelectionMode = SelectionMode.None
            };
            list.HandleCreated += (s, e) => { try { Native.SetWindowTheme(list.Handle, "DarkMode_Explorer", null); } catch { } };
            foreach (var (t, on) in plan) list.Items.Add((on ? "  ✓  " : "  ↺  ") + t.Title + (t.Warning != null ? "   ⚠" : ""));

            _rp = new Toggle { On = true, Busy = false, Location = new Point(Theme.S(24), Theme.S(348)) };
            var rpl = new Lbl("Criar ponto de restauração antes (recomendado)", Theme.Body, Theme.Text) { Location = new Point(Theme.S(80), Theme.S(350)) };

            bool warn = plan.Any(x => x.on && x.t.Warning != null);
            var wl = new Lbl(warn ? "⚠ Os itens marcados desativam recursos ou proteções (impressora, Xbox, OneDrive, Spectre, Hyper-V…). Revise em Ajustes." : "",
                Theme.Small, Theme.Warn, false) { Location = new Point(Theme.S(24), Theme.S(384)), Size = new Size(Theme.S(472), Theme.S(34)) };

            var ok = new FlatBtn("Aplicar", true) { Location = new Point(Theme.S(380), Theme.S(418)) };
            ok.Width = Theme.S(116);
            var cancel = new FlatBtn("Cancelar") { Location = new Point(Theme.S(256), Theme.S(418)) };
            cancel.Width = Theme.S(116);
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.AddRange(new Control[] { title, sub, list, _rp, rpl, wl, ok, cancel });
        }
    }

    /// <summary>Resultado da verificação: cada otimização, o estado real lido do Windows e como conferir à mão.</summary>
    public class VerifyDialog : Form
    {
        public VerifyDialog(Preset target, List<VerifyItem> items)
        {
            Text = "Verificação"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Card; ForeColor = Theme.Text; ClientSize = new Size(Theme.S(860), Theme.S(580)); ShowInTaskbar = false;
            Paint += (s, e) => { using (var pen = new Pen(Theme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1); };

            int ok = items.Count(i => i.Status == VerifyStatus.Ok), pend = items.Count(i => i.Status == VerifyStatus.Pending),
                bad = items.Count(i => i.Status == VerifyStatus.Failed), off = items.Count(i => i.Status == VerifyStatus.Off);
            var title = new Lbl("Verificação — modo " + Presets.Name(target), Theme.H2, Theme.Text) { Location = new Point(Theme.S(24), Theme.S(18)) };
            string sum = bad == 0 ? $"Tudo certo: {ok + pend} otimizações confirmadas lendo o Windows agora" + (pend > 0 ? $" ({pend} só fazem efeito depois de reiniciar)." : ".")
                                  : $"{bad} item(ns) não estão como o modo pede. {ok + pend} confirmadas" + (pend > 0 ? $", {pend} esperam reiniciar." : ".");
            var sub = new Lbl(sum + (off > 0 ? $"  {off} ficam no padrão do Windows neste modo." : ""), Theme.Small, bad > 0 ? Theme.Warn : Theme.Good, false)
            { Location = new Point(Theme.S(24), Theme.S(50)), Size = new Size(Theme.S(812), Theme.S(20)), AutoEllipsis = true };

            var list = new DarkList { Location = new Point(Theme.S(24), Theme.S(80)), Size = new Size(Theme.S(812), Theme.S(380)), Font = Theme.Small };
            list.Columns.Add("Situação", Theme.S(170));
            list.Columns.Add("Otimização", Theme.S(260));
            list.Columns.Add("Como conferir você mesmo", Theme.S(370));
            foreach (var i in items.OrderBy(x => x.Status == VerifyStatus.Failed ? 0 : x.Status == VerifyStatus.Pending ? 1 : x.Status == VerifyStatus.Ok ? 2 : 3).ThenBy(x => x.T.Cat))
            {
                var it = new ListViewItem(new[] { Verify.StatusText(i), i.T.Title, i.How });
                it.ForeColor = i.Status == VerifyStatus.Failed ? Theme.Danger : i.Status == VerifyStatus.Pending ? Theme.Warn : i.Status == VerifyStatus.Ok ? Theme.Good : Theme.Muted;
                it.ToolTipText = i.T.Desc;
                list.Items.Add(it);
            }
            list.ShowItemToolTips = true;
            Shown += (s, e) => list.FitColumns(0, 1, 1.4f); // só aqui a barra de rolagem já conta na largura

            var tip = new Lbl("Para medir o ganho real: em Configurações, use \"Salvar antes\" e compare depois; no Modo Jogo, ligue o overlay e anote o FPS do mesmo jogo e cenário antes e depois.",
                Theme.Small, Theme.Muted, false) { Location = new Point(Theme.S(24), Theme.S(470)), Size = new Size(Theme.S(812), Theme.S(36)) };

            int by = Theme.S(526);
            var close = new FlatBtn("Fechar") { Location = new Point(Theme.S(24), by) };
            close.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            var save = new FlatBtn("Salvar relatório");
            save.Location = new Point(close.Right + Theme.S(8), by);
            save.Click += (s, e) =>
            {
                try
                {
                    string path = Verify.SaveReport(items, target, null);
                    System.Diagnostics.Process.Start("notepad.exe", "\"" + path + "\"");
                }
                catch (Exception ex) { MessageBox.Show(this, "Não deu para salvar o relatório: " + ex.Message, "DE Optimizer"); }
            };
            Controls.AddRange(new Control[] { title, sub, list, tip, close, save });

            int right = Theme.S(836);
            if (bad > 0)
            {
                var retry = new FlatBtn("Reaplicar o que falhou", true);
                retry.Location = new Point(right - retry.Width, by); right = retry.Left - Theme.S(8);
                retry.Click += (s, e) => { DialogResult = DialogResult.Retry; Close(); };
                Controls.Add(retry);
            }
            if (pend > 0)
            {
                var reboot = new FlatBtn("Reiniciar o PC", bad == 0);
                reboot.Location = new Point(right - reboot.Width, by);
                reboot.Click += (s, e) => { DialogResult = DialogResult.Yes; Close(); };
                Controls.Add(reboot);
            }
        }
    }
}
