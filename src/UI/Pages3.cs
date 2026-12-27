using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using DEOptimizer.Core;

namespace DEOptimizer.UI
{
    // ───────────────────────────── MEMÓRIA › SEGUNDO PLANO ─────────────────────────────
    /// <summary>Mostra o que está aberto, explica o que é e deixa encerrar agora ou para sempre.</summary>
    public class BackgroundPage : Page
    {
        readonly MainForm M;
        readonly Panel _host;
        readonly Segments _seg;
        readonly DarkList _list;
        readonly Card _info;
        readonly Lbl _name, _what, _path, _empty;
        readonly FlatBtn _forever, _end, _search, _free;
        readonly Timer _t;
        List<ProcGroup> _all = new List<ProcGroup>();
        bool _loading, _working, _filling;
        string _selKey;

        static readonly string[] Subs =
        {
            "Abertos sem nenhuma janela. É aqui que ficam os esquecidos",
            "Programas que você está usando agora",
            "Partes do Windows e do antivírus. Não dá para encerrar por aqui",
            "O que você encerrou para sempre. Dá para liberar de novo"
        };

        public BackgroundPage(MainForm m) : base("", Subs[0])
        {
            M = m;
            Controls.Remove(Body);
            _host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            _seg = new Segments(new[] { "Escondidos", "Em uso", "Protegidos", "Bloqueados" }) { Location = new Point(0, 0) };
            _seg.Changed += i => { SubL.Text = Subs[i]; _selKey = null; Fill(); };

            _list = new DarkList { MultiSelect = false };
            _list.Columns.Add("Programa", Theme.S(230));
            _list.Columns.Add("O que é", Theme.S(360));
            _list.Columns.Add("Processos", Theme.S(92), HorizontalAlignment.Right);
            _list.Columns.Add("RAM", Theme.S(90), HorizontalAlignment.Right);
            _list.SelectedIndexChanged += (s, e) => { if (!_filling) { _selKey = KeyOfSelected(); ShowInfo(); } };
            _empty = new Lbl("Lendo os programas abertos…", Theme.Body, Theme.Muted, false) { BackColor = Theme.Card, TextAlign = ContentAlignment.MiddleCenter };

            _info = new Card();
            _name = new Lbl("", Theme.Bold, Theme.Text, false) { AutoEllipsis = true };
            _what = new Lbl("", Theme.Small, Theme.Muted, false) { AutoEllipsis = true };
            _path = new Lbl("", Theme.Small, Theme.Muted, false) { AutoEllipsis = true };
            _search = new FlatBtn("O que é isso?");
            new ToolTip().SetToolTip(_search, "Pesquisa o nome do programa no Google.");
            _search.Click += (s, e) => Search();
            _info.Controls.AddRange(new Control[] { _name, _what, _path, _search });
            _info.Resize += (s, e) =>
            {
                _search.Location = new Point(_info.Width - _search.Width - Theme.S(16), (_info.Height - _search.Height) / 2);
                int w = Math.Max(50, _search.Left - Theme.S(28));
                _name.SetBounds(Theme.S(16), Theme.S(12), w, Theme.S(20));
                _what.SetBounds(Theme.S(16), Theme.S(34), w, Theme.S(18));
                _path.SetBounds(Theme.S(16), Theme.S(54), w, Theme.S(18));
            };

            _host.Controls.AddRange(new Control[] { _seg, _empty, _list, _info });
            _host.Resize += (s, e) => Place();
            Controls.Add(_host); _host.BringToFront();

            _forever = AddAction("Encerrar para sempre", async () => await Block(), true);
            _end = AddAction("Só agora", async () => await EndNow());
            new ToolTip().SetToolTip(_end, "Encerra agora. O programa pode voltar a abrir sozinho depois.");
            _free = AddAction("Liberar de novo", async () => await Unblock(), true);

            _t = new Timer { Interval = 5000 };
            _t.Tick += (s, e) => { if (Visible && _host.IsHandleCreated && Parent != null) Reload(); };
            _t.Start();
            ShowInfo();
        }

        void Place()
        {
            int w = _host.Width - Theme.S(12), top = Theme.S(48), ih = Theme.S(84), h = _host.Height - top - ih - Theme.S(24);
            _list.SetBounds(0, top, w, h); _empty.SetBounds(0, top, w, h);
            _info.SetBounds(0, top + h + Theme.S(12), w, ih);
            _list.FitColumns(1.3f, 2.2f, 0, 0);
        }

        object Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag : null;
        string KeyOfSelected() => Selected is ProcGroup g ? g.Key : (Selected as BlockedApp)?.Id;

        void Reload()
        {
            if (_loading || _working) return;
            _loading = true;
            Task.Run(() => Background.List()).ContinueWith(t =>
            {
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _loading = false;
                        if (t.IsFaulted) { Log.Error("Background.List", t.Exception.InnerException); return; }
                        _all = t.Result; Fill();
                    }));
                }
                catch { _loading = false; }
            });
        }

        void Fill()
        {
            int tab = _seg.SelectedIndex;
            var rows = new List<ListViewItem>();
            if (tab == 3)
            {
                foreach (var b in Background.Blocked.OrderBy(x => x.Name))
                    rows.Add(new ListViewItem(new[] { b.Name, b.Stopped > 0 ? $"Tentou voltar {b.Stopped} {(b.Stopped == 1 ? "vez" : "vezes")} e foi encerrado" : "Não voltou desde então", "", "" }) { Tag = b });
            }
            else
            {
                foreach (var g in _all.Where(x => (int)x.Kind == tab && x.WhyProtected != "É o próprio DE Optimizer."))
                    rows.Add(new ListViewItem(new[] { g.Name, tab == 2 ? g.WhyProtected : g.What, g.Pids.Count.ToString(), Cleaner.Fmt(g.Ram) }) { Tag = g });
            }

            _empty.Text = tab == 3 ? "Nada bloqueado. Use \"Encerrar para sempre\" em um programa." : _all.Count == 0 ? "Lendo os programas abertos…" : "Nenhum programa aqui.";
            _empty.Visible = rows.Count == 0; _list.Visible = rows.Count > 0;
            int top = _list.Items.Count > 0 ? _list.TopItem?.Index ?? 0 : 0;
            _filling = true;
            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Items.AddRange(rows.ToArray());
            foreach (ListViewItem it in _list.Items)
                if (_selKey != null && (it.Tag is ProcGroup g ? g.Key : ((BlockedApp)it.Tag).Id) == _selKey) { it.Selected = true; break; }
            _list.EndUpdate();
            try { if (top > 0 && top < _list.Items.Count) _list.TopItem = _list.Items[top]; } catch { }
            _filling = false;
            _list.FitColumns(1.3f, 2.2f, 0, 0);
            ShowInfo();
        }

        void ShowInfo()
        {
            int tab = _seg.SelectedIndex;
            var g = Selected as ProcGroup; var b = Selected as BlockedApp;
            _forever.Visible = _end.Visible = tab < 2; _free.Visible = tab == 3;
            _forever.Enabled = _end.Enabled = g != null && g.WhyProtected == null && !_working;
            _free.Enabled = b != null && !_working;
            _search.Visible = g != null || b != null;
            _what.ForeColor = g?.Caution != null && g.WhyProtected == null ? Theme.Warn : Theme.Muted;
            if (g != null)
            {
                _name.Text = g.Name + "  (" + g.Exe + ")";
                _what.Text = g.WhyProtected ?? (g.Caution != null ? "Cuidado: " + g.Caution : g.What + ".");
                _path.Text = g.Path;
            }
            else if (b != null)
            {
                _name.Text = b.Name + "  (" + b.Exe + ")";
                _what.Text = b.Undo.Count == 0 ? "Encerrado sempre que ficar escondido por mais de 1 minuto." : string.Join("  ·  ", b.Undo.Select(Background.Explain).Distinct());
                _path.Text = b.Path;
            }
            else { _name.Text = "Escolha um programa da lista"; _what.Text = "Aqui aparece o que ele é e onde está instalado."; _path.Text = ""; }
        }

        void Search()
        {
            var g = Selected as ProcGroup; var b = Selected as BlockedApp;
            string q = g != null ? g.Exe + " " + (g.Company ?? g.Name) : b != null ? b.Exe + " " + b.Name : null;
            if (q == null) return;
            try { Process.Start(new ProcessStartInfo("https://www.google.com/search?q=" + Uri.EscapeDataString("o que é " + q + " processo do Windows")) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("Pesquisar processo", ex); M.SetStatus("Não deu para abrir o navegador.", Theme.Warn); }
        }

        void SetWorking(bool on) { _working = on; ShowInfo(); }

        static string UnsavedNote(ProcGroup g) => g.Kind == ProcKind.Open ? "\n\nEle está em uso: salve antes o que estiver fazendo nele." : "";
        static string CautionNote(ProcGroup g) => g.Caution != null ? "\n\nCuidado: " + g.Caution : "";

        async Task EndNow()
        {
            if (!(Selected is ProcGroup g) || _working) return;
            if ((g.Caution != null || g.Kind == ProcKind.Open) &&
                MessageBox.Show(this, "Encerrar \"" + g.Name + "\" agora?" + CautionNote(g) + UnsavedNote(g), "DE Optimizer", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            SetWorking(true);
            bool ok = await Task.Run(() => Background.End(g.Key));
            SetWorking(false);
            M.SetStatus(ok ? g.Name + " foi encerrado. " + Cleaner.Fmt(g.Ram) + " de RAM a menos em uso." : "Não deu para encerrar " + g.Name + " por completo. Veja o log.", ok ? Theme.Good : Theme.Warn);
            Reload();
        }

        async Task Block()
        {
            if (!(Selected is ProcGroup g) || _working) return;
            SetWorking(true);
            M.SetStatus("Procurando o que abre " + g.Name + " sozinho…");
            List<string> plan = null;
            try { plan = await Task.Run(() => Background.Plan(g.Path)); } catch (Exception ex) { Log.Error("Background.Plan", ex); }
            if (plan == null) { SetWorking(false); M.SetStatus("Não deu para analisar " + g.Name + ". Veja o log.", Theme.Warn); return; }
            string found = plan.Count == 0 ? "" : "\n• " + string.Join("\n• ", plan.Select(Background.Explain).Distinct());
            var r = MessageBox.Show(this, "Encerrar \"" + g.Name + "\" para sempre?\n\n• Fecha agora" + found +
                "\n• Se voltar escondido, é encerrado depois de 1 minuto (com o DE Optimizer aberto ou perto do relógio)" +
                "\n\nSe você mesmo abrir o programa, ele funciona normalmente. Para desfazer, use a aba Bloqueados." + CautionNote(g) + UnsavedNote(g),
                "DE Optimizer", MessageBoxButtons.YesNo, g.Caution != null || g.Kind == ProcKind.Open ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) { SetWorking(false); M.SetStatus("Nada foi mudado."); return; }
            bool ok = false;
            try { ok = await Task.Run(() => Background.Block(g, plan)); } catch (Exception ex) { Log.Error("Background.Block", ex); }
            SetWorking(false);
            M.SetStatus(ok ? g.Name + " foi encerrado e não volta mais sozinho." : g.Name + " foi bloqueado, mas ainda não fechou. Reinicie o PC para concluir.", ok ? Theme.Good : Theme.Warn);
            Reload();
        }

        async Task Unblock()
        {
            if (!(Selected is BlockedApp b) || _working) return;
            SetWorking(true);
            bool ok = false;
            try { ok = await Task.Run(() => Background.Unblock(b.Id)); } catch (Exception ex) { Log.Error("Background.Unblock", ex); }
            SetWorking(false);
            M.SetStatus(ok ? b.Name + " foi liberado e volta a funcionar como antes." : "Parte de " + b.Name + " não voltou ao normal. Tente de novo.", ok ? Theme.Good : Theme.Warn);
            Fill();
        }

        public override void OnShown() { Fill(); Reload(); }
    }

    // ───────────────────────────── JOGOS › INTERNET ─────────────────────────────
    public class NetPage : Page
    {
        readonly MainForm M;
        readonly Lbl _val, _sub;
        readonly Meter _meter;
        readonly FlatBtn _go;
        readonly Stack _res;
        bool _working;

        public NetPage(MainForm m) : base("", "Veja se a lentidão no jogo vem da internet")
        {
            M = m;
            var c = new Card { Height = Theme.S(110), Margin = new Padding(0, 0, 0, Theme.S(12)) };
            _val = new Lbl("Teste sua conexão", Theme.H1, Theme.Text) { Location = new Point(Theme.S(13), Theme.S(18)) };
            _sub = new Lbl("Leva cerca de 10 segundos. Feche downloads e vídeos antes.", Theme.Small, Theme.Muted, false) { Location = new Point(Theme.S(16), Theme.S(56)), Height = Theme.S(18), AutoEllipsis = true };
            _meter = new Meter { Location = new Point(Theme.S(16), Theme.S(86)), Visible = false };
            _go = new FlatBtn("Testar agora", true);
            _go.Click += async (s, e) => await Run();
            c.Controls.AddRange(new Control[] { _val, _sub, _meter, _go });
            c.Resize += (s, e) => { _go.Location = new Point(c.Width - _go.Width - Theme.S(16), Theme.S(24)); _sub.Width = Math.Max(50, _go.Left - Theme.S(28)); _meter.Width = c.Width - Theme.S(32); };
            Body.Controls.Add(c);
            _res = new Stack { Scrollable = false, Padding = new Padding(0), Margin = new Padding(0) };
            Body.Controls.Add(_res);
        }

        void Verdict(string title, string sub, Color c) { _val.Text = title; _val.ForeColor = c; _sub.Text = sub; }

        async Task Run()
        {
            if (_working) return;
            _working = true; _go.Enabled = false;
            foreach (Control x in _res.Controls.Cast<Control>().ToList()) x.Dispose();
            _res.Controls.Clear(); _res.PerformLayout();
            Verdict("Testando…", "Medindo o ping e a perda de pacotes.", Theme.Text);
            _meter.Value = 0; _meter.Visible = true; _meter.Bar = Theme.Accent;
            try
            {
                if (!await Task.Run(() => NetTest.Connected)) { Verdict("Sem conexão", "O PC não está ligado a nenhuma rede. Confira o cabo ou o Wi-Fi.", Theme.Danger); return; }
                var (net, router) = await Task.Run(() => NetTest.Ping(p => { try { BeginInvoke((Action)(() => _meter.Value = Math.Min(74, p * 74 / 100))); } catch { } }));
                _sub.Text = "Comparando os servidores de DNS.";
                var dns = await Task.Run(() => NetTest.Dns());
                bool wifi = await Task.Run(() => NetTest.IsWifi);
                Render(net, router, dns, wifi);
            }
            catch (Exception ex) { Log.Error("NetTest", ex); Verdict("Não deu para testar", "Tente de novo. O detalhe ficou no log.", Theme.Warn); }
            finally { _meter.Visible = false; _working = false; _go.Text = "Testar de novo"; _go.FitWidth(); _go.Left = _go.Parent.Width - _go.Width - Theme.S(16); _go.Enabled = true; }
        }

        public void Render(PingResult net, PingResult router, List<DnsResult> dns, bool wifi)
        {
            bool dnsOk = dns.Any(d => d.Ms != null);
            if (!net.Answered)
                Verdict(dnsOk ? "A rede bloqueia o teste de ping" : "Sem internet", dnsOk ? "A internet funciona, mas não dá para medir o ping aqui." : router.Answered ? "O roteador responde, mas a internet não. Reinicie o roteador ou fale com o provedor." : "Confira o cabo, o Wi-Fi e o roteador.", dnsOk ? Theme.Warn : Theme.Danger);
            else
            {
                bool local = router.Answered && (router.LossPct >= 4 || router.Avg > 20);
                string hint = local ? (wifi ? "O problema está no Wi-Fi: chegue perto do roteador ou use cabo." : "O problema está entre o PC e o roteador: confira o cabo.") : "O atraso vem do provedor, não do seu PC.";
                if (net.LossPct >= 4) Verdict("Conexão instável", "Pacotes se perdem no caminho e o jogo trava. " + hint, Theme.Danger);
                else if (net.Avg > 100 || net.Jitter > 30) Verdict("Ruim para jogos on-line", hint, Theme.Danger);
                else if (net.Avg > 50 || net.Jitter > 12 || net.Lost > 0) Verdict("Dá para jogar", "Pode ter pequenos atrasos. " + (local ? hint : ""), Theme.Warn);
                else Verdict("Ótima para jogos on-line", "Se um jogo trava, a causa não parece ser a internet.", Theme.Good);
            }

            void Add(Control c) => _res.Controls.Add(c);
            Lbl V(string t, Color c) => new Lbl(t, Theme.Bold, c);
            Lbl H(string t) => new Lbl(t, Theme.Bold, Theme.Text) { Margin = new Padding(Theme.S(2), Theme.S(4), 0, Theme.S(8)) };
            if (net.Answered)
            {
                Add(H("Conexão"));
                Add(new Row("Ping", "Tempo de ida e volta até a internet. Abaixo de 50 ms é bom.", V($"{net.Avg:0} ms", net.Avg <= 50 ? Theme.Good : net.Avg <= 100 ? Theme.Warn : Theme.Danger)));
                Add(new Row("Perda de pacotes", "O ideal é 0%. Acima disso o jogo dá \"pulos\".", V($"{net.LossPct}%", net.Lost == 0 ? Theme.Good : net.LossPct < 4 ? Theme.Warn : Theme.Danger)));
                Add(new Row("Variação do ping", "Quanto menor, mais estável. Abaixo de 12 ms é bom.", V($"{net.Jitter:0} ms", net.Jitter <= 12 ? Theme.Good : net.Jitter <= 30 ? Theme.Warn : Theme.Danger)));
                if (router.Answered) Add(new Row("Até o seu roteador", wifi ? "Mede só o Wi-Fi da sua casa." : "Mede só a rede da sua casa.", V($"{router.Avg:0} ms" + (router.Lost > 0 ? $", {router.LossPct}% de perda" : ""), router.Lost > 0 || router.Avg > 20 ? Theme.Warn : Theme.Good)));
            }

            Add(H("DNS mais rápido"));
            var cur = dns.FirstOrDefault(d => d.Current); var best = dns.FirstOrDefault(d => d.Ms != null);
            // Diferença pequena não se percebe: só recomenda trocar quando vale a pena
            bool worth = best != null && !best.Current && (cur?.Ms == null || cur.Ms - best.Ms >= 8);
            Add(new Lbl(!dnsOk ? "Nenhum servidor de DNS respondeu. A rede pode estar bloqueando este teste."
                : worth ? $"O DNS encontra o endereço dos sites. Trocar para {best.Name} faz as páginas começarem a abrir antes. O ping no jogo não muda."
                : "O DNS encontra o endereço dos sites. O que você usa já é rápido, não precisa trocar.", Theme.Small, Theme.Muted) { Margin = new Padding(Theme.S(2), 0, 0, Theme.S(8)) });
            foreach (var d in dns)
            {
                bool top = worth && d == best;
                var v = V(d.Ms == null ? "não respondeu" : $"{d.Ms:0} ms", d.Ms == null ? Theme.Muted : d == best ? Theme.Good : Theme.Text);
                Control side = v;
                if (top)
                {
                    var b = new FlatBtn("Como usar"); b.Click += (s, e) => HowTo(d);
                    side = RamPage.Pair(v, b);
                }
                Add(new Row(d.Name + (d.Current && d.Name != "O que você usa hoje" ? " (o que você usa hoje)" : ""), d.Address + (d.Second != null && !d.Current ? "  e  " + d.Second : ""), side, chip: d == best ? "mais rápido" : null));
            }
            _res.PerformLayout(); Body.PerformLayout();
            M.SetStatus("Teste de rede concluído.", Theme.Good);
        }

        void HowTo(DnsResult d)
        {
            try { Clipboard.SetText(d.Address.ToString()); } catch { }
            var r = MessageBox.Show(this, "Para usar o DNS " + d.Name + ":\n\n" +
                "1. Abra as propriedades da sua rede (Wi-Fi ou Ethernet).\n" +
                "2. Em Configurações de IP" + (WinVer.IsWin11 ? " ou Atribuição do servidor DNS" : "") + ", clique em Editar e escolha Manual.\n" +
                "3. Ligue IPv4 e preencha só o DNS:\n     Preferencial: " + d.Address + "\n     Alternativo: " + d.Second + "\n" +
                "4. Salve. Para desfazer, volte para Automático (DHCP).\n\n" +
                "O primeiro endereço já foi copiado. Abrir as configurações de rede agora?", "DNS " + d.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r == DialogResult.Yes) try { Process.Start(new ProcessStartInfo("ms-settings:network-status") { UseShellExecute = true }); } catch { }
        }
    }

    // ───────────────────────────── CONFIGURAÇÕES › SAÚDE DO PC ─────────────────────────────
    public class HealthPage : Page
    {
        readonly MainForm M;
        readonly Stack _items;

        public HealthPage(MainForm m) : base("", "Discos, temperatura e driver de vídeo")
        {
            M = m;
            _items = new Stack { Scrollable = false, Padding = new Padding(0), Margin = new Padding(0) };
            Body.Controls.Add(_items);
            _items.Controls.Add(new Row("Verificando…", "Lendo os sensores do PC.", null));
            var tg = new Toggle { On = Health.HeatAlert };
            tg.Toggled += (s, e) => { Health.HeatAlert = tg.On; M.SetStatus(tg.On ? "Alerta de temperatura ligado." : "Alerta de temperatura desligado."); };
            Body.Controls.Add(new Row("Avisar quando o PC esquentar demais", "Mostra um aviso perto do relógio quando o calor reduzir o desempenho, com o DE Optimizer aberto ou na bandeja.", tg));
            AddAction("Verificar de novo", async () => { M.SetStatus("Verificando a saúde do PC…"); await Task.Run(() => Health.Check()); M.SetStatus("Saúde do PC verificada.", Theme.Good); });
            Health.Changed += () => { try { if (IsHandleCreated) BeginInvoke((Action)Render); } catch { } };
        }

        public static Color ColorOf(HealthLevel l) => l == HealthLevel.Good ? Theme.Good : l == HealthLevel.Bad ? Theme.Danger : l == HealthLevel.Warn ? Theme.Warn : Theme.Muted;
        static string Word(HealthLevel l) => l == HealthLevel.Good ? "Tudo certo" : l == HealthLevel.Bad ? "Atenção" : l == HealthLevel.Warn ? "Fique de olho" : "Sem leitura";

        public void Render()
        {
            if (Health.Last == null) return;
            foreach (Control c in _items.Controls.Cast<Control>().ToList()) c.Dispose();
            _items.Controls.Clear();
            foreach (var it in Health.Last)
            {
                Control side = new Lbl(Word(it.Level), Theme.Bold, ColorOf(it.Level));
                if (it.Url != null && it.Level != HealthLevel.Good)
                {
                    var item = it;
                    var open = new FlatBtn("Site da " + it.UrlName, true);
                    open.Click += (s, e) => { try { Process.Start(new ProcessStartInfo(item.Url) { UseShellExecute = true }); } catch (Exception ex) { Log.Error("Abrir site", ex); } };
                    side = open;
                    if (it.Level == HealthLevel.Warn)
                    {
                        var done = new FlatBtn("Já conferi");
                        new ToolTip().SetToolTip(done, "Use se o site não tiver versão mais nova. O aviso volta quando o driver mudar.");
                        done.Click += async (s, e) => { Health.MarkGpuChecked(item); await Task.Run(() => Health.Check()); };
                        side = RamPage.Pair(done, open);
                    }
                }
                _items.Controls.Add(new Row(it.Title, it.Text, side));
            }
            _items.PerformLayout(); Body.PerformLayout();
        }

        public override void OnShown() { Render(); Task.Run(() => Health.Check()); }
    }

    // ───────────────────────────── CONFIGURAÇÕES › DRIVERS ─────────────────────────────
    /// <summary>Lista os drivers novos do Windows Update. Só instala os marcados, depois da confirmação.</summary>
    public class DriversPage : Page
    {
        readonly MainForm M;
        readonly Stack _items;
        readonly Lbl _val, _sub;
        readonly FlatBtn _go, _again;
        readonly List<(Toggle t, DriverUpdate d)> _picks = new List<(Toggle, DriverUpdate)>();
        bool _working;

        public DriversPage(MainForm m) : base("", "Drivers oficiais, pelo Windows Update")
        {
            M = m;
            var c = new Card { Height = Theme.S(92), Margin = new Padding(0, 0, 0, Theme.S(12)) };
            _val = new Lbl("Procure drivers novos", Theme.H1, Theme.Text) { Location = new Point(Theme.S(13), Theme.S(18)) };
            _sub = new Lbl("Nada é instalado sem a sua confirmação.", Theme.Small, Theme.Muted, false) { Location = new Point(Theme.S(16), Theme.S(56)), Height = Theme.S(18), AutoEllipsis = true };
            _go = new FlatBtn("Procurar", true);
            _go.Click += async (s, e) => { if (_picks.Count > 0) await Install(); else await Search(); };
            c.Controls.AddRange(new Control[] { _val, _sub, _go });
            c.Resize += (s, e) => Place();
            Body.Controls.Add(c);
            _items = new Stack { Scrollable = false, Padding = new Padding(0), Margin = new Padding(0) };
            Body.Controls.Add(_items);
            var tg = new Toggle { On = Drivers.Auto };
            tg.Toggled += (s, e) => { Drivers.Auto = tg.On; M.SetStatus(tg.On ? "Vou procurar drivers novos uma vez por semana." : "Procura automática de drivers desligada."); };
            Body.Controls.Add(new Row("Procurar sozinho toda semana", "Avisa perto do relógio quando houver driver novo. Só instala se você confirmar.", tg));
            _again = AddAction("Procurar de novo", async () => await Search()); _again.Visible = false;
            Drivers.Changed += () => { try { if (IsHandleCreated) BeginInvoke((Action)Render); } catch { } };
            M.StateChanged += Sync;
        }

        void Place() { var c = _go.Parent; if (c == null) return; _go.Location = new Point(c.Width - _go.Width - Theme.S(16), Theme.S(24)); _sub.Width = Math.Max(50, _go.Left - Theme.S(28)); }

        void Sync()
        {
            int n = _picks.Count(p => p.t.On);
            _go.Text = _picks.Count == 0 ? "Procurar" : n == 0 ? "Atualizar" : "Atualizar " + n;
            _go.FitWidth(); Place();
            _go.Enabled = !_working && !M.Busy && (_picks.Count == 0 || n > 0);
            _again.Enabled = !_working && !M.Busy; _again.Visible = _picks.Count > 0;
        }

        async Task Search()
        {
            if (_working || M.Busy) return;
            _working = true; Sync();
            _val.Text = "Procurando…"; _val.ForeColor = Theme.Text; _sub.Text = "O Windows Update pode levar até alguns minutos.";
            string error = null;
            try { await Task.Run(() => Drivers.Search()); } catch (Exception ex) { error = ex.Message; }
            _working = false;
            if (error == null) Render();
            else { Clear(); Sync(); _val.Text = "Não deu para procurar"; _val.ForeColor = Theme.Warn; _sub.Text = error; }
        }

        async Task Install()
        {
            var chosen = _picks.Where(p => p.t.On).Select(p => p.d).ToList();
            await M.InstallDrivers(chosen);
            if (Reg.AppGet("DriverCheck") == "") await Search(); // confere no Windows o que ainda falta
        }

        void Clear()
        {
            _picks.Clear();
            foreach (Control x in _items.Controls.Cast<Control>().ToList()) x.Dispose();
            _items.Controls.Clear(); _items.PerformLayout(); Body.PerformLayout();
        }

        public void Render()
        {
            if (Drivers.Last == null || _working || M.InstallingDrivers) return;
            Clear();
            foreach (var d in Drivers.Last)
            {
                string text = (d.OldDate != null ? $"De {d.OldDate:MM/yyyy} para {d.NewDate:MM/yyyy}" : $"Novo, de {d.NewDate:MM/yyyy}") + (d.Maker.Length > 0 ? "  ·  " + d.Maker : "") + $"  ·  {Math.Max(0.1, d.Mb):0.#} MB";
                Control side;
                if (d.CanInstall)
                {
                    var t = new Toggle { On = true };
                    t.Toggled += (s, e) => Sync();
                    _picks.Add((t, d)); side = t;
                }
                else
                {
                    var b = new FlatBtn("Abrir Windows Update");
                    b.Click += (s, e) => { try { Process.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true }); } catch (Exception ex) { Log.Error("Abrir Windows Update", ex); } };
                    side = b;
                    text = d.Firmware ? "É a BIOS do PC. Por segurança, o app não instala: um erro pode impedir o PC de ligar." : "Este driver tem um contrato para você ler e aceitar no Windows.";
                }
                _items.Controls.Add(new Row(d.Name, text, side, chip: d.Firmware ? "BIOS" : null));
            }
            int n = _picks.Count;
            _val.Text = n == 0 ? "Drivers em dia" : n == 1 ? "1 driver para atualizar" : n + " drivers para atualizar"; _val.ForeColor = n == 0 ? Theme.Good : Theme.Text;
            _sub.Text = n == 0 ? "O Windows Update não tem driver mais novo para instalar por aqui." : "Desmarque o que não quiser. O app pede a sua confirmação antes de instalar.";
            Sync(); _items.PerformLayout(); Body.PerformLayout();
        }

        public override void OnShown() { if (_picks.Count == 0) Render(); }
    }

    // ───────────────────────────── ASSISTENTE DE PRIMEIRO USO ─────────────────────────────
    public class WizardDialog : Form
    {
        /// <summary>Resposta em botão grande, com título e explicação.</summary>
        class Choice : FlatBtn
        {
            readonly string _sub;
            public Choice(string title, string sub) : base(title) { _sub = sub; Height = Theme.S(62); AccessibleDescription = sub; }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var r = new Rectangle(0, 0, Width - 1, Height - 1);
                using (var p = Theme.Round(r, Theme.S(8))) using (var b = new SolidBrush(_hover ? Theme.AccentDim : Theme.CardHover)) g.FillPath(b, p);
                if (Focused && ShowFocusCues) Theme.FocusRing(g, new Rectangle(1, 1, Width - 3, Height - 3), Theme.S(8));
                TextRenderer.DrawText(g, Text, Theme.Bold, new Rectangle(Theme.S(16), Theme.S(10), Width - Theme.S(32), Theme.S(20)), Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, _sub, Theme.Small, new Rectangle(Theme.S(16), Theme.S(32), Width - Theme.S(32), Theme.S(20)), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            }
        }

        public Preset Result { get; private set; }
        readonly int[] _ans = new int[3];
        readonly Panel _page;
        readonly Preset _hw;

        public WizardDialog(Preset hardware)
        {
            _hw = hardware;
            Text = "Primeiros passos"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; KeyPreview = true;
            BackColor = Theme.Card; ForeColor = Theme.Text; ClientSize = new Size(Theme.S(520), Theme.S(390));
            Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
            _page = new Panel { BackColor = Theme.Card, Location = new Point(Theme.S(24), Theme.S(20)), Size = new Size(Theme.S(472), Theme.S(350)) };
            Controls.Add(_page);
            Go(0);
        }

        public void Go(int step)
        {
            foreach (Control c in _page.Controls.Cast<Control>().ToList()) c.Dispose();
            _page.Controls.Clear();
            int by = _page.Height - Theme.S(36);
            var skip = new FlatBtn("Agora não"); skip.Location = new Point(_page.Width - skip.Width, by);
            skip.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            if (step > 0)
            {
                var back = new FlatBtn("Voltar") { Location = new Point(0, by) };
                back.Click += (s, e) => BeginInvoke((Action)(() => Go(step - 1)));
                _page.Controls.Add(back);
            }
            if (step == 3)
            {
                Result = Wizard.Suggest(_ans[0], _ans[1], _ans[2], _hw);
                _page.Controls.Add(new Lbl("Nível sugerido para você", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(2), 0) });
                _page.Controls.Add(new Lbl(Presets.Name(Result), Theme.Big, Theme.AccentText) { Location = new Point(-Theme.S(2), Theme.S(22)) });
                _page.Controls.Add(new Lbl(Wizard.Why(Result) + "\n\nNada foi mudado ainda. Na tela Início o nível já vai estar escolhido: clique em Aplicar para ver a lista do que muda e confirmar. Dá para desfazer depois.",
                    Theme.Body, Theme.Muted, false) { Location = new Point(Theme.S(2), Theme.S(76)), Size = new Size(_page.Width - Theme.S(4), Theme.S(180)) });
                var ok = new FlatBtn("Ir para o Início", true); ok.Location = new Point(_page.Width - ok.Width, by);
                ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
                _page.Controls.Add(ok);
                return;
            }
            var q = Wizard.Questions[step];
            _page.Controls.Add(new Lbl($"Pergunta {step + 1} de 3", Theme.Small, Theme.Muted) { Location = new Point(Theme.S(2), 0) });
            _page.Controls.Add(new Lbl(q.Text, Theme.H2, Theme.Text) { Location = new Point(0, Theme.S(22)) });
            for (int i = 0; i < q.Options.Length; i++)
            {
                int k = i;
                var c = new Choice(q.Options[i].title, q.Options[i].sub) { Width = _page.Width, Location = new Point(0, Theme.S(66 + i * 72)) };
                c.Click += (s, e) => { _ans[step] = k; BeginInvoke((Action)(() => Go(step + 1))); };
                _page.Controls.Add(c);
            }
            _page.Controls.Add(skip);
        }
    }
}
