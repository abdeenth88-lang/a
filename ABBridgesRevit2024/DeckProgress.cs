// AB Bridges - Create Deck progress: the plan of the bridge on the left (the pieces fill in as they are built),
// the percentage and the current step on the right; at the end the report stays in the window until it is closed.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using XYZ = Autodesk.Revit.DB.XYZ;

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
        private readonly Button _close, _show;
        private Action _showAct;
        // per station index: the real profile, as offsets (m, shared axes) from the left point of the station
        private readonly Dictionary<int, (List<double[]> outer, List<List<double[]>> voids)> _prof = new Dictionary<int, (List<double[]>, List<List<double[]>>)>();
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
            _show = new Button { Dock = DockStyle.Bottom, Height = 32, Text = "Show Family", Enabled = false, Visible = false };
            _show.Click += (s, e) => _showAct?.Invoke();
            right.Controls.Add(_report);
            right.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
            right.Controls.Add(new LegendBar { Dock = DockStyle.Top, Height = 22 });
            right.Controls.Add(_bar);
            right.Controls.Add(_lPct);
            right.Controls.Add(_lStep);
            right.Controls.Add(_lGroup);
            right.Controls.Add(_show);
            right.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 6 });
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

        // the profiles read from the family (feet, family axes = shared axes, origin moved): kept as offsets from L (m)
        public static void Profiles(List<(int no, XYZ l, List<XYZ> outer, List<List<XYZ>> voids)> rows)
        {
            var p = Current; if (p == null || p._prof.Count > 0) return;
            const double M = 0.3048;
            List<double[]> Off(List<XYZ> loop, XYZ l) => loop.Select(q => new[] { (q.X - l.X) * M, (q.Y - l.Y) * M, (q.Z - l.Z) * M }).ToList();
            foreach (var r in rows)
            {
                if (!p._ix.TryGetValue(r.no, out int i) || r.outer == null || r.outer.Count < 3) continue;
                p._prof[i] = (Off(r.outer, r.l), (r.voids ?? new List<List<XYZ>>()).Where(v => v != null && v.Count >= 3).Select(v => Off(v, r.l)).ToList());
            }
            p._plan.Invalidate();
            p.Pump(true);
        }

        public static void SetShow(Action a)
        {
            var p = Current; if (p == null) return;
            p._showAct = a;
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
            if (p._showAct != null) { p._show.Visible = true; p._show.Enabled = true; }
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

        // the deck seen at an angle (oblique 3D): every station with its real profile, the pieces filling in one by one;
        // the cross sections are drawn larger than true (else a 100 m deck is a line), the length is true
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
                int n = st.Count;
                if (n < 2) return;

                // frame: x along the bridge (first -> last), y across (to the left), z up
                double cx0 = (st[0].LX + st[0].RX) / 2, cy0 = (st[0].LY + st[0].RY) / 2;
                double dx = (st[n - 1].LX + st[n - 1].RX) / 2 - cx0, dy = (st[n - 1].LY + st[n - 1].RY) / 2 - cy0;
                double dl = Math.Sqrt(dx * dx + dy * dy); if (dl < 1e-6) { dx = 1; dy = 0; dl = 1; }
                dx /= dl; dy /= dl;
                double nx = -dy, ny = dx;

                // each station: its loops in world (m), its centre
                var loops = new List<double[]>[n];
                var voids = new List<List<double[]>>[n];
                var cen = new double[n][];
                double depth = 0.5, width = 0.5;
                for (int i = 0; i < n; i++)
                {
                    StationRow s = st[i];
                    double[] L = { s.LX, s.LY, s.LZ }, R = { s.RX, s.RY, s.RZ };
                    if (_p._prof.TryGetValue(i, out var pr))
                    {
                        loops[i] = pr.outer.Select(o => new[] { L[0] + o[0], L[1] + o[1], L[2] + o[2] }).ToList();
                        voids[i] = pr.voids.Select(v => v.Select(o => new[] { L[0] + o[0], L[1] + o[1], L[2] + o[2] }).ToList()).ToList();
                    }
                    else
                    {
                        // no profile (yet): a thin slab between L and R
                        loops[i] = new List<double[]> { L, R, new[] { R[0], R[1], R[2] - 0.25 }, new[] { L[0], L[1], L[2] - 0.25 } };
                        voids[i] = new List<List<double[]>>();
                    }
                    var all = loops[i];
                    double zmax = all.Max(q => q[2]), zmin = all.Min(q => q[2]);
                    cen[i] = new[] { (L[0] + R[0]) / 2, (L[1] + R[1]) / 2, (zmax + zmin) / 2 };
                    depth = Math.Max(depth, zmax - zmin);
                    width = Math.Max(width, Math.Sqrt((L[0] - R[0]) * (L[0] - R[0]) + (L[1] - R[1]) * (L[1] - R[1])));
                }
                double len = Math.Max(1, st.Max(s => ((s.LX + s.RX) / 2 - cx0) * dx + ((s.LY + s.RY) / 2 - cy0) * dy));
                double F = Math.Max(1, Math.Min(40, Math.Min(0.09 * len / depth, 0.20 * len / width)));

                // world -> (u, v) before fitting: across goes back and up, z exaggerated with the section
                const double KU = 0.42, KV = 0.30;
                PointF Raw(double[] w, int i)
                {
                    double x = (w[0] - cx0) * dx + (w[1] - cy0) * dy;
                    double y = (w[0] - cx0) * nx + (w[1] - cy0) * ny;
                    double yc = (cen[i][0] - cx0) * nx + (cen[i][1] - cy0) * ny;
                    double yy = yc + F * (y - yc), zz = cen[i][2] + F * (w[2] - cen[i][2]);
                    return new PointF((float)(x + KU * yy), (float)(-zz - KV * yy));
                }
                // fit
                float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
                for (int i = 0; i < n; i++)
                    foreach (var w in loops[i]) { PointF q = Raw(w, i); u0 = Math.Min(u0, q.X); u1 = Math.Max(u1, q.X); v0 = Math.Min(v0, q.Y); v1 = Math.Max(v1, q.Y); }
                float m = 34;
                float k = Math.Min((Width - 2 * m) / Math.Max(1e-3f, u1 - u0), (Height - 2 * m) / Math.Max(1e-3f, v1 - v0));
                float ox = (Width - (u1 - u0) * k) / 2 - u0 * k, oy = (Height - (v1 - v0) * k) / 2 - v0 * k;
                PointF P(double[] w, int i) { PointF q = Raw(w, i); return new PointF(ox + q.X * k, oy + q.Y * k); }

                // the state of the segment i -> i+1 (-1: not built)
                int StateOf(int i)
                {
                    int best = -1;
                    foreach (var (a, b, s) in _p._pieces.ToList()) if (i >= a && i + 1 <= b) best = Math.Max(best, s);
                    return best;
                }
                Color Base(int s) => s == 0 ? CBuild : s == 1 ? CSolid : CVoid;

                // faces of the built segments, far + low first
                var faces = new List<(double key, PointF[] pts, Color c)>();
                for (int i = 0; i < n - 1; i++)
                {
                    int s = StateOf(i);
                    if (s < 0) continue;
                    var A = loops[i]; var B = loops[i + 1];
                    if (A.Count != B.Count) continue;          // a profile with another number of points: its outline only
                    double yc = (cen[i][0] - cx0) * nx + (cen[i][1] - cy0) * ny;
                    for (int q = 0; q < A.Count; q++)
                    {
                        double[] a0 = A[q], a1 = A[(q + 1) % A.Count];
                        double ey = ((a1[0] - a0[0]) * nx + (a1[1] - a0[1]) * ny), ez = a1[2] - a0[2];
                        double my = ((a0[0] + a1[0]) / 2 - cen[i][0]) * nx + ((a0[1] + a1[1]) / 2 - cen[i][1]) * ny, mz = (a0[2] + a1[2]) / 2 - cen[i][2];
                        double ny2 = ez, nz2 = -ey, nl = Math.Sqrt(ny2 * ny2 + nz2 * nz2); if (nl < 1e-9) continue;
                        ny2 /= nl; nz2 /= nl;
                        if (ny2 * my + nz2 * mz < 0) { ny2 = -ny2; nz2 = -nz2; }       // outward
                        double light = 0.58 + 0.42 * Math.Max(0, nz2) + 0.18 * Math.Max(0, -ny2);
                        Color c0 = Base(s);
                        Color c = Color.FromArgb(Clamp(c0.R * light), Clamp(c0.G * light), Clamp(c0.B * light));
                        double key = (yc + my) - 0.6 * (cen[i][2] + mz);
                        faces.Add((key + (nz2 > 0.3 ? -1e6 : 0), new[] { P(a0, i), P(a1, i), P(B[(q + 1) % B.Count], i + 1), P(B[q], i + 1) }, c));
                    }
                }
                // all stations: the section outlines (faint), and the edge lines along the deck
                using (var faint = new Pen(dark ? Color.FromArgb(90, 104, 122) : Color.FromArgb(200, 207, 216), 1f))
                {
                    for (int i = 0; i < n; i++) g.DrawPolygon(faint, loops[i].Select(w => P(w, i)).ToArray());
                    g.DrawLines(faint, Enumerable.Range(0, n).Select(i => P(new[] { st[i].LX, st[i].LY, st[i].LZ }, i)).ToArray());
                    g.DrawLines(faint, Enumerable.Range(0, n).Select(i => P(new[] { st[i].RX, st[i].RY, st[i].RZ }, i)).ToArray());
                }
                // non-top faces first (far + low first), then the tops
                foreach (var f in faces.OrderByDescending(x => x.key))
                    using (var b = new SolidBrush(f.c)) g.FillPolygon(b, f.pts);
                using (var edge = new Pen(Color.FromArgb(70, 0, 0, 0), 0.8f))
                    foreach (var f in faces) g.DrawPolygon(edge, f.pts);

                // the cut face ("the tick") at the end of every built piece, with the voids
                foreach (var (a, b, s) in _p._pieces.ToList())
                {
                    int i = b;
                    if (i < 0 || i >= n) continue;
                    var cap = loops[i].Select(w => P(w, i)).ToArray();
                    Color c0 = Base(s);
                    using (var br = new SolidBrush(Color.FromArgb(Clamp(c0.R * 0.8), Clamp(c0.G * 0.8), Clamp(c0.B * 0.8)))) g.FillPolygon(br, cap);
                    using (var pen = new Pen(dark ? Color.White : Color.FromArgb(30, 40, 55), 1.2f)) g.DrawPolygon(pen, cap);
                    if (s >= 2)
                        using (var hole = new SolidBrush(dark ? DarkMode.DCard : Color.White))
                            foreach (var v in voids[i]) g.FillPolygon(hole, v.Select(w => P(w, i)).ToArray());
                }

                // markers: D at the bearing axes (red square + name), ID at the internal diaphragms (purple circle)
                using (var f = new Font(Font.FontFamily, 7.5f, FontStyle.Bold))
                using (var tb = new SolidBrush(dark ? Color.White : Color.FromArgb(30, 30, 40)))
                    for (int i = 0; i < n; i++)
                    {
                        StationRow s = st[i];
                        bool axis = string.Equals(s.Type, "Axis", StringComparison.OrdinalIgnoreCase);
                        bool id = (s.Type ?? "").StartsWith("Internal", StringComparison.OrdinalIgnoreCase) && (s.Remark ?? "").TrimEnd().EndsWith(" L");
                        if (!axis && !id) continue;
                        double ztop = loops[i].Max(w => w[2]);
                        PointF q = P(new[] { cen[i][0], cen[i][1], ztop }, i);
                        q = new PointF(q.X, q.Y - 16);
                        if (axis)
                        {
                            using (var rb = new SolidBrush(Color.FromArgb(200, 40, 40))) g.FillRectangle(rb, q.X - 8, q.Y - 8, 16, 16);
                            TextRenderer.DrawText(g, "D", f, new Rectangle((int)q.X - 8, (int)q.Y - 8, 16, 16), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                            g.DrawString(s.Remark ?? "", f, tb, q.X - 8, q.Y - 24);
                        }
                        else
                        {
                            using (var pb = new SolidBrush(Color.FromArgb(124, 92, 196))) g.FillEllipse(pb, q.X - 9, q.Y - 9, 18, 18);
                            TextRenderer.DrawText(g, "ID", f, new Rectangle((int)q.X - 9, (int)q.Y - 9, 18, 18), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                        }
                    }
                TextRenderer.DrawText(g, F > 1.01 ? $"sections drawn ×{F:0} (length true)" : "", Font, new Point(8, Height - 20), Color.Gray);
            }

            private static int Clamp(double v) => (int)Math.Max(0, Math.Min(255, v));

        }
    }
}
