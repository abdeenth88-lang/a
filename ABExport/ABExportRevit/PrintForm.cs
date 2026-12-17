// AB EXPORT - the PDF Print / Export CAD window: the sheets of every open project (left), the delivery in order (right),
// Create PDF / Export DWG. Each window keeps its own delivery; the numbers, names and bookmarks typed by hand are shared.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Color = System.Drawing.Color;
using Rectangle = System.Drawing.Rectangle;
using Form = System.Windows.Forms.Form;
using Point = System.Drawing.Point;
using ComboBox = System.Windows.Forms.ComboBox;
using TextBox = System.Windows.Forms.TextBox;
using CheckBox = System.Windows.Forms.CheckBox;
using Panel = System.Windows.Forms.Panel;
using Control = System.Windows.Forms.Control;
using View = System.Windows.Forms.View;

namespace ABExportRevit
{
    internal sealed class PrintForm : Form
    {
        private static readonly Color Muted = Color.FromArgb(105, 105, 105), Border = Color.FromArgb(217, 222, 229);
        private readonly Label _count = new Label();
        private readonly GreenBar _bar = new GreenBar();
        private Button _create, _close;

        private readonly UIApplication _ui;
        private List<Document> _docs;
        public static readonly PrintForm[] Open = new PrintForm[4];   // the PDF Print window, the Export CAD window
        private readonly ExportMode _mode;
        private bool Cad => _mode != ExportMode.Pdf;          // one file for each line: DWG, DGN or IFC
        private bool Ifc => _mode == ExportMode.Ifc;          // 3D views, not sheets
        private string Ext => _mode == ExportMode.Pdf ? ".pdf" : _mode == ExportMode.Cad ? ".dwg" : _mode == ExportMode.Dgn ? ".dgn" : ".ifc";
        private string Kind => Ext.Substring(1).ToUpperInvariant();
        private string Tool => _mode == ExportMode.Pdf ? "PDF Print" : _mode == ExportMode.Cad ? "Export CAD" : _mode == ExportMode.Dgn ? "Export DGN" : "Export IFC";
        private readonly Runner _run = new Runner();
        private readonly TreeView _tree = new TreeView();
        private readonly TextBox _search = new TextBox();
        private readonly ListView _list = new ListView();
        private readonly TextBox _folder = new TextBox(), _file = new TextBox();
        private readonly CheckBox _one = new CheckBox(), _each = new CheckBox(), _open = new CheckBox();
        private readonly ComboBox _setup = new ComboBox();
        private readonly Label _status = new Label();
        private readonly TextBox _namePrev = new TextBox();          // the naming convention (the bookmarks), Edit… opens its window
        private readonly TextBox _edit = new TextBox();             // typing a bookmark by hand, over its cell
        private const int EyeCol = 1, ProjCol = 2, NumCol = 3, NameCol = 4, SizeCol = 5, BmCol = 6;   // the cells typed by hand (in the delivery only)
        private readonly List<string> _order = new List<string>(); // the order of the projects on the left (dragged by hand)

        public PrintForm(UIApplication ui, ExportMode mode)
        {
            _ui = ui; _mode = mode;
            _docs = OpenDocs(ui);
            ShowInTaskbar = true; MinimizeBox = true;
            FormClosed += (s, e) => { if (Open[(int)_mode] == this) Open[(int)_mode] = null; Shared.Changed -= OnShared; };
            Shared.Changed += OnShared;
            Activated += (s, e) => { if (_setupOpen) { _setupOpen = false; _run.Run(app => ReadSetups(app)); } };

            Text = "AB EXPORT - " + Tool;
            // fits the screen (the buttons at the bottom were below the taskbar)
            Rectangle wa = Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            Size = new Size(Math.Min(1200, wa.Width - 40), Math.Min(800, wa.Height - 30));
            // every button stays on the screen however small the window is made
            MinimumSize = new Size(Math.Min(980, wa.Width - 40), Math.Min(640, wa.Height - 30));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = LinkTheme.Page; ForeColor = Color.Black; Font = LinkTheme.Body;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && _prev.Visible) { e.Handled = e.SuppressKeyPress = true; HidePreview(); } };
            Brand.SetIcon(this);

            // header: the AB Bridges bar with the Dark switch
            var head = new PagesHeader(Tool, Ifc ? "3D views and files" : "Sheets and files") { Active = 0 };

            // left: open projects and their sheets
            var left = Card("Open projects", out Panel lb);
            _search.Dock = DockStyle.None; _search.BackColor = Color.White; _search.ForeColor = Color.Black; _search.BorderStyle = BorderStyle.FixedSingle;
            _search.TextChanged += (s, e) => FillTree();
            var searchLbl = new Label { Height = 20, Text = "Search (number or name) · drag a project up / down to order:", ForeColor = Muted, AutoEllipsis = true };
            _tree.CheckBoxes = true; _tree.BackColor = Color.White; _tree.ForeColor = Color.Black; _tree.BorderStyle = BorderStyle.None;
            _tree.ItemHeight = 22; _tree.HideSelection = false; _tree.LineColor = Border;
            _tree.AfterCheck += (s, e) => { if (e.Action != TreeViewAction.Unknown && e.Node.Nodes.Count > 0) foreach (TreeNode n in e.Node.Nodes) n.Checked = e.Node.Checked; };
            _tree.NodeMouseDoubleClick += (s, e) => { if (e.Node.Tag is Item it) AddItems(new[] { it }); };
            // the projects are dragged up / down to put them in order (Sort by project follows this order)
            _tree.AllowDrop = true;
            _tree.ItemDrag += (s, e) => { if (e.Item is TreeNode n && n.Parent == null && n.Tag is Document) _tree.DoDragDrop(n, DragDropEffects.Move); };
            _tree.DragOver += (s, e) => e.Effect = e.Data.GetDataPresent(typeof(TreeNode)) ? DragDropEffects.Move : DragDropEffects.None;
            _tree.DragDrop += TreeDragDrop;
            var lbtn = new WrapRow { BackColor = Color.White };
            lbtn.Controls.Add(Btn("Add checked  ›", (s, e) => AddChecked(), 140, true));
            lbtn.Controls.Add(Btn("Add all of project", (s, e) => AddAllOfProject(), 150));
            lbtn.Controls.Add(Btn("+ " + Kind + " files…", (s, e) => AddPdfs(), 120));
            lbtn.Controls.Add(Btn("Refresh", (s, e) => _run.Run(app => RefreshDocs(app)), 90));
            lbtn.Controls.Add(Btn("Uncheck all", (s, e) => { foreach (TreeNode n in _tree.Nodes) { n.Checked = false; foreach (TreeNode c in n.Nodes) c.Checked = false; } }, 110));
            lb.Controls.Add(_tree); lb.Controls.Add(_search); lb.Controls.Add(searchLbl); lb.Controls.Add(lbtn);
            // placed by hand on every size: the buttons always at the bottom, the tree takes what is left
            lb.Layout += (s, e) =>
            {
                int W = lb.ClientSize.Width, H = lb.ClientSize.Height;
                searchLbl.SetBounds(0, 0, W, 20);
                _search.SetBounds(0, 20, W, _search.PreferredHeight);
                int rh = lbtn.Arrange(W);
                lbtn.SetBounds(0, Math.Max(0, H - rh), W, rh);
                int top = _search.Bottom + 4;
                _tree.SetBounds(0, top, W, Math.Max(30, H - rh - top));
            };

            // right: the delivery in order
            var right = Card(Cad ? $"Delivery  (one {Kind} for each line)" : "Delivery  (the order of the PDF)", out Panel rb);
            _list.View = View.Details; _list.FullRowSelect = true; _list.HideSelection = false;
            _list.BackColor = Color.White; _list.ForeColor = Color.Black; _list.BorderStyle = BorderStyle.None; _list.AllowDrop = true;
            _list.Columns.Add("#", 40); _list.Columns.Add("", 30); _list.Columns.Add("Project / file", 230); _list.Columns.Add("Sheet no.", 90); _list.Columns.Add("Name", 300); _list.Columns.Add("Size", 80);
            _list.Columns.Add("Bookmark", 280);
            // Sheet no., Name and Bookmark are typed by hand (double click, or F2 for the bookmark) - in the delivery only
            // 👁 after the number: the sheet alone, in place of the list (Esc closes it)
            _list.MouseClick += (s, e) =>
            {
                var h = _list.HitTest(e.Location);
                if (h.Item != null && h.SubItem != null && h.Item.SubItems.IndexOf(h.SubItem) == EyeCol) ShowPreview(h.Item);
            };
            _list.MouseDoubleClick += (s, e) =>
            {
                var h = _list.HitTest(e.Location);
                if (h.Item == null || h.SubItem == null) return;
                int c = h.Item.SubItems.IndexOf(h.SubItem);
                if (c == NumCol || c == NameCol || c == BmCol) StartEdit(h.Item, c);
            };
            _edit.Visible = false; _edit.BorderStyle = BorderStyle.FixedSingle;
            _edit.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; EndEdit(true); }
                else if (e.KeyCode == Keys.Escape) { e.Handled = e.SuppressKeyPress = true; EndEdit(false); }
            };
            _edit.Leave += (s, e) => EndEdit(true);
            _list.Controls.Add(_edit);
            _list.ColumnWidthChanged += (s, e) => EndEdit(true);
            _list.ItemDrag += (s, e) => _list.DoDragDrop(_list.SelectedItems.Cast<ListViewItem>().ToList(), DragDropEffects.Move);
            _list.DragEnter += ListDragOver; _list.DragOver += ListDragOver; _list.DragDrop += ListDragDrop;
            _list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete) RemoveSel();
                else if (e.KeyCode == Keys.F2 && _list.SelectedItems.Count > 0) StartEdit(_list.SelectedItems[0], BmCol);
            };
            var rbtn = new WrapRow { BackColor = Color.White };
            rbtn.Controls.Add(Btn("↑", (s, e) => MoveSel(-1), 40));
            rbtn.Controls.Add(Btn("↓", (s, e) => MoveSel(1), 40));
            rbtn.Controls.Add(Btn("Remove", (s, e) => RemoveSel(), 80));
            rbtn.Controls.Add(Btn("Sort by project", (s, e) => SortBy(true), 120));
            rbtn.Controls.Add(Btn("Sort by sheet no.", (s, e) => SortBy(false), 125));
            rbtn.Controls.Add(Btn("Clear", (s, e) => { _list.Items.Clear(); Renumber(); }, 60));
            rbtn.Controls.Add(Btn("Save set…", (s, e) => SaveSet(), 85));
            rbtn.Controls.Add(Btn("Load set…", (s, e) => LoadSet(), 85));
            rbtn.Controls.Add(Btn("Reset", (s, e) => ResetAll(), 70));
            // the number of sheets of every model in the delivery, and the total
            _count.Height = 44; _count.ForeColor = Color.FromArgb(31, 58, 95); _count.BackColor = Color.FromArgb(234, 240, 248);
            _count.Padding = new Padding(8, 4, 8, 4); _count.Font = LinkTheme.Bold; _count.AutoEllipsis = true;
            var hint = new Label { Height = 20, ForeColor = Muted, AutoEllipsis = true, Text = "Drag the rows up / down (or " + Kind + " files onto the list) · Del removes · double click Sheet no. / Name / Bookmark to change it (only in the export, not in Revit)" };
            BuildPreview();
            rb.Controls.Add(_prev);
            rb.Controls.Add(_list); rb.Controls.Add(_count); rb.Controls.Add(rbtn); rb.Controls.Add(hint);
            rb.Layout += (s, e) =>
            {
                int W = rb.ClientSize.Width, H = rb.ClientSize.Height;
                hint.SetBounds(0, 0, W, 20);
                int rh = rbtn.Arrange(W);
                rbtn.SetBounds(0, Math.Max(0, H - rh), W, rh);
                _count.SetBounds(0, Math.Max(0, H - rh - 44), W, 44);
                _list.SetBounds(0, 22, W, Math.Max(30, H - rh - 44 - 22));
                _prev.SetBounds(0, 0, W, H);
            };

            var split = new SplitContainer { Dock = DockStyle.Fill, BackColor = LinkTheme.Page, SplitterWidth = 8 };
            split.Panel1.Controls.Add(left); split.Panel2.Controls.Add(right);
            split.Panel1.Padding = new Padding(12, 12, 0, 0); split.Panel2.Padding = new Padding(0, 12, 12, 0);
            Shown += (s, e) => { try { split.Panel1MinSize = 260; split.Panel2MinSize = 420; split.SplitterDistance = (int)(split.Width * 0.38); } catch { } };

            // bottom: output
            var foot = new Panel { Dock = DockStyle.Bottom, Height = 164, BackColor = LinkTheme.Page, Padding = new Padding(12) };
            var out1 = Card("Output", out Panel ob); out1.Dock = DockStyle.Fill;
            Lbl(ob, "Folder", 0, 4); Fld(ob, _folder, 80, 0, 520);
            var br = Btn("Browse…", (s, e) => { using (var d = new FolderBrowserDialog { SelectedPath = _folder.Text }) if (d.ShowDialog(this) == DialogResult.OK) _folder.Text = d.SelectedPath; }, 90);
            br.Location = new Point(608, -1); ob.Controls.Add(br);
            var fileLbl = Lbl(ob, "File name", 0, 36); Fld(ob, _file, 80, 32, 520);
            var pdfLbl = new Label { Text = ".pdf", Location = new Point(606, 36), AutoSize = true, ForeColor = Muted };
            ob.Controls.Add(pdfLbl);
            // the naming convention of the bookmarks: the formula here, Edit… opens its window
            var nameLbl = Lbl(ob, "Naming", 0, 68); Fld(ob, _namePrev, 80, 64, 520);
            _namePrev.ReadOnly = true; _namePrev.Text = Naming.Formula(Naming.Parts);
            var ed = Btn("Edit…", (s, e) => EditNaming(), 90);
            ed.Location = new Point(608, 63); ob.Controls.Add(ed);
            Chk(ob, _one, "Combined sheets", 720, 0, true);
            Chk(ob, _each, "A PDF for each sheet / file", 720, 24, false);
            Chk(ob, _open, "Open the folder after", 720, 48, true);
            var setLbl = new Label { Text = Ifc ? "IFC version" : Cad ? Kind + " setup" : "Print setting", Location = new Point(950, 4), AutoSize = true, Font = LinkTheme.Bold, ForeColor = Brand.Navy };
            ob.Controls.Add(setLbl);
            // Setup…: Revit's own window (Modify DWG/DXF Export Setup, or Print Setup) for the project in front
            var setBtn = Btn("Setup…", (s, e) => OpenRevitSetup(), 70);
            ob.Controls.Add(setBtn);
            _setup.Location = new Point(950, 24); _setup.Width = 180; _setup.DropDownStyle = ComboBoxStyle.DropDownList;
            _setup.BackColor = Color.White; _setup.ForeColor = Color.Black;
            foreach (string n in SetupList()) _setup.Items.Add(n);
            _setup.SelectedIndex = 0;
            _setup.DropDownWidth = 320;
            ob.Controls.Add(_setup);
            // the fields stretch with the window, the options keep to the right: nothing goes out of sight
            ob.Layout += (s, e) =>
            {
                int W = ob.Width, rightW = 420;
                int fw = Math.Max(150, W - rightW - 80 - 110);
                _folder.Width = fw; _file.Width = fw; _namePrev.Width = fw;
                br.Left = 80 + fw + 8; ed.Left = 80 + fw + 8; pdfLbl.Left = 80 + fw + 6;
                int cx = Math.Max(br.Right + 16, W - rightW + 10);
                _one.Left = cx; _each.Left = cx; _open.Left = cx;
                int sx = cx + 225;
                setLbl.Left = sx; _setup.Left = sx; _setup.Width = Math.Max(120, W - sx - 4 - 76);
                setBtn.Location = new Point(_setup.Right + 6, 22);
            };
            // Export CAD: one DWG for each line, named by its bookmark - no file name, no combined file
            if (Cad)
            {
                fileLbl.Visible = _file.Visible = pdfLbl.Visible = _one.Visible = _each.Visible = false;
                _one.Checked = false; _each.Checked = true;
                nameLbl.Top = 36; _namePrev.Top = 32; ed.Top = 31;
            }
            // Export IFC: each file is named by its Name (the project, changed by double click): no naming, no bookmark
            if (Ifc)
            {
                nameLbl.Visible = _namePrev.Visible = ed.Visible = false;
                _list.Columns[BmCol].Width = 0;
                _list.Columns[NumCol].Width = 0;
                _list.Columns[SizeCol].Text = "3D view";
            }
            foot.Controls.Add(out1);

            // bottom bar: the status and the green progress bar on the left, Close / Create PDF on the right
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 54, BackColor = LinkTheme.Page };
            _status.AutoSize = false; _status.ForeColor = Muted;
            _create = Btn(Cad ? $"Export {Kind}  ›" : "Create PDF  ›", (s, e) => Create(), 140, true);
            _close = Btn("Close", (s, e) => Close(), 90);
            bar.Controls.Add(_status); bar.Controls.Add(_bar); bar.Controls.Add(_create); bar.Controls.Add(_close);
            bar.Layout += (s, e) =>
            {
                _create.Location = new Point(bar.Width - 154, 13); _close.Location = new Point(bar.Width - 252, 13);
                int w = Math.Max(100, bar.Width - 290);
                _status.Location = new Point(14, 6); _status.Size = new Size(w, 20);
                _bar.Location = new Point(14, 28); _bar.Size = new Size(w, 16);
            };

            Controls.Add(split); Controls.Add(foot); Controls.Add(bar); Controls.Add(head);
            Shown += (s, e) => DarkMode.Apply(this);              // dark by default, the switch at the top right

            Document active = ui.ActiveUIDocument?.Document;
            _folder.Text = active != null && !string.IsNullOrEmpty(active.PathName) ? Path.GetDirectoryName(active.PathName) : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            _file.Text = (active != null ? Exporter.Safe(active.Title) + " - " : "") + "Delivery " + DateTime.Now.ToString("yyyy-MM-dd");
            _order.AddRange(_docs.Select(d => d.Title));
            FillTree();
            Renumber();
        }

        // ---------------------------------------------------------------- looks
        private static Panel Card(string title, out Panel body)
        {
            var c = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(12, 34, 12, 10) };
            c.Paint += (s, e) => { using (var p = new Pen(DarkMode.Dark ? DarkMode.DLine : Border)) e.Graphics.DrawRectangle(p, 0, 0, c.Width - 1, c.Height - 1); };
            c.Controls.Add(new Label { Text = title, Font = LinkTheme.Bold, ForeColor = Brand.Navy, AutoSize = true, Location = new Point(12, 9) });
            body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            c.Controls.Add(body);
            return c;
        }

        private static Button Btn(string text, EventHandler click, int w, bool primary = false)
        {
            var b = new LinkButton(text, 0, 0, w, primary ? LinkLook.Primary : LinkLook.Normal) { Margin = new Padding(0, 0, 6, 6) };
            b.Click += click;
            return b;
        }
        private static Label Lbl(Control p, string t, int x, int y)
        {
            var l = new Label { Text = t, Location = new Point(x, y), AutoSize = true, Font = LinkTheme.Bold, ForeColor = Brand.Navy };
            p.Controls.Add(l);
            return l;
        }

        private List<string> SetupList() =>
            _mode == ExportMode.Ifc ? Exporter.IfcSetups() : _mode == ExportMode.Dgn ? Exporter.DgnSetups(_docs)
            : _mode == ExportMode.Cad ? Exporter.DwgSetups(_docs) : Exporter.Setups(_docs);

        // ---- preview: the sheet alone in place of the list, as it will come out (Esc closes it)
        private readonly Panel _prev = new Panel();
        private readonly PictureBox _pic = new PictureBox();
        private readonly Label _prevTitle = new Label();
        private static readonly Font EyeFont = new Font("Segoe UI Emoji", 9f);
        private string Eye(Item it) => it.IsPdf && !it.PdfPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "" : "👁";

        private void BuildPreview()
        {
            _prev.Visible = false; _prev.BackColor = Color.White;
            var top = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.White };
            _prevTitle.Dock = DockStyle.Fill; _prevTitle.Font = LinkTheme.Bold; _prevTitle.ForeColor = Brand.Navy; _prevTitle.TextAlign = ContentAlignment.MiddleLeft; _prevTitle.AutoEllipsis = true;
            var close = Btn("Close  (Esc)", (s, e) => HidePreview(), 100);
            close.Dock = DockStyle.Right;
            top.Controls.Add(_prevTitle); top.Controls.Add(close);
            _pic.Dock = DockStyle.Fill; _pic.SizeMode = PictureBoxSizeMode.Zoom; _pic.BackColor = Color.FromArgb(232, 234, 238);
            _prev.Controls.Add(_pic); _prev.Controls.Add(top);
        }

        private void HidePreview()
        {
            _prev.Visible = false;
            var old = _pic.Image; _pic.Image = null; old?.Dispose();
            _list.Focus();
        }

        private void ShowPreview(ListViewItem lv)
        {
            EndEdit(true);
            var it = (Item)lv.Tag;
            if (Eye(it).Length == 0) { Say("A " + Kind + " file has no preview."); return; }
            string setup = (string)_setup.SelectedItem;
            _prevTitle.Text = "  " + lv.Text + "   " + it.Mark + "   -   " + (it.View != null ? "3D view " + it.Size : Cad ? "sheet size" : setup);
            var old = _pic.Image; _pic.Image = null; old?.Dispose();
            _prev.Visible = true; _prev.BringToFront(); DarkMode.Apply(_prev);
            Say("Making the preview…"); Pump();
            _run.Run(app =>
            {
                string tmp = Path.Combine(Path.GetTempPath(), "ABExport_prev");
                try
                {
                    Directory.CreateDirectory(tmp);
                    string pdf = null; int page = 0; Bitmap bmp = null;
                    if (it.IsPdf) { pdf = it.PdfPath; page = Math.Max(0, it.Page - 1); }
                    else if (it.View != null)
                    {
                        // a 3D view: its picture as Revit shows it
                        if (!Alive(it)) throw new Exception("the project is closed");
                        var io = new ImageExportOptions
                        {
                            ExportRange = ExportRange.SetOfViews, FilePath = Path.Combine(tmp, "preview_" + Guid.NewGuid().ToString("N").Substring(0, 6)),
                            ZoomType = ZoomFitType.FitToPage, PixelSize = Math.Max(1200, _pic.Width * 2),
                            HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG
                        };
                        io.SetViewsAndSheets(new List<ElementId> { it.View.Id });
                        it.Doc.ExportImage(io);
                        string png = Directory.GetFiles(tmp, "preview_*.png").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                        if (png == null) throw new Exception("Revit made no picture of the view");
                        using (var b = new Bitmap(png)) bmp = new Bitmap(b);
                    }
                    else
                    {
                        if (!Alive(it)) throw new Exception("the project is closed");
                        Exporter.All = _docs.ToList();
                        // as it will be printed: the print setting chosen (in Export CAD: the sheet size)
                        pdf = Exporter.ExportSheet(it.Doc, it.Sheet, tmp, "preview_" + Guid.NewGuid().ToString("N").Substring(0, 6), Cad ? Exporter.SheetSize : setup);
                    }
                    if (bmp == null) bmp = PdfView.Render(pdf, page, Math.Max(800, _pic.Width * 2), Math.Max(600, _pic.Height * 2));
                    if (!_prev.Visible) { bmp.Dispose(); return; }
                    var was = _pic.Image; _pic.Image = bmp; was?.Dispose();
                    Say("Preview: " + it.Mark + "   (Esc closes it)");
                }
                catch (Exception ex) { Say("No preview: " + ex.Message); }
                finally { try { foreach (string f in Directory.GetFiles(tmp, "preview_*")) File.Delete(f); } catch { } }
            });
        }

        // ---- Revit's setup window; when it is closed (this window comes to the front again) the list is read again
        private bool _setupOpen;

        private void OpenRevitSetup()
        {
            _run.Run(app =>
            {
                if (app.ActiveUIDocument == null || app.ActiveUIDocument.Document.IsFamilyDocument) { Say("Open a project in front first (the setup is made in it)."); return; }
                string[] want = _mode == ExportMode.Cad ? new[] { "ExportSetupsDWGDXF", "ExportSetupDWG", "ExportOptionsDWG" }
                    : _mode == ExportMode.Dgn ? new[] { "ExportSetupsDGN", "ExportSetupDGN", "ExportOptionsDGN" }
                    : _mode == ExportMode.Ifc ? new[] { "ExportIFCOptions", "ExportOptionsIFC", "IFCOptions", "ExportIFC" }
                    : new[] { "PrintSetup", "PrinterSetup" };
                PostableCommand? pc = null;
                foreach (string n in Enum.GetNames(typeof(PostableCommand)))
                {
                    string k = n.Replace("_", "");
                    if (want.Any(w => k.Equals(w, StringComparison.OrdinalIgnoreCase))) { pc = (PostableCommand)Enum.Parse(typeof(PostableCommand), n); break; }
                }
                if (pc == null && Cad)   // another name in this Revit: the command with Setup / Option and DWG, DGN or IFC in it
                    foreach (string n in Enum.GetNames(typeof(PostableCommand)))
                        if ((n.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Option", StringComparison.OrdinalIgnoreCase) >= 0)
                            && n.IndexOf(Kind, StringComparison.OrdinalIgnoreCase) >= 0) { pc = (PostableCommand)Enum.Parse(typeof(PostableCommand), n); break; }
                if (pc == null) { Say("This Revit has no command for that window - open it from Revit (" + (Cad ? "File > Export > Options > " + Kind : "File > Print > Setup") + ")."); return; }
                try
                {
                    app.PostCommand(RevitCommandId.LookupPostableCommandId(pc.Value));
                    _setupOpen = true;
                    Say("The setup window of " + app.ActiveUIDocument.Document.Title + " - when you close it, the list is read again.");
                }
                catch (Exception ex) { Say("Could not open it: " + ex.Message); }
            });
        }

        private void ReadSetups(UIApplication app)
        {
            _docs = Ordered(OpenDocs(app));
            var before = new HashSet<string>(_setup.Items.Cast<string>());
            object sel = _setup.SelectedItem;
            _setup.Items.Clear();
            foreach (string n in SetupList()) _setup.Items.Add(n);
            string added = _setup.Items.Cast<string>().FirstOrDefault(n => !before.Contains(n));
            _setup.SelectedItem = added ?? (sel != null && _setup.Items.Contains(sel) ? sel : _setup.Items[0]);
            if (added != null) Say("New setup: " + added);
        }

        // the other window changed a number / name / bookmark (reauto: the bookmarks were made again)
        private void OnShared(object from, bool reauto)
        {
            if (from == this || IsDisposed) return;
            try { foreach (ListViewItem lv in _list.Items) { if (reauto) ReAuto(lv); else MarkLook(lv); } } catch { }
        }
        private static void Fld(Control p, TextBox tb, int x, int y, int w)
        {
            tb.Location = new Point(x, y); tb.Width = w; tb.BackColor = Color.White; tb.ForeColor = Color.Black; tb.BorderStyle = BorderStyle.FixedSingle;
            p.Controls.Add(tb);
        }
        private static void Chk(Control p, CheckBox c, string t, int x, int y, bool on)
        {
            c.Text = t; c.Location = new Point(x, y); c.AutoSize = true; c.Checked = on; c.ForeColor = Color.Black;
            p.Controls.Add(c);
        }

        private static List<Document> OpenDocs(UIApplication ui) =>
            ui.Application.Documents.Cast<Document>().Where(d => !d.IsFamilyDocument && !d.IsLinked).ToList();

        // Refresh: the projects open now, their sheets and print settings; lines of a closed project are marked
        private void RefreshDocs(UIApplication app)
        {
            _docs = Ordered(OpenDocs(app));
            object sel = _setup.SelectedItem;
            _setup.Items.Clear();
            foreach (string n in SetupList()) _setup.Items.Add(n);
            _setup.SelectedItem = sel != null && _setup.Items.Contains(sel) ? sel : _setup.Items[0];
            FillTree();
            MarkClosed();
            Say("Refreshed: " + _docs.Count + " project(s) open.");
        }

        // the projects in the order dragged on the left; new ones at the end
        private List<Document> Ordered(List<Document> docs)
        {
            foreach (Document d in docs) if (!_order.Contains(d.Title)) _order.Add(d.Title);
            return docs.OrderBy(d => _order.IndexOf(d.Title)).ToList();
        }

        private void TreeDragDrop(object s, DragEventArgs e)
        {
            var n = e.Data.GetData(typeof(TreeNode)) as TreeNode;
            if (n == null || !(n.Tag is Document)) return;
            TreeNode over = _tree.GetNodeAt(_tree.PointToClient(new Point(e.X, e.Y)));
            while (over?.Parent != null) over = over.Parent;
            int to = over == null ? _tree.Nodes.Count - 1 : over.Index;
            if (over == n || to < 0) return;
            _tree.BeginUpdate();
            _tree.Nodes.Remove(n);
            _tree.Nodes.Insert(Math.Min(to, _tree.Nodes.Count), n);
            _tree.EndUpdate();
            _tree.SelectedNode = n;
            var d = (Document)n.Tag;
            _docs.Remove(d); _docs.Insert(Math.Min(n.Index, _docs.Count), d);
            _order.Clear(); _order.AddRange(_docs.Select(x => x.Title));
        }

        private static bool Alive(Item it)
        {
            try { return it.IsPdf || (it.Doc != null && it.Doc.IsValidObject && (it.Sheet != null ? it.Sheet.IsValidObject : it.View != null && it.View.IsValidObject)); }
            catch { return false; }
        }

        private void MarkClosed()
        {
            foreach (ListViewItem lv in _list.Items)
                if (!Alive((Item)lv.Tag)) { lv.ForeColor = Color.FromArgb(178, 34, 34); lv.SubItems[ProjCol].Text = "(project closed)"; foreach (ListViewItem.ListViewSubItem si in lv.SubItems) si.ForeColor = lv.ForeColor; }
        }

        // ---------------------------------------------------------------- left: the open projects
        private void FillTree()
        {
            string q = _search.Text.Trim();
            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            foreach (Document d in _docs)
            {
                if (Ifc) { FillViews(d, q); continue; }
                var sheets = new FilteredElementCollector(d).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                    .Where(s => !s.IsPlaceholder && !s.IsTemplate)
                    .OrderBy(s => s.SheetNumber, new NaturalCompare()).ToList();
                var dn = new TreeNode($"{d.Title}   ({sheets.Count} sheets)") { Tag = d, NodeFont = new Font("Segoe UI Semibold", 9.5f) };
                foreach (ViewSheet s in sheets)
                {
                    if (q.Length > 0 && s.SheetNumber.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && s.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var it = new Item { Doc = d, Sheet = s, Size = Exporter.SizeOf(s) };
                    dn.Nodes.Add(new TreeNode($"{s.SheetNumber}  {s.Name}   [{it.Size}]") { Tag = it });
                }
                _tree.Nodes.Add(dn);
                if (q.Length > 0 || _docs.Count == 1) dn.Expand();
            }
            if (_docs.Count == 0) _tree.Nodes.Add(new TreeNode("No project is open."));
            _tree.EndUpdate();
        }

        // Export IFC: the 3D views of the project ({3D} first)
        private void FillViews(Document d, string q)
        {
            var views = new FilteredElementCollector(d).OfClass(typeof(View3D)).Cast<View3D>()
                .Where(v => !v.IsTemplate)
                .OrderBy(v => v.Name == "{3D}" ? 0 : 1).ThenBy(v => v.Name, new NaturalCompare()).ToList();
            var dn = new TreeNode($"{d.Title}   ({views.Count} 3D views)") { Tag = d, NodeFont = new Font("Segoe UI Semibold", 9.5f) };
            foreach (View3D v in views)
            {
                if (q.Length > 0 && v.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var it = new Item { Doc = d, View = v, Size = v.Name };
                dn.Nodes.Add(new TreeNode(v.Name) { Tag = it });
            }
            _tree.Nodes.Add(dn);
            if (q.Length > 0 || _docs.Count == 1) dn.Expand();
        }

        private void AddChecked()
        {
            var items = _tree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).Where(n => n.Checked).Select(n => n.Tag).OfType<Item>().ToList();
            if (items.Count == 0) { Say("Tick sheets on the left first (or the project to tick all its sheets)."); return; }
            AddItems(items);
        }

        private void AddAllOfProject()
        {
            TreeNode n = _tree.SelectedNode;
            while (n?.Parent != null) n = n.Parent;
            if (n == null && _tree.Nodes.Count == 1) n = _tree.Nodes[0];
            if (n == null) { Say("Click a project on the left first."); return; }
            var all = n.Nodes.Cast<TreeNode>().Select(x => x.Tag).OfType<Item>().ToList();
            // Export IFC: the whole project = its {3D} view
            if (Ifc) all = all.Where(x => x.View != null && x.View.Name == "{3D}").DefaultIfEmpty(all.FirstOrDefault()).Where(x => x != null).ToList();
            AddItems(all);
        }

        private void AddPdfs()
        {
            using (var d = new OpenFileDialog { Filter = Kind + " files (*" + Ext + ")|*" + Ext, Multiselect = true, Title = Kind + " files to add to the delivery" })
                if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames);
        }

        private void AddFiles(IEnumerable<string> files) =>
            AddItems(files.Where(f => f.EndsWith(Ext, StringComparison.OrdinalIgnoreCase) && File.Exists(f)).SelectMany(Exporter.FileItems));

        // ---------------------------------------------------------------- right: the delivery
        private void AddItems(IEnumerable<Item> items, int at = -1)
        {
            var have = new HashSet<string>(_list.Items.Cast<ListViewItem>().Select(x => ((Item)x.Tag).Key));
            int added = 0, twice = 0;
            foreach (Item it in items)
            {
                if (!have.Add(it.Key)) { twice++; continue; }
                if (it.Auto == null) try { it.Auto = Naming.Eval(it); } catch { }
                var lv = new ListViewItem(new[] { "", Eye(it), it.Project, it.ShowNumber, it.ShowName, it.Size, it.Mark }) { Tag = it };
                if (it.IsPdf) lv.ForeColor = Color.FromArgb(178, 34, 34);      // a file from this computer: another colour
                MarkLook(lv);
                if (at >= 0 && at <= _list.Items.Count) _list.Items.Insert(at++, lv); else _list.Items.Add(lv);
                added++;
            }
            Renumber();
            if (twice > 0) Say($"{added} added · {twice} already in the delivery (not added twice).");
        }

        private void ListDragOver(object s, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.Copy; return; }
            e.Effect = e.Data.GetDataPresent(typeof(List<ListViewItem>)) ? DragDropEffects.Move : DragDropEffects.None;
            Point p = _list.PointToClient(new Point(e.X, e.Y));
            var over = _list.GetItemAt(p.X, p.Y);
            _list.InsertionMark.Index = over?.Index ?? -1;
        }

        private void ListDragDrop(object s, DragEventArgs e)
        {
            Point p = _list.PointToClient(new Point(e.X, e.Y));
            var over = _list.GetItemAt(p.X, p.Y);
            int at = over?.Index ?? _list.Items.Count;
            _list.InsertionMark.Index = -1;
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                AddItems(files.Where(f => f.EndsWith(Ext, StringComparison.OrdinalIgnoreCase) && File.Exists(f)).SelectMany(Exporter.FileItems), at);
                return;
            }
            var moving = e.Data.GetData(typeof(List<ListViewItem>)) as List<ListViewItem>;
            if (moving == null || moving.Count == 0) return;
            if (over != null && moving.Contains(over)) return;
            int before = moving.Count(m => m.Index < at);
            foreach (var m in moving) _list.Items.Remove(m);
            at = Math.Max(0, Math.Min(_list.Items.Count, at - before));
            foreach (var m in moving) { _list.Items.Insert(at++, m); m.Selected = true; }
            Renumber();
        }

        private void MoveSel(int dir)
        {
            var sel = _list.SelectedItems.Cast<ListViewItem>().OrderBy(x => x.Index).ToList();
            if (sel.Count == 0) return;
            if (dir < 0 && sel[0].Index == 0) return;
            if (dir > 0 && sel[sel.Count - 1].Index == _list.Items.Count - 1) return;
            if (dir > 0) sel.Reverse();
            foreach (var it in sel) { int i = it.Index; _list.Items.RemoveAt(i); _list.Items.Insert(i + dir, it); it.Selected = true; }
            Renumber();
        }

        private void RemoveSel()
        {
            foreach (ListViewItem it in _list.SelectedItems.Cast<ListViewItem>().ToList()) _list.Items.Remove(it);
            Renumber();
        }

        // by project: the projects in the order of the left list, sheets by number inside; by sheet no.: all by number. PDF files stay in place.
        private void SortBy(bool project)
        {
            var all = _list.Items.Cast<ListViewItem>().ToList();
            var sheets = all.Where(x => !((Item)x.Tag).IsPdf).ToList();
            // the projects in the order they are on the left (dragged by hand), then any other in the order they come
            var projOrder = _docs.Select(d => d.Title).Concat(sheets.Select(x => ((Item)x.Tag).Project)).Distinct().ToList();
            var cmp = new NaturalCompare();
            var sorted = project
                ? sheets.OrderBy(x => projOrder.IndexOf(((Item)x.Tag).Project)).ThenBy(x => ((Item)x.Tag).ShowNumber, cmp).ToList()
                : sheets.OrderBy(x => ((Item)x.Tag).ShowNumber, cmp).ThenBy(x => ((Item)x.Tag).Project).ToList();
            var result = new List<ListViewItem>();
            int k = 0;
            foreach (var x in all) result.Add(((Item)x.Tag).IsPdf ? x : sorted[k++]);
            _list.Items.Clear(); _list.Items.AddRange(result.ToArray());
            Renumber();
        }

        private void Renumber()
        {
            var items = _list.Items.Cast<ListViewItem>().Select(x => (Item)x.Tag).ToList();
            for (int i = 0; i < _list.Items.Count; i++) _list.Items[i].Text = (i + 1).ToString();
            int sheets = items.Count(x => !x.IsPdf), pdfs = items.Count(x => x.IsPdf);
            int pdfPages = items.Where(x => x.IsPdf).Sum(x => { int n; return int.TryParse((x.Size ?? "").Split(' ')[0], out n) ? n : 0; });
            // sheets of every model (in the order they come in the delivery) and the total
            var per = items.Where(x => !x.IsPdf).GroupBy(x => x.Project).Select(g => $"{g.Key}: {g.Count()}");
            string line1 = string.Join("    ·    ", per.Concat(pdfs > 0 ? new[] { Cad ? $"{Kind} files: {pdfs}" : $"PDF files: {pdfs} ({pdfPages} pages)" } : new string[0]));
            _count.Text = items.Count == 0 ? "Nothing in the delivery yet." :
                line1 + "\r\n" + $"TOTAL:  {sheets} {(Ifc ? "3D view(s)" : "sheet(s)")}" + (pdfs > 0 ? (Cad ? $"  +  {pdfs} {Kind} file(s)  =  {sheets + pdfs} file(s)" : $"  +  {pdfs} PDF file(s)  =  {sheets + pdfPages} page(s)") : "");
            Say(items.Count == 0 ? $"Tick {(Ifc ? "3D views" : "sheets")} on the left and Add, or add {Kind} files - then put them in order and {(Cad ? "Export " + Kind : "Create PDF")}."
                                 : $"{sheets} sheet(s) · {pdfs} {Kind} file(s) in the delivery");
        }

        private void Say(string s) { _status.Text = s; _status.Refresh(); }

        private void SaveSet()
        {
            if (_list.Items.Count == 0) return;
            using (var d = new SaveFileDialog { Filter = "AB EXPORT set (*.abexport)|*.abexport", FileName = _file.Text + ".abexport", InitialDirectory = _folder.Text })
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    Exporter.SaveSet(d.FileName, _list.Items.Cast<ListViewItem>().Select(x => (Item)x.Tag));
                    Say("Set saved: " + d.FileName);
                }
        }

        private void LoadSet()
        {
            using (var d = new OpenFileDialog { Filter = "AB EXPORT set (*.abexport;*.abprint)|*.abexport;*.abprint", InitialDirectory = _folder.Text })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var missing = new List<string>();
                var items = Exporter.LoadSet(d.FileName, _docs, missing);
                // files of the other kind (a PDF in Export CAD, a DWG in PDF Print) are left out
                foreach (var x in items.Where(x => x.IsPdf && !x.PdfPath.EndsWith(Ext, StringComparison.OrdinalIgnoreCase)).ToList()) { missing.Add(x.PdfPath + " (not a " + Kind + " file)"); items.Remove(x); }
                // sheets in Export IFC, 3D views elsewhere: left out
                foreach (var x in items.Where(x => !x.IsPdf && (Ifc ? x.View == null : x.Sheet == null)).ToList()) { missing.Add(x.Project + " : " + (Ifc ? "a sheet (not a 3D view)" : "a 3D view (not a sheet)")); items.Remove(x); }
                _list.Items.Clear();
                AddItems(items);
                Shared.Touch(this, false);
                _file.Text = Path.GetFileNameWithoutExtension(d.FileName);
                if (missing.Count > 0) MessageBox.Show(this, "Not found (left out):\n" + string.Join("\n", missing.Take(30)), Text);
            }
        }

        // while printing: the window stays visible and in front (Revit takes the focus when it exports), the buttons wait
        private void Busy(bool on)
        {
            TopMost = on;
            foreach (Control c in new Control[] { _create, _close, _tree, _search }) if (c != null) c.Enabled = !on;
            _list.AllowDrop = !on;
            if (on) { Show(); Activate(); }
        }

        private void Pump()
        {
            try { if (!Visible) Show(); Refresh(); System.Windows.Forms.Application.DoEvents(); } catch { }
        }

        // ---------------------------------------------------------------- typed by hand: Sheet no., Name, Bookmark (only in the PDF, never in Revit)
        // a cell typed by hand shows in orange
        private void MarkLook(ListViewItem lv)
        {
            var it = (Item)lv.Tag;
            while (lv.SubItems.Count <= BmCol) lv.SubItems.Add("");
            lv.SubItems[NumCol].Text = it.ShowNumber; lv.SubItems[NameCol].Text = it.ShowName; lv.SubItems[BmCol].Text = it.Mark;
            // every cell has its own look here (the 👁 has its own font); a file from this computer keeps its colour
            lv.UseItemStyleForSubItems = false;
            for (int c = 0; c < lv.SubItems.Count; c++) { lv.SubItems[c].ResetStyle(); if (it.IsPdf) lv.SubItems[c].ForeColor = Color.FromArgb(178, 34, 34); }
            lv.SubItems[EyeCol].Text = Eye(it);
            lv.SubItems[EyeCol].Font = EyeFont;
            if (it.NumberEdit != null) lv.SubItems[NumCol].ForeColor = Brand.Accent;
            if (it.NameEdit != null) lv.SubItems[NameCol].ForeColor = Brand.Accent;
            if (!string.IsNullOrEmpty(it.Bookmark)) lv.SubItems[BmCol].ForeColor = Brand.Accent;
        }

        private ListViewItem _editing;
        private int _editCol;

        private void StartEdit(ListViewItem lv, int col)
        {
            EndEdit(true);
            _editing = lv; _editCol = col;
            Rectangle r = lv.SubItems[col].Bounds;
            _edit.BackColor = DarkMode.Dark ? DarkMode.DInput : Color.White;
            _edit.ForeColor = DarkMode.Dark ? DarkMode.DInk : Color.Black;
            _edit.Font = _list.Font;
            _edit.Bounds = new Rectangle(r.X, r.Y, Math.Max(80, r.Width), r.Height);
            _edit.Text = lv.SubItems[col].Text;
            _edit.Visible = true; _edit.BringToFront(); _edit.Focus(); _edit.SelectAll();
        }

        private void EndEdit(bool keep)
        {
            ListViewItem lv = _editing;
            if (lv == null) return;
            _editing = null;
            _edit.Visible = false;
            if (!keep || lv.ListView == null) return;
            var it = (Item)lv.Tag;
            string t = _edit.Text.Trim();
            if (_editCol == NumCol) it.NumberEdit = t == it.Number ? null : t;
            else if (_editCol == NameCol) it.NameEdit = t == it.Name ? null : t;
            else it.Bookmark = t.Length == 0 || t == it.Auto ? null : t;      // empty: back to the naming convention
            MarkLook(lv);
            if (_editCol == NumCol) Renumber();
            Shared.Touch(this, false);
        }

        // Reset: every line as it came (number and name from Revit / the file name, bookmark from the naming convention)
        private void ResetAll()
        {
            EndEdit(false);
            if (_list.Items.Count == 0) return;
            if (MessageBox.Show(this, "Put every line back as it came?\n(Sheet no. and Name from Revit, Bookmark from the naming convention)", "AB EXPORT", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            foreach (ListViewItem lv in _list.Items)
            {
                var it = (Item)lv.Tag;
                it.NumberEdit = null; it.NameEdit = null; it.Bookmark = null;
                ReAuto(lv);
            }
            Say("Every line is back as it came.");
            Shared.Touch(this, true);
        }

        private void ReAuto(ListViewItem lv)
        {
            var it = (Item)lv.Tag;
            try { it.Auto = Naming.Eval(it); } catch { }
            MarkLook(lv);
        }

        // the window of the naming convention; OK makes every bookmark again from it (and it is the default the next time)
        private void EditNaming()
        {
            EndEdit(true);
            var names = Naming.ParamNames(_docs);
            Item sample = _list.Items.Cast<ListViewItem>().Select(x => (Item)x.Tag).FirstOrDefault(x => !x.IsPdf && Alive(x))
                ?? _tree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).Select(n => n.Tag).OfType<Item>().FirstOrDefault(Alive);
            using (var f = new NamingForm(Naming.Parts, names, p => sample == null ? "" : sample.ShowNumber + "   →   " + Naming.Eval(sample, p)))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Result == null) return;
                Naming.Save(f.Result);
            }
            _namePrev.Text = Naming.Formula(Naming.Parts);
            foreach (ListViewItem lv in _list.Items) { ((Item)lv.Tag).Bookmark = null; ReAuto(lv); }
            Shared.Touch(this, true);
            Say("Naming convention saved - every bookmark made again: " + _namePrev.Text);
        }

        // ---------------------------------------------------------------- Create PDF
        private void Create() => _run.Run(app => CreateNow());

        private void CreateNow()
        {
            MarkClosed();
            var items = _list.Items.Cast<ListViewItem>().Select(x => (Item)x.Tag).ToList();
            if (items.Count == 0) { Say("The delivery is empty."); return; }
            if (Cad) { ExportCadNow(items); return; }
            if (!_one.Checked && !_each.Checked) { Say("Tick \"Combined sheets\" or \"A PDF for each sheet\"."); return; }
            string folder = _folder.Text.Trim();
            try { Directory.CreateDirectory(folder); } catch { Say("The output folder is not valid."); return; }
            string name = Exporter.Safe(_file.Text.Trim().Length > 0 ? _file.Text.Trim() : "Delivery");
            string combined = Path.Combine(folder, name + ".pdf");
            if (_one.Checked && File.Exists(combined) &&
                MessageBox.Show(this, name + ".pdf is already there. Replace it?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            string setup = (string)_setup.SelectedItem;
            Exporter.All = _docs.ToList();
            Exporter.Notes.Clear();

            string tmp = Path.Combine(Path.GetTempPath(), "ABExport_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            var parts = new List<string>();
            var marks = new List<string>();      // the bookmark of every part in the combined PDF
            var failed = new List<string>();
            var used = new HashSet<string>();    // the names of the files for each sheet (no two the same)
            // the window stays in front while printing: the line being printed is marked, a printed one turns green,
            // one that failed red; the green bar runs to 100 %
            Cursor = Cursors.WaitCursor; Busy(true);
            foreach (ListViewItem lv in _list.Items) { lv.BackColor = _list.BackColor; lv.ForeColor = ((Item)lv.Tag).IsPdf ? Color.FromArgb(178, 34, 34) : _list.ForeColor; lv.UseItemStyleForSubItems = true; }
            int steps = items.Count + (_one.Checked ? 1 : 0);
            _bar.Value = 0;
            try
            {
                for (int i = 0; i < items.Count; i++)
                {
                    Item it = items[i];
                    ListViewItem row = _list.Items[i];
                    row.BackColor = DarkMode.Dark ? Color.FromArgb(70, 64, 30) : Color.FromArgb(255, 244, 200);
                    row.EnsureVisible();
                    Say($"Printing {i + 1} / {items.Count}  -  {(it.IsPdf ? Path.GetFileName(it.PdfPath) : it.Number + " " + it.Name)}");
                    Pump();
                    try
                    {
                        if (!Alive(it)) throw new Exception("the project is closed");
                        string part = it.IsPdf ? (it.Page > 0 ? Exporter.ExtractPage(it.PdfPath, it.Page, Path.Combine(tmp, $"{i + 1:000}_page.pdf")) : it.PdfPath)
                            : Exporter.ExportSheet(it.Doc, it.Sheet, tmp, $"{i + 1:000}_{Exporter.Safe(it.Number)}", setup);
                        parts.Add(part);
                        marks.Add(it.Mark);
                        row.BackColor = DarkMode.Dark ? Color.FromArgb(30, 92, 50) : Color.FromArgb(200, 240, 205);
                        row.ForeColor = DarkMode.Dark ? Color.White : Color.FromArgb(20, 90, 40);
                        if (_each.Checked)
                        {
                            // a PDF for each sheet: named by its bookmark
                            string each = Path.Combine(folder, Exporter.Unique(used, Exporter.Safe(it.Mark)) + ".pdf");
                            File.Copy(part, each, true);
                        }
                    }
                    catch (Exception ex)
                    {
                        failed.Add((it.IsPdf ? it.PdfPath : it.Project + " : " + it.Number) + "  -  " + ex.Message);
                        row.BackColor = DarkMode.Dark ? Color.FromArgb(110, 35, 35) : Color.FromArgb(250, 205, 205);
                    }
                    _bar.Value = (i + 1) * 100.0 / steps;
                    Pump();
                }
                int pages = 0;
                if (_one.Checked && parts.Count > 0)
                {
                    Say("Joining into one PDF…"); Pump();
                    pages = Exporter.Join(parts, combined, marks);
                }
                _bar.Value = 100; Pump();
                string msg = (_one.Checked ? $"{name}.pdf  -  {pages} page(s)\n" : "") + (_each.Checked ? $"{parts.Count} PDF file(s), one for each line\n" : "") + "in " + folder;
                if (failed.Count > 0) msg += "\n\nNot printed:\n" + string.Join("\n", failed.Take(20));
                if (Exporter.Notes.Count > 0) msg += "\n\n" + string.Join("\n", Exporter.Notes);
                Say(failed.Count == 0 ? "Done." : $"Done - {failed.Count} not printed.");
                Busy(false); Cursor = Cursors.Default;
                MessageBox.Show(this, msg, "AB EXPORT");
                if (_open.Checked)
                    try { Process.Start("explorer.exe", _one.Checked ? "/select,\"" + combined + "\"" : "\"" + folder + "\""); } catch { }
            }
            catch (Exception ex) { Busy(false); Cursor = Cursors.Default; MessageBox.Show(this, "Could not make the PDF: " + ex.Message, "AB EXPORT"); Say("Failed."); }
            finally
            {
                Busy(false); Cursor = Cursors.Default;
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        // ---------------------------------------------------------------- Export CAD: one DWG for each line, named by its bookmark
        private void ExportCadNow(List<Item> items)
        {
            string folder = _folder.Text.Trim();
            try { Directory.CreateDirectory(folder); } catch { Say("The output folder is not valid."); return; }
            string setup = (string)_setup.SelectedItem;
            Exporter.All = _docs.ToList();
            Exporter.Notes.Clear();
            string tmp = Path.Combine(Path.GetTempPath(), "ABExport_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            var used = new HashSet<string>();
            var failed = new List<string>();
            int made = 0;
            Cursor = Cursors.WaitCursor; Busy(true);
            foreach (ListViewItem lv in _list.Items) { lv.BackColor = _list.BackColor; lv.ForeColor = ((Item)lv.Tag).IsPdf ? Color.FromArgb(178, 34, 34) : _list.ForeColor; lv.UseItemStyleForSubItems = true; }
            _bar.Value = 0;
            try
            {
                for (int i = 0; i < items.Count; i++)
                {
                    Item it = items[i];
                    ListViewItem row = _list.Items[i];
                    row.BackColor = DarkMode.Dark ? Color.FromArgb(70, 64, 30) : Color.FromArgb(255, 244, 200);
                    row.EnsureVisible();
                    Say($"Exporting {i + 1} / {items.Count}  -  {it.Mark}");
                    Pump();
                    try
                    {
                        if (!Alive(it)) throw new Exception("the project is closed");
                        string src = it.IsPdf ? it.PdfPath
                            : _mode == ExportMode.Ifc ? Exporter.ExportIfc(it.Doc, it.View, tmp, setup)
                            : _mode == ExportMode.Dgn ? Exporter.ExportDgn(it.Doc, it.Sheet, tmp, setup)
                            : Exporter.ExportDwg(it.Doc, it.Sheet, tmp, setup);
                        // DWG / DGN: named by the bookmark; IFC: by the Name (the project, or what was typed)
                        string dst = Path.Combine(folder, Exporter.Unique(used, Exporter.Safe(Ifc ? it.ShowName : it.Mark)) + Ext);
                        File.Copy(src, dst, true);
                        made++;
                        row.BackColor = DarkMode.Dark ? Color.FromArgb(30, 92, 50) : Color.FromArgb(200, 240, 205);
                        row.ForeColor = DarkMode.Dark ? Color.White : Color.FromArgb(20, 90, 40);
                    }
                    catch (Exception ex)
                    {
                        failed.Add((it.IsPdf ? it.PdfPath : it.Project + " : " + it.Number) + "  -  " + ex.Message);
                        row.BackColor = DarkMode.Dark ? Color.FromArgb(110, 35, 35) : Color.FromArgb(250, 205, 205);
                    }
                    _bar.Value = (i + 1) * 100.0 / items.Count;
                    Pump();
                }
                _bar.Value = 100; Pump();
                string msg = $"{made} {Kind} file(s), one for each line\nin " + folder;
                if (failed.Count > 0) msg += "\n\nNot exported:\n" + string.Join("\n", failed.Take(20));
                if (Exporter.Notes.Count > 0) msg += "\n\n" + string.Join("\n", Exporter.Notes);
                Say(failed.Count == 0 ? "Done." : $"Done - {failed.Count} not exported.");
                Busy(false); Cursor = Cursors.Default;
                MessageBox.Show(this, msg, "AB EXPORT");
                if (_open.Checked) try { Process.Start("explorer.exe", "\"" + folder + "\""); } catch { }
            }
            catch (Exception ex) { Busy(false); Cursor = Cursors.Default; MessageBox.Show(this, "Could not export: " + ex.Message, "AB EXPORT"); Say("Failed."); }
            finally
            {
                Busy(false); Cursor = Cursors.Default;
                try { Directory.Delete(tmp, true); } catch { }
            }
        }
    }

    // A1-101 < A1-102 < A1-1010 (numbers inside compared as numbers)
    internal sealed class NaturalCompare : IComparer<string>
    {
        public int Compare(string a, string b)
        {
            a = a ?? ""; b = b ?? "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string na = a.Substring(si, i - si).TrimStart('0'), nb = b.Substring(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                    int c = string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                }
                else
                {
                    int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                    if (c != 0) return c;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }

    // a row of buttons that goes on a second line when it is narrow; Arrange places them and gives the height
    internal sealed class WrapRow : Panel
    {
        public int Arrange(int width)
        {
            int x = 0, y = 6, rowH = 0;
            foreach (Control c in Controls)
            {
                int w = c.Width + c.Margin.Horizontal;
                if (x + w > width && x > 0) { x = 0; y += rowH; rowH = 0; }
                c.Location = new Point(x + c.Margin.Left, y + c.Margin.Top);
                x += w; rowH = Math.Max(rowH, c.Height + c.Margin.Vertical);
            }
            return y + rowH + 2;
        }
    }

    // the green progress bar (0 ... 100 %)
    internal sealed class GreenBar : Control
    {
        private double _v;
        public double Value { get => _v; set { _v = Math.Max(0, Math.Min(100, value)); Invalidate(); Update(); } }
        public GreenBar() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Color.White);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(DarkMode.Dark ? DarkMode.DInput : Color.FromArgb(232, 236, 241))) g.FillRectangle(b, r);
            int w = (int)(r.Width * _v / 100.0);
            if (w > 0) using (var b = new SolidBrush(Color.FromArgb(46, 160, 67))) g.FillRectangle(b, 0, 0, w, r.Height + 1);
            using (var p = new Pen(DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(200, 206, 214))) g.DrawRectangle(p, r);
            string t = $"{_v:0} %";
            TextRenderer.DrawText(g, t, new Font("Segoe UI Semibold", 8.5f), r, _v > 50 ? Color.White : (DarkMode.Dark ? DarkMode.DInk : Color.Black),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
