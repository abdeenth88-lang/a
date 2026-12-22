// AB Bridges for Revit - "Create Deck" command and its dialog.

using System;
using System.Collections.Generic;
using System.Drawing;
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
using Panel = System.Windows.Forms.Panel;
using TextBox = System.Windows.Forms.TextBox;
using CheckBox = System.Windows.Forms.CheckBox;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using ComboBox = System.Windows.Forms.ComboBox;

namespace ABBridgesRevit
{
    [Transaction(TransactionMode.Manual)]
    public class CreateDeckCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try { RevitInsight.Tool(data?.Application?.ActiveUIDocument?.Document, "Create Deck"); } catch { }
            try { return Run(data, ref message); }
            catch (Exception ex)
            {
                DeckProgress.Finish("Error: " + ex.Message + "\n\n" + ex);
                var td = new TaskDialog("AB Bridges - error")
                {
                    MainInstruction = ex.GetType().Name + ": " + ex.Message,
                    ExpandedContent = ex.ToString()
                };
                td.Show();
                return Result.Cancelled;
            }
        }

        private Result Run(ExternalCommandData data, ref string message)
        {
            UIApplication uiapp = data.Application;
            Document doc = uiapp.ActiveUIDocument?.Document;
            if (doc == null) { message = "Open a project first."; return Result.Failed; }
            if (doc.IsFamilyDocument && !BridgeChooser.Ask(doc)) return Result.Cancelled;
            AbDefaults.Load(doc);                                     // the AB families of the Excel are there without Insert > Load Family
            var families = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                .Where(f => f.IsEditable && !f.IsInPlace).ToList();

            // inside an adaptive / mass family: build right here (fast, no loading into the project)
            if (doc.IsFamilyDocument)
            {
                using (var form = new CreateForm(families, true))
                {
                    if (form.ShowDialog() != DialogResult.OK) return Result.Cancelled;
                    var fopt = new BuildOptions { Swap = form.Swap, Shared = false };
                    var flog = new StringBuilder();
                    DeckProgress.Start(form.Excel, form.Chosen.Count);
                    int fgi = 0;
                    foreach (FamilyGroup g in form.Chosen)
                    {
                        DeckProgress.Group(fgi++, g.FamilyName);
                        Family profile = families.FirstOrDefault(f => f.Name == g.FamilyName);
                        if (profile == null) { flog.AppendLine($"Family {g.Number}: \"{g.FamilyName}\" is not loaded in this family - load it first (Insert > Load Family)."); continue; }
                        try { flog.AppendLine(DeckBuilder.BuildHere(doc, form.Excel, g, profile, fopt)); }
                        catch (Exception ex) { flog.AppendLine($"Family {g.Number} ({g.FamilyName}) failed: {ex.Message}"); }
                    }
                    if (!DeckProgress.Finish(flog.ToString()))
                        new TaskDialog("AB Bridges") { MainInstruction = "Create Deck (in this family)", MainContent = flog.ToString() }.Show();
                }
                return Result.Succeeded;
            }

            using (var form = new CreateForm(families, false, doc))
            {
                // the Project Base Point (shared, m): the origin of the deck family - no question, the project is not moved
                XYZ pbpFt = BasePoint.GetProjectBasePoint(doc).SharedPosition;
                double M(double ft) => UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Meters);
                double[] pbp = { M(pbpFt.X), M(pbpFt.Y), M(pbpFt.Z) };

                // 1. the families (Next)  2. the deck in 3D, nothing built yet (Create / Back)
                // one window: page 1 the bridge and the families (Next), page 2 the 3D (Back / Create)
                DeckProgress.Open(form);
                if (DeckProgress.Current == null)
                {
                    // the window could not open: the families dialog alone, then the 3D
                    if (form.ShowDialog() != DialogResult.OK) return Result.Cancelled;
                    DeckProgress.Start(form.Excel, form.Chosen.Count, form.Chosen.Select(g => g.FamilyName).ToList());
                }
                DeckProgress.Ask ans = DeckProgress.WaitForCreate();
                if (ans != DeckProgress.Ask.Create) { DeckProgress.CloseNow(); return Result.Cancelled; }

                string template = DeckBuilder.FindTemplate(uiapp.Application);
                if (template == null || !File.Exists(template))
                {
                    using (var dlg = new OpenFileDialog { Title = "Choose the adaptive family template (Metric Generic Model Adaptive.rft)", Filter = "Family template (*.rft)|*.rft" })
                    {
                        if (dlg.ShowDialog() != DialogResult.OK) return Result.Cancelled;
                        template = dlg.FileName;
                    }
                }

                // the same build as inside an adaptive family (one family with every group, so the cuts work), then
                // loaded into the project and placed at its shared coordinates from the survey point
                var log = new StringBuilder();
                DeckProgress.Step(0, "Reading the profile families…");
                var fopt = new BuildOptions { Swap = form.Swap, Shared = false, Template = template, Origin = pbp, Pieces = DeckProgress.PiecesSet, Roles = form.Roles, Source = form.Excel?.FilePath };
                string tmpDir = Path.Combine(Path.GetTempPath(), "ABBridges");
                Directory.CreateDirectory(tmpDir);
                string famName = string.Concat($"AB {form.Excel.BridgeName} - Deck".Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
                string famPath = Path.Combine(tmpDir, famName + ".rfa");

                // the profile families of the project -> files
                var profilePaths = new Dictionary<string, string>();
                foreach (string name in form.Chosen.Select(g => g.FamilyName).Distinct())
                {
                    Family pf = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(f => f.IsValidObject && f.Name == name);
                    if (pf == null) { log.AppendLine($"\"{name}\" is not loaded in this project - skipped."); continue; }
                    string pth = Path.Combine(tmpDir, string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".rfa");
                    Document pdoc = doc.EditFamily(pf);
                    try { pdoc.SaveAs(pth, new SaveAsOptions { OverwriteExistingFile = true }); }
                    finally { pdoc.Close(false); }
                    profilePaths[name] = pth;
                }

                // the deck family already in the project is edited (the chosen groups are added / replaced in it);
                // otherwise a new one is made from the adaptive template
                Family existing = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                    .FirstOrDefault(f => f.IsValidObject && f.Name == famName && f.IsEditable);
                Document fdoc = null;
                if (existing != null)
                {
                    // edited only if it was built by this add-in (it keeps what it made); an older / hand-made one is rebuilt
                    fdoc = doc.EditFamily(existing);
                    bool ours = false;
                    try { ours = AbStore.Load(fdoc).Keys.Any(k => k.StartsWith("ITEM|", StringComparison.Ordinal)); } catch { }
                    // built on another origin (not this Project Base Point): rebuilt, so every item sits on the same origin
                    if (ours && DeckBuilder.StoredOrigin(fdoc, out double oe, out double on, out double oz) &&
                        (Math.Abs(oe - pbp[0]) > 0.001 || Math.Abs(on - pbp[1]) > 0.001 || Math.Abs(oz - pbp[2]) > 0.001))
                    {
                        ours = false;
                        log.AppendLine($"\"{famName}\" was built on another origin - built again on the Project Base Point (build every family you need).");
                    }
                    if (ours)
                    {
                        // built before from the same Excel: Update (replace) or Add to the previous - one choice for all
                        var other = new List<string>();
                        var same = DeckBuilder.BuiltBefore(fdoc, form.Chosen.Select(g => g.FamilyName), form.Excel.FilePath, other);
                        fopt.AddFams = new HashSet<string>(other);                     // from another Excel: added, nothing asked
                        if (same.Count > 0)
                        {
                            int ans2 = UpdateOrAdd.Ask(DeckProgress.Current, same, Path.GetFileName(form.Excel.FilePath));
                            if (ans2 == 0) { fdoc.Close(false); DeckProgress.CloseNow(); return Result.Cancelled; }
                            if (ans2 == 2) foreach (string f in same) fopt.AddFams.Add(f);
                            log.AppendLine(ans2 == 2 ? $"Added to the previous: {string.Join(", ", same)}." : $"Updated (the previous one replaced): {string.Join(", ", same)}.");
                        }
                        log.AppendLine($"Editing \"{famName}\" already in this project.");
                    }
                    else
                    {
                        fdoc.Close(false);
                        fdoc = null;
                        log.AppendLine($"\"{famName}\" in this project was not built by this version - a new one is built and replaces it (build every family you need).");
                    }
                }
                if (fdoc == null) fdoc = uiapp.Application.NewFamilyDocument(template);
                Family loaded = null;
                try
                {
                    var inFam = new Dictionary<string, Family>();
                    using (var t = new Transaction(fdoc, "AB Bridges - load profiles"))
                    {
                        t.Start();
                        foreach (var kv in profilePaths)
                        {
                            Family f = null;
                            try { fdoc.LoadFamily(kv.Value, new DeckBuilder.LoadOpts(), out f); } catch { }
                            f = f ?? new FilteredElementCollector(fdoc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(x => x.Name == kv.Key);
                            if (f != null) inFam[kv.Key] = f;
                        }
                        t.Commit();
                    }
                    int gi = 0;
                    foreach (FamilyGroup g in form.Chosen)
                    {
                        DeckProgress.Group(gi++, g.FamilyName);
                        if (!inFam.TryGetValue(g.FamilyName, out Family prof)) continue;
                        try { log.AppendLine(DeckBuilder.BuildHere(fdoc, form.Excel, g, prof, fopt)); }
                        catch (Exception ex) { log.AppendLine($"Family {g.Number} ({g.FamilyName}) failed: {ex.Message}"); }
                    }
                    DeckProgress.Tail(0.05, "Saving the deck family…");
                    fdoc.SaveAs(famPath, new SaveAsOptions { OverwriteExistingFile = true });
                    DeckProgress.Tail(0.4, "Loading it into the project…");
                    loaded = fdoc.LoadFamily(doc, new DeckBuilder.LoadOpts());
                }
                finally { fdoc.Close(false); }

                if (loaded == null) log.AppendLine("The deck family could not be loaded into the project.");
                else
                {
                    FamilySymbol sym = loaded.GetFamilySymbolIds().Select(id => doc.GetElement(id) as FamilySymbol).FirstOrDefault(x => x != null);
                    string origin = sym?.LookupParameter(DeckBuilder.OriginParam)?.AsString();
                    // not kept in the type: the Excel base point is the family origin
                    if (!PlaceDeckCommand.TryParseOrigin(origin, out _, out _, out _) && form.Excel.BasePoint.HasValue)
                    {
                        var bp = form.Excel.BasePoint.Value;
                        origin = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0};{1};{2}", bp.E, bp.N, bp.Z);
                    }
                    if (sym == null || !PlaceDeckCommand.TryParseOrigin(origin, out double e, out double n, out double z))
                        log.AppendLine("The deck family has no origin - not placed.");
                    else
                    {
                        DeckProgress.Tail(0.8, "Placing the deck…");
                        log.AppendLine().AppendLine(PlaceDeckCommand.PlaceAt(doc, sym, e, n, z));
                        FamilyInstance placed = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                            .FirstOrDefault(fi => fi.Symbol?.Id == sym.Id);
                        if (placed != null) ShowDeck.Set(placed.Id);
                        log.AppendLine().AppendLine(PlaceDeckCommand.Check(doc, sym, e, n, z, form.Excel));
                    }
                }

                if (!DeckProgress.Finish(log.ToString()))
                    new TaskDialog("AB Bridges") { MainInstruction = "Create Deck", MainContent = log.ToString() }.Show();
                RevitInsight.Result(doc, "Create Deck", log.ToString());
                // what was chosen is kept in the project (Assign from Project)
                try
                {
                    var m = AbStore.Load(doc);
                    m["DECK|FAMS"] = string.Join("|", form.Chosen.Select(g => g.FamilyName).Distinct());
                    m["DECK|SWAP"] = form.Swap ? "1" : "0";
                    m["DECK|EXCEL"] = form.Excel?.FilePath ?? "";
                    using (var t = new Transaction(doc, "AB Bridges - deck settings")) { t.Start(); AbStore.Save(doc, m); t.Commit(); }
                }
                catch { }
            }
            return Result.Succeeded;
        }
    }

    internal sealed class CreateForm : Form
    {
        internal static string LastExcel = "";
        internal static bool LastSwap, LastShared = true;

        private static readonly Color Navy = Color.FromArgb(31, 58, 95);
        private readonly List<Family> _families;
        private readonly TextBox _tb;
        private readonly TreeView _tree;
        private bool _syncing;
        private readonly CheckBox _swap, _shared;
        private readonly Label _info;

        public BridgeExcel Excel { get; private set; }
        public List<FamilyGroup> Chosen { get; private set; } = new List<FamilyGroup>();
        public bool Swap => _swap.Checked;
        // inside the Create Deck window (page 1): its own Next / Close are hidden, Next of the window calls PressNext
        public event Action NextPressed;
        private bool _embedded;
        private Button _ok, _closeB;
        public bool Embedded { get => _embedded; set { _embedded = value; if (_ok != null) _ok.Visible = !value; if (_closeB != null) _closeB.Visible = !value; if (value) BuildCards(); } }
        private readonly Document _doc;
        private Button _browseB;
        private Label _note;
        public void PressNext() => OnOk();
        private readonly ComboBox _cbBridge;
        private readonly List<BridgeRec> _recs = new List<BridgeRec>();
        public bool Shared => _shared.Checked;

        private readonly bool _inFamily;

        public CreateForm(List<Family> families, bool inFamily, Document doc = null)
        {
            _inFamily = inFamily;
            _families = families;
            _doc = doc;
            Text = inFamily ? "AB Bridges - Create Deck (in this family)" : "AB Bridges - Create Deck";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = ABBridgesRevit.Ui.F("Segoe UI", 9.5f);
            BackColor = Color.White;
            ShowInTaskbar = false;
            ClientSize = new Size(600, 440);

            // the bridge (saved in this project) - its Excel; or another Excel file
            Controls.Add(new Label { Text = "Bridge", Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9.5f), Location = new Point(20, 22), AutoSize = true });
            _cbBridge = new ComboBox { Location = new Point(100, 18), Size = new Size(480, 25), DropDownStyle = ComboBoxStyle.DropDownList };
            try { if (doc != null) _recs.AddRange(BridgeStore.All(doc)); } catch { }
            foreach (BridgeRec r in _recs) _cbBridge.Items.Add(r.Name);
            _cbBridge.Items.Add("Other Excel file…");
            Controls.Add(_cbBridge);
            SearchCombo.Attach(_cbBridge);
            const int dy = 40;

            Controls.Add(new Label { Text = "Excel file", Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9.5f), Location = new Point(20, 22 + dy), AutoSize = true });
            _tb = new TextBox { Location = new Point(100, 18 + dy), Size = new Size(380, 25), Text = LastExcel };
            _tb.Leave += (s, e) => LoadExcel();
            var b = Btn("Browse...", new Point(490, 16 + dy), 90, false); _browseB = b;
            b.Click += (s, e) => Browse();
            Controls.Add(_tb);
            Controls.Add(b);

            var head = new Panel { Location = new Point(20, 60 + dy), Size = new Size(560, 28), BackColor = Navy };
            head.Controls.Add(new Label { Text = "Families to build (from the Parameters sheet)", ForeColor = Color.White, Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9.5f), Location = new Point(8, 5), AutoSize = true });
            Controls.Add(head);
            // families, and under the corbel / outrigger families every instance (CB-Start, CB-End / A1, P1, ...): all checked
            _tree = new TreeView { Location = new Point(20, 88 + dy), Size = new Size(560, 150), CheckBoxes = true, BorderStyle = BorderStyle.FixedSingle, ShowLines = true, FullRowSelect = false, HideSelection = true };
            _tree.AfterCheck += OnAfterCheck;
            Controls.Add(_tree);

            _info = new Label { Location = new Point(20, 244 + dy), Size = new Size(560, 20), ForeColor = Color.FromArgb(107, 114, 128) };
            Controls.Add(_info);
            _swap = new CheckBox { Text = "Swap points (point 1 = left edge instead of right)", Location = new Point(20, 270 + dy), AutoSize = true, Checked = LastSwap };
            _shared = new CheckBox { Text = "Excel X / Y / Z are shared coordinates", Location = new Point(20, 296 + dy), AutoSize = true, Checked = LastShared };
            Controls.Add(_swap);
            Controls.Add(_shared);
            if (!inFamily)
            {
                // the project build is always placed from the survey point (shared coordinates)
                _shared.Checked = true;
                _shared.Visible = false;
                _note = new Label { Text = "Built as one family around the Project Base Point, placed at its shared coordinates.", Location = new Point(20, 298 + dy), Size = new Size(560, 20), ForeColor = Color.FromArgb(107, 114, 128) };
                Controls.Add(_note);
            }
            if (inFamily)
            {
                // a family has no shared coordinates: the deck is built around the first left point of the Excel
                _shared.Checked = false;
                _shared.Visible = false;
                Controls.Add(new Label { Text = "Built in this family around the Excel base point (0,0,0); re-running replaces only the checked items.", Location = new Point(20, 298 + dy), Size = new Size(560, 20), ForeColor = Color.FromArgb(107, 114, 128) });
            }

            Controls.Add(new Panel { Location = new Point(0, 340 + dy), Size = new Size(600, 1), BackColor = Color.FromArgb(220, 224, 230) });
            var ok = Btn("Next  ›", new Point(394, 352 + dy), 100, true); _ok = ok;
            var close = Btn("Close", new Point(500, 352 + dy), 80, false); _closeB = close;
            close.DialogResult = DialogResult.Cancel;
            ok.Click += (s, e) => OnOk();
            Controls.Add(ok);
            Controls.Add(close);
            AcceptButton = ok;
            CancelButton = close;

            // the current bridge first; choosing one loads its Excel
            _cbBridge.SelectedIndexChanged += (s, e) =>
            {
                int i = _cbBridge.SelectedIndex;
                if (i >= 0 && i < _recs.Count)
                {
                    string x = BridgeStore.ExcelOf(_recs[i]);
                    if (x == null) { _info.Text = "This bridge has no Excel yet (Civil 3D Setup > Next > Generate Excel)."; _tree.Nodes.Clear(); Excel = null; return; }
                    _tb.Text = x; LoadExcel();
                }
                else if (i == _recs.Count) Browse();
            };
            string cur = "";
            try { if (doc != null) cur = BridgeStore.Current(doc); } catch { }
            int ci = _recs.FindIndex(r => r.Name == cur);
            if (ci >= 0) _cbBridge.SelectedIndex = ci;
            else if (File.Exists(LastExcel)) LoadExcel();
        }

        private static Button Btn(string text, Point at, int w, bool primary)
        {
            var b = new ABBridgesRevit.AbButton
            {
                Text = text, Location = at, Size = new Size(w, 30), FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Navy : Color.White, ForeColor = primary ? Color.White : Navy, Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderColor = Navy;
            return b;
        }

        private void Browse()
        {
            using (var dlg = new OpenFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", Title = "Bridge Excel (after editing the parameters)" })
            {
                try { if (File.Exists(_tb.Text)) dlg.InitialDirectory = Path.GetDirectoryName(_tb.Text); } catch { }
                if (dlg.ShowDialog(this) == DialogResult.OK) { _tb.Text = dlg.FileName; LoadExcel(); }
            }
        }

        private sealed class Item
        {
            public FamilyGroup G;
            public bool Loaded;
            public override string ToString()
            {
                string what = G.PerInstance ? $"{G.Instances.Count} instance(s)" : $"{G.Instances.FirstOrDefault().nos?.Count ?? 0} stations";
                return $"Family {G.Number}  —  {(string.IsNullOrEmpty(G.FamilyName) ? "(no family name - run Read Family Parameters)" : G.FamilyName)}   ·   {what}" +
                       (Loaded ? "" : "   (not in this project)");
            }
        }

        // "OR-A1" -> "A1" (outriggers are shown by the axis name); corbels keep CB-Start / CB-End
        private static string Show(string inst) => inst.StartsWith("OR-", StringComparison.OrdinalIgnoreCase) ? inst.Substring(3) : inst;

        private void OnAfterCheck(object sender, TreeViewEventArgs e)
        {
            if (_syncing || e.Action == TreeViewAction.Unknown) return;
            _syncing = true;
            try
            {
                if (e.Node.Parent == null)
                    foreach (TreeNode c in e.Node.Nodes) c.Checked = e.Node.Checked;            // family on / off -> all its instances
                else
                    e.Node.Parent.Checked = e.Node.Parent.Nodes.Cast<TreeNode>().Any(c => c.Checked);
            }
            finally { _syncing = false; }
        }

        private void LoadExcel()
        {
            _tree.Nodes.Clear();
            Excel = null;
            string p = _tb.Text.Trim();
            if (!File.Exists(p)) { _info.Text = ""; return; }
            try
            {
                Excel = BridgeExcel.Load(p);
                _syncing = true;
                foreach (FamilyGroup g in Excel.Groups)
                {
                    bool loaded = _families.Any(f => f.Name == g.FamilyName);
                    var it = new Item { G = g, Loaded = loaded };
                    var node = new TreeNode(it.ToString()) { Tag = it, Checked = loaded };
                    if (!loaded) node.ForeColor = Color.FromArgb(150, 150, 150);
                    if (g.PerInstance)
                        foreach (var inst in g.Instances)
                            node.Nodes.Add(new TreeNode(Show(inst.name) + $"   ({inst.nos.Count} stations)") { Tag = inst.name, Checked = loaded });
                    _tree.Nodes.Add(node);
                }
                _tree.ExpandAll();
                _syncing = false;
                if (_rolesBody != null && _tree.Nodes.Count > 0) _tree.SelectedNode = _tree.Nodes[0];   // its Solid / Void on the right
                int pts = Excel.Stations.Values.Count(s => s.HasPoints);
                _info.Text = $"{Excel.BridgeName}: {Excel.Stations.Count} stations ({pts} with left/right points).";
            }
            catch (Exception ex)
            {
                _info.Text = "Could not read the Excel: " + ex.Message;
            }
        }


        // ================================================================ page 1 of the Create Deck window: cards across the page
        // Bridge (the bridge, its Excel) · Families to build · Solid / Void of the family picked (its Yes/No, with the profile drawn) · Options
        private Panel _rolesBody;
        private Label _rolesTitle;
        private RolesPreview _preview;
        private readonly Dictionary<string, (List<string> solids, List<string> voids)> _roles = new Dictionary<string, (List<string>, List<string>)>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ProfileLines> _lines = new Dictionary<string, ProfileLines>(StringComparer.OrdinalIgnoreCase);
        private string _rolesFam;
        // the Yes/No of the solid and of every void, per profile family (chosen here; the build uses only these)
        public Dictionary<string, (List<string> solids, List<string> voids)> Roles => _roles;

        internal sealed class ProfileLines
        {
            public List<string> YesNo = new List<string>();
            public List<(List<PointF> pts, string ctrl)> Lines = new List<(List<PointF>, string)>();
            public string Error;
        }

        private static Panel Card(string title, out Panel body)
        {
            var card = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(14, 36, 14, 12), Margin = new Padding(8) };
            card.Paint += (s, e) => { using (var pn = new Pen(DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(217, 222, 229))) e.Graphics.DrawRectangle(pn, 0, 0, card.Width - 1, card.Height - 1); };
            var t = new Label { Text = title, Font = LinkTheme.Bold, ForeColor = Brand.Navy, AutoSize = true, Location = new Point(14, 10) };
            card.Controls.Add(t);
            body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            card.Controls.Add(body);
            return card;
        }

        private void BuildCards()
        {
            SuspendLayout();
            foreach (System.Windows.Forms.Control c in Controls.Cast<System.Windows.Forms.Control>().ToList()) Controls.Remove(c);
            BackColor = LinkTheme.Page;
            Padding = new Padding(8);

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, BackColor = LinkTheme.Page };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 164));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 118));

            // Bridge
            var cBridge = Card("Bridge and Excel", out Panel bb);
            var lb1 = new Label { Text = "Bridge", Font = LinkTheme.Bold, Location = new Point(0, 6), AutoSize = true };
            var lb2 = new Label { Text = "Excel file", Font = LinkTheme.Bold, Location = new Point(0, 44), AutoSize = true };
            _cbBridge.Location = new Point(96, 2); _cbBridge.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _tb.Location = new Point(96, 40); _tb.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _browseB.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _info.Location = new Point(96, 74); _info.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; _info.AutoEllipsis = true;
            bb.Controls.AddRange(new System.Windows.Forms.Control[] { lb1, lb2, _cbBridge, _tb, _browseB, _info });
            // fixed widths (not across the whole page): the Excel box and Browse next to it, the bridge info under them
            _cbBridge.Anchor = _tb.Anchor = _browseB.Anchor = _info.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _info.Height = 22; _info.ForeColor = DarkMode.Dark ? Color.FromArgb(160, 172, 186) : Color.FromArgb(90, 98, 110);
            bb.Layout += (s, e) =>
            {
                int w = Math.Max(300, bb.Width - 96 - _browseB.Width - 8);
                _cbBridge.Width = w + 8 + _browseB.Width;
                _tb.Width = w;
                _browseB.Location = new Point(96 + w + 8, 38);
                _info.Width = Math.Max(300, bb.Width - 96);
            };
            grid.Controls.Add(cBridge, 0, 0); grid.SetColumnSpan(cBridge, 2);

            // Families to build
            var cFam = Card("Families to build (from the Parameters sheet)", out Panel fb);
            _tree.Dock = DockStyle.Fill; _tree.BorderStyle = BorderStyle.None; _tree.ItemHeight = 24;
            _tree.AfterSelect += (s, e) => { var n = e.Node; while (n?.Parent != null) n = n.Parent; if (n?.Tag is Item it) ShowRoles(it); };
            fb.Controls.Add(_tree);
            fb.Controls.Add(new Label { Dock = DockStyle.Bottom, Height = 20, ForeColor = Color.FromArgb(107, 114, 128), Text = "Click a family to choose the Yes/No of its solid and its voids (right)." });
            grid.Controls.Add(cFam, 0, 1);

            // Solid / Void of the family picked
            var cRoles = Card("Solid / Void", out Panel rb);
            _rolesTitle = new Label { Dock = DockStyle.Top, Height = 22, ForeColor = Color.FromArgb(107, 114, 128), Text = "Pick a family on the left." };
            _rolesBody = new Panel { Dock = DockStyle.Top, Height = 210, AutoScroll = true, BackColor = Color.White };
            _preview = new RolesPreview { Dock = DockStyle.Fill };
            rb.Controls.Add(_preview);
            rb.Controls.Add(_rolesBody);
            rb.Controls.Add(_rolesTitle);
            grid.Controls.Add(cRoles, 1, 1);

            // Options
            var cOpt = Card("Options", out Panel ob);
            _swap.Location = new Point(0, 2);
            ob.Controls.Add(_swap);
            if (_note != null) { _note.Location = new Point(0, 28); _note.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; _note.AutoEllipsis = true; ob.Controls.Add(_note); ob.Layout += (s, e) => _note.Width = ob.Width; }
            grid.Controls.Add(cOpt, 0, 2); grid.SetColumnSpan(cOpt, 2);

            Controls.Add(grid);
            AcceptButton = null; CancelButton = null;
            _tree.HideSelection = false;
            ResumeLayout(true);
            if (_tree.Nodes.Count > 0) _tree.SelectedNode = _tree.Nodes[0];
        }

        // the Yes/No of the family (from the family itself) and its lines, each with the Yes/No that shows it
        private ProfileLines ReadProfile(string famName)
        {
            if (_lines.TryGetValue(famName, out ProfileLines pl)) return pl;
            pl = new ProfileLines();
            Family f = _families.FirstOrDefault(x => x.Name == famName);
            if (f == null || _doc == null) { pl.Error = "not in this project"; _lines[famName] = pl; return pl; }
            Document fd = null;
            try
            {
                fd = _doc.EditFamily(f);
                FamilyManager fm = fd.FamilyManager;
                foreach (FamilyParameter p in fm.Parameters)
                    try { if (SpecTypeId.Boolean.YesNo.Equals(p.Definition.GetDataType())) pl.YesNo.Add(p.Definition.Name); } catch { }
                pl.YesNo.Sort(StringComparer.OrdinalIgnoreCase);
                var raw = new List<(List<XYZ> pts, string ctrl)>();
                foreach (CurveElement ce in new FilteredElementCollector(fd).OfClass(typeof(CurveElement)).Cast<CurveElement>())
                {
                    try
                    {
                        if (ce is CurveByPoints cbp && cbp.IsReferenceLine) continue;
                        string style = (ce.LineStyle as GraphicsStyle)?.GraphicsStyleCategory?.Name ?? "";
                        if (style.IndexOf("Reference", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        Curve c = ce.GeometryCurve;
                        if (c == null) continue;
                        string ctrl = null;
                        Parameter vis = ce.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                        if (vis != null) ctrl = fm.GetAssociatedFamilyParameter(vis)?.Definition.Name;
                        raw.Add((c.Tessellate().ToList(), ctrl));
                    }
                    catch { }
                }
                // onto the plane of the lines (2D)
                var all = raw.SelectMany(r => r.pts).ToList();
                if (all.Count >= 3)
                {
                    XYZ o = all[0], far = all.OrderByDescending(q => q.DistanceTo(o)).First();
                    XYZ u = (far - o).Normalize(), nrm = null;
                    foreach (XYZ q in all) { XYZ cr = u.CrossProduct(q - o); if (cr.GetLength() > 1e-6) { nrm = cr.Normalize(); break; } }
                    if (nrm != null)
                    {
                        XYZ v = nrm.CrossProduct(u);
                        if (v.Z < 0 && Math.Abs(v.Z) > 0.3) { v = -v; }
                        foreach (var r in raw) pl.Lines.Add((r.pts.Select(q => new PointF((float)(q - o).DotProduct(u), (float)(q - o).DotProduct(v))).ToList(), r.ctrl));
                    }
                }
            }
            catch (Exception ex) { pl.Error = ex.Message; }
            finally { try { fd?.Close(false); } catch { } }
            _lines[famName] = pl;
            return pl;
        }

        private void ShowRoles(Item it)
        {
            string fam = it?.G?.FamilyName;
            if (string.IsNullOrEmpty(fam) || _rolesBody == null) return;
            _rolesFam = fam;
            Cursor = Cursors.WaitCursor;
            ProfileLines pl = ReadProfile(fam);
            Cursor = Cursors.Default;
            if (!_roles.ContainsKey(fam))
                _roles[fam] = (pl.YesNo.Where(n => n.TrimStart().StartsWith("solid", StringComparison.OrdinalIgnoreCase)).ToList(),
                               pl.YesNo.Where(n => n.TrimStart().StartsWith("void", StringComparison.OrdinalIgnoreCase)).ToList());
            _rolesTitle.Text = pl.Error != null ? $"{fam}: {pl.Error}" : $"{fam}  ·  {pl.YesNo.Count} Yes/No";
            FillRoles(pl);
        }

        private void FillRoles(ProfileLines pl)
        {
            var r = _roles[_rolesFam];
            _rolesBody.SuspendLayout();
            foreach (System.Windows.Forms.Control c in _rolesBody.Controls.Cast<System.Windows.Forms.Control>().ToList()) { _rolesBody.Controls.Remove(c); c.Dispose(); }
            int y = 2;
            void Section(string title, List<string> list)
            {
                _rolesBody.Controls.Add(new Label { Text = title, Font = LinkTheme.Bold, Location = new Point(0, y + 3), AutoSize = true });
                var add = new LinkButton("+", 70, y, 34);
                add.Click += (s, e) => { string pick = pl.YesNo.FirstOrDefault(n => !r.solids.Contains(n) && !r.voids.Contains(n)) ?? pl.YesNo.FirstOrDefault(); if (pick != null) { list.Add(pick); FillRoles(pl); } };
                _rolesBody.Controls.Add(add);
                y += 34;
                for (int i = 0; i < list.Count; i++)
                {
                    int k = i;
                    var cb = new ComboBox { Location = new Point(16, y), Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
                    foreach (string n in pl.YesNo) cb.Items.Add(n);
                    if (!cb.Items.Contains(list[k])) cb.Items.Add(list[k]);
                    cb.SelectedItem = list[k];
                    cb.SelectedIndexChanged += (s, e) => { list[k] = (string)cb.SelectedItem; _preview.Set(pl, r.solids, r.voids); };
                    var del = new LinkButton("−", 244, y - 1, 34);
                    del.Click += (s, e) => { list.RemoveAt(k); FillRoles(pl); };
                    _rolesBody.Controls.Add(cb); _rolesBody.Controls.Add(del);
                    y += 32;
                }
                y += 6;
            }
            Section("Solid", r.solids);
            Section("Void", r.voids);
            _rolesBody.Height = Math.Min(260, y + 4);
            _rolesBody.ResumeLayout();
            try { DarkMode.Apply(_rolesBody); } catch { }
            _preview.Set(pl, r.solids, r.voids);
        }

        // the profile drawn: the solid lines in one colour, each void in its own, the other lines pale
        internal sealed class RolesPreview : System.Windows.Forms.Control
        {
            private ProfileLines _pl; private List<string> _s, _v;
            private static readonly Color[] VoidCol = { Color.FromArgb(0, 170, 190), Color.FromArgb(150, 100, 220), Color.FromArgb(60, 180, 90), Color.FromArgb(220, 120, 40), Color.FromArgb(210, 70, 140) };
            public RolesPreview() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); }
            public void Set(ProfileLines pl, List<string> solids, List<string> voids) { _pl = pl; _s = solids; _v = voids; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                bool dark = DarkMode.Dark;
                g.Clear(dark ? Color.FromArgb(22, 28, 36) : Color.FromArgb(250, 251, 253));
                Color ink = dark ? Color.Gainsboro : Color.FromArgb(60, 60, 60);
                if (_pl == null || _pl.Lines.Count == 0) { TextRenderer.DrawText(g, _pl == null ? "" : "No lines found in the profile family.", Font, new Point(8, 8), ink); return; }
                var pts = _pl.Lines.SelectMany(l => l.pts).ToList();
                float minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
                float w = Math.Max(1e-6f, maxX - minX), h = Math.Max(1e-6f, maxY - minY);
                float sc = Math.Min((Width - 30) / w, (Height - 50) / h);
                PointF M(PointF p) => new PointF(15 + (p.X - minX) * sc + ((Width - 30) - w * sc) / 2, Height - 35 - (p.Y - minY) * sc - ((Height - 50) - h * sc) / 2);
                foreach (var l in _pl.Lines)
                {
                    int vi = l.ctrl == null ? -1 : _v.FindIndex(n => string.Equals(n, l.ctrl, StringComparison.OrdinalIgnoreCase));
                    bool so = l.ctrl != null && _s.Any(n => string.Equals(n, l.ctrl, StringComparison.OrdinalIgnoreCase));
                    Color c = vi >= 0 ? VoidCol[vi % VoidCol.Length] : so ? Color.FromArgb(240, 140, 30) : (dark ? Color.FromArgb(80, 90, 100) : Color.FromArgb(200, 205, 212));
                    using (var pen = new Pen(c, vi >= 0 || so ? 2.4f : 1f))
                        if (l.pts.Count >= 2) g.DrawLines(pen, l.pts.Select(M).ToArray());
                }
                // legend
                int x = 10, y = Height - 22;
                void Key(Color c, string t) { using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y + 3, 12, 12); TextRenderer.DrawText(g, t, Font, new Point(x + 16, y), ink); x += TextRenderer.MeasureText(t, Font).Width + 30; }
                Key(Color.FromArgb(240, 140, 30), "Solid");
                for (int i = 0; i < _v.Count; i++) Key(VoidCol[i % VoidCol.Length], _v[i]);
            }
        }

        private void OnOk()
        {
            if (Excel == null) LoadExcel();
            if (Excel == null) { DeckProgress.Log("OnOk: no Excel"); MessageBox.Show((IWin32Window)TopLevelControl ?? this, "Choose the bridge Excel first.", "AB Bridges"); return; }
            Chosen = new List<FamilyGroup>();
            foreach (TreeNode node in _tree.Nodes)
            {
                var it = (Item)node.Tag;
                if (!it.Loaded || !node.Checked) continue;
                FamilyGroup g = it.G;
                if (g.PerInstance)
                {
                    // only the checked instances are built (and replaced if they were built before)
                    var on = new HashSet<string>(node.Nodes.Cast<TreeNode>().Where(c => c.Checked).Select(c => (string)c.Tag));
                    if (on.Count == 0) continue;
                    g.Instances = g.Instances.Select(i => (i.name, on.Contains(i.name), i.nos)).ToList();
                }
                Chosen.Add(g);
            }
            if (Chosen.Count == 0) { DeckProgress.Log("OnOk: nothing chosen"); MessageBox.Show((IWin32Window)TopLevelControl ?? this, "Tick at least one family (and instance) that is loaded here.", "AB Bridges"); return; }
            LastExcel = _tb.Text.Trim();
            LastSwap = Swap;
            if (!_inFamily) LastShared = Shared;
            if (_embedded) { NextPressed?.Invoke(); return; }
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    // "Already built": Update (the previous one replaced) or Add to the previous - one choice for all
    internal static class UpdateOrAdd
    {
        // 0 cancel, 1 update, 2 add
        public static int Ask(IWin32Window owner, List<string> fams, string excel)
        {
            using (var f = new Form
            {
                Text = "AB Bridges - Already built", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = owner != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen, ClientSize = new Size(520, 230),
                Font = LinkTheme.Body, BackColor = LinkTheme.Page, ShowInTaskbar = false, TopMost = true
            })
            {
                f.Controls.Add(new Label { Text = $"Built before from {excel}:", Font = LinkTheme.Bold, Location = new Point(18, 16), AutoSize = true });
                f.Controls.Add(new Label { Text = string.Join(", ", fams), Location = new Point(18, 42), Size = new Size(484, 40), AutoEllipsis = true });
                // two boxes with a tick (the round buttons could not be told apart in dark); one of them is always ticked
                var up = new CheckBox { Text = "Update  -  the previous one is deleted and built again", Location = new Point(18, 86), AutoSize = true, Checked = true, Font = LinkTheme.Bold };
                var add = new CheckBox { Text = "Add to the previous  -  the previous one stays, the new one is added", Location = new Point(18, 118), AutoSize = true, Font = LinkTheme.Bold };
                bool sync = false;
                up.CheckedChanged += (s, e) => { if (sync) return; sync = true; add.Checked = !up.Checked; sync = false; };
                add.CheckedChanged += (s, e) => { if (sync) return; sync = true; up.Checked = !add.Checked; sync = false; };
                f.Controls.Add(up); f.Controls.Add(add);
                var ok = new LinkButton("OK", 300, 180, 100, LinkLook.Primary) { DialogResult = DialogResult.OK };
                var cancel = new LinkButton("Cancel", 410, 180, 92) { DialogResult = DialogResult.Cancel };
                f.Controls.Add(ok); f.Controls.Add(cancel);
                f.AcceptButton = ok; f.CancelButton = cancel;
                try { DarkMode.Apply(f); } catch { }
                DialogResult r = owner != null ? f.ShowDialog(owner) : f.ShowDialog();
                if (r != DialogResult.OK) return 0;
                return add.Checked ? 2 : 1;
            }
        }
    }
}
