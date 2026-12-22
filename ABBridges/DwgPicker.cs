// AB Bridges - pick objects without the Civil 3D window (used when the dialog is opened from Revit, Civil minimized).
// Left: the layers (tick a layer = all its objects). Right: the plan of the drawing; click an object to add / remove it,
// wheel = zoom, right or middle drag = pan, double click = zoom all. What is already set (alignment, edges, axes) is drawn
// in its colour so the bridge is easy to find.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Font = System.Drawing.Font;

namespace ABBridges
{
    internal sealed class DwgPicker : Form
    {
        private sealed class Item
        {
            public ObjectId Id; public string Layer; public List<PointF[]> Loops = new List<PointF[]>(); public RectangleF Box; public double Area;
            public PointF[] P { set { Loops = new List<PointF[]> { value }; } }
        }
        private readonly List<Item> _ctx = new List<Item>();      // surfaces mode: alignment / edges / axes drawn for orientation
        private bool _surf;

        private readonly List<Item> _items = new List<Item>();
        private readonly HashSet<ObjectId> _sel = new HashSet<ObjectId>();
        private readonly Dictionary<ObjectId, Color> _context = new Dictionary<ObjectId, Color>();
        private readonly bool _multi;
        private readonly Color _color;
        private readonly CheckedListBox _layers = new CheckedListBox();
        private readonly Canvas _canvas;
        private readonly Label _count = new Label();
        private bool _filling;

        public List<ObjectId> Selected => _sel.ToList();
        public static bool WantCivil;     // "Pick in Civil 3D" pressed: the caller picks in the drawing (Civil window shown)

        // types: DXF names, e.g. "LINE,ARC,LWPOLYLINE,POLYLINE,SPLINE"
        public static List<ObjectId> Choose(IWin32Window owner, Database db, string title, string hint, string types, bool multi,
                                            IEnumerable<ObjectId> current, Color color, Dictionary<ObjectId, Color> context)
        {
            WantCivil = false;
            using (var f = new DwgPicker(db, title, hint, types, multi, current, color, context))
            {
                if (f._items.Count == 0)
                {
                    MessageBox.Show(owner, "No matching objects (" + types + ") in the model space of this drawing.", "AB Bridges", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return null;
                }
                return f.ShowDialog(owner) == DialogResult.OK ? f.Selected : null;
            }
        }

        // surfaces: their borders in the plan, click on (or inside) a surface; the list on the left = the surface names
        public static List<ObjectId> ChooseSurfaces(IWin32Window owner, Autodesk.AutoCAD.ApplicationServices.Document doc, string title, string hint,
                                                    IEnumerable<ObjectId> current, Color color, Dictionary<ObjectId, Color> context)
        {
            WantCivil = false;
            using (var f = new DwgPicker(doc, title, hint, current, color, context))
            {
                if (f._items.Count == 0)
                {
                    MessageBox.Show(owner, "There are no surfaces in this drawing.", "AB Bridges", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return null;
                }
                return f.ShowDialog(owner) == DialogResult.OK ? f.Selected : null;
            }
        }

        private DwgPicker(Autodesk.AutoCAD.ApplicationServices.Document doc, string title, string hint, IEnumerable<ObjectId> current, Color color, Dictionary<ObjectId, Color> context)
            : this(doc.Database, title, hint, null, true, current, color, context, doc) { }

        private DwgPicker(Database db, string title, string hint, string types, bool multi, IEnumerable<ObjectId> current, Color color, Dictionary<ObjectId, Color> context)
            : this(db, title, hint, types, multi, current, color, context, null) { }

        private DwgPicker(Database db, string title, string hint, string types, bool multi, IEnumerable<ObjectId> current, Color color, Dictionary<ObjectId, Color> context,
                          Autodesk.AutoCAD.ApplicationServices.Document surfDoc)
        {
            _surf = surfDoc != null;
            _multi = multi; _color = color;
            if (context != null) foreach (var kv in context) _context[kv.Key] = kv.Value;
            Text = "AB Bridges - " + title;
            Font = Theme.Body; BackColor = Theme.Page;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1000, 640); MinimumSize = new Size(700, 450);
            ShowInTaskbar = false;
            Brand.SetIcon(this);

            if (_surf) ReadSurfaces(surfDoc, context); else ReadDwg(db, types);
            foreach (ObjectId id in current ?? Enumerable.Empty<ObjectId>()) if (_items.Any(i => i.Id == id)) _sel.Add(id);

            var head = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Theme.Navy };
            head.Controls.Add(new Label { Text = title, ForeColor = Color.White, Font = Ui.F("Segoe UI Semibold", 11f), AutoSize = true, Location = new Point(12, 4) });
            head.Controls.Add(new Label { Text = hint, ForeColor = Color.FromArgb(200, 210, 225), AutoSize = true, Location = new Point(13, 26) });

            var left = new Panel { Dock = DockStyle.Left, Width = 230, Padding = new Padding(8) };
            left.Controls.Add(_layers);
            _layers.Dock = DockStyle.Fill; _layers.CheckOnClick = true; _layers.BorderStyle = BorderStyle.FixedSingle; _layers.IntegralHeight = false;
            left.Controls.Add(new Label { Text = _surf ? "Surfaces (tick or click in the plan)" : multi ? "Layers (tick = all its objects)" : "Layers (tick = show only this layer)", Dock = DockStyle.Top, Height = 22, Font = Theme.Bold, ForeColor = Theme.Navy });
            foreach (var g in _items.GroupBy(i => i.Layer).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                _layers.Items.Add(new LayerRow { Name = g.Key, Count = g.Count() });
            _layers.ItemCheck += (s, e) => BeginInvoke((Action)(() => LayerChecked(e.Index)));

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(10, 8, 10, 8) };
            var ok = new NiceButton { Text = "OK", Look = Look.Primary, Width = 110, Dock = DockStyle.Right };
            var cancel = new NiceButton { Text = "Cancel", Width = 100, Dock = DockStyle.Right };
            var clear = new NiceButton { Text = "Clear", Width = 90, Dock = DockStyle.Left };
            var all = new NiceButton { Text = "Zoom all", Width = 100, Dock = DockStyle.Left };
            var inCivil = new NiceButton { Text = "Pick in Civil 3D", Look = Look.Accent, Width = 140, Dock = DockStyle.Left };
            inCivil.Click += (s, e) => { WantCivil = true; DialogResult = DialogResult.Cancel; Close(); };
            _count.Dock = DockStyle.Fill; _count.TextAlign = ContentAlignment.MiddleCenter; _count.ForeColor = Theme.Navy; _count.Font = Theme.Bold;
            bottom.Controls.Add(_count); bottom.Controls.Add(all); bottom.Controls.Add(new Panel { Width = 8, Dock = DockStyle.Left }); bottom.Controls.Add(inCivil); bottom.Controls.Add(new Panel { Width = 8, Dock = DockStyle.Left }); bottom.Controls.Add(clear);
            bottom.Controls.Add(new Panel { Width = 8, Dock = DockStyle.Right }); bottom.Controls.Add(ok);
            bottom.Controls.Add(new Panel { Width = 8, Dock = DockStyle.Right }); bottom.Controls.Add(cancel);
            ok.Click += (s, e) =>
            {
                if (_sel.Count == 0) { MessageBox.Show(this, "Nothing selected: click the object(s) in the plan, or tick a layer.", "AB Bridges"); return; }
                DialogResult = DialogResult.OK; Close();
            };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            clear.Click += (s, e) => { _sel.Clear(); SyncLayers(); Changed(); };

            _canvas = new Canvas(this) { Dock = DockStyle.Fill };
            all.Click += (s, e) => _canvas.ZoomAll();

            Controls.Add(_canvas); Controls.Add(left); Controls.Add(bottom); Controls.Add(head);
            AcceptButton = ok; CancelButton = cancel;
            SyncLayers();
            Changed();
            _drawing = db.Filename ?? "";
            // the plan opens where it was left the last time in this drawing; the first time: what is set, else everything
            Shown += (s, e) =>
            {
                if (s_view != null && s_view.Drawing == _drawing) _canvas.SetView(s_view.X - _x0, s_view.Y - _y0, s_view.K);
                else if (_sel.Count > 0) _canvas.ZoomTo(_sel);
                else _canvas.ZoomAll();
            };
            FormClosing += (s, e) => { var v = _canvas.GetView(); if (v.k > 0) s_view = new PlanView { Drawing = _drawing, X = _x0 + v.x, Y = _y0 + v.y, K = v.k }; };
            DarkMode.Apply(this);
        }

        // the last zoom of the plan (drawing coordinates): one for all the picks - alignment, edges, axes, centerline, surfaces
        private sealed class PlanView { public string Drawing; public double X, Y; public float K; }
        private static PlanView s_view;
        private readonly string _drawing;

        private sealed class LayerRow
        {
            public string Name; public int Count;
            public override string ToString() => $"{Name}   ({Count})";
        }

        private void ReadDwg(Database db, string types)
        {
            var allowed = new HashSet<string>(types.Split(','), StringComparer.OrdinalIgnoreCase);
            using (Transaction tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    if (!allowed.Contains(id.ObjectClass.DxfName)) continue;
                    try
                    {
                        if (!(tr.GetObject(id, OpenMode.ForRead) is Curve c)) continue;
                        PointF[] p = Sample(c);
                        if (p.Length < 2) continue;
                        float x0 = p.Min(q => q.X), y0 = p.Min(q => q.Y), x1 = p.Max(q => q.X), y1 = p.Max(q => q.Y);
                        _items.Add(new Item { Id = id, Layer = c.Layer, P = p, Box = RectangleF.FromLTRB(x0, y0, x1, y1) });
                    }
                    catch { }
                }
                tr.Commit();
            }
        }

        private void ReadSurfaces(Autodesk.AutoCAD.ApplicationServices.Document doc, Dictionary<ObjectId, Color> context)
        {
            Database db = doc.Database;
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in Autodesk.Civil.ApplicationServices.CivilApplication.ActiveDocument.GetSurfaceIds())
                {
                    if (!BridgeSettings.Valid(id)) continue;
                    if (!(tr.GetObject(id, OpenMode.ForRead) is Autodesk.Civil.DatabaseServices.Surface s)) continue;
                    var it = new Item { Id = id, Layer = s.Name };
                    // the border (Extract Border, read, then erased again - nothing stays in the drawing)
                    try
                    {
                        var m = s.GetType().GetMethod("ExtractBorder", new[] { typeof(Autodesk.Civil.SurfaceExtractionSettingsType) });
                        if (m != null && m.Invoke(s, new object[] { Autodesk.Civil.SurfaceExtractionSettingsType.Plan }) is ObjectIdCollection ids)
                            foreach (ObjectId bid in ids)
                            {
                                if (tr.GetObject(bid, OpenMode.ForWrite) is Curve c)
                                {
                                    PointF[] p = Sample(c, 1500);
                                    if (p.Length >= 2) it.Loops.Add(p);
                                    c.Erase();
                                }
                            }
                    }
                    catch { }
                    if (it.Loops.Count == 0)
                    {
                        try
                        {
                            Extents3d e = s.GeometricExtents;
                            it.Loops.Add(new[] { W(e.MinPoint.X, e.MinPoint.Y), W(e.MaxPoint.X, e.MinPoint.Y), W(e.MaxPoint.X, e.MaxPoint.Y),
                                                 W(e.MinPoint.X, e.MaxPoint.Y), W(e.MinPoint.X, e.MinPoint.Y) });
                        }
                        catch { continue; }
                    }
                    var all = it.Loops.SelectMany(q => q).ToList();
                    it.Box = RectangleF.FromLTRB(all.Min(q => q.X), all.Min(q => q.Y), all.Max(q => q.X), all.Max(q => q.Y));
                    it.Area = it.Loops.Sum(l => Math.Abs(PolyArea(l)));
                    _items.Add(it);
                }
                // alignment, edges, axes, centerline for orientation
                foreach (var kv in context ?? new Dictionary<ObjectId, Color>())
                {
                    try
                    {
                        if (!BridgeSettings.Valid(kv.Key) || !(tr.GetObject(kv.Key, OpenMode.ForRead) is Curve c)) continue;
                        PointF[] p = Sample(c);
                        if (p.Length >= 2) _ctx.Add(new Item { Id = kv.Key, Layer = "", P = p });
                    }
                    catch { }
                }
                tr.Commit();
            }
        }

        private static double PolyArea(PointF[] p)
        {
            double a = 0;
            for (int i = 0; i + 1 < p.Length; i++) a += (double)p[i].X * p[i + 1].Y - (double)p[i + 1].X * p[i].Y;
            return a / 2;
        }

        private static bool Inside(PointF[] poly, PointF w)
        {
            bool c = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if (((poly[i].Y > w.Y) != (poly[j].Y > w.Y)) && (w.X < (poly[j].X - poly[i].X) * (w.Y - poly[i].Y) / (poly[j].Y - poly[i].Y + 1e-12) + poly[i].X)) c = !c;
            return c;
        }

        // coordinates kept relative to the first point read (Dubai coordinates are ~2,800 km: a float would lose ~0.25 m)
        private double _x0, _y0; private bool _hasOrigin;

        private PointF W(double x, double y)
        {
            if (!_hasOrigin) { _x0 = x; _y0 = y; _hasOrigin = true; }
            return new PointF((float)(x - _x0), (float)(y - _y0));
        }

        private PointF[] Sample(Curve c, int max = 2000)
        {
            var res = new List<PointF>();
            if (c is Line ln) { res.Add(W(ln.StartPoint.X, ln.StartPoint.Y)); res.Add(W(ln.EndPoint.X, ln.EndPoint.Y)); return res.ToArray(); }
            if (c is Polyline pl)
            {
                // the real vertices; arcs (bulges) in small pieces
                int nv = pl.NumberOfVertices, segs = pl.Closed ? nv : nv - 1;
                for (int i = 0; i < segs; i++)
                {
                    Point2d a = pl.GetPoint2dAt(i);
                    if (i == 0) res.Add(W(a.X, a.Y));
                    double bulge = pl.GetBulgeAt(i);
                    if (Math.Abs(bulge) < 1e-9) { Point2d b = pl.GetPoint2dAt((i + 1) % nv); res.Add(W(b.X, b.Y)); continue; }
                    double d0 = pl.GetDistanceAtParameter(i), d1 = pl.GetDistanceAtParameter(i + 1 > pl.EndParam ? pl.EndParam : i + 1);
                    int n = Math.Max(8, Math.Min(64, (int)((d1 - d0) / 0.5)));
                    for (int k = 1; k <= n; k++) { Point3d q = pl.GetPointAtDist(d0 + (d1 - d0) * k / n); res.Add(W(q.X, q.Y)); }
                }
                return res.ToArray();
            }
            double len = c.GetDistanceAtParameter(c.EndParam);
            if (!(len > 1e-6)) return new PointF[0];
            int m = Math.Max(16, Math.Min(max, (int)(len / 0.5)));
            for (int i = 0; i <= m; i++) { Point3d q = c.GetPointAtDist(len * i / m); res.Add(W(q.X, q.Y)); }
            return res.ToArray();
        }

        private void LayerChecked(int index)
        {
            if (_filling || index < 0 || index >= _layers.Items.Count) return;
            var row = (LayerRow)_layers.Items[index];
            bool on = _layers.GetItemChecked(index);
            var ids = _items.Where(i => i.Layer == row.Name).Select(i => i.Id).ToList();
            if (_multi)
            {
                foreach (ObjectId id in ids) { if (on) _sel.Add(id); else _sel.Remove(id); }
                if (on && !_canvas.Sees(ids)) _canvas.ZoomTo(ids);      // already in sight: the zoom stays
            }
            else
            {
                if (on && ids.Count == 1) { _sel.Clear(); _sel.Add(ids[0]); }
                if (on && !_canvas.Sees(ids)) _canvas.ZoomTo(ids);
            }
            SyncLayers();
            Changed();
        }

        private void SyncLayers()
        {
            _filling = true;
            for (int i = 0; i < _layers.Items.Count; i++)
            {
                var row = (LayerRow)_layers.Items[i];
                var ids = _items.Where(it => it.Layer == row.Name).ToList();
                _layers.SetItemChecked(i, _multi ? ids.All(it => _sel.Contains(it.Id)) && ids.Count > 0 : ids.Any(it => _sel.Contains(it.Id)));
            }
            _filling = false;
        }

        private void Toggle(Item it)
        {
            if (it == null) return;
            if (_multi) { if (!_sel.Remove(it.Id)) _sel.Add(it.Id); }
            else { _sel.Clear(); _sel.Add(it.Id); }
            SyncLayers();
            Changed();
        }

        private void Changed()
        {
            if (_sel.Count == 0) _count.Text = _multi ? "Nothing selected - click the objects in the plan" : "Click the object in the plan";
            else
            {
                var layers = _items.Where(i => _sel.Contains(i.Id)).Select(i => i.Layer).Distinct().ToList();
                _count.Text = $"{_sel.Count} selected  ·  layer: " + string.Join(", ", layers.Take(3)) + (layers.Count > 3 ? " …" : "");
            }
            _canvas.Invalidate();
        }

        // ---------------------------------------------------------------- plan
        private sealed class Canvas : Control
        {
            private readonly DwgPicker _f;
            private float _cx, _cy, _k = 1f;          // world centre, px per unit
            private Point _drag; private bool _panning;
            private Item _hot;

            public Canvas(DwgPicker f)
            {
                _f = f;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = Theme.PlanBg; Cursor = Cursors.Cross;
            }

            public (double x, double y, float k) GetView() => (_cx, _cy, _k);
            public void SetView(double x, double y, float k) { _cx = (float)x; _cy = (float)y; _k = k; Invalidate(); }
            // any of these objects in the plan as it is zoomed now
            public bool Sees(IEnumerable<ObjectId> ids)
            {
                var set = new HashSet<ObjectId>(ids);
                PointF a = World(new Point(0, Height)), b = World(new Point(Width, 0));
                return _f._items.Any(it => set.Contains(it.Id) && it.Loops.Any(l => l.Any(p => p.X >= a.X && p.X <= b.X && p.Y >= a.Y && p.Y <= b.Y)));
            }

            public void ZoomAll() => Fit(_f._items.Select(i => i.Box));
            public void ZoomTo(IEnumerable<ObjectId> ids) { var set = new HashSet<ObjectId>(ids); Fit(_f._items.Where(i => set.Contains(i.Id)).Select(i => i.Box)); }

            private void Fit(IEnumerable<RectangleF> boxes)
            {
                var b = boxes.ToList();
                if (b.Count == 0 || Width < 10 || Height < 10) return;
                float x0 = b.Min(r => r.Left), y0 = b.Min(r => r.Top), x1 = b.Max(r => r.Right), y1 = b.Max(r => r.Bottom);
                float w = Math.Max(1f, x1 - x0), h = Math.Max(1f, y1 - y0);
                _cx = (x0 + x1) / 2; _cy = (y0 + y1) / 2;
                _k = Math.Min((Width - 40) / w, (Height - 40) / h);
                Invalidate();
            }

            private PointF Px(PointF w) => new PointF(Width / 2f + (w.X - _cx) * _k, Height / 2f - (w.Y - _cy) * _k);
            private PointF World(Point p) => new PointF(_cx + (p.X - Width / 2f) / _k, _cy - (p.Y - Height / 2f) / _k);

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (BackColor != Theme.PlanBg) BackColor = Theme.PlanBg;
                g.Clear(Theme.PlanBg);
                var view = RectangleF.FromLTRB(World(new Point(0, Height)).X, World(new Point(0, Height)).Y, World(new Point(Width, 0)).X, World(new Point(Width, 0)).Y);
                using (var grey = new Pen(DarkMode.Dark ? Color.FromArgb(88, 100, 116) : Color.FromArgb(185, 190, 198), 1f))
                    foreach (Item it in _f._items)
                        if (it.Box.IntersectsWith(view) || it.Box.Width == 0 || it.Box.Height == 0)
                            if (!_f._sel.Contains(it.Id) && !_f._context.ContainsKey(it.Id)) Draw(g, grey, it);
                foreach (Item it in _f._items)
                    if (_f._context.TryGetValue(it.Id, out Color c) && !_f._sel.Contains(it.Id))
                        using (var p = new Pen(Color.FromArgb(150, c), 2f) { DashStyle = DashStyle.Dash }) Draw(g, p, it);
                foreach (Item it in _f._ctx)
                    if (_f._context.TryGetValue(it.Id, out Color cc))
                        using (var p = new Pen(Color.FromArgb(170, cc), 1.5f) { DashStyle = DashStyle.Dash }) Draw(g, p, it);
                if (_f._surf)
                    foreach (Item it in _f._items)
                        if (_f._sel.Contains(it.Id))
                            foreach (PointF[] loop in it.Loops)
                                using (var b = new SolidBrush(Color.FromArgb(40, _f._color)))
                                    try { g.FillPolygon(b, loop.Select(Px).ToArray()); } catch { }
                using (var sel = new Pen(_f._color, 3f))
                    foreach (Item it in _f._items) if (_f._sel.Contains(it.Id)) Draw(g, sel, it);
                if (_hot != null) using (var hp = new Pen(Theme.Accent, 3f)) Draw(g, hp, _hot);
                if (_hot != null) TextRenderer.DrawText(g, _hot.Layer, Theme.Body, new Point(10, Height - 24), Theme.Navy);
                TextRenderer.DrawText(g, "click = select  ·  wheel = zoom  ·  right drag = pan  ·  double click = zoom all", Theme.Body, new Point(10, 8), Theme.IdleText);
            }

            private void Draw(Graphics g, Pen pen, Item it)
            {
                foreach (PointF[] loop in it.Loops)
                {
                    var pts = loop.Select(Px).ToArray();
                    try { g.DrawLines(pen, pts); } catch { }
                }
            }

            private Item Hit(Point p)
            {
                Item best = null; double bd = 7;
                foreach (Item it in _f._items)
                {
                    foreach (PointF[] loop in it.Loops)
                        for (int i = 0; i + 1 < loop.Length; i++)
                        {
                            double d = SegDist(p, Px(loop[i]), Px(loop[i + 1]));
                            if (d < bd) { bd = d; best = it; }
                        }
                }
                if (best == null && _f._surf)
                {
                    // click inside a surface: the smallest one around the point
                    PointF w = World(p);
                    best = _f._items.Where(it => it.Box.Contains(w) && it.Loops.Any(l => Inside(l, w))).OrderBy(it => it.Area).FirstOrDefault();
                }
                return best;
            }

            private static double SegDist(Point p, PointF a, PointF b)
            {
                double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy;
                double t = l < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l));
                double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
                return Math.Sqrt(x * x + y * y);
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                PointF w = World(e.Location);
                float f = e.Delta > 0 ? 1.25f : 0.8f;
                _k *= f;
                _cx = w.X - (e.X - Width / 2f) / _k; _cy = w.Y + (e.Y - Height / 2f) / _k;
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                Focus();
                if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle) { _panning = true; _drag = e.Location; Cursor = Cursors.SizeAll; }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (_panning)
                {
                    _cx -= (e.X - _drag.X) / _k; _cy += (e.Y - _drag.Y) / _k; _drag = e.Location; Invalidate(); return;
                }
                Item h = Hit(e.Location);
                if (h != _hot) { _hot = h; Invalidate(); }
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (_panning) { _panning = false; Cursor = Cursors.Cross; return; }
                if (e.Button == MouseButtons.Left) _f.Toggle(Hit(e.Location));
            }

            protected override void OnMouseDoubleClick(MouseEventArgs e) { if (e.Button == MouseButtons.Left && Hit(e.Location) == null) ZoomAll(); }
        }
    }
}
