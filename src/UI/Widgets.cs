using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Windows.Forms;
using DEOptimizer.Core;

namespace DEOptimizer.UI
{
    public static class Theme
    {
        // Grafite neutro + um único azul (o da marca). Cor só aparece onde há ação ou estado.
        public static readonly Color Bg = Color.FromArgb(22, 23, 26);
        public static readonly Color Side = Color.FromArgb(16, 17, 19);
        public static readonly Color Card = Color.FromArgb(32, 34, 38);
        public static readonly Color CardHover = Color.FromArgb(45, 48, 54);
        public static readonly Color Border = Color.FromArgb(50, 53, 59);
        public static readonly Color Text = Color.FromArgb(241, 242, 244);
        public static readonly Color Muted = Color.FromArgb(163, 168, 178);
        public static readonly Color Accent = Color.FromArgb(47, 111, 237);
        /// <summary>Azul mais claro, para textos e ícones sobre fundo escuro.</summary>
        public static readonly Color AccentText = Color.FromArgb(122, 170, 255);
        public static readonly Color AccentDim = Color.FromArgb(36, 54, 92);
        public static readonly Color Good = Color.FromArgb(84, 208, 148);
        public static readonly Color Warn = Color.FromArgb(240, 184, 96);
        public static readonly Color Danger = Color.FromArgb(240, 100, 104);
        public static readonly Color Track = Color.FromArgb(68, 72, 80);

        public static float Scale = 1f;
        public static int S(float v) => (int)Math.Round(v * Scale);

        public static readonly Font Body = new Font("Segoe UI", 10f);
        public static readonly Font Small = new Font("Segoe UI", 9f);
        public static readonly Font Bold = new Font("Segoe UI Semibold", 10f);
        public static readonly Font H2 = new Font("Segoe UI Semibold", 13f);
        public static readonly Font H1 = new Font("Segoe UI Semibold", 18f);
        public static readonly Font Big = new Font("Segoe UI Semibold", 20f);
        public static readonly Font Nav = new Font("Segoe UI", 10.5f);
        public static readonly Font NavSel = new Font("Segoe UI Semibold", 10.5f);
        public static readonly Font Icon = new Font("Segoe MDL2 Assets", 12f);
        public static readonly Font IconSmall = new Font("Segoe MDL2 Assets", 8f);

        /// <summary>Contorno de foco para quem navega pelo teclado (Tab).</summary>
        public static void FocusRing(Graphics g, Rectangle r, int rad)
        {
            using (var p = Round(r, rad)) using (var pen = new Pen(AccentText, S(2))) g.DrawPath(pen, p);
        }

        /// <summary>Retângulo com cantos redondos só em cima e/ou só embaixo (linhas agrupadas).</summary>
        public static GraphicsPath RoundPart(Rectangle r, int rad, bool top, bool bottom)
        {
            if (top && bottom) return Round(r, rad);
            var p = new GraphicsPath(); int d = Math.Max(1, rad * 2);
            if (top) { p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); }
            else { p.AddLine(r.X, r.Y, r.Right, r.Y); }
            if (bottom) { p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); }
            else { p.AddLine(r.Right, r.Bottom, r.X, r.Bottom); }
            p.CloseFigure();
            return p;
        }

        public static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = Math.Max(1, rad * 2);
            if (d > r.Height) d = r.Height;
            if (d > r.Width) d = r.Width;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>Interruptor liga/desliga desenhado à mão.</summary>
    public class Toggle : Control
    {
        bool _on, _busy;
        public event EventHandler Toggled;
        public Toggle()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(Theme.S(44), Theme.S(24));
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            TabStop = true; AccessibleRole = AccessibleRole.CheckButton;
        }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.Handled = true; OnClick(EventArgs.Empty); } }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        public bool On { get => _on; set { _on = value; Invalidate(); } }
        /// <summary>Estado "carregando": cinza e não clicável.</summary>
        public bool Busy { get => _busy; set { _busy = value; Cursor = value ? Cursors.Default : Cursors.Hand; Invalidate(); } }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (_busy || !Enabled) return;
            _on = !_on; Invalidate();
            Toggled?.Invoke(this, EventArgs.Empty);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color track = _busy ? Theme.Track : (_on ? Theme.Accent : Theme.Track);
            if (!Enabled) track = Theme.Border;
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(track)) g.FillPath(b, p);
            int pad = Theme.S(3), k = Height - pad * 2;
            int x = (_on && !_busy) ? Width - pad - k - 1 : pad;
            using (var b = new SolidBrush(_busy ? Theme.Muted : Color.White)) g.FillEllipse(b, x, pad, k, k);
            if (Focused && ShowFocusCues) Theme.FocusRing(g, new Rectangle(1, 1, Width - 3, Height - 3), (Height - 3) / 2);
        }
    }

    /// <summary>Botão plano com cantos arredondados.</summary>
    public class FlatBtn : Control
    {
        protected bool _hover, _down;
        public bool Primary { get; set; }
        public Color? Fill { get; set; }
        public FlatBtn(string text, bool primary = false)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Text = text; Primary = primary; Font = Theme.Bold; Cursor = Cursors.Hand; BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            TabStop = true; AccessibleRole = AccessibleRole.PushButton;
            Height = Theme.S(36); FitWidth();
        }
        /// <summary>Ajusta a largura ao texto atual.</summary>
        public void FitWidth() => Width = TextRenderer.MeasureText(Text, Font).Width + Theme.S(28);
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.Handled = true; if (Enabled) OnClick(EventArgs.Empty); } }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color bg = Fill ?? (Primary ? Theme.Accent : Theme.CardHover);
            if (_hover) bg = ControlPaint.Light(bg, 0.12f);
            if (_down) bg = ControlPaint.Dark(bg, 0.05f);
            if (!Enabled) bg = Color.FromArgb(38, 40, 45);
            using (var p = Theme.Round(r, Theme.S(6))) using (var b = new SolidBrush(bg)) g.FillPath(b, p);
            if (Focused && ShowFocusCues) Theme.FocusRing(g, new Rectangle(1, 1, Width - 3, Height - 3), Theme.S(6));
            TextRenderer.DrawText(g, Text, Font, r, Enabled ? (Primary ? Color.White : ForeColor) : Color.FromArgb(120, 125, 135),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Painel com fundo arredondado.</summary>
    public class Card : Panel
    {
        public Color Fill { get; set; } = Theme.Card;
        public Color? Outline { get; set; }
        public int Radius { get; set; } = Theme.S(8);
        /// <summary>Linhas agrupadas ficam coladas num único bloco, separadas por um fio (o Stack define a primeira e a última).</summary>
        public bool Grouped { get; set; }
        public bool GroupFirst { get; private set; } = true;
        public bool GroupLast { get; private set; } = true;
        public void SetGroup(bool first, bool last)
        {
            if (GroupFirst == first && GroupLast == last) return;
            GroupFirst = first; GroupLast = last; Invalidate();
        }
        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.Bg);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (Grouped && !GroupLast) r.Height += 1;
            using (var p = Theme.RoundPart(r, Radius, !Grouped || GroupFirst, !Grouped || GroupLast))
            {
                using (var b = new SolidBrush(Fill)) g.FillPath(b, p);
                if (Grouped && !GroupLast) using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, Theme.S(16), Height - 1, Width - Theme.S(16), Height - 1);
                if (Outline != null) using (var pen = new Pen(Outline.Value, Theme.S(1.5f))) g.DrawPath(pen, p);
            }
        }
    }

    /// <summary>Rótulo simples sem fundo (herda a cor do pai).</summary>
    public class Lbl : Label
    {
        public Lbl(string text, Font f, Color c, bool auto = true)
        {
            Text = text; Font = f; ForeColor = c; AutoSize = auto; BackColor = Color.Transparent;
            UseMnemonic = false;
        }
    }

    /// <summary>Barra de progresso/medidor fina.</summary>
    public class Meter : Control
    {
        int _v;
        public Color Bar { get; set; } = Theme.Accent;
        public Meter()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Height = Theme.S(6); BackColor = Color.Transparent;
        }
        public int Value { get => _v; set { _v = Math.Max(0, Math.Min(100, value)); Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(Theme.Track)) g.FillPath(b, p);
            int w = (int)(r.Width * _v / 100.0);
            if (w > r.Height)
            {
                var c = _v >= 90 ? Theme.Danger : _v >= 75 ? Theme.Warn : Bar;
                using (var p = Theme.Round(new Rectangle(0, 0, w, r.Height), r.Height / 2)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
            }
        }
    }

    /// <summary>Item da barra lateral.</summary>
    public class NavItem : Control
    {
        bool _hover, _sel;
        public string Glyph;
        public NavItem(string glyph, string text)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Glyph = glyph; Text = text; Height = Theme.S(46); TabStop = true; AccessibleRole = AccessibleRole.PageTab; Cursor = Cursors.Hand; BackColor = Theme.Side;
        }
        public bool Selected { get => _sel; set { _sel = value; Invalidate(); } }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.Handled = true; OnClick(EventArgs.Empty); } }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Side);
            var r = new Rectangle(Theme.S(10), Theme.S(2), Width - Theme.S(20), Height - Theme.S(4));
            if (_sel || _hover)
                using (var p = Theme.Round(r, Theme.S(6))) using (var b = new SolidBrush(_sel ? Theme.Card : Color.FromArgb(24, 25, 28))) g.FillPath(b, p);
            if (Focused && ShowFocusCues) Theme.FocusRing(g, r, Theme.S(6));
            TextRenderer.DrawText(g, Glyph, Theme.Icon, new Rectangle(r.X + Theme.S(10), r.Y, Theme.S(26), r.Height), _sel ? Theme.AccentText : Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Text, _sel ? Theme.NavSel : Theme.Nav, new Rectangle(r.X + Theme.S(44), r.Y, r.Width - Theme.S(44), r.Height),
                _sel ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Seletor de opções lado a lado (abas de uma área, níveis, modos). Setas do teclado trocam a opção.</summary>
    public class Segments : Control
    {
        readonly string[] _titles, _subs;
        readonly string[] _badges; readonly Color[] _badgeColors;
        int _sel, _hover = -1;
        public event Action<int> Changed;

        /// <summary>Com <paramref name="subs"/>, cada opção ganha uma segunda linha e espaço para um selo.</summary>
        public Segments(string[] titles, string[] subs = null)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            _titles = titles; _subs = subs; _badges = new string[titles.Length]; _badgeColors = new Color[titles.Length];
            BackColor = Color.Transparent; Cursor = Cursors.Hand; TabStop = true; AccessibleRole = AccessibleRole.PageTabList;
            Height = Theme.S(subs == null ? 38 : 84);
            if (subs == null) { int w = 0; for (int i = 0; i < titles.Length; i++) w += SegWidth(i); Width = w + Theme.S(6); }
        }
        public int SelectedIndex { get => _sel; set { _sel = value; AccessibleName = _titles[value]; Invalidate(); } }
        public void SetBadge(int i, string text, Color c) { _badges[i] = text; _badgeColors[i] = c; Invalidate(); }

        int SegWidth(int i) => TextRenderer.MeasureText(_titles[i], Theme.Bold).Width + Theme.S(22);
        Rectangle Seg(int i)
        {
            int pad = Theme.S(3);
            if (_subs != null) { float w = (Width - pad * 2f) / _titles.Length; return new Rectangle(pad + (int)(w * i), pad, (int)w, Height - pad * 2); }
            int x = pad; for (int k = 0; k < i; k++) x += SegWidth(k);
            return new Rectangle(x, pad, SegWidth(i), Height - pad * 2);
        }
        int Hit(Point p) { for (int i = 0; i < _titles.Length; i++) if (Seg(i).Contains(p)) return i; return -1; }
        void Pick(int i) { if (i < 0 || i >= _titles.Length || i == _sel) return; SelectedIndex = i; Changed?.Invoke(i); }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (h != _hover) { _hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) Pick(Hit(e.Location)); }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Left) Pick(_sel - 1); else if (e.KeyCode == Keys.Right) Pick(_sel + 1); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(8))) using (var b = new SolidBrush(Theme.Side)) g.FillPath(b, p);
            const TextFormatFlags mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            for (int i = 0; i < _titles.Length; i++)
            {
                var r = Seg(i); bool on = i == _sel;
                if (on || i == _hover)
                    using (var p = Theme.Round(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), Theme.S(6)))
                    using (var b = new SolidBrush(on ? (_subs != null ? Theme.Accent : Theme.CardHover) : Theme.Card)) g.FillPath(b, p);
                if (on && Focused && ShowFocusCues) Theme.FocusRing(g, new Rectangle(r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3), Theme.S(6));
                if (_subs == null) { TextRenderer.DrawText(g, _titles[i], Theme.Bold, r, on || i == _hover ? Theme.Text : Theme.Muted, mid); continue; }
                TextRenderer.DrawText(g, _titles[i], Theme.Bold, new Rectangle(r.X, r.Y + Theme.S(8), r.Width, Theme.S(20)), Theme.Text, mid);
                TextRenderer.DrawText(g, _subs[i], Theme.Small, new Rectangle(r.X, r.Y + Theme.S(29), r.Width, Theme.S(18)), on ? Color.White : Theme.Muted, mid);
                if (_badges[i] != null) TextRenderer.DrawText(g, _badges[i], Theme.Small, new Rectangle(r.X, r.Y + Theme.S(51), r.Width, Theme.S(18)), on ? Color.White : _badgeColors[i], mid);
            }
        }
    }

    /// <summary>Lista suspensa no tema escuro (o ComboBox do Windows ignora as cores do app).</summary>
    public class Drop : FlatBtn
    {
        readonly System.Collections.Generic.List<string> _items = new System.Collections.Generic.List<string>();
        int _i = -1;
        public event EventHandler SelectedIndexChanged;
        public Drop(params string[] items) : base("") { AccessibleRole = AccessibleRole.ComboBox; SetItems(items); }
        public void SetItems(System.Collections.Generic.IEnumerable<string> items) { _items.Clear(); _items.AddRange(items); _i = -1; Text = ""; }
        public int SelectedIndex
        {
            get => _i;
            set { if (value < -1 || value >= _items.Count || value == _i) return; _i = value; Text = value < 0 ? "" : _items[value]; SelectedIndexChanged?.Invoke(this, EventArgs.Empty); }
        }
        public string SelectedItem { get => _i < 0 ? null : _items[_i]; set => SelectedIndex = _items.IndexOf(value); }
        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            var m = new ContextMenuStrip();
            for (int i = 0; i < _items.Count; i++) { int k = i; m.Items.Add(new ToolStripMenuItem(_items[i], null, (s, a) => SelectedIndex = k) { Checked = i == _i }); }
            m.Closed += (s, a) => { try { BeginInvoke((Action)m.Dispose); } catch { } };
            m.Show(this, new Point(0, Height + Theme.S(2)));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(6)))
            {
                using (var b = new SolidBrush(_hover ? Theme.CardHover : Theme.Bg)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Track)) g.DrawPath(pen, p);
            }
            if (Focused && ShowFocusCues) Theme.FocusRing(g, new Rectangle(1, 1, Width - 3, Height - 3), Theme.S(6));
            TextRenderer.DrawText(g, Text, Theme.Body, new Rectangle(Theme.S(10), 0, Width - Theme.S(34), Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "\uE70D", Theme.IconSmall, new Rectangle(Width - Theme.S(26), 0, Theme.S(18), Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }
    }

    /// <summary>Título clicável que mostra ou esconde um grupo de linhas.</summary>
    public class Fold : Control
    {
        readonly System.Collections.Generic.List<Control> _rows = new System.Collections.Generic.List<Control>();
        bool _open, _hover; string _info = "";
        public Fold(string title, bool open = false)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Text = title; _open = open; Height = Theme.S(44); Margin = new Padding(0, Theme.S(4), 0, Theme.S(2)); BackColor = Theme.Bg; Cursor = Cursors.Hand;
            TabStop = true; AccessibleName = title; AccessibleRole = AccessibleRole.OutlineButton;
        }
        public string Info { get => _info; set { if (_info == value) return; _info = value; Invalidate(); } }
        public void Add(Control c) { _rows.Add(c); c.Visible = _open; }
        public bool Open
        {
            get => _open;
            set
            {
                _open = value; Parent?.SuspendLayout();
                foreach (var r in _rows) r.Visible = value;
                Parent?.ResumeLayout(); Parent?.PerformLayout(); Invalidate();
            }
        }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Open = !Open; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.Handled = true; Open = !Open; } }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, Theme.S(2), Width - 1, Height - Theme.S(5));
            if (_hover) using (var p = Theme.Round(r, Theme.S(6))) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            if (Focused && ShowFocusCues) Theme.FocusRing(g, new Rectangle(1, r.Y + 1, Width - 3, r.Height - 2), Theme.S(6));
            const TextFormatFlags v = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, _open ? "\uE70D" : "\uE76C", Theme.IconSmall, new Rectangle(Theme.S(4), 0, Theme.S(18), Height), Theme.Muted, v | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Text, Theme.Bold, new Rectangle(Theme.S(28), 0, Width / 2, Height), Theme.Text, v);
            TextRenderer.DrawText(g, _info, Theme.Small, new Rectangle(Width / 2, 0, Width / 2 - Theme.S(16), Height), Theme.Muted, v | TextFormatFlags.Right);
        }
    }

    /// <summary>Cartão de texto corrido: a altura acompanha o texto.</summary>
    public class TextCard : Card
    {
        readonly Lbl _t, _b;
        public TextCard(string title, string body)
        {
            _t = new Lbl(title, Theme.Bold, Theme.Text); _b = new Lbl(body, Theme.Body, Theme.Muted, false);
            Margin = new Padding(0, 0, 0, Theme.S(12));
            Controls.Add(_t); Controls.Add(_b);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_b == null || Width < Theme.S(100)) return;
            int pad = Theme.S(16), w = Width - pad * 2;
            _t.Location = new Point(pad, Theme.S(14));
            _b.SetBounds(pad, _t.Bottom + Theme.S(4), w, TextRenderer.MeasureText(_b.Text, _b.Font, new Size(w - Theme.S(8), 0), TextFormatFlags.WordBreak).Height + Theme.S(4));
            int h = _b.Bottom + Theme.S(12); if (Height != h) Height = h;
        }
    }

    /// <summary>Campo de busca com lupa e texto de ajuda.</summary>
    public class SearchBox : Card
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        public readonly TextBox Box;
        public SearchBox(string hint)
        {
            Fill = Theme.Card; Radius = Theme.S(6); Height = Theme.S(36);
            Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Card, ForeColor = Theme.Text, Font = Theme.Body, AccessibleName = hint };
            Box.HandleCreated += (s, e) => SendMessage(Box.Handle, 0x1501 /*EM_SETCUEBANNER*/, (IntPtr)1, hint);
            var ic = new Lbl("\uE721", Theme.Icon, Theme.Muted) { Location = new Point(Theme.S(8), Theme.S(9)) };
            Controls.Add(ic); Controls.Add(Box);
            Click += (s, e) => Box.Focus(); ic.Click += (s, e) => Box.Focus();
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Box != null) Box.SetBounds(Theme.S(38), (Height - Box.Height) / 2, Math.Max(20, Width - Theme.S(48)), Box.Height);
        }
    }

    /// <summary>Menus (bandeja, listas, opções) no tema escuro.</summary>
    public class DarkMenu : ToolStripProfessionalRenderer
    {
        class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Theme.Card;
            public override Color ImageMarginGradientBegin => Theme.Card;
            public override Color ImageMarginGradientMiddle => Theme.Card;
            public override Color ImageMarginGradientEnd => Theme.Card;
            public override Color MenuBorder => Theme.Track;
            public override Color MenuItemBorder => Theme.CardHover;
            public override Color MenuItemSelected => Theme.CardHover;
            public override Color MenuItemSelectedGradientBegin => Theme.CardHover;
            public override Color MenuItemSelectedGradientEnd => Theme.CardHover;
            public override Color SeparatorDark => Theme.Border;
            public override Color SeparatorLight => Theme.Card;
        }
        public DarkMenu() : base(new Colors()) { RoundedEdges = false; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Muted; base.OnRenderItemText(e); }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Theme.Muted; base.OnRenderArrow(e); }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) =>
            TextRenderer.DrawText(e.Graphics, "\uE73E", Theme.IconSmall, e.ImageRectangle, Theme.AccentText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    /// <summary>
    /// Lista vertical com rolagem própria (roda do mouse + barra fina arrastável),
    /// sem depender do AutoScroll do WinForms.
    /// </summary>
    public class Stack : Panel
    {
        bool _in, _drag;
        int _offset, _content, _dragStartY, _dragStartOff;
        public bool Scrollable { get; set; } = true;
        int Gutter => Scrollable ? Theme.S(12) : 0;

        public Stack()
        {
            AutoScroll = false; BackColor = Theme.Bg; Padding = new Padding(0, 0, 0, Theme.S(16));
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        int MaxOffset => Math.Max(0, _content - ClientSize.Height);
        public bool CanScroll => Scrollable && MaxOffset > 0;

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (_in) return;
            _in = true;
            try
            {
                int w = ClientSize.Width - Padding.Horizontal - Gutter;
                // 1ª passada: larguras (as linhas recalculam a própria altura)
                foreach (Control c in Controls)
                    if (c.Visible) c.Width = Math.Max(Theme.S(200), w - c.Margin.Horizontal);
                // Linhas vizinhas (Card.Grouped) viram um bloco só: descobre a primeira e a última de cada bloco
                Card prev = null;
                foreach (Control c in Controls)
                {
                    if (!c.Visible) continue;
                    var g = c as Card; if (g != null && !g.Grouped) g = null;
                    if (prev != null) prev.SetGroup(prev.GroupFirst, g == null);
                    if (g != null) g.SetGroup(prev == null, true);
                    prev = g;
                }
                int gap = Theme.S(12); // respiro depois de cada bloco
                int y = Padding.Top;
                foreach (Control c in Controls)
                {
                    if (!c.Visible) continue;
                    y += c.Margin.Vertical + c.Height + (c is Card k && k.Grouped && k.GroupLast ? gap : 0);
                }
                _content = y + Padding.Bottom;
                if (!Scrollable) { if (Height != _content) Height = _content; }
                _offset = Math.Max(0, Math.Min(_offset, MaxOffset));
                y = Padding.Top - (Scrollable ? _offset : 0);
                foreach (Control c in Controls)
                {
                    if (!c.Visible) continue;
                    y += c.Margin.Top;
                    var loc = new Point(Padding.Left + c.Margin.Left, y);
                    if (c.Location != loc) c.Location = loc;
                    y += c.Height + c.Margin.Bottom + (c is Card k && k.Grouped && k.GroupLast ? gap : 0);
                }
            }
            finally { _in = false; }
            Invalidate();
        }

        /// <summary>Rola pela roda do mouse (delta em unidades de 120 por "clique").</summary>
        public void Wheel(int delta) => ScrollTo(_offset - delta * Theme.S(110) / 120);

        public void ScrollTo(int off)
        {
            off = Math.Max(0, Math.Min(MaxOffset, off));
            if (off == _offset) return;
            _offset = off;
            SuspendLayout(); ResumeLayout(false);
            PerformLayout();
            Update();
        }

        public void ScrollToTop() => ScrollTo(0);

        Rectangle Thumb()
        {
            int h = ClientSize.Height;
            if (_content <= h) return Rectangle.Empty;
            int th = Math.Max(Theme.S(40), h * h / _content);
            int ty = (int)((h - th) * (_offset / (double)MaxOffset));
            return new Rectangle(ClientSize.Width - Theme.S(8), ty, Theme.S(5), th);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (!CanScroll) return;
            var t = Thumb();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(t, t.Width / 2))
            using (var b = new SolidBrush(_drag ? Theme.Muted : Theme.Track)) e.Graphics.FillPath(b, p);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!CanScroll || e.X < ClientSize.Width - Gutter) return;
            var t = Thumb();
            if (!t.Contains(e.X - 2, e.Y) && !t.Contains(e.X, e.Y))
            {
                // clique na trilha: pula para a posição
                ScrollTo((int)((e.Y - t.Height / 2.0) / (ClientSize.Height - t.Height) * MaxOffset));
                t = Thumb();
            }
            _drag = true; _dragStartY = e.Y; _dragStartOff = _offset; Capture = true; Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_drag) { Cursor = CanScroll && e.X >= ClientSize.Width - Gutter ? Cursors.Hand : Cursors.Default; return; }
            var t = Thumb();
            int track = Math.Max(1, ClientSize.Height - t.Height);
            ScrollTo(_dragStartOff + (int)((e.Y - _dragStartY) * (MaxOffset / (double)track)));
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _drag = false; Capture = false; Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { if (Scrollable) Wheel(e.Delta); else base.OnMouseWheel(e); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); PerformLayout(); }
        protected override void OnControlAdded(ControlEventArgs e) { base.OnControlAdded(e); e.Control.SizeChanged += ChildSized; }
        protected override void OnControlRemoved(ControlEventArgs e) { e.Control.SizeChanged -= ChildSized; base.OnControlRemoved(e); }
        void ChildSized(object s, EventArgs e) { if (!_in) { if (IsHandleCreated) BeginInvoke((Action)(() => PerformLayout())); else PerformLayout(); } }
    }

    /// <summary>
    /// No WinForms a roda do mouse vai para o controle com foco, não para o que está sob o cursor.
    /// Este filtro manda a rolagem para a lista (Stack) que está embaixo do mouse.
    /// </summary>
    public class WheelFilter : IMessageFilter
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != 0x020A /*WM_MOUSEWHEEL*/) return false;
            try
            {
                Control c = null;
                try { c = Control.FromChildHandle(WindowFromPoint(Cursor.Position)); } catch { }
                if (c == null)
                {
                    // Alternativa: procura o controle sob o cursor a partir da janela ativa
                    var f = Form.ActiveForm;
                    if (f != null)
                    {
                        c = f;
                        while (true)
                        {
                            var child = c.GetChildAtPoint(c.PointToClient(Cursor.Position), GetChildAtPointSkip.Invisible);
                            if (child == null) break;
                            c = child;
                        }
                    }
                }
                // Deixa listas abertas e combos expandidos rolarem sozinhos
                if (c is ListBox || (c is ComboBox cb && cb.DroppedDown)) return false;
                for (var x = c; x != null; x = x.Parent)
                {
                    if (x is Stack st && st.CanScroll)
                    {
                        int delta = (short)(((long)m.WParam >> 16) & 0xFFFF);
                        st.Wheel(delta);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }
    }

    /// <summary>ListView com tema escuro (cabeçalho, linhas, seleção e caixas de seleção desenhados à mão).</summary>
    public class DarkList : ListView
    {
        public Color RowAlt = Theme.Card;
        readonly ImageList _rowHeight = new ImageList { ImageSize = new Size(1, Theme.S(28)) }; // única forma de aumentar a altura das linhas
        public DarkList()
        {
            View = View.Details; FullRowSelect = true; OwnerDraw = true; BorderStyle = BorderStyle.None;
            HeaderStyle = ColumnHeaderStyle.Nonclickable; HideSelection = false;
            BackColor = Theme.Card; ForeColor = Theme.Text; Font = Theme.Body;
            try { typeof(ListView).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(this, true, null); } catch { }
            SmallImageList = _rowHeight;
            DrawColumnHeader += OnHeader;
            DrawItem += OnItem;
            DrawSubItem += OnSub;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { Native.SetWindowTheme(Handle, "DarkMode_Explorer", null); } catch { }
        }

        void OnHeader(object s, DrawListViewColumnHeaderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Side)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var pen = new Pen(Theme.Border)) e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            var r = e.Bounds; r.X += Theme.S(8); r.Width -= Theme.S(12);
            var fl = (e.Header.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Theme.Small, r, Theme.Muted, fl);
        }

        // Bug do ListView com OwnerDraw + FullRowSelect: ao passar o mouse, o Windows redesenha só o item
        // (DrawItem) sem chamar DrawSubItem — o fundo cobria o nome e ele "sumia". Agora a linha inteira
        // (fundo + todas as colunas) é desenhada no DrawItem, e o DrawSubItem não pinta nada por cima.
        void OnItem(object s, DrawListViewItemEventArgs e)
        {
            bool sel = e.Item.Selected;
            Color bg = sel ? Theme.AccentDim : (e.ItemIndex % 2 == 0 ? BackColor : RowAlt);
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            
            if (View != View.Details) return;
            int x = e.Bounds.Left;
            int[] order = new int[Columns.Count];
            for (int i = 0; i < Columns.Count; i++) order[Columns[i].DisplayIndex] = i;
            foreach (int ci in order)
            {
                var col = Columns[ci];
                var cell = new Rectangle(x, e.Bounds.Top, col.Width, e.Bounds.Height);
                x += col.Width;
                if (ci >= e.Item.SubItems.Count) continue;
                DrawCell(e.Graphics, e.Item, e.Item.SubItems[ci], col, ci, cell);
            }
        }

        void OnSub(object s, DrawListViewSubItemEventArgs e) { e.DrawDefault = false; }

        void DrawCell(Graphics g, ListViewItem item, ListViewItem.ListViewSubItem sub, ColumnHeader col, int colIndex, Rectangle r)
        {
            int tx = r.Left + Theme.S(8);
            if (colIndex == 0 && CheckBoxes)
            {
                int sz = Theme.S(16), cy = r.Top + (r.Height - sz) / 2, cx = r.Left + Theme.S(8);
                var box = new Rectangle(cx, cy, sz, sz);
                var oldMode = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = Theme.Round(box, Theme.S(4)))
                {
                    using (var b = new SolidBrush(item.Checked ? Theme.Accent : Theme.Track)) g.FillPath(b, p);
                }
                if (item.Checked)
                    using (var pen = new Pen(Color.White, Theme.S(2)))
                    {
                        g.DrawLines(pen, new[] {
                            new Point(cx + Theme.S(4), cy + Theme.S(8)),
                            new Point(cx + Theme.S(7), cy + Theme.S(11)),
                            new Point(cx + Theme.S(12), cy + Theme.S(5)) });
                    }
                g.SmoothingMode = oldMode;
                tx = box.Right + Theme.S(10);
            }
            var fl = (col.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            var tr = new Rectangle(tx, r.Top, Math.Max(0, r.Right - tx - Theme.S(6)), r.Height);
            TextRenderer.DrawText(g, sub.Text, Font, tr, sub.ForeColor.IsEmpty || sub.ForeColor == ForeColor ? ForeColor : sub.ForeColor, fl);
        }

        /// <summary>Distribui a largura das colunas para preencher a lista sem barra horizontal. weights=0 → largura fixa atual.</summary>
        public void FitColumns(params float[] weights)
        {
            if (Columns.Count == 0 || Width < 40) return;
            int fixedW = 0; float totalWeight = 0;
            for (int i = 0; i < Columns.Count; i++)
            {
                if (i < weights.Length && weights[i] > 0) totalWeight += weights[i];
                else fixedW += Columns[i].Width;
            }
            int avail = ClientSize.Width - fixedW, used = 0, last = -1;
            if (avail < Theme.S(120) || totalWeight <= 0) return;
            for (int i = 0; i < Columns.Count; i++)
                if (i < weights.Length && weights[i] > 0) { Columns[i].Width = Math.Max(Theme.S(80), (int)(avail * weights[i] / totalWeight)); used += Columns[i].Width; last = i; }
            // O arredondamento sobrava no fim do cabeçalho como uma tira branca
            if (last >= 0 && avail > used) Columns[last].Width += avail - used;
        }
    }
}
