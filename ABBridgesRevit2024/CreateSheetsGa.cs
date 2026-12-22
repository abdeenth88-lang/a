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
        public string AbBearingSym = "", AbutSym = "", AbPileSym = "";       // the abutments: bearing, abutment, piles
        public double PileDia = 1.0; public int PileCount;    // the abutment piles: diameter (m), number in the note (0 = not given)
        public string AbutAxes, BearAxes;                    // the axes drawn as abutments / with a bearing ("A1,A2"; null = first and last / all)
        public List<AxisFam> PerAxis = new List<AxisFam>();   // changes for single axes (empty: the same for all)
        public double CapBelow = 0.5;                         // pile cap top below the FGL (m)
        public bool Ngl = true, Roads = true, Bubbles = true, Spans = true, Clearance = true;
        public bool FromRight;                                // the profile starts on the right (first axis on the right)
        public double Rotation;                               // the plan views (degrees, counterclockwise)
        public string Stamp = "";                             // the Excel (its time): a new Excel updates every view
    }

    internal sealed class FlSettings
    {
        public bool On = true; public string SheetName = "Foundation Layout";
        public ViewPick Found = new ViewPick { Name = "FOUNDATION LAYOUT" };
        public ViewPick Piles = new ViewPick { Name = "PILES LAYOUT" };
        public string SpotType = "", CapFamily = "", PileFamily = "";
        public bool CapCorners = true, CapDims = true, PileCentres = true;
        public double Rotation;                               // the same as the General Arrangement plan
        public string Stamp = "";
    }

    // one view of a page for Create / Update: its key, what it is made of (Sig), how it is made, its row on the sheet
    internal sealed class ViewSpec
    {
        public string Key, Sig; public Func<View> Make; public int Row;
    }

    // the views and sheets made the last time for a page of a bridge: Create makes them all again, Update keeps the views
    // whose Sig did not change (with any change made by hand), makes the changed ones again in their place on the sheet,
    // adds the new ones and takes away the ones not wanted any more
    internal sealed class SheetKeep
    {
        private readonly Document _doc;
        private readonly string _sk, _vk;
        public readonly Dictionary<string, (ElementId id, string sig)> Old = new Dictionary<string, (ElementId, string)>();
        public readonly Dictionary<string, (ElementId id, string sig)> Now = new Dictionary<string, (ElementId, string)>();
        public List<ViewSheet> Sheets = new List<ViewSheet>();
        public bool Update;

        public SheetKeep(Document doc, Dictionary<string, string> map, string page, string bridge, bool update)
        {
            _doc = doc;
            _sk = "SHEETS|" + page + "|" + bridge; _vk = _sk + "|V";
            if (map.TryGetValue(_sk, out string ids))
                Sheets = AbStore.Ids(ids).Select(i => doc.GetElement(i) as ViewSheet).Where(x => x != null).ToList();
            if (map.TryGetValue(_vk, out string lines))
                foreach (string line in lines.Split('\n'))
                {
                    string[] p = line.Split('\t');
                    if (p.Length >= 3 && long.TryParse(p[1], out long id)) Old[p[0]] = (new ElementId(id), p[2]);
                }
            Update = update && Sheets.Count > 0;
            if (!Update)
            {
                // Create: the sheets and views of the last time go
                foreach (ViewSheet sh in Sheets) { try { doc.Delete(sh.Id); } catch { } }
                foreach (var o in Old.Values) { try { if (doc.GetElement(o.id) != null) doc.Delete(o.id); } catch { } }
                Sheets = new List<ViewSheet>();
            }
        }

        // Update: this view is kept as it is
        public bool Keep(ViewSpec sp)
        {
            if (!Update || !Old.TryGetValue(sp.Key, out var o) || o.sig != sp.Sig || !(_doc.GetElement(o.id) is View)) return false;
            Now[sp.Key] = o;
            return true;
        }

        // Update: the old view goes; where its viewport was (to put the new one there)
        public (ElementId sheet, XYZ centre)? Take(string key)
        {
            if (!Old.TryGetValue(key, out var o) || _doc.GetElement(o.id) == null) return null;
            Viewport vp = new FilteredElementCollector(_doc).OfClass(typeof(Viewport)).Cast<Viewport>().FirstOrDefault(x => x.ViewId == o.id);
            (ElementId, XYZ)? at = vp == null ? ((ElementId, XYZ)?)null : (vp.SheetId, vp.GetBoxCenter());
            try { _doc.Delete(o.id); } catch { }
            return at;
        }

        // the old views not wanted any more
        public int DropRest()
        {
            int n = 0;
            foreach (var kv in Old)
                if (!Now.ContainsKey(kv.Key) && _doc.GetElement(kv.Value.id) != null) { try { _doc.Delete(kv.Value.id); n++; } catch { } }
            return n;
        }

        public void Save(Dictionary<string, string> map, string sheetName)
        {
            Sheets = Sheets.Where(x => x.IsValidObject).ToList();
            for (int i = 0; i < Sheets.Count; i++) try { Sheets[i].Name = sheetName + (i > 0 ? $" ({i + 1})" : ""); } catch { }
            map[_sk] = AbStore.Ids(Sheets.Select(x => x.Id));
            map[_vk] = string.Join("\n", Now.Select(kv => kv.Key + "\t" + kv.Value.id.Value.ToString(CultureInfo.InvariantCulture) + "\t" + kv.Value.sig));
        }
    }

    // ================================================================ the two pages of the dialog
    internal sealed partial class SheetsForm
    {
        private NumericUpDown _gaRot;
        private RadioButton _gaLeft, _gaRight;
        private Label _flRot;
        private TextBox _gaSheet, _flSheet;
        private readonly Dictionary<string, (CheckBox on, TextBox name, ComboBox vt, ComboBox scale)> _vp = new Dictionary<string, (CheckBox, TextBox, ComboBox, ComboBox)>();
        private ComboBox _gaABear, _gaAbut, _gaAPile;
        private CheckedListBox _gaAbList, _gaBrList;
        private ComboBox _gaAxB, _gaAxM, _gaBear, _gaPier, _gaCap, _gaFill, _flSpot, _flCapFam, _flPileFam;
        private RadioButton _gaFam, _gaDraw;
        private NumericUpDown _gaCapBelow, _gaPileD, _gaPileN;
        private CheckBox _gaNgl, _gaRoads, _gaBub, _gaSpans, _gaClr, _flCorners, _flDims, _flCentres;
        private List<AxisFam> _perAxis = new List<AxisFam>();
        private bool _loadingGa;

        // the angle of the line from the centre of the first axis to the centre of the last one, in the project
        // (from the right: + 180°), so the bridge lies level on the sheet
        private void AlignPlan()
        {
            if (_bx == null) { _msg.Text = "Choose a bridge first."; return; }
            List<StationRow> ax = _bx.Stations.Values.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase) && r.HasPoints).OrderBy(r => r.Sta).ToList();
            if (ax.Count < 2) { _msg.Text = "The Excel has less than two axes."; return; }
            StationRow a0 = ax[0], a1 = ax[ax.Count - 1];
            double dx = (a1.LX + a1.RX) / 2 - (a0.LX + a0.RX) / 2, dy = (a1.LY + a1.RY) / 2 - (a0.LY + a0.RY) / 2;
            XYZ d;
            try { d = new Geo(_doc).Vec(dx, dy); } catch { d = new XYZ(dx, dy, 0).Normalize(); }
            double deg = Math.Atan2(d.Y, d.X) * 180 / Math.PI + (_gaRight.Checked ? 180 : 0);
            while (deg > 180) deg -= 360;
            while (deg <= -180) deg += 360;
            _gaRot.Value = (decimal)Math.Round(deg, 2);
            _msg.Text = $"Plan rotation: {deg:0.00}°";
        }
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
            var name = new TextBox { Text = Get(map, key + "|NAME", def.Name), Location = new Point(170, 6), Size = new Size(300, 26), Font = LinkTheme.Body };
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

        private Panel SheetBar(out TextBox name, string key, string def, Dictionary<string, string> map, string what)
        {
            var top = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = LinkTheme.Page };
            top.Controls.Add(LinkTheme.Lbl("Sheet", 0, 5, 90));
            name = new TextBox { Text = Get(map, key + "|NAME", def), Location = new Point(96, 5), Size = new Size(400, 26), Font = LinkTheme.Body };
            top.Controls.Add(name);
            top.Controls.Add(new Label { Text = what, Location = new Point(508, 9), AutoSize = true, ForeColor = Color.DimGray });
            return top;
        }

        // ---------------------------------------------------------------- page: General Arrangement
        // on the left the views of the sheet (on / off, pick one), under them the layout of the sheet; on the right the
        // settings of the view picked, in groups
        private Panel _gaDetail, _gaMap;
        private readonly List<(string key, Panel row, Panel detail)> _gaNav = new List<(string, Panel, Panel)>();
        private string _gaSel = "GA|PROF";

        private void GaPick(string key)
        {
            _gaSel = key;
            foreach (var n in _gaNav)
            {
                bool on = n.key == key;
                n.detail.Visible = on;
                n.row.BackColor = on ? DarkMode.Cur.Tint : DarkMode.Cur.Card;
                foreach (Control c in n.row.Controls)
                {
                    if (c is Label l) { l.ForeColor = on ? DarkMode.Cur.Title : DarkMode.Cur.Ink; l.Font = on ? LinkTheme.Bold : LinkTheme.Body; }
                    else if (c is Panel bar) { bar.BackColor = DarkMode.Cur.Accent; bar.Visible = on; }
                }
            }
            _gaMap?.Invalidate();
        }

        private Panel BuildGaPage(Document doc, Dictionary<string, string> map)
        {
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 6), BackColor = LinkTheme.Page };
            List<string> plans = Templates(doc, ViewType.FloorPlan, ViewType.EngineeringPlan, ViewType.CeilingPlan, ViewType.AreaPlan);
            List<string> secs = Templates(doc, ViewType.Section, ViewType.Elevation, ViewType.Detail);
            List<string> drafts = Templates(doc, ViewType.DraftingView);
            _detailSyms = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DetailComponents).OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>().Select(s => s.FamilyName + " : " + s.Name).Distinct().OrderBy(n => n).ToList();
            var g = new GaSettings();
            string[] none = { "<None>" };

            var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            body.Paint += (s, e) => { using (var p = new Pen(DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(217, 222, 229))) e.Graphics.DrawRectangle(p, 0, 0, body.Width - 1, body.Height - 1); };
            var nav = new Panel { Dock = DockStyle.Left, Width = 200, BackColor = Color.White, Padding = new Padding(1, 6, 0, 6) };
            var line = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = Color.FromArgb(217, 222, 229) };
            _gaDetail = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White, Padding = new Padding(18, 12, 12, 12) };
            body.Controls.Add(_gaDetail); body.Controls.Add(line); body.Controls.Add(nav);

            // a group title and a labelled field in a detail panel
            void Head(Panel p, string t, ref int y)
            {
                if (y > 0) y += 8;
                p.Controls.Add(new Label { Text = t, Location = new Point(0, y), AutoSize = true, Font = LinkTheme.Bold, ForeColor = Brand.Navy });
                y += 28;
            }
            void Field(Panel p, string label, Control c, ref int y, int w = 400)
            {
                p.Controls.Add(new Label { Text = label, Location = new Point(0, y + 4), AutoSize = true, ForeColor = Color.DimGray });
                c.Location = new Point(140, y); if (w > 0) c.Width = w;
                p.Controls.Add(c);
                y += 34;
            }
            Panel Detail(string key, string title, ViewPick def, List<string> templates, bool scale, out int y)
            {
                var p = new Panel { Location = new Point(18, 12), Size = new Size(560, 10), BackColor = Color.White, Visible = false };
                y = 0;
                Head(p, title, ref y);
                var name = new TextBox { Text = Get(map, key + "|NAME", def.Name), Font = LinkTheme.Body };
                Field(p, "View name", name, ref y);
                ComboBox vt = null, sc = null;
                if (templates != null) { vt = Combo(0, 0, 320, templates, Get(map, key + "|VT", def.Template)); Field(p, "View template", vt, ref y); }
                if (scale) { sc = ScaleBox(0, 0, Get(map, key + "|SCALE", def.Scale.ToString(CultureInfo.InvariantCulture))); Field(p, "Scale", sc, ref y, 110); }
                var on = new CheckBox { Checked = Get(map, key + "|ON", def.On ? "1" : "0") == "1", AutoSize = true };
                _vp[key] = (on, name, vt, sc);
                _gaDetail.Controls.Add(p);
                return p;
            }
            void Done(Panel p, int y) => p.Height = y + 6;

            // 1 the plan: turned by an angle (also the Foundation Layout plans); Align: first axis to last axis level
            // the default view template of the plan: PAR_GENERAL PLAN when the project has it
            string defPlanVt = plans.FirstOrDefault(n => n.Equals("PAR_GENERAL PLAN", StringComparison.OrdinalIgnoreCase));
            if (defPlanVt != null) g.Plan.Template = defPlanVt;
            var dPlan = Detail("GA|PLAN", "Plan", g.Plan, plans, true, out int y1);
            Head(dPlan, "Rotation on the sheet", ref y1);
            var rotRow = new Panel { Size = new Size(400, 30), BackColor = Color.Transparent };
            _gaRot = new NumericUpDown { Location = new Point(0, 2), Size = new Size(90, 26), DecimalPlaces = 2, Increment = 1m, Minimum = -360, Maximum = 360, Font = LinkTheme.Body,
                                         Value = decimal.TryParse(Get(map, "GA|ROT", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal rv) ? Math.Max(-360, Math.Min(360, rv)) : 0 };
            var align = new LinkButton("Align to bridge", 110, 0, 140);
            align.Click += (s, e) => AlignPlan();
            rotRow.Controls.AddRange(new Control[] { _gaRot, new Label { Text = "°", Location = new Point(94, 6), AutoSize = true, ForeColor = Color.DimGray }, align });
            Field(dPlan, "Angle", rotRow, ref y1, 0);
            dPlan.Controls.Add(new Label { Text = "Align: first axis → last axis level on the sheet. The Foundation Layout plans turn the same.", Location = new Point(0, y1), AutoSize = true, MaximumSize = new Size(540, 0), ForeColor = Color.DimGray });
            y1 += 44;
            _gaRot.ValueChanged += (s, e) => { if (_flRot != null) _flRot.Text = $"Rotation: {_gaRot.Value:0.00}°  (the General Arrangement plan)"; };
            Done(dPlan, y1);

            // 2 the profile and its substructure
            var dProf = Detail("GA|PROF", "Profile (sectional elevation)", g.Profile, drafts, true, out int y2);
            Head(dProf, "Direction", ref y2);
            bool right0 = Get(map, "GA|RIGHT", "0") == "1";
            var startRow = new Panel { Size = new Size(300, 28), BackColor = Color.Transparent };
            _gaLeft = new RadioButton { Text = "Left", Location = new Point(0, 4), AutoSize = true, Checked = !right0 };
            _gaRight = new RadioButton { Text = "Right", Location = new Point(80, 4), AutoSize = true, Checked = right0 };
            _gaRight.CheckedChanged += (s, e) =>
            {
                if (_loadingGa) return;
                decimal v = _gaRot.Value + 180;
                while (v > 180) v -= 360;
                while (v <= -180) v += 360;
                _gaRot.Value = v;
            };
            startRow.Controls.AddRange(new Control[] { _gaLeft, _gaRight });
            Field(dProf, "First axis on the", startRow, ref y2, 0);

            // a family by name when the project has it (the default of a family field with nothing chosen yet)
            string Pref(string key, params string[] names) =>
                Get(map, key, names.Select(n => _detailSyms.FirstOrDefault(x => x.Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(x => x != null) ?? "");
            Head(dProf, "Under the axes", ref y2);
            var howRow = new Panel { Size = new Size(400, 28), BackColor = Color.Transparent };
            _gaFam = new RadioButton { Text = "Detail families", Location = new Point(0, 4), AutoSize = true, Checked = Get(map, "GA|FAM", "1") == "1" };
            _gaDraw = new RadioButton { Text = "Draw the geometry", Location = new Point(140, 4), AutoSize = true, Checked = Get(map, "GA|FAM", "1") != "1" };
            howRow.Controls.AddRange(new Control[] { _gaFam, _gaDraw });
            Field(dProf, "Made with", howRow, ref y2, 0);
            // the axes: which are abutments (the others are piers) and which have a bearing
            var axRow = new Panel { Size = new Size(420, 132), BackColor = Color.Transparent };
            axRow.Controls.Add(new Label { Text = "Abutment", Location = new Point(0, 0), AutoSize = true, ForeColor = Color.DimGray });
            axRow.Controls.Add(new Label { Text = "Bearing", Location = new Point(170, 0), AutoSize = true, ForeColor = Color.DimGray });
            _gaAbList = new CheckedListBox { Location = new Point(0, 20), Size = new Size(150, 108), CheckOnClick = true, BorderStyle = BorderStyle.FixedSingle, Font = LinkTheme.Body, IntegralHeight = false };
            _gaBrList = new CheckedListBox { Location = new Point(170, 20), Size = new Size(150, 108), CheckOnClick = true, BorderStyle = BorderStyle.FixedSingle, Font = LinkTheme.Body, IntegralHeight = false };
            axRow.Controls.AddRange(new Control[] { _gaAbList, _gaBrList });
            dProf.Controls.Add(new Label { Text = "Axes", Location = new Point(0, y2 + 24), AutoSize = true, ForeColor = Color.DimGray });
            axRow.Location = new Point(140, y2); dProf.Controls.Add(axRow); y2 += 140;
            Head(dProf, "Piers", ref y2);
            _gaBear = Combo(0, 0, 320, none.Concat(_detailSyms), Pref("GA|BEAR", "AB-Bearing-Annotation : AB-Bearing Elevation-Annotation", "PAR-Bearing-Annotation : PAR-Bearing Elevation-Annotation")); Field(dProf, "Bearing", _gaBear, ref y2);
            _gaPier = Combo(0, 0, 320, none.Concat(_detailSyms), Pref("GA|PIER", "AB-Pier SideView : AB-Pier SideView", "Pier SideView : Pier SideView")); Field(dProf, "Pier", _gaPier, ref y2);
            _gaCap = Combo(0, 0, 320, none.Concat(_detailSyms), Pref("GA|CAP", "AB-PileCap Detail : AB-Pile Conc.-Annotation", "PAR-PileCap Detail : PAR-Pile Conc.-Annotation")); Field(dProf, "Pile cap", _gaCap, ref y2);
            Head(dProf, "Abutments", ref y2);
            _gaABear = Combo(0, 0, 320, none.Concat(_detailSyms), Pref("GA|ABEAR", "AB-Bearing-Annotation : AB-Bearing Elevation-Annotation", "PAR-Bearing-Annotation : PAR-Bearing Elevation-Annotation")); Field(dProf, "Bearing", _gaABear, ref y2);
            _gaAbut = Combo(0, 0, 320, none.Concat(_detailSyms), Pref("GA|ABUT", "AB-Abutment Detail : AB-Abutment Detail", "Abutment Detail : Abutment Detail")); Field(dProf, "Abutment", _gaAbut, ref y2);
            _gaAPile = Combo(0, 0, 320, none.Concat(_detailSyms), Pref("GA|APILE", "AB-Pile-Annotation : AB-Pile Conc.-Annotation", "PAR-Pile-Annotation : PAR-Pile Conc.-Annotation")); Field(dProf, "Piles", _gaAPile, ref y2);
            var pileRow = new Panel { Size = new Size(320, 28), BackColor = Color.Transparent };
            _gaPileD = Num(0, 0, Get(map, "GA|PILED", "1.0"));
            _gaPileN = Num(206, 0, Get(map, "GA|PILEN", "0")); _gaPileN.DecimalPlaces = 0; _gaPileN.Increment = 1;
            pileRow.Controls.AddRange(new Control[] { _gaPileD, new Label { Text = "m", Location = new Point(86, 5), AutoSize = true, ForeColor = Color.DimGray },
                                                      new Label { Text = "Number", Location = new Point(150, 5), AutoSize = true, ForeColor = Color.DimGray }, _gaPileN });
            Field(dProf, "Pile diameter", pileRow, ref y2, 0);
            var per = new LinkButton("Per axis…", 0, 0, 120);
            per.Click += (s, e) => EditPerAxis();
            Field(dProf, "Other per axis", per, ref y2, 120);

            Head(dProf, "Deck and ground", ref y2);
            List<string> fills = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().Select(f => f.Name).OrderBy(n => n).ToList();
            _gaFill = Combo(0, 0, 320, fills, Get(map, "GA|FILL", fills.FirstOrDefault(n => n.Equals("PAR-Concrete Masking 2", StringComparison.OrdinalIgnoreCase))
                                                                  ?? fills.FirstOrDefault(n => n.IndexOf("Concrete Masking", StringComparison.OrdinalIgnoreCase) >= 0)
                                                                  ?? fills.FirstOrDefault(n => n.IndexOf("White", StringComparison.OrdinalIgnoreCase) >= 0)
                                                                  ?? fills.FirstOrDefault(n => n.IndexOf("Solid", StringComparison.OrdinalIgnoreCase) >= 0) ?? ""));
            Field(dProf, "Deck fill", _gaFill, ref y2);
            var capRow = new Panel { Size = new Size(320, 28), BackColor = Color.Transparent };
            _gaCapBelow = Num(0, 0, Get(map, "GA|CAPBELOW", "0.5"));
            capRow.Controls.AddRange(new Control[] { _gaCapBelow, new Label { Text = "m", Location = new Point(86, 5), AutoSize = true, ForeColor = Color.DimGray } });
            Field(dProf, "Pile cap below FGL", capRow, ref y2, 0);
            dProf.Controls.Add(new Label { Text = "Deck: Depth, Tts and Tbs of the deck family (Parameters sheet), solid at the diaphragms.", Location = new Point(0, y2), AutoSize = true, MaximumSize = new Size(540, 0), ForeColor = Color.DimGray });
            y2 += 44;

            Head(dProf, "Show", ref y2);
            _gaNgl = new CheckBox { Text = "FGL (ground)", Location = new Point(0, y2), AutoSize = true, Checked = Get(map, "GA|NGL", "1") == "1" };
            _gaRoads = new CheckBox { Text = "Roads below (FRL)", Location = new Point(160, y2), AutoSize = true, Checked = Get(map, "GA|ROADS", "1") == "1" };
            _gaBub = new CheckBox { Text = "Axis bubbles", Location = new Point(340, y2), AutoSize = true, Checked = Get(map, "GA|BUB", "1") == "1" };
            y2 += 30;
            _gaSpans = new CheckBox { Text = "Span lengths", Location = new Point(0, y2), AutoSize = true, Checked = Get(map, "GA|SPANS", "1") == "1" };
            _gaClr = new CheckBox { Text = "Min vertical clearance", Location = new Point(160, y2), AutoSize = true, Checked = Get(map, "GA|CLR", "1") == "1" };
            dProf.Controls.AddRange(new Control[] { _gaNgl, _gaRoads, _gaBub, _gaSpans, _gaClr });
            y2 += 30;
            Done(dProf, y2);

            // 3, 4 the two sections: an axis each
            // the default view template of the two sections: PAR_GA SECTION when the project has it
            string defSecVt = secs.FirstOrDefault(n => n.Equals("PAR_GA SECTION", StringComparison.OrdinalIgnoreCase));
            if (defSecVt != null) { g.SecBearing.Template = defSecVt; g.SecMono.Template = defSecVt; }
            var dSb = Detail("GA|SECB", "Section at bearing", g.SecBearing, secs, true, out int y3);
            _gaAxB = Combo(0, 0, 160, new string[0], null); Field(dSb, "Axis", _gaAxB, ref y3, 160);
            Done(dSb, y3);
            var dSm = Detail("GA|SECM", "Section monolithic", g.SecMono, secs, true, out int y4);
            _gaAxM = Combo(0, 0, 160, new string[0], null); Field(dSm, "Axis", _gaAxM, ref y4, 160);
            Done(dSm, y4);

            // 5 the chainage table
            var dTb = Detail("GA|TABLE", "Setting out table", g.Table, null, false, out int y5);
            dTb.Controls.Add(new Label { Text = "Location · Station · Easting · Northing · P.G.L · F.G.L of every axis.", Location = new Point(0, y5), AutoSize = true, MaximumSize = new Size(540, 0), ForeColor = Color.DimGray });
            Done(dTb, y5 + 44);

            // the list of views on the left
            int ny = 6;
            foreach (var (key, title, det) in new[] { ("GA|PLAN", "Plan", dPlan), ("GA|PROF", "Profile", dProf), ("GA|SECB", "Section at bearing", dSb),
                                                       ("GA|SECM", "Section monolithic", dSm), ("GA|TABLE", "Setting out table", dTb) })
            {
                var row = new Panel { Location = new Point(1, ny), Size = new Size(198, 36), BackColor = Color.White, Cursor = Cursors.Hand };
                CheckBox on = _vp[key].on;
                on.Location = new Point(12, 10); on.Text = "";
                var lb = new Label { Text = title, Location = new Point(34, 10), AutoSize = true, Font = LinkTheme.Body, ForeColor = Color.Black, Cursor = Cursors.Hand };
                string k = key;
                row.Click += (s, e) => GaPick(k); lb.Click += (s, e) => GaPick(k);
                on.CheckedChanged += (s, e) => _gaMap?.Invalidate();
                row.Controls.Add(on); row.Controls.Add(lb);
                row.Controls.Add(new Panel { Location = new Point(0, 0), Size = new Size(4, 36), BackColor = Color.Orange, Visible = false });
                nav.Controls.Add(row);
                _gaNav.Add((key, row, det));
                ny += 38;
            }
            // the layout of the sheet: plan, profile, then the sections and the table in a row
            nav.Controls.Add(new Label { Text = "On one sheet", Location = new Point(12, ny + 10), AutoSize = true, ForeColor = Color.DimGray });
            _gaMap = new Panel { Location = new Point(12, ny + 32), Size = new Size(174, 112), BackColor = Color.White };
            _gaMap.Paint += (s, e) =>
            {
                var gr = e.Graphics;
                Color lineC = DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(190, 198, 210);
                using (var pen = new Pen(lineC) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash }) gr.DrawRectangle(pen, 0, 0, _gaMap.Width - 1, _gaMap.Height - 1);
                int w = _gaMap.Width - 34, x = 4, hh = (_gaMap.Height - 16) / 3;
                void Cell(string key, int cx, int cy, int cw, int ch)
                {
                    bool sel = key == _gaSel, on = _vp.TryGetValue(key, out var c) && c.on.Checked;
                    Color f = sel ? DarkMode.Cur.Accent : on ? (DarkMode.Dark ? DarkMode.DIdle : Color.FromArgb(225, 230, 238)) : Color.Transparent;
                    using (var b = new SolidBrush(f)) gr.FillRectangle(b, cx, cy, cw, ch);
                    using (var p = new Pen(lineC)) gr.DrawRectangle(p, cx, cy, cw, ch);
                }
                Cell("GA|PLAN", x, 4, w, hh);
                Cell("GA|PROF", x, 8 + hh, w, hh);
                int tw = (w - 8) / 3;
                Cell("GA|SECB", x, 12 + 2 * hh, tw, hh); Cell("GA|SECM", x + tw + 4, 12 + 2 * hh, tw, hh); Cell("GA|TABLE", x + 2 * tw + 8, 12 + 2 * hh, tw, hh);
                using (var b = new SolidBrush(lineC)) gr.FillRectangle(b, _gaMap.Width - 26, 4, 22, _gaMap.Height - 8);     // the title block
            };
            nav.Controls.Add(_gaMap);

            page.Controls.Add(body);
            page.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6, BackColor = LinkTheme.Page });
            page.Controls.Add(SheetBar(out _gaSheet, "GA", g.SheetName, map, "5 views on one sheet"));
            _perAxis = AxisFamsFrom(Get(map, "GA|PERAXIS", ""));
            page.HandleCreated += (s, e) => GaPick(_gaSel);
            page.VisibleChanged += (s, e) => { if (page.Visible) page.BeginInvoke((Action)(() => GaPick(_gaSel))); };
            GaPick(_gaSel);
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
            // the abutment / bearing lists: remembered, else the first and last axis are abutments and every axis has a bearing
            if (_gaAbList != null && _gaBrList != null)
            {
                var ab = map.TryGetValue("GA|ABAXES", out string abs) ? new HashSet<string>(abs.Split(',').Select(x => x.Trim()), StringComparer.OrdinalIgnoreCase) : null;
                var br = map.TryGetValue("GA|BRAXES", out string brs) ? new HashSet<string>(brs.Split(',').Select(x => x.Trim()), StringComparer.OrdinalIgnoreCase) : null;
                _gaAbList.Items.Clear(); _gaBrList.Items.Clear();
                for (int i = 0; i < ax.Count; i++)
                {
                    _gaAbList.Items.Add(ax[i], ab != null ? ab.Contains(ax[i]) : (i == 0 || i == ax.Count - 1));
                    _gaBrList.Items.Add(ax[i], br == null || br.Contains(ax[i]));
                }
            }
            if (!map.ContainsKey("GA|ROT")) AlignPlan();          // the first time: the bridge level on the sheet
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
            g.FromRight = _gaRight.Checked; g.Rotation = (double)_gaRot.Value;
            g.SheetName = _gaSheet.Text.Trim() == "" ? g.SheetName : _gaSheet.Text.Trim();
            g.Plan = Pick("GA|PLAN", g.Plan); g.Profile = Pick("GA|PROF", g.Profile);
            g.SecBearing = Pick("GA|SECB", g.SecBearing); g.SecMono = Pick("GA|SECM", g.SecMono); g.Table = Pick("GA|TABLE", g.Table);
            g.AxisBearing = _gaAxB.SelectedItem as string ?? ""; g.AxisMono = _gaAxM.SelectedItem as string ?? "";
            g.UseFamilies = _gaFam.Checked;
            string S(ComboBox c) => c.SelectedItem as string == "<None>" ? "" : c.SelectedItem as string ?? "";
            g.BearingSym = S(_gaBear); g.PierSym = S(_gaPier); g.CapSym = S(_gaCap); g.Fill = _gaFill.SelectedItem as string ?? "";
            g.AbBearingSym = S(_gaABear); g.AbutSym = S(_gaAbut); g.AbPileSym = S(_gaAPile);
            if (_gaAbList != null && _gaAbList.Items.Count > 0)
            {
                g.AbutAxes = string.Join(",", _gaAbList.CheckedItems.Cast<object>().Select(x => x.ToString()));
                g.BearAxes = string.Join(",", _gaBrList.CheckedItems.Cast<object>().Select(x => x.ToString()));
            }
            g.PerAxis = _perAxis; g.CapBelow = (double)_gaCapBelow.Value;
            g.PileDia = (double)_gaPileD.Value; g.PileCount = (int)_gaPileN.Value;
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
            _flSpot = Combo(170, 8, 250, spots, Get(map, "FL|SPOT", ""));
            opt.Controls.Add(_flSpot);
            opt.Controls.Add(new Label { Text = "Pile cap family", Location = new Point(10, 44), AutoSize = true, ForeColor = Color.DimGray });
            _flCapFam = Combo(170, 40, 250, fams, Get(map, "FL|CAPFAM", fams.FirstOrDefault(n => n.IndexOf("cap", StringComparison.OrdinalIgnoreCase) >= 0) ?? ""));
            opt.Controls.Add(_flCapFam);
            opt.Controls.Add(new Label { Text = "Pile family", Location = new Point(440, 44), AutoSize = true, ForeColor = Color.DimGray });
            _flPileFam = Combo(530, 40, 250, fams, Get(map, "FL|PILEFAM", fams.FirstOrDefault(n => n.IndexOf("pile", StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("cap", StringComparison.OrdinalIgnoreCase) < 0) ?? ""));
            opt.Controls.Add(_flPileFam);
            _flRot = new Label { Text = $"Rotation: {_gaRot.Value:0.00}°  (the General Arrangement plan)", Location = new Point(440, 12), AutoSize = true, ForeColor = Color.DimGray };
            opt.Controls.Add(_flRot);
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
            page.Controls.Add(SheetBar(out _flSheet, "FL", fl.SheetName, map, "foundation layout and piles layout"));
            return page;
        }

        private FlSettings CollectFl()
        {
            var f = new FlSettings();
            f.Rotation = (double)_gaRot.Value;
            f.SheetName = _flSheet.Text.Trim() == "" ? f.SheetName : _flSheet.Text.Trim();
            f.Found = Pick("FL|FOUND", f.Found); f.Piles = Pick("FL|PILES", f.Piles);
            f.SpotType = _flSpot.SelectedItem as string ?? ""; f.CapFamily = _flCapFam.SelectedItem as string ?? ""; f.PileFamily = _flPileFam.SelectedItem as string ?? "";
            f.CapCorners = _flCorners.Checked; f.CapDims = _flDims.Checked; f.PileCentres = _flCentres.Checked;
            return f;
        }

        // the settings of the three pages read back from the project (Assign from Project: no window)
        internal static SheetsSettings FromMap(Document doc, Dictionary<string, string> map, BridgeExcel bx, string excelPath)
        {
            var CI = CultureInfo.InvariantCulture;
            string G(string k, string d) => map.TryGetValue(k, out string v) && v != "" ? v : d;
            bool B(string k, bool d) => map.TryGetValue(k, out string v) && v != "" ? v == "1" : d;
            double D(string k, double d) => double.TryParse(G(k, ""), NumberStyles.Float, CI, out double v) ? v : d;
            ViewPick V(string k, ViewPick d) => new ViewPick { On = B(k + "|ON", d.On), Name = G(k + "|NAME", d.Name), Template = G(k + "|VT", d.Template), Scale = (int)D(k + "|SCALE", d.Scale) };
            var g = new GaSettings();
            g.SheetName = G("GA|NAME", g.SheetName);
            g.Plan = V("GA|PLAN", g.Plan); g.Profile = V("GA|PROF", g.Profile); g.SecBearing = V("GA|SECB", g.SecBearing); g.SecMono = V("GA|SECM", g.SecMono); g.Table = V("GA|TABLE", g.Table);
            List<string> ax = bx.Stations.Values.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase) && r.HasPoints).OrderBy(r => r.Sta).Select(r => r.Remark.Trim()).ToList();
            g.AxisBearing = G("GA|AXB", ax.Count > 1 ? ax[1] : ax.FirstOrDefault() ?? ""); g.AxisMono = G("GA|AXM", ax.Count > 2 ? ax[2] : ax.LastOrDefault() ?? "");
            g.UseFamilies = B("GA|FAM", true);
            g.BearingSym = G("GA|BEAR", ""); g.PierSym = G("GA|PIER", ""); g.CapSym = G("GA|CAP", ""); g.Fill = G("GA|FILL", "");
            g.AbBearingSym = G("GA|ABEAR", g.BearingSym); g.AbutSym = G("GA|ABUT", ""); g.AbPileSym = G("GA|APILE", "");
            g.AbutAxes = map.TryGetValue("GA|ABAXES", out string abx) ? abx : null; g.BearAxes = map.TryGetValue("GA|BRAXES", out string brx) ? brx : null;
            g.PerAxis = AxisFamsFrom(G("GA|PERAXIS", "")); g.CapBelow = D("GA|CAPBELOW", 0.5); g.PileDia = D("GA|PILED", 1.0); g.PileCount = (int)D("GA|PILEN", 0);
            g.Ngl = B("GA|NGL", true); g.Roads = B("GA|ROADS", true); g.Bubbles = B("GA|BUB", true); g.Spans = B("GA|SPANS", true); g.Clearance = B("GA|CLR", true);
            g.FromRight = B("GA|RIGHT", false); g.Rotation = D("GA|ROT", 0);
            var f = new FlSettings();
            f.SheetName = G("FL|NAME", f.SheetName);
            f.Found = V("FL|FOUND", f.Found); f.Piles = V("FL|PILES", f.Piles);
            f.SpotType = G("FL|SPOT", ""); f.CapFamily = G("FL|CAPFAM", ""); f.PileFamily = G("FL|PILEFAM", "");
            f.CapCorners = B("FL|CORNERS", true); f.CapDims = B("FL|DIMS", true); f.PileCentres = B("FL|CENTRES", true); f.Rotation = g.Rotation;
            string stamp = "";
            try { stamp = System.IO.File.GetLastWriteTimeUtc(excelPath).Ticks.ToString(CI); } catch { }
            g.Stamp = f.Stamp = stamp;
            string cur = BridgeStore.Current(doc);
            var st = new SheetsSettings
            {
                Excel = bx, Bridge = !string.IsNullOrEmpty(cur) ? cur : bx.BridgeName, TitleBlock = G("SHEETS|TB", ""),
                Scale = (int)D("SHEETS|SCALE", 50), SheetName = G("SHEETS|NAME", "Deck Sections Dimensional Details"), ViewTemplate = G("SHEETS|VT", VtDefault),
                Above = D("SHEETS|ABOVE", 1.5), Below = D("SHEETS|BELOW", 4.0), Extra = D("SHEETS|EXTRA", 1.0),
                Typical = B("SHEETS|TYP", true) ? new SecItem { Axis = "", Kind = SecKind.Typical, Name = "Typical Section" } : null,
                Ga = g, Fl = f, Stamp = stamp
            };
            for (int i = 0; i < ax.Count; i++)
            {
                string n = ax[i];
                bool abut = i == 0 || i == ax.Count - 1;
                var a = new AxisItem { Name = n, Abutment = abut };
                a.Secs.Add(new SecItem { Axis = n, Kind = SecKind.Diaphragm, Name = "Section at Diaphragm " + n });
                a.Secs.Add(new SecItem { Axis = n, Kind = SecKind.Support, Name = "Section at Support at " + (abut ? "Abutment " : "Pier ") + n });
                a.Secs.Add(new SecItem { Axis = n, Kind = SecKind.Side, Name = "Side View at " + n });
                st.Axes.Add(a);
            }
            return st;
        }

        // everything of the two pages is kept for the next time
        internal static void SaveGaFl(Dictionary<string, string> map, GaSettings g, FlSettings f)
        {
            var CI = CultureInfo.InvariantCulture;
            void V(string k, ViewPick p) { map[k + "|ON"] = p.On ? "1" : "0"; map[k + "|NAME"] = p.Name; map[k + "|VT"] = p.Template; map[k + "|SCALE"] = p.Scale.ToString(CI); }
            if (g != null)
            {
                map["GA|NAME"] = g.SheetName; map["GA|ROT"] = g.Rotation.ToString(CI); map["GA|RIGHT"] = g.FromRight ? "1" : "0";
                V("GA|PLAN", g.Plan); V("GA|PROF", g.Profile); V("GA|SECB", g.SecBearing); V("GA|SECM", g.SecMono); V("GA|TABLE", g.Table);
                map["GA|AXB"] = g.AxisBearing; map["GA|AXM"] = g.AxisMono; map["GA|FAM"] = g.UseFamilies ? "1" : "0";
                map["GA|BEAR"] = g.BearingSym; map["GA|PIER"] = g.PierSym; map["GA|CAP"] = g.CapSym; map["GA|FILL"] = g.Fill;
                map["GA|ABEAR"] = g.AbBearingSym; map["GA|ABUT"] = g.AbutSym; map["GA|APILE"] = g.AbPileSym;
                if (g.AbutAxes != null) map["GA|ABAXES"] = g.AbutAxes;
                if (g.BearAxes != null) map["GA|BRAXES"] = g.BearAxes;
                map["GA|PERAXIS"] = AxisFamsText(g.PerAxis); map["GA|CAPBELOW"] = g.CapBelow.ToString(CI);
                map["GA|PILED"] = g.PileDia.ToString(CI); map["GA|PILEN"] = g.PileCount.ToString(CI);
                map["GA|NGL"] = g.Ngl ? "1" : "0"; map["GA|ROADS"] = g.Roads ? "1" : "0"; map["GA|BUB"] = g.Bubbles ? "1" : "0"; map["GA|SPANS"] = g.Spans ? "1" : "0"; map["GA|CLR"] = g.Clearance ? "1" : "0";
            }
            if (f != null)
            {
                map["FL|NAME"] = f.SheetName;
                V("FL|FOUND", f.Found); V("FL|PILES", f.Piles);
                map["FL|SPOT"] = f.SpotType; map["FL|CAPFAM"] = f.CapFamily; map["FL|PILEFAM"] = f.PileFamily;
                map["FL|CORNERS"] = f.CapCorners ? "1" : "0"; map["FL|DIMS"] = f.CapDims ? "1" : "0"; map["FL|CENTRES"] = f.PileCentres ? "1" : "0";
            }
        }
    }

    // ================================================================ making the views and the sheets
    // errors of detail family instances (a size their family cannot take): those instances are deleted
    internal sealed class DropBadDetails : IFailuresPreprocessor
    {
        public readonly List<string> Dropped = new List<string>();
        public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
        {
            Document doc = fa.GetDocument();
            foreach (FailureMessageAccessor f in fa.GetFailureMessages())
            {
                if (f.GetSeverity() == FailureSeverity.Warning) { fa.DeleteWarning(f); continue; }
                var ids = f.GetFailingElementIds().Where(id => doc.GetElement(id) is FamilyInstance fi && fi.Category != null
                                                               && fi.Category.Id.Value == (long)BuiltInCategory.OST_DetailComponents).ToList();
                if (ids.Count == 0) continue;
                foreach (ElementId id in ids) if (doc.GetElement(id) is FamilyInstance fi) Dropped.Add(fi.Symbol.FamilyName);
                try { fa.DeleteElements(ids); } catch { }
            }
            return FailureProcessingResult.Continue;
        }
    }

    internal static class GaRun
    {
        private static double Ft(double m) => UnitUtils.ConvertToInternalUnits(m, UnitTypeId.Meters);
        private static double M(double ft) => UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Meters);
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        // ---------------------------------------------------------------- Create / Update of a page
        internal static string Specs(Document doc, string page, string title, string prefix, string bridge, FamilySymbol tb, string sheetName,
                                     List<ViewSpec> specs, bool update, Dictionary<string, string> map, StringBuilder log, bool oneSheet = false)
        {
            int kept = 0, remade = 0, added = 0, dropped;
            using (var t = new Transaction(doc, "AB Bridges - " + title))
            {
                t.Start();
                // a detail family that cannot be made at its size is taken away (with a note) instead of stopping the page
                var drop = new DropBadDetails();
                FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(drop); t.SetFailureHandlingOptions(fho);
                var k = new SheetKeep(doc, map, page, bridge, update);
                var fresh = new List<(ViewSpec sp, View v)>();
                foreach (ViewSpec sp in specs)
                {
                    if (k.Keep(sp)) { kept++; continue; }
                    var at = k.Update ? k.Take(sp.Key) : null;
                    View v = null;
                    try { v = sp.Make(); } catch (Exception ex) { log.AppendLine(sp.Key + ": " + ex.Message); }
                    if (v == null) continue;
                    k.Now[sp.Key] = (v.Id, sp.Sig);
                    doc.Regenerate();
                    if (at.HasValue && doc.GetElement(at.Value.sheet) is ViewSheet sh0 && Viewport.CanAddViewToSheet(doc, sh0.Id, v.Id))
                    { Viewport.Create(doc, sh0.Id, v.Id, at.Value.centre); remade++; }
                    else fresh.Add((sp, v));
                }
                dropped = k.DropRest();
                doc.Regenerate();
                var rows = fresh.GroupBy(x => x.sp.Row).OrderBy(gr => gr.Key).Select(gr => gr.Select(x => x.v).ToList()).ToList();
                added = fresh.Count;
                if (oneSheet && fresh.Count > 0 && k.Sheets.Count > 0)
                {
                    // one sheet: a view without its old place - the whole sheet is laid out again, every view on the first sheet
                    foreach (ViewSheet sh in k.Sheets)
                        foreach (ElementId vpId in sh.GetAllViewports().ToList()) { try { doc.Delete(vpId); } catch { } }
                    foreach (ViewSheet sh in k.Sheets.Skip(1).ToList()) { try { doc.Delete(sh.Id); } catch { } }
                    k.Sheets = k.Sheets.Take(1).ToList();
                    doc.Regenerate();
                    rows = specs.Where(sp => k.Now.ContainsKey(sp.Key)).GroupBy(sp => sp.Row).OrderBy(gr => gr.Key)
                                .Select(gr => gr.Select(sp => doc.GetElement(k.Now[sp.Key].id) as View).Where(x => x != null).ToList()).ToList();
                }
                if (rows.Count > 0 || k.Sheets.Count == 0) k.Sheets = PlaceRows(doc, tb, sheetName, prefix, bridge, rows, log, k.Sheets, oneSheet);
                k.Save(map, sheetName);
                AbStore.Save(doc, map);
                t.Commit();
                if (drop.Dropped.Count > 0) log.AppendLine("Detail families taken away (they could not be made at their size): " + string.Join(", ", drop.Dropped.Distinct()));
                string what = k.Update
                    ? $"{title} updated: {kept} view(s) kept, {remade} made again, {added} added, {dropped} taken away; {k.Sheets.Count} sheet(s)."
                    : $"{title} created: {added} view(s) on {k.Sheets.Count} sheet(s).";
                log.Insert(0, what + "\n");
            }
            return log.ToString();
        }

        private static string Sig(params object[] parts) => string.Join("|", parts.Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)));
        private static string Sig(ViewPick v) => Sig(v.Name, v.Template, v.Scale);

        // ---------------------------------------------------------------- General Arrangement
        public static string RunGa(Document doc, BridgeExcel bx, string bridge, FamilySymbol tb, GaSettings g, Dictionary<string, string> map, bool update)
        {
            var log = new StringBuilder();
            Func<double, double, double, XYZ> P = SheetsRun.Mapper(doc, bx, log, out ElementId deckId);
            List<StationRow> rows = bx.Stations.Values.Where(r => r.HasPoints).OrderBy(r => r.No).ToList();
            if (rows.Count < 2) return "General Arrangement: the Excel has no stations.";
            var specs = new List<ViewSpec>();
            if (g.Plan.On) specs.Add(new ViewSpec { Key = "PLAN", Row = 0, Sig = Sig(Sig(g.Plan), g.Rotation, g.Stamp), Make = () => MakePlan(doc, rows, P, g.Plan, g.Rotation, log) });
            if (g.Profile.On) specs.Add(new ViewSpec { Key = "PROFILE", Row = 1,
                Sig = Sig(Sig(g.Profile), g.FromRight, g.UseFamilies, g.BearingSym, g.PierSym, g.CapSym, g.AbBearingSym, g.AbutSym, g.AbPileSym, g.AbutAxes, g.BearAxes, g.Fill, g.CapBelow, g.PileDia, g.PileCount, "hollow3", g.Ngl, g.Roads, g.Bubbles, g.Spans, g.Clearance,
                          string.Join(";", g.PerAxis.Select(x => x.Axis + x.Bearing + x.BearingSym + x.PierSym + x.CapSym)), g.Stamp),
                Make = () => MakeProfile(doc, bx, g, log) });
            if (g.SecBearing.On) specs.Add(new ViewSpec { Key = "SECB", Row = 2, Sig = Sig(Sig(g.SecBearing), g.AxisBearing, g.Stamp), Make = () => MakeAxisSection(doc, bx, rows, P, g.AxisBearing, g.SecBearing, log) });
            if (g.SecMono.On) specs.Add(new ViewSpec { Key = "SECM", Row = 2, Sig = Sig(Sig(g.SecMono), g.AxisMono, g.Stamp), Make = () => MakeAxisSection(doc, bx, rows, P, g.AxisMono, g.SecMono, log) });
            if (g.Table.On) specs.Add(new ViewSpec { Key = "TABLE", Row = 2, Sig = Sig(g.Table.Name, g.FromRight, g.Stamp), Make = () => MakeTable(doc, bx, g.Table, g.FromRight, log) });
            return Specs(doc, "GA", "General Arrangement", "AB-GA", bridge, tb, g.SheetName, specs, update, map, log, oneSheet: true);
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

        // the plan: the crop around the points (+ margin) in the frame turned by the rotation, then the crop region is
        // turned by it (the view shows turned on the sheet; coordinates and north do not change)
        private static ViewPlan NewPlan(Document doc, string name, int scale, string template, List<XYZ> pts, double margin, double rotDeg, double zLow, double zHigh, StringBuilder log)
        {
            double a = rotDeg * Math.PI / 180;
            XYZ c = new XYZ((pts.Min(p => p.X) + pts.Max(p => p.X)) / 2, (pts.Min(p => p.Y) + pts.Max(p => p.Y)) / 2, 0);
            double ca = Math.Cos(-a), sa = Math.Sin(-a);
            var loc = pts.Select(p => new XYZ((p.X - c.X) * ca - (p.Y - c.Y) * sa, (p.X - c.X) * sa + (p.Y - c.Y) * ca, 0)).ToList();
            XYZ min = c + new XYZ(loc.Min(p => p.X) - margin, loc.Min(p => p.Y) - margin, 0);
            XYZ max = c + new XYZ(loc.Max(p => p.X) + margin, loc.Max(p => p.Y) + margin, 0);
            ViewPlan v = NewPlanBox(doc, name, scale, template, min, max, zLow, zHigh, log);
            if (Math.Abs(a) > 1e-6) RotateCrop(doc, v, c, a, log);
            return v;
        }

        private static void RotateCrop(Document doc, View v, XYZ c, double a, StringBuilder log)
        {
            try
            {
                // the crop region element: a "Viewers" element of the view's name, next to the view's id
                v.CropBoxVisible = true; doc.Regenerate();
                ElementId crop = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType()
                    .Where(e => e.Name == v.Name && e.Id != v.Id).OrderBy(e => Math.Abs(e.Id.Value - v.Id.Value)).Select(e => e.Id).FirstOrDefault();
                if (crop == null)
                {
                    // else: what shows in the view only while the crop is visible
                    var on = new FilteredElementCollector(doc, v.Id).ToElementIds().ToList();
                    v.CropBoxVisible = false; doc.Regenerate();
                    var off = new HashSet<ElementId>(new FilteredElementCollector(doc, v.Id).ToElementIds());
                    crop = on.FirstOrDefault(i => !off.Contains(i));
                }
                if (crop == null) { log.AppendLine(v.Name + ": the crop region was not found - the view is not turned."); return; }
                ElementTransformUtils.RotateElement(doc, crop, Line.CreateBound(c, c + XYZ.BasisZ), a);
                v.CropBoxVisible = false;
            }
            catch (Exception ex) { log.AppendLine(v.Name + ": the view was not turned (" + ex.Message + ")"); }
        }

        private static ViewPlan NewPlanBox(Document doc, string name, int scale, string template, XYZ min, XYZ max, double zLow, double zHigh, StringBuilder log)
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

        private static View MakePlan(Document doc, List<StationRow> rows, Func<double, double, double, XYZ> P, ViewPick vp, double rot, StringBuilder log)
        {
            var pts = rows.SelectMany(r => new[] { P(r.LX, r.LY, r.LZ), P(r.RX, r.RY, r.RZ) }).ToList();
            return NewPlan(doc, vp.Name, vp.Scale, vp.Template, pts, Ft(10), rot, pts.Min(p => p.Z) - Ft(15), pts.Max(p => p.Z), log);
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
            double sgn = g.FromRight ? -1 : 1;                                 // from the right: the chainage grows to the left
            double zRef = Math.Floor(pr.Where(p => !double.IsNaN(p.Fgl)).Select(p => p.Fgl).DefaultIfEmpty(pr.Min(p => p.Pgl)).Min()) - 10;
            XYZ Q(double sta, double z) => new XYZ(sgn * Ft(sta - sta0), Ft(z - zRef), 0);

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
            List<XYZ> Clean(List<XYZ> poly)
            {
                var pts = new List<XYZ>();
                foreach (XYZ q in poly) if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(q) > 1e-4) pts.Add(q);
                if (pts.Count > 2 && pts[0].DistanceTo(pts[pts.Count - 1]) < 1e-4) pts.RemoveAt(pts.Count - 1);
                return pts;
            }
            // a filled region; the holes (the voids of the box) are left empty inside it
            void Region(List<XYZ> poly, List<List<XYZ>> holes = null)
            {
                var loops = new List<List<XYZ>> { Clean(poly) }.Concat((holes ?? new List<List<XYZ>>()).Select(Clean)).Where(l => l.Count >= 3).ToList();
                if (loops.Count == 0 || Clean(poly).Count < 3) return;
                void Lines() { foreach (var l in loops) for (int i = 0; i < l.Count; i++) Ln(l[i], l[(i + 1) % l.Count]); }
                var cl = loops.Select(l => { var c = new CurveLoop(); for (int i = 0; i < l.Count; i++) c.Append(Line.CreateBound(l[i], l[(i + 1) % l.Count])); return c; }).ToList();
                try { if (fill != null) FilledRegion.Create(doc, fill.Id, v.Id, cl); else Lines(); }
                catch (Exception ex)
                {
                    // the holes may not fit (a crossing): the region without them, the voids as lines
                    try { if (fill != null) FilledRegion.Create(doc, fill.Id, v.Id, new List<CurveLoop> { cl[0] }); for (int k = 1; k < loops.Count; k++) for (int i = 0; i < loops[k].Count; i++) Ln(loops[k][i], loops[k][(i + 1) % loops[k].Count]); }
                    catch { log.AppendLine(g.Profile.Name + ": a filled region was not made (" + ex.Message + ")"); Lines(); }
                }
            }

            // the deck
            // the deck without the corbels (no deck over the corbels), then each corbel: from the diaphragm face (its
            // next deck station) out to the corbel station, the PGL on top and a straight sloped soffit - the larger depth
            // at the diaphragm, the smaller outside ("at start" / "at end" of the corbel family in the Parameters sheet;
            // else 0.40 / 0.30 m at an abutment, 1.05 / 0.75 m elsewhere)
            bool IsCorbel(ProfileRow p) => p.Type.Equals("Corbel", StringComparison.OrdinalIgnoreCase);
            var all = pr.Where(p => !double.IsNaN(p.Pgl)).ToList();
            var deck = all.Where(p => !IsCorbel(p)).ToList();
            if (deck.Count < 2) deck = all;
            // the box is hollow: its voids (Tts under the top, Tbs over the soffit, stopped at the diaphragms) are holes
            List<List<XYZ>> voids = Voids(bx, deck, depth, Q, g.Profile.Name, log);
            Region(deck.Select(p => Q(p.Sta, p.Pgl)).Concat(Enumerable.Reverse(deck).Select(p => Q(p.Sta, Soffit(p)))).ToList(), voids);
            foreach (ProfileRow c in all.Where(IsCorbel))
            {
                ProfileRow d = deck.Where(x => !IsCorbel(x)).OrderBy(x => Math.Abs(x.Sta - c.Sta)).FirstOrDefault();
                if (d == null || Math.Abs(d.Sta - c.Sta) < 1e-4) continue;
                bool atEnd = c == all[0] || c == all[all.Count - 1];
                double v1 = double.NaN, v2 = double.NaN;
                foreach (string n in new[] { "at start", "At_Start", "at_start", "AtStart", "At Start" }) { if (!double.IsNaN(v1)) break; v1 = bx.ParamAt(c.No, n); }
                foreach (string n in new[] { "at end", "At_End", "at_end", "AtEnd", "At End" }) { if (!double.IsNaN(v2)) break; v2 = bx.ParamAt(c.No, n); }
                double big, small;
                if (!double.IsNaN(v1) && !double.IsNaN(v2)) { big = Math.Max(v1, v2); small = Math.Min(v1, v2); }
                else { big = atEnd ? 0.40 : 1.05; small = atEnd ? 0.30 : 0.75; }
                Region(new List<XYZ> { Q(d.Sta, d.Pgl), Q(c.Sta, c.Pgl), Q(c.Sta, c.Pgl - small), Q(d.Sta, d.Pgl - big) });
            }

            // the ground (FGL)
            if (g.Ngl)
            {
                var gr = pr.Where(p => !double.IsNaN(p.Fgl)).ToList();
                for (int i = 0; i + 1 < gr.Count; i++) Ln(Q(gr[i].Sta, gr[i].Fgl), Q(gr[i + 1].Sta, gr[i + 1].Fgl));
            }

            List<ProfileRow> axes = pr.Where(p => p.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase)).ToList();

            // the abutments: the axes checked as abutments (none checked yet: the first and the last axis)
            bool IsAbut(ProfileRow a) => g.AbutAxes != null
                ? g.AbutAxes.Split(',').Any(x => x.Trim().Equals(a.Remark.Trim(), StringComparison.OrdinalIgnoreCase))
                : a == axes[0] || a == axes[axes.Count - 1];

            // under every axis: bearing, pier, pile cap
            foreach (ProfileRow a in axes)
            {
                AxisFam over = g.PerAxis.FirstOrDefault(x => x.Axis.Equals(a.Remark, StringComparison.OrdinalIgnoreCase));
                bool bearing = (over?.Bearing ?? true)
                               && (g.BearAxes == null || g.BearAxes.Split(',').Any(x => x.Trim().Equals(a.Remark.Trim(), StringComparison.OrdinalIgnoreCase)));
                string bs = !string.IsNullOrEmpty(over?.BearingSym) ? over.BearingSym : g.BearingSym;
                string ps = !string.IsNullOrEmpty(over?.PierSym) ? over.PierSym : g.PierSym;
                string cs = !string.IsNullOrEmpty(over?.CapSym) ? over.CapSym : g.CapSym;
                double sof = Soffit(a), fgl = double.IsNaN(a.Fgl) ? sof - 8 : a.Fgl, capTop = fgl - g.CapBelow;
                bool abut = IsAbut(a);                                          // an abutment: bearing, abutment, piles
                try
                {
                    if (g.UseFamilies && abut)
                    {
                        string abs = !string.IsNullOrEmpty(over?.BearingSym) ? over.BearingSym : g.AbBearingSym;
                        // the AB abutment: its nib 5 cm out of the deck end, the backwall on the outer side (mirrored at the end)
                        bool atStart = axes.IndexOf(a) < axes.Count / 2.0;
                        double outward = atStart ? -1 : 1;
                        double deckEnd = atStart ? all.First().Sta : all.Last().Sta;
                        var pile = Families(doc, v, a, Q, sof, capTop, bearing ? abs : "", g.AbutSym, g.AbPileSym, log, abutment: true,
                                            nibSta: deckEnd + outward * 0.05, mirror: outward * sgn > 0,
                                            deckTop: (atStart ? all.First() : all.Last()).Pgl, slope: EndSlope(all, atStart));
                        if (pile != null)
                        {
                            // the diameter of the window (the project can have an empty "D" of its own: the one with a value is the family's)
                            Parameter pd = pile.GetParameters("D").FirstOrDefault(x => x.StorageType == StorageType.Double && x.HasValue && !x.IsReadOnly && x.AsDouble() > 0);
                            if (pd != null && g.PileDia > 0.05) { pd.Set(Ft(g.PileDia)); doc.Regenerate(); }
                        }
                        if (pile != null) PileNote(doc, v, pile, g, Q, a.Sta, (axes.IndexOf(a) < axes.Count / 2.0 ? -1 : 1) * (int)sgn, paper, tt, log);
                    }
                    else if (g.UseFamilies)
                    {
                        var cap = Families(doc, v, a, Q, sof, capTop, bearing ? bs : "", ps, cs, log);
                        if (cap != null) CapNote(doc, v, cap, Q, a.Sta, capTop, paper, tt, log);
                    }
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

            // the deck depth at every pier: a vertical dimension next to the axis
            for (int i = 0; i < axes.Count; i++)
            {
                ProfileRow a = axes[i];
                if (IsAbut(a)) continue;
                if (double.IsNaN(a.Pgl)) continue;
                XYZ hi = Q(a.Sta, a.Pgl) + new XYZ(-sgn * paper(4), 0, 0), lo = Q(a.Sta, Soffit(a)) + new XYZ(-sgn * paper(4), 0, 0);
                Ln(hi, lo);
                foreach (XYZ e in new[] { hi, lo })
                {
                    Ln(e + new XYZ(-paper(1.5), 0, 0), e + new XYZ(paper(1.5), 0, 0));
                    Ln(e + new XYZ(-paper(1), -paper(1), 0), e + new XYZ(paper(1), paper(1), 0));
                }
                if (tt != null)
                    try { TextNote.Create(doc, v.Id, (hi + lo) / 2 + new XYZ(-sgn * paper(2), 0, 0), depth[a.No].ToString("0.000", CI),
                              new TextNoteOptions(tt.Id) { HorizontalAlignment = HorizontalTextAlignment.Center, Rotation = Math.PI / 2 }); } catch { }
            }

            // the FGL mark: a triangle on the ground in the middle of the last span, "FGL" over it
            if (g.Ngl && axes.Count > 1)
            {
                double sm = (axes[axes.Count - 2].Sta + axes[axes.Count - 1].Sta) / 2;
                var gr = pr.Where(p => !double.IsNaN(p.Fgl)).ToList();
                ProfileRow near = gr.OrderBy(p => Math.Abs(p.Sta - sm)).FirstOrDefault();
                if (near != null)
                {
                    XYZ t0 = Q(near.Sta, near.Fgl), d = new XYZ(paper(1.6), paper(2.4), 0);
                    Ln(t0, t0 + new XYZ(-d.X, d.Y, 0)); Ln(t0, t0 + d); Ln(t0 + new XYZ(-d.X, d.Y, 0), t0 + d);
                    Tx(t0 + new XYZ(0, paper(6), 0), "FGL");
                    for (int k = -2; k <= 2; k++) Ln(t0 + new XYZ(paper(1.5 * k), 0, 0), t0 + new XYZ(paper(1.5 * k - 1.2), -paper(1.2), 0));
                }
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
                    XYZ c = Q(a.Sta, top) + new XYZ(0, paper(44) + r, 0);
                    Ln(Q(a.Sta, Soffit(a)), c - new XYZ(0, r, 0));
                    try { doc.Create.NewDetailCurve(v, Arc.Create(c, r, 0, 2 * Math.PI - 1e-6, XYZ.BasisX, XYZ.BasisY)); } catch { }
                    Tx(c + new XYZ(0, paper(1.5), 0), a.Remark);
                }
            if (g.Spans && axes.Count > 1)
            {
                double yS = Ft(top - zRef) + paper(14), yT = Ft(top - zRef) + paper(30);
                double total = 0;
                for (int i = 0; i + 1 < axes.Count; i++)
                {
                    double len = i < bx.SpanLengths.Count ? bx.SpanLengths[i].length : axes[i + 1].Sta - axes[i].Sta;
                    total += len;
                    XYZ a = new XYZ(Q(axes[i].Sta, 0).X, yS, 0), b = new XYZ(Q(axes[i + 1].Sta, 0).X, yS, 0);
                    Dim(a, b, len.ToString("0.000", CI), "SPAN " + (i + 1));
                }
                Dim(new XYZ(Q(axes[0].Sta, 0).X, yT, 0), new XYZ(Q(axes[axes.Count - 1].Sta, 0).X, yT, 0), total.ToString("0.000", CI), "MEASURED ALONG C/L OF BRIDGE");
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

        // the inside of the box in the profile: a line Tts under the top and a line Tbs over the soffit (both follow the
        // stations), stopped at the diaphragms (from the "<axis> Before" to the "<axis> After" station), where the deck is solid
        private static List<List<XYZ>> Voids(BridgeExcel bx, List<ProfileRow> deck, Dictionary<int, double> depth, Func<double, double, XYZ> Q,
                                             string view, StringBuilder log)
        {
            var res = new List<List<XYZ>>();
            if (deck.Count < 2) return res;
            var tts = deck.Select(p => bx.ParamAt(p.No, "Tts")).ToList();
            var tbs = deck.Select(p => bx.ParamAt(p.No, "Tbs")).ToList();
            if (tts.All(double.IsNaN) || tbs.All(double.IsNaN)) { log.AppendLine(view + ": no \"Tts\" / \"Tbs\" in the Parameters sheet - the inside of the deck is not drawn."); return res; }
            void Fill(List<double> l) { double run = l.First(x => !double.IsNaN(x)); for (int i = 0; i < l.Count; i++) { if (double.IsNaN(l[i])) l[i] = run; else run = l[i]; } }
            Fill(tts); Fill(tbs);
            double At(double sta, Func<int, double> f)
            {
                if (sta <= deck[0].Sta) return f(0);
                for (int i = 0; i + 1 < deck.Count; i++)
                    if (sta <= deck[i + 1].Sta)
                    {
                        double k = (sta - deck[i].Sta) / Math.Max(1e-9, deck[i + 1].Sta - deck[i].Sta);
                        return f(i) + (f(i + 1) - f(i)) * k;
                    }
                return f(deck.Count - 1);
            }
            double Top(double s) => At(s, i => deck[i].Pgl - tts[i]);
            double Bot(double s) => At(s, i => deck[i].Pgl - depth[deck[i].No] + tbs[i]);

            // the diaphragms: "<axis> Before" .. "<axis> After" of the Super Structure stations
            var st = bx.Stations.Values.Where(r => !double.IsNaN(r.Sta) && !string.IsNullOrWhiteSpace(r.Remark)).ToList();
            var dia = new List<(double a, double b)>();
            foreach (var bf in st.Where(r => r.Remark.Trim().EndsWith(" Before", StringComparison.OrdinalIgnoreCase)))
            {
                string ax = bf.Remark.Trim().Substring(0, bf.Remark.Trim().Length - " Before".Length);
                StationRow af = st.FirstOrDefault(r => r.Remark.Trim().Equals(ax + " After", StringComparison.OrdinalIgnoreCase));
                if (af != null) dia.Add((Math.Min(bf.Sta, af.Sta), Math.Max(bf.Sta, af.Sta)));
            }
            double s0 = deck[0].Sta, s1 = deck[deck.Count - 1].Sta;
            // the deck ends are solid up to the first / from the last diaphragm face too
            var cuts = new SortedSet<double>(deck.Select(p => p.Sta));
            foreach (var d in dia) { if (d.a > s0 && d.a < s1) cuts.Add(d.a); if (d.b > s0 && d.b < s1) cuts.Add(d.b); }
            bool Solid(double s) => dia.Any(d => s > d.a - 1e-6 && s < d.b + 1e-6);
            var xs = cuts.ToList();
            // segs of hollow segments between solid parts: each seg is one void (top inner line, then bottom back)
            List<double> seg = null;
            void Close()
            {
                if (seg == null || seg.Count < 2) { seg = null; return; }
                res.Add(seg.Select(x => Q(x, Top(x))).Concat(Enumerable.Reverse(seg).Select(x => Q(x, Bot(x)))).ToList());
                seg = null;
            }
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                double a = xs[i], b = xs[i + 1];
                if (Solid((a + b) / 2)) { Close(); continue; }
                if (seg == null) seg = new List<double> { a };
                seg.Add(b);
            }
            Close();
            return res;
        }

        private static List<XYZ> Box(Func<double, double, XYZ> Q, double sta, double w, double z0, double z1) =>
            new List<XYZ> { Q(sta - w / 2, z0), Q(sta + w / 2, z0), Q(sta + w / 2, z1), Q(sta - w / 2, z1) };

        // the slope of the road at an end of the deck, going away from the deck (- = falling), measured over about 5 m
        private static double EndSlope(List<ProfileRow> all, bool atStart)
        {
            ProfileRow e = atStart ? all.First() : all.Last();
            ProfileRow i = (atStart ? all : Enumerable.Reverse(all)).FirstOrDefault(p => Math.Abs(p.Sta - e.Sta) >= 5 && !double.IsNaN(p.Pgl));
            return i == null || double.IsNaN(e.Pgl) ? double.NaN : (e.Pgl - i.Pgl) / Math.Abs(e.Sta - i.Sta);
        }

        // the detail families under an axis: each placed by its insertion point at its top centre - the bearing under
        // the soffit, the pier under the bearing (its "Height" / "H" / "Length" set to reach the pile cap), the pile cap
        private static FamilyInstance Families(Document doc, View v, ProfileRow a, Func<double, double, XYZ> Q, double soffit, double capTop, string bs, string ps, string cs, StringBuilder log, bool abutment = false,
                                               double nibSta = double.NaN, bool mirror = false, double deckTop = double.NaN, double slope = double.NaN)
        {
            FamilySymbol Sym(string n)
            {
                if (string.IsNullOrEmpty(n)) return null;
                FamilySymbol s = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DetailComponents).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                    .FirstOrDefault(x => x.FamilyName + " : " + x.Name == n);
                if (s != null && !s.IsActive) { s.Activate(); doc.Regenerate(); }
                return s;
            }
            // each family is moved so its top sits where it must (whatever its insertion point): the bearing on the
            // soffit, the pier under the bearing ("L" set down to the pile cap), the pile cap at its level
            BoundingBoxXYZ BBox(Element e) { doc.Regenerate(); return e.get_BoundingBox(v); }
            // the top and bottom faces of a family: its horizontal lines (a centre line runs past the faces, so the box
            // of the family is not used when there are any)
            (double lo, double hi)? Faces(Element e)
            {
                BoundingBoxXYZ bb = BBox(e);
                double lo = double.MaxValue, hi = double.MinValue;
                void Walk(GeometryElement ge)
                {
                    if (ge == null) return;
                    foreach (GeometryObject go in ge)
                    {
                        if (go is GeometryInstance gi) Walk(gi.GetInstanceGeometry());
                        else if (go is Line ln) Add(ln);
                        else if (go is Solid so) foreach (Edge ed in so.Edges) if (ed.AsCurve() is Line el) Add(el);
                    }
                }
                void Add(Line ln)
                {
                    if (!ln.IsBound || Math.Abs(ln.Direction.Y) > 1e-6 || ln.Length < Ft(0.05)) return;
                    double yy = ln.GetEndPoint(0).Y; lo = Math.Min(lo, yy); hi = Math.Max(hi, yy);
                }
                try { Walk(e.get_Geometry(new Options { View = v })); } catch { }
                if (hi - lo > Ft(0.01)) return (lo, hi);
                return bb == null ? ((double, double)?)null : (bb.Min.Y, bb.Max.Y);
            }
            void TopAt(Element e, double yTop)
            {
                var fc = Faces(e);
                if (fc == null) return;
                double dy = yTop - fc.Value.hi;
                if (Math.Abs(dy) > 1e-6) ElementTransformUtils.MoveElement(doc, e.Id, new XYZ(0, dy, 0));
            }
            // the length of the pier: set in a sub-transaction and checked - a length the family cannot take is
            // given up (the family keeps its own) instead of stopping the whole page
            void SetH(Element e, double h)
            {
                foreach (string n in new[] { "L", "Height", "H", "Length", "Pier Height", "Pier_Height" })
                {
                    Parameter p = e.LookupParameter(n);
                    if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double) continue;
                    double old = p.AsDouble();
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        bool ok = false;
                        try
                        {
                            p.Set(Ft(h));
                            doc.Regenerate();
                            BoundingBoxXYZ bb = e.get_BoundingBox(v);
                            ok = bb != null && bb.Max.Y - bb.Min.Y > Ft(0.05);
                        }
                        catch { ok = false; }
                        if (ok) { st.Commit(); return; }
                        st.RollBack();
                    }
                    log.AppendLine($"{a.Remark}: the pier family did not take {n} = {h:0.000} m - its own length ({M(old):0.000} m) is kept.");
                    return;
                }
                log.AppendLine($"{a.Remark}: the pier family has no L / Height parameter - its own height is kept.");
            }
            double y = Q(a.Sta, soffit).Y, yCap = Q(a.Sta, capTop).Y;
            FamilySymbol b = Sym(bs), p0 = Sym(ps), c = Sym(cs);
            if (b != null)
            {
                FamilyInstance fb = doc.Create.NewFamilyInstance(Q(a.Sta, soffit), b, v);
                TopAt(fb, y);
                var faces = Faces(fb);
                if (faces != null) y = faces.Value.lo;
            }
            if (abutment)
            {
                // the abutment under the bearing at its own size, the piles under the abutment at their own length
                double xPile = Q(a.Sta, 0).X;
                if (p0 != null)
                {
                    XYZ at = new XYZ(Q(a.Sta, 0).X, y, 0);
                    FamilyInstance fa = doc.Create.NewFamilyInstance(at, p0, v);
                    Parameter hp = fa.LookupParameter("Height_Profile");
                    if (hp != null && !double.IsNaN(nibSta))
                    {
                        // AB-Abutment Detail: its origin (the top of the nib) at the deck end, the bearing on its seat
                        double Pv(string n, double d) { Parameter q = fa.LookupParameter(n); return q != null && q.StorageType == StorageType.Double ? q.AsDouble() : Ft(d); }
                        // the backwall up to the top of the deck, the approach slab along the road
                        double yTop = double.IsNaN(deckTop) ? double.NaN : Q(nibSta, deckTop).Y;
                        if (yTop - y > Ft(1.3) && yTop - y < Ft(8)) hp.Set(yTop - y);
                        Parameter asl = fa.LookupParameter("Approach Slope");
                        if (asl != null && !asl.IsReadOnly && Math.Abs(slope) < 0.12) asl.Set(slope);
                        // the MSE wall down to 30 cm under the ground
                        Parameter mh = fa.LookupParameter("MSE_Height");
                        double wall = double.IsNaN(a.Fgl) ? double.NaN : y - Q(a.Sta, a.Fgl - 0.3).Y;
                        if (mh != null && !mh.IsReadOnly && wall > Ft(2.3) && wall < Ft(25)) mh.Set(wall);
                        doc.Regenerate();
                        XYZ o = new XYZ(Q(nibSta, 0).X, y + hp.AsDouble(), 0);
                        ElementTransformUtils.MoveElement(doc, fa.Id, o - at);
                        if (mirror) ElementTransformUtils.MirrorElements(doc, new List<ElementId> { fa.Id }, Plane.CreateByNormalAndOrigin(XYZ.BasisX, o), false);
                        y -= Pv("Depth", 1.5) - Ft(0.15);                // the pile under the bearing, 15 cm into the abutment
                    }
                    else
                    {
                        TopAt(fa, y);
                        BoundingBoxXYZ ab = BBox(fa);
                        if (ab != null) y = ab.Min.Y;
                    }
                }
                if (c == null) return null;
                FamilyInstance fpl = doc.Create.NewFamilyInstance(new XYZ(xPile, y, 0), c, v);
                // the pile ends 0.5 m under the ground (NGL)
                Parameter pl = fpl.LookupParameter("L");
                double len = double.IsNaN(a.Fgl) ? double.NaN : y - Q(a.Sta, a.Fgl - 0.5).Y;
                if (pl != null && !pl.IsReadOnly && len > Ft(0.5)) { pl.Set(len); doc.Regenerate(); }
                TopAt(fpl, y);
                return fpl;
            }
            if (p0 != null)
            {
                FamilyInstance fp = doc.Create.NewFamilyInstance(new XYZ(Q(a.Sta, 0).X, y, 0), p0, v);
                SetH(fp, Math.Min(60, Math.Max(1.0, M(y - yCap))));
                TopAt(fp, y);
            }
            if (c == null) return null;
            FamilyInstance fc = doc.Create.NewFamilyInstance(Q(a.Sta, capTop), c, v);
            TopAt(fc, yCap);
            return fc;
        }

        // the note of a pile cap, with a leader to its side: "PILECAP SIZE (W x L x H m)" / "WITH D(dia) - N PILES",
        // from the pile cap family (Width / Length / Height / Piles_Diameter / Piles_Number) - its defaults until the
        // Parameters sheet gives the values
        // the note of the abutment piles, with a leader: "ABUTMENT PILES" / "D(dia) - N PILES" from the pile family
        // (D / Piles_Diameter, Piles_Number / N); on the outer side of the abutment
        private static void PileNote(Document doc, View v, FamilyInstance pile, GaSettings g, Func<double, double, XYZ> Q, double sta, int side,
                                     Func<double, double> paper, TextNoteType tt, StringBuilder log)
        {
            if (tt == null) return;
            double P(params string[] names)
            {
                foreach (string n in names)
                {
                    Parameter p = pile.LookupParameter(n) ?? pile.Symbol.LookupParameter(n);
                    if (p == null || !p.HasValue) continue;
                    if (p.StorageType == StorageType.Double) return p.Definition.GetDataType() == SpecTypeId.Length ? M(p.AsDouble()) : p.AsDouble();
                    if (p.StorageType == StorageType.Integer) return p.AsInteger();
                }
                return double.NaN;
            }
            double d = P("D", "Piles_Diameter", "Pile_Diameter"), n = g.PileCount > 0 ? g.PileCount : P("Piles_Number", "Pile_Number", "N");
            if (g.PileDia > 0.05 && pile.GetParameters("D").Any(x => x.StorageType == StorageType.Double && x.HasValue && x.AsDouble() > 0)) d = g.PileDia;
            string txt = $"ABUTMENT PILES\n{(double.IsNaN(d) ? "?" : (d * 1000).ToString("0", CI))}\u00D8 - {(double.IsNaN(n) ? "?" : n.ToString("0", CI))} PILES";
            doc.Regenerate();
            BoundingBoxXYZ bb = pile.get_BoundingBox(v);
            if (bb == null) return;
            double yn = bb.Min.Y + Ft(0.25);                                                    // the part under the ground
            XYZ at = new XYZ(side < 0 ? bb.Min.X : bb.Max.X, Math.Min(yn, (bb.Min.Y + bb.Max.Y) / 2), 0);
            try
            {
                var tn = TextNote.Create(doc, v.Id, at + new XYZ(side * paper(14), -paper(6), 0), txt,
                                         new TextNoteOptions(tt.Id) { HorizontalAlignment = side < 0 ? HorizontalTextAlignment.Right : HorizontalTextAlignment.Left });
                Leader ld = tn.AddLeader(side < 0 ? TextNoteLeaderTypes.TNLT_STRAIGHT_R : TextNoteLeaderTypes.TNLT_STRAIGHT_L);
                ld.End = at;
            }
            catch (Exception ex) { log.AppendLine("Abutment piles note not made (" + ex.Message + ")"); }
        }

        private static void CapNote(Document doc, View v, FamilyInstance cap, Func<double, double, XYZ> Q, double sta, double capTop,
                                    Func<double, double> paper, TextNoteType tt, StringBuilder log)
        {
            if (tt == null) return;
            double P(params string[] names)
            {
                foreach (string n in names)
                {
                    Parameter p = cap.LookupParameter(n) ?? cap.Symbol.LookupParameter(n);
                    if (p == null || !p.HasValue) continue;
                    if (p.StorageType == StorageType.Double) return p.Definition.GetDataType() == SpecTypeId.Length ? M(p.AsDouble()) : p.AsDouble();
                    if (p.StorageType == StorageType.Integer) return p.AsInteger();
                }
                return double.NaN;
            }
            double w = P("Width"), l = P("Length"), h = P("Height"), d = P("Piles_Diameter", "Pile_Diameter"), n = P("Piles_Number", "Pile_Number");
            string F(double x) => double.IsNaN(x) ? "?" : x.ToString("0.00", CI);
            string txt = $"PILECAP SIZE ({F(w)}x{F(l)}x{F(h)}m)\nWITH {(double.IsNaN(d) ? "?" : d.ToString("0.000", CI))}\u00D8 - {(double.IsNaN(n) ? "?" : n.ToString("0", CI))} PILES";
            double half = double.IsNaN(w) ? 2.0 : w / 2, hh = double.IsNaN(h) ? 2.0 : h;
            XYZ edge = Q(sta + half, capTop - hh / 2);
            try
            {
                var tn = TextNote.Create(doc, v.Id, edge + new XYZ(paper(12), -paper(4), 0), txt,
                                         new TextNoteOptions(tt.Id) { HorizontalAlignment = HorizontalTextAlignment.Left });
                Leader ld = tn.AddLeader(TextNoteLeaderTypes.TNLT_STRAIGHT_L);
                ld.End = edge;
            }
            catch (Exception ex) { log.AppendLine("Pile cap note not made (" + ex.Message + ")"); }
        }

        // ---- the chainage table: a drafting view at 1:1 (sizes on the paper)
        private static View MakeTable(Document doc, BridgeExcel bx, ViewPick vp, bool fromRight, StringBuilder log)
        {
            // the rows in the order of the profile, from its left
            List<ProfileRow> ax = bx.Profile.Where(p => p.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Sta).ToList();
            if (fromRight) ax.Reverse();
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
        internal static List<ViewSheet> PlaceRows(Document doc, FamilySymbol tb, string sheetName, string prefix, string bridge, List<List<View>> rows, StringBuilder log, List<ViewSheet> start = null, bool oneSheet = false)
        {
            var sheets = new List<ViewSheet>(start ?? new List<ViewSheet>());
            ViewSheet sheet = null;
            double x0 = 0, x1 = 0, yTop = 0, yBot = 0, y = 0;
            void Frame()
            {
                BoundingBoxUV o = sheet.Outline;
                double W = o.Max.U - o.Min.U, Hh = o.Max.V - o.Min.V;
                if (W < Ft(0.2)) { o = new BoundingBoxUV(0, 0, Ft(0.841), Ft(0.594)); W = Ft(0.841); Hh = Ft(0.594); }
                x0 = o.Min.U + W * 0.03; x1 = o.Min.U + W * 0.80;
                yTop = o.Max.V - Hh * 0.04; yBot = o.Min.V + Hh * 0.05;
                y = yTop;
            }
            void NewSheet()
            {
                sheet = ViewSheet.Create(doc, tb?.Id ?? ElementId.InvalidElementId);
                int n = sheets.Count + 1;
                try { sheet.Name = sheetName + (n > 1 ? $" ({n})" : ""); } catch { }
                string num = prefix + "-" + n.ToString("00", CI) + (string.IsNullOrEmpty(bridge) ? "" : "-" + bridge);
                try { sheet.SheetNumber = num; } catch { try { sheet.SheetNumber = num + "-" + DateTime.Now.ToString("HHmmss", CI); } catch { } }
                sheets.Add(sheet);
                doc.Regenerate();
                Frame();
            }
            // Update: the new views go on the last sheet, below what is there
            if (sheets.Count > 0)
            {
                sheet = sheets[sheets.Count - 1];
                Frame();
                var vb = sheet.GetAllViewports().Select(id => doc.GetElement(id) as Viewport).Where(x => x != null).Select(x => x.GetBoxOutline().MinimumPoint.Y).ToList();
                if (vb.Count > 0) y = Math.Min(y, vb.Min() - Ft(0.012));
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
                if (y - h < yBot && y < yTop - 1e-6 && !oneSheet)
                {
                    foreach (Viewport p in vps) { try { doc.Delete(p.Id); } catch { } }
                    NewSheet();
                    vps.Clear();
                    foreach (View v in row) if (Viewport.CanAddViewToSheet(doc, sheet.Id, v.Id)) vps.Add(Viewport.Create(doc, sheet.Id, v.Id, new XYZ(x0, y, 0)));
                    doc.Regenerate();
                }
                if (y - h < yBot) log.AppendLine(oneSheet ? $"{sheet.Name}: the views do not all fit on the sheet at their scales - move them or change a scale."
                                                          : $"{sheet.Name}: a view is larger than the sheet at its scale (the scale is kept).");
                // the row: each view in its share of the width, by its own width; views that do not fit next to
                // each other (left of the title block) go on a line under them
                Outline Ob(Viewport p) => p.GetBoxOutline();
                var lines = new List<List<Viewport>> { new List<Viewport>() };
                double used = 0, minGap = Ft(0.008);
                foreach (Viewport p in vps)
                {
                    double w = Ob(p).MaximumPoint.X - Ob(p).MinimumPoint.X;
                    if (lines[lines.Count - 1].Count > 0 && used + minGap + w > x1 - x0) { lines.Add(new List<Viewport>()); used = 0; }
                    used += (lines[lines.Count - 1].Count > 0 ? minGap : 0) + w;
                    lines[lines.Count - 1].Add(p);
                }
                foreach (List<Viewport> ln in lines)
                {
                    var widths = ln.Select(p => Ob(p).MaximumPoint.X - Ob(p).MinimumPoint.X).ToList();
                    double lh = ln.Select(p => Ob(p).MaximumPoint.Y - Ob(p).MinimumPoint.Y).DefaultIfEmpty(0).Max() + Ft(0.015);
                    double sum = widths.Sum(), gap = ln.Count > 1 ? Math.Max(0, (x1 - x0 - sum) / (ln.Count - 1)) : 0, xx = x0;
                    for (int k = 0; k < ln.Count; k++)
                    {
                        double cx = ln.Count == 1 ? (x0 + x1) / 2 : xx + widths[k] / 2;
                        ln[k].SetBoxCenter(new XYZ(cx, y - lh / 2, 0));
                        xx += widths[k] + gap;
                    }
                    y -= lh;
                }
                if (y < yBot && lines.Count > 1) log.AppendLine($"{sheet.Name}: the views do not all fit on the sheet at their scales - move them or change a scale.");
            }
            if (sheet == null) NewSheet();
            return sheets;
        }

        // ---------------------------------------------------------------- Foundation Layout
        public static string RunFl(Document doc, BridgeExcel bx, string bridge, FamilySymbol tb, FlSettings f, Dictionary<string, string> map, bool update)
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
                    .Where(x => x.Symbol?.FamilyName == fam).Where(x => { BoundingBoxXYZ bb = x.get_BoundingBox(null); return bb != null && In((bb.Min + bb.Max) / 2); }).ToList();
            List<FamilyInstance> caps = Of(f.CapFamily), piles = Of(f.PileFamily);
            if (caps.Count == 0) log.AppendLine("No pile cap of the family \"" + f.CapFamily + "\" near the bridge.");
            if (piles.Count == 0) log.AppendLine("No pile of the family \"" + f.PileFamily + "\" near the bridge.");
            // the crop: the corners of the pile caps and piles (else the bridge) + 8 m, in the turned frame
            var bbs = caps.Concat(piles).Select(x => x.get_BoundingBox(null)).Where(x => x != null).ToList();
            List<XYZ> around = bbs.Count > 0
                ? bbs.SelectMany(x => new[] { x.Min, x.Max, new XYZ(x.Min.X, x.Max.Y, 0), new XYZ(x.Max.X, x.Min.Y, 0) }).ToList()
                : pts;
            double zLow = bbs.Count > 0 ? bbs.Min(x => x.Min.Z) : pts.Min(p => p.Z) - Ft(20);
            double zHigh = pts.Max(p => p.Z);
            SpotDimensionType spot = new FilteredElementCollector(doc).OfClass(typeof(SpotDimensionType)).Cast<SpotDimensionType>().FirstOrDefault(x => x.Name == f.SpotType);
            var geo = new Geo(doc);
            // the model (pile caps / piles) is in the Sig too: moved caps or piles make the view again on Update
            string model = string.Join(",", caps.Concat(piles).Select(x => { var bb = x.get_BoundingBox(null); return bb == null ? "" : ((int)(bb.Min.X * 100) + (int)(bb.Min.Y * 100) + (int)(bb.Max.X * 100)).ToString(CI); }));
            var specs = new List<ViewSpec>();
            if (f.Found.On) specs.Add(new ViewSpec
            {
                Key = "FOUND", Row = 0, Sig = Sig(Sig(f.Found), f.Rotation, f.SpotType, f.CapFamily, f.CapCorners, f.CapDims, f.Stamp, model),
                Make = () =>
                {
                    ViewPlan v = NewPlan(doc, f.Found.Name, f.Found.Scale, f.Found.Template, around, Ft(8), f.Rotation, zLow, zHigh, log);
                    doc.Regenerate();
                    foreach (FamilyInstance c in caps)
                    {
                        Face top = TopFace(c, out Transform ct);
                        if (top == null) { log.AppendLine($"Pile cap {c.Id}: no top face found."); continue; }
                        List<XYZ> corners = Corners(top, ct);
                        XYZ ctr = corners.Aggregate(XYZ.Zero, (acc, q) => acc + q) / Math.Max(1, corners.Count);
                        if (f.CapCorners) foreach (XYZ q in corners) Spot(doc, v, c, top, q, ctr, spot, geo, log);
                        if (f.CapDims) Dims(doc, v, c, log);
                    }
                    return v;
                }
            });
            if (f.Piles.On) specs.Add(new ViewSpec
            {
                Key = "PILES", Row = 1, Sig = Sig(Sig(f.Piles), f.Rotation, f.SpotType, f.PileFamily, f.PileCentres, f.Stamp, model),
                Make = () =>
                {
                    ViewPlan v = NewPlan(doc, f.Piles.Name, f.Piles.Scale, f.Piles.Template, around, Ft(8), f.Rotation, zLow, zHigh, log);
                    doc.Regenerate();
                    if (f.PileCentres)
                        foreach (FamilyInstance pl in piles)
                        {
                            Face top = TopFace(pl, out Transform pt);
                            XYZ c = (pl.Location as LocationPoint)?.Point;
                            if (c == null) { BoundingBoxXYZ bb = pl.get_BoundingBox(null); if (bb != null) c = (bb.Min + bb.Max) / 2; }
                            if (c == null) continue;
                            double zt = top != null ? Corners(top, pt).Select(q => q.Z).DefaultIfEmpty(c.Z).Max() : c.Z;
                            Spot(doc, v, pl, top, new XYZ(c.X, c.Y, zt), null, spot, geo, log);
                        }
                    return v;
                }
            });
            string res = Specs(doc, "FL", "Foundation Layout", "AB-FL", bridge, tb, f.SheetName, specs, update, map, log);
            return res.Replace("Foundation Layout created:", $"Foundation Layout created ({caps.Count} pile caps, {piles.Count} piles):");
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
