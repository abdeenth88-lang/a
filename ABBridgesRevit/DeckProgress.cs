// AB Bridges - Create Deck window: the deck in 3D (oblique view) on the left, the families filling in one by one as they
// are built; the percentage and the current step on the right. Opened by Next before anything is built (Create / Back),
// the report stays in it at the end (Show Family / Close).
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
        public enum Ask { None, Create, Back, Cancel }

        private sealed class Prof { public List<double[]> Outer; public List<List<double[]>> Voids; }

        private readonly List<StationRow> _st;
        private readonly Dictionary<int, int> _ix = new Dictionary<int, int>();
        private readonly List<string> _names;
        // per family (group index): station index -> profile (offsets in m from the left point of the station)
        private readonly Dictionary<int, Dictionary<int, Prof>> _prof = new Dictionary<int, Dictionary<int, Prof>>();
        private readonly List<(int g, int a, int b, int state)> _pieces = new List<(int, int, int, int)>();   // 0 building, 1 solid, 2 solid + void
        private readonly PlanBox _plan;
        private readonly Label _lGroup, _lStep, _lPct;
        private readonly ProgressBar _bar;
        private readonly TextBox _report;
        private readonly Button _close, _show, _create, _back;
        private readonly CheckBox _xray;
        private readonly LegendBar _legend;
        private Action _showAct;
        private bool _done, _running;
        private Ask _ask = Ask.None;
        private int _groups = 1, _group, _runs = 1, _run;
        private DateTime _last = DateTime.MinValue;

        private static readonly Color CBuild = Color.FromArgb(245, 166, 35);
        private static readonly Color[] Pal =
        {
            Color.FromArgb(30, 110, 200), Color.FromArgb(120, 135, 150), Color.FromArgb(70, 70, 78), Color.FromArgb(160, 95, 50),
            Color.FromArgb(124, 92, 196), Color.FromArgb(46, 160, 90), Color.FromArgb(200, 70, 120), Color.FromArgb(0, 150, 170)
        };
        private static Color FamColor(int g) => Pal[Math.Abs(g) % Pal.Length];

        public static void Start(BridgeExcel bx, int groups, List<string> names = null)
        {
            try
            {
                if (Current != null) { Current._done = true; Current.Close(); }
                Current = new DeckProgress(bx, names) { _groups = Math.Max(1, groups), _running = names == null };
                Current.Show();
                Current.Pump(true);
            }
            catch { Current = null; }
        }

        private DeckProgress(BridgeExcel bx, List<string> names)
        {
            Text = "AB Bridges - Create Deck";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1080, 560);
            MinimumSize = new Size(780, 440);
            Font = LinkTheme.Body;
            BackColor = LinkTheme.Page;
            ShowInTaskbar = true;
            _names = names != null ? new List<string>(names) : new List<string>();

            _st = bx.Stations.Values.Where(r => r.HasPoints).OrderBy(r => r.No).ToList();
            for (int i = 0; i < _st.Count; i++) _ix[_st[i].No] = i;

            var right = new Panel { Dock = DockStyle.Right, Width = 330, Padding = new Padding(12), BackColor = LinkTheme.Page };
            _lGroup = new Label { Dock = DockStyle.Top, Height = 26, Font = new Font(Font.FontFamily, 11f, FontStyle.Bold), Text = names == null ? "Starting…" : "Ready - press Create" };
            _lStep = new Label { Dock = DockStyle.Top, Height = 44, ForeColor = Color.DimGray, Text = names == null ? "" : $"{_names.Count} famil{(_names.Count == 1 ? "y" : "ies")}: " + string.Join(", ", _names) };
            _lPct = new Label { Dock = DockStyle.Top, Height = 40, Font = new Font(Font.FontFamily, 20f, FontStyle.Bold), ForeColor = Brand.Navy, Text = "0 %" };
            _bar = new ProgressBar { Dock = DockStyle.Top, Height = 16, Maximum = 1000 };
            _legend = new LegendBar(this) { Dock = DockStyle.Top, Height = 22 };
            _report = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Visible = false, Font = new Font("Consolas", 8.5f), BackColor = Color.White };

            _close = new Button { Dock = DockStyle.Bottom, Height = 32, Text = "Close", Enabled = names != null };
            _close.Click += (s, e) => { if (!_running && !_done) _ask = Ask.Cancel; Close(); };
            _show = new Button { Dock = DockStyle.Bottom, Height = 32, Text = "Show Family", Visible = false };
            _show.Click += (s, e) => _showAct?.Invoke();
            _create = new Button { Dock = DockStyle.Bottom, Height = 36, Text = "Create", Visible = names != null, BackColor = Brand.Navy, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            _create.Click += (s, e) => _ask = Ask.Create;
            _back = new Button { Dock = DockStyle.Bottom, Height = 32, Text = "‹  Back", Visible = names != null };
            _back.Click += (s, e) => _ask = Ask.Back;

            right.Controls.Add(_report);
            right.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
            right.Controls.Add(_legend);
            right.Controls.Add(_bar);
            right.Controls.Add(_lPct);
            right.Controls.Add(_lStep);
            right.Controls.Add(_lGroup);
            right.Controls.Add(_create);
            right.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 6 });
            right.Controls.Add(_back);
            right.Controls.Add(_show);
            right.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 6 });
            right.Controls.Add(_close);

            var left = new Panel { Dock = DockStyle.Fill };
            _plan = new PlanBox(this) { Dock = DockStyle.Fill };
            _xray = new CheckBox { Text = "X-ray (see the voids)", AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(8, 4, 0, 0) };
            _xray.CheckedChanged += (s, e) => _plan.Invalidate();
            left.Controls.Add(_plan);
            left.Controls.Add(_xray);
            Controls.Add(left);
            Controls.Add(right);
            Brand.AddHeader(this, "Create Deck");
            FormClosing += (s, e) =>
            {
                if (_running && !_done && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
                if (!_running && !_done && _ask == Ask.None) _ask = Ask.Cancel;
            };
            FormClosed += (s, e) => { if (Current == this) Current = null; };
        }

        // ---------------------------------------------------------------- Create / Back (nothing built before)
        public static Ask WaitForCreate()
        {
            var p = Current;
            if (p == null) return Ask.Create;
            try { p.Activate(); } catch { }
            while (p._ask == Ask.None && !p.IsDisposed)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(15);
            }
            Ask a = p.IsDisposed && p._ask == Ask.None ? Ask.Cancel : p._ask;
            if (a == Ask.Create && !p.IsDisposed)
            {
                p._running = true;
                p._create.Visible = p._back.Visible = false;
                p._close.Enabled = false;
                p._lGroup.Text = "Starting…";
                p.Pump(true);
            }
            return a;
        }

        public static void CloseNow()
        {
            var p = Current; if (p == null) return;
            p._done = true;
            try { p.Close(); } catch { }
            Current = null;
        }

        // ---------------------------------------------------------------- reporting (static: nothing happens without a window)
        public static void Group(int index, string name)
        {
            var p = Current; if (p == null) return;
            p._group = index; p._run = 0; p._runs = 1;
            p._lGroup.Text = $"Family {index + 1} of {p._groups}: {name}";
            if (p._names.Count <= index) { while (p._names.Count < index) p._names.Add(""); p._names.Add(name); }
            p._legend.Invalidate();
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
            int g = p._group;
            int k = p._pieces.FindIndex(x => x.g == g && x.a == a && x.b == b);
            if (k >= 0) { if (p._pieces[k].state < state) p._pieces[k] = (g, a, b, state); }
            else p._pieces.Add((g, a, b, state));
            p._plan.Invalidate();
        }

        // the profiles of the current family, read from the family (feet, origin moved): kept as offsets from L (m)
        public static void Profiles(List<(int no, XYZ l, List<XYZ> outer, List<List<XYZ>> voids)> rows)
        {
            var p = Current; if (p == null) return;
            const double M = 0.3048;
            List<double[]> Off(List<XYZ> loop, XYZ l) => loop.Select(q => new[] { (q.X - l.X) * M, (q.Y - l.Y) * M, (q.Z - l.Z) * M }).ToList();
            if (!p._prof.TryGetValue(p._group, out var d)) { d = new Dictionary<int, Prof>(); p._prof[p._group] = d; }
            foreach (var r in rows)
            {
                if (!p._ix.TryGetValue(r.no, out int i) || r.outer == null || r.outer.Count < 3) continue;
                d[i] = new Prof { Outer = Off(r.outer, r.l), Voids = (r.voids ?? new List<List<XYZ>>()).Where(v => v != null && v.Count >= 3).Select(v => Off(v, r.l)).ToList() };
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
            p._done = true; p._running = false;
            p.Overall(1, "Done.", true);
            p._lGroup.Text = "Create Deck - done";
            p._report.Text = (report ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            p._report.Visible = true;
            p._create.Visible = p._back.Visible = false;
            p._close.Enabled = true;
            if (p._showAct != null) { p._show.Visible = true; p._show.Enabled = true; }
            DarkMode.Apply(p);
            try { p.Activate(); } catch { }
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

        // ---------------------------------------------------------------- legend: the families and their colours
        private sealed class LegendBar : Control
        {
            private readonly DeckProgress _p;
            public LegendBar(DeckProgress p) { _p = p; DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent?.BackColor ?? BackColor);
                var items = new List<(Color, string)> { (CBuild, "building") };
                for (int g = 0; g < _p._names.Count; g++) items.Add((FamColor(g), _p._names[g]));
                int x = 0, y = 3;
                foreach (var (c, t) in items)
                {
                    int w = 16 + TextRenderer.MeasureText(t, Font).Width + 10;
                    if (x > 0 && x + w > Width) { x = 0; y += 18; }
                    using (var b = new SolidBrush(c)) e.Graphics.FillRectangle(b, x, y + 2, 12, 12);
                    TextRenderer.DrawText(e.Graphics, t, Font, new Point(x + 16, y), DarkMode.Dark ? Color.Gainsboro : Color.DimGray);
                    x += w;
                }
                int need = y + 20;
                if (Height != need) Height = need;
            }
        }

        // ---------------------------------------------------------------- the deck in 3D
        // oblique view: x along the bridge, the cross sections drawn larger than true (else a 100 m deck is a line)
        private sealed class PlanBox : Control
        {
            private readonly DeckProgress _p;
            public PlanBox(DeckProgress p) { _p = p; DoubleBuffered = true; ResizeRedraw = true; }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                bool dark = DarkMode.Dark, xray = _p._xray.Checked;
                Color bg = dark ? DarkMode.DCard : Color.White;
                g.Clear(bg);
                var st = _p._st;
                int n = st.Count;
                if (n < 2) return;

                double cx0 = (st[0].LX + st[0].RX) / 2, cy0 = (st[0].LY + st[0].RY) / 2;
                double dx = (st[n - 1].LX + st[n - 1].RX) / 2 - cx0, dy = (st[n - 1].LY + st[n - 1].RY) / 2 - cy0;
                double dl = Math.Sqrt(dx * dx + dy * dy); if (dl < 1e-6) { dx = 1; dy = 0; dl = 1; }
                dx /= dl; dy /= dl;
                double nx = -dy, ny = dx;

                // loops in world (m) per family and station; the Excel slab where nothing is read yet
                var groups = _p._prof.Keys.OrderBy(q => q).ToList();
                double[] W(StationRow s, double[] o) => new[] { s.LX + o[0], s.LY + o[1], s.LZ + o[2] };
                List<double[]> Loop(int gi, int i) => _p._prof.TryGetValue(gi, out var d) && d.TryGetValue(i, out var pr) ? pr.Outer.Select(o => W(st[i], o)).ToList() : null;
                List<List<double[]>> Voids(int gi, int i) => _p._prof.TryGetValue(gi, out var d) && d.TryGetValue(i, out var pr) ? pr.Voids.Select(v => v.Select(o => W(st[i], o)).ToList()).ToList() : new List<List<double[]>>();
                List<double[]> Slab(int i)
                {
                    StationRow s = st[i];
                    return new List<double[]> { new[] { s.LX, s.LY, s.LZ }, new[] { s.RX, s.RY, s.RZ }, new[] { s.RX, s.RY, s.RZ - 0.25 }, new[] { s.LX, s.LY, s.LZ - 0.25 } };
                }

                var cen = new double[n][];
                double depth = 0.5, width = 0.5;
                for (int i = 0; i < n; i++)
                {
                    var pts = new List<double[]>(Slab(i));
                    foreach (int gi in groups) { var l = Loop(gi, i); if (l != null) pts.AddRange(l); }
                    double zmax = pts.Max(q => q[2]), zmin = pts.Min(q => q[2]);
                    StationRow s = st[i];
                    cen[i] = new[] { (s.LX + s.RX) / 2, (s.LY + s.RY) / 2, (zmax + zmin) / 2 };
                    depth = Math.Max(depth, zmax - zmin);
                    double yl = pts.Min(q => (q[0] - cen[i][0]) * nx + (q[1] - cen[i][1]) * ny), yr = pts.Max(q => (q[0] - cen[i][0]) * nx + (q[1] - cen[i][1]) * ny);
                    width = Math.Max(width, yr - yl);
                }
                double len = Math.Max(1, st.Max(s => ((s.LX + s.RX) / 2 - cx0) * dx + ((s.LY + s.RY) / 2 - cy0) * dy));
                double F = Math.Max(1, Math.Min(40, Math.Min(0.09 * len / depth, 0.20 * len / width)));

                const double KU = 0.42, KV = 0.30;
                PointF Raw(double[] w, int i)
                {
                    double x = (w[0] - cx0) * dx + (w[1] - cy0) * dy;
                    double y = (w[0] - cx0) * nx + (w[1] - cy0) * ny;
                    double yc = (cen[i][0] - cx0) * nx + (cen[i][1] - cy0) * ny;
                    double yy = yc + F * (y - yc), zz = cen[i][2] + F * (w[2] - cen[i][2]);
                    return new PointF((float)(x + KU * yy), (float)(-zz - KV * yy));
                }
                float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
                void Grow(double[] w, int i) { PointF q = Raw(w, i); u0 = Math.Min(u0, q.X); u1 = Math.Max(u1, q.X); v0 = Math.Min(v0, q.Y); v1 = Math.Max(v1, q.Y); }
                for (int i = 0; i < n; i++)
                {
                    foreach (var w in Slab(i)) Grow(w, i);
                    foreach (int gi in groups) { var l = Loop(gi, i); if (l != null) foreach (var w in l) Grow(w, i); }
                }
                float m = 36;
                float k = Math.Min((Width - 2 * m) / Math.Max(1e-3f, u1 - u0), (Height - 2 * m) / Math.Max(1e-3f, v1 - v0));
                float ox = (Width - (u1 - u0) * k) / 2 - u0 * k, oy = (Height - (v1 - v0) * k) / 2 - v0 * k;
                PointF P(double[] w, int i) { PointF q = Raw(w, i); return new PointF(ox + q.X * k, oy + q.Y * k); }
                double Yv(double[] w) => (w[0] - cx0) * nx + (w[1] - cy0) * ny;

                int StateOf(int gi, int i)
                {
                    int best = -1;
                    foreach (var (pg, a, b, s) in _p._pieces.ToList()) if (pg == gi && i >= a && i + 1 <= b) best = Math.Max(best, s);
                    return best;
                }

                // faint: the Excel slab (nothing read yet) or the outlines of every profile read
                using (var faint = new Pen(dark ? Color.FromArgb(90, 104, 122) : Color.FromArgb(200, 207, 216), 1f))
                {
                    g.DrawLines(faint, Enumerable.Range(0, n).Select(i => P(new[] { st[i].LX, st[i].LY, st[i].LZ }, i)).ToArray());
                    g.DrawLines(faint, Enumerable.Range(0, n).Select(i => P(new[] { st[i].RX, st[i].RY, st[i].RZ }, i)).ToArray());
                    for (int i = 0; i < n; i++)
                    {
                        bool any = false;
                        foreach (int gi in groups) { var l = Loop(gi, i); if (l != null) { g.DrawPolygon(faint, l.Select(w => P(w, i)).ToArray()); any = true; } }
                        if (!any) g.DrawPolygon(faint, Slab(i).Select(w => P(w, i)).ToArray());
                    }
                }

                void Faces(List<double[]> A, List<double[]> B, int i, Action<double, PointF[], double> add)
                {
                    double ycen = (cen[i][0] - cx0) * nx + (cen[i][1] - cy0) * ny;
                    for (int q = 0; q < A.Count; q++)
                    {
                        double[] a0 = A[q], a1 = A[(q + 1) % A.Count];
                        double ey = Yv(a1) - Yv(a0), ez = a1[2] - a0[2];
                        double my = (Yv(a0) + Yv(a1)) / 2 - ycen, mz = (a0[2] + a1[2]) / 2 - cen[i][2];
                        double fy = ez, fz = -ey, fl = Math.Sqrt(fy * fy + fz * fz); if (fl < 1e-9) continue;
                        fy /= fl; fz /= fl;
                        if (fy * my + fz * mz < 0) { fy = -fy; fz = -fz; }       // outward
                        double light = 0.58 + 0.42 * Math.Max(0, fz) + 0.18 * Math.Max(0, -fy);
                        double key = (Yv(a0) + Yv(a1)) / 2 - 0.6 * (a0[2] + a1[2]) / 2 + (fz > 0.3 ? -1e6 : 0);
                        add(key, new[] { P(a0, i), P(a1, i), P(B[(q + 1) % B.Count], i + 1), P(B[q], i + 1) }, light);
                    }
                }

                // faces of the built pieces of every family
                var solidFaces = new List<(double key, PointF[] pts, Color c, bool hollow)>();
                var voidFaces = new List<(double key, PointF[] pts)>();
                foreach (int gi in groups)
                    for (int i = 0; i < n - 1; i++)
                    {
                        int s = StateOf(gi, i);
                        if (s < 0) continue;
                        var A = Loop(gi, i); var B = Loop(gi, i + 1);
                        if (A == null || B == null || A.Count != B.Count) continue;
                        Color c0 = s == 0 ? CBuild : FamColor(gi);
                        bool hollow = s >= 2;                       // a piece with voids (not a diaphragm)
                        Faces(A, B, i, (key, pts, light) =>
                            solidFaces.Add((key, pts, Color.FromArgb(Cl(c0.R * light), Cl(c0.G * light), Cl(c0.B * light)), hollow)));
                        if (xray && hollow)
                        {
                            var va = Voids(gi, i); var vb = Voids(gi, i + 1);
                            if (va.Count == vb.Count)
                                for (int v = 0; v < va.Count; v++)
                                    if (va[v].Count == vb[v].Count) Faces(va[v], vb[v], i, (key, pts, light) => voidFaces.Add((key, pts)));
                        }
                    }

                if (!xray)
                {
                    foreach (var f in solidFaces.OrderByDescending(x => x.key)) using (var b = new SolidBrush(f.c)) g.FillPolygon(b, f.pts);
                    using (var edge = new Pen(Color.FromArgb(70, 0, 0, 0), 0.8f)) foreach (var f in solidFaces) g.DrawPolygon(edge, f.pts);
                }
                else
                {
                    // X-ray: the diaphragms closed (solid, darker), the voids as dark tubes, the rest see-through
                    foreach (var f in solidFaces.Where(x => !x.hollow).OrderByDescending(x => x.key))
                        using (var b = new SolidBrush(Color.FromArgb(Cl(f.c.R * 0.75), Cl(f.c.G * 0.75), Cl(f.c.B * 0.75)))) g.FillPolygon(b, f.pts);
                    using (var vb = new SolidBrush(Color.FromArgb(200, 150, 30, 40)))
                        foreach (var f in voidFaces.OrderByDescending(x => x.key)) g.FillPolygon(vb, f.pts);
                    foreach (var f in solidFaces.Where(x => x.hollow).OrderByDescending(x => x.key))
                        using (var b = new SolidBrush(Color.FromArgb(60, f.c))) g.FillPolygon(b, f.pts);
                    using (var edge = new Pen(Color.FromArgb(90, 0, 0, 0), 0.6f)) foreach (var f in solidFaces) g.DrawPolygon(edge, f.pts);
                }

                // the cut face at the end of every built piece ("the tick"), the voids as holes
                foreach (var (pg, a, b, s) in _p._pieces.ToList())
                {
                    if (b < 0 || b >= n) continue;
                    var l = Loop(pg, b);
                    if (l == null) continue;
                    var cap = l.Select(w => P(w, b)).ToArray();
                    Color c0 = s == 0 ? CBuild : FamColor(pg);
                    using (var br = new SolidBrush(Color.FromArgb(xray ? 120 : 255, Cl(c0.R * 0.8), Cl(c0.G * 0.8), Cl(c0.B * 0.8)))) g.FillPolygon(br, cap);
                    using (var pen = new Pen(dark ? Color.White : Color.FromArgb(30, 40, 55), 1.1f)) g.DrawPolygon(pen, cap);
                    if (s >= 2)
                        using (var hole = new SolidBrush(xray ? Color.FromArgb(200, 150, 30, 40) : bg))
                            foreach (var v in Voids(pg, b)) g.FillPolygon(hole, v.Select(w => P(w, b)).ToArray());
                }

                // D at the bearing axes (red square + name), ID at the internal diaphragms (purple circle)
                using (var f = new Font(Font.FontFamily, 7.5f, FontStyle.Bold))
                using (var tb = new SolidBrush(dark ? Color.White : Color.FromArgb(30, 30, 40)))
                    for (int i = 0; i < n; i++)
                    {
                        StationRow s = st[i];
                        bool axis = string.Equals(s.Type, "Axis", StringComparison.OrdinalIgnoreCase);
                        bool id = (s.Type ?? "").StartsWith("Internal", StringComparison.OrdinalIgnoreCase) && (s.Remark ?? "").TrimEnd().EndsWith(" L");
                        if (!axis && !id) continue;
                        double ztop = s.LZ;
                        foreach (int gi in groups) { var l = Loop(gi, i); if (l != null) ztop = Math.Max(ztop, l.Max(w => w[2])); }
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
                if (F > 1.01) TextRenderer.DrawText(g, $"sections drawn ×{F:0} (length true)", Font, new Point(8, Height - 20), Color.Gray);
            }

            private static int Cl(double v) => (int)Math.Max(0, Math.Min(255, v));
        }
    }
}
