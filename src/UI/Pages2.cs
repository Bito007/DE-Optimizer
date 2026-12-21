using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DEOptimizer.Core;

namespace DEOptimizer.UI
{
    // ───────────────────────────── ARQUIVOS (grandes / baixados / duplicados) ─────────────────────────────
    public class FilesPage : Page
    {
        readonly MainForm M;
        readonly Panel _host, _bar;
        readonly DarkList _list;
        readonly Lbl _info;
        readonly FlatBtn _scan, _del, _open;
        readonly ComboBox _min;
        readonly FlatBtn[] _modes = new FlatBtn[4];
        int _mode; // 0 grandes, 1 baixados, 2 duplicados
        string _root;
        CancellationTokenSource _cts;
        bool _working;
        List<FoundFile> _found = new List<FoundFile>();

        public FilesPage(MainForm m) : base("Arquivos", "Encontre arquivos grandes, baixados e duplicados para liberar espaço")
        {
            M = m;
            _root = FileScan.UserProfile;
            Controls.Remove(Body);

            _host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            int padL = Theme.S(28), padR = Theme.S(20), barH = Theme.S(88);

            _bar = new Panel { BackColor = Theme.Bg };
            string[] names = { "Arquivos grandes", "Baixados", "Duplicados", "Pastas vazias" };
            int x = 0;
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var b = new FlatBtn(names[i], i == 0) { Location = new Point(x, Theme.S(6)) };
                b.Click += (s, e) => SetMode(idx);
                _modes[i] = b; _bar.Controls.Add(b);
                x += b.Width + Theme.S(8);
            }
            _min = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.CardHover, ForeColor = Theme.Text, Width = Theme.S(150), Location = new Point(0, Theme.S(48)) };
            _min.Items.AddRange(new object[] { "Acima de 50 MB", "Acima de 100 MB", "Acima de 500 MB", "Acima de 1 GB" });
            _min.SelectedIndex = 1;
            var pick = new FlatBtn("Escolher pasta…") { Location = new Point(_min.Right + Theme.S(8), Theme.S(44)) };
            pick.Click += (s, e) => { using (var d = new FolderBrowserDialog { SelectedPath = _root }) if (d.ShowDialog(this) == DialogResult.OK) { _root = d.SelectedPath; UpdateInfo(); } };
            _info = new Lbl("", Theme.Small, Theme.Muted) { Location = new Point(pick.Right + Theme.S(12), Theme.S(54)), AutoSize = false, Size = new Size(Theme.S(520), Theme.S(20)) };
            _bar.Controls.AddRange(new Control[] { _min, pick, _info });

            _list = new DarkList { CheckBoxes = true };
            _list.Columns.Add("Arquivo", Theme.S(300));
            _list.Columns.Add("Pasta", Theme.S(360));
            _list.Columns.Add("Tamanho", Theme.S(110), HorizontalAlignment.Right);
            _list.Columns.Add("Modificado", Theme.S(120));
            _list.DoubleClick += (s, e) => OpenSelected();
            _list.ItemChecked += (s, e) => UpdateDel();

            _host.Controls.Add(_list);
            _host.Controls.Add(_bar);
            _host.Resize += (s, e) =>
            {
                _bar.SetBounds(padL, 0, _host.Width - padL - padR, barH);
                _list.SetBounds(padL, barH, _host.Width - padL - padR, _host.Height - barH - Theme.S(12));
                _list.FitColumns(2.2f, 2.6f, 0, 0);
            };
            Controls.Add(_host);
            _host.BringToFront();

            _del = AddAction("Enviar p/ lixeira", async () => await DeleteChecked());
            _del.Fill = Color.FromArgb(120, 50, 52); _del.Enabled = false;
            _open = AddAction("Abrir pasta", () => OpenSelected());
            _scan = AddAction("Analisar", async () => await Scan(), true);
            UpdateInfo();
        }

        void SetMode(int m)
        {
            _mode = m;
            for (int i = 0; i < 3; i++) { _modes[i].Primary = i == m; _modes[i].Invalidate(); }
            _min.Visible = (m == 0 || m == 2);
            UpdateInfo();
            _list.Items.Clear(); _found.Clear(); UpdateDel();
        }

        long MinBytes()
        {
            switch (_min.SelectedIndex) { case 0: return 50L * 1048576; case 2: return 500L * 1048576; case 3: return 1073741824L; default: return 100L * 1048576; }
        }

        void UpdateInfo()
        {
            if (_mode == 1) _info.Text = "Pasta: " + FileScan.Downloads;
            else if (_mode == 3) _info.Text = "Procura pastas sem nenhum arquivo em  " + _root;
            else _info.Text = "Pasta: " + _root + "   (use \"Escolher pasta\" para mudar)";
        }

        async Task Scan()
        {
            if (_working) { _cts?.Cancel(); return; }
            _working = true; _scan.Text = "Parar"; _scan.Invalidate(); _del.Enabled = false;
            _list.Items.Clear(); _found.Clear();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            long min = MinBytes();
            M.SetStatus("Procurando… isso pode levar um tempo em discos cheios.");
            try
            {
                var res = await Task.Run(() =>
                {
                    switch (_mode)
                    {
                        case 1: return FileScan.DownloadsList(() => ct.IsCancellationRequested);
                        case 2: return FileScan.Duplicates(_root, Math.Max(1048576, min / 10), () => ct.IsCancellationRequested);
                        case 3: return FileScan.EmptyFolders(_root, () => ct.IsCancellationRequested);
                        default: return FileScan.Large(_root, min, () => ct.IsCancellationRequested);
                    }
                });
                _found = res;
                Populate();
                if (_mode == 3) M.SetStatus($"{res.Count} pastas vazias encontradas.", Theme.Good);
                else
                {
                    long sum = _mode == 2 ? FileScan.WastedByDuplicates(res) : res.Sum(f => f.Size);
                    M.SetStatus(_mode == 2
                        ? $"{res.GroupBy(r => r.DupGroup).Count()} grupos de duplicados · {Cleaner.Fmt(sum)} desperdiçados"
                        : $"{res.Count} arquivos · {Cleaner.Fmt(sum)} no total", Theme.Good);
                }
            }
            catch (Exception ex) { Log.Error("FileScan", ex); M.SetStatus("Erro ao procurar arquivos.", Theme.Warn); }
            _working = false; _scan.Text = "Analisar"; _scan.Invalidate();
        }

        void Populate()
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Columns[0].Text = _mode == 3 ? "Pasta vazia" : "Arquivo";
            _list.Columns[1].Text = _mode == 2 ? "Pasta (grupo)" : _mode == 3 ? "Dentro de" : "Pasta";
            string lastGroup = null;
            foreach (var f in _found)
            {
                var it = new ListViewItem(f.Name) { Tag = f };
                string folder = f.Folder;
                if (_mode == 2)
                {
                    if (f.DupGroup != lastGroup) { lastGroup = f.DupGroup; it.Checked = false; }
                    else it.Checked = true;
                    folder = "[" + f.DupGroup + "] " + folder;
                }
                else if (_mode == 3) it.Checked = true; // pastas vazias: seguras para apagar
                it.SubItems.Add(folder);
                it.SubItems.Add(_mode == 3 ? "" : Cleaner.Fmt(f.Size));
                it.SubItems.Add(f.Modified.ToString("dd/MM/yyyy"));
                _list.Items.Add(it);
            }
            _list.EndUpdate();
            UpdateDel();
        }

        void UpdateDel()
        {
            int n = _list.CheckedItems.Count;
            _del.Text = n > 0 ? $"Enviar {n} p/ lixeira" : "Enviar p/ lixeira";
            using (var g = CreateGraphics()) _del.Width = TextRenderer.MeasureText(g, _del.Text, _del.Font).Width + Theme.S(32);
            _del.Enabled = n > 0 && !_working;
        }

        void OpenSelected()
        {
            var f = (_list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : null)?.Tag as FoundFile;
            if (f == null) return;
            try { Process.Start("explorer.exe", "/select,\"" + f.Path + "\""); } catch { }
        }

        async Task DeleteChecked()
        {
            var items = _list.CheckedItems.Cast<ListViewItem>().ToList();
            var files = items.Select(i => ((FoundFile)i.Tag).Path).ToList();
            if (files.Count == 0) return;
            long total = items.Sum(i => ((FoundFile)i.Tag).Size);
            string what = _mode == 3 ? "pasta(s) vazia(s)" : "arquivo(s)";
            string sizePart = total > 0 ? $" ({Cleaner.Fmt(total)})" : "";
            if (MessageBox.Show(this, $"Enviar {files.Count} {what}{sizePart} para a Lixeira?\n\nVocê poderá recuperá-los na Lixeira se precisar.",
                "DE Optimizer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _working = true; _del.Enabled = false;
            M.SetStatus("Enviando para a lixeira…");
            bool ok = await Task.Run(() => Native.Recycle(files));
            foreach (var i in items) { var p = ((FoundFile)i.Tag).Path; if (!File.Exists(p) && !Directory.Exists(p)) { _found.Remove((FoundFile)i.Tag); _list.Items.Remove(i); } }
            _working = false; UpdateDel();
            M.SetStatus(ok ? $"{files.Count} {what} enviados para a Lixeira." : "Alguns itens não puderam ser movidos (podem estar em uso).", ok ? Theme.Good : Theme.Warn);
        }

        public override void OnShown() => UpdateInfo();
    }

    // ───────────────────────────── RESOLUÇÃO ─────────────────────────────
    public class ResolutionPage : Page
    {
        readonly MainForm M;
        readonly Lbl _curV, _recoL;
        readonly ComboBox _modes;
        readonly Panel _rulesHost;
        readonly Toggle _auto;
        List<ScreenMode> _list = new List<ScreenMode>();
        ScreenMode? _reco;

        public ResolutionPage(MainForm m) : base("Resolução", "Diminua a resolução para ganhar FPS em jogos pesados")
        {
            M = m;
            var card = new Card { Height = Theme.S(96), Margin = new Padding(0, 0, 0, Theme.S(12)) };
            card.Controls.Add(new Lbl("RESOLUÇÃO ATUAL", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(18), Theme.S(14)) });
            _curV = new Lbl("—", Theme.Big, Theme.Text) { Location = new Point(Theme.S(16), Theme.S(32)) };
            card.Controls.Add(_curV);
            _modes = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.CardHover, ForeColor = Theme.Text, Width = Theme.S(220), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            var apply = new FlatBtn("Aplicar", true) { Width = Theme.S(100), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            var restore = new FlatBtn("Restaurar padrão") { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            apply.Click += (s, e) => ApplySelected();
            restore.Click += (s, e) => { var all = Display.Available(); if (all.Count > 0) Display.Set(all[0], true); else Display.Restore(); Refresh2(); M.SetStatus("Resolução restaurada para a máxima do monitor (" + Display.Current() + ").", Theme.Good); };
            card.Controls.AddRange(new Control[] { _modes, apply, restore });
            card.Resize += (s, e) =>
            {
                restore.Location = new Point(card.Width - restore.Width - Theme.S(18), Theme.S(52));
                apply.Location = new Point(restore.Left - apply.Width - Theme.S(8), Theme.S(52));
                _modes.Location = new Point(apply.Left - _modes.Width - Theme.S(8), Theme.S(54));
            };
            Body.Controls.Add(card);

            var reco = new Card { Height = Theme.S(84), Margin = new Padding(0, 0, 0, Theme.S(12)), Fill = Theme.AccentDim };
            reco.Controls.Add(new Lbl("Recomendação para mais FPS", Theme.Bold, Color.White) { Location = new Point(Theme.S(18), Theme.S(14)) });
            _recoL = new Lbl("Analisando…", Theme.Small, Color.FromArgb(200, 215, 245), false) { Location = new Point(Theme.S(18), Theme.S(40)), Size = new Size(Theme.S(560), Theme.S(36)) };
            reco.Controls.Add(_recoL);
            var recoBtn = new FlatBtn("Usar recomendada", true) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            recoBtn.Click += (s, e) => { if (_reco != null) { Display.Set(_reco.Value, true); Refresh2(); M.SetStatus($"Resolução {_reco.Value} aplicada. Feche e reabra o jogo se já estiver aberto.", Theme.Good); } };
            reco.Controls.Add(recoBtn);
            reco.Resize += (s, e) => { recoBtn.Location = new Point(reco.Width - recoBtn.Width - Theme.S(18), (reco.Height - recoBtn.Height) / 2); _recoL.Width = reco.Width - recoBtn.Width - Theme.S(48); };
            Body.Controls.Add(reco);

            Section("Trocar a resolução automaticamente por jogo");
            _auto = new Toggle { On = ResolutionWatcher.Enabled };
            _auto.Toggled += (s, e) => { ResolutionWatcher.Enabled = _auto.On; M.SetStatus(_auto.On ? "Troca automática ligada." : "Troca automática desligada."); };
            Body.Controls.Add(new Row("Ativar troca automática", "Quando um jogo da lista abrir, a resolução muda sozinha; ao fechar, volta ao padrão.", _auto));

            var addRow = new Card { Height = Theme.S(60), Margin = new Padding(0, 0, 0, Theme.S(8)) };
            var addL = new Lbl("Adicione um jogo e a resolução que ele deve usar", Theme.Body, Theme.Text) { Location = new Point(Theme.S(16), Theme.S(20)) };
            var addBtn = new FlatBtn("Procurar .exe", true) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            addBtn.Click += (s, e) => AddRule();
            var openBtn = new FlatBtn("Escolher jogo aberto") { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            openBtn.Click += (s, e) => AddFromOpen(openBtn);
            addRow.Controls.Add(addL); addRow.Controls.Add(addBtn); addRow.Controls.Add(openBtn);
            addRow.Resize += (s, e) =>
            {
                addBtn.Location = new Point(addRow.Width - addBtn.Width - Theme.S(16), (addRow.Height - addBtn.Height) / 2);
                openBtn.Location = new Point(addBtn.Left - openBtn.Width - Theme.S(8), addBtn.Top);
            };
            Body.Controls.Add(addRow);

            _rulesHost = new Panel { BackColor = Theme.Bg, Height = Theme.S(10), Margin = new Padding(0) };
            Body.Controls.Add(_rulesHost);

            AddAction("Atualizar", () => Refresh2());
        }

        void Refresh2()
        {
            var cur = Display.Current();
            _curV.Text = cur.W > 0 ? $"{cur.W} × {cur.H}" + (cur.Freq > 0 ? $"  ·  {cur.Freq} Hz" : "") : "indisponível";
            _list = Display.Available();
            _modes.Items.Clear();
            foreach (var m in _list) _modes.Items.Add(m.ToString() + (m.Ratio != "" ? "   " + m.Ratio : ""));
            int idx = _list.FindIndex(m => m.W == cur.W && m.H == cur.H);
            if (idx >= 0) _modes.SelectedIndex = idx;
            _reco = Display.RecommendForFps();
            _recoL.Text = _reco != null
                ? $"Troque para {_reco.Value} ({_reco.Value.Ratio}). Menos pixels para a placa de vídeo desenhar = mais quadros por segundo."
                : "Sua resolução já está entre as mais leves disponíveis.";
            LoadRules();
        }

        void ApplySelected()
        {
            if (_modes.SelectedIndex < 0 || _modes.SelectedIndex >= _list.Count) return;
            var m = _list[_modes.SelectedIndex];
            if (Display.Set(m, true)) { Refresh2(); M.SetStatus($"Resolução {m} aplicada.", Theme.Good); }
            else M.SetStatus("Não foi possível aplicar essa resolução.", Theme.Warn);
        }

        void AddRule()
        {
            using (var d = new OpenFileDialog { Filter = "Jogo (*.exe)|*.exe", Title = "Escolha o executável do jogo" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                SaveRuleFor(Path.GetFileName(d.FileName));
            }
        }

        /// <summary>Mais seguro que procurar o .exe: abra o jogo e escolha o processo que está rodando de verdade.</summary>
        void AddFromOpen(Control anchor)
        {
            var menu = new ContextMenuStrip { ShowImageMargin = false };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in GameBooster.Candidates())
            {
                try
                {
                    string n = p.ProcessName;
                    if (!seen.Add(n)) continue;
                    string title = p.MainWindowTitle;
                    string label = (title.Length > 0 ? title + "  —  " : "") + n + ".exe";
                    menu.Items.Add(label, null, (s, e) => SaveRuleFor(n + ".exe"));
                }
                catch { }
                finally { p.Dispose(); }
            }
            if (menu.Items.Count == 0) { M.SetStatus("Nenhum jogo aberto encontrado. Abra o jogo primeiro e clique de novo.", Theme.Warn); return; }
            menu.Show(anchor, new Point(0, anchor.Height));
        }

        void SaveRuleFor(string exe)
        {
            if (_list.Count == 0) _list = Display.Available();
            using (var dlg = new PickModeDialog(_list, _reco))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                ResolutionWatcher.SetRule(exe, dlg.Selected);
                if (!_auto.On) { _auto.On = true; ResolutionWatcher.Enabled = true; }
                string key = ResolutionWatcher.Canonical(exe);
                M.SetStatus(ResolutionWatcher.DisplayName(key) + " usará " + dlg.Selected + " automaticamente. Se ele já estiver aberto, a troca acontece em até 3 segundos.", Theme.Good);
                LoadRules();
            }
        }

        void LoadRules()
        {
            foreach (Control c in _rulesHost.Controls.Cast<Control>().ToList()) c.Dispose();
            _rulesHost.Controls.Clear();
            var rules = ResolutionWatcher.Rules();
            int y = 0;
            if (rules.Count == 0)
                _rulesHost.Controls.Add(new Lbl("Nenhum jogo configurado ainda.", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(2), 0) });
            foreach (var r in rules)
            {
                string exe = r.Key;
                var side = new Panel { BackColor = Theme.Card, Height = Theme.S(36) };
                var opt = new FlatBtn("Opções ▾");
                var rm = new FlatBtn("Remover");
                opt.Location = new Point(0, 0); rm.Location = new Point(opt.Width + Theme.S(8), 0);
                side.Width = opt.Width + rm.Width + Theme.S(8);
                side.Controls.Add(opt); side.Controls.Add(rm);
                rm.Click += (s, e) => { ResolutionWatcher.RemoveRule(exe); LoadRules(); };
                opt.Click += (s, e) => RuleMenu(exe, r.Value, opt);

                string on = ResolutionWatcher.ScriptOn(exe), off = ResolutionWatcher.ScriptOff(exe);
                var back = ResolutionWatcher.BackMode(exe);
                string how = !ResolutionWatcher.UsesScripts(exe)
                    ? $"Automático: {r.Value}  →  volta para {(back.W > 0 ? back.ToString() : "a de antes")}"
                    : "Scripts: " + (string.IsNullOrEmpty(on) ? "—" : Path.GetFileName(on)) + "  →  " + (string.IsNullOrEmpty(off) ? "volta para a de antes" : Path.GetFileName(off));
                how += ResolutionWatcher.ForegroundOnly(exe) ? "  ·  só em primeiro plano" : "  ·  enquanto estiver aberto";
                if (exe == "robloxplayerbeta") how += "  ·  inclui launcher, Bloxstrap e versão da Store";
                if (ResolutionWatcher.ActiveExe == exe) how += "  ·  ATIVO agora";
                var row = new Row(ResolutionWatcher.DisplayName(exe), how, side) { Location = new Point(0, y), Width = _rulesHost.Width, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
                _rulesHost.Controls.Add(row);
                row.PerformLayout();
                y += row.Height + Theme.S(8);
            }
            _rulesHost.Height = Math.Max(Theme.S(26), y);
            Body.PerformLayout();
        }

        void RuleMenu(string exe, ScreenMode mode, Control anchor)
        {
            if (_list.Count == 0) _list = Display.Available();
            var m = new ContextMenuStrip { ShowImageMargin = true };
            Func<string, bool, EventHandler, ToolStripMenuItem> item = (t, chk, h) => new ToolStripMenuItem(t, null, h) { Checked = chk };

            // Como trocar
            bool scripts = ResolutionWatcher.UsesScripts(exe);
            var how = new ToolStripMenuItem("Como trocar");
            how.DropDownItems.Add(item("Automático — o DE Optimizer troca e volta sozinho", !scripts, (s, e) =>
            { ResolutionWatcher.SetScripts(exe, "", ""); LoadRules(); M.SetStatus("Modo automático: o próprio DE Optimizer troca a resolução (igual ao QRes).", Theme.Good); }));
            how.DropDownItems.Add(item("Executar .bat quando o jogo ABRIR…", !string.IsNullOrEmpty(ResolutionWatcher.ScriptOn(exe)), (s, e) => PickScript(exe, true)));
            how.DropDownItems.Add(item("Executar .bat quando o jogo FECHAR…", !string.IsNullOrEmpty(ResolutionWatcher.ScriptOff(exe)), (s, e) => PickScript(exe, false)));
            m.Items.Add(how);

            // Resolução do jogo
            var tgt = new ToolStripMenuItem("Resolução do jogo (" + mode + ")");
            foreach (var md in _list)
            {
                var x = md;
                tgt.DropDownItems.Add(item(x + (x.Ratio != "" ? "   " + x.Ratio : ""), x.W == mode.W && x.H == mode.H, (s, e) => { ResolutionWatcher.SetRule(exe, x); LoadRules(); }));
            }
            m.Items.Add(tgt);

            // Voltar para
            var back = ResolutionWatcher.BackMode(exe);
            var bk = new ToolStripMenuItem("Voltar para (" + (back.W > 0 ? back.ToString() : "automático") + ")");
            bk.DropDownItems.Add(item("Automático — a resolução de antes do jogo", back.W == 0, (s, e) => { ResolutionWatcher.SetBackMode(exe, null); LoadRules(); }));
            bk.DropDownItems.Add(new ToolStripSeparator());
            foreach (var md in _list)
            {
                var x = md;
                bk.DropDownItems.Add(item(x + (x.Ratio != "" ? "   " + x.Ratio : ""), back.W == x.W && back.H == x.H, (s, e) => { ResolutionWatcher.SetBackMode(exe, x); LoadRules(); }));
            }
            m.Items.Add(bk);

            // Quando
            bool fg = ResolutionWatcher.ForegroundOnly(exe);
            var when = new ToolStripMenuItem("Quando usar a resolução do jogo");
            when.DropDownItems.Add(item("Sempre que o jogo estiver aberto", !fg, (s, e) => { ResolutionWatcher.SetForegroundOnly(exe, false); LoadRules(); }));
            when.DropDownItems.Add(item("Só com o jogo em primeiro plano (minimizou ou trocou de janela = volta ao normal)", fg, (s, e) => { ResolutionWatcher.SetForegroundOnly(exe, true); LoadRules(); }));
            m.Items.Add(when);

            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Testar agora (troca e volta em 8 segundos)", null, async (s, e) =>
            {
                var orig = Display.Current();
                M.SetStatus("Testando a regra de " + ResolutionWatcher.DisplayName(exe) + "…");
                bool ok = await Task.Run(() => ResolutionWatcher.ApplyRule(exe, mode));
                Refresh2();
                M.SetStatus(ok ? $"Agora: {Display.Current()}. Voltando em 8 segundos…" : "Não funcionou: veja se o .bat existe ou escolha outra resolução.", ok ? Theme.Good : Theme.Warn);
                await Task.Delay(8000);
                await Task.Run(() => ResolutionWatcher.RevertRule(exe, orig, mode));
                Refresh2();
                M.SetStatus("Teste concluído: resolução de volta para " + Display.Current() + ".", Theme.Good);
            });
            m.Show(anchor, new Point(0, anchor.Height));
        }

        void PickScript(string exe, bool open)
        {
            using (var d = new OpenFileDialog { Filter = "Script ou programa (*.bat;*.cmd;*.exe)|*.bat;*.cmd;*.exe", Title = open ? "Script para quando o jogo abrir (ex.: 640x480.bat)" : "Script para quando o jogo fechar (ex.: 1920x1080.bat)" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (open) ResolutionWatcher.SetScripts(exe, d.FileName, null); else ResolutionWatcher.SetScripts(exe, null, d.FileName);
                if (!_auto.On) { _auto.On = true; ResolutionWatcher.Enabled = true; }
                M.SetStatus((open ? "Ao abrir " : "Ao fechar ") + ResolutionWatcher.DisplayName(exe) + ", vou executar " + Path.GetFileName(d.FileName) + ".", Theme.Good);
                LoadRules();
            }
        }

        public override void OnShown() => Refresh2();
    }

    // ───────────────────────────── PROGRAMAS (desinstalador) ─────────────────────────────
    public class ProgramsPage : Page
    {
        readonly MainForm M;
        readonly Panel _host, _bar;
        readonly DarkList _list;
        readonly TextBox _search;
        List<InstalledApp> _apps = new List<InstalledApp>();

        public ProgramsPage(MainForm m) : base("Programas", "Desinstale programas e libere espaço (como o Geek Uninstaller)")
        {
            M = m;
            Controls.Remove(Body);
            _host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            int padL = Theme.S(28), padR = Theme.S(20), barH = Theme.S(52);

            _bar = new Panel { BackColor = Theme.Bg };
            var sl = new Lbl("Buscar:", Theme.Body, Theme.Muted) { Location = new Point(0, Theme.S(14)) };
            _search = new TextBox { BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.CardHover, ForeColor = Theme.Text, Width = Theme.S(280), Location = new Point(Theme.S(60), Theme.S(10)), Font = Theme.Body };
            _search.TextChanged += (s, e) => Filter();
            _bar.Controls.Add(sl); _bar.Controls.Add(_search);

            _list = new DarkList();
            _list.Columns.Add("Programa", Theme.S(330));
            _list.Columns.Add("Fabricante", Theme.S(240));
            _list.Columns.Add("Versão", Theme.S(120));
            _list.Columns.Add("Tamanho", Theme.S(100), HorizontalAlignment.Right);
            _list.Columns.Add("Instalado", Theme.S(110));
            _list.DoubleClick += async (s, e) => await Uninstall(false);

            _host.Controls.Add(_list);
            _host.Controls.Add(_bar);
            _host.Resize += (s, e) =>
            {
                _bar.SetBounds(padL, 0, _host.Width - padL - padR, barH);
                _list.SetBounds(padL, barH, _host.Width - padL - padR, _host.Height - barH - Theme.S(12));
                _list.FitColumns(2.4f, 1.8f, 0, 0, 0);
            };
            Controls.Add(_host);
            _host.BringToFront();

            AddAction("Atualizar", () => Reload());
            AddAction("Forçar remoção", async () => await ForceRemove());
            AddAction("Desinstalação profunda", async () => await Uninstall(true));
            AddAction("Desinstalar", async () => await Uninstall(false), true);
        }

        async Task ForceRemove()
        {
            var a = (_list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : null)?.Tag as InstalledApp;
            if (a == null) { M.SetStatus("Selecione um programa na lista."); return; }
            if (MessageBox.Show(this,
                "FORÇAR A REMOÇÃO de \"" + a.Name + "\"\n\n" +
                "Isto NÃO abre o desinstalador do programa. O DE Optimizer vai fechar o programa e apagar " +
                "direto as pastas e as chaves de registro dele.\n\n" +
                "Use quando o programa não desinstala normalmente ou já está quebrado. As pastas vão para a Lixeira " +
                "e o registro é salvo em backup antes.\n\nContinuar?",
                "Forçar remoção", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            M.SetStatus("Fechando o programa e procurando tudo de " + a.Name + "…");
            var left = await Task.Run(() => { Leftovers.KillProcesses(a); return Leftovers.Scan(a); });
            if (left.Count == 0) { M.SetStatus("Nada encontrado para remover de " + a.Name + ".", Theme.Warn); return; }

            using (var dlg = new LeftoverDialog(a.Name, left, true))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) { M.SetStatus("Remoção forçada cancelada."); return; }
                M.SetStatus("Removendo " + a.Name + "…");
                var r = await Task.Run(() => Leftovers.Remove(left, a.Name));
                M.SetStatus($"Remoção forçada concluída: {r.folders} pastas e {r.keys} chaves. Pastas foram para a Lixeira; o registro ficou em backup.", Theme.Good);
                Reload();
            }
        }

        void Reload()
        {
            M.SetStatus("Lendo a lista de programas…");
            _apps = Programs.List();
            Filter();
            M.SetStatus(_apps.Count + " programas instalados.");
        }

        void Filter()
        {
            string q = _search.Text.Trim();
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var a in _apps.Where(a => q.Length == 0 || a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (a.Publisher ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var it = new ListViewItem(a.Name) { Tag = a };
                it.SubItems.Add(a.Publisher ?? "");
                it.SubItems.Add(a.Version ?? "");
                it.SubItems.Add(a.SizeText);
                it.SubItems.Add(a.Installed?.ToString("dd/MM/yyyy") ?? "");
                _list.Items.Add(it);
            }
            _list.EndUpdate();
        }

        async Task Uninstall(bool deep)
        {
            var a = (_list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : null)?.Tag as InstalledApp;
            if (a == null) { M.SetStatus("Selecione um programa na lista."); return; }
            string msg = deep
                ? "Desinstalação profunda de \"" + a.Name + "\":\n\n1) O desinstalador do próprio programa será aberto — conclua-o.\n2) Depois, o DE Optimizer procura pastas e chaves de registro que sobraram e deixa você escolher o que remover.\n\nContinuar?"
                : "Desinstalar \"" + a.Name + "\"?\n\nO assistente de desinstalação do próprio programa será aberto.";
            if (MessageBox.Show(this, msg, "DE Optimizer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            if (!Programs.Uninstall(a)) { M.SetStatus("Não foi possível iniciar a desinstalação de " + a.Name + ".", Theme.Warn); return; }
            if (!deep) { M.SetStatus("Abrindo o desinstalador de " + a.Name + "… depois clique em Atualizar.", Theme.Good); return; }

            MessageBox.Show(this, "Conclua a desinstalação na janela do programa.\n\nQuando terminar, clique em OK para procurar os resquícios.",
                "Desinstalação profunda", MessageBoxButtons.OK, MessageBoxIcon.Information);
            M.SetStatus("Procurando resquícios de " + a.Name + "…");
            var left = await Task.Run(() => Leftovers.Scan(a));
            if (left.Count == 0) { M.SetStatus("Nenhum resquício encontrado de " + a.Name + ".", Theme.Good); Reload(); return; }

            using (var dlg = new LeftoverDialog(a.Name, left))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) { M.SetStatus("Remoção de resquícios cancelada."); return; }
                M.SetStatus("Removendo resquícios…");
                var r = await Task.Run(() => Leftovers.Remove(left, a.Name));
                M.SetStatus($"Resquícios removidos: {r.folders} pastas e {r.keys} chaves. Pastas foram para a Lixeira; o registro foi salvo em backup antes.", Theme.Good);
                Reload();
            }
        }

        public override void OnShown() { if (_apps.Count == 0) Reload(); }
    }

    /// <summary>Lista os resquícios encontrados para o usuário escolher o que apagar.</summary>
    public class LeftoverDialog : Form
    {
        readonly List<Leftover> _items;
        readonly DarkList _list;

        public LeftoverDialog(string appName, List<Leftover> items, bool force = false)
        {
            _items = items;
            Text = "Resquícios"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Card; ForeColor = Theme.Text; ClientSize = new Size(Theme.S(640), Theme.S(500)); ShowInTaskbar = false;
            Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); };

            Controls.Add(new Lbl((force ? "Forçar remoção de " : "Resquícios de ") + appName, Theme.H2, Theme.Text) { Location = new Point(Theme.S(24), Theme.S(20)) });
            Controls.Add(new Lbl($"{items.Count} itens encontrados. Marque o que remover.",
                Theme.Small, Theme.Muted) { Location = new Point(Theme.S(24), Theme.S(50)) });

            _list = new DarkList { CheckBoxes = true, Location = new Point(Theme.S(24), Theme.S(80)), Size = new Size(Theme.S(592), Theme.S(330)) };
            _list.Columns.Add("Tipo", Theme.S(70));
            _list.Columns.Add("Local", Theme.S(430));
            _list.Columns.Add("Tamanho", Theme.S(86), HorizontalAlignment.Right);
            foreach (var it in items)
            {
                var lvi = new ListViewItem(it.IsFolder ? "Pasta" : "Registro") { Checked = it.Selected, Tag = it };
                lvi.SubItems.Add(it.Path);
                lvi.SubItems.Add(it.IsFolder && it.SizeKB > 0 ? Cleaner.Fmt(it.SizeKB * 1024) : "");
                _list.Items.Add(lvi);
            }
            _list.ItemChecked += (s, e) => { if (e.Item.Tag is Leftover lo) lo.Selected = e.Item.Checked; };
            Controls.Add(_list);

            var warn = new Lbl("As pastas vão para a Lixeira (dá para recuperar). As chaves de registro são salvas num backup .reg antes de apagar.",
                Theme.Small, Theme.Warn, false) { Location = new Point(Theme.S(24), Theme.S(420)), Size = new Size(Theme.S(592), Theme.S(34)) };
            Controls.Add(warn);

            var ok = new FlatBtn("Remover marcados", true) { Location = new Point(Theme.S(468), Theme.S(458)), Width = Theme.S(148) };
            ok.Fill = Color.FromArgb(120, 50, 52);
            var cancel = new FlatBtn("Cancelar") { Location = new Point(Theme.S(360), Theme.S(458)), Width = Theme.S(100) };
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(ok); Controls.Add(cancel);
        }
    }

    /// <summary>Diálogo simples para escolher uma resolução.</summary>
    public class PickModeDialog : Form
    {
        public ScreenMode Selected;
        public PickModeDialog(List<ScreenMode> modes, ScreenMode? reco)
        {
            Text = "Resolução"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Card; ForeColor = Theme.Text; ClientSize = new Size(Theme.S(360), Theme.S(200)); ShowInTaskbar = false;
            Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); };
            Controls.Add(new Lbl("Qual resolução este jogo deve usar?", Theme.Bold, Theme.Text) { Location = new Point(Theme.S(20), Theme.S(20)) });
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.CardHover, ForeColor = Theme.Text, Width = Theme.S(320), Location = new Point(Theme.S(20), Theme.S(56)) };
            foreach (var m in modes) combo.Items.Add(m.ToString() + (m.Ratio != "" ? "   " + m.Ratio : "") + (reco != null && m.Equals(reco.Value) ? "   ★ recomendada" : ""));
            combo.SelectedIndex = reco != null ? Math.Max(0, modes.FindIndex(m => m.Equals(reco.Value))) : 0;
            Controls.Add(combo);
            var ok = new FlatBtn("Confirmar", true) { Location = new Point(Theme.S(232), Theme.S(140)), Width = Theme.S(108) };
            var cancel = new FlatBtn("Cancelar") { Location = new Point(Theme.S(118), Theme.S(140)), Width = Theme.S(106) };
            ok.Click += (s, e) => { Selected = modes[combo.SelectedIndex]; DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(ok); Controls.Add(cancel);
        }
    }

    // ───────────────────────────── NAVEGADOR (estilo Firemin, para qualquer navegador) ─────────────────────────────
    public class BrowserPage : Page
    {
        readonly MainForm M;
        readonly Lbl _val, _res;
        readonly DarkList _list;
        readonly Toggle _auto, _skip, _bg, _apps;
        readonly ComboBox _interval;
        readonly List<TweakRow> _tweaks = new List<TweakRow>();
        readonly System.Windows.Forms.Timer _t;
        bool _loading;

        static readonly (string label, int sec)[] Intervals = { ("15 s", 15), ("30 s", 30), ("1 min", 60), ("2 min", 120), ("5 min", 300) };

        public BrowserPage(MainForm m) : base("Navegador", "Otimiza qualquer navegador como o Firemin: Chrome, Edge, Firefox, Opera, Brave, Vivaldi…")
        {
            M = m;
            var c = new Card { Height = Theme.S(110), Margin = new Padding(0, 0, 0, Theme.S(12)) };
            c.Controls.Add(new Lbl("RAM USADA PELOS NAVEGADORES", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(18), Theme.S(16)) });
            _val = new Lbl("—", Theme.Big, Theme.Text) { Location = new Point(Theme.S(16), Theme.S(34)) };
            _res = new Lbl("", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(18), Theme.S(82)) };
            var now = new FlatBtn("Otimizar agora", true);
            now.Click += async (s, e) => await TrimNow(now);
            c.Controls.AddRange(new Control[] { _val, _res, now });
            c.Resize += (s, e) => now.Location = new Point(c.Width - now.Width - Theme.S(18), Theme.S(24));
            Body.Controls.Add(c);

            Section("Navegadores e apps encontrados");
            _list = new DarkList { Height = Theme.S(190), Margin = new Padding(0, 0, 0, Theme.S(6)) };
            _list.Columns.Add("Navegador", Theme.S(240));
            _list.Columns.Add("Situação", Theme.S(200));
            _list.Columns.Add("Processos", Theme.S(90), HorizontalAlignment.Right);
            _list.Columns.Add("RAM", Theme.S(110), HorizontalAlignment.Right);
            _list.Resize += (s, e) => _list.FitColumns(1.5f, 1.3f, 0, 0);
            Body.Controls.Add(_list);

            Section("Automático (enquanto o DE Optimizer estiver aberto ou na bandeja)");
            _interval = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.CardHover, ForeColor = Theme.Text, Width = Theme.S(74) };
            foreach (var iv in Intervals) _interval.Items.Add(iv.label);
            int cur = Array.FindIndex(Intervals, x => x.sec == BrowserOptimizer.IntervalSec);
            _interval.SelectedIndex = cur >= 0 ? cur : 1;
            _interval.SelectedIndexChanged += (s, e) => BrowserOptimizer.IntervalSec = Intervals[Math.Max(0, _interval.SelectedIndex)].sec;
            _auto = new Toggle { On = BrowserOptimizer.Enabled };
            var host = new Panel { BackColor = Theme.Card, Size = new Size(_interval.Width + _auto.Width + Theme.S(14), Theme.S(28)) };
            _interval.Location = new Point(0, Theme.S(2)); _auto.Location = new Point(_interval.Width + Theme.S(14), Theme.S(2));
            host.Controls.Add(_interval); host.Controls.Add(_auto);
            Body.Controls.Add(new Row("Liberar RAM dos navegadores automaticamente", "A cada intervalo escolhido, devolve ao Windows a memória que o navegador segura sem usar (técnica do Firemin). Abas não fecham.", host));
            _auto.Toggled += (s, e) =>
            {
                BrowserOptimizer.Enabled = _auto.On;
                M.SetStatus(_auto.On ? "Otimização de navegadores ligada." : "Otimização de navegadores desligada — prioridades restauradas.", _auto.On ? Theme.Good : (Color?)null);
            };

            _skip = new Toggle { On = BrowserOptimizer.SkipActive };
            _skip.Toggled += (s, e) => BrowserOptimizer.SkipActive = _skip.On;
            Body.Controls.Add(new Row("Não mexer no navegador que você está usando", "Evita pequenas travadas: só otimiza navegadores que estão minimizados ou atrás de outra janela.", _skip));

            _bg = new Toggle { On = BrowserOptimizer.Background };
            _bg.Toggled += (s, e) => BrowserOptimizer.Background = _bg.On;
            Body.Controls.Add(new Row("Navegador em segundo plano gasta menos CPU", "Quando você sai do navegador (ex.: abre um jogo), ele recebe prioridade abaixo do normal e o Modo Eficiência do Windows. Volta ao normal ao clicar nele.", _bg));

            _apps = new Toggle { On = BrowserOptimizer.IncludeApps };
            _apps.Toggled += (s, e) => { BrowserOptimizer.IncludeApps = _apps.On; Refresh2(); };
            Body.Controls.Add(new Row("Incluir Discord, Spotify, Teams, WhatsApp e WebView2", "Esses apps são feitos com o mesmo motor do Chrome e também acumulam RAM.", _apps));

            Section("Configurações dos navegadores (valem para sempre, até desfazer)");
            foreach (var id in new[] { "browsersbg", "browsertabs" })
            {
                var t = Catalog.Available.FirstOrDefault(x => x.Id == id);
                if (t == null) continue;
                var r = new TweakRow(t);
                r.Tg.Toggled += async (s, e) => { r.Tg.Busy = true; await M.SetTweak(t, r.Tg.On); };
                _tweaks.Add(r);
                Body.Controls.Add(r);
            }
            var clean = new FlatBtn("Abrir Limpeza");
            clean.Click += (s, e) => M.GoTo("Limpeza");
            Body.Controls.Add(new Row("Limpar cache e arquivos temporários dos navegadores", "Fica na aba Limpeza, com cadeado para não apagar histórico e logins.", clean));

            AddAction("Atualizar", Refresh2);
            M.StateChanged += Sync;

            _t = new System.Windows.Forms.Timer { Interval = 3000 };
            _t.Tick += (s, e) => { if (Visible) Refresh2(); };
            _t.Start();
        }

        async Task TrimNow(FlatBtn b)
        {
            b.Enabled = false; _res.ForeColor = Theme.Muted; _res.Text = "Otimizando navegadores…";
            double mb = await Task.Run(() => BrowserOptimizer.TrimNow(false));
            _res.ForeColor = Theme.Good;
            _res.Text = mb >= 1 ? $"{mb:0} MB liberados agora." : "Os navegadores já estavam enxutos (ou nenhum está aberto).";
            M.SetStatus(_res.Text, Theme.Good);
            b.Enabled = true;
            Refresh2();
        }

        void Refresh2()
        {
            if (_loading) return;
            _loading = true;
            Task.Run(() => BrowserOptimizer.Snapshot()).ContinueWith(t =>
            {
                _loading = false;
                if (IsDisposed || t.IsFaulted) return;
                try { BeginInvoke((Action)(() => Render(t.Result))); } catch { }
            });
        }

        void Render(List<BrowserInfo> list)
        {
            bool showApps = BrowserOptimizer.IncludeApps;
            var shown = list.Where(b => !b.IsApp || showApps || b.Processes > 0).ToList();
            double ram = shown.Where(b => !b.IsApp || showApps).Sum(b => b.RamMB);
            int procs = shown.Where(b => !b.IsApp || showApps).Sum(b => b.Processes);
            _val.Text = procs == 0 ? "Nenhum navegador aberto" : (ram >= 1024 ? $"{ram / 1024:0.0} GB" : $"{ram:0} MB") + $"  em {procs} processos";
            if (!_res.Text.Contains("liberados agora") && !_res.Text.Contains("enxutos"))
            {
                _res.ForeColor = Theme.Muted;
                _res.Text = BrowserOptimizer.Enabled
                    ? $"Automático ligado · liberado nesta sessão: {BrowserOptimizer.TotalFreedMB:0} MB" +
                      (BrowserOptimizer.LastTrim > DateTime.MinValue ? $" · última vez {BrowserOptimizer.LastTrim:HH:mm:ss}" : "") +
                      (BrowserOptimizer.ManagedCount > 0 ? $" · {BrowserOptimizer.ManagedCount} processos em modo econômico" : "")
                    : "Automático desligado — ligue abaixo para manter os navegadores leves sozinho.";
            }

            int top = _list.TopItem?.Index ?? 0;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var b in shown)
            {
                string st = b.Processes == 0 ? "Fechado" : b.Foreground ? "Aberto · em uso agora" : "Aberto · em segundo plano";
                if (b.IsApp && !showApps) st += " (não otimizado)";
                var it = new ListViewItem(new[] { b.Name, st, b.Processes == 0 ? "—" : b.Processes.ToString(), b.Processes == 0 ? "—" : (b.RamMB >= 1024 ? $"{b.RamMB / 1024:0.0} GB" : $"{b.RamMB:0} MB") });
                it.ForeColor = b.Processes == 0 ? Theme.Muted : Theme.Text;
                _list.Items.Add(it);
            }
            _list.EndUpdate();
            try { if (top > 0 && top < _list.Items.Count) _list.TopItem = _list.Items[top]; } catch { }
        }

        void Sync()
        {
            if (InvokeRequired) { BeginInvoke((Action)Sync); return; }
            foreach (var r in _tweaks)
            {
                if (!M.StateLoaded) { r.Tg.Busy = true; continue; }
                r.Tg.On = M.State.TryGetValue(r.T.Id, out var s) && s;
                r.Tg.Busy = M.Busy;
            }
        }

        public override void OnShown() { Sync(); Refresh2(); }
    }
}
