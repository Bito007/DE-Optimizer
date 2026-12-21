using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using DEOptimizer.Core;

namespace DEOptimizer.UI
{
    /// <summary>Janela flutuante (HUD) sempre no topo com FPS, CPU, RAM e GPU.</summary>
    public class OverlayForm : Form
    {
        readonly Timer _t;
        int _cpu, _ram, _gpu = -1, _disk = -1;
        double _fps;
        bool _drag; Point _dragOff;

        public static OverlayForm Instance { get; private set; }
        public static bool Visible2 => Instance != null && !Instance.IsDisposed;

        public static void Toggle(bool on)
        {
            if (on)
            {
                if (!Visible2) { Instance = new OverlayForm(); Instance.Show(); }
            }
            else if (Visible2)
            {
                Instance.Close(); Instance = null;
                if (!GameBooster.Active) FpsMeter.Stop(); // o medidor do overlay só fica ligado enquanto ele está aberto
            }
            Reg.AppSet("Overlay", on ? "1" : "0");
            try { VisibilityChanged?.Invoke(); } catch { }
        }

        public static event Action VisibilityChanged;

        /// <summary>Abre o overlay já com o FPS ligado (usado pelo menu da bandeja).</summary>
        public static void ShowWithFps()
        {
            ShowFps = true;
            Toggle(true);
            Instance?.Relayout();
        }

        // Sem jogo turbinado, o FPS é medido no app em primeiro plano (troca só depois de 2 leituras iguais)
        string _fgCandidate; int _fgCount;
        static readonly int SelfPid = System.Diagnostics.Process.GetCurrentProcess().Id;
        void FollowForeground()
        {
            if (!ShowFps || GameBooster.Active) { _fgCandidate = null; _fgCount = 0; return; }
            string name = null;
            try
            {
                int pid = Native.ForegroundProcessId(out _);
                if (pid > 4 && pid != SelfPid)
                    using (var p = System.Diagnostics.Process.GetProcessById(pid)) name = p.ProcessName;
            }
            catch { }
            if (name == null || GameBooster.IsNotGame(name)) return; // mantém o que estava medindo
            if (string.Equals(name, FpsMeter.CurrentName, StringComparison.OrdinalIgnoreCase)) { _fgCount = 0; return; }
            if (string.Equals(name, _fgCandidate, StringComparison.OrdinalIgnoreCase)) _fgCount++; else { _fgCandidate = name; _fgCount = 1; }
            if (_fgCount >= 2) { _fgCount = 0; System.Threading.Tasks.Task.Run(() => { try { FpsMeter.Start(name); } catch { } }); }
        }

        public static bool ShowFps { get => Reg.AppGet("OvFps") != "0"; set => Reg.AppSet("OvFps", value ? "1" : "0"); }
        public static bool ShowGpu { get => Reg.AppGet("OvGpu") != "0"; set => Reg.AppSet("OvGpu", value ? "1" : "0"); }
        public static bool ShowDisk { get => Reg.AppGet("OvDisk") == "1"; set => Reg.AppSet("OvDisk", value ? "1" : "0"); }

        OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(10, 11, 14); Opacity = 0.82;
            Font = new Font("Consolas", 10.5f, FontStyle.Bold);
            Size = new Size(Theme.S(168), Theme.S(118));
            int px = int.TryParse(Reg.AppGet("OvX"), out var x) ? x : 24;
            int py = int.TryParse(Reg.AppGet("OvY"), out var y) ? y : 24;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(Math.Max(0, Math.Min(px, wa.Right - Width)), Math.Max(0, Math.Min(py, wa.Bottom - Height)));
            DoubleBuffered = true;
            MouseDown += (s, e) =>
            {
                if (CloseRect.Contains(e.Location)) { Toggle(false); return; }
                _drag = true; _dragOff = e.Location;
            };
            MouseMove += (s, e) => { if (_drag) Location = new Point(Location.X + e.X - _dragOff.X, Location.Y + e.Y - _dragOff.Y); Invalidate(); };
            MouseUp += (s, e) => { _drag = false; Reg.AppSet("OvX", Location.X.ToString()); Reg.AppSet("OvY", Location.Y.ToString()); };
            _t = new Timer { Interval = 1000 };
            _t.Tick += (s, e) => Sample();
            _t.Start();
            Sample();
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/; return cp; }
        }

        void Sample()
        {
            _cpu = Perf.Cpu();
            var r = Perf.Ram(); _ram = r.pct;
            _gpu = ShowGpu ? Perf.Gpu() : -1;
            _disk = ShowDisk ? Perf.Disk() : -1;
            try { FollowForeground(); } catch { }
            _fps = ShowFps ? FpsMeter.Fps : 0;
            Invalidate();
        }

        Rectangle CloseRect => new Rectangle(Width - Theme.S(20), Theme.S(5), Theme.S(15), Theme.S(15));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Round(rect, Theme.S(10)))
            {
                using (var b = new SolidBrush(Color.FromArgb(235, 12, 13, 17))) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255))) g.DrawPath(pen, p);
            }
            // X para fechar o overlay
            var cr = CloseRect;
            bool hover = cr.Contains(PointToClient(Cursor.Position));
            using (var pen = new Pen(hover ? Theme.Danger : Color.FromArgb(150, 160, 175), Theme.S(1.6f)))
            {
                g.DrawLine(pen, cr.Left + Theme.S(3), cr.Top + Theme.S(3), cr.Right - Theme.S(3), cr.Bottom - Theme.S(3));
                g.DrawLine(pen, cr.Right - Theme.S(3), cr.Top + Theme.S(3), cr.Left + Theme.S(3), cr.Bottom - Theme.S(3));
            }
            int y = Theme.S(10);
            void Line(string label, string val, Color c)
            {
                TextRenderer.DrawText(g, label, Font, new Point(Theme.S(12), y), Color.FromArgb(150, 160, 175));
                TextRenderer.DrawText(g, val, Font, new Rectangle(Theme.S(60), y, Width - Theme.S(72), Theme.S(18)), c, TextFormatFlags.Right);
                y += Theme.S(22);
            }
            if (ShowFps) Line("FPS", _fps > 0 ? _fps.ToString("0") : (FpsMeter.Available ? "—" : "n/d"), _fps >= 60 ? Theme.Good : _fps >= 30 ? Theme.Warn : _fps > 0 ? Theme.Danger : Theme.Muted);
            Line("CPU", _cpu + "%", _cpu >= 85 ? Theme.Danger : _cpu >= 60 ? Theme.Warn : Theme.Good);
            Line("RAM", _ram + "%", _ram >= 85 ? Theme.Danger : _ram >= 70 ? Theme.Warn : Theme.Good);
            if (ShowGpu) Line("GPU", _gpu >= 0 ? _gpu + "%" : "n/d", _gpu >= 90 ? Theme.Danger : _gpu >= 60 ? Theme.Warn : _gpu >= 0 ? Theme.Good : Theme.Muted);
            if (ShowDisk) Line("DISCO", _disk >= 0 ? _disk + "%" : "n/d", _disk >= 90 ? Theme.Danger : Theme.Good);
        }

        protected override void OnFormClosing(FormClosingEventArgs e) { _t?.Stop(); base.OnFormClosing(e); }

        /// <summary>Reposiciona a altura conforme o número de linhas visíveis.</summary>
        public void Relayout()
        {
            int lines = 2 + (ShowFps ? 1 : 0) + (ShowGpu ? 1 : 0) + (ShowDisk ? 1 : 0);
            Height = Theme.S(10) * 2 + Theme.S(22) * lines;
            Invalidate();
        }
    }
}
