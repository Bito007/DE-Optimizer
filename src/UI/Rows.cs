using System;
using System.Drawing;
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
            Margin = new Padding(0, 0, 0, Theme.S(6));
            TitleL = new Lbl(title, Theme.Bold, Theme.Text);
            // Descrição em UMA linha com reticências; o texto completo aparece na dica ao passar o mouse.
            DescL = new Lbl(desc ?? "", Theme.Small, Theme.Muted, false) { AutoEllipsis = true };
            NoteL = new Lbl(note ?? "", Theme.Small, noteColor ?? Theme.Warn, false) { Visible = !string.IsNullOrEmpty(note), AutoEllipsis = true };
            string full = (desc ?? "") + (string.IsNullOrEmpty(note) ? "" : "\n⚠ " + note);
            if (!string.IsNullOrWhiteSpace(full)) { Tip.SetToolTip(DescL, full.Trim()); Tip.SetToolTip(TitleL, full.Trim()); }
            Controls.Add(TitleL); Controls.Add(DescL); Controls.Add(NoteL);
            if (!string.IsNullOrEmpty(chip))
            {
                Chip = new Lbl(chip, Theme.Small, Theme.Muted);
                Controls.Add(Chip);
            }
            Side = right;
            if (right != null) Controls.Add(right);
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
            int y = hasDesc || hasNote ? Theme.S(10) : (Height - th) / 2;
            TitleL.Location = new Point(pad, y);
            if (Chip != null) Chip.Location = new Point(TitleL.Right + Theme.S(8), y + Theme.S(2));
            y += th + Theme.S(2);
            if (hasDesc) { DescL.Size = new Size(textW, DescL.PreferredHeight); DescL.Location = new Point(pad, y); y += DescL.Height; }
            if (hasNote) { NoteL.Size = new Size(textW, NoteL.PreferredHeight); NoteL.Location = new Point(pad, y + Theme.S(1)); y += NoteL.Height + Theme.S(1); }
            int h = Math.Max((hasDesc || hasNote ? y + Theme.S(10) : Theme.S(52)), Theme.S(52));
            if (Height != h) Height = h;
            if (Side != null) Side.Location = new Point(Width - pad - Side.Width, (Height - Side.Height) / 2);
        }
    }

    public class TweakRow : Row
    {
        public readonly Tweak T;
        public Toggle Tg => (Toggle)Side;

        public TweakRow(Tweak t) : base(t.Title, t.Desc, new Toggle { Busy = true }, t.Warning, Theme.Warn,
            t.Restart == RestartKind.Reboot ? "• reiniciar PC" : t.Restart == RestartKind.Explorer ? "• reinicia Explorer" : null)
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

        public Page(string title, string sub)
        {
            BackColor = Theme.Bg; Dock = DockStyle.Fill;
            DoubleBuffered = true;
            Padding = new Padding(Theme.S(28), Theme.S(20), Theme.S(20), 0);
            Header = new Panel { Dock = DockStyle.Top, Height = Theme.S(74), BackColor = Theme.Bg };
            TitleL = new Lbl(title, Theme.H1, Theme.Text) { Location = new Point(0, 0) };
            SubL = new Lbl(sub, Theme.Body, Theme.Muted) { Location = new Point(Theme.S(2), Theme.S(38)) };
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

        void PlaceActions() => Actions.Location = new Point(Header.Width - Actions.Width - Theme.S(8), Theme.S(4));

        protected FlatBtn AddAction(string text, Action onClick, bool primary = false)
        {
            var b = new FlatBtn(text, primary) { Margin = new Padding(Theme.S(8), 0, 0, 0) };
            b.Click += (s, e) => onClick();
            Actions.Controls.Add(b);
            return b;
        }

        protected Lbl Section(string text)
        {
            var l = new Lbl(text.ToUpperInvariant(), Theme.Small, Theme.Muted) { Margin = new Padding(Theme.S(2), Theme.S(14), 0, Theme.S(8)) };
            Body.Controls.Add(l);
            return l;
        }

        /// <summary>Chamado quando a página fica visível.</summary>
        public virtual void OnShown() { }
    }
}
