// AB Bridges - Create Sheets "Preview": the plan of the deck family as it is in the model (every edge: the thickness
// changes, the voids), the axes and every checked section where it will be cut, looking where it will look.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using Control = System.Windows.Forms.Control;
using Rectangle = System.Drawing.Rectangle;
using Font = System.Drawing.Font;

namespace ABBridgesRevit
{
    // the geometry of the sections (the same as the views are made with), in internal feet
    internal sealed class SheetsGeom
    {
        public readonly List<StationRow> Rows;
        public readonly List<(PointF a, PointF b)> DeckEdges = new List<(PointF, PointF)>();
        public readonly string DeckNote;
        private readonly Func<double, double, double, XYZ> _p;

        private static double Ft(double m) => UnitUtils.ConvertToInternalUnits(m, UnitTypeId.Meters);
        public XYZ L(StationRow r) => _p(r.LX, r.LY, r.LZ);
        public XYZ R(StationRow r) => _p(r.RX, r.RY, r.RZ);
        public XYZ C(StationRow r) => (L(r) + R(r)) / 2;
        private static XYZ H(XYZ v) { var h = new XYZ(v.X, v.Y, 0); return h.GetLength() < 1e-9 ? XYZ.BasisX : h.Normalize(); }

        public SheetsGeom(Document doc, BridgeExcel bx)
        {
            var log = new StringBuilder();
            _p = SheetsRun.Mapper(doc, bx, log, out ElementId deckId);
            Rows = bx.Stations.Values.Where(r => r.HasPoints).OrderBy(r => r.No).ToList();
            Element deck = deckId == ElementId.InvalidElementId ? null : doc.GetElement(deckId);
            if (deck == null) { DeckNote = "The deck is not in the project (Create Deck) - the plan is from the Excel."; return; }
            DeckNote = log.ToString().Trim();
            try
            {
                void Walk(GeometryElement ge)
                {
                    if (ge == null) return;
                    foreach (GeometryObject go in ge)
                    {
                        if (go is Solid so && so.Volume > 1e-9)
                            foreach (Edge ed in so.Edges)
                            {
                                IList<XYZ> pts = ed.Tessellate();
                                for (int i = 1; i < pts.Count; i++)
                                {
                                    var a = new PointF((float)pts[i - 1].X, (float)pts[i - 1].Y);
                                    var b = new PointF((float)pts[i].X, (float)pts[i].Y);
                                    if (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) > 1e-4) DeckEdges.Add((a, b));
                                }
                            }
                        else if (go is GeometryInstance gi) Walk(gi.GetInstanceGeometry());
                    }
                }
                Walk(deck.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine }));
            }
            catch { }
        }

        private StationRow Row(string remark) => Rows.FirstOrDefault(r => r.Remark.Trim().Equals(remark, StringComparison.OrdinalIgnoreCase));
        private List<StationRow> Axes => Rows.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase)).ToList();
        public XYZ Tangent(StationRow r)
        {
            int i = Rows.IndexOf(r);
            StationRow a = Rows[Math.Max(0, i - 1)], b = Rows[Math.Min(Rows.Count - 1, i + 1)];
            return H(C(b) - C(a));
        }

        public IEnumerable<(string name, XYZ a, XYZ b)> AxisLines()
        {
            foreach (StationRow r in Axes) yield return (r.Remark.Trim(), L(r), R(r));
        }

        // the line of a section in plan (a -> b) and the direction it looks
        public bool Line(SecItem it, double extra, out XYZ a, out XYZ b, out XYZ look)
        {
            a = b = look = null;
            var axes = Axes;
            if (it.Kind == SecKind.Typical)
            {
                if (axes.Count < 2) return false;
                double mid = (axes[0].Sta + axes[1].Sta) / 2;
                StationRow m = Rows.Where(r => r.Sta > axes[0].Sta && r.Sta < axes[1].Sta).OrderBy(r => Math.Abs(r.Sta - mid)).FirstOrDefault();
                if (m == null) return false;
                return Across(m, C(m), Tangent(m), out a, out b, out look);
            }
            StationRow ax = Row(it.Axis);
            if (ax == null) return false;
            XYZ T = Tangent(ax);
            bool first = axes.FirstOrDefault() == ax, last = axes.LastOrDefault() == ax;
            switch (it.Kind)
            {
                case SecKind.Diaphragm:
                {
                    StationRow fb = Row(it.Axis + " Before"), fa = Row(it.Axis + " After");
                    if (fb == null || fa == null) return Across(ax, C(ax), T, out a, out b, out look);
                    return Across(fb, (C(fb) + C(fa)) / 2, T, out a, out b, out look);
                }
                case SecKind.Support:
                {
                    StationRow face = Row(it.Axis + (last ? " Before" : " After")) ?? ax;
                    XYZ lk = last ? -T : T;
                    XYZ o = C(face) + lk * (Ft(0.01) + (face == ax ? Ft(0.5) : 0));
                    return Across(face, o, lk, out a, out b, out look);
                }
                case SecKind.Side:
                {
                    double sa = ax.Sta;
                    var near = Rows.Where(r => r.Remark.Trim().StartsWith(it.Axis + " ", StringComparison.OrdinalIgnoreCase) && !double.IsNaN(r.Sta)).ToList();
                    double lo = near.Where(r => r.Sta < sa).Select(r => r.Sta - sa).DefaultIfEmpty(0).Min();
                    double hi = near.Where(r => r.Sta > sa).Select(r => r.Sta - sa).DefaultIfEmpty(0).Max();
                    double x0 = lo < -1e-6 ? lo - extra : -0.5, x1 = hi > 1e-6 ? hi + extra : 0.5;
                    if (first && lo > -1e-6) x0 = -1.0;
                    XYZ o = C(ax);
                    a = o + T * Ft(x0); b = o + T * Ft(x1);
                    look = H(XYZ.BasisZ.CrossProduct(T));
                    return true;
                }
            }
            return false;
        }

        private bool Across(StationRow r, XYZ origin, XYZ lookHint, out XYZ a, out XYZ b, out XYZ look)
        {
            XYZ d = H(R(r) - L(r));
            XYZ n = H(XYZ.BasisZ.CrossProduct(d));
            if (n.DotProduct(lookHint) < 0) n = -n;
            double half = L(r).DistanceTo(R(r)) / 2 + Ft(1.0);
            a = origin - d * half; b = origin + d * half; look = n;
            return true;
        }
    }

    // the plan: zoom with the wheel, move with the mouse, double click to fit
    internal sealed class SheetsPreviewBox : Control
    {
        public SheetsGeom Geom;
        public Func<IEnumerable<SecItem>> Items;
        public Func<double> Extra;
        private float _k = 1, _ox, _oy;
        private bool _fitted;
        private Point _drag; private bool _dragging;

        public SheetsPreviewBox()
        {
            DoubleBuffered = true; ResizeRedraw = true;
            MouseWheel += (s, e) =>
            {
                float f = e.Delta > 0 ? 1.2f : 1 / 1.2f;
                _ox = e.X - (e.X - _ox) * f; _oy = e.Y - (e.Y - _oy) * f; _k *= f;
                Invalidate();
            };
            MouseDown += (s, e) => { _drag = e.Location; _dragging = true; Focus(); };
            MouseUp += (s, e) => _dragging = false;
            MouseMove += (s, e) => { if (!_dragging) return; _ox += e.X - _drag.X; _oy += e.Y - _drag.Y; _drag = e.Location; Invalidate(); };
            DoubleClick += (s, e) => { _fitted = false; Invalidate(); };
        }

        public void Reset() { _fitted = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool dark = DarkMode.Dark;
            Color bg = dark ? DarkMode.DCard : Color.White, ink = dark ? DarkMode.DInk : Color.FromArgb(40, 48, 60);
            g.Clear(bg);
            if (Geom == null) { TextRenderer.DrawText(g, "Choose a bridge.", Font, new Point(12, 12), Color.Gray); return; }

            // the plan of the bridge: north up
            var pts = new List<PointF>();
            foreach (var (a, b) in Geom.DeckEdges) { pts.Add(a); pts.Add(b); }
            foreach (StationRow r in Geom.Rows) { XYZ l = Geom.L(r), rr = Geom.R(r); pts.Add(new PointF((float)l.X, (float)l.Y)); pts.Add(new PointF((float)rr.X, (float)rr.Y)); }
            if (pts.Count < 2) return;
            if (!_fitted)
            {
                float x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
                float m = 30;
                _k = Math.Min((Width - 2 * m) / Math.Max(1e-3f, x1 - x0), (Height - 2 * m) / Math.Max(1e-3f, y1 - y0));
                _ox = (Width - (x1 - x0) * _k) / 2 - x0 * _k;
                _oy = (Height + (y1 - y0) * _k) / 2 + y0 * _k;
                _fitted = true;
            }
            PointF S(double x, double y) => new PointF((float)(_ox + x * _k), (float)(_oy - y * _k));
            PointF SX(XYZ p) => S(p.X, p.Y);

            // the deck family itself (every edge) or, without it, the edges of the Excel
            using (var pen = new Pen(dark ? Color.FromArgb(170, 182, 198) : Color.FromArgb(90, 100, 115), 1f))
            {
                if (Geom.DeckEdges.Count > 0)
                    foreach (var (a, b) in Geom.DeckEdges) g.DrawLine(pen, S(a.X, a.Y), S(b.X, b.Y));
                else
                {
                    g.DrawLines(pen, Geom.Rows.Select(r => SX(Geom.L(r))).ToArray());
                    g.DrawLines(pen, Geom.Rows.Select(r => SX(Geom.R(r))).ToArray());
                }
            }

            // the axes: red dashed lines a little longer than the deck, the name at the end
            using (var ap = new Pen(Color.FromArgb(220, 60, 60), 1.4f) { DashStyle = DashStyle.Dash })
            using (var f = ABBridgesRevit.Ui.F(Font.FontFamily, 8.5f, FontStyle.Bold))
                foreach (var (name, l, r) in Geom.AxisLines())
                {
                    PointF a = SX(l), b = SX(r);
                    float dx = b.X - a.X, dy = b.Y - a.Y, dl = (float)Math.Sqrt(dx * dx + dy * dy); if (dl < 1) dl = 1;
                    a = new PointF(a.X - dx / dl * 14, a.Y - dy / dl * 14); b = new PointF(b.X + dx / dl * 14, b.Y + dy / dl * 14);
                    g.DrawLine(ap, a, b);
                    var sz = TextRenderer.MeasureText(name, f);
                    var rc = new Rectangle((int)(b.X + dx / dl * 4) - sz.Width / 2 - 4, (int)(b.Y + dy / dl * 4) - sz.Height / 2 - 1, sz.Width + 8, sz.Height + 2);
                    using (var bb = new SolidBrush(Color.FromArgb(200, 40, 40))) g.FillRectangle(bb, rc);
                    TextRenderer.DrawText(g, name, f, rc, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }

            // the checked sections: the cut line, an arrow where it looks, its short name
            double extra = Extra?.Invoke() ?? 1.0;
            using (var sp = new Pen(Color.FromArgb(0, 190, 220), 2.2f))
            using (var spSide = new Pen(Color.FromArgb(255, 170, 40), 2.2f))
            using (var f = ABBridgesRevit.Ui.F(Font.FontFamily, 8f, FontStyle.Bold))
                foreach (SecItem it in Items?.Invoke() ?? Enumerable.Empty<SecItem>())
                {
                    if (!Geom.Line(it, extra, out XYZ a, out XYZ b, out XYZ look)) continue;
                    Pen pen = it.Kind == SecKind.Side ? spSide : sp;
                    PointF pa = SX(a), pb = SX(b);
                    g.DrawLine(pen, pa, pb);
                    // the arrows at both ends, pointing where the view looks
                    var lk = new PointF((float)look.X, -(float)look.Y);
                    float ll = (float)Math.Sqrt(lk.X * lk.X + lk.Y * lk.Y); if (ll < 1e-6) ll = 1;
                    lk = new PointF(lk.X / ll, lk.Y / ll);
                    foreach (PointF p in new[] { pa, pb })
                    {
                        var tip = new PointF(p.X + lk.X * 14, p.Y + lk.Y * 14);
                        var side = new PointF(-lk.Y * 5, lk.X * 5);
                        using (var br = new SolidBrush(pen.Color))
                            g.FillPolygon(br, new[] { tip, new PointF(p.X + side.X, p.Y + side.Y), new PointF(p.X - side.X, p.Y - side.Y) });
                    }
                    string tag = it.Kind == SecKind.Diaphragm ? it.Axis + " D" : it.Kind == SecKind.Support ? it.Axis + " S" : it.Kind == SecKind.Side ? it.Axis + " Side" : "Typical";
                    TextRenderer.DrawText(g, tag, f, new Point((int)(pa.X - lk.X * 18) - 10, (int)(pa.Y - lk.Y * 18) - 7), pen.Color);
                }

            string note = Geom.DeckNote ?? "";
            if (note != "") TextRenderer.DrawText(g, note, Font, new Rectangle(8, Height - 36, Width - 16, 32), Color.Gray, TextFormatFlags.WordBreak);
            TextRenderer.DrawText(g, "wheel: zoom · drag: move · double click: fit", Font, new Point(8, 6), Color.Gray);
        }
    }
}
