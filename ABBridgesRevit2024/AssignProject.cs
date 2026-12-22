// AB Bridges for Revit - Assign from Project (About > Settings): what was done in an earlier project (Create Deck,
// Substructure, Create Sheets pages, Tendon Profile) applied to this project, on the Excel of this bridge.
// The earlier project is read from the Library (kept after each Save, see InsightRevit.cs): its AB settings, its
// families (.rfa) and its view templates / types (standards.rvt) - the earlier project is not opened.
// Axes are matched in order (the first axis of the earlier bridge = the first axis of this one ...).
// Edit next to an item: its settings are put in this project and its own window opens to change them.
// Export / Import: kept projects (one or more, the checked ones) in one .abproject file, to take them to another computer;
// Delete: a kept project out of the list (the project file itself is not touched).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Form = System.Windows.Forms.Form;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using Label = System.Windows.Forms.Label;
using TextBox = System.Windows.Forms.TextBox;
using CheckBox = System.Windows.Forms.CheckBox;
using Panel = System.Windows.Forms.Panel;
using Control = System.Windows.Forms.Control;
using ProgressBar = System.Windows.Forms.ProgressBar;
using View = Autodesk.Revit.DB.View;

namespace ABBridgesRevit
{
    internal sealed class AssignForm : Form
    {
        private readonly ExternalCommandData _data;
        private readonly Document _doc;
        private readonly ListView _list;
        private readonly FlowLayoutPanel _items;
        private readonly TextBox _excel;
        private readonly Label _axes, _msg, _title;
        private readonly ProgressBar _bar;
        private readonly Button _go;
        private List<ProjectLibrary.Recipe> _all;
        private ProjectLibrary.Recipe _cur;
        private readonly List<(string item, CheckBox on, Label state)> _rows = new List<(string, CheckBox, Label)>();
        private readonly HashSet<string> _edited = new HashSet<string>();
        private string _log = "";

        private static readonly string[] Order =
        {
            "Create Deck", "Substructure", "Create Sheets › General Arrangement", "Create Sheets › Foundation Layout", "Create Sheets › Deck Sections", "Tendon Profile"
        };

        public AssignForm(ExternalCommandData data)
        {
            _data = data;
            _doc = data.Application.ActiveUIDocument?.Document;
            Text = "AB Bridges - Assign from Project";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1080, 640); MinimumSize = new Size(900, 520);
            Font = ABBridgesRevit.Ui.F("Segoe UI", 9f); BackColor = Color.FromArgb(247, 248, 250);
            Brand.SetIcon(this);
            Controls.Add(new BrandHeader("Assign from Project"));

            _list = new ListView { Dock = DockStyle.Fill, View = System.Windows.Forms.View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, CheckBoxes = true, BorderStyle = BorderStyle.None, BackColor = Color.White };
            _list.Columns.Add("Earlier project", 220); _list.Columns.Add("Items", 50, System.Windows.Forms.HorizontalAlignment.Right); _list.Columns.Add("Kept", 100);
            _list.SelectedIndexChanged += (s, e) => ShowSel();

            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 0, 0), BackColor = Color.FromArgb(247, 248, 250) };
            var top = new Panel { Dock = DockStyle.Top, Height = 108, BackColor = Color.FromArgb(247, 248, 250) };
            _title = new Label { Location = new Point(0, 2), AutoSize = true, Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 10.5f), ForeColor = Color.FromArgb(31, 58, 95) };
            top.Controls.Add(_title);
            top.Controls.Add(new Label { Text = "Excel of this bridge", Location = new Point(0, 36), AutoSize = true, ForeColor = Color.FromArgb(31, 58, 95) });
            _excel = new TextBox { Location = new Point(130, 32), Size = new Size(440, 26) };
            var browse = new ABBridgesRevit.AbButton { Text = "…", Location = new Point(576, 31), Size = new Size(34, 27) };
            browse.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "AB Bridges Excel (*.xlsx)|*.xlsx" })
                    if (d.ShowDialog(this) == DialogResult.OK) { _excel.Text = d.FileName; ShowAxes(); }
            };
            _excel.Leave += (s, e) => ShowAxes();
            top.Controls.Add(_excel); top.Controls.Add(browse);
            _axes = new Label { Location = new Point(0, 66), Size = new Size(660, 36), ForeColor = Color.DimGray };
            top.Controls.Add(_axes);
            _items = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Color.FromArgb(247, 248, 250) };
            right.Controls.Add(_items); right.Controls.Add(top);

            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 6), BackColor = Color.FromArgb(247, 248, 250) };
            // the kept projects: check one or more for Export / Delete
            var left = new Panel { Dock = DockStyle.Left, Width = 380, BackColor = Color.FromArgb(247, 248, 250) };
            var lbar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(0, 6, 0, 0), BackColor = Color.FromArgb(247, 248, 250), WrapContents = false };
            var bExp = new ABBridgesRevit.AbButton { Text = "Export…", Size = new Size(90, 28) };
            var bImp = new ABBridgesRevit.AbButton { Text = "Import…", Size = new Size(90, 28) };
            var bDel = new ABBridgesRevit.AbButton { Text = "Delete", Size = new Size(80, 28) };
            bExp.Click += (s, e) => ExportKept();
            bImp.Click += (s, e) => ImportKept();
            bDel.Click += (s, e) => DeleteKept();
            lbar.Controls.AddRange(new Control[] { bExp, bImp, bDel });
            left.Controls.Add(_list); left.Controls.Add(lbar);
            body.Controls.Add(right); body.Controls.Add(left);

            var foot = new Panel { Dock = DockStyle.Bottom, Height = 74, BackColor = Color.White };
            _bar = new ProgressBar { Location = new Point(14, 10), Height = 16, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _msg = new Label { Location = new Point(14, 40), AutoSize = true, ForeColor = Color.DimGray, Cursor = Cursors.Hand };
            _msg.Click += (s, e) => { if (_log.Length > 0) MessageBox.Show(this, _log, "Assign from Project"); };
            _go = new ABBridgesRevit.AbButton { Text = "Assign", Size = new Size(110, 30), BackColor = Brand.Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            var close = new ABBridgesRevit.AbButton { Text = "Close", Size = new Size(90, 30), DialogResult = DialogResult.Cancel };
            _go.Click += (s, e) => Assign();
            foot.Controls.AddRange(new Control[] { _bar, _msg, _go, close });
            foot.Layout += (s, e) => { _bar.Width = foot.Width - 28; close.Location = new Point(foot.Width - 104, 36); _go.Location = new Point(close.Left - 118, 36); };
            CancelButton = close;

            Controls.Add(body); Controls.Add(foot);
            Controls.SetChildIndex(body, 0);

            // the Excel of this bridge: the one used last in this project
            try
            {
                var map = AbStore.Load(_doc);
                string ex = map.TryGetValue("SUB|EXCEL", out string e0) && File.Exists(e0) ? e0 : BridgeStore.ExcelOf(BridgeStore.Get(_doc, BridgeStore.Current(_doc)));
                _excel.Text = ex ?? "";
            }
            catch { }

            Fill();
            Shown += (s, e) => DarkMode.Apply(this);
        }

        private void Fill(string select = null)
        {
            _list.Items.Clear();
            _all = ProjectLibrary.All().Where(r => !string.Equals(r.Path, _doc?.PathName, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var r in _all)
                _list.Items.Add(new ListViewItem(new[] { r.Name, r.Items.Count.ToString(), r.Date ?? "" }) { Tag = r });
            ListViewItem pick = _list.Items.Cast<ListViewItem>().FirstOrDefault(i => ((ProjectLibrary.Recipe)i.Tag).Dir == select) ?? (_list.Items.Count > 0 ? _list.Items[0] : null);
            if (pick != null) pick.Selected = true;
            else { ShowSel(); _msg.Text = "No earlier project kept yet - a project is kept after you Save it (with AB Bridges work in it), or Import one."; }
        }

        // the checked projects, else the selected one
        private List<ProjectLibrary.Recipe> Picked()
        {
            var l = _list.CheckedItems.Cast<ListViewItem>().Select(i => (ProjectLibrary.Recipe)i.Tag).ToList();
            if (l.Count == 0 && _cur != null) l.Add(_cur);
            return l;
        }

        // ---------------------------------------------------------------- Export / Import / Delete of kept projects
        private void ExportKept()
        {
            var l = Picked();
            if (l.Count == 0) { _msg.Text = "Check the project(s) to export."; return; }
            string file;
            using (var d = new SaveFileDialog { Filter = "AB Bridges projects (*.abproject)|*.abproject", FileName = (l.Count == 1 ? l[0].Name : "AB projects " + DateTime.Now.ToString("yyyy-MM-dd")) + ".abproject" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                file = d.FileName;
            }
            string tmp = Path.Combine(Path.GetTempPath(), "ABExport_" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (var r in l) Copy(r.Dir, Path.Combine(tmp, Path.GetFileName(r.Dir)));
                if (File.Exists(file)) File.Delete(file);
                ZipFile.CreateFromDirectory(tmp, file);
                _msg.Text = $"✓ {l.Count} project(s) exported: {Path.GetFileName(file)}";
            }
            catch (Exception ex) { _msg.Text = "✗ Export: " + ex.Message; }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        private void ImportKept()
        {
            string file;
            using (var d = new OpenFileDialog { Filter = "AB Bridges projects (*.abproject)|*.abproject" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                file = d.FileName;
            }
            string tmp = Path.Combine(Path.GetTempPath(), "ABImport_" + Guid.NewGuid().ToString("N"));
            int n = 0, skipped = 0;
            string last = null;
            try
            {
                ZipFile.ExtractToDirectory(file, tmp);
                foreach (string dir in Directory.GetDirectories(tmp).Where(x => File.Exists(Path.Combine(x, "recipe.txt"))))
                {
                    string target = Path.Combine(ProjectLibrary.Root, Path.GetFileName(dir));
                    string name = File.ReadLines(Path.Combine(dir, "recipe.txt")).FirstOrDefault(x => x.StartsWith("#NAME\t", StringComparison.Ordinal))?.Substring(6) ?? Path.GetFileName(dir);
                    if (Directory.Exists(target))
                    {
                        var ans = MessageBox.Show(this, $"\"{name}\" is already in the list.\n\nReplace it with the imported one?", "Import", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                        if (ans == DialogResult.Cancel) break;
                        if (ans == DialogResult.No) { skipped++; continue; }
                        Directory.Delete(target, true);
                    }
                    Copy(dir, target);
                    n++; last = target;
                }
                Fill(last);
                _msg.Text = $"✓ {n} project(s) imported" + (skipped > 0 ? $", {skipped} kept as they were" : "") + ".";
            }
            catch (Exception ex) { _msg.Text = "✗ Import: " + ex.Message; }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        private void DeleteKept()
        {
            var l = Picked();
            if (l.Count == 0) { _msg.Text = "Check the project(s) to delete."; return; }
            if (MessageBox.Show(this, $"Delete from the list:\n\n{string.Join("\n", l.Select(r => r.Name))}\n\nOnly what AB Bridges kept on this computer goes - the project files are not touched.",
                                "Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int n = 0;
            foreach (var r in l) { try { Directory.Delete(r.Dir, true); n++; } catch { } }
            Fill();
            _msg.Text = $"✓ {n} project(s) deleted from the list.";
        }

        private static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(from)) Copy(d, Path.Combine(to, Path.GetFileName(d)));
        }

        private void ShowSel()
        {
            _cur = _list.SelectedItems.Count == 0 ? null : _list.SelectedItems[0].Tag as ProjectLibrary.Recipe;
            _items.Controls.Clear(); _rows.Clear(); _edited.Clear();
            if (_cur == null) { _title.Text = ""; return; }
            _title.Text = _cur.Name + "  ·  what was done";
            foreach (string it in Order.Where(o => _cur.Items.Contains(o)))
            {
                var row = new Panel { Width = 640, Height = 38, BackColor = Color.White, Margin = new Padding(0, 0, 0, 6) };
                var on = new CheckBox { Checked = true, Location = new Point(10, 10), AutoSize = true };
                var name = new Label { Text = it, Location = new Point(32, 10), AutoSize = true, Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9.5f), ForeColor = Color.FromArgb(31, 58, 95) };
                var info = new Label { Text = Info(it), Location = new Point(300, 11), AutoSize = true, ForeColor = Color.DimGray };
                var state = new Label { Location = new Point(470, 11), AutoSize = true, ForeColor = Color.DimGray };
                var edit = new ABBridgesRevit.AbButton { Text = "Edit", Location = new Point(570, 5), Size = new Size(60, 28) };
                string item = it;
                edit.Click += (s, e) => Edit(item, state);
                row.Controls.AddRange(new Control[] { on, name, info, state, edit });
                _items.Controls.Add(row);
                _rows.Add((it, on, state));
            }
            ShowAxes();
            DarkMode.Apply(_items);
        }

        private string Info(string item)
        {
            var s = _cur.Set;
            if (item == "Create Deck") return (s.TryGetValue("DECK|FAMS", out string f) ? f.Split('|').Length : 0) + " profile famil(ies)";
            if (item == "Substructure") return s.Keys.Count(k => k.StartsWith("SUB|AX|", StringComparison.Ordinal)) + " axes";
            if (item.Contains("General")) return s.TryGetValue("GA|NAME", out string g) ? g : "";
            if (item.Contains("Foundation")) return s.TryGetValue("FL|NAME", out string fl) ? fl : "";
            if (item.Contains("Deck Sections")) return s.TryGetValue("SHEETS|NAME", out string d) ? d : "";
            return "";
        }

        // the axes of the earlier bridge -> the axes of this one, in order
        private List<string> NewAxes()
        {
            try
            {
                if (!File.Exists(_excel.Text)) return null;
                BridgeExcel bx = BridgeExcel.Load(_excel.Text, false);
                return bx.Stations.Values.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase) && r.HasPoints).OrderBy(r => r.Sta).Select(r => r.Remark.Trim()).ToList();
            }
            catch { return null; }
        }

        private Dictionary<string, string> AxisMap()
        {
            var m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> now = NewAxes();
            if (_cur == null || now == null) return m;
            List<string> old = _cur.Axes.Count > 0 ? _cur.Axes
                : _cur.Set.Keys.Where(k => k.StartsWith("SUB|AX|", StringComparison.Ordinal)).Select(k => k.Substring(7)).OrderBy(x => x, new NaturalOrder()).ToList();
            for (int i = 0; i < Math.Min(old.Count, now.Count); i++) m[old[i]] = now[i];
            return m;
        }

        private void ShowAxes()
        {
            if (_cur == null) return;
            List<string> now = NewAxes();
            if (now == null) { _axes.Text = "Choose the Excel of this bridge."; return; }
            var m = AxisMap();
            int oldN = _cur.Axes.Count > 0 ? _cur.Axes.Count : _cur.Set.Keys.Count(k => k.StartsWith("SUB|AX|", StringComparison.Ordinal));
            _axes.Text = "Axes (in order):  " + string.Join("   ", m.Select(kv => kv.Key + " → " + kv.Value))
                       + (oldN != now.Count ? $"\n{oldN} axes there, {now.Count} here: the extra ones are left out." : "");
        }

        // ---------------------------------------------------------------- the settings of an item into this project
        private static bool OfItem(string item, string k)
        {
            switch (item)
            {
                case "Create Deck": return k.StartsWith("DECK|", StringComparison.Ordinal);
                case "Substructure": return k.StartsWith("SUB|AX|", StringComparison.Ordinal);
                case "Create Sheets › General Arrangement": return k.StartsWith("GA|", StringComparison.Ordinal) || k == "SHEETS|TB";
                case "Create Sheets › Foundation Layout": return k.StartsWith("FL|", StringComparison.Ordinal) || k == "SHEETS|TB";
                case "Create Sheets › Deck Sections": return k.StartsWith("SHEETS|", StringComparison.Ordinal);
                case "Tendon Profile": return k.StartsWith("TEN|", StringComparison.Ordinal);
            }
            return false;
        }

        private string Rename(string k, string v, Dictionary<string, string> ax, out string key)
        {
            key = k;
            string R(string a) => a != null && ax.TryGetValue(a.Trim(), out string n) ? n : a;
            if (k.StartsWith("SUB|AX|", StringComparison.Ordinal))
            {
                string a = k.Substring(7);
                if (!ax.ContainsKey(a)) { key = null; return v; }          // no such axis here
                key = "SUB|AX|" + ax[a];
                return v;
            }
            if (k == "GA|AXB" || k == "GA|AXM") return R(v);
            if (k == "GA|PERAXIS")
                return string.Join("\n", v.Split('\n').Select(l => { string[] p = l.Split('|'); if (p.Length > 0) p[0] = R(p[0]); return string.Join("|", p); }));
            return v;
        }

        private int PutSettings(string item, StringBuilder log)
        {
            var ax = AxisMap();
            var set = _cur.Set.Where(kv => OfItem(item, kv.Key)).ToList();
            var (fams, tmpl, types) = ProjectLibrary.Uses(set.ToDictionary(kv => kv.Key, kv => kv.Value));
            int n = 0;
            using (var t = new Transaction(_doc, "AB Bridges - assign settings"))
            {
                t.Start();
                var map = AbStore.Load(_doc);
                foreach (var kv in set)
                {
                    string v = Rename(kv.Key, kv.Value, ax, out string key);
                    if (key == null) continue;
                    // Substructure: the axis takes its own name inside its settings too
                    if (key.StartsWith("SUB|AX|", StringComparison.Ordinal))
                    {
                        try { SubAxis sa = SubAxis.Decode(key.Substring(7), v); sa.Name = key.Substring(7); v = sa.Encode(); } catch { }
                    }
                    map[key] = v; n++;
                }
                if (File.Exists(_excel.Text)) map["SUB|EXCEL"] = _excel.Text;
                AbStore.Save(_doc, map);
                t.Commit();
            }
            Resources(fams, tmpl, types, log);
            return n;
        }

        // what the settings use and this project does not have: from the Library
        private void Resources(HashSet<string> fams, HashSet<string> tmpl, HashSet<string> types, StringBuilder log)
        {
            var have = new HashSet<string>(new FilteredElementCollector(_doc).OfClass(typeof(Family)).Cast<Family>().Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            var missF = fams.Where(f => !have.Contains(f)).ToList();
            if (missF.Count > 0)
                using (var t = new Transaction(_doc, "AB Bridges - assign families"))
                {
                    t.Start();
                    foreach (string f in missF)
                    {
                        string fp = Path.Combine(_cur.Dir, "families", ProjectLibrary.Safe(f) + ".rfa");
                        if (!File.Exists(fp)) { log.AppendLine("Family not kept: " + f); continue; }
                        try { _doc.LoadFamily(fp, new DeckBuilder.LoadOpts(), out Family _); log.AppendLine("Family loaded: " + f); }
                        catch (Exception ex) { log.AppendLine($"Family {f}: {ex.Message}"); }
                    }
                    t.Commit();
                }
            var haveT = new HashSet<string>(new FilteredElementCollector(_doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate).Select(v => v.Name), StringComparer.OrdinalIgnoreCase);
            var haveY = new HashSet<string>(new FilteredElementCollector(_doc).OfClass(typeof(FilledRegionType)).Cast<Element>().Select(x => x.Name)
                .Concat(new FilteredElementCollector(_doc).OfClass(typeof(SpotDimensionType)).Cast<Element>().Select(x => x.Name)), StringComparer.OrdinalIgnoreCase);
            var missT = tmpl.Where(x => !haveT.Contains(x)).ToList();
            var missY = types.Where(x => !haveY.Contains(x)).ToList();
            if (missT.Count + missY.Count == 0) return;
            string lib = Path.Combine(_cur.Dir, "standards.rvt");
            if (!File.Exists(lib)) { foreach (string x in missT.Concat(missY)) log.AppendLine("Not kept: " + x); return; }
            Document ld = null;
            try
            {
                ld = _data.Application.Application.OpenDocumentFile(lib);
                var ids = new List<ElementId>();
                ids.AddRange(new FilteredElementCollector(ld).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate && missT.Contains(v.Name)).Select(v => v.Id));
                ids.AddRange(new FilteredElementCollector(ld).OfClass(typeof(FilledRegionType)).Cast<Element>().Where(x => missY.Contains(x.Name)).Select(x => x.Id));
                ids.AddRange(new FilteredElementCollector(ld).OfClass(typeof(SpotDimensionType)).Cast<Element>().Where(x => missY.Contains(x.Name)).Select(x => x.Id));
                if (ids.Count > 0)
                    using (var t = new Transaction(_doc, "AB Bridges - assign templates"))
                    {
                        t.Start();
                        var opt = new CopyPasteOptions();
                        opt.SetDuplicateTypeNamesHandler(new ProjectLibrary.KeepTheirs());
                        ElementTransformUtils.CopyElements(ld, ids, _doc, Transform.Identity, opt);
                        t.Commit();
                        log.AppendLine($"View templates / types copied: {ids.Count}");
                    }
            }
            catch (Exception ex) { log.AppendLine("Templates / types not copied: " + ex.Message); }
            finally { try { ld?.Close(false); } catch { } }
        }

        // ---------------------------------------------------------------- Edit: the settings in, then the tool's own window
        private void Edit(string item, Label state)
        {
            if (_cur == null) return;
            var log = new StringBuilder();
            try
            {
                PutSettings(item, log);
                _edited.Add(item);
                string msg = "";
                var els = new ElementSet();
                if (item == "Create Deck") { Deck(); state.Text = "✓ done"; return; }
                if (item == "Substructure") new SubstructureCommand().Execute(_data, ref msg, els);
                else if (item.StartsWith("Create Sheets", StringComparison.Ordinal)) new CreateSheetsCommand().Execute(_data, ref msg, els);
                else if (item == "Tendon Profile") new TendonExcelCommand().Execute(_data, ref msg, els);
                state.Text = "edited";
            }
            catch (Exception ex) { state.Text = "✗ " + ex.Message; }
            if (log.Length > 0) { _log += log.ToString(); _msg.Text = log.ToString().Split('\n')[0]; }
        }

        private void Deck()
        {
            CreateForm.LastExcel = _excel.Text;
            CreateForm.LastSwap = _cur.Set.TryGetValue("DECK|SWAP", out string sw) && sw == "1";
            string msg = "";
            new CreateDeckCommand().Execute(_data, ref msg, new ElementSet());
        }

        // ---------------------------------------------------------------- Assign: every item checked, in order
        private void Assign()
        {
            if (_cur == null) { _msg.Text = "Choose an earlier project."; return; }
            if (!File.Exists(_excel.Text)) { _msg.Text = "Choose the Excel of this bridge."; return; }
            var todo = _rows.Where(r => r.on.Checked).ToList();
            if (todo.Count == 0) { _msg.Text = "Nothing is checked."; return; }
            var log = new StringBuilder();
            _bar.Maximum = todo.Count * 2; _bar.Value = 0;
            _go.Enabled = false; Cursor = Cursors.WaitCursor;
            int ok = 0;
            try
            {
                BridgeExcel bx = BridgeExcel.Load(_excel.Text, true);
                foreach (var r in todo)
                {
                    r.state.Text = "…"; r.state.ForeColor = Color.DimGray;
                    _msg.Text = r.item + " - settings…"; System.Windows.Forms.Application.DoEvents();
                    try { if (!_edited.Contains(r.item)) PutSettings(r.item, log); }
                    catch (Exception ex) { log.AppendLine(r.item + " settings: " + ex.Message); }
                    _bar.Value++;
                    _msg.Text = r.item + "…"; System.Windows.Forms.Application.DoEvents();
                    string res;
                    try { res = Run(r.item, bx); }
                    catch (Exception ex) { res = "Error: " + ex.Message; }
                    bool bad = res.StartsWith("Error", StringComparison.Ordinal);
                    bool warn = !bad && res.Contains("\n") && res.Trim().Split('\n').Length > 1;
                    r.state.Text = bad ? "✗ failed" : warn ? "⚠ see details" : "✓ done";
                    r.state.ForeColor = bad ? Color.Firebrick : warn ? Color.DarkOrange : Color.FromArgb(22, 128, 61);
                    if (!bad) ok++;
                    log.AppendLine("— " + r.item).AppendLine(res.Trim()).AppendLine();
                    RevitInsight.Result(_doc, "Assign › " + r.item, res);
                    _bar.Value++;
                    System.Windows.Forms.Application.DoEvents();
                }
            }
            catch (Exception ex) { log.AppendLine("Error: " + ex.Message); }
            finally { _go.Enabled = true; Cursor = Cursors.Default; }
            _log = log.ToString();
            _msg.Text = $"✓ {ok} of {todo.Count} item(s) assigned from {_cur.Name}   (click for the details)";
        }

        private string Run(string item, BridgeExcel bx)
        {
            string msg = "";
            switch (item)
            {
                case "Create Deck":
                    Deck();
                    return "Create Deck: done in its window.";
                case "Substructure":
                    return SubstructureCommand.RunHeadless(_doc, _excel.Text);
                case "Tendon Profile":
                    var res = TendonRun.Run(_data, false);
                    return res == Result.Succeeded ? "Tendon Profile made." : "Tendon Profile: " + res;
            }
            // Create Sheets: the page from the settings now in this project
            var map = AbStore.Load(_doc);
            SheetsSettings st = SheetsForm.FromMap(_doc, map, bx, _excel.Text);
            FamilySymbol tb = new FilteredElementCollector(_doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>().FirstOrDefault(x => x.FamilyName + " : " + x.Name == st.TitleBlock)
                ?? new FilteredElementCollector(_doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().FirstOrDefault();
            if (item.Contains("General")) return GaRun.RunGa(_doc, bx, st.Bridge, tb, st.Ga, map, false);
            if (item.Contains("Foundation")) return GaRun.RunFl(_doc, bx, st.Bridge, tb, st.Fl, map, false);
            return SheetsRun.Run(_doc, st, map, false);
        }

        private sealed class NaturalOrder : IComparer<string>
        {
            public int Compare(string a, string b)
            {
                string na = new string((a ?? "").Where(char.IsDigit).ToArray()), nb = new string((b ?? "").Where(char.IsDigit).ToArray());
                int c = string.Compare(new string((a ?? "").Where(ch => !char.IsDigit(ch)).ToArray()), new string((b ?? "").Where(ch => !char.IsDigit(ch)).ToArray()), StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                return (long.TryParse(na, out long x) ? x : 0).CompareTo(long.TryParse(nb, out long y) ? y : 0);
            }
        }
    }
}
