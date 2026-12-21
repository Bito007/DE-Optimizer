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
        public static readonly Color Bg = Color.FromArgb(15, 17, 21);
        public static readonly Color Side = Color.FromArgb(11, 12, 15);
        public static readonly Color Card = Color.FromArgb(23, 26, 32);
        public static readonly Color CardHover = Color.FromArgb(29, 33, 40);
        public static readonly Color Border = Color.FromArgb(37, 42, 51);
        public static readonly Color Text = Color.FromArgb(233, 236, 241);
        public static readonly Color Muted = Color.FromArgb(140, 148, 163);
        public static readonly Color Accent = Color.FromArgb(79, 140, 255);
        public static readonly Color AccentDim = Color.FromArgb(38, 58, 99);
        public static readonly Color Good = Color.FromArgb(61, 214, 140);
        public static readonly Color Warn = Color.FromArgb(245, 177, 76);
        public static readonly Color Danger = Color.FromArgb(242, 85, 90);
        public static readonly Color Track = Color.FromArgb(48, 54, 65);

        public static float Scale = 1f;
        public static int S(float v) => (int)Math.Round(v * Scale);

        public static readonly Font Body = new Font("Segoe UI", 9.5f);
        public static readonly Font Small = new Font("Segoe UI", 8.5f);
        public static readonly Font Bold = new Font("Segoe UI Semibold", 10f);
        public static readonly Font H2 = new Font("Segoe UI Semibold", 12f);
        public static readonly Font H1 = new Font("Segoe UI Semibold", 17f);
        public static readonly Font Big = new Font("Segoe UI Semibold", 20f);
        public static readonly Font Nav = new Font("Segoe UI", 10f);
        public static readonly Font NavSel = new Font("Segoe UI Semibold", 10f);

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
        }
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
            if (!Enabled) track = Color.FromArgb(35, 39, 46);
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(track)) g.FillPath(b, p);
            int pad = Theme.S(3), k = Height - pad * 2;
            int x = (_on && !_busy) ? Width - pad - k - 1 : pad;
            using (var b = new SolidBrush(_busy ? Theme.Muted : Color.White)) g.FillEllipse(b, x, pad, k, k);
        }
    }

    /// <summary>Botão plano com cantos arredondados.</summary>
    public class FlatBtn : Control
    {
        bool _hover, _down;
        public bool Primary { get; set; }
        public Color? Fill { get; set; }
        public FlatBtn(string text, bool primary = false)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Text = text; Primary = primary; Font = Theme.Bold; Cursor = Cursors.Hand; BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            using (var g = CreateGraphics())
            {
                var sz = TextRenderer.MeasureText(g, text, Font);
                Size = new Size(sz.Width + Theme.S(32), Theme.S(36));
            }
        }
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
            if (!Enabled) bg = Color.FromArgb(35, 39, 46);
            using (var p = Theme.Round(r, Theme.S(8)))
            {
                using (var b = new SolidBrush(bg)) g.FillPath(b, p);
                if (!Primary && Fill == null) using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, r, Enabled ? (Primary ? Color.White : ForeColor) : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Painel com fundo arredondado.</summary>
    public class Card : Panel
    {
        public Color Fill { get; set; } = Theme.Card;
        public Color? Outline { get; set; }
        public int Radius { get; set; } = Theme.S(12);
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
            using (var p = Theme.Round(r, Radius))
            {
                using (var b = new SolidBrush(Fill)) g.FillPath(b, p);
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
            Glyph = glyph; Text = text; Height = Theme.S(40); Cursor = Cursors.Hand; BackColor = Theme.Side;
        }
        public bool Selected { get => _sel; set { _sel = value; Invalidate(); } }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Side);
            var r = new Rectangle(Theme.S(10), Theme.S(2), Width - Theme.S(20), Height - Theme.S(4));
            if (_sel || _hover)
                using (var p = Theme.Round(r, Theme.S(8))) using (var b = new SolidBrush(_sel ? Theme.Card : Color.FromArgb(18, 20, 25))) g.FillPath(b, p);
            if (_sel)
                using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, r.X, r.Y + Theme.S(10), Theme.S(3), r.Height - Theme.S(20));
            var gf = new Font("Segoe MDL2 Assets", 11f);
            TextRenderer.DrawText(g, Glyph, gf, new Rectangle(r.X + Theme.S(12), r.Y, Theme.S(24), r.Height), _sel ? Theme.Accent : Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            gf.Dispose();
            TextRenderer.DrawText(g, Text, _sel ? Theme.NavSel : Theme.Nav, new Rectangle(r.X + Theme.S(44), r.Y, r.Width - Theme.S(44), r.Height),
                _sel ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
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
                int y = Padding.Top;
                foreach (Control c in Controls)
                {
                    if (!c.Visible) continue;
                    y += c.Margin.Top;
                    y += c.Height + c.Margin.Bottom;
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
                    y += c.Height + c.Margin.Bottom;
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
        public Color RowAlt = Theme.CardHover;
        public DarkList()
        {
            View = View.Details; FullRowSelect = true; OwnerDraw = true; BorderStyle = BorderStyle.None;
            HeaderStyle = ColumnHeaderStyle.Nonclickable; HideSelection = false;
            BackColor = Theme.Card; ForeColor = Theme.Text; Font = Theme.Body;
            try { typeof(ListView).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(this, true, null); } catch { }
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
            if (sel) using (var p = new Pen(Theme.Accent)) { e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Top, e.Bounds.Left, e.Bounds.Bottom); }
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
            int avail = ClientSize.Width - fixedW - Theme.S(4);
            if (avail < Theme.S(120) || totalWeight <= 0) return;
            for (int i = 0; i < Columns.Count; i++)
                if (i < weights.Length && weights[i] > 0) Columns[i].Width = Math.Max(Theme.S(80), (int)(avail * weights[i] / totalWeight));
        }
    }
}
