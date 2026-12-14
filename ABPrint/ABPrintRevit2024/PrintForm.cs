// AB PRINT - PDF Print window: the sheets of every open project (left), the delivery in order (right), Create PDF.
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

namespace ABPrintRevit
{
    internal sealed class PrintForm : Form
    {
        private static readonly Color Muted = Color.FromArgb(105, 105, 105), Border = Color.FromArgb(217, 222, 229);
        private readonly Label _count = new Label();
        private readonly GreenBar _bar = new GreenBar();
        private Button _create, _close;

        private readonly UIApplication _ui;
        private List<Document> _docs;
        public static PrintForm Current;
        private readonly Runner _run = new Runner();
        private readonly TreeView _tree = new TreeView();
        private readonly TextBox _search = new TextBox();
        private readonly ListView _list = new ListView();
        private readonly TextBox _folder = new TextBox(), _file = new TextBox();
        private readonly CheckBox _one = new CheckBox(), _each = new CheckBox(), _open = new CheckBox();
        private readonly ComboBox _setup = new ComboBox();
        private readonly Label _status = new Label();

        public PrintForm(UIApplication ui)
        {
            _ui = ui;
            _docs = OpenDocs(ui);
            Current = this;
            ShowInTaskbar = true; MinimizeBox = true;
            FormClosed += (s, e) => { if (Current == this) Current = null; };

            Text = "AB PRINT - PDF Print";
            // fits the screen (the buttons at the bottom were below the taskbar)
            Rectangle wa = Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            Size = new Size(Math.Min(1200, wa.Width - 40), Math.Min(800, wa.Height - 30));
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = LinkTheme.Page; ForeColor = Color.Black; Font = LinkTheme.Body;
            KeyPreview = true;
            Brand.SetIcon(this);

            // header: the AB Bridges bar with the Dark switch
            var head = new PagesHeader("PDF Print", "Sheets and files") { Active = 0 };

            // left: open projects and their sheets
            var left = Card("Open projects", out Panel lb);
            _search.Dock = DockStyle.Top; _search.BackColor = Color.White; _search.ForeColor = Color.Black; _search.BorderStyle = BorderStyle.FixedSingle;
            _search.TextChanged += (s, e) => FillTree();
            var searchLbl = new Label { Dock = DockStyle.Top, Height = 20, Text = "Search (number or name):", ForeColor = Muted };
            _tree.Dock = DockStyle.Fill; _tree.CheckBoxes = true; _tree.BackColor = Color.White; _tree.ForeColor = Color.Black; _tree.BorderStyle = BorderStyle.None;
            _tree.ItemHeight = 22; _tree.HideSelection = false; _tree.LineColor = Border;
            _tree.AfterCheck += (s, e) => { if (e.Action != TreeViewAction.Unknown && e.Node.Nodes.Count > 0) foreach (TreeNode n in e.Node.Nodes) n.Checked = e.Node.Checked; };
            _tree.NodeMouseDoubleClick += (s, e) => { if (e.Node.Tag is Item it) AddItems(new[] { it }); };
            var lbtn = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 80, BackColor = Color.White, Padding = new Padding(0, 6, 0, 0) };
            lbtn.Controls.Add(Btn("Add checked  ›", (s, e) => AddChecked(), 140, true));
            lbtn.Controls.Add(Btn("Add all of project", (s, e) => AddAllOfProject(), 150));
            lbtn.Controls.Add(Btn("+ PDF files…", (s, e) => AddPdfs(), 120));
            lbtn.Controls.Add(Btn("Refresh", (s, e) => _run.Run(app => RefreshDocs(app)), 90));
            lbtn.Controls.Add(Btn("Uncheck all", (s, e) => { foreach (TreeNode n in _tree.Nodes) { n.Checked = false; foreach (TreeNode c in n.Nodes) c.Checked = false; } }, 110));
            lb.Controls.Add(_tree); lb.Controls.Add(_search); lb.Controls.Add(searchLbl); lb.Controls.Add(lbtn);

            // right: the delivery in order
            var right = Card("Delivery  (the order of the PDF)", out Panel rb);
            _list.Dock = DockStyle.Fill; _list.View = View.Details; _list.FullRowSelect = true; _list.HideSelection = false;
            _list.BackColor = Color.White; _list.ForeColor = Color.Black; _list.BorderStyle = BorderStyle.None; _list.AllowDrop = true;
            _list.Columns.Add("#", 40); _list.Columns.Add("Project / file", 230); _list.Columns.Add("Sheet no.", 90); _list.Columns.Add("Name", 300); _list.Columns.Add("Size", 80);
            _list.ItemDrag += (s, e) => _list.DoDragDrop(_list.SelectedItems.Cast<ListViewItem>().ToList(), DragDropEffects.Move);
            _list.DragEnter += ListDragOver; _list.DragOver += ListDragOver; _list.DragDrop += ListDragDrop;
            _list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) RemoveSel(); };
            var rbtn = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, BackColor = Color.White, Padding = new Padding(0, 6, 0, 0) };
            rbtn.Controls.Add(Btn("↑", (s, e) => MoveSel(-1), 40));
            rbtn.Controls.Add(Btn("↓", (s, e) => MoveSel(1), 40));
            rbtn.Controls.Add(Btn("Remove", (s, e) => RemoveSel(), 80));
            rbtn.Controls.Add(Btn("Sort by project", (s, e) => SortBy(true), 120));
            rbtn.Controls.Add(Btn("Sort by sheet no.", (s, e) => SortBy(false), 125));
            rbtn.Controls.Add(Btn("Clear", (s, e) => { _list.Items.Clear(); Renumber(); }, 60));
            rbtn.Controls.Add(Btn("Save set…", (s, e) => SaveSet(), 85));
            rbtn.Controls.Add(Btn("Load set…", (s, e) => LoadSet(), 85));
            // the number of sheets of every model in the delivery, and the total
            _count.Dock = DockStyle.Bottom; _count.Height = 44; _count.ForeColor = Color.FromArgb(31, 58, 95); _count.BackColor = Color.FromArgb(234, 240, 248);
            _count.Padding = new Padding(8, 4, 8, 4); _count.Font = LinkTheme.Bold; _count.AutoEllipsis = true;
            rb.Controls.Add(_list); rb.Controls.Add(_count); rb.Controls.Add(rbtn);
            rb.Controls.Add(new Label { Dock = DockStyle.Top, Height = 20, ForeColor = Muted, Text = "Drag the rows up / down (or PDF files onto the list) · Del removes · double click a sheet on the left adds it" });

            var split = new SplitContainer { Dock = DockStyle.Fill, BackColor = LinkTheme.Page, SplitterWidth = 8 };
            split.Panel1.Controls.Add(left); split.Panel2.Controls.Add(right);
            split.Panel1.Padding = new Padding(12, 12, 0, 0); split.Panel2.Padding = new Padding(0, 12, 12, 0);
            Shown += (s, e) => { try { split.SplitterDistance = (int)(split.Width * 0.38); } catch { } };

            // bottom: output
            var foot = new Panel { Dock = DockStyle.Bottom, Height = 132, BackColor = LinkTheme.Page, Padding = new Padding(12) };
            var out1 = Card("Output", out Panel ob); out1.Dock = DockStyle.Fill;
            Lbl(ob, "Folder", 0, 4); Fld(ob, _folder, 70, 0, 520);
            var br = Btn("Browse…", (s, e) => { using (var d = new FolderBrowserDialog { SelectedPath = _folder.Text }) if (d.ShowDialog(this) == DialogResult.OK) _folder.Text = d.SelectedPath; }, 90);
            br.Location = new Point(598, -1); ob.Controls.Add(br);
            Lbl(ob, "File name", 0, 36); Fld(ob, _file, 70, 32, 520);
            ob.Controls.Add(new Label { Text = ".pdf", Location = new Point(596, 36), AutoSize = true, ForeColor = Muted });
            Chk(ob, _one, "Combined sheets", 720, 0, true);
            Chk(ob, _each, "A PDF for each sheet / file", 720, 24, false);
            Chk(ob, _open, "Open the folder after", 720, 48, true);
            Lbl(ob, "Print setting", 950, 4);
            _setup.Location = new Point(950, 24); _setup.Width = 180; _setup.DropDownStyle = ComboBoxStyle.DropDownList;
            _setup.BackColor = Color.White; _setup.ForeColor = Color.Black;
            foreach (string n in Exporter.Setups(_docs)) _setup.Items.Add(n);
            _setup.SelectedIndex = 0;
            _setup.DropDownWidth = 320;
            ob.Controls.Add(_setup);
            foot.Controls.Add(out1);

            // bottom bar: the status and the green progress bar on the left, Close / Create PDF on the right
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 54, BackColor = LinkTheme.Page };
            _status.AutoSize = false; _status.ForeColor = Muted;
            _create = Btn("Create PDF  ›", (s, e) => Create(), 140, true);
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
        private static void Lbl(Control p, string t, int x, int y) => p.Controls.Add(new Label { Text = t, Location = new Point(x, y), AutoSize = true, Font = LinkTheme.Bold, ForeColor = Brand.Navy });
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
            _docs = OpenDocs(app);
            object sel = _setup.SelectedItem;
            _setup.Items.Clear();
            foreach (string n in Exporter.Setups(_docs)) _setup.Items.Add(n);
            _setup.SelectedItem = sel != null && _setup.Items.Contains(sel) ? sel : _setup.Items[0];
            FillTree();
            MarkClosed();
            Say("Refreshed: " + _docs.Count + " project(s) open.");
        }

        private static bool Alive(Item it) { try { return it.IsPdf || (it.Doc != null && it.Doc.IsValidObject && it.Sheet != null && it.Sheet.IsValidObject); } catch { return false; } }

        private void MarkClosed()
        {
            foreach (ListViewItem lv in _list.Items)
                if (!Alive((Item)lv.Tag)) { lv.ForeColor = Color.FromArgb(178, 34, 34); lv.SubItems[1].Text = "(project closed)"; }
        }

        // ---------------------------------------------------------------- left: the open projects
        private void FillTree()
        {
            string q = _search.Text.Trim();
            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            foreach (Document d in _docs)
            {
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
            AddItems(n.Nodes.Cast<TreeNode>().Select(x => x.Tag).OfType<Item>());
        }

        private void AddPdfs()
        {
            using (var d = new OpenFileDialog { Filter = "PDF files (*.pdf)|*.pdf", Multiselect = true, Title = "PDF files to add to the delivery" })
                if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames);
        }

        private void AddFiles(IEnumerable<string> files) =>
            AddItems(files.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(f)).Select(f => new Item { PdfPath = f, Size = Exporter.PagesText(f) }));

        // ---------------------------------------------------------------- right: the delivery
        private void AddItems(IEnumerable<Item> items, int at = -1)
        {
            var have = new HashSet<string>(_list.Items.Cast<ListViewItem>().Select(x => ((Item)x.Tag).Key));
            int added = 0, twice = 0;
            foreach (Item it in items)
            {
                if (!have.Add(it.Key)) { twice++; continue; }
                var lv = new ListViewItem(new[] { "", it.Project, it.Number, it.Name, it.Size }) { Tag = it };
                if (it.IsPdf) lv.ForeColor = Color.FromArgb(178, 34, 34);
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
                AddItems(files.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(f)).Select(f => new Item { PdfPath = f, Size = Exporter.PagesText(f) }), at);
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

        // by project: the projects in the order they first appear, sheets by number inside; by sheet no.: all by number. PDF files stay in place.
        private void SortBy(bool project)
        {
            var all = _list.Items.Cast<ListViewItem>().ToList();
            var sheets = all.Where(x => !((Item)x.Tag).IsPdf).ToList();
            var projOrder = sheets.Select(x => ((Item)x.Tag).Project).Distinct().ToList();
            var cmp = new NaturalCompare();
            var sorted = project
                ? sheets.OrderBy(x => projOrder.IndexOf(((Item)x.Tag).Project)).ThenBy(x => ((Item)x.Tag).Number, cmp).ToList()
                : sheets.OrderBy(x => ((Item)x.Tag).Number, cmp).ThenBy(x => ((Item)x.Tag).Project).ToList();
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
            string line1 = string.Join("    ·    ", per.Concat(pdfs > 0 ? new[] { $"PDF files: {pdfs} ({pdfPages} pages)" } : new string[0]));
            _count.Text = items.Count == 0 ? "Nothing in the delivery yet." :
                line1 + "\r\n" + $"TOTAL:  {sheets} sheet(s)" + (pdfs > 0 ? $"  +  {pdfs} PDF file(s)  =  {sheets + pdfPages} page(s)" : "");
            Say(items.Count == 0 ? "Tick sheets on the left and Add, or add PDF files - then put them in order and Create PDF."
                                 : $"{sheets} sheet(s) · {pdfs} PDF file(s) in the delivery");
        }

        private void Say(string s) { _status.Text = s; _status.Refresh(); }

        private void SaveSet()
        {
            if (_list.Items.Count == 0) return;
            using (var d = new SaveFileDialog { Filter = "AB PRINT set (*.abprint)|*.abprint", FileName = _file.Text + ".abprint", InitialDirectory = _folder.Text })
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    Exporter.SaveSet(d.FileName, _list.Items.Cast<ListViewItem>().Select(x => (Item)x.Tag));
                    Say("Set saved: " + d.FileName);
                }
        }

        private void LoadSet()
        {
            using (var d = new OpenFileDialog { Filter = "AB PRINT set (*.abprint)|*.abprint", InitialDirectory = _folder.Text })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var missing = new List<string>();
                var items = Exporter.LoadSet(d.FileName, _docs, missing);
                _list.Items.Clear();
                AddItems(items);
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

        // ---------------------------------------------------------------- Create PDF
        private void Create() => _run.Run(app => CreateNow());

        private void CreateNow()
        {
            MarkClosed();
            var items = _list.Items.Cast<ListViewItem>().Select(x => (Item)x.Tag).ToList();
            if (items.Count == 0) { Say("The delivery is empty."); return; }
            if (!_one.Checked && !_each.Checked) { Say("Tick \"Combined sheets\" or \"A PDF for each sheet\"."); return; }
            string folder = _folder.Text.Trim();
            try { Directory.CreateDirectory(folder); } catch { Say("The output folder is not valid."); return; }
            string name = Exporter.Safe(_file.Text.Trim().Length > 0 ? _file.Text.Trim() : "Delivery");
            string combined = Path.Combine(folder, name + ".pdf");
            if (_one.Checked && File.Exists(combined) &&
                MessageBox.Show(this, name + ".pdf is already there. Replace it?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            string setup = (string)_setup.SelectedItem;
            Exporter.Notes.Clear();

            string tmp = Path.Combine(Path.GetTempPath(), "ABPrint_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            var parts = new List<string>();
            var failed = new List<string>();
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
                        string part = it.IsPdf ? it.PdfPath
                            : Exporter.ExportSheet(it.Doc, it.Sheet, tmp, $"{i + 1:000}_{Exporter.Safe(it.Number)}", setup);
                        parts.Add(part);
                        row.BackColor = DarkMode.Dark ? Color.FromArgb(30, 92, 50) : Color.FromArgb(200, 240, 205);
                        row.ForeColor = DarkMode.Dark ? Color.White : Color.FromArgb(20, 90, 40);
                        if (_each.Checked)
                        {
                            string each = Path.Combine(folder, Exporter.Safe($"{i + 1:00} - " + (it.IsPdf ? Path.GetFileNameWithoutExtension(it.PdfPath) : it.Number + " - " + it.Name)) + ".pdf");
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
                    pages = Exporter.Join(parts, combined);
                }
                _bar.Value = 100; Pump();
                string msg = (_one.Checked ? $"{name}.pdf  -  {pages} page(s)\n" : "") + (_each.Checked ? $"{parts.Count} PDF file(s), one for each line\n" : "") + "in " + folder;
                if (failed.Count > 0) msg += "\n\nNot printed:\n" + string.Join("\n", failed.Take(20));
                if (Exporter.Notes.Count > 0) msg += "\n\n" + string.Join("\n", Exporter.Notes);
                Say(failed.Count == 0 ? "Done." : $"Done - {failed.Count} not printed.");
                Busy(false); Cursor = Cursors.Default;
                MessageBox.Show(this, msg, "AB PRINT");
                if (_open.Checked)
                    try { Process.Start("explorer.exe", _one.Checked ? "/select,\"" + combined + "\"" : "\"" + folder + "\""); } catch { }
            }
            catch (Exception ex) { Busy(false); Cursor = Cursors.Default; MessageBox.Show(this, "Could not make the PDF: " + ex.Message, "AB PRINT"); Say("Failed."); }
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
