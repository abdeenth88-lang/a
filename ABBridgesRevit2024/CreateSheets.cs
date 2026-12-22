// AB Bridges for Revit - Create Sheets.
// A dialog of pages (same look as the AB Bridges dialog). Page 1 "Deck Sections Dimensions": for every axis of the
// bridge (from the Excel of a saved bridge) three sections, each can be switched off and renamed:
//   Section at Diaphragm <axis>            : cut on the axis line (along the axis), looking along the bridge
//   Section at Support at Pier/Abutment <axis>: cut just outside the diaphragm face, looking into the span
//   Side View at <axis>                    : long cut on the bridge centre, from D2 + extra before to D2 + extra after
// plus one Typical Section (middle of the first span). One view template per kind (made if missing). The views go
// on the sheet "Deck Sections Dimensional Details" (more sheets "(2)" ... when they do not fit): cross sections three
// per row, side views two per row. A grid with the axis name is used (made at the axis when missing).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using Form = System.Windows.Forms.Form;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using TextBox = System.Windows.Forms.TextBox;
using Label = System.Windows.Forms.Label;
using ComboBox = System.Windows.Forms.ComboBox;
using CheckBox = System.Windows.Forms.CheckBox;
using Panel = System.Windows.Forms.Panel;
using Control = System.Windows.Forms.Control;
using Rectangle = System.Drawing.Rectangle;
using Grid = Autodesk.Revit.DB.Grid;
using Line = Autodesk.Revit.DB.Line;
using View = Autodesk.Revit.DB.View;

namespace ABBridgesRevit
{
    internal enum SecKind { Diaphragm, Support, Side, Typical }

    internal sealed class SecItem
    {
        public string Axis; public SecKind Kind; public bool On = true; public string Name;
        public string KindText => Kind == SecKind.Diaphragm ? "along the axis" : Kind == SecKind.Support ? "diaphragm face" : Kind == SecKind.Side ? "across the axis" : "middle of span 1";
        public string Template => Kind == SecKind.Diaphragm ? "AB - Section at Diaphragm" : Kind == SecKind.Support ? "AB - Section at Support" : Kind == SecKind.Side ? "AB - Side View" : "AB - Typical Section";
    }

    internal sealed class AxisItem { public string Name; public bool Abutment; public bool On = true; public List<SecItem> Secs = new List<SecItem>(); }

    internal sealed class SheetsSettings
    {
        public BridgeExcel Excel; public string Bridge = "";
        public string TitleBlock = ""; public int Scale = 50; public string SheetName = "Deck Sections Dimensional Details";
        public double Above = 1.5, Below = 4.0, Extra = 1.0;
        public string ViewTemplate = SheetsForm.VtDefault;
        public List<AxisItem> Axes = new List<AxisItem>();
        public SecItem Typical;
        public bool DsOn = true;              // the Deck Sections sheet
        public string Stamp = "";             // the Excel (its time): a new Excel makes every view again on Update
        public GaSettings Ga; public FlSettings Fl;
    }

    // ================================================================ header with the pages (same look as the Civil dialog)
    internal sealed class PagesHeader : Panel
    {
        private readonly List<(Rectangle r, string num, string text)> _chips = new List<(Rectangle, string, string)>();
        private readonly string[] _pages;
        public int Active;
        public event Action<int> PageClicked;
        private readonly int _chipX = 250;

        public PagesHeader(string title, params string[] pages)
        {
            _pages = pages;
            Dock = DockStyle.Top; Height = 48; BackColor = Brand.Navy; DoubleBuffered = true;
            Controls.Add(new PictureBox { Image = Brand.Logo(28), Size = new Size(28, 28), Location = new Point(10, 10), SizeMode = PictureBoxSizeMode.Zoom });
            // the title after "AB Bridges" (measured: it was placed at a fixed x and ran into the name)
            var name = new Label { Text = "AB Bridges", ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 12f), AutoSize = true, Location = new Point(44, 13), BackColor = Color.Transparent };
            Controls.Add(name);
            int tx = 44 + TextRenderer.MeasureText("AB Bridges", name.Font).Width + 10;
            var tl = new Label { Text = title, ForeColor = Color.FromArgb(175, 192, 214), Font = new Font("Segoe UI", 9f), AutoSize = true, Location = new Point(tx, 17), BackColor = Color.Transparent };
            Controls.Add(tl);
            _chipX = tx + TextRenderer.MeasureText(title ?? "", tl.Font).Width + 24;
            MouseClick += (s, e) => { for (int i = 0; i < _chips.Count; i++) if (_chips[i].r.Contains(e.Location)) PageClicked?.Invoke(i); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            _chips.Clear();
            int x = _chipX;
            using (var fb = new Font("Segoe UI Semibold", 9f))
                for (int i = 0; i < _pages.Length; i++)
                {
                    string num = (i + 1).ToString(CultureInfo.InvariantCulture);
                    int w = TextRenderer.MeasureText(_pages[i], fb).Width + TextRenderer.MeasureText(num, fb).Width + 18;
                    var r = new Rectangle(x, 9, w, 30);
                    bool on = i == Active;
                    using (var p = new GraphicsPath())
                    {
                        int d = 8; p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
                        if (on) using (var b = new SolidBrush(Color.White)) g.FillPath(b, p);
                        using (var pen = new Pen(on ? Color.White : Color.FromArgb(79, 106, 140))) g.DrawPath(pen, p);
                    }
                    TextRenderer.DrawText(g, num, fb, new Point(r.X + 7, r.Y + 7), Brand.Accent);
                    TextRenderer.DrawText(g, _pages[i], fb, new Point(r.X + 9 + TextRenderer.MeasureText(num, fb).Width, r.Y + 7), on ? Brand.Navy : Color.FromArgb(175, 192, 214));
                    _chips.Add((r, num, _pages[i]));
                    x += w + 6;
                }
        }
    }

    // ================================================================ the dialog
    internal sealed partial class SheetsForm : Form
    {
        private readonly Document _doc;
        private readonly PagesHeader _head;
        private readonly Panel[] _pages;
        private int _page;
        private readonly ComboBox _cbBridge, _cbTb, _cbScale;
        private readonly TextBox _tbSheet;
        private readonly NumericUpDown _nAbove, _nBelow, _nExtra;
        private readonly CheckBox _chkTyp;
        private readonly TextBox _tbTyp;
        private readonly FlowLayoutPanel _list;
        private readonly Label _msg;
        private readonly LinkButton _bBack, _bGo;
        public SheetsSettings Result;
        private BridgeExcel _bx;
        private readonly List<AxisItem> _axes = new List<AxisItem>();
        private static readonly string[] PageNames = { "General Arrangement", "Foundation Layout", "Deck Sections Dimensions" };
        private readonly Dictionary<string, string> _map;
        private const string OtherExcel = "Other Excel file…";
        public const string VtDefault = "AB - default per kind", VtNone = "<None>";
        private readonly ComboBox _cbVt;
        // Create / Update of the page shown: (settings, page, update) -> report; the window stays open
        public Func<SheetsSettings, int, bool, string> Runner;
        private string _excelPath, _lastLog;
        private readonly LinkButton _bNext, _bUpd;
        private string _otherPath;
        private readonly Panel _prevPanel;
        private readonly SheetsPreviewBox _prev;
        private readonly LinkButton _bPrev;
        private const int PrevW = 520;

        public SheetsForm(Document doc, List<string> titleBlocks, string tbDefault, Dictionary<string, string> map)
        {
            _doc = doc; _map = map;
            Text = "AB Bridges - Create Sheets";
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(900, 760); MinimumSize = new Size(760, 560);
            Font = LinkTheme.Body; BackColor = LinkTheme.Page;
            Brand.SetIcon(this);

            _head = new PagesHeader("Create Sheets", PageNames);
            _head.PageClicked += i => ShowPage(i);

            // ---- the bridge and the title block: for all the sheets
            var shared = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = LinkTheme.Page, Padding = new Padding(12, 0, 12, 0) };
            var top0 = new Panel { Dock = DockStyle.Fill, BackColor = LinkTheme.Page };
            shared.Controls.Add(top0);
            top0.Controls.Add(LinkTheme.Lbl("Bridge", 0, 8, 90));
            _cbBridge = new ComboBox { Location = new Point(96, 8), Size = new Size(250, 26), DropDownStyle = ComboBoxStyle.DropDownList, Font = LinkTheme.Body };
            foreach (BridgeRec r in BridgeStore.All(doc)) _cbBridge.Items.Add(r.Name);
            _cbBridge.Items.Add(OtherExcel);
            _cbBridge.SelectedIndexChanged += (s, e) => LoadBridge();
            top0.Controls.Add(_cbBridge);
            top0.Controls.Add(LinkTheme.Lbl("Title block", 366, 8, 90));
            _cbTb = new ComboBox { Location = new Point(460, 8), Size = new Size(400, 26), DropDownStyle = ComboBoxStyle.DropDownList, Font = LinkTheme.Body };
            foreach (string t in titleBlocks) _cbTb.Items.Add(t);
            int ti = titleBlocks.IndexOf(tbDefault);
            if (_cbTb.Items.Count > 0) _cbTb.SelectedIndex = ti >= 0 ? ti : 0;
            top0.Controls.Add(_cbTb);

            // ---- page 3: Deck Sections Dimensions
            var p1 = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 6), BackColor = LinkTheme.Page };
            var top = new Panel { Dock = DockStyle.Top, Height = 114, BackColor = LinkTheme.Page };
            top.Controls.Add(LinkTheme.Lbl("Sheet", 0, 4, 90));
            _tbSheet = new TextBox { Location = new Point(96, 4), Size = new Size(400, 26), Font = LinkTheme.Body, Text = Get(map, "SHEETS|NAME", "Deck Sections Dimensional Details") };
            top.Controls.Add(_tbSheet);
            top.Controls.Add(LinkTheme.Lbl("Scale", 516, 4, 50));
            _cbScale = new ComboBox { Location = new Point(570, 4), Size = new Size(90, 26), DropDownStyle = ComboBoxStyle.DropDownList, Font = LinkTheme.Body };
            foreach (int sc in new[] { 20, 25, 50, 75, 100, 150, 200 }) _cbScale.Items.Add("1 : " + sc);
            _cbScale.SelectedItem = "1 : " + Get(map, "SHEETS|SCALE", "50");
            if (_cbScale.SelectedIndex < 0) _cbScale.SelectedItem = "1 : 50";
            top.Controls.Add(_cbScale);

            top.Controls.Add(LinkTheme.Lbl("Above", 0, 40, 90));
            _nAbove = Num(96, 40, Get(map, "SHEETS|ABOVE", "1.5"));
            top.Controls.Add(_nAbove);
            top.Controls.Add(LinkTheme.Lbl("Below", 186, 40, 90));
            _nBelow = Num(280, 40, Get(map, "SHEETS|BELOW", "4.0"));
            top.Controls.Add(_nBelow);
            top.Controls.Add(LinkTheme.Lbl("Side view: after D2 +", 372, 40, 170));
            _nExtra = Num(546, 40, Get(map, "SHEETS|EXTRA", "1.0"));
            top.Controls.Add(_nExtra);
            top.Controls.Add(LinkTheme.Lbl("Template", 0, 76, 95));
            _cbVt = new ComboBox { Location = new Point(96, 76), Size = new Size(400, 26), DropDownStyle = ComboBoxStyle.DropDownList, Font = LinkTheme.Body };
            _cbVt.Items.Add(VtDefault); _cbVt.Items.Add(VtNone);
            foreach (string n in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                         .Where(v => v.IsTemplate && v.ViewType == ViewType.Section).Select(v => v.Name).Distinct().OrderBy(n => n))
                _cbVt.Items.Add(n);
            _cbVt.SelectedItem = Get(map, "SHEETS|VT", VtDefault);
            if (_cbVt.SelectedIndex < 0) _cbVt.SelectedIndex = 0;
            top.Controls.Add(_cbVt);
            top.Controls.Add(new Label { Text = "applied to all the views", Location = new Point(504, 80), AutoSize = true, ForeColor = Color.DimGray });
            top.Controls.Add(new Label { Text = "m  (heights of the cross sections; side views run D1 + D2 + this beyond the diaphragm)", Location = new Point(632, 44), AutoSize = true, ForeColor = Color.DimGray });

            var typ = new Panel { Dock = DockStyle.Bottom, Height = 34, BackColor = LinkTheme.Page };
            _chkTyp = new CheckBox { Text = "", Checked = Get(map, "SHEETS|TYP", "1") == "1", Location = new Point(4, 8), AutoSize = true };
            typ.Controls.Add(_chkTyp);
            _tbTyp = new TextBox { Location = new Point(26, 5), Size = new Size(300, 26), Font = LinkTheme.Body, Text = "Typical Section" };
            typ.Controls.Add(_tbTyp);
            typ.Controls.Add(new Label { Text = "middle of the first span", Location = new Point(334, 9), AutoSize = true, ForeColor = Color.DimGray });

            _list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = LinkTheme.Page, Padding = new Padding(0, 4, 0, 4) };
            _list.Resize += (s, e) => { foreach (Control c in _list.Controls) c.Width = Math.Max(300, _list.ClientSize.Width - 8); };
            p1.Controls.Add(_list); p1.Controls.Add(typ); p1.Controls.Add(top);
            Panel pGa = BuildGaPage(doc, map), pFl = BuildFlPage(doc, map);
            _pages = new[] { pGa, pFl, p1 };

            // ---- footer
            var foot = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Color.White };
            _msg = new Label { Location = new Point(14, 6), AutoSize = false, Height = 40, AutoEllipsis = true, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft };
            var close = new LinkButton("Close", 0, 9, 90) { Anchor = AnchorStyles.Top | AnchorStyles.Right, DialogResult = DialogResult.Cancel };
            _bBack = new LinkButton("‹  Back", 0, 9, 90) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _bGo = new LinkButton("Create", 0, 9, 100, LinkLook.Primary) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _bUpd = new LinkButton("Update", 0, 9, 100) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _bNext = new LinkButton("Next  ›", 0, 9, 90) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _bBack.Click += (s, e) => ShowPage(_page - 1);
            _bNext.Click += (s, e) => ShowPage(_page + 1);
            _bGo.Click += (s, e) => Go(false);
            _bUpd.Click += (s, e) => Go(true);
            _msg.Cursor = Cursors.Hand;
            _msg.Click += (s, e) => { if (!string.IsNullOrEmpty(_lastLog)) MessageBox.Show(this, _lastLog, "AB Bridges - Create Sheets"); };
            _bPrev = new LinkButton("Preview", 0, 9, 100) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _bPrev.Click += (s, e) => TogglePreview();
            foot.Controls.AddRange(new Control[] { _msg, close, _bBack, _bNext, _bGo, _bUpd, _bPrev });
            foot.Layout += (s, e) =>
            {
                close.Left = foot.Width - 102; _bGo.Left = close.Left - 108; _bUpd.Left = _bGo.Left - 108;
                _bNext.Left = _bUpd.Left - 104; _bBack.Left = _bNext.Left - 98; _bPrev.Left = _bBack.Left - 108;
                // the message takes what is left of the bar, never over the buttons
                int left = _bPrev.Visible ? _bPrev.Left : _bBack.Left;
                _msg.Width = Math.Max(60, left - 24);
            };

            // ---- the plan (Preview): the deck family, the axes and the checked sections
            _prevPanel = new Panel { Dock = DockStyle.Right, Width = PrevW, Visible = false, Padding = new Padding(1, 0, 0, 0), BackColor = Color.FromArgb(220, 224, 230) };
            _prev = new SheetsPreviewBox { Dock = DockStyle.Fill, Font = LinkTheme.Body };
            _prev.Items = () => _axes.Where(a => a.On).SelectMany(a => a.Secs.Where(x => x.On))
                                     .Concat(_chkTyp.Checked ? new[] { new SecItem { Axis = "", Kind = SecKind.Typical, Name = "Typical" } } : new SecItem[0]);
            _prev.Extra = () => (double)_nExtra.Value;
            _prevPanel.Controls.Add(_prev);
            _nExtra.ValueChanged += (s, e) => _prev.Invalidate();
            _chkTyp.CheckedChanged += (s, e) => _prev.Invalidate();
            CancelButton = close;

            Controls.Add(p1); Controls.Add(pFl); Controls.Add(pGa); Controls.Add(_prevPanel); Controls.Add(foot); Controls.Add(shared); Controls.Add(_head);
            ShowPage(0);

            string cur = BridgeStore.Current(doc);
            int bi = _cbBridge.Items.IndexOf(cur);
            if (_cbBridge.Items.Count > 1) _cbBridge.SelectedIndex = bi >= 0 ? bi : 0;
            else _msg.Text = "No saved bridge in this project: choose \"Other Excel file…\" or make one with Civil 3D Setup.";
            DarkMode.Apply(this);
            Shown += (s, e) => DarkMode.Apply(this);
        }

        private static string Get(Dictionary<string, string> m, string k, string d) => m.TryGetValue(k, out string v) && v != "" ? v : d;

        private static NumericUpDown Num(int x, int y, string v) =>
            new NumericUpDown { Location = new Point(x, y), Size = new Size(80, 26), DecimalPlaces = 2, Increment = 0.1m, Minimum = 0, Maximum = 100,
                                Value = decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal d) ? Math.Min(100, Math.Max(0, d)) : 1, Font = LinkTheme.Body };

        private void ShowPage(int i)
        {
            if (i < 0 || i >= _pages.Length) return;
            _page = i;
            for (int k = 0; k < _pages.Length; k++) _pages[k].Visible = k == i;
            _head.Active = i; _head.Invalidate();
            _bBack.Enabled = i > 0;
            _bNext.Enabled = i < _pages.Length - 1;
            _bPrev.Visible = i == _pages.Length - 1;
            if (i != _pages.Length - 1 && _prevPanel.Visible) TogglePreview();
        }

        private void TogglePreview()
        {
            bool show = !_prevPanel.Visible;
            if (show && _prev.Geom == null && _bx != null)
            {
                Cursor = Cursors.WaitCursor;
                try { _prev.Geom = new SheetsGeom(_doc, _bx); } catch (Exception ex) { _msg.Text = "Preview: " + ex.Message; }
                Cursor = Cursors.Default;
            }
            _prevPanel.Visible = show;
            ClientSize = new Size(ClientSize.Width + (show ? PrevW : -PrevW), ClientSize.Height);
            _bPrev.Text = show ? "Hide preview" : "Preview";
            _prev.Reset();
        }

        private void LoadBridge()
        {
            _axes.Clear(); _list.Controls.Clear(); _bx = null;
            if (_prev != null) { _prev.Geom = null; _prev.Invalidate(); }
            string x;
            if (_cbBridge.SelectedItem as string == OtherExcel)
            {
                using (var d = new OpenFileDialog { Filter = "AB Bridges Excel (*.xlsx)|*.xlsx" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) { _msg.Text = "Choose a bridge or an Excel."; return; }
                    _otherPath = d.FileName;
                }
                x = _otherPath;
            }
            else x = BridgeStore.ExcelOf(BridgeStore.Get(_doc, _cbBridge.SelectedItem as string));
            _excelPath = x;
            if (x == null) { _msg.Text = "This bridge has no Excel yet (Civil 3D Setup > Next > Generate Excel)."; return; }
            try { _bx = BridgeExcel.Load(x, false); }
            catch (Exception ex) { _msg.Text = "Could not read the Excel: " + ex.Message; return; }
            List<StationRow> ax = _bx.Stations.Values.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase) && r.HasPoints).OrderBy(r => r.No).ToList();
            for (int i = 0; i < ax.Count; i++)
            {
                string n = ax[i].Remark.Trim();
                bool abut = i == 0 || i == ax.Count - 1;
                var a = new AxisItem { Name = n, Abutment = abut };
                a.Secs.Add(new SecItem { Axis = n, Kind = SecKind.Diaphragm, Name = "Section at Diaphragm " + n });
                a.Secs.Add(new SecItem { Axis = n, Kind = SecKind.Support, Name = "Section at Support at " + (abut ? "Abutment " : "Pier ") + n });
                a.Secs.Add(new SecItem { Axis = n, Kind = SecKind.Side, Name = "Side View at " + n });
                _axes.Add(a);
                _list.Controls.Add(AxisBox(a, i == 0));
            }
            _msg.Text = $"{ax.Count} axes  ·  {Path.GetFileName(x)}" + (_bx.Profile.Count == 0 ? "  ·  no Profile sheet: make the Excel again for General Arrangement" : "");
            FillGaAxes(_map);
            if (_prevPanel != null && _prevPanel.Visible)
            {
                try { _prev.Geom = new SheetsGeom(_doc, _bx); } catch { }
                _prev.Reset();
            }
            DarkMode.Apply(_list);
        }

        // one axis: header (open / close, on / off) and its three sections
        private Control AxisBox(AxisItem a, bool open)
        {
            var box = new Panel { Width = Math.Max(300, _list.ClientSize.Width - 8), Height = open ? 30 + 3 * 30 + 6 : 30, BackColor = Color.White, Margin = new Padding(0, 0, 0, 6) };
            box.Paint += (s, e) => { using (var p = new Pen(DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(217, 222, 229))) e.Graphics.DrawRectangle(p, 0, 0, box.Width - 1, box.Height - 1); };
            var arrow = new Label { Text = open ? "▾" : "▸", Location = new Point(8, 6), AutoSize = true, Font = new Font("Segoe UI", 10f), ForeColor = Brand.Navy, Cursor = Cursors.Hand };
            var on = new CheckBox { Checked = a.On, Location = new Point(28, 8), AutoSize = true };
            var name = new Label { Text = a.Name + "  ·  " + (a.Abutment ? "Abutment" : "Pier"), Location = new Point(50, 7), AutoSize = true, Font = LinkTheme.Bold, ForeColor = Brand.Navy, Cursor = Cursors.Hand };
            var count = new Label { Location = new Point(300, 8), AutoSize = true, ForeColor = Color.DimGray, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            void Count() { count.Text = a.Secs.Count(s => s.On) + " of 3 sections"; count.Left = box.Width - count.PreferredWidth - 12; }
            box.Resize += (s, e) => Count();
            on.CheckedChanged += (s, e) => { a.On = on.Checked; _prev?.Invalidate(); };
            void Toggle() { bool o = box.Height <= 30; box.Height = o ? 30 + 3 * 30 + 6 : 30; arrow.Text = o ? "▾" : "▸"; }
            arrow.Click += (s, e) => Toggle(); name.Click += (s, e) => Toggle();
            box.Controls.AddRange(new Control[] { arrow, on, name, count });
            for (int k = 0; k < a.Secs.Count; k++)
            {
                SecItem it = a.Secs[k];
                int y = 34 + k * 30;
                var c = new CheckBox { Checked = it.On, Location = new Point(50, y + 4), AutoSize = true };
                var t = new TextBox { Text = it.Name, Location = new Point(72, y), Size = new Size(360, 26), Font = LinkTheme.Body };
                var kd = new Label { Text = it.KindText, Location = new Point(444, y + 4), AutoSize = true, ForeColor = Color.DimGray };
                c.CheckedChanged += (s, e) => { it.On = c.Checked; Count(); _prev?.Invalidate(); };
                t.TextChanged += (s, e) => it.Name = t.Text;
                box.Controls.AddRange(new Control[] { c, t, kd });
            }
            Count();
            return box;
        }

        // Create / Update: only the page shown; the window stays open
        private void Go(bool update)
        {
            try { GoNow(update); }
            catch (Exception ex)
            {
                Cursor = Cursors.Default; _bGo.Enabled = _bUpd.Enabled = true;
                _lastLog = ex.ToString();
                _msg.ForeColor = Color.Firebrick;
                _msg.Text = "✗ " + ex.Message + "   (click for the details)";
            }
        }

        private void GoNow(bool update)
        {
            if (_bx == null) { MessageBox.Show(this, "Choose a bridge that has an Excel.", "AB Bridges"); return; }
            if (_cbTb.SelectedItem == null) { MessageBox.Show(this, "There is no title block in the project: load one first.", "AB Bridges"); return; }
            int pg = _page;
            if (pg == 2 && !_axes.Any(a => a.On && a.Secs.Any(s => s.On)) && !_chkTyp.Checked) { MessageBox.Show(this, "Deck Sections: nothing is checked.", "AB Bridges"); return; }
            string sc = (_cbScale.SelectedItem as string ?? "1 : 50").Replace("1 : ", "");
            string stamp = "";
            try { if (_excelPath != null && File.Exists(_excelPath)) stamp = File.GetLastWriteTimeUtc(_excelPath).Ticks.ToString(CultureInfo.InvariantCulture); } catch { }
            var st = new SheetsSettings
            {
                Excel = _bx, Bridge = _cbBridge.SelectedItem as string == OtherExcel ? Path.GetFileNameWithoutExtension(_otherPath ?? "") : _cbBridge.SelectedItem as string ?? "",
                TitleBlock = _cbTb.SelectedItem as string, Scale = int.TryParse(sc, out int s0) ? s0 : 50,
                ViewTemplate = _cbVt.SelectedItem as string ?? VtDefault,
                SheetName = _tbSheet.Text.Trim() == "" ? "Deck Sections Dimensional Details" : _tbSheet.Text.Trim(),
                Above = (double)_nAbove.Value, Below = (double)_nBelow.Value, Extra = (double)_nExtra.Value,
                Axes = _axes,
                Typical = _chkTyp.Checked ? new SecItem { Axis = "", Kind = SecKind.Typical, Name = _tbTyp.Text.Trim() == "" ? "Typical Section" : _tbTyp.Text.Trim() } : null,
                Ga = CollectGa(), Fl = CollectFl(), Stamp = stamp
            };
            st.Ga.Stamp = st.Fl.Stamp = stamp;
            Result = st;
            if (Runner == null) { DialogResult = DialogResult.OK; Close(); return; }
            Cursor = Cursors.WaitCursor;
            _bGo.Enabled = _bUpd.Enabled = false;
            string log;
            try { log = Runner(st, pg, update) ?? ""; }
            catch (Exception ex) { log = "Error: " + ex.Message; }
            finally { Cursor = Cursors.Default; _bGo.Enabled = _bUpd.Enabled = true; }
            _lastLog = log.Trim();
            string first = _lastLog.Split('\n')[0].Trim();
            bool more = _lastLog.Contains("\n");
            _msg.ForeColor = first.StartsWith("Error", StringComparison.Ordinal) ? DarkMode.Cur.Bad : DarkMode.Cur.Ok;
            _msg.Text = (first.StartsWith("Error", StringComparison.Ordinal) ? "✗ " : "✓ ") + first + (more ? "   (click for the details)" : "");
        }
    }

    // ================================================================ the views and the sheets
    internal static class SheetsRun
    {
        private static double Ft(double m) => UnitUtils.ConvertToInternalUnits(m, UnitTypeId.Meters);
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        // the far clip offset of every view made (m): the views show what the cut plane cuts, nothing behind
        private const double FarClip = 0.01;

        public static string Run(Document doc, SheetsSettings st, Dictionary<string, string> map, bool update = false)
        {
            var log = new StringBuilder();
            BridgeExcel bx = st.Excel;
            // the same place as the deck: through the placed deck instance (its family is built as E-E0, N-N0, Z-Z0),
            // otherwise from the survey point the same way as Place Deck / Substructure
            Func<double, double, double, XYZ> P = Mapper(doc, bx, log, out ElementId deckId);
            XYZ L(StationRow r) => P(r.LX, r.LY, r.LZ);
            XYZ R(StationRow r) => P(r.RX, r.RY, r.RZ);
            XYZ C(StationRow r) => (L(r) + R(r)) / 2;
            XYZ H(XYZ v) { var h = new XYZ(v.X, v.Y, 0); return h.GetLength() < 1e-9 ? XYZ.BasisX : h.Normalize(); }

            List<StationRow> rows = bx.Stations.Values.Where(r => r.HasPoints).OrderBy(r => r.No).ToList();
            StationRow Row(string remark) => rows.FirstOrDefault(r => r.Remark.Trim().Equals(remark, StringComparison.OrdinalIgnoreCase));
            XYZ Tangent(StationRow r)
            {
                int i = rows.IndexOf(r);
                StationRow a = rows[Math.Max(0, i - 1)], b = rows[Math.Min(rows.Count - 1, i + 1)];
                return H(C(b) - C(a));
            }

            ViewFamilyType secT = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(x => x.ViewFamily == ViewFamily.Section);
            if (secT == null) return "There is no section view type in the project.";
            FamilySymbol tb = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>().FirstOrDefault(x => x.FamilyName + " : " + x.Name == st.TitleBlock);

            var made = new List<(SecItem it, ViewSection v)>();
            using (var t = new Transaction(doc, "AB Bridges - Create Sheets"))
            {
                t.Start();
                // Create: the sheets and views made the last time for this bridge go; Update: the views not changed stay
                var keep = new SheetKeep(doc, map, "DS", st.Bridge, update);
                var again = new List<(ViewSection v, ElementId sheet, XYZ centre)>();
                int kept = 0;

                var items = new List<SecItem>();
                foreach (AxisItem a in st.Axes.Where(a => a.On)) items.AddRange(a.Secs.Where(s => s.On));
                if (st.Typical != null) items.Add(st.Typical);

                foreach (SecItem it in items)
                {
                    try
                    {
                        var spec = new ViewSpec
                        {
                            Key = it.Kind + "|" + it.Axis,
                            Sig = string.Join("|", it.Name, st.Scale.ToString(CI), st.ViewTemplate, st.Above.ToString(CI), st.Below.ToString(CI), st.Extra.ToString(CI), st.Stamp)
                        };
                        if (keep.Keep(spec)) { kept++; continue; }
                        var at = keep.Update ? keep.Take(spec.Key) : null;
                        ViewSection v = Make(doc, secT, it);
                        if (v == null) { log.AppendLine("Skipped (no data in the Excel): " + it.Name); continue; }
                        keep.Now[spec.Key] = (v.Id, spec.Sig);
                        if (at.HasValue) again.Add((v, at.Value.sheet, at.Value.centre));
                        made.Add((it, v));
                    }
                    catch (Exception ex) { log.AppendLine(it.Name + ": " + ex.Message); }
                }

                // view templates: the one chosen for all the views, none, or one per kind (made from the first view of the kind when missing)
                if (st.ViewTemplate == SheetsForm.VtNone)
                {
                    foreach (var m in made) { try { m.v.ViewTemplateId = ElementId.InvalidElementId; } catch { } }
                }
                else if (st.ViewTemplate != SheetsForm.VtDefault)
                {
                    View one = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => x.IsTemplate && x.Name == st.ViewTemplate);
                    if (one == null) log.AppendLine("View template not found: " + st.ViewTemplate);
                    else foreach (var m in made) { try { m.v.ViewTemplateId = one.Id; } catch (Exception ex) { log.AppendLine(m.it.Name + ": template not applied (" + ex.Message + ")"); } }
                }
                else foreach (var g in made.GroupBy(m => m.it.Template))
                {
                    View tmpl = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => x.IsTemplate && x.Name == g.Key);
                    if (tmpl == null)
                    {
                        try { tmpl = g.First().v.CreateViewTemplate(); tmpl.Name = g.Key; log.AppendLine("View template made: " + g.Key); } catch { }
                    }
                    if (tmpl != null) foreach (var m in g) { try { m.v.ViewTemplateId = tmpl.Id; } catch { } }
                }

                doc.Regenerate();

                // sheets: cross sections three per row, side views two per row
                int dropped = keep.DropRest();
                List<ViewSheet> sheets;
                if (!keep.Update)
                    sheets = Place(doc, tb, st, made.Where(m => m.it.Kind != SecKind.Side).Select(m => m.v).ToList(), made.Where(m => m.it.Kind == SecKind.Side).Select(m => m.v).ToList(), log);
                else
                {
                    // the views made again go where they were; the new ones under the last row (three / two in a row)
                    foreach (var a in again)
                        if (doc.GetElement(a.sheet) is ViewSheet sh0 && Viewport.CanAddViewToSheet(doc, sh0.Id, a.v.Id)) Viewport.Create(doc, sh0.Id, a.v.Id, a.centre);
                    var placed = new HashSet<ElementId>(again.Where(a => doc.GetElement(a.sheet) is ViewSheet).Select(a => a.v.Id));
                    var rest = made.Where(m => !placed.Contains(m.v.Id)).ToList();
                    var rowsNew = new List<List<View>>();
                    foreach (var grp in new[] { (rest.Where(m => m.it.Kind != SecKind.Side).ToList(), 3), (rest.Where(m => m.it.Kind == SecKind.Side).ToList(), 2) })
                        for (int i = 0; i < grp.Item1.Count; i += grp.Item2) rowsNew.Add(grp.Item1.Skip(i).Take(grp.Item2).Select(m => (View)m.v).ToList());
                    sheets = rowsNew.Count > 0 ? GaRun.PlaceRows(doc, tb, st.SheetName, "AB-DSD", st.Bridge, rowsNew, log, keep.Sheets) : keep.Sheets;
                    log.Insert(0, $"Deck Sections updated: {kept} view(s) kept, {again.Count} made again, {rest.Count} added, {dropped} taken away.\n");
                }
                keep.Sheets = sheets;
                keep.Save(map, st.SheetName);
                map["SHEETS|TB"] = st.TitleBlock; map["SHEETS|SCALE"] = st.Scale.ToString(CI); map["SHEETS|NAME"] = st.SheetName;
                map["SHEETS|ABOVE"] = st.Above.ToString(CI); map["SHEETS|BELOW"] = st.Below.ToString(CI); map["SHEETS|EXTRA"] = st.Extra.ToString(CI);
                map["SHEETS|VT"] = st.ViewTemplate;
                map["SHEETS|TYP"] = st.Typical != null ? "1" : "0";
                AbStore.Save(doc, map);
                t.Commit();
                if (!keep.Update) log.Insert(0, $"Deck Sections created: {made.Count} view(s) on {sheets.Count} sheet(s).\n");
            }
            return log.ToString();

            // ---------------------------------------------------------------- one view
            ViewSection Make(Document d, ViewFamilyType vt, SecItem it)
            {
                double above = Ft(st.Above), below = Ft(st.Below);
                if (it.Kind == SecKind.Typical)
                {
                    // the division nearest the middle of the first span
                    List<StationRow> axes = rows.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase)).ToList();
                    if (axes.Count < 2) return null;
                    double mid = (axes[0].Sta + axes[1].Sta) / 2;
                    StationRow m = rows.Where(r => r.Sta > axes[0].Sta && r.Sta < axes[1].Sta).OrderBy(r => Math.Abs(r.Sta - mid)).FirstOrDefault();
                    if (m == null) return null;
                    return Cross(d, vt, it, m, C(m), Tangent(m), FarClip, above, below);
                }
                StationRow ax = Row(it.Axis);
                if (ax == null) return null;
                XYZ T = Tangent(ax);
                bool first = rows.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase)).FirstOrDefault() == ax;
                switch (it.Kind)
                {
                    case SecKind.Diaphragm:
                    {
                        // in the middle of the diaphragm: half way between its Before and After faces (the vent cut in the
                        // middle), along the faces; without both faces on the axis line
                        StationRow fb = Row(it.Axis + " Before"), fa = Row(it.Axis + " After");
                        ViewSection vd;
                        if (fb != null && fa != null)
                        {
                            XYZ mid = (C(fb) + C(fa)) / 2;
                            double offAx = new XYZ(mid.X - C(ax).X, mid.Y - C(ax).Y, 0).GetLength() * 0.3048;
                            if (offAx > 0.005) log.AppendLine($"{it.Name}: the diaphragm middle is {offAx:0.000} m from the axis line - cut in the middle.");
                            vd = CrossMid(d, vt, it, fb, fa, mid, T, above, below);
                        }
                        else
                        {
                            log.AppendLine(it.Name + ": no Before / After face in the Excel - cut on the axis line.");
                            vd = Cross(d, vt, it, ax, C(ax), T, FarClip, above, below);
                        }
                        Grids(d, it.Axis, L(ax), R(ax), log);
                        return vd;
                    }
                    case SecKind.Support:
                    {
                        // 1 cm outside the diaphragm face, its back to the face, looking into the span (the voids show)
                        // (first axis and piers: after face; last axis: before face)
                        bool last = rows.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase)).LastOrDefault() == ax;
                        StationRow face = Row(it.Axis + (last ? " Before" : " After")) ?? ax;
                        XYZ look = last ? -T : T;
                        XYZ o = C(face) + look * (Ft(0.01) + (face == ax ? Ft(0.5) : 0));
                        return Cross(d, vt, it, face, o, look, FarClip, above, below);
                    }
                    case SecKind.Side:
                    {
                        // from (furthest station before the axis: D2) - extra to (furthest after) + extra
                        double sa = ax.Sta;
                        var near = rows.Where(r => r.Remark.Trim().StartsWith(it.Axis + " ", StringComparison.OrdinalIgnoreCase) && !double.IsNaN(r.Sta)).ToList();
                        double lo = near.Where(r => r.Sta < sa).Select(r => r.Sta - sa).DefaultIfEmpty(0).Min();
                        double hi = near.Where(r => r.Sta > sa).Select(r => r.Sta - sa).DefaultIfEmpty(0).Max();
                        double x0 = lo < -1e-6 ? lo - st.Extra : -0.5, x1 = hi > 1e-6 ? hi + st.Extra : 0.5;
                        if (first && lo > -1e-6) x0 = -1.0;
                        XYZ o = C(ax);
                        var tr = Transform.Identity;
                        tr.Origin = o;
                        tr.BasisY = XYZ.BasisZ;
                        tr.BasisX = T;
                        tr.BasisZ = T.CrossProduct(XYZ.BasisZ);                   // looks along -BasisZ
                        var box = new BoundingBoxXYZ { Transform = tr, Min = new XYZ(Ft(x0), -below, -Ft(FarClip)), Max = new XYZ(Ft(x1), above, 0) };
                        ViewSection v = New(d, vt, it, box, FarClip);
                        Grids(d, it.Axis, L(ax), R(ax), log);
                        return v;
                    }
                }
                return null;
            }

            // a cross section on the line of a station (left edge -> right edge), looking along "look"
            ViewSection Cross(Document d, ViewFamilyType vt, SecItem it, StationRow r, XYZ origin, XYZ look, double depth, double above, double below)
            {
                XYZ a = H(R(r) - L(r));
                XYZ n = H(XYZ.BasisZ.CrossProduct(a));
                if (n.DotProduct(look) < 0) n = -n;                                // the view looks along n (normal to the station line)
                var tr = Transform.Identity;
                tr.Origin = origin;
                tr.BasisY = XYZ.BasisZ;
                tr.BasisZ = -n;
                tr.BasisX = tr.BasisY.CrossProduct(tr.BasisZ);
                double half = L(r).DistanceTo(R(r)) / 2 + Ft(1.0);
                var box = new BoundingBoxXYZ { Transform = tr, Min = new XYZ(-half, -below, -Ft(depth)), Max = new XYZ(half, above, 0) };
                return New(d, vt, it, box, depth);
            }

            // a cross section half way between two face stations, along their mean direction
            ViewSection CrossMid(Document d, ViewFamilyType vt, SecItem it, StationRow f1, StationRow f2, XYZ origin, XYZ look, double above, double below)
            {
                XYZ a1 = H(R(f1) - L(f1)), a2 = H(R(f2) - L(f2));
                XYZ a = H(a1 + a2);
                XYZ n = H(XYZ.BasisZ.CrossProduct(a));
                if (n.DotProduct(look) < 0) n = -n;
                var tr = Transform.Identity;
                tr.Origin = origin;
                tr.BasisY = XYZ.BasisZ;
                tr.BasisZ = -n;
                tr.BasisX = tr.BasisY.CrossProduct(tr.BasisZ);
                double half = Math.Max(L(f1).DistanceTo(R(f1)), L(f2).DistanceTo(R(f2))) / 2 + Ft(1.0);
                // the far clip from just before the middle, so the cut is at the middle
                var box = new BoundingBoxXYZ { Transform = tr, Min = new XYZ(-half, -below, -Ft(FarClip)), Max = new XYZ(half, above, 0) };
                return New(d, vt, it, box, FarClip);
            }

            ViewSection New(Document d, ViewFamilyType vt, SecItem it, BoundingBoxXYZ box, double depth)
            {
                // the view of the same name is made again
                foreach (View ov in new FilteredElementCollector(d).OfClass(typeof(ViewSection)).Cast<View>().Where(x => !x.IsTemplate && x.Name == it.Name).ToList())
                    try { d.Delete(ov.Id); } catch { }
                ViewSection v = ViewSection.CreateSection(d, vt.Id, box);
                try { v.Name = it.Name; } catch { }
                try { v.Scale = st.Scale; } catch { }
                try { v.DetailLevel = ViewDetailLevel.Fine; } catch { }
                try { v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR)?.Set(Ft(depth)); } catch { }
                try { v.CropBoxActive = true; v.CropBoxVisible = true; } catch { }
                try { v.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(it.Name.ToUpperInvariant()); } catch { }
                var hide = new List<BuiltInCategory> { BuiltInCategory.OST_Levels, BuiltInCategory.OST_Sections, BuiltInCategory.OST_Elev, BuiltInCategory.OST_Callouts,
                                                       BuiltInCategory.OST_CLines, BuiltInCategory.OST_ReferenceViewer, BuiltInCategory.OST_VolumeOfInterest };
                if (it.Kind != SecKind.Side) hide.Add(BuiltInCategory.OST_Grids);
                foreach (BuiltInCategory bic in hide)
                {
                    try { Category c = Category.GetCategory(d, bic); if (c != null && v.CanCategoryBeHidden(c.Id)) v.SetCategoryHidden(c.Id, true); } catch { }
                }
                // the crop on the real deck cut by this view (wherever the deck is): across + up/down for the cross
                // sections, up/down for the side views
                FitCrop(d, v, deckId, it.Kind == SecKind.Side, Ft(st.Above), Ft(st.Below), it.Name, log);
                return v;
            }
        }

        // the crop of a new view on the deck itself: the deck solids cut between the cut plane and the far clip,
        // their extent in the view (x across / along, y up). Nothing cut: the view is left as made, and the report says so
        private static void FitCrop(Document d, ViewSection v, ElementId deckId, bool side, double above, double below, string name, StringBuilder log)
        {
            Element deck = deckId == ElementId.InvalidElementId ? null : d.GetElement(deckId);
            if (deck == null) return;
            try
            {
                d.Regenerate();
                BoundingBoxXYZ cb = v.CropBox;
                Transform tr = cb.Transform, inv = tr.Inverse;
                XYZ vz = tr.BasisZ;
                Plane near = Plane.CreateByNormalAndOrigin(vz.Negate(), tr.OfPoint(new XYZ(0, 0, cb.Max.Z)));
                Plane far = Plane.CreateByNormalAndOrigin(vz, tr.OfPoint(new XYZ(0, 0, cb.Min.Z)));

                var solids = new List<Solid>();
                void Collect(GeometryElement ge)
                {
                    if (ge == null) return;
                    foreach (GeometryObject go in ge)
                    {
                        if (go is Solid so && so.Volume > 1e-9) solids.Add(so);
                        else if (go is GeometryInstance gi) Collect(gi.GetInstanceGeometry());
                    }
                }
                Collect(deck.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine }));

                double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
                foreach (Solid so in solids)
                {
                    try
                    {
                        Solid a = BooleanOperationsUtils.CutWithHalfSpace(so, near);
                        if (a == null || a.Volume < 1e-9) continue;
                        Solid b = BooleanOperationsUtils.CutWithHalfSpace(a, far);
                        if (b == null || b.Volume < 1e-9) continue;
                        foreach (Edge ed in b.Edges)
                            foreach (XYZ p in ed.Tessellate())
                            {
                                XYZ q = inv.OfPoint(p);
                                x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y);
                            }
                    }
                    catch { }
                }
                if (x0 > x1) { log.AppendLine(name + ": the deck is not cut by this view (crop left as made)."); return; }
                double m = UnitUtils.ConvertToInternalUnits(1.0, UnitTypeId.Meters), m3 = UnitUtils.ConvertToInternalUnits(0.3, UnitTypeId.Meters);
                double top = y1 + above, bot = Math.Min(y1 - below, y0 - m3);
                double left = side ? cb.Min.X : x0 - m, right = side ? cb.Max.X : x1 + m;
                v.CropBox = new BoundingBoxXYZ { Transform = tr, Min = new XYZ(left, bot, cb.Min.Z), Max = new XYZ(right, top, cb.Max.Z) };
            }
            catch (Exception ex) { log.AppendLine(name + ": crop not fitted (" + ex.Message + ")."); }
        }

        // the layers of the deck profiles off, and every "AB <profile>" subcategory except the deck ("AB Deck")
        private static readonly string[] DeckLayers = { "Bottom External", "Bottom Internal", "Center Point", "Top External", "Top Internal" };
        private static void HideDeckLayers(Document doc, View v)
        {
            Category gm = Category.GetCategory(doc, BuiltInCategory.OST_GenericModel);
            if (gm == null) return;
            foreach (Category sc in gm.SubCategories)
            {
                string n = sc.Name.Trim();
                bool off = DeckLayers.Any(x => n.Equals(x, StringComparison.OrdinalIgnoreCase))
                           || (n.StartsWith("AB ", StringComparison.Ordinal) && n != DeckBuilder.DeckSubcat);
                if (!off) continue;
                try { if (v.CanCategoryBeHidden(sc.Id)) v.SetCategoryHidden(sc.Id, true); } catch { }
            }
        }

        // shared E / N / Z (m) -> internal point, exactly where Create Deck put the deck
        internal static Func<double, double, double, XYZ> Mapper(Document doc, BridgeExcel bx, StringBuilder log, out ElementId deckId)
        {
            deckId = ElementId.InvalidElementId;
            StationRow s0 = bx.Stations.Values.Where(r => r.HasPoints).OrderBy(r => r.No).FirstOrDefault();
            FamilyInstance best = null; double bestD = double.MaxValue, bE = 0, bN = 0, bZ = 0;
            // 1. the deck family of this bridge by its name ("AB <bridge> - Deck", as Create Deck names it)
            string famName = string.Concat($"AB {bx.BridgeName} - Deck".Select(ch => System.IO.Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
            foreach (FamilyInstance fi in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                if (fi.Symbol?.FamilyName != famName) continue;
                string s1 = null;
                try { s1 = fi.Symbol?.LookupParameter(DeckBuilder.OriginParam)?.AsString(); } catch { }
                if (!PlaceDeckCommand.TryParseOrigin(s1, out double e1, out double n1, out double z1)) continue;
                deckId = fi.Id;
                Transform t1 = fi.GetTotalTransform();
                log.AppendLine($"Placed on the deck \"{famName}\" (id {fi.Id}).");
                return (x, y, z) => t1.OfPoint(new XYZ(Ft(x - e1), Ft(y - n1), Ft(z - z1)));
            }
            // 2. otherwise the deck whose origin is the nearest to the first station
            foreach (FamilyInstance fi in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                string s = null;
                try { s = fi.Symbol?.LookupParameter(DeckBuilder.OriginParam)?.AsString(); } catch { }
                if (!PlaceDeckCommand.TryParseOrigin(s, out double e, out double n, out double z)) continue;
                // the deck of this Excel: its origin is the nearest to the first station (and within 5 km)
                double d = s0 == null ? 0 : Math.Sqrt((s0.LX - e) * (s0.LX - e) + (s0.LY - n) * (s0.LY - n));
                if (d < bestD && d < 5000) { bestD = d; best = fi; bE = e; bN = n; bZ = z; }
            }
            if (best != null)
            {
                deckId = best.Id;
                Transform t = best.GetTotalTransform();
                log.AppendLine($"Placed on the deck \"{best.Symbol.FamilyName}\" (id {best.Id}).");
                return (x, y, z) => t.OfPoint(new XYZ(Ft(x - bE), Ft(y - bN), Ft(z - bZ)));
            }
            log.AppendLine("No deck of this Excel in the project (run Create Deck first) - placed by the shared coordinates.");
            var geo = new Geo(doc);
            return (x, y, z) => geo.ToInternal(x, y, z);
        }

        // a grid with the axis name on the axis line (kept when it is already there)
        private static void Grids(Document doc, string name, XYZ l, XYZ r, StringBuilder log)
        {
            XYZ a = new XYZ(l.X, l.Y, 0), b = new XYZ(r.X, r.Y, 0), d = (b - a).Normalize();
            Grid old = new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>().FirstOrDefault(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (old != null)
            {
                // kept when it is on the axis; one off the axis (an older run, another place) is made again on it
                bool on = false;
                try
                {
                    if (old.Curve is Line gl)
                    {
                        XYZ gd = new XYZ(gl.Direction.X, gl.Direction.Y, 0).Normalize();
                        XYZ m = (a + b) / 2, g0 = new XYZ(gl.GetEndPoint(0).X, gl.GetEndPoint(0).Y, 0);
                        double off = Math.Abs((m - g0).CrossProduct(gd).Z);
                        on = Math.Abs(gd.CrossProduct(d).Z) < 0.01 && off < Ft(0.02);
                    }
                }
                catch { }
                if (on) return;
                try { doc.Delete(old.Id); log.AppendLine("Grid " + name + " was off the axis - made again on it."); }
                catch { log.AppendLine("Grid " + name + " is off the axis and could not be moved."); return; }
            }
            try
            {
                Grid g = Grid.Create(doc, Line.CreateBound(a - d * Ft(3), b + d * Ft(3)));
                try { g.Name = name; } catch { }
                log.AppendLine("Grid made: " + name);
            }
            catch (Exception ex) { log.AppendLine("Grid " + name + " not made: " + ex.Message); }
        }

        // the views on the sheets: cross sections three per row, then side views two per row; more sheets when full
        private static List<ViewSheet> Place(Document doc, FamilySymbol tb, SheetsSettings st, List<ViewSection> cross, List<ViewSection> side, StringBuilder log)
        {
            var sheets = new List<ViewSheet>();
            ViewSheet sheet = null;
            double W = 0, Hh = 0, x0 = 0, x1 = 0, yTop = 0, yBot = 0, y = 0;
            void NewSheet()
            {
                sheet = ViewSheet.Create(doc, tb?.Id ?? ElementId.InvalidElementId);
                int n = sheets.Count + 1;
                try { sheet.Name = st.SheetName + (n > 1 ? $" ({n})" : ""); } catch { }
                try { sheet.SheetNumber = "AB-DSD-" + n.ToString("00", CI) + (string.IsNullOrEmpty(st.Bridge) ? "" : "-" + st.Bridge); } catch { }
                sheets.Add(sheet);
                doc.Regenerate();
                BoundingBoxUV o = sheet.Outline;
                W = o.Max.U - o.Min.U; Hh = o.Max.V - o.Min.V;
                if (W < Ft(0.2)) { o = new BoundingBoxUV(0, 0, Ft(0.841), Ft(0.594)); W = Ft(0.841); Hh = Ft(0.594); }
                x0 = o.Min.U + W * 0.03; x1 = o.Min.U + W * 0.80;            // the title block strip is on the right
                yTop = o.Max.V - Hh * 0.04; yBot = o.Min.V + Hh * 0.05;
                y = yTop;
            }
            void Rows(List<ViewSection> views, int perRow)
            {
                for (int i = 0; i < views.Count; i += perRow)
                {
                    List<ViewSection> row = views.Skip(i).Take(perRow).ToList();
                    if (sheet == null) NewSheet();
                    var vps = new List<Viewport>();
                    foreach (ViewSection v in row)
                    {
                        if (!Viewport.CanAddViewToSheet(doc, sheet.Id, v.Id)) { log.AppendLine("Not placed: " + v.Name); continue; }
                        vps.Add(Viewport.Create(doc, sheet.Id, v.Id, new XYZ(x0, y, 0)));
                    }
                    doc.Regenerate();
                    double h = vps.Select(p => { Outline b = p.GetBoxOutline(); return b.MaximumPoint.Y - b.MinimumPoint.Y; }).DefaultIfEmpty(0).Max() + Ft(0.012);
                    if (y - h < yBot && y < yTop - 1e-6)
                    {
                        // full: this row goes on a new sheet
                        foreach (Viewport p in vps) { try { doc.Delete(p.Id); } catch { } }
                        NewSheet();
                        vps.Clear();
                        foreach (ViewSection v in row) if (Viewport.CanAddViewToSheet(doc, sheet.Id, v.Id)) vps.Add(Viewport.Create(doc, sheet.Id, v.Id, new XYZ(x0, y, 0)));
                        doc.Regenerate();
                    }
                    double cell = (x1 - x0) / perRow;
                    for (int k = 0; k < vps.Count; k++) vps[k].SetBoxCenter(new XYZ(x0 + cell * (k + 0.5), y - h / 2, 0));
                    y -= h;
                }
            }
            Rows(cross, 3);
            Rows(side, 2);
            if (sheet == null) NewSheet();
            return sheets;
        }
    }

    // ================================================================ command
    [Transaction(TransactionMode.Manual)]
    public class CreateSheetsCommand : IExternalCommand
    {
        // one page: 0 General Arrangement, 1 Foundation Layout, 2 Deck Sections
        private static string Run(Document doc, SheetsSettings st, int page, bool update)
        {
            FamilySymbol tb = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>().FirstOrDefault(x => x.FamilyName + " : " + x.Name == st.TitleBlock);
            // the choices of the pages are kept for the next time
            Dictionary<string, string> m0 = AbStore.Load(doc);
            SheetsForm.SaveGaFl(m0, st.Ga, st.Fl);
            m0["SHEETS|TB"] = st.TitleBlock;
            using (var t = new Transaction(doc, "AB Bridges - sheet settings")) { t.Start(); AbStore.Save(doc, m0); t.Commit(); }
            string res = page == 0 ? GaRun.RunGa(doc, st.Excel, st.Bridge, tb, st.Ga, AbStore.Load(doc), update)
                       : page == 1 ? GaRun.RunFl(doc, st.Excel, st.Bridge, tb, st.Fl, AbStore.Load(doc), update)
                       : SheetsRun.Run(doc, st, AbStore.Load(doc), update);
            RevitInsight.Result(doc, "Create Sheets › " + (page == 0 ? "General Arrangement" : page == 1 ? "Foundation Layout" : "Deck Sections") + (update ? " (update)" : ""), res);
            return res;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try { RevitInsight.Tool(data?.Application?.ActiveUIDocument?.Document, "Create Sheets"); } catch { }
            Document doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument) { message = "Open the bridge project first."; return Result.Failed; }
            try
            {
                try { AbFamilyLoader.EnsureLoaded(doc); } catch { }
                Dictionary<string, string> map = AbStore.Load(doc);
                List<string> tbs = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol))
                    .Cast<FamilySymbol>().Select(s => s.FamilyName + " : " + s.Name).OrderBy(n => n).ToList();
                // default: the title block used last (by this tool, else the newest one placed in the project)
                string tbDef = map.TryGetValue("SHEETS|TB", out string tl) ? tl : null;
                if (tbDef == null || !tbs.Contains(tbDef))
                {
                    FamilyInstance lastTb = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilyInstance))
                        .Cast<FamilyInstance>().OrderByDescending(f => f.Id.Value).FirstOrDefault();
                    if (lastTb != null) tbDef = lastTb.Symbol.FamilyName + " : " + lastTb.Symbol.Name;
                }
                using (var f = new SheetsForm(doc, tbs, tbDef, map))
                {
                    f.Runner = (st, page, update) => Run(doc, st, page, update);
                    f.ShowDialog();
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                new TaskDialog("AB Bridges - error") { MainInstruction = ex.GetType().Name + ": " + ex.Message, ExpandedContent = ex.ToString() }.Show();
                return Result.Failed;
            }
        }
    }
}
