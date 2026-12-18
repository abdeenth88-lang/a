// AB Bridges for Revit - Create Sheets, pages "General Arrangement" and "Foundation Layout".
// General Arrangement (like the drawing "GENERAL LAYOUT PLAN & SECTION"):
//   Plan              : a real plan view of the bridge (view template assigned by the user)
//   Profile           : a drafting view unfolded on the chainage: the deck as a filled region (top = PGL, depth = the
//                       "Depth" parameter of the deck family), FGL (NGL), the roads below (FRL) with the minimum vertical
//                       clearance, axis bubbles, span lengths (centerline) and the total; under every axis the bearing,
//                       the pier and the pile cap - detail families chosen by the user, or drawn by the tool
//   Section at bearing / monolithic : real sections of the model at the axes chosen
//   Chainage table    : Location / Station / Easting / Northing / P.G.L / F.G.L of every axis
// Foundation Layout (like "FOUNDATION & PILE LAYOUT"): two real plan views (Foundation Layout, Piles Layout), each with
// its view template; spot coordinates (N / E) at the pile cap corners and at the pile centres, the pile cap dimensions.
// Nothing of the model is drawn: grids, piles and pile caps show from the model. Every scale is the user's.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Form = System.Windows.Forms.Form;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using TextBox = System.Windows.Forms.TextBox;
using Label = System.Windows.Forms.Label;
using ComboBox = System.Windows.Forms.ComboBox;
using CheckBox = System.Windows.Forms.CheckBox;
using Panel = System.Windows.Forms.Panel;
using Control = System.Windows.Forms.Control;
using RadioButton = System.Windows.Forms.RadioButton;
using Line = Autodesk.Revit.DB.Line;
using View = Autodesk.Revit.DB.View;

namespace ABBridgesRevit
{
    // one view of a page: on / off, its name, its view template and its scale
    internal sealed class ViewPick
    {
        public bool On = true; public string Name = ""; public string Template = SheetsForm.VtNone; public int Scale = 300;
    }

    // the families under one axis of the profile (a "Per axis" change)
    internal sealed class AxisFam
    {
        public string Axis; public bool Bearing = true; public string BearingSym = "", PierSym = "", CapSym = "";
    }

    internal sealed class GaSettings
    {
        public bool On = true; public string SheetName = "General Arrangement";
        public ViewPick Plan = new ViewPick { Name = "PLAN" };
        public ViewPick Profile = new ViewPick { Name = "SECTIONAL ELEVATION A" };
        public ViewPick SecBearing = new ViewPick { Name = "SECTION B", Scale = 100 };
        public ViewPick SecMono = new ViewPick { Name = "SECTION C", Scale = 100 };
        public ViewPick Table = new ViewPick { Name = "SETTING OUT DETAILS", Scale = 1 };
        public string AxisBearing = "", AxisMono = "";
        public bool UseFamilies = true;                       // false: the tool draws the bearing, pier and pile cap
        public string BearingSym = "", PierSym = "", CapSym = "", Fill = "";
        public List<AxisFam> PerAxis = new List<AxisFam>();   // changes for single axes (empty: the same for all)
        public double CapBelow = 0.5;                         // pile cap top below the FGL (m)
        public bool Ngl = true, Roads = true, Bubbles = true, Spans = true, Clearance = true;
    }

    internal sealed class FlSettings
    {
        public bool On = true; public string SheetName = "Foundation Layout";
        public ViewPick Found = new ViewPick { Name = "FOUNDATION LAYOUT" };
        public ViewPick Piles = new ViewPick { Name = "PILES LAYOUT" };
        public string SpotType = "", CapFamily = "", PileFamily = "";
        public bool CapCorners = true, CapDims = true, PileCentres = true;
    }

    // ================================================================ the two pages of the dialog
    internal sealed partial class SheetsForm
    {
        private CheckBox _gaOn, _flOn, _dsOn;
        private TextBox _gaSheet, _flSheet;
        private readonly Dictionary<string, (CheckBox on, TextBox name, ComboBox vt, ComboBox scale)> _vp = new Dictionary<string, (CheckBox, TextBox, ComboBox, ComboBox)>();
        private ComboBox _gaAxB, _gaAxM, _gaBear, _gaPier, _gaCap, _gaFill, _flSpot, _flCapFam, _flPileFam;
        private RadioButton _gaFam, _gaDraw;
        private NumericUpDown _gaCapBelow;
        private CheckBox _gaNgl, _gaRoads, _gaBub, _gaSpans, _gaClr, _flCorners, _flDims, _flCentres;
        private List<AxisFam> _perAxis = new List<AxisFam>();
        private List<string> _detailSyms = new List<string>();

        private static List<string> Templates(Document doc, params ViewType[] types) =>
            new[] { VtNone }.Concat(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .Where(v => v.IsTemplate && types.Contains(v.ViewType)).Select(v => v.Name).Distinct().OrderBy(n => n)).ToList();

        private static ComboBox Combo(int x, int y, int w, IEnumerable<string> items, string sel)
        {
            var cb = new ComboBox { Location = new Point(x, y), Size = new Size(w, 26), DropDownStyle = ComboBoxStyle.DropDownList, Font = LinkTheme.Body, DropDownWidth = Math.Max(w, 320) };
            foreach (string s in items) cb.Items.Add(s);
            if (sel != null && cb.Items.Contains(sel)) cb.SelectedItem = sel; else if (cb.Items.Count > 0) cb.SelectedIndex = 0;
            return cb;
        }

        // the scale is the user's: any number can be typed, a few are listed
        private static ComboBox ScaleBox(int x, int y, string v)
        {
            var cb = new ComboBox { Location = new Point(x, y), Size = new Size(90, 26), DropDownStyle = ComboBoxStyle.DropDown, Font = LinkTheme.Body };
            foreach (int sc in new[] { 20, 25, 50, 75, 100, 150, 200, 250, 300, 400, 500, 750, 1000 }) cb.Items.Add("1 : " + sc);
            cb.Text = "1 : " + v;
            return cb;
        }

        internal static int ScaleOf(ComboBox cb, int def)
        {
            string d = new string((cb.Text ?? "").Split(':').Last().Where(char.IsDigit).ToArray());
            return int.TryParse(d, out int n) && n > 0 ? n : def;
        }

        // one view row: [on] name   Assign view template [..]   Scale [..]
        private Panel ViewRow(string key, string title, Dictionary<string, string> map, ViewPick def, List<string> templates, int extraH = 0, bool scale = true)
        {
            var box = new Panel { Height = 70 + extraH, BackColor = Color.White, Margin = new Padding(0, 0, 0, 6) };
            box.Paint += (s, e) => { using (var p = new Pen(DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(217, 222, 229))) e.Graphics.DrawRectangle(p, 0, 0, box.Width - 1, box.Height - 1); };
            var on = new CheckBox { Checked = Get(map, key + "|ON", def.On ? "1" : "0") == "1", Location = new Point(10, 9), AutoSize = true };
            var tl = new Label { Text = title, Location = new Point(30, 9), AutoSize = true, Font = LinkTheme.Bold, ForeColor = Brand.Navy };
            var name = new TextBox { Text = Get(map, key + "|NAME", def.Name), Location = new Point(250, 5), Size = new Size(300, 26), Font = LinkTheme.Body };
            box.Controls.AddRange(new Control[] { on, tl, name });
            ComboBox vt = null, sc = null;
            if (templates != null)
            {
                box.Controls.Add(new Label { Text = "Assign view template", Location = new Point(30, 42), AutoSize = true, ForeColor = Color.DimGray });
                vt = Combo(170, 38, 300, templates, Get(map, key + "|VT", def.Template));
                box.Controls.Add(vt);
            }
            if (scale)
            {
                box.Controls.Add(new Label { Text = "Scale", Location = new Point(490, 42), AutoSize = true, ForeColor = Color.DimGray });
                sc = ScaleBox(530, 38, Get(map, key + "|SCALE", def.Scale.ToString(CultureInfo.InvariantCulture)));
                box.Controls.Add(sc);
            }
            _vp[key] = (on, name, vt, sc);
            return box;
        }

        private ViewPick Pick(string key, ViewPick def)
        {
            var c = _vp[key];
            return new ViewPick
            {
                On = c.on.Checked, Name = c.name.Text.Trim() == "" ? def.Name : c.name.Text.Trim(),
                Template = c.vt?.SelectedItem as string ?? VtNone, Scale = c.scale == null ? def.Scale : ScaleOf(c.scale, def.Scale)
            };
        }

        private static FlowLayoutPanel Flow()
        {
            var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = LinkTheme.Page, Padding = new Padding(0, 4, 0, 4) };
            f.Resize += (s, e) => { foreach (Control c in f.Controls) c.Width = Math.Max(640, f.ClientSize.Width - 8); };
            return f;
        }

        private Panel SheetBar(out CheckBox on, out TextBox name, string key, string def, Dictionary<string, string> map, string what)
        {
            var top = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = LinkTheme.Page };
            on = new CheckBox { Text = "Make this sheet", Checked = Get(map, key + "|SHEET", "1") == "1", Location = new Point(0, 9), AutoSize = true, Font = LinkTheme.Bold, ForeColor = Brand.Navy };
            top.Controls.Add(on);
            top.Controls.Add(LinkTheme.Lbl("Sheet", 160, 5, 50));
            name = new TextBox { Text = Get(map, key + "|NAME", def), Location = new Point(214, 5), Size = new Size(320, 26), Font = LinkTheme.Body };
            top.Controls.Add(name);
            top.Controls.Add(new Label { Text = what, Location = new Point(546, 10), AutoSize = true, ForeColor = Color.DimGray });
            return top;
        }

        // ---------------------------------------------------------------- page: General Arrangement
        private Panel BuildGaPage(Document doc, Dictionary<string, string> map)
        {
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 6), BackColor = LinkTheme.Page };
            var flow = Flow();
            List<string> plans = Templates(doc, ViewType.FloorPlan, ViewType.EngineeringPlan, ViewType.CeilingPlan, ViewType.AreaPlan);
            List<string> secs = Templates(doc, ViewType.Section, ViewType.Elevation, ViewType.Detail);
            List<string> drafts = Templates(doc, ViewType.DraftingView);
            _detailSyms = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DetailComponents).OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>().Select(s => s.FamilyName + " : " + s.Name).Distinct().OrderBy(n => n).ToList();
            var g = new GaSettings();

            flow.Controls.Add(ViewRow("GA|PLAN", "1  Plan", map, g.Plan, plans));

            // the profile and its substructure
            var prof = ViewRow("GA|PROF", "2  Profile", map, g.Profile, drafts, 176);
            int y = 76;
            _gaFam = new RadioButton { Text = "Detail families", Location = new Point(30, y), AutoSize = true, Checked = Get(map, "GA|FAM", "1") == "1" };
            _gaDraw = new RadioButton { Text = "Draw the geometry", Location = new Point(160, y), AutoSize = true, Checked = Get(map, "GA|FAM", "1") != "1" };
            var per = new LinkButton("Per axis…", 330, y - 4, 100);
            per.Click += (s, e) => EditPerAxis();
            prof.Controls.AddRange(new Control[] { _gaFam, _gaDraw, per });
            y += 30;
            string[] none = { "<None>" };
            prof.Controls.Add(new Label { Text = "Bearing", Location = new Point(30, y + 4), AutoSize = true, ForeColor = Color.DimGray });
            _gaBear = Combo(100, y, 260, none.Concat(_detailSyms), Get(map, "GA|BEAR", ""));
            prof.Controls.Add(new Label { Text = "Pier", Location = new Point(380, y + 4), AutoSize = true, ForeColor = Color.DimGray });
            _gaPier = Combo(430, y, 260, none.Concat(_detailSyms), Get(map, "GA|PIER", ""));
            y += 32;
            prof.Controls.Add(new Label { Text = "Pile cap", Location = new Point(30, y + 4), AutoSize = true, ForeColor = Color.DimGray });
            _gaCap = Combo(100, y, 260, none.Concat(_detailSyms), Get(map, "GA|CAP", ""));
            prof.Controls.Add(new Label { Text = "Fill", Location = new Point(380, y + 4), AutoSize = true, ForeColor = Color.DimGray });
            List<string> fills = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().Select(f => f.Name).OrderBy(n => n).ToList();
            _gaFill = Combo(430, y, 260, fills, Get(map, "GA|FILL", fills.FirstOrDefault(n => n.IndexOf("Solid", StringComparison.OrdinalIgnoreCase) >= 0) ?? ""));
            y += 32;
            prof.Controls.Add(new Label { Text = "Pile cap top below FGL", Location = new Point(30, y + 4), AutoSize = true, ForeColor = Color.DimGray });
            _gaCapBelow = Num(190, y, Get(map, "GA|CAPBELOW", "0.5"));
            prof.Controls.Add(_gaCapBelow);
            prof.Controls.Add(new Label { Text = "m   ·   deck depth: the \"Depth\" of the deck family (Parameters sheet)", Location = new Point(276, y + 4), AutoSize = true, ForeColor = Color.DimGray });
            y += 32;
            _gaNgl = new CheckBox { Text = "NGL (FGL)", Location = new Point(30, y), AutoSize = true, Checked = Get(map, "GA|NGL", "1") == "1" };
            _gaRoads = new CheckBox { Text = "Roads below (FRL)", Location = new Point(130, y), AutoSize = true, Checked = Get(map, "GA|ROADS", "1") == "1" };
            _gaBub = new CheckBox { Text = "Bubbles", Location = new Point(270, y), AutoSize = true, Checked = Get(map, "GA|BUB", "1") == "1" };
            _gaSpans = new CheckBox { Text = "Spans", Location = new Point(360, y), AutoSize = true, Checked = Get(map, "GA|SPANS", "1") == "1" };
            _gaClr = new CheckBox { Text = "Min vertical clearance", Location = new Point(440, y), AutoSize = true, Checked = Get(map, "GA|CLR", "1") == "1" };
            prof.Controls.AddRange(new Control[] { _gaNgl, _gaRoads, _gaBub, _gaSpans, _gaClr });
            flow.Controls.Add(prof);

            // the two sections: an axis each
            var sb = ViewRow("GA|SECB", "3  Section at bearing", map, g.SecBearing, secs, 34);
            sb.Controls.Add(new Label { Text = "Axis", Location = new Point(30, 76), AutoSize = true, ForeColor = Color.DimGray });
            _gaAxB = Combo(100, 72, 160, new string[0], null);
            sb.Controls.Add(_gaAxB);
            flow.Controls.Add(sb);
            var sm = ViewRow("GA|SECM", "4  Section monolithic", map, g.SecMono, secs, 34);
            sm.Controls.Add(new Label { Text = "Axis", Location = new Point(30, 76), AutoSize = true, ForeColor = Color.DimGray });
            _gaAxM = Combo(100, 72, 160, new string[0], null);
            sm.Controls.Add(_gaAxM);
            flow.Controls.Add(sm);

            var tb = ViewRow("GA|TABLE", "5  Chainage table", map, g.Table, null, -30, false);
            tb.Controls.Add(new Label { Text = "Location · Station · Easting · Northing · P.G.L · F.G.L  of every axis", Location = new Point(560, 9), AutoSize = true, ForeColor = Color.DimGray });
            flow.Controls.Add(tb);

            page.Controls.Add(flow);
            page.Controls.Add(SheetBar(out _gaOn, out _gaSheet, "GA", g.SheetName, map, "plan, profile, two sections and the chainage table"));
            _perAxis = AxisFamsFrom(Get(map, "GA|PERAXIS", ""));
            return page;
        }

        // the axes of the loaded bridge: the two section axes (remembered by name)
        private void FillGaAxes(Dictionary<string, string> map)
        {
            if (_gaAxB == null || _bx == null) return;
            List<string> ax = _bx.Stations.Values.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase) && r.HasPoints).OrderBy(r => r.No).Select(r => r.Remark.Trim()).ToList();
            foreach (var (cb, key, def) in new[] { (_gaAxB, "GA|AXB", ax.Count > 1 ? ax[1] : ax.FirstOrDefault()), (_gaAxM, "GA|AXM", ax.Count > 2 ? ax[2] : ax.LastOrDefault()) })
            {
                cb.Items.Clear();
                foreach (string a in ax) cb.Items.Add(a);
                string want = Get(map, key, def ?? "");
                if (cb.Items.Contains(want)) cb.SelectedItem = want; else if (cb.Items.Count > 0) cb.SelectedIndex = 0;
            }
        }

        private static List<AxisFam> AxisFamsFrom(string s)
        {
            var r = new List<AxisFam>();
            foreach (string line in (s ?? "").Split('\n'))
            {
                string[] p = line.Split('|');
                if (p.Length >= 5) r.Add(new AxisFam { Axis = p[0], Bearing = p[1] == "1", BearingSym = p[2], PierSym = p[3], CapSym = p[4] });
            }
            return r;
        }

        private static string AxisFamsText(List<AxisFam> l) =>
            string.Join("\n", l.Select(a => string.Join("|", a.Axis, a.Bearing ? "1" : "0", a.BearingSym, a.PierSym, a.CapSym)));

        // Per axis: a table of the axes - Bearing (or monolithic) and the three families; "(same)" = the one above
        private void EditPerAxis()
        {
            if (_bx == null) { _msg.Text = "Choose a bridge first."; return; }
            List<string> ax = _bx.Stations.Values.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase) && r.HasPoints).OrderBy(r => r.No).Select(r => r.Remark.Trim()).ToList();
            const string Same = "(same)";
            using (var f = new Form { Text = "AB Bridges - families per axis", StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(900, 120 + ax.Count * 32), Font = LinkTheme.Body, BackColor = LinkTheme.Page, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false })
            {
                Brand.SetIcon(f);
                f.Controls.Add(new Label { Text = "Axis        Bearing        Bearing family                           Pier family                                    Pile cap family", Location = new Point(12, 12), AutoSize = true, Font = LinkTheme.Bold, ForeColor = Brand.Navy });
                var rows = new List<(string a, CheckBox b, ComboBox bs, ComboBox ps, ComboBox cs)>();
                string[] items = new[] { Same, "<None>" }.Concat(_detailSyms).ToArray();
                for (int i = 0; i < ax.Count; i++)
                {
                    AxisFam old = _perAxis.FirstOrDefault(x => x.Axis == ax[i]);
                    int y = 40 + i * 32;
                    f.Controls.Add(new Label { Text = ax[i], Location = new Point(12, y + 4), AutoSize = true, Font = LinkTheme.Bold });
                    var b = new CheckBox { Checked = old?.Bearing ?? true, Location = new Point(96, y + 4), AutoSize = true, Text = "" };
                    var bs = Combo(150, y, 230, items, string.IsNullOrEmpty(old?.BearingSym) ? Same : old.BearingSym);
                    var ps = Combo(390, y, 240, items, string.IsNullOrEmpty(old?.PierSym) ? Same : old.PierSym);
                    var cs = Combo(640, y, 240, items, string.IsNullOrEmpty(old?.CapSym) ? Same : old.CapSym);
                    f.Controls.AddRange(new Control[] { b, bs, ps, cs });
                    rows.Add((ax[i], b, bs, ps, cs));
                }
                var ok = new LinkButton("OK", f.ClientSize.Width - 200, f.ClientSize.Height - 44, 90, LinkLook.Primary);
                var cancel = new LinkButton("Cancel", f.ClientSize.Width - 104, f.ClientSize.Height - 44, 90);
                ok.Click += (s, e) => { f.DialogResult = DialogResult.OK; f.Close(); };
                cancel.Click += (s, e) => { f.DialogResult = DialogResult.Cancel; f.Close(); };
                f.Controls.Add(new Label { Text = "Unticked Bearing = monolithic (no bearing).  (same) = the family chosen on the page.", Location = new Point(12, f.ClientSize.Height - 36), AutoSize = true, ForeColor = Color.DimGray });
                f.Controls.Add(ok); f.Controls.Add(cancel);
                DarkMode.Apply(f);
                if (f.ShowDialog(this) != DialogResult.OK) return;
                string V(ComboBox c) => c.SelectedItem as string == Same ? "" : c.SelectedItem as string ?? "";
                _perAxis = rows.Select(r => new AxisFam { Axis = r.a, Bearing = r.b.Checked, BearingSym = V(r.bs), PierSym = V(r.ps), CapSym = V(r.cs) })
                               .Where(a => !a.Bearing || a.BearingSym != "" || a.PierSym != "" || a.CapSym != "").ToList();
                _msg.Text = _perAxis.Count == 0 ? "Per axis: the same families for every axis." : $"Per axis: {_perAxis.Count} axis(es) changed.";
            }
        }

        private GaSettings CollectGa()
        {
            var g = new GaSettings();
            g.On = _gaOn.Checked;
            g.SheetName = _gaSheet.Text.Trim() == "" ? g.SheetName : _gaSheet.Text.Trim();
            g.Plan = Pick("GA|PLAN", g.Plan); g.Profile = Pick("GA|PROF", g.Profile);
            g.SecBearing = Pick("GA|SECB", g.SecBearing); g.SecMono = Pick("GA|SECM", g.SecMono); g.Table = Pick("GA|TABLE", g.Table);
            g.AxisBearing = _gaAxB.SelectedItem as string ?? ""; g.AxisMono = _gaAxM.SelectedItem as string ?? "";
            g.UseFamilies = _gaFam.Checked;
            string S(ComboBox c) => c.SelectedItem as string == "<None>" ? "" : c.SelectedItem as string ?? "";
            g.BearingSym = S(_gaBear); g.PierSym = S(_gaPier); g.CapSym = S(_gaCap); g.Fill = _gaFill.SelectedItem as string ?? "";
            g.PerAxis = _perAxis; g.CapBelow = (double)_gaCapBelow.Value;
            g.Ngl = _gaNgl.Checked; g.Roads = _gaRoads.Checked; g.Bubbles = _gaBub.Checked; g.Spans = _gaSpans.Checked; g.Clearance = _gaClr.Checked;
            return g;
        }

        // ---------------------------------------------------------------- page: Foundation Layout
        private Panel BuildFlPage(Document doc, Dictionary<string, string> map)
        {
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 6), BackColor = LinkTheme.Page };
            var flow = Flow();
            List<string> plans = Templates(doc, ViewType.FloorPlan, ViewType.EngineeringPlan, ViewType.CeilingPlan, ViewType.AreaPlan);
            var fl = new FlSettings();

            var opt = new Panel { Height = 76, BackColor = Color.White, Margin = new Padding(0, 0, 0, 6) };
            opt.Paint += (s, e) => { using (var p = new Pen(DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(217, 222, 229))) e.Graphics.DrawRectangle(p, 0, 0, opt.Width - 1, opt.Height - 1); };
            List<string> spots = new FilteredElementCollector(doc).OfClass(typeof(SpotDimensionType)).Cast<SpotDimensionType>()
                .Where(t => { try { return t.StyleType == DimensionStyleType.SpotCoordinate; } catch { return false; } }).Select(t => t.Name).OrderBy(n => n).ToList();
            BuiltInCategory[] cats = { BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Columns };
            List<string> fams = cats.SelectMany(c => new FilteredElementCollector(doc).OfCategory(c).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                .Select(fi => fi.Symbol?.FamilyName).Where(n => !string.IsNullOrEmpty(n) && !n.StartsWith("AB ", StringComparison.Ordinal)).Distinct().OrderBy(n => n).ToList();
            opt.Controls.Add(new Label { Text = "Spot coordinate", Location = new Point(10, 12), AutoSize = true, ForeColor = Color.DimGray });
            _flSpot = Combo(120, 8, 250, spots, Get(map, "FL|SPOT", ""));
            opt.Controls.Add(_flSpot);
            opt.Controls.Add(new Label { Text = "Pile cap family", Location = new Point(10, 44), AutoSize = true, ForeColor = Color.DimGray });
            _flCapFam = Combo(120, 40, 250, fams, Get(map, "FL|CAPFAM", fams.FirstOrDefault(n => n.IndexOf("cap", StringComparison.OrdinalIgnoreCase) >= 0) ?? ""));
            opt.Controls.Add(_flCapFam);
            opt.Controls.Add(new Label { Text = "Pile family", Location = new Point(390, 44), AutoSize = true, ForeColor = Color.DimGray });
            _flPileFam = Combo(470, 40, 250, fams, Get(map, "FL|PILEFAM", fams.FirstOrDefault(n => n.IndexOf("pile", StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("cap", StringComparison.OrdinalIgnoreCase) < 0) ?? ""));
            opt.Controls.Add(_flPileFam);
            flow.Controls.Add(opt);

            var f1 = ViewRow("FL|FOUND", "1  Foundation Layout", map, fl.Found, plans, 30);
            _flCorners = new CheckBox { Text = "N / E at the pile cap corners", Location = new Point(30, 76), AutoSize = true, Checked = Get(map, "FL|CORNERS", "1") == "1" };
            _flDims = new CheckBox { Text = "Pile cap dimensions", Location = new Point(260, 76), AutoSize = true, Checked = Get(map, "FL|DIMS", "1") == "1" };
            f1.Controls.AddRange(new Control[] { _flCorners, _flDims });
            flow.Controls.Add(f1);
            var f2 = ViewRow("FL|PILES", "2  Piles Layout", map, fl.Piles, plans, 30);
            _flCentres = new CheckBox { Text = "N / E at the pile centres", Location = new Point(30, 76), AutoSize = true, Checked = Get(map, "FL|CENTRES", "1") == "1" };
            f2.Controls.Add(_flCentres);
            flow.Controls.Add(f2);
            flow.Controls.Add(new Label { Text = "The grids, piles and pile caps show from the model: the view templates decide what shows.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(4, 4, 0, 0) });

            page.Controls.Add(flow);
            page.Controls.Add(SheetBar(out _flOn, out _flSheet, "FL", fl.SheetName, map, "foundation layout and piles layout"));
            return page;
        }

        private FlSettings CollectFl()
        {
            var f = new FlSettings();
            f.On = _flOn.Checked;
            f.SheetName = _flSheet.Text.Trim() == "" ? f.SheetName : _flSheet.Text.Trim();
            f.Found = Pick("FL|FOUND", f.Found); f.Piles = Pick("FL|PILES", f.Piles);
            f.SpotType = _flSpot.SelectedItem as string ?? ""; f.CapFamily = _flCapFam.SelectedItem as string ?? ""; f.PileFamily = _flPileFam.SelectedItem as string ?? "";
            f.CapCorners = _flCorners.Checked; f.CapDims = _flDims.Checked; f.PileCentres = _flCentres.Checked;
            return f;
        }

        // everything of the two pages is kept for the next time
        internal static void SaveGaFl(Dictionary<string, string> map, GaSettings g, FlSettings f)
        {
            var CI = CultureInfo.InvariantCulture;
            void V(string k, ViewPick p) { map[k + "|ON"] = p.On ? "1" : "0"; map[k + "|NAME"] = p.Name; map[k + "|VT"] = p.Template; map[k + "|SCALE"] = p.Scale.ToString(CI); }
            if (g != null)
            {
                map["GA|SHEET"] = g.On ? "1" : "0"; map["GA|NAME"] = g.SheetName;
                V("GA|PLAN", g.Plan); V("GA|PROF", g.Profile); V("GA|SECB", g.SecBearing); V("GA|SECM", g.SecMono); V("GA|TABLE", g.Table);
                map["GA|AXB"] = g.AxisBearing; map["GA|AXM"] = g.AxisMono; map["GA|FAM"] = g.UseFamilies ? "1" : "0";
                map["GA|BEAR"] = g.BearingSym; map["GA|PIER"] = g.PierSym; map["GA|CAP"] = g.CapSym; map["GA|FILL"] = g.Fill;
                map["GA|PERAXIS"] = AxisFamsText(g.PerAxis); map["GA|CAPBELOW"] = g.CapBelow.ToString(CI);
                map["GA|NGL"] = g.Ngl ? "1" : "0"; map["GA|ROADS"] = g.Roads ? "1" : "0"; map["GA|BUB"] = g.Bubbles ? "1" : "0"; map["GA|SPANS"] = g.Spans ? "1" : "0"; map["GA|CLR"] = g.Clearance ? "1" : "0";
            }
            if (f != null)
            {
                map["FL|SHEET"] = f.On ? "1" : "0"; map["FL|NAME"] = f.SheetName;
                V("FL|FOUND", f.Found); V("FL|PILES", f.Piles);
                map["FL|SPOT"] = f.SpotType; map["FL|CAPFAM"] = f.CapFamily; map["FL|PILEFAM"] = f.PileFamily;
                map["FL|CORNERS"] = f.CapCorners ? "1" : "0"; map["FL|DIMS"] = f.CapDims ? "1" : "0"; map["FL|CENTRES"] = f.PileCentres ? "1" : "0";
            }
        }
    }

    // ================================================================ making the views and the sheets
    internal static class GaRun
    {
        private static double Ft(double m) => UnitUtils.ConvertToInternalUnits(m, UnitTypeId.Meters);
        private static double M(double ft) => UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Meters);
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        // ---------------------------------------------------------------- General Arrangement
        public static string RunGa(Document doc, BridgeExcel bx, string bridge, FamilySymbol tb, GaSettings g, Dictionary<string, string> map)
        {
            var log = new StringBuilder();
            Func<double, double, double, XYZ> P = SheetsRun.Mapper(doc, bx, log, out ElementId deckId);
            List<StationRow> rows = bx.Stations.Values.Where(r => r.HasPoints).OrderBy(r => r.No).ToList();
            List<StationRow> axes = rows.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase)).ToList();
            if (rows.Count < 2) return "General Arrangement: the Excel has no stations.";
            var views = new List<View>();
            View plan = null, prof = null, secB = null, secM = null, table = null;

            using (var t = new Transaction(doc, "AB Bridges - General Arrangement"))
            {
                t.Start();
                string sk = "SHEETS|GA|" + bridge;
                if (map.TryGetValue(sk, out string old)) foreach (ElementId id in AbStore.Ids(old)) { try { doc.Delete(id); } catch { } }

                if (g.Plan.On) try { plan = MakePlan(doc, rows, P, g.Plan, log); } catch (Exception ex) { log.AppendLine(g.Plan.Name + ": " + ex.Message); }
                if (g.Profile.On) try { prof = MakeProfile(doc, bx, g, log); } catch (Exception ex) { log.AppendLine(g.Profile.Name + ": " + ex.Message); }
                if (g.SecBearing.On) try { secB = MakeAxisSection(doc, bx, rows, P, g.AxisBearing, g.SecBearing, log); } catch (Exception ex) { log.AppendLine(g.SecBearing.Name + ": " + ex.Message); }
                if (g.SecMono.On) try { secM = MakeAxisSection(doc, bx, rows, P, g.AxisMono, g.SecMono, log); } catch (Exception ex) { log.AppendLine(g.SecMono.Name + ": " + ex.Message); }
                if (g.Table.On) try { table = MakeTable(doc, bx, g.Table, log); } catch (Exception ex) { log.AppendLine(g.Table.Name + ": " + ex.Message); }

                var rowsOnSheet = new List<List<View>>();
                if (plan != null) rowsOnSheet.Add(new List<View> { plan });
                if (prof != null) rowsOnSheet.Add(new List<View> { prof });
                var last = new[] { secB, secM, table }.Where(v => v != null).ToList();
                if (last.Count > 0) rowsOnSheet.Add(last);
                doc.Regenerate();
                List<ViewSheet> sheets = PlaceRows(doc, tb, g.SheetName, "AB-GA", bridge, rowsOnSheet, log);
                map[sk] = AbStore.Ids(sheets.Select(s => s.Id));
                AbStore.Save(doc, map);
                t.Commit();
                log.Insert(0, $"General Arrangement: {rowsOnSheet.Sum(r => r.Count)} view(s) on {sheets.Count} sheet(s).\n");
            }
            return log.ToString();
        }

        // a view of the same name and kind is made again
        private static void DropOld<T>(Document doc, string name) where T : View
        {
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(T)).Cast<View>().Where(x => !x.IsTemplate && x.Name == name).ToList())
                try { doc.Delete(v.Id); } catch { }
        }

        private static void Template(Document doc, View v, string name, StringBuilder log)
        {
            if (string.IsNullOrEmpty(name) || name == SheetsForm.VtNone) return;
            View tmpl = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => x.IsTemplate && x.Name == name);
            if (tmpl == null) { log.AppendLine(v.Name + ": view template not found: " + name); return; }
            try { v.ViewTemplateId = tmpl.Id; } catch (Exception ex) { log.AppendLine(v.Name + ": template not applied (" + ex.Message + ")"); }
        }

        // the scale the user typed, also when the template holds one: the template's scale is let go of
        private static void KeepScale(Document doc, View v, int scale, StringBuilder log)
        {
            try { v.Scale = scale; return; } catch { }
            try
            {
                if (v.ViewTemplateId != ElementId.InvalidElementId && doc.GetElement(v.ViewTemplateId) is View tmpl)
                {
                    var keep = tmpl.GetNonControlledTemplateParameterIds().ToList();
                    var p = new ElementId(BuiltInParameter.VIEW_SCALE_PULLDOWN_METRIC);
                    if (!keep.Contains(p)) { keep.Add(p); tmpl.SetNonControlledTemplateParameterIds(keep); }
                    v.Scale = scale;
                }
            }
            catch (Exception ex) { log.AppendLine(v.Name + ": scale 1:" + scale + " not set (" + ex.Message + ")"); }
        }

        // ---- the plan: a plan view over the bridge (the level just below the deck)
        private static Level LevelFor(Document doc, double z)
        {
            List<Level> lv = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
            return lv.LastOrDefault(l => l.Elevation <= z) ?? lv.FirstOrDefault();
        }

        private static ViewFamilyType Vft(Document doc, params ViewFamily[] fams)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
            foreach (ViewFamily f in fams) { var t = all.FirstOrDefault(x => x.ViewFamily == f); if (t != null) return t; }
            return null;
        }

        private static ViewPlan NewPlan(Document doc, string name, int scale, string template, XYZ min, XYZ max, double zLow, double zHigh, StringBuilder log)
        {
            ViewFamilyType vt = Vft(doc, ViewFamily.FloorPlan, ViewFamily.StructuralPlan) ?? throw new InvalidOperationException("there is no plan view type in the project");
            Level lev = LevelFor(doc, zLow) ?? throw new InvalidOperationException("there is no level in the project");
            DropOld<ViewPlan>(doc, name);
            ViewPlan v = ViewPlan.Create(doc, vt.Id, lev.Id);
            try { v.Name = name; } catch { }
            try { v.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(name.ToUpperInvariant()); } catch { }
            // the view range takes the whole bridge (from above the deck down to below the piles)
            try
            {
                PlanViewRange vr = v.GetViewRange();
                double top = zHigh - lev.Elevation + Ft(10), bottom = zLow - lev.Elevation - Ft(40);
                vr.SetLevelId(PlanViewPlane.TopClipPlane, lev.Id); vr.SetOffset(PlanViewPlane.TopClipPlane, top);
                vr.SetLevelId(PlanViewPlane.CutPlane, lev.Id); vr.SetOffset(PlanViewPlane.CutPlane, top);
                vr.SetLevelId(PlanViewPlane.BottomClipPlane, lev.Id); vr.SetOffset(PlanViewPlane.BottomClipPlane, bottom);
                vr.SetLevelId(PlanViewPlane.ViewDepthPlane, lev.Id); vr.SetOffset(PlanViewPlane.ViewDepthPlane, bottom);
                v.SetViewRange(vr);
            }
            catch (Exception ex) { log.AppendLine(name + ": view range not set (" + ex.Message + ")"); }
            try
            {
                v.CropBoxActive = true; v.CropBoxVisible = false;
                BoundingBoxXYZ cb = v.CropBox;
                cb.Min = new XYZ(min.X, min.Y, cb.Min.Z); cb.Max = new XYZ(max.X, max.Y, cb.Max.Z);
                v.CropBox = cb;
            }
            catch (Exception ex) { log.AppendLine(name + ": crop not set (" + ex.Message + ")"); }
            Template(doc, v, template, log);
            KeepScale(doc, v, scale, log);
            return v;
        }

        private static View MakePlan(Document doc, List<StationRow> rows, Func<double, double, double, XYZ> P, ViewPick vp, StringBuilder log)
        {
            var pts = rows.SelectMany(r => new[] { P(r.LX, r.LY, r.LZ), P(r.RX, r.RY, r.RZ) }).ToList();
            double m = Ft(10);
            var min = new XYZ(pts.Min(p => p.X) - m, pts.Min(p => p.Y) - m, 0);
            var max = new XYZ(pts.Max(p => p.X) + m, pts.Max(p => p.Y) + m, 0);
            return NewPlan(doc, vp.Name, vp.Scale, vp.Template, min, max, pts.Min(p => p.Z) - Ft(15), pts.Max(p => p.Z), log);
        }

        // ---- a real section of the model on the line of an axis (deck, bearing, pier, pile cap)
        private static View MakeAxisSection(Document doc, BridgeExcel bx, List<StationRow> rows, Func<double, double, double, XYZ> P, string axis, ViewPick vp, StringBuilder log)
        {
            StationRow ax = rows.FirstOrDefault(r => r.Remark.Trim().Equals(axis, StringComparison.OrdinalIgnoreCase));
            if (ax == null) { log.AppendLine(vp.Name + ": axis " + axis + " is not in the Excel."); return null; }
            ViewFamilyType vt = Vft(doc, ViewFamily.Section) ?? throw new InvalidOperationException("there is no section view type in the project");
            XYZ L = P(ax.LX, ax.LY, ax.LZ), R = P(ax.RX, ax.RY, ax.RZ), C = (L + R) / 2;
            int i = rows.IndexOf(ax);
            StationRow a0 = rows[Math.Max(0, i - 1)], a1 = rows[Math.Min(rows.Count - 1, i + 1)];
            XYZ c0 = (P(a0.LX, a0.LY, a0.LZ) + P(a0.RX, a0.RY, a0.RZ)) / 2, c1 = (P(a1.LX, a1.LY, a1.LZ) + P(a1.RX, a1.RY, a1.RZ)) / 2;
            XYZ look = new XYZ(c1.X - c0.X, c1.Y - c0.Y, 0).Normalize();
            XYZ across = new XYZ(R.X - L.X, R.Y - L.Y, 0).Normalize();
            XYZ n = XYZ.BasisZ.CrossProduct(across).Normalize();
            if (n.DotProduct(look) < 0) n = -n;
            // down to the ground and below: the NGL at the axis (Profile sheet) - 8 m
            ProfileRow pr = bx.Profile.FirstOrDefault(p => p.Remark.Equals(axis, StringComparison.OrdinalIgnoreCase));
            double fglFt = pr != null && !double.IsNaN(pr.Fgl) ? P(ax.LX, ax.LY, pr.Fgl).Z : C.Z - Ft(15);
            double below = C.Z - fglFt + Ft(8), above = Ft(2.0);
            double half = L.DistanceTo(R) / 2 + Ft(3.5);
            var tr = Transform.Identity;
            tr.Origin = C; tr.BasisY = XYZ.BasisZ; tr.BasisZ = -n; tr.BasisX = tr.BasisY.CrossProduct(tr.BasisZ);
            var box = new BoundingBoxXYZ { Transform = tr, Min = new XYZ(-half, -below, -Ft(0.01)), Max = new XYZ(half, above, 0) };
            DropOld<ViewSection>(doc, vp.Name);
            ViewSection v = ViewSection.CreateSection(doc, vt.Id, box);
            try { v.Name = vp.Name; } catch { }
            try { v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR)?.Set(Ft(0.01)); } catch { }
            try { v.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(vp.Name.ToUpperInvariant()); } catch { }
            try { v.DetailLevel = ViewDetailLevel.Fine; } catch { }
            try { v.CropBoxActive = true; v.CropBoxVisible = false; } catch { }
            Template(doc, v, vp.Template, log);
            KeepScale(doc, v, vp.Scale, log);
            return v;
        }

        // ---- the profile: a drafting view, x = chainage (from the first station), y = level
        private static View MakeProfile(Document doc, BridgeExcel bx, GaSettings g, StringBuilder log)
        {
            List<ProfileRow> pr = bx.Profile.Where(p => !double.IsNaN(p.Sta)).OrderBy(p => p.Sta).ToList();
            if (pr.Count < 2) { log.AppendLine(g.Profile.Name + ": the Excel has no Profile sheet (make the Excel again with Civil 3D Setup)."); return null; }
            ViewFamilyType vt = Vft(doc, ViewFamily.Drafting) ?? throw new InvalidOperationException("there is no drafting view type in the project");
            DropOld<ViewDrafting>(doc, g.Profile.Name);
            ViewDrafting v = ViewDrafting.Create(doc, vt.Id);
            try { v.Name = g.Profile.Name; } catch { }
            Template(doc, v, g.Profile.Template, log);
            KeepScale(doc, v, g.Profile.Scale, log);
            int sc = Math.Max(1, v.Scale);
            double paper(double mm) => Ft(mm / 1000.0 * sc);           // a size on the paper (mm) in the view

            double sta0 = pr[0].Sta;
            double zRef = Math.Floor(pr.Where(p => !double.IsNaN(p.Fgl)).Select(p => p.Fgl).DefaultIfEmpty(pr.Min(p => p.Pgl)).Min()) - 10;
            XYZ Q(double sta, double z) => new XYZ(Ft(sta - sta0), Ft(z - zRef), 0);

            // the deck depth at every station: the "Depth" of the deck family; missing -> the nearest known, else 2.0 m
            var depth = new Dictionary<int, double>();
            double lastD = double.NaN; int missing = 0;
            foreach (ProfileRow p in pr) { double d = bx.DepthAt(p.No); if (double.IsNaN(d)) missing++; else lastD = d; depth[p.No] = d; }
            double first = pr.Select(p => depth[p.No]).Where(d => !double.IsNaN(d)).DefaultIfEmpty(double.NaN).First();
            if (double.IsNaN(first)) { first = 2.0; log.AppendLine(g.Profile.Name + ": no \"Depth\" in the Parameters sheet - a deck depth of 2.000 m is drawn."); }
            double run = first;
            foreach (ProfileRow p in pr) { if (double.IsNaN(depth[p.No])) depth[p.No] = run; else run = depth[p.No]; }
            if (missing > 0 && !double.IsNaN(lastD)) log.AppendLine($"{g.Profile.Name}: {missing} station(s) without a Depth - the nearest one used.");
            double Soffit(ProfileRow p) => p.Pgl - depth[p.No];
            double SoffitAt(double sta)
            {
                for (int i = 0; i + 1 < pr.Count; i++)
                    if (sta >= pr[i].Sta && sta <= pr[i + 1].Sta)
                    {
                        double k = (sta - pr[i].Sta) / Math.Max(1e-9, pr[i + 1].Sta - pr[i].Sta);
                        return Soffit(pr[i]) + (Soffit(pr[i + 1]) - Soffit(pr[i])) * k;
                    }
                return double.NaN;
            }

            TextNoteType tt = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)) as TextNoteType
                              ?? new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().FirstOrDefault();
            FilledRegionType fill = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().FirstOrDefault(x => x.Name == g.Fill)
                                    ?? new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().FirstOrDefault();
            void Ln(XYZ a, XYZ b) { if (a.DistanceTo(b) < 1e-4) return; try { doc.Create.NewDetailCurve(v, Line.CreateBound(a, b)); } catch { } }
            void Tx(XYZ at, string s, HorizontalTextAlignment ha = HorizontalTextAlignment.Center)
            { if (tt == null) return; try { TextNote.Create(doc, v.Id, at, s, new TextNoteOptions(tt.Id) { HorizontalAlignment = ha }); } catch { } }
            void Region(List<XYZ> poly)
            {
                var pts = new List<XYZ>();
                foreach (XYZ q in poly) if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(q) > 1e-4) pts.Add(q);
                if (pts.Count > 2 && pts[0].DistanceTo(pts[pts.Count - 1]) < 1e-4) pts.RemoveAt(pts.Count - 1);
                if (pts.Count < 3) return;
                var loop = new CurveLoop();
                for (int i = 0; i < pts.Count; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
                try { if (fill != null) FilledRegion.Create(doc, fill.Id, v.Id, new List<CurveLoop> { loop }); else for (int i = 0; i < pts.Count; i++) Ln(pts[i], pts[(i + 1) % pts.Count]); }
                catch (Exception ex) { log.AppendLine(g.Profile.Name + ": a filled region was not made (" + ex.Message + ")"); for (int i = 0; i < pts.Count; i++) Ln(pts[i], pts[(i + 1) % pts.Count]); }
            }

            // the deck
            var deck = pr.Where(p => !double.IsNaN(p.Pgl)).ToList();
            Region(deck.Select(p => Q(p.Sta, p.Pgl)).Concat(Enumerable.Reverse(deck).Select(p => Q(p.Sta, Soffit(p)))).ToList());

            // the ground (FGL)
            if (g.Ngl)
            {
                var gr = pr.Where(p => !double.IsNaN(p.Fgl)).ToList();
                for (int i = 0; i + 1 < gr.Count; i++) Ln(Q(gr[i].Sta, gr[i].Fgl), Q(gr[i + 1].Sta, gr[i + 1].Fgl));
            }

            List<ProfileRow> axes = pr.Where(p => p.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase)).ToList();

            // under every axis: bearing, pier, pile cap
            foreach (ProfileRow a in axes)
            {
                AxisFam over = g.PerAxis.FirstOrDefault(x => x.Axis.Equals(a.Remark, StringComparison.OrdinalIgnoreCase));
                bool bearing = over?.Bearing ?? true;
                string bs = !string.IsNullOrEmpty(over?.BearingSym) ? over.BearingSym : g.BearingSym;
                string ps = !string.IsNullOrEmpty(over?.PierSym) ? over.PierSym : g.PierSym;
                string cs = !string.IsNullOrEmpty(over?.CapSym) ? over.CapSym : g.CapSym;
                double sof = Soffit(a), fgl = double.IsNaN(a.Fgl) ? sof - 8 : a.Fgl, capTop = fgl - g.CapBelow;
                try
                {
                    if (g.UseFamilies) Families(doc, v, a, Q, sof, capTop, bearing ? bs : "", ps, cs, log);
                    else
                    {
                        double bh = bearing ? 0.35 : 0;
                        if (bearing) Region(Box(Q, a.Sta, 0.9, sof - bh, sof));
                        Region(Box(Q, a.Sta, 2.0, capTop, sof - bh));
                        Region(Box(Q, a.Sta, 5.4, capTop - 2.0, capTop));
                    }
                }
                catch (Exception ex) { log.AppendLine($"{g.Profile.Name}, {a.Remark}: {ex.Message}"); }
            }

            // the roads below (FRL) and the minimum vertical clearance
            if (g.Roads || g.Clearance)
                foreach (var road in bx.Roads.GroupBy(r => r.road))
                {
                    var p = road.OrderBy(r => r.sta).ToList();
                    if (g.Roads)
                    {
                        for (int i = 0; i + 1 < p.Count; i++) Ln(Q(p[i].sta, p[i].z), Q(p[i + 1].sta, p[i + 1].z));
                        var mid = p[p.Count / 2];
                        Tx(Q(mid.sta, mid.z) + new XYZ(0, -paper(5), 0), "FRL");
                    }
                    if (g.Clearance)
                    {
                        var best = p.Select(x => (x, c: SoffitAt(x.sta) - x.z)).Where(x => !double.IsNaN(x.c)).OrderBy(x => x.c).FirstOrDefault();
                        if (best.x.road != null)
                        {
                            XYZ lo = Q(best.x.sta, best.x.z), hi = Q(best.x.sta, best.x.z + best.c);
                            Ln(lo, hi);
                            Ln(lo + new XYZ(-paper(1.5), 0, 0), lo + new XYZ(paper(1.5), 0, 0));
                            Ln(hi + new XYZ(-paper(1.5), 0, 0), hi + new XYZ(paper(1.5), 0, 0));
                            Tx((lo + hi) / 2 + new XYZ(paper(2), 0, 0), "MIN VERTICAL\nCLEARANCE\n" + best.c.ToString("0.000", CI), HorizontalTextAlignment.Left);
                        }
                    }
                }

            // axis bubbles and the span lengths (centerline, from the Info sheet; else the chainage between the axes)
            double top = deck.Count > 0 ? deck.Max(p => p.Pgl) : zRef + 20;
            if (g.Bubbles)
                foreach (ProfileRow a in axes)
                {
                    double r = paper(5);
                    XYZ c = Q(a.Sta, top) + new XYZ(0, paper(34) + r, 0);
                    Ln(Q(a.Sta, Soffit(a)), c - new XYZ(0, r, 0));
                    try { doc.Create.NewDetailCurve(v, Arc.Create(c, r, 0, 2 * Math.PI - 1e-6, XYZ.BasisX, XYZ.BasisY)); } catch { }
                    Tx(c + new XYZ(0, paper(1.5), 0), a.Remark);
                }
            if (g.Spans && axes.Count > 1)
            {
                double yS = Ft(top - zRef) + paper(16), yT = Ft(top - zRef) + paper(26);
                double total = 0;
                for (int i = 0; i + 1 < axes.Count; i++)
                {
                    double len = i < bx.SpanLengths.Count ? bx.SpanLengths[i].length : axes[i + 1].Sta - axes[i].Sta;
                    total += len;
                    XYZ a = new XYZ(Ft(axes[i].Sta - sta0), yS, 0), b = new XYZ(Ft(axes[i + 1].Sta - sta0), yS, 0);
                    Dim(a, b, len.ToString("0.000", CI), "SPAN " + (i + 1));
                }
                Dim(new XYZ(Ft(axes[0].Sta - sta0), yT, 0), new XYZ(Ft(axes[axes.Count - 1].Sta - sta0), yT, 0), total.ToString("0.000", CI), "MEASURED ALONG C/L OF BRIDGE");
            }
            void Dim(XYZ a, XYZ b, string val, string under)
            {
                Ln(a, b);
                foreach (XYZ e in new[] { a, b })
                {
                    Ln(e + new XYZ(0, -paper(2), 0), e + new XYZ(0, paper(2), 0));
                    Ln(e + new XYZ(-paper(1), -paper(1), 0), e + new XYZ(paper(1), paper(1), 0));
                }
                Tx((a + b) / 2 + new XYZ(0, paper(4.5), 0), val);
                Tx((a + b) / 2 + new XYZ(0, -paper(1), 0), under);
            }
            return v;
        }

        private static List<XYZ> Box(Func<double, double, XYZ> Q, double sta, double w, double z0, double z1) =>
            new List<XYZ> { Q(sta - w / 2, z0), Q(sta + w / 2, z0), Q(sta + w / 2, z1), Q(sta - w / 2, z1) };

        // the detail families under an axis: each placed by its insertion point at its top centre - the bearing under
        // the soffit, the pier under the bearing (its "Height" / "H" / "Length" set to reach the pile cap), the pile cap
        private static void Families(Document doc, View v, ProfileRow a, Func<double, double, XYZ> Q, double soffit, double capTop, string bs, string ps, string cs, StringBuilder log)
        {
            FamilySymbol Sym(string n)
            {
                if (string.IsNullOrEmpty(n)) return null;
                FamilySymbol s = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DetailComponents).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                    .FirstOrDefault(x => x.FamilyName + " : " + x.Name == n);
                if (s != null && !s.IsActive) { s.Activate(); doc.Regenerate(); }
                return s;
            }
            double Height(Element e)
            {
                doc.Regenerate();
                BoundingBoxXYZ bb = e.get_BoundingBox(v);
                return bb == null ? 0 : M(bb.Max.Y - bb.Min.Y);
            }
            void SetH(Element e, double h)
            {
                foreach (string n in new[] { "Height", "H", "Length", "Pier Height", "Pier_Height" })
                {
                    Parameter p = e.LookupParameter(n);
                    if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double) { try { p.Set(Ft(h)); return; } catch { } }
                }
                log.AppendLine($"{a.Remark}: the pier family has no Height / H / Length parameter - its own height is kept.");
            }
            double z = soffit;
            FamilySymbol b = Sym(bs), p0 = Sym(ps), c = Sym(cs);
            if (b != null) { FamilyInstance fb = doc.Create.NewFamilyInstance(Q(a.Sta, z), b, v); z -= Height(fb); }
            if (p0 != null) { FamilyInstance fp = doc.Create.NewFamilyInstance(Q(a.Sta, z), p0, v); SetH(fp, Math.Max(0.1, z - capTop)); }
            if (c != null) doc.Create.NewFamilyInstance(Q(a.Sta, capTop), c, v);
        }

        // ---- the chainage table: a drafting view at 1:1 (sizes on the paper)
        private static View MakeTable(Document doc, BridgeExcel bx, ViewPick vp, StringBuilder log)
        {
            List<ProfileRow> ax = bx.Profile.Where(p => p.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Sta).ToList();
            if (ax.Count == 0) { log.AppendLine(vp.Name + ": the Excel has no Profile sheet with axes."); return null; }
            ViewFamilyType vt = Vft(doc, ViewFamily.Drafting) ?? throw new InvalidOperationException("there is no drafting view type");
            DropOld<ViewDrafting>(doc, vp.Name);
            ViewDrafting v = ViewDrafting.Create(doc, vt.Id);
            try { v.Name = vp.Name; } catch { }
            try { v.Scale = 1; } catch { }
            TextNoteType tt = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)) as TextNoteType
                              ?? new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().FirstOrDefault();
            double mm(double x) => Ft(x / 1000.0);
            double[] w = { 24, 28, 30, 30, 20, 20 };
            string[] head = { "LOCATION", "STATION", "EASTING", "NORTHING", "P.G.L", "F.G.L" };
            double rh = 7, W = w.Sum(), H = rh * (ax.Count + 1);
            void Ln(double x1, double y1, double x2, double y2) { try { doc.Create.NewDetailCurve(v, Line.CreateBound(new XYZ(mm(x1), mm(y1), 0), new XYZ(mm(x2), mm(y2), 0))); } catch { } }
            void Tx(double x, double y, string s) { if (tt == null) return; try { TextNote.Create(doc, v.Id, new XYZ(mm(x), mm(y), 0), s, new TextNoteOptions(tt.Id) { HorizontalAlignment = HorizontalTextAlignment.Center }); } catch { } }
            for (int r = 0; r <= ax.Count + 1; r++) Ln(0, -r * rh, W, -r * rh);
            double xx = 0;
            for (int c = 0; c <= w.Length; c++) { Ln(xx, 0, xx, -H); if (c < w.Length) xx += w[c]; }
            string F(double d) => double.IsNaN(d) ? "" : d.ToString("0.000", CI);
            for (int r = 0; r <= ax.Count; r++)
            {
                string[] cells = r == 0 ? head : new[] { ax[r - 1].Remark, ax[r - 1].Chainage, F(ax[r - 1].X), F(ax[r - 1].Y), F(ax[r - 1].Pgl), F(ax[r - 1].Fgl) };
                double x0 = 0;
                for (int c = 0; c < w.Length; c++) { Tx(x0 + w[c] / 2, -r * rh - 1.5, cells[c]); x0 += w[c]; }
            }
            Tx(W / 2, 8, vp.Name);
            return v;
        }

        // ---------------------------------------------------------------- the views on the sheets
        // rows of views, top to bottom, each row spread across the sheet; a row that does not fit goes on a new sheet
        // "<name> (2)" ... The scales are never changed.
        internal static List<ViewSheet> PlaceRows(Document doc, FamilySymbol tb, string sheetName, string prefix, string bridge, List<List<View>> rows, StringBuilder log)
        {
            var sheets = new List<ViewSheet>();
            ViewSheet sheet = null;
            double x0 = 0, x1 = 0, yTop = 0, yBot = 0, y = 0;
            void NewSheet()
            {
                sheet = ViewSheet.Create(doc, tb?.Id ?? ElementId.InvalidElementId);
                int n = sheets.Count + 1;
                try { sheet.Name = sheetName + (n > 1 ? $" ({n})" : ""); } catch { }
                try { sheet.SheetNumber = prefix + "-" + n.ToString("00", CI) + (string.IsNullOrEmpty(bridge) ? "" : "-" + bridge); } catch { }
                sheets.Add(sheet);
                doc.Regenerate();
                BoundingBoxUV o = sheet.Outline;
                double W = o.Max.U - o.Min.U, Hh = o.Max.V - o.Min.V;
                if (W < Ft(0.2)) { o = new BoundingBoxUV(0, 0, Ft(0.841), Ft(0.594)); W = Ft(0.841); Hh = Ft(0.594); }
                x0 = o.Min.U + W * 0.03; x1 = o.Min.U + W * 0.80;
                yTop = o.Max.V - Hh * 0.04; yBot = o.Min.V + Hh * 0.05;
                y = yTop;
            }
            foreach (List<View> row in rows)
            {
                if (sheet == null) NewSheet();
                var vps = new List<Viewport>();
                foreach (View v in row)
                {
                    if (!Viewport.CanAddViewToSheet(doc, sheet.Id, v.Id)) { log.AppendLine("Not placed: " + v.Name); continue; }
                    vps.Add(Viewport.Create(doc, sheet.Id, v.Id, new XYZ(x0, y, 0)));
                }
                doc.Regenerate();
                double h = vps.Select(p => { Outline b = p.GetBoxOutline(); return b.MaximumPoint.Y - b.MinimumPoint.Y; }).DefaultIfEmpty(0).Max() + Ft(0.015);
                if (y - h < yBot && y < yTop - 1e-6)
                {
                    foreach (Viewport p in vps) { try { doc.Delete(p.Id); } catch { } }
                    NewSheet();
                    vps.Clear();
                    foreach (View v in row) if (Viewport.CanAddViewToSheet(doc, sheet.Id, v.Id)) vps.Add(Viewport.Create(doc, sheet.Id, v.Id, new XYZ(x0, y, 0)));
                    doc.Regenerate();
                }
                if (y - h < yBot) log.AppendLine($"{sheet.Name}: a view is larger than the sheet at its scale (the scale is kept).");
                // the row: each view in its share of the width, by its own width
                var widths = vps.Select(p => { Outline b = p.GetBoxOutline(); return b.MaximumPoint.X - b.MinimumPoint.X; }).ToList();
                double sum = widths.Sum(), gap = vps.Count > 1 ? Math.Max(0, (x1 - x0 - sum) / (vps.Count - 1)) : 0, xx = x0;
                for (int k = 0; k < vps.Count; k++)
                {
                    double cx = vps.Count == 1 ? (x0 + x1) / 2 : xx + widths[k] / 2;
                    vps[k].SetBoxCenter(new XYZ(cx, y - h / 2, 0));
                    xx += widths[k] + gap;
                }
                y -= h;
            }
            if (sheet == null) NewSheet();
            return sheets;
        }

        // ---------------------------------------------------------------- Foundation Layout
        public static string RunFl(Document doc, BridgeExcel bx, string bridge, FamilySymbol tb, FlSettings f, Dictionary<string, string> map)
        {
            var log = new StringBuilder();
            Func<double, double, double, XYZ> P = SheetsRun.Mapper(doc, bx, log, out ElementId deckId);
            List<StationRow> rows = bx.Stations.Values.Where(r => r.HasPoints).OrderBy(r => r.No).ToList();
            if (rows.Count < 2) return "Foundation Layout: the Excel has no stations.";
            var pts = rows.SelectMany(r => new[] { P(r.LX, r.LY, r.LZ), P(r.RX, r.RY, r.RZ) }).ToList();
            double m = Ft(25);
            var bmin = new XYZ(pts.Min(p => p.X) - m, pts.Min(p => p.Y) - m, 0);
            var bmax = new XYZ(pts.Max(p => p.X) + m, pts.Max(p => p.Y) + m, 0);
            bool In(XYZ p) => p.X >= bmin.X && p.X <= bmax.X && p.Y >= bmin.Y && p.Y <= bmax.Y;
            List<FamilyInstance> Of(string fam) => string.IsNullOrEmpty(fam) ? new List<FamilyInstance>()
                : new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                    .Where(x => x.Symbol?.FamilyName == fam).Where(x => { BoundingBoxXYZ b = x.get_BoundingBox(null); return b != null && In((b.Min + b.Max) / 2); }).ToList();
            List<FamilyInstance> caps = Of(f.CapFamily), piles = Of(f.PileFamily);
            if (caps.Count == 0) log.AppendLine("No pile cap of the family \"" + f.CapFamily + "\" near the bridge.");
            if (piles.Count == 0) log.AppendLine("No pile of the family \"" + f.PileFamily + "\" near the bridge.");
            // the crop: the pile caps and piles (else the bridge) + 8 m
            var bbs = caps.Concat(piles).Select(x => x.get_BoundingBox(null)).Where(b => b != null).ToList();
            double e = Ft(8);
            XYZ min = bbs.Count > 0 ? new XYZ(bbs.Min(b => b.Min.X) - e, bbs.Min(b => b.Min.Y) - e, 0) : bmin;
            XYZ max = bbs.Count > 0 ? new XYZ(bbs.Max(b => b.Max.X) + e, bbs.Max(b => b.Max.Y) + e, 0) : bmax;
            double zLow = bbs.Count > 0 ? bbs.Min(b => b.Min.Z) : pts.Min(p => p.Z) - Ft(20);
            double zHigh = pts.Max(p => p.Z);
            SpotDimensionType spot = new FilteredElementCollector(doc).OfClass(typeof(SpotDimensionType)).Cast<SpotDimensionType>().FirstOrDefault(x => x.Name == f.SpotType);
            var geo = new Geo(doc);
            var rowsOnSheet = new List<List<View>>();

            using (var t = new Transaction(doc, "AB Bridges - Foundation Layout"))
            {
                t.Start();
                string sk = "SHEETS|FL|" + bridge;
                if (map.TryGetValue(sk, out string old)) foreach (ElementId id in AbStore.Ids(old)) { try { doc.Delete(id); } catch { } }

                if (f.Found.On)
                    try
                    {
                        ViewPlan v = NewPlan(doc, f.Found.Name, f.Found.Scale, f.Found.Template, min, max, zLow, zHigh, log);
                        doc.Regenerate();
                        foreach (FamilyInstance c in caps)
                        {
                            Face top = TopFace(c, out Transform ct);
                            if (top == null) { log.AppendLine($"Pile cap {c.Id}: no top face found."); continue; }
                            List<XYZ> corners = Corners(top, ct);
                            XYZ ctr = corners.Aggregate(XYZ.Zero, (s, p) => s + p) / Math.Max(1, corners.Count);
                            if (f.CapCorners) foreach (XYZ q in corners) Spot(doc, v, c, top, q, ctr, spot, geo, log);
                            if (f.CapDims) Dims(doc, v, c, log);
                        }
                        rowsOnSheet.Add(new List<View> { v });
                    }
                    catch (Exception ex) { log.AppendLine(f.Found.Name + ": " + ex.Message); }

                if (f.Piles.On)
                    try
                    {
                        ViewPlan v = NewPlan(doc, f.Piles.Name, f.Piles.Scale, f.Piles.Template, min, max, zLow, zHigh, log);
                        doc.Regenerate();
                        if (f.PileCentres)
                            foreach (FamilyInstance p in piles)
                            {
                                Face top = TopFace(p, out Transform pt);
                                XYZ c = (p.Location as LocationPoint)?.Point;
                                if (c == null) { BoundingBoxXYZ b = p.get_BoundingBox(null); if (b != null) c = (b.Min + b.Max) / 2; }
                                if (c == null) continue;
                                // the centre: the top of the pile (its face) or its insertion point
                                Spot(doc, v, p, top, new XYZ(c.X, c.Y, top != null ? Corners(top, pt).Select(q => q.Z).DefaultIfEmpty(c.Z).Max() : c.Z), null, spot, geo, log);
                            }
                        rowsOnSheet.Add(new List<View> { v });
                    }
                    catch (Exception ex) { log.AppendLine(f.Piles.Name + ": " + ex.Message); }

                doc.Regenerate();
                List<ViewSheet> sheets = PlaceRows(doc, tb, f.SheetName, "AB-FL", bridge, rowsOnSheet, log);
                map[sk] = AbStore.Ids(sheets.Select(s => s.Id));
                AbStore.Save(doc, map);
                t.Commit();
                log.Insert(0, $"Foundation Layout: {rowsOnSheet.Count} view(s) on {sheets.Count} sheet(s); {caps.Count} pile cap(s), {piles.Count} pile(s).\n");
            }
            return log.ToString();
        }

        // the highest face looking up (the top of a pile cap / pile), from the family geometry with references
        private static Face TopFace(FamilyInstance fi, out Transform tr)
        {
            tr = Transform.Identity;
            Transform trOut = Transform.Identity;
            Face best = null; double bestZ = double.MinValue, bestA = 0;
            var opt = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
            void Look(GeometryElement ge, Transform t)
            {
                if (ge == null) return;
                foreach (GeometryObject go in ge)
                {
                    if (go is GeometryInstance gi) { Look(gi.GetSymbolGeometry(), t.Multiply(gi.Transform)); continue; }
                    if (!(go is Solid so) || so.Volume < 1e-9) continue;
                    foreach (Face f in so.Faces)
                    {
                        if (!(f is PlanarFace pf)) continue;
                        XYZ n = t.OfVector(pf.FaceNormal);
                        if (n.Z < 0.99) continue;
                        double z = t.OfPoint(pf.Origin).Z;
                        if (z > bestZ + 1e-6 || (Math.Abs(z - bestZ) < 1e-6 && pf.Area > bestA)) { best = pf; bestZ = z; bestA = pf.Area; trOut = t; }
                    }
                }
            }
            Look(fi.get_Geometry(opt), Transform.Identity);
            tr = trOut;
            return best;
        }

        private static List<XYZ> Corners(Face f, Transform t)
        {
            var r = new List<XYZ>();
            EdgeArrayArray loops = f.EdgeLoops;
            if (loops.Size == 0) return r;
            EdgeArray outer = loops.get_Item(0);
            foreach (Edge e in outer)
            {
                XYZ p = t.OfPoint(e.AsCurveFollowingFace(f).GetEndPoint(0));
                if (!r.Any(q => q.DistanceTo(p) < 1e-4)) r.Add(p);
            }
            // only the real corners (a straight run of edges gives no corner)
            var c = new List<XYZ>();
            for (int i = 0; i < r.Count; i++)
            {
                XYZ a = r[(i + r.Count - 1) % r.Count], b = r[i], d = r[(i + 1) % r.Count];
                XYZ u = (b - a).Normalize(), w = (d - b).Normalize();
                if (u.CrossProduct(w).GetLength() > 0.05) c.Add(b);
            }
            return c.Count >= 3 ? c : r;
        }

        // a reference to a face of a family instance (the symbol face turned into the instance's)
        private static Reference InstRef(Document doc, FamilyInstance fi, Reference symRef)
        {
            if (symRef == null) return null;
            try
            {
                string s = symRef.ConvertToStableRepresentation(doc);
                if (s.Contains(":INSTANCE:") || s.StartsWith(fi.UniqueId, StringComparison.Ordinal)) return symRef;
                return Reference.ParseFromStableRepresentation(doc, fi.UniqueId + ":0:INSTANCE:" + s);
            }
            catch { return symRef; }
        }

        // N / E at a point: a spot coordinate on the face; when Revit refuses it, a text with the shared coordinates
        private static void Spot(Document doc, View v, FamilyInstance fi, Face face, XYZ at, XYZ centre, SpotDimensionType type, Geo geo, StringBuilder log)
        {
            double sc = Math.Max(1, v.Scale);
            double paper(double mm) => Ft(mm / 1000.0 * sc);
            XYZ dir = centre == null ? new XYZ(1, 1, 0).Normalize() : new XYZ(at.X - centre.X, at.Y - centre.Y, 0);
            dir = dir.GetLength() < 1e-9 ? new XYZ(1, 1, 0).Normalize() : dir.Normalize();
            XYZ bend = at + dir * paper(8), end = bend + new XYZ(dir.X >= 0 ? paper(10) : -paper(10), 0, 0);
            Reference r = InstRef(doc, fi, face?.Reference);
            if (r != null)
            {
                try
                {
                    SpotDimension sd = doc.Create.NewSpotCoordinate(v, r, at, bend, end, at, true);
                    if (sd != null && type != null) try { sd.ChangeTypeId(type.Id); } catch { }
                    if (sd != null) return;
                }
                catch { }
            }
            try
            {
                var (e, n) = geo.SharedXY(at);
                TextNoteType tt = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)) as TextNoteType;
                if (tt == null) return;
                TextNote tn = TextNote.Create(doc, v.Id, end, $"N {n.ToString("0.000", CI)}\nE {e.ToString("0.000", CI)}", new TextNoteOptions(tt.Id) { HorizontalAlignment = dir.X >= 0 ? HorizontalTextAlignment.Left : HorizontalTextAlignment.Right });
                Leader ld = tn.AddLeader(dir.X >= 0 ? TextNoteLeaderTypes.TNLT_STRAIGHT_L : TextNoteLeaderTypes.TNLT_STRAIGHT_R);
                ld.End = at;
            }
            catch (Exception ex) { log.AppendLine($"{fi.Id}: N / E not placed ({ex.Message})."); }
        }

        // the two sizes of a pile cap: between its opposite side faces
        private static void Dims(Document doc, View v, FamilyInstance fi, StringBuilder log)
        {
            try
            {
                double sc = Math.Max(1, v.Scale);
                var sides = new List<(PlanarFace f, XYZ n, XYZ o)>();
                var opt = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
                void Look(GeometryElement ge, Transform t)
                {
                    if (ge == null) return;
                    foreach (GeometryObject go in ge)
                    {
                        if (go is GeometryInstance gi) { Look(gi.GetSymbolGeometry(), t.Multiply(gi.Transform)); continue; }
                        if (!(go is Solid so) || so.Volume < 1e-9) continue;
                        foreach (Face f in so.Faces)
                            if (f is PlanarFace pf) { XYZ n = t.OfVector(pf.FaceNormal); if (Math.Abs(n.Z) < 0.01) sides.Add((pf, n, t.OfPoint(pf.Origin))); }
                    }
                }
                Look(fi.get_Geometry(opt), Transform.Identity);
                var done = new List<XYZ>();
                int made = 0;
                for (int i = 0; i < sides.Count && made < 2; i++)
                {
                    XYZ ni = sides[i].n;
                    if (done.Any(d => Math.Abs(d.DotProduct(ni)) > 0.999)) continue;
                    // the outermost pair across this direction
                    var par = sides.Where(x => Math.Abs(x.n.DotProduct(ni)) > 0.999).ToList();
                    var lo = par.OrderBy(x => x.o.DotProduct(ni)).First();
                    var hi = par.OrderBy(x => x.o.DotProduct(ni)).Last();
                    double dmax = (hi.o - lo.o).DotProduct(ni);
                    if (dmax < Ft(0.05)) continue;
                    done.Add(ni);
                    var ra = new ReferenceArray();
                    ra.Append(InstRef(doc, fi, lo.f.Reference)); ra.Append(InstRef(doc, fi, hi.f.Reference));
                    XYZ n0 = new XYZ(ni.X, ni.Y, 0).Normalize();
                    XYZ side = new XYZ(-n0.Y, n0.X, 0);
                    // outside the cap, on one side of it
                    double reach = sides.Max(x => (x.o - lo.o).DotProduct(side));
                    XYZ at = lo.o + side * (reach + Ft(4.0 / 1000 * sc));
                    Line ln = Line.CreateBound(new XYZ(at.X, at.Y, 0), new XYZ(at.X, at.Y, 0) + n0 * dmax);
                    doc.Create.NewDimension(v, ln, ra);
                    made++;
                }
                if (made == 0) log.AppendLine($"Pile cap {fi.Id}: no dimension made (no pair of side faces).");
            }
            catch (Exception ex) { log.AppendLine($"Pile cap {fi.Id}: dimensions not made ({ex.Message})."); }
        }
    }
}
