using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DEOptimizer.Core;

namespace DEOptimizer.UI
{
    /// <summary>Linha genérica: título, descrição, observação opcional e um controle à direita.</summary>
    public class Row : Card
    {
        public readonly Lbl TitleL, DescL, NoteL;
        public readonly Control Side;
        public Lbl Chip;

        static readonly ToolTip Tip = new ToolTip { AutoPopDelay = 15000, InitialDelay = 400, ReshowDelay = 100 };

        public Row(string title, string desc, Control right, string note = null, Color? noteColor = null, string chip = null)
        {
            Grouped = true; Margin = new Padding(0);
            TitleL = new Lbl(title, Theme.Bold, Theme.Text);
            // Descrição em UMA linha com reticências; o texto completo aparece na dica ao passar o mouse.
            DescL = new Lbl(desc ?? "", Theme.Small, Theme.Muted, false) { AutoEllipsis = true };
            NoteL = new Lbl(note ?? "", Theme.Small, noteColor ?? Theme.Warn, false) { Visible = !string.IsNullOrEmpty(note), AutoEllipsis = true };
            string full = (desc ?? "") + (string.IsNullOrEmpty(note) ? "" : "\n" + note);
            if (!string.IsNullOrWhiteSpace(full)) { Tip.SetToolTip(DescL, full.Trim()); Tip.SetToolTip(TitleL, full.Trim()); }
            Controls.Add(TitleL); Controls.Add(DescL); Controls.Add(NoteL);
            if (!string.IsNullOrEmpty(chip))
            {
                Chip = new Lbl(chip, Theme.Small, Theme.Muted);
                Controls.Add(Chip);
            }
            Side = right;
            if (right != null) { Controls.Add(right); if (right is Toggle) { right.AccessibleName = title; right.AccessibleDescription = full; } }
            Height = Theme.S(58);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = Theme.S(16), rw = Side?.Width ?? 0;
            int textW = Width - pad * 2 - rw - Theme.S(12);
            if (textW < 50) return;
            bool hasDesc = DescL.Text.Length > 0, hasNote = NoteL.Visible;
            int th = TitleL.Height;
            // título centralizado quando não há descrição
            int y = hasDesc || hasNote ? Theme.S(11) : (Height - th) / 2;
            TitleL.Location = new Point(pad, y);
            if (Chip != null) Chip.Location = new Point(TitleL.Right + Theme.S(8), y + Theme.S(2));
            y += th + Theme.S(2);
            if (hasDesc) { DescL.Size = new Size(textW, DescL.PreferredHeight); DescL.Location = new Point(pad, y); y += DescL.Height; }
            if (hasNote) { NoteL.Size = new Size(textW, NoteL.PreferredHeight); NoteL.Location = new Point(pad, y + Theme.S(1)); y += NoteL.Height + Theme.S(1); }
            int h = Math.Max((hasDesc || hasNote ? y + Theme.S(12) : Theme.S(52)), Theme.S(52));
            if (Height != h) Height = h;
            if (Side != null) Side.Location = new Point(Width - pad - Side.Width, (Height - Side.Height) / 2);
        }
    }

    public class TweakRow : Row
    {
        public readonly Tweak T;
        public Toggle Tg => (Toggle)Side;

        public TweakRow(Tweak t) : base(t.Title, t.Desc, new Toggle { Busy = true }, t.Warning, Theme.Warn,
            t.Restart == RestartKind.Reboot ? "pede reinício do PC" : t.Restart == RestartKind.Explorer ? "reinicia o Explorer" : null)
        {
            T = t;
        }
    }

    /// <summary>Base das páginas: cabeçalho fixo + corpo rolável.</summary>
    public class Page : UserControl
    {
        public readonly Stack Body;
        protected readonly Panel Header;
        protected readonly Lbl TitleL, SubL;
        protected readonly FlowLayoutPanel Actions;
        /// <summary>Mostra uma aba (pelo nome) quando a página é uma área com várias; senão, não faz nada.</summary>
        public virtual void Open(string tab) { }

        public Page(string title, string sub)
        {
            BackColor = Theme.Bg; Dock = DockStyle.Fill;
            DoubleBuffered = true;
            Padding = new Padding(Theme.S(28), Theme.S(20), Theme.S(20), 0);
            Header = new Panel { Dock = DockStyle.Top, Height = Theme.S(76), BackColor = Theme.Bg };
            TitleL = new Lbl(title, Theme.H1, Theme.Text) { Location = new Point(0, 0) };
            SubL = new Lbl(sub, Theme.Body, Theme.Muted, false) { Location = new Point(Theme.S(2), Theme.S(40)), Height = Theme.S(22), AutoEllipsis = true };
            Actions = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false, BackColor = Theme.Bg,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            Header.Controls.Add(TitleL); Header.Controls.Add(SubL); Header.Controls.Add(Actions);
            Header.Resize += (s, e) => PlaceActions();
            Actions.SizeChanged += (s, e) => PlaceActions();
            Body = new Stack { Dock = DockStyle.Fill };
            Controls.Add(Body); Controls.Add(Header);
        }

        void PlaceActions()
        {
            Actions.Location = new Point(Header.Width - Actions.Width - Theme.S(12), Theme.S(_embedded ? 0 : 4));
            SubL.Width = Math.Max(Theme.S(60), (Actions.Controls.Count > 0 ? Actions.Left : Header.Width) - Theme.S(20));
        }

        bool _embedded;
        /// <summary>Usada dentro de uma área com abas: o título já está no topo, então sobra só a linha de apoio e os botões.</summary>
        public void Embed()
        {
            _embedded = true; Padding = new Padding(0); TitleL.Visible = false;
            Header.Height = Theme.S(50); SubL.Top = Theme.S(8);
            PlaceActions();
        }

        protected FlatBtn AddAction(string text, Action onClick, bool primary = false)
        {
            var b = new FlatBtn(text, primary) { Margin = new Padding(Theme.S(8), 0, 0, 0) };
            b.Click += (s, e) => onClick();
            Actions.Controls.Add(b);
            return b;
        }

        protected Lbl Section(string text)
        {
            var l = new Lbl(text, Theme.Bold, Theme.Text) { Margin = new Padding(Theme.S(2), Theme.S(8), 0, Theme.S(8)) };
            Body.Controls.Add(l);
            return l;
        }

        /// <summary>Chamado quando a página fica visível.</summary>
        public virtual void OnShown() { }
    }

    /// <summary>Área com abas no topo: reúne páginas do mesmo assunto num item só do menu.</summary>
    public class Hub : Page
    {
        readonly (string name, Page page)[] _tabs;
        readonly Segments _seg;
        readonly Panel _host;

        public Hub(string title, params (string name, Page page)[] tabs) : base(title, "")
        {
            _tabs = tabs;
            Controls.Remove(Body);
            SubL.Visible = false; Actions.Visible = false; Header.Height = Theme.S(54);
            _host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            Controls.Add(_host); _host.BringToFront();
            foreach (var t in tabs) t.page.Embed();
            _seg = new Segments(tabs.Select(t => t.name).ToArray());
            _seg.Changed += Show;
            Header.Controls.Add(_seg);
            Header.Resize += (s, e) => _seg.Location = new Point(Header.Width - _seg.Width - Theme.S(12), 0);
        }

        void Show(int i)
        {
            _host.SuspendLayout();
            _host.Controls.Clear();
            _host.Controls.Add(_tabs[i].page);
            _host.ResumeLayout();
            _tabs[i].page.OnShown();
        }

        public override void Open(string tab)
        {
            int i = Array.FindIndex(_tabs, t => t.name == tab);
            if (i >= 0) _seg.SelectedIndex = i;
        }

        public override void OnShown() => Show(_seg.SelectedIndex);
    }
}
