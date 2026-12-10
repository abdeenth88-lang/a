// AB Bridges - Create Deck progress: the plan of the bridge on the left (the pieces fill in as they are built),
// the percentage and the current step on the right; at the end the report stays in the window until it is closed.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ABBridgesRevit
{
    internal sealed class DeckProgress : Form
    {
        public static DeckProgress Current;

        private readonly List<StationRow> _st;
        private readonly Dictionary<int, int> _ix = new Dictionary<int, int>();
        private readonly List<(int a, int b, int state)> _pieces = new List<(int, int, int)>();   // 0 building, 1 solid, 2 void
        private readonly PlanBox _plan;
        private readonly Label _lGroup, _lStep, _lPct;
        private readonly ProgressBar _bar;
        private readonly TextBox _report;
        private readonly Button _close;
        private bool _done;
        private int _groups = 1, _group, _runs = 1, _run;
        private DateTime _last = DateTime.MinValue;

        private static readonly Color CBuild = Color.FromArgb(245, 166, 35), CSolid = Color.FromArgb(30, 110, 200), CVoid = Color.FromArgb(46, 160, 90);

        public static void Start(BridgeExcel bx, int groups)
        {
            try
            {
                Current?.Close();
                Current = new DeckProgress(bx) { _groups = Math.Max(1, groups) };
                Current.Show();
                Current.Pump(true);
            }
            catch { Current = null; }
        }

        private DeckProgress(BridgeExcel bx)
        {
            Text = "AB Bridges - Create Deck";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(980, 520);
            MinimumSize = new Size(760, 420);
            Font = LinkTheme.Body;
            BackColor = LinkTheme.Page;
            ShowInTaskbar = true;

            _st = bx.Stations.Values.Where(r => r.HasPoints).OrderBy(r => r.No).ToList();
            for (int i = 0; i < _st.Count; i++) _ix[_st[i].No] = i;

            var right = new Panel { Dock = DockStyle.Right, Width = 320, Padding = new Padding(12), BackColor = LinkTheme.Page };
            _lGroup = new Label { Dock = DockStyle.Top, Height = 26, Font = new Font(Font.FontFamily, 11f, FontStyle.Bold), Text = "Starting…" };
            _lStep = new Label { Dock = DockStyle.Top, Height = 44, ForeColor = Color.DimGray, Text = "" };
            _lPct = new Label { Dock = DockStyle.Top, Height = 40, Font = new Font(Font.FontFamily, 20f, FontStyle.Bold), ForeColor = Brand.Navy, Text = "0 %" };
            _bar = new ProgressBar { Dock = DockStyle.Top, Height = 16, Maximum = 1000 };
            _report = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Visible = false, Font = new Font("Consolas", 8.5f), BackColor = Color.White };
            _close = new Button { Dock = DockStyle.Bottom, Height = 32, Text = "Close", Enabled = false };
            _close.Click += (s, e) => Close();
            right.Controls.Add(_report);
            right.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
            right.Controls.Add(new LegendBar { Dock = DockStyle.Top, Height = 22 });
            right.Controls.Add(_bar);
            right.Controls.Add(_lPct);
            right.Controls.Add(_lStep);
            right.Controls.Add(_lGroup);
            right.Controls.Add(_close);

            _plan = new PlanBox(this) { Dock = DockStyle.Fill };
            Controls.Add(_plan);
            Controls.Add(right);
            Brand.AddHeader(this, "Create Deck");
            FormClosing += (s, e) => { if (!_done && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            FormClosed += (s, e) => { if (Current == this) Current = null; };
        }

        // ---------------------------------------------------------------- reporting (static: nothing happens without a window)
        public static void Group(int index, string name)
        {
            var p = Current; if (p == null) return;
            p._group = index; p._run = 0; p._runs = 1;
            p._lGroup.Text = $"Family {index + 1} of {p._groups}: {name}";
            p.Set(0, "Reading the profiles…", true);
        }

        public static void Runs(int run, int count)
        {
            var p = Current; if (p == null) return;
            p._run = run; p._runs = Math.Max(1, count);
        }

        // f: 0..1 inside the current run
        public static void Step(double f, string text) => Current?.Set(f, text, false);

        public static void Piece(int fromNo, int toNo, int state)
        {
            var p = Current; if (p == null) return;
            if (!p._ix.TryGetValue(fromNo, out int a) || !p._ix.TryGetValue(toNo, out int b)) return;
            if (a > b) (a, b) = (b, a);
            int k = p._pieces.FindIndex(x => x.a == a && x.b == b);
            if (k >= 0) { if (p._pieces[k].state < state) p._pieces[k] = (a, b, state); }
            else p._pieces.Add((a, b, state));
            p._plan.Invalidate();
        }

        // after the families: saving, loading, placing (overall 0.9 .. 1)
        public static void Tail(double f, string text)
        {
            var p = Current; if (p == null) return;
            p._lGroup.Text = "Finishing";
            p.Overall(0.9 + 0.1 * Math.Max(0, Math.Min(1, f)), text, true);
        }

        public static bool Finish(string report)
        {
            var p = Current; if (p == null) return false;
            p._done = true;
            p.Overall(1, "Done.", true);
            p._lGroup.Text = "Create Deck - done";
            p._report.Text = (report ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            p._report.Visible = true;
            p._close.Enabled = true;
            DarkMode.Apply(p);
            p.Activate();
            p.Pump(true);
            return true;
        }

        private void Set(double f, string text, bool force)
        {
            f = Math.Max(0, Math.Min(1, f));
            double inGroup = (_run + f) / _runs;
            Overall(0.9 * (_group + inGroup) / _groups, text, force);
        }

        private void Overall(double v, string text, bool force)
        {
            int n = (int)Math.Round(Math.Max(0, Math.Min(1, v)) * 1000);
            if (n > _bar.Value || force) _bar.Value = Math.Max(_bar.Value, Math.Min(1000, n));
            _lPct.Text = (_bar.Value / 10) + " %";
            if (text != null) _lStep.Text = text;
            Pump(force);
        }

        private void Pump(bool force)
        {
            if (!force && (DateTime.Now - _last).TotalMilliseconds < 60) return;
            _last = DateTime.Now;
            try { Refresh(); Application.DoEvents(); } catch { }
        }

        // ---------------------------------------------------------------- the plan
        private sealed class LegendBar : Control
        {
            public LegendBar() { DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent?.BackColor ?? BackColor);
                int x = 0;
                foreach (var (c, t) in new[] { (CBuild, "building"), (CSolid, "solid"), (CVoid, "solid + void") })
                {
                    using (var b = new SolidBrush(c)) e.Graphics.FillRectangle(b, x, 5, 12, 12);
                    TextRenderer.DrawText(e.Graphics, t, Font, new Point(x + 16, 3), DarkMode.Dark ? Color.Gainsboro : Color.DimGray);
                    x += 16 + TextRenderer.MeasureText(t, Font).Width + 10;
                }
            }
        }

        private sealed class PlanBox : Control
        {
            private readonly DeckProgress _p;
            public PlanBox(DeckProgress p) { _p = p; DoubleBuffered = true; ResizeRedraw = true; }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                bool dark = DarkMode.Dark;
                g.Clear(dark ? DarkMode.DCard : Color.White);
                var st = _p._st;
                if (st.Count < 2) return;

                // fit: E/N -> pixels, north up
                double x0 = st.Min(s => Math.Min(s.LX, s.RX)), x1 = st.Max(s => Math.Max(s.LX, s.RX));
                double y0 = st.Min(s => Math.Min(s.LY, s.RY)), y1 = st.Max(s => Math.Max(s.LY, s.RY));
                double w = Math.Max(1e-6, x1 - x0), h = Math.Max(1e-6, y1 - y0);
                float m = 30;
                double k = Math.Min((Width - 2 * m) / w, (Height - 2 * m) / h);
                double ox = (Width - w * k) / 2, oy = (Height - h * k) / 2;
                PointF P(double x, double y) => new PointF((float)(ox + (x - x0) * k), (float)(Height - oy - (y - y0) * k));
                PointF[] Quad(int a, int b)
                {
                    var pts = new List<PointF>();
                    for (int i = a; i <= b; i++) pts.Add(P(st[i].LX, st[i].LY));
                    for (int i = b; i >= a; i--) pts.Add(P(st[i].RX, st[i].RY));
                    return pts.ToArray();
                }

                // the whole deck (pale), the pieces (coloured), the edges
                using (var pale = new SolidBrush(dark ? Color.FromArgb(44, 56, 72) : Color.FromArgb(236, 240, 245)))
                    g.FillPolygon(pale, Quad(0, st.Count - 1));
                foreach (var (a, b, s) in _p._pieces.ToList())
                    using (var br = new SolidBrush(Color.FromArgb(s == 0 ? 210 : 235, s == 0 ? CBuild : s == 1 ? CSolid : CVoid)))
                        g.FillPolygon(br, Quad(a, b));
                using (var pen = new Pen(dark ? Color.Gainsboro : Color.FromArgb(60, 70, 85), 1.4f))
                {
                    g.DrawLines(pen, st.Select(s => P(s.LX, s.LY)).ToArray());
                    g.DrawLines(pen, st.Select(s => P(s.RX, s.RY)).ToArray());
                }
                // the axes: a line across and the name
                using (var ap = new Pen(Color.FromArgb(200, 40, 40), 1.6f) { DashStyle = DashStyle.Dash })
                using (var f = new Font(Font.FontFamily, 8.5f, FontStyle.Bold))
                using (var tb = new SolidBrush(dark ? Color.White : Color.FromArgb(30, 30, 40)))
                    foreach (StationRow s in st.Where(s => string.Equals(s.Type, "Axis", StringComparison.OrdinalIgnoreCase)))
                    {
                        PointF a = P(s.LX, s.LY), b = P(s.RX, s.RY);
                        float dx = b.X - a.X, dy = b.Y - a.Y, l = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (l < 1) l = 1;
                        a = new PointF(a.X - dx / l * 10, a.Y - dy / l * 10);
                        b = new PointF(b.X + dx / l * 10, b.Y + dy / l * 10);
                        g.DrawLine(ap, a, b);
                        g.DrawString(s.Remark ?? "", f, tb, b.X + 2, b.Y - 7);
                    }
            }
        }
    }
}
