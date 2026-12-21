using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using DEOptimizer.Core;

namespace DEOptimizer.UI
{
    // ───────────────────────────── INÍCIO ─────────────────────────────
    public class HomePage : Page
    {
        readonly MainForm M;
        readonly Timer _timer;
        readonly FlatBtn[] _levelBtns = new FlatBtn[5];
        readonly Lbl _levelInfo;
        Lbl _verInfo;
        readonly FlatBtn _apply;
        Card _compare, _infoCard;
        Lbl[] _info;
        string[] _infoKeys;
        Preset _sel, _reco;
        Preset? _cur; int _curDiff; bool _synced;

        public HomePage(MainForm m) : base("Início", "")
        {
            M = m;
            _reco = Recommendation.Compute(out _);
            _sel = _reco;

            // ── Acesso rápido ──
            Section("Acesso rápido");
            var quick = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Height = Theme.S(96), BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, Theme.S(6)) };
            for (int i = 0; i < 4; i++) quick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            quick.Controls.Add(QuickCard("", "Otimizar", "modo recomendado", async () => await M.ApplyPreset(_reco), true), 0, 0);
            quick.Controls.Add(QuickCard("", "Limpar", "liberar espaço", () => M.GoTo("Limpeza")), 1, 0);
            quick.Controls.Add(QuickCard("", "Liberar RAM", "memória agora", async () =>
            {
                M.SetStatus("Liberando memória…");
                double mb = await Task.Run(() => RamBooster.BoostAll());
                M.SetStatus($"{mb:0} MB de RAM liberados.", Theme.Good);
            }), 2, 0);
            quick.Controls.Add(QuickCard("", "Modo Jogo", "turbinar jogo", () => M.GoTo("Modo Jogo")), 3, 0);
            Body.Controls.Add(quick);
            Body.Controls.Add(new Row("Abrir sozinho ao ligar o PC",
                "Inicia escondido na bandeja do relógio (20 s após o logon) e mantém RAM, navegador, Modo Jogo e resolução otimizados sem você abrir nada.",
                RamPage.AutoStartToggle(M)));

            // ── Nível de otimização (5 níveis) ──
            Section("Nível de otimização");
            var level = new Card { Height = Theme.S(118), Margin = new Padding(0, 0, 0, Theme.S(6)) };
            var pills = new TableLayoutPanel { Location = new Point(Theme.S(14), Theme.S(14)), Height = Theme.S(46), ColumnCount = 5, RowCount = 1, BackColor = Theme.Card };
            for (int i = 0; i < 5; i++) pills.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            for (int i = 0; i < 5; i++)
            {
                var p = Presets.Levels[i];
                var b = new FlatBtn(PillText(p), p == _sel) { Dock = DockStyle.Fill, Margin = new Padding(i == 0 ? 0 : Theme.S(6), 0, 0, 0) };
                var pp = p;
                b.Click += (s, e) => SelectLevel(pp);
                _levelBtns[i] = b;
                pills.Controls.Add(b, i, 0);
            }
            level.Controls.Add(pills);
            _levelInfo = new Lbl("", Theme.Small, Theme.Muted, false) { Location = new Point(Theme.S(16), Theme.S(74)), AutoEllipsis = true, Height = Theme.S(36) };
            _apply = new FlatBtn("Reaplicar", true) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _apply.Text = "Aplicar";
            _apply.Click += async (s, e) => await M.ApplyPreset(_sel);
            level.Controls.Add(_levelInfo); level.Controls.Add(_apply);
            level.Resize += (s, e) =>
            {
                pills.Width = level.Width - Theme.S(28);
                _apply.Location = new Point(level.Width - _apply.Width - Theme.S(16), Theme.S(70));
                _levelInfo.Width = Math.Max(50, _apply.Left - Theme.S(28));
            };
            Body.Controls.Add(level);

            // ── Verificar se as otimizações ficaram aplicadas ──
            Section("Conferir otimizações");
            var ver = new Card { Height = Theme.S(70), Margin = new Padding(0, 0, 0, Theme.S(6)) };
            ver.Controls.Add(new Lbl("Verificar se tudo foi aplicado de verdade", Theme.Bold, Theme.Text) { Location = new Point(Theme.S(18), Theme.S(14)) });
            _verInfo = new Lbl("Relê o Windows item por item (registro, serviços, energia) e mostra o que confirmou, o que falhou e o que espera reiniciar.", Theme.Small, Theme.Muted, false)
            { Location = new Point(Theme.S(18), Theme.S(38)), AutoEllipsis = true };
            var verBtn = new FlatBtn("Verificar agora", true);
            verBtn.Click += async (s, e) => await M.VerifyNow(_cur ?? _sel);
            ver.Controls.Add(_verInfo); ver.Controls.Add(verBtn);
            ver.Resize += (s, e) =>
            {
                verBtn.Location = new Point(ver.Width - verBtn.Width - Theme.S(16), Theme.S(17));
                _verInfo.Size = new Size(Math.Max(50, verBtn.Left - Theme.S(30)), Theme.S(18));
            };
            Body.Controls.Add(ver);

            // ── Comparar antes/depois (compacto) ──
            Section("Comparar antes e depois");
            _compare = new Card { Height = Theme.S(70), Margin = new Padding(0, 0, 0, Theme.S(6)) };
            Body.Controls.Add(_compare);
            BuildCompare();

            // ── Este computador (resumido) ──
            Section("Este computador");
            _infoKeys = new[] { "Processador", "Memória", "Disco", "Sistema" };
            _infoCard = new Card { Height = Theme.S(10 + _infoKeys.Length * 22 + 8), Margin = new Padding(0, 0, 0, Theme.S(8)) };
            _info = new Lbl[_infoKeys.Length];
            for (int i = 0; i < _infoKeys.Length; i++)
            {
                _infoCard.Controls.Add(new Lbl(_infoKeys[i], Theme.Small, Theme.Muted) { Location = new Point(Theme.S(16), Theme.S(12 + i * 22)) });
                _info[i] = new Lbl("…", Theme.Small, Theme.Text) { Location = new Point(Theme.S(150), Theme.S(11 + i * 22)) };
                _infoCard.Controls.Add(_info[i]);
            }
            Body.Controls.Add(_infoCard);

            _timer = new Timer { Interval = 1500 };
            _timer.Tick += (s, e) => Tick();
            _timer.Start();
            Tick();
            LoadInfo();
            SelectLevel(_sel);
            M.StateChanged += OnState;
        }

        string PillText(Preset p) =>
            (_cur == p ? "● " : "") + Presets.Name(p) + (p == _reco ? "  ★" : "");

        /// <summary>Estado do Windows foi (re)lido: descobre o nível real e marca na tela.</summary>
        void OnState()
        {
            if (InvokeRequired) { BeginInvoke((Action)OnState); return; }
            if (!M.StateLoaded) return;
            _cur = Presets.Detect(M.State, out _curDiff);
            for (int i = 0; i < 5; i++) _levelBtns[i].Text = PillText(Presets.Levels[i]);
            // Na primeira leitura (e depois de aplicar), a seleção acompanha o nível real do PC — não o recomendado.
            if (!_synced) { _sel = _cur.Value; _synced = true; }
            else if (!M.Busy && _curDiff == 0) _sel = _cur.Value;
            SelectLevel(_sel);
            Tick();
        }

        Card QuickCard(string glyph, string title, string sub, Action onClick, bool primary = false)
        {
            var c = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, 0, Theme.S(8), 0), Fill = primary ? Theme.AccentDim : Theme.Card };
            var g = new Lbl(glyph, new Font("Segoe MDL2 Assets", 15f), primary ? Color.White : Theme.Accent) { Location = new Point(Theme.S(16), Theme.S(16)) };
            var t = new Lbl(title, Theme.Bold, Theme.Text) { Location = new Point(Theme.S(16), Theme.S(48)) };
            var s = new Lbl(sub, Theme.Small, Theme.Muted) { Location = new Point(Theme.S(16), Theme.S(68)) };
            c.Controls.AddRange(new Control[] { g, t, s });
            c.Cursor = Cursors.Hand;
            EventHandler h = (o, e) => onClick();
            c.Click += h; g.Click += h; t.Click += h; s.Click += h;
            void Hover(bool on) { c.Fill = on ? (primary ? Color.FromArgb(48, 72, 120) : Theme.CardHover) : (primary ? Theme.AccentDim : Theme.Card); c.Invalidate(); }
            foreach (Control ch in new Control[] { c, g, t, s }) { ch.MouseEnter += (o, e) => Hover(true); ch.MouseLeave += (o, e) => Hover(false); }
            return c;
        }

        void SelectLevel(Preset p)
        {
            _sel = p;
            for (int i = 0; i < 5; i++) { _levelBtns[i].Primary = Presets.Levels[i] == p; _levelBtns[i].Invalidate(); }
            if (!M.StateLoaded) { _levelInfo.Text = Presets.Tagline(p); return; }
            var plan = Presets.Plan(p, M.State);
            bool isNow = plan.Count == 0;
            string where = isNow ? "seu PC já está neste nível"
                : (_cur == p ? $"seu PC está neste nível, mas {plan.Count} item(ns) não ficaram aplicados — clique em Verificar agora" : plan.Count + " mudanças");
            _levelInfo.Text = Presets.Tagline(p) + "  ·  " + where;
            _levelInfo.ForeColor = (!isNow && _cur == p) ? Theme.Warn : Theme.Muted;
            _apply.Text = (!isNow && _cur == p) ? "Reaplicar" : "Aplicar";
            _apply.Enabled = !isNow && !M.Busy;
        }

        void Tick()
        {
            if (!Visible) return;
            int cpu = SysInfo.CpuPct(); var r = SysInfo.Ram();
            string mode = "";
            if (M.StateLoaded && _cur.HasValue)
                mode = "Modo " + Presets.Name(_cur.Value) + (_curDiff > 0 ? $" ({_curDiff} pendente{(_curDiff > 1 ? "s" : "")})" : "") + "  ·  ";
            SubL.Text = mode + $"CPU {cpu}%  ·  RAM {r.pct}%";
        }

        void LoadInfo()
        {
            Task.Run(() => new[] { Hardware.Cpu(), Hardware.Ram(), Hardware.Disk(), WinVer.Name }).ContinueWith(t =>
            {
                if (IsDisposed || t.Result == null) return;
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
                _compare.Controls.Add(new Lbl("Salve um \"antes\" para comparar depois de otimizar", Theme.Bold, Theme.Text) { Location = new Point(Theme.S(18), Theme.S(14)) });
                _compare.Controls.Add(new Lbl("Guarda o estado do PC para você ver o que mudou.", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(18), Theme.S(38)) });
                var actions0 = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, BackColor = Theme.Card, WrapContents = false, Padding = new Padding(0, Theme.S(17), Theme.S(12), 0) };
                var save = new FlatBtn("Salvar \"antes\"", true);
                save.Click += (s, e) => { Snapshot.Capture().Save(); M.SetStatus("Estado salvo. Otimize e volte para comparar.", Theme.Good); BuildCompare(); };
                actions0.Controls.Add(save);
                _compare.Controls.Add(actions0);
                return;
            }
            _compare.Height = Theme.S(70);
            var loading = new Lbl("Comparando…", Theme.Body, Theme.Muted) { Location = new Point(Theme.S(18), Theme.S(16)) };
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
            _compare.Height = Theme.S(40 + rows.Length * 22 + 14);
            _compare.Controls.Add(new Lbl("Antes (" + baseline.When.ToString("dd/MM HH:mm") + ")  →  Agora", Theme.Bold, Theme.Text) { Location = new Point(Theme.S(18), Theme.S(12)) });
            int colL = Theme.S(18), colB = Theme.S(260), colA = Theme.S(360), colD = Theme.S(450);
            int y = Theme.S(38);
            foreach (var r in rows)
            {
                _compare.Controls.Add(new Lbl(r.label, Theme.Small, Theme.Text) { Location = new Point(colL, y) });
                _compare.Controls.Add(new Lbl(r.before, Theme.Small, Theme.Muted) { Location = new Point(colB, y) });
                _compare.Controls.Add(new Lbl(r.after, Theme.Bold, Theme.Text) { Location = new Point(colA, y) });
                string arrow; Color col;
                if (Math.Abs(r.delta) < 0.05) { arrow = "="; col = Theme.Muted; }
                else { bool good = r.higherBetter ? r.delta > 0 : r.delta < 0; string num = (r.delta > 0 ? "+" : "") + (r.unit == " GB" ? r.delta.ToString("0.#") : ((int)r.delta).ToString()) + r.unit; arrow = (r.delta > 0 ? "▲ " : "▼ ") + num; col = good ? Theme.Good : Theme.Danger; }
                _compare.Controls.Add(new Lbl(arrow, Theme.Small, col) { Location = new Point(colD, y) });
                y += Theme.S(22);
            }
            var actions = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, BackColor = Theme.Card, WrapContents = false, Padding = new Padding(0, Theme.S(8), Theme.S(12), 0) };
            var refresh = new FlatBtn("Atualizar") { Margin = new Padding(Theme.S(8), 0, 0, 0) };
            var clear = new FlatBtn("Limpar") { Margin = new Padding(0) };
            refresh.Click += (s, e) => BuildCompare();
            clear.Click += (s, e) => { Snapshot.Clear(); BuildCompare(); };
            actions.Controls.Add(clear); actions.Controls.Add(refresh);
            _compare.Controls.Add(actions); actions.BringToFront();
        }

        public override void OnShown() { SelectLevel(_sel); Tick(); LoadInfo(); BuildCompare(); }
    }

    // ───────────────────────────── PÁGINA DE OTIMIZAÇÕES ─────────────────────────────
    public class TweakPage : Page
    {
        readonly MainForm M;
        readonly List<TweakRow> _rows = new List<TweakRow>();

        public TweakPage(MainForm m, Category cat, string title, string sub) : base(title, sub)
        {
            M = m;
            foreach (var t in Catalog.Available.Where(x => x.Cat == cat))
            {
                var r = new TweakRow(t);
                r.Tg.Toggled += async (s, e) =>
                {
                    if (M.Busy || !M.StateLoaded) { r.Tg.On = !r.Tg.On; return; }
                    r.Tg.Busy = true;
                    bool want = r.Tg.On;
                    if (want && t.Warning != null &&
                        MessageBox.Show(this, t.Warning + "\n\nAtivar \"" + t.Title + "\"?", "DE Optimizer", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    { r.Tg.On = false; r.Tg.Busy = false; return; }
                    await M.SetTweak(t, want);
                };
                _rows.Add(r);
                Body.Controls.Add(r);
            }
            AddAction("Restaurar padrão", async () => await Bulk(false));
            AddAction("Ativar todas", async () => await Bulk(true), true);
            M.StateChanged += Sync;
        }

        async Task Bulk(bool on)
        {
            if (M.Busy || !M.StateLoaded) return;
            var todo = _rows.Where(r => (M.State.TryGetValue(r.T.Id, out var s) && s) != on).ToList();
            if (on && todo.Any(r => r.T.Warning != null))
            {
                var names = string.Join("\n", todo.Where(r => r.T.Warning != null).Select(r => "• " + r.T.Title + " — " + r.T.Warning));
                var res = MessageBox.Show(this, "Alguns itens desativam recursos:\n\n" + names + "\n\nIncluir esses itens também?", "DE Optimizer",
                    MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (res == DialogResult.Cancel) return;
                if (res == DialogResult.No) todo = todo.Where(r => r.T.Warning == null).ToList();
            }
            foreach (var r in todo) { r.Tg.Busy = true; await M.SetTweak(r.T, on); }
        }

        void Sync()
        {
            if (InvokeRequired) { BeginInvoke((Action)Sync); return; }
            foreach (var r in _rows)
            {
                if (!M.StateLoaded) { r.Tg.Busy = true; continue; }
                r.Tg.On = M.State.TryGetValue(r.T.Id, out var s) && s;
                r.Tg.Busy = M.Busy;
            }
            int on = _rows.Count(r => r.Tg.On);
            SubL.Text = SubL.Text.Split('·')[0].TrimEnd() + $"   ·   {on} de {_rows.Count} ativas";
        }

        public override void OnShown() => Sync();
    }

    // ───────────────────────────── LIMPEZA ─────────────────────────────
    /// <summary>Linha de limpeza: tamanho, cadeado "nunca limpar" e interruptor.</summary>
    public class CleanRow : Card
    {
        public readonly CleanTarget T;
        public readonly Toggle Tg;
        readonly Lbl _title, _desc, _size, _note;
        readonly Label _lock;
        public event Action Changed;

        public CleanRow(CleanTarget t)
        {
            T = t;
            Margin = new Padding(0, 0, 0, Theme.S(6));
            Height = Theme.S(60);
            _title = new Lbl(t.Name, Theme.Bold, Theme.Text);
            _desc = new Lbl(t.Desc ?? "", Theme.Small, Theme.Muted, false);
            _note = new Lbl(t.Risk != null ? "⚠ " + t.Risk : "", Theme.Small, Theme.Warn, false) { Visible = t.Risk != null };
            _size = new Lbl("", Theme.Bold, Theme.Text);
            _lock = new Label { Font = new Font("Segoe MDL2 Assets", 10f), AutoSize = false, Size = new Size(Theme.S(30), Theme.S(30)), TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand, BackColor = Color.Transparent };
            _lock.Click += (s, e) => { T.Protected = !T.Protected; Sync(); Changed?.Invoke(); };
            var tip = new ToolTip();
            tip.SetToolTip(_lock, "Proteger: nunca limpar este item");
            Tg = new Toggle { On = t.DefaultOn && !t.Protected };
            Tg.Toggled += (s, e) => Changed?.Invoke();
            Controls.AddRange(new Control[] { _title, _desc, _note, _size, _lock, Tg });
            Sync();
        }

        public void SetSize(string txt, bool big) { _size.Text = txt; _size.ForeColor = big ? Theme.Warn : Theme.Text; PerformLayout(); }

        public void Sync()
        {
            bool p = T.Protected;
            _lock.Text = p ? "" : "";
            _lock.ForeColor = p ? Theme.Accent : Theme.Muted;
            if (p) Tg.On = false;
            Tg.Enabled = !p;
            _title.ForeColor = p ? Theme.Muted : Theme.Text;
            PerformLayout();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Tg == null) return;
            int pad = Theme.S(16);
            Tg.Location = new Point(Width - pad - Tg.Width, (Height - Tg.Height) / 2);
            _lock.Location = new Point(Tg.Left - _lock.Width - Theme.S(6), (Height - _lock.Height) / 2);
            _size.Location = new Point(_lock.Left - _size.Width - Theme.S(12), (Height - _size.Height) / 2);
            int textW = _size.Left - pad - Theme.S(10);
            _title.Location = new Point(pad, Theme.S(11));
            _desc.MaximumSize = new Size(textW, 0);
            _desc.Size = TextRenderer.MeasureText(_desc.Text, _desc.Font, new Size(textW, 0), TextFormatFlags.WordBreak);
            _desc.Location = new Point(pad, Theme.S(31));
            int h = Theme.S(60);
            if (_note.Visible)
            {
                _note.MaximumSize = new Size(textW, 0);
                _note.Size = TextRenderer.MeasureText(_note.Text, _note.Font, new Size(textW, 0), TextFormatFlags.WordBreak);
                _note.Location = new Point(pad, _desc.Bottom + Theme.S(2));
                h = _note.Bottom + Theme.S(11);
            }
            if (Height != h) Height = h;
        }
    }

    public class CleanPage : Page
    {
        readonly MainForm M;
        readonly List<CleanRow> _rows = new List<CleanRow>();
        readonly Lbl _total, _totalSub;
        readonly FlatBtn _scan, _clean;
        bool _scanned, _working;

        public CleanPage(MainForm m) : base("Limpeza profunda", "Libere espaço por categoria. O cadeado marca itens para nunca limpar.")
        {
            M = m;
            var head = new Card { Height = Theme.S(84), Margin = new Padding(0, 0, 0, Theme.S(12)), Fill = Theme.AccentDim };
            head.Controls.Add(new Lbl("Espaço que pode ser liberado", Theme.Small, Color.FromArgb(180, 200, 240)) { Location = new Point(Theme.S(18), Theme.S(12)) });
            _total = new Lbl("Clique em Analisar", Theme.H1, Color.White) { Location = new Point(Theme.S(16), Theme.S(30)) };
            _totalSub = new Lbl("", Theme.Small, Color.FromArgb(180, 200, 240)) { Location = new Point(Theme.S(18), Theme.S(62)) };
            head.Controls.Add(_total); head.Controls.Add(_totalSub);
            Body.Controls.Add(head);

            foreach (CleanGroup g in Enum.GetValues(typeof(CleanGroup)))
            {
                var inGroup = Cleaner.InGroup(g).ToList();
                if (inGroup.Count == 0) continue;
                Section(Cleaner.GroupName(g));
                foreach (var t in inGroup)
                {
                    var row = new CleanRow(t);
                    row.Changed += UpdateTotal;
                    _rows.Add(row);
                    Body.Controls.Add(row);
                }
            }
            _clean = AddAction("Limpar", async () => await DoClean(), true);
            _scan = AddAction("Analisar", async () => await Scan());
            _clean.Enabled = false;
        }

        void UpdateTotal()
        {
            if (!_scanned) return;
            var on = _rows.Where(r => r.Tg.On && !r.T.Protected).ToList();
            long tot = on.Sum(r => r.T.LastSize);
            _total.Text = Cleaner.Fmt(tot);
            _totalSub.Text = on.Count + " itens selecionados";
            _clean.Enabled = tot > 0 && !_working;
        }

        async Task Scan()
        {
            if (_working) return;
            _working = true; _scan.Enabled = _clean.Enabled = false;
            _total.Text = "Analisando…";
            foreach (var r in _rows)
            {
                r.SetSize("…", false);
                long s = await Task.Run(() => Cleaner.Measure(r.T));
                r.SetSize(Cleaner.Fmt(s), s > 50 * 1048576);
            }
            _scanned = true; _working = false; _scan.Enabled = true;
            UpdateTotal();
            M.SetStatus("Análise concluída.");
        }

        async Task DoClean()
        {
            if (_working) return;
            var todo = _rows.Where(r => r.Tg.On && !r.T.Protected).ToList();
            var risky = todo.Where(r => r.T.Risk != null).ToList();
            if (risky.Count > 0)
            {
                var names = string.Join("\n", risky.Select(r => "• " + r.T.Name + " — " + r.T.Risk));
                var res = MessageBox.Show(this, "Alguns itens apagam dados sensíveis:\n\n" + names +
                    "\n\nIncluir esses itens na limpeza?", "DE Optimizer", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (res == DialogResult.Cancel) return;
                if (res == DialogResult.No) todo = todo.Where(r => r.T.Risk == null).ToList();
            }
            _working = true; _scan.Enabled = _clean.Enabled = false;
            long freed = 0;
            foreach (var r in todo)
            {
                M.SetStatus("Limpando: " + r.T.Name + "…");
                r.SetSize("limpando…", false);
                freed += await Task.Run(() => Cleaner.Clean(r.T));
                long left = await Task.Run(() => Cleaner.Measure(r.T));
                r.SetSize(Cleaner.Fmt(left), false);
            }
            _working = false; _scan.Enabled = true;
            UpdateTotal();
            M.SetStatus($"Limpeza concluída: {Cleaner.Fmt(freed)} liberados. Arquivos em uso pelo sistema foram mantidos.", Theme.Good);
        }

        public override void OnShown() { if (!_scanned && !_working) _ = Scan(); }
    }

    // ───────────────────────────── INICIALIZAÇÃO ─────────────────────────────
    public class StartupPage : Page
    {
        readonly MainForm M;
        bool _loaded;

        public StartupPage(MainForm m) : base("Inicialização", "Programas que abrem sozinhos quando o Windows liga")
        {
            M = m;
            AddAction("Atualizar", () => Reload());
        }

        void Reload()
        {
            Body.SuspendLayout();
            foreach (Control c in Body.Controls.Cast<Control>().ToList()) c.Dispose();
            Body.Controls.Clear();
            var items = Startup.List();
            if (items.Count == 0)
                Body.Controls.Add(new Lbl("Nenhum programa de inicialização encontrado.", Theme.Body, Theme.Muted));
            foreach (var it in items)
            {
                var tg = new Toggle { On = it.Enabled, Busy = false };
                string cmd = it.Command ?? "";
                if (cmd.Length > 110) cmd = cmd.Substring(0, 107) + "…";
                var row = new Row(it.Name, cmd, tg, it.Source, Theme.Muted);
                tg.Toggled += (s, e) =>
                {
                    Startup.SetEnabled(it, tg.On);
                    M.SetStatus((tg.On ? "Ativado na inicialização: " : "Não abre mais com o Windows: ") + it.Name, Theme.Good);
                };
                Body.Controls.Add(row);
            }
            Body.ResumeLayout();
            int off = items.Count(i => !i.Enabled);
            SubL.Text = $"Programas que abrem sozinhos quando o Windows liga   ·   {items.Count - off} ativos, {off} desativados";
            _loaded = true;
        }

        public override void OnShown() { if (!_loaded) Reload(); }
    }

    // ───────────────────────────── MEMÓRIA RAM ─────────────────────────────
    public class RamPage : Page
    {
        public static bool AutoActive { get; private set; }
        readonly MainForm M;
        readonly Lbl _val, _res;
        readonly Meter _meter;
        readonly Toggle _auto, _boot;
        readonly ComboBox _limit;
        readonly Timer _t;
        DateTime _lastAuto = DateTime.MinValue;

        public RamPage(MainForm m) : base("Memória RAM", "Libera memória como o PC Manager e controla navegadores como o Firemin")
        {
            M = m;
            var c = new Card { Height = Theme.S(130), Margin = new Padding(0, 0, 0, Theme.S(12)) };
            c.Controls.Add(new Lbl("EM USO", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(18), Theme.S(16)) });
            _val = new Lbl("—", Theme.Big, Theme.Text) { Location = new Point(Theme.S(16), Theme.S(34)) };
            _meter = new Meter { Location = new Point(Theme.S(18), Theme.S(84)), Height = Theme.S(8) };
            _res = new Lbl("", Theme.Small, Theme.Good) { Location = new Point(Theme.S(18), Theme.S(104)) };
            var boost = new FlatBtn("Liberar memória agora", true);
            boost.Click += async (s, e) =>
            {
                boost.Enabled = false; _res.ForeColor = Theme.Muted; _res.Text = "Liberando…";
                double mb = await Task.Run(() => RamBooster.BoostAll());
                _res.ForeColor = Theme.Good; _res.Text = $"{mb:0} MB liberados agora.";
                boost.Enabled = true; Tick();
            };
            c.Controls.AddRange(new Control[] { _val, _meter, _res, boost });
            c.Resize += (s, e) => { _meter.Width = c.Width - Theme.S(36); boost.Location = new Point(c.Width - boost.Width - Theme.S(18), Theme.S(24)); };
            Body.Controls.Add(c);

            Section("Automático (enquanto o DE Optimizer estiver aberto ou na bandeja)");
            _limit = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.CardHover, ForeColor = Theme.Text, Width = Theme.S(70) };
            _limit.Items.AddRange(new object[] { "70%", "75%", "80%", "85%", "90%" });
            _limit.SelectedItem = Reg.AppGet("RamLimit") ?? "80%";
            if (_limit.SelectedIndex < 0) _limit.SelectedIndex = 2;
            _limit.SelectedIndexChanged += (s, e) => Reg.AppSet("RamLimit", _limit.SelectedItem.ToString());

            _auto = new Toggle { On = Reg.AppGet("RamAuto") == "1", Busy = false };
            var autoHost = new Panel { BackColor = Color.Transparent, Size = new Size(_limit.Width + _auto.Width + Theme.S(14), Theme.S(28)) };
            _limit.Location = new Point(0, Theme.S(2)); _auto.Location = new Point(_limit.Width + Theme.S(14), Theme.S(2));
            autoHost.Controls.Add(_limit); autoHost.Controls.Add(_auto);
            autoHost.BackColor = Theme.Card;
            Body.Controls.Add(new Row("Liberar RAM automaticamente", "Quando o uso passar do limite escolhido, a memória é liberada sozinha (no máximo a cada 2 minutos).", autoHost));

            var goBr = new FlatBtn("Abrir");
            goBr.Click += (s, e) => M.GoTo("Navegador");
            Body.Controls.Add(new Row("Otimizar navegadores (estilo Firemin)", "Agora tem uma aba própria: qualquer navegador, intervalo ajustável, Modo Eficiência e prioridade baixa fora de foco.", goBr));

            _boot = AutoStartToggle(M);
            Body.Controls.Add(new Row("Iniciar com o Windows na bandeja", "Mantém a liberação automática funcionando sem precisar abrir o app.", _boot));

            _auto.Toggled += (s, e) => { Reg.AppSet("RamAuto", _auto.On ? "1" : "0"); UpdateAuto(); };

            _t = new Timer { Interval = 2000 };
            _t.Tick += (s, e) => Tick();
            _t.Start();
            UpdateAuto();
        }

        void UpdateAuto() => AutoActive = _auto.On;

        /// <summary>Toggle "Iniciar com o Windows" ligado ao AutoStart (sincroniza com as outras telas e a bandeja).</summary>
        public static Toggle AutoStartToggle(MainForm m)
        {
            var t = new Toggle { Busy = true };
            Task.Run(() => AutoStart.IsEnabled()).ContinueWith(r => { t.On = r.Result; t.Busy = false; }, TaskScheduler.FromCurrentSynchronizationContext());
            AutoStart.Changed += on => { try { if (t.IsHandleCreated) t.BeginInvoke((Action)(() => t.On = on)); else t.On = on; } catch { } };
            t.Toggled += async (s, e) =>
            {
                bool want = t.On; t.Busy = true;
                bool ok = await Task.Run(() => AutoStart.Set(want));
                t.Busy = false;
                if (!ok) { t.On = !want; m.SetStatus("Não foi possível alterar a inicialização automática (veja o log).", Theme.Warn); return; }
                m.SetStatus(want ? "O DE Optimizer vai abrir sozinho na bandeja quando o PC ligar." : "O DE Optimizer não abre mais com o Windows.", Theme.Good);
            };
            return t;
        }

        void Tick()
        {
            var r = SysInfo.Ram();
            if (Visible) { _val.Text = $"{r.usedGB:0.0} GB de {r.totalGB:0.0} GB  ({r.pct}%)"; _meter.Value = r.pct; }
            int lim = int.TryParse((_limit.SelectedItem?.ToString() ?? "80").TrimEnd('%'), out var l) ? l : 80;
            if (_auto.On && r.pct >= lim && (DateTime.Now - _lastAuto).TotalSeconds > 120)
            {
                _lastAuto = DateTime.Now;
                Task.Run(() => RamBooster.BoostAll()).ContinueWith(t =>
                    M.SetStatus($"Liberação automática: {t.Result:0} MB liberados ({DateTime.Now:HH:mm}).", Theme.Good));
            }
        }

        public override void OnShown() => Tick();
    }

    // ───────────────────────────── MODO JOGO ─────────────────────────────
    public class GamePage : Page
    {
        readonly MainForm M;
        readonly Card _activeCard;
        readonly Lbl _activeL, _activeS;
        readonly FlatBtn _stop;
        readonly Toggle _ram, _power, _overlay, _autoDetect;
        readonly Stack _procHost;
        readonly Timer _t;
        readonly Panel _permHost;

        public GamePage(MainForm m) : base("Modo Jogo", "Prioridade máxima para o jogo, como o Process Lasso")
        {
            M = m;
            _activeCard = new Card { Height = Theme.S(80), Margin = new Padding(0, 0, 0, Theme.S(12)), Fill = Theme.Card };
            _activeL = new Lbl("Nenhum jogo turbinado", Theme.H2, Theme.Text) { Location = new Point(Theme.S(18), Theme.S(16)) };
            _activeS = new Lbl("Abra seu jogo e clique em Turbinar na lista abaixo.", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(18), Theme.S(46)) };
            _stop = new FlatBtn("Parar") { Visible = false };
            _stop.Click += (s, e) => StopBoost();
            _activeCard.Controls.AddRange(new Control[] { _activeL, _activeS, _stop });
            _activeCard.Resize += (s, e) => _stop.Location = new Point(_activeCard.Width - _stop.Width - Theme.S(18), Theme.S(22));
            Body.Controls.Add(_activeCard);

            _ram = new Toggle { On = Reg.AppGet("GameRam") != "0", Busy = false };
            _ram.Toggled += (s, e) => Reg.AppSet("GameRam", _ram.On ? "1" : "0");
            Body.Controls.Add(new Row("Liberar RAM ao turbinar", "Limpa a memória de navegadores e apps em segundo plano antes de começar.", _ram));
            _power = new Toggle { On = Reg.AppGet("GamePower") != "0", Busy = false };
            _power.Toggled += (s, e) => Reg.AppSet("GamePower", _power.On ? "1" : "0");
            Body.Controls.Add(new Row("Desempenho Máximo durante o jogo", "Ativa o plano de energia máximo e volta ao anterior quando o Modo Jogo termina.", _power));
            _autoDetect = new Toggle { On = GameBooster.AutoDetect };
            _autoDetect.Toggled += (s, e) => { GameBooster.AutoDetect = _autoDetect.On; M.SetStatus(_autoDetect.On ? "Detecção automática ligada: ao abrir um jogo em tela cheia, ele é turbinado sozinho." : "Detecção automática desligada."); };
            Body.Controls.Add(new Row("Detectar e turbinar o jogo automaticamente", "Quando você abre um jogo em tela cheia, o DE Optimizer turbina ele e começa a contar o FPS sozinho — sem precisar escolher na lista.", _autoDetect));

            Section("Overlay de desempenho (tela flutuante)");
            _overlay = new Toggle { On = OverlayForm.Visible2 };
            _overlay.Toggled += (s, e) => { OverlayForm.Toggle(_overlay.On); OverlayForm.Instance?.Relayout(); M.SetStatus(_overlay.On ? "Overlay ativado. Arraste-o para onde quiser." : "Overlay desativado."); };
            Body.Controls.Add(new Row("Mostrar overlay sempre no topo", "Uma janelinha flutuante com CPU, RAM e GPU em tempo real, por cima do jogo. Arraste para reposicionar.", _overlay));
            var ovFps = new Toggle { On = OverlayForm.ShowFps };
            ovFps.Toggled += (s, e) => { OverlayForm.ShowFps = ovFps.On; OverlayForm.Instance?.Relayout(); };
            Body.Controls.Add(new Row("Mostrar FPS no overlay", "Usa o PresentMon.exe, que deve ficar na mesma pasta do DE Optimizer. O FPS aparece quando um jogo está turbinado ou o overlay está aberto.", ovFps));
            var ovGpu = new Toggle { On = OverlayForm.ShowGpu };
            ovGpu.Toggled += (s, e) => { OverlayForm.ShowGpu = ovGpu.On; OverlayForm.Instance?.Relayout(); };
            Body.Controls.Add(new Row("Mostrar GPU no overlay", "Uso da placa de vídeo (%).", ovGpu));
            var ovDisk = new Toggle { On = OverlayForm.ShowDisk };
            ovDisk.Toggled += (s, e) => { OverlayForm.ShowDisk = ovDisk.On; OverlayForm.Instance?.Relayout(); };
            Body.Controls.Add(new Row("Mostrar disco no overlay", "Uso do disco (%).", ovDisk));

            Section("Meus jogos — turbinados automaticamente ao abrir");
            _permHost = new Panel { Height = Theme.S(10), BackColor = Theme.Bg, Margin = new Padding(0) };
            Body.Controls.Add(_permHost);

            Section("Programas abertos agora");
            _procHost = new Stack { Scrollable = false, Height = Theme.S(60), Padding = new Padding(0), Margin = new Padding(0) };
            Body.Controls.Add(_procHost);

            AddAction("Adicionar jogo (.exe)", AddPermanent, true);
            AddAction("Atualizar lista", LoadProcs);

            GameBooster.Changed += OnBoostChanged;
            GameBooster.GamesChanged += () => { if (!IsDisposed) try { BeginInvoke((Action)LoadPermanent); } catch { } };
            OverlayForm.VisibilityChanged += () => { if (!IsDisposed) try { BeginInvoke((Action)(() => _overlay.On = OverlayForm.Visible2)); } catch { } };
            _t = new Timer { Interval = 3000 };
            _t.Tick += (s, e) => { try { GameBooster.AutoPoll(); } catch { } };
            _t.Start();
        }

        void OnBoostChanged()
        {
            if (IsDisposed) return;
            try { BeginInvoke((Action)(() => { RefreshActive(); LoadPermanent(); })); } catch { }
        }

        void RefreshActive()
        {
            if (GameBooster.Active)
            {
                string name = GameBooster.TargetName ?? "jogo";
                _activeCard.Fill = Color.FromArgb(22, 52, 40); _activeCard.Invalidate();
                _activeL.Text = "Turbinando: " + name + ".exe" + (GameBooster.AutoStarted ? "  (automático)" : "");
                _activeS.Text = "Jogo em prioridade Alta · apps de fundo em prioridade baixa · volta ao normal quando o jogo fechar";
                _stop.Visible = true;
            }
            else
            {
                _activeCard.Fill = Theme.Card; _activeCard.Invalidate();
                _activeL.Text = "Nenhum jogo turbinado";
                _activeS.Text = GameBooster.Games.Count > 0 ? "Abra um jogo de Meus jogos e ele é turbinado sozinho — ou escolha um programa aberto abaixo."
                    : GameBooster.AutoDetect ? "Abra um jogo em tela cheia — ele é turbinado automaticamente — ou escolha na lista." : "Abra seu jogo e clique em Turbinar na lista abaixo.";
                _stop.Visible = false;
            }
        }

        void LoadProcs()
        {
            _procHost.SuspendLayout();
            foreach (Control c in _procHost.Controls.Cast<Control>().ToList()) c.Dispose();
            _procHost.Controls.Clear();
            var list = GameBooster.Candidates();
            foreach (var p in list.Take(14))
            {
                string title, name; long mb;
                try { title = GameBooster.TitleOf(p); name = p.ProcessName; mb = p.WorkingSet64 / 1048576; } catch { continue; }
                var b = new FlatBtn("Turbinar", true) { Width = Theme.S(110) };
                var proc = p;
                b.Click += (s, e) => StartBoost(proc);
                bool listed = GameBooster.IsListed(name);
                var add = new FlatBtn(listed ? "Na lista ✓" : "+ Meus jogos") { Width = Theme.S(128), Enabled = !listed };
                string pname = name;
                add.Click += (s, e) =>
                {
                    string path = null;
                    try { path = proc.MainModule?.FileName; } catch { }
                    GameBooster.AddGame(pname, path);
                    add.Text = "Na lista ✓"; add.Enabled = false; add.Invalidate();
                    M.SetStatus(pname + ".exe entrou em Meus jogos: vai ser turbinado sozinho sempre que abrir.", Theme.Good);
                };
                var side = new Panel { BackColor = Color.Transparent, Size = new Size(add.Width + Theme.S(8) + b.Width, b.Height) };
                add.Location = new Point(0, 0); b.Location = new Point(add.Width + Theme.S(8), 0);
                side.Controls.Add(add); side.Controls.Add(b);
                var row = new Row(name + ".exe", title, side, $"{mb} MB de RAM", Theme.Muted);
                _procHost.Controls.Add(row);
            }
            _procHost.ResumeLayout(true);
            _procHost.PerformLayout();
            if (list.Count == 0) _procHost.Controls.Add(new Lbl("Nenhuma janela aberta encontrada.", Theme.Body, Theme.Muted));
            LoadPermanent();
            Body.PerformLayout();
        }

        void LoadPermanent()
        {
            foreach (Control c in _permHost.Controls.Cast<Control>().ToList()) c.Dispose();
            _permHost.Controls.Clear();
            var list = GameBooster.Games.ToList();
            int y = 0;
            if (list.Count == 0)
            {
                _permHost.Controls.Add(new Lbl("Nenhum jogo na lista. Clique em \"Adicionar jogo (.exe)\" ou em \"+ Meus jogos\" num programa aberto — ele fica salvo e é turbinado sozinho toda vez que abrir.", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(2), 0) });
                y = Theme.S(28);
            }
            string active = GameBooster.Active ? GameBooster.TargetName : null;
            foreach (var g in list)
            {
                var rm = new FlatBtn("Remover") { Width = Theme.S(100) };
                bool boosting = active != null && active.Equals(g.Name, StringComparison.OrdinalIgnoreCase);
                bool running = boosting || GameBooster.IsRunning(g);
                string state = boosting ? "● Turbinando agora" : running ? "● Aberto" : "Fechado — turbina sozinho quando abrir";
                var row = new Row(g.Exe, g.Path ?? "Turbo automático sempre que abrir", rm, state, boosting ? Theme.Good : running ? Theme.Warn : Theme.Muted)
                    { Location = new Point(0, y), Width = _permHost.Width, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
                string e2 = g.Exe;
                rm.Click += (s, e) => { GameBooster.RemoveGame(e2); M.SetStatus(e2 + " saiu de Meus jogos."); };
                _permHost.Controls.Add(row);
                row.PerformLayout();
                y += row.Height + Theme.S(8);
            }
            _permHost.Height = Math.Max(Theme.S(10), y);
            Body.PerformLayout();
        }

        void AddPermanent()
        {
            using (var d = new OpenFileDialog { Filter = "Jogo (*.exe)|*.exe", Title = "Escolha o executável do jogo" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var exe = Path.GetFileName(d.FileName);
                GameBooster.AddGame(exe, d.FileName);
                M.SetStatus(exe + " entrou em Meus jogos: vai ser turbinado sozinho sempre que abrir.", Theme.Good);
            }
        }

        void StartBoost(Process p)
        {
            string name;
            try { name = p.ProcessName; if (p.HasExited) { LoadProcs(); return; } } catch { LoadProcs(); return; }
            M.SetStatus("Turbinando " + name + "…");
            Task.Run(() => GameBooster.BeginBoost(p, false))
                .ContinueWith(t => { try { BeginInvoke((Action)(() => M.SetStatus("Modo Jogo ativo em " + name + ".", Theme.Good))); } catch { } });
        }

        void StopBoost()
        {
            Task.Run(() => GameBooster.EndBoost(true));
            M.SetStatus("Modo Jogo encerrado. Prioridades restauradas.");
        }

        public override void OnShown() { _overlay.On = OverlayForm.Visible2; RefreshActive(); LoadProcs(); }
    }

    // ───────────────────────────── PROTEÇÃO (DEFENDER) ─────────────────────────────
    public class GuardPage : Page
    {
        readonly MainForm M;
        readonly Card _statusCard;
        readonly Lbl _statusIcon, _statusL, _statusS;
        readonly FlatBtn _fix, _open, _undo;
        readonly Stack _steps;
        bool _checking, _excluded, _active = true;

        public GuardPage(MainForm m) : base("Proteção do Windows",
            "Evita que o antivírus (Defender) bloqueie o DE Optimizer por engano")
        {
            M = m;
            _statusCard = new Card { Height = Theme.S(96), Margin = new Padding(0, 0, 0, Theme.S(12)) };
            _statusIcon = new Lbl("", new Font("Segoe MDL2 Assets", 20f), Theme.Muted) { Location = new Point(Theme.S(20), Theme.S(24)) };
            _statusL = new Lbl("Verificando o antivírus…", Theme.H2, Theme.Text) { Location = new Point(Theme.S(64), Theme.S(20)) };
            _statusS = new Lbl("", Theme.Small, Theme.Muted, false) { Location = new Point(Theme.S(64), Theme.S(50)), Size = new Size(Theme.S(620), Theme.S(36)) };
            _statusCard.Controls.AddRange(new Control[] { _statusIcon, _statusL, _statusS });
            _statusCard.Resize += (s, e) => _statusS.Width = _statusCard.Width - Theme.S(84);
            Body.Controls.Add(_statusCard);

            var explain = new Card { Height = Theme.S(118), Margin = new Padding(0, 0, 0, Theme.S(12)) };
            explain.Controls.Add(new Lbl("Por que isso acontece?", Theme.Bold, Theme.Text) { Location = new Point(Theme.S(18), Theme.S(14)) });
            explain.Controls.Add(new Lbl(
                "O DE Optimizer mexe em configurações internas do Windows para acelerar o PC. O antivírus\n" +
                "não encontra vírus no programa, mas, por ser um app novo e sem assinatura digital, às vezes o\n" +
                "marca como suspeito por precaução (detecção \"!ml\", feita por inteligência artificial).\n\n" +
                "Adicionar a pasta do app às exclusões diz ao Defender que você confia neste programa.",
                Theme.Small, Theme.Muted, false) { Location = new Point(Theme.S(18), Theme.S(38)), Size = new Size(Theme.S(700), Theme.S(74)) });
            Body.Controls.Add(explain);

            _steps = new Stack { Scrollable = false, Margin = new Padding(0, 0, 0, Theme.S(8)), Padding = new Padding(0) };
            Body.Controls.Add(_steps);

            _fix = AddAction("Copiar pasta e abrir Segurança", Fix, true);
            _open = AddAction("Verificar de novo", async () => await Check());
            _undo = AddAction("", () => { }); _undo.Visible = false;
        }

        async Task Check()
        {
            if (_checking) return;
            _checking = true;
            _fix.Enabled = false;
            _statusIcon.Text = ""; _statusIcon.ForeColor = Theme.Muted;
            _statusL.Text = "Verificando o antivírus…"; _statusS.Text = "";
            var r = await Task.Run(() => (active: Defender.IsActive(), excl: Defender.IsExcluded(), folder: Defender.AppFolder));
            _active = r.active; _excluded = r.excl;
            _checking = false;
            Render(r.folder);
        }

        void Render(string folder)
        {
            BuildSteps(folder);
            if (!_active)
            {
                _statusIcon.Text = ""; _statusIcon.ForeColor = Theme.Good;
                _statusL.Text = "Nenhuma ação necessária";
                _statusL.ForeColor = Theme.Text;
                _statusS.Text = "O Microsoft Defender não está ativo (ou você usa outro antivírus). Se outro antivírus bloquear o app, use o passo a passo abaixo nele.";
                _statusCard.Outline = null;
                _fix.Visible = false; _undo.Visible = false;
            }
            else if (_excluded)
            {
                _statusIcon.Text = ""; _statusIcon.ForeColor = Theme.Good;
                _statusL.Text = "Protegido";
                _statusL.ForeColor = Theme.Good;
                _statusS.Text = "A pasta do DE Optimizer está na lista de exclusões do Defender. O app não será mais bloqueado neste PC.";
                _statusCard.Outline = Theme.Good;
                _fix.Visible = false; _steps.Visible = false;
            }
            else
            {
                _statusIcon.Text = ""; _statusIcon.ForeColor = Theme.Warn;
                _statusL.Text = "Ainda não protegido";
                _statusL.ForeColor = Theme.Text;
                _statusS.Text = "Clique em \"Copiar pasta e abrir Segurança\": o caminho da pasta vai para a área de transferência e a Segurança do Windows abre. Depois siga os passos abaixo.";
                _statusCard.Outline = Theme.Warn;
                _fix.Visible = true; _fix.Enabled = !M.Busy; _undo.Visible = false; _steps.Visible = true;
            }
            _statusCard.Invalidate();
            Body.PerformLayout();
        }

        void BuildSteps(string folder)
        {
            foreach (Control c in _steps.Controls.Cast<Control>().ToList()) c.Dispose();
            _steps.Controls.Clear();
            var title = new Lbl("PASSO A PASSO (1 MINUTO)", Theme.Small, Theme.Muted) { Margin = new Padding(Theme.S(2), Theme.S(6), 0, Theme.S(8)) };
            _steps.Controls.Add(title);
            string[] steps =
            {
                "Clique em \"Copiar pasta e abrir Segurança\" (botão acima). Abre a tela \"Configurações de proteção contra vírus e ameaças\".",
                "Se o app já foi bloqueado, abra \"Histórico de proteção\", clique no aviso do DEOptimizer e escolha Ações → Permitir no dispositivo.",
                "Se abrir outra tela, vá em Proteção contra vírus e ameaças › Gerenciar configurações.",
                "Role até Exclusões e clique em Adicionar ou remover exclusões → Adicionar uma exclusão → Pasta.",
                "Na janela de pasta, clique na barra de endereço, cole com Ctrl+V e confirme:  " + folder,
                "Pronto. Abra o DE Optimizer novamente — ele não será mais bloqueado."
            };
            for (int i = 0; i < steps.Length; i++)
            {
                var row = new Card { Height = Theme.S(56), Margin = new Padding(0, 0, 0, Theme.S(6)), Fill = Theme.Card };
                var num = new Lbl((i + 1).ToString(), Theme.Bold, Theme.Accent) { Location = new Point(Theme.S(18), Theme.S(18)) };
                var tx = new Lbl(steps[i], Theme.Body, Theme.Text, false) { Location = new Point(Theme.S(46), Theme.S(10)) };
                row.Controls.Add(num); row.Controls.Add(tx);
                var txc = tx; var rowc = row;
                rowc.Layout += (s, e) =>
                {
                    txc.MaximumSize = new Size(rowc.Width - Theme.S(64), 0);
                    txc.Size = TextRenderer.MeasureText(txc.Text, txc.Font, new Size(rowc.Width - Theme.S(64), 0), TextFormatFlags.WordBreak);
                    txc.Location = new Point(Theme.S(46), (rowc.Height - txc.Height) / 2);
                };
                row.Height = Theme.S(56);
                _steps.Controls.Add(row);
            }
            var copy = new FlatBtn("Copiar o passo a passo") { Margin = new Padding(0, Theme.S(4), 0, 0) };
            copy.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText("Como liberar o DE Optimizer no Windows Defender:\r\n\r\n" +
                        string.Join("\r\n", steps.Select((t, i) => (i + 1) + ". " + t)));
                    M.SetStatus("Passo a passo copiado. Cole onde quiser (Ctrl+V).", Theme.Good);
                }
                catch { }
            };
            _steps.Controls.Add(copy);
        }

        void Fix()
        {
            try { Clipboard.SetText(Defender.AppFolder); } catch { }
            Defender.OpenSecurity();
            M.SetStatus("Caminho da pasta copiado. Na Segurança do Windows: Exclusões › Adicionar › Pasta › Ctrl+V. Depois clique em Verificar de novo.", Theme.Good);
        }

        public override void OnShown() => _ = Check();
    }
}
