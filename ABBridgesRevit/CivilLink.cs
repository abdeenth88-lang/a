// AB Bridges for Revit - Civil Link: works with Civil 3D (same PC, kept minimized) from inside Revit.
//   Page 1 (Revit)  : bridge name (saved in this project), Civil DWG, Excel folder -> Next
//   Pages 2.. (Civil): the same AB Bridges dialog (Setup, Construction Joint, Internal Diaphragm, Roads Below, Sections)
//                     over Revit, last page Parameters (the families of this project). Generate Excel writes
//                     <folder>\<name>.xlsx; back in Revit the Parameters sheet is written into the same Excel.
//   Bridge chooser  : Create Deck, Substructure, Tendon Excel and Draw Tendon ask which saved bridge; its Excel is read
//                     again every time (edits made in the Excel are taken).
// Exchange: %TEMP%\ABBridges\link\<job>.req (Revit) / <job>.res (Civil) / <job>.fam (families), lines "key=value".

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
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
using Button = System.Windows.Forms.Button;
using ComboBox = System.Windows.Forms.ComboBox;
using Panel = System.Windows.Forms.Panel;
using Control = System.Windows.Forms.Control;
using ProgressBar = System.Windows.Forms.ProgressBar;
using Rectangle = System.Drawing.Rectangle;

namespace ABBridgesRevit
{
    // ================================================================ look of the Civil 3D dialog
    internal static class LinkTheme
    {
        public static readonly Color Navy = Brand.Navy;
        public static Color Accent => Brand.Accent;
        public static readonly Color Page = Color.FromArgb(247, 248, 250);
        public static readonly Font Body = ABBridgesRevit.Ui.F("Segoe UI", 9f);
        public static readonly Font Bold = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9.5f);

        public static Form NewForm(string title, string page, int w, int h)
        {
            var f = new Form
            {
                Text = "AB Bridges - " + title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(w, h), Font = Body, BackColor = Page
            };
            Brand.AddHeader(f, page);
            return f;
        }

        public static Label Lbl(string text, int x, int y, int w = 110) =>
            new Label { Text = text, Location = new Point(x, y + 4), Size = new Size(w, 20), Font = Bold, ForeColor = Navy };
    }

    internal enum LinkLook { Normal, Primary, Accent, Danger }

    // the rounded flat button of the Civil 3D dialog
    internal sealed class LinkButton : Button
    {
        private bool _hot, _down;
        public LinkLook Look;

        public LinkButton(string text, int x, int y, int w, LinkLook look = LinkLook.Normal)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9f); Cursor = Cursors.Hand;
            Text = text; Location = new Point(x, y); Size = new Size(w, 28); Look = look; BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Color.White);
            Color fill, line, text;
            switch (Look)
            {
                case LinkLook.Primary: fill = LinkTheme.Navy; line = LinkTheme.Navy; text = Color.White; break;
                case LinkLook.Accent: fill = LinkTheme.Accent; line = LinkTheme.Accent; text = Color.White; break;
                case LinkLook.Danger: fill = DarkMode.Dark ? DarkMode.DCard : Color.White; line = Color.FromArgb(200, 70, 60); text = DarkMode.Dark ? DarkMode.DBad : Color.FromArgb(190, 50, 40); break;
                default: fill = DarkMode.Dark ? DarkMode.DInput : Color.White; line = DarkMode.Dark ? Color.FromArgb(61, 77, 96) : Color.FromArgb(120, 142, 170); text = DarkMode.Dark ? DarkMode.DTitle : LinkTheme.Navy; break;
            }
            if (DarkMode.Dark && Look == LinkLook.Primary) { fill = LinkTheme.Accent; line = LinkTheme.Accent; }
            bool plain = Look == LinkLook.Normal || Look == LinkLook.Danger;
            if (!Enabled) { fill = DarkMode.Dark ? DarkMode.DCard : Color.FromArgb(238, 240, 243); line = DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(210, 214, 220); text = DarkMode.Dark ? Color.FromArgb(90, 100, 114) : Color.FromArgb(160, 166, 175); }
            else if (_down) fill = Mix(fill, LinkTheme.Navy, plain ? 0.18f : 0.25f);
            else if (_hot) fill = plain ? (DarkMode.Dark ? Color.FromArgb(44, 58, 74) : Color.FromArgb(234, 240, 248)) : Mix(fill, Color.White, 0.15f);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Round(r, 5))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(line)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, r, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private static Color Mix(Color a, Color b, float t) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        private static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath(); int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
    }

    // ================================================================ one saved bridge
    internal sealed class BridgeRec
    {
        public string Name = "", Dwg = "", Folder = "", Excel = "";
        public bool OpenExcel;
        public string BasePoint = "";      // "E|N|Z" of this bridge (empty = none)
        public Dictionary<string, string> Handles = new Dictionary<string, string>();   // what -> "h1|h2"
        public List<string> Families = new List<string>();

        private const char Sep = '\u001f';

        public string ExcelPath => Folder == "" ? Excel : Path.Combine(Folder, SafeName(Name) + ".xlsx");

        public static string SafeName(string n) => string.Concat((string.IsNullOrWhiteSpace(n) ? "Bridge" : n.Trim()).Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));

        public string Pack()
        {
            var parts = new List<string> { "name=" + Clean(Name), "dwg=" + Clean(Dwg), "folder=" + Clean(Folder), "excel=" + Clean(Excel), "openx=" + (OpenExcel ? "1" : "0"), "bp=" + Clean(BasePoint), "fams=" + string.Join("|", Families.Select(Clean)) };
            foreach (var kv in Handles) parts.Add("h." + kv.Key + "=" + Clean(kv.Value));
            return string.Join(Sep.ToString(), parts);
        }

        public static BridgeRec Unpack(string text)
        {
            var r = new BridgeRec();
            foreach (string p in (text ?? "").Split(Sep))
            {
                int i = p.IndexOf('=');
                if (i <= 0) continue;
                string k = p.Substring(0, i), v = p.Substring(i + 1);
                if (k == "name") r.Name = v;
                else if (k == "dwg") r.Dwg = v;
                else if (k == "folder") r.Folder = v;
                else if (k == "excel") r.Excel = v;
                else if (k == "openx") r.OpenExcel = v == "1";
                else if (k == "bp") r.BasePoint = v;
                else if (k == "fams") r.Families = v.Split(new[] { '|' }, StringSplitOptions.None).ToList();
                else if (k.StartsWith("h.")) r.Handles[k.Substring(2)] = v;
            }
            if (r.Families.Count == 1 && r.Families[0] == "") r.Families.Clear();
            return r;
        }

        public string PicksText()
        {
            int N(string k) => Handles.TryGetValue(k, out string h) ? h.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Length : 0;
            var parts = new List<string>();
            if (N("alignment") > 0) parts.Add("alignment");
            if (N("design") > 0) parts.Add("design " + N("design"));
            if (N("ngl") > 0) parts.Add("NGL " + N("ngl"));
            if (N("left") + N("right") > 0) parts.Add($"edges {N("left")}+{N("right")}");
            if (N("axes") > 0) parts.Add("axes " + N("axes"));
            if (N("centerline") > 0) parts.Add("centerline");
            if (N("roads") > 0) parts.Add("roads " + N("roads"));
            return parts.Count == 0 ? "nothing picked yet" : string.Join(" · ", parts);
        }

        private static string Clean(string s) => (s ?? "").Replace(Sep, ' ').Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
    }

    internal static class BridgeStore
    {
        private const string Prefix = "BRG|", CurrentKey = "BRGCUR";

        public static List<BridgeRec> All(Document doc) =>
            AbStore.Load(doc).Where(kv => kv.Key.StartsWith(Prefix)).Select(kv => BridgeRec.Unpack(kv.Value))
                .Where(r => r.Name != "").OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

        public static BridgeRec Get(Document doc, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            return AbStore.Load(doc).TryGetValue(Prefix + name.Trim(), out string v) ? BridgeRec.Unpack(v) : null;
        }

        public static string Current(Document doc) => AbStore.Load(doc).TryGetValue(CurrentKey, out string v) ? v : "";

        public static void Save(Document doc, BridgeRec r) => Edit(doc, "AB Bridges - save bridge", map =>
        {
            map[Prefix + r.Name.Trim()] = r.Pack();
            map[CurrentKey] = r.Name.Trim();
        });

        public static void Delete(Document doc, string name) => Edit(doc, "AB Bridges - delete bridge", map =>
        {
            map.Remove(Prefix + name.Trim());
            if (map.TryGetValue(CurrentKey, out string c) && c == name.Trim()) map.Remove(CurrentKey);
        });

        // the Excel of the bridge becomes the Excel of Create Deck, Substructure, Tendon and Read parameters
        public static void Use(Document doc, BridgeRec r)
        {
            if (r == null) return;
            string x = ExcelOf(r);
            Edit(doc, "AB Bridges - use bridge", map =>
            {
                map[CurrentKey] = r.Name.Trim();
                if (x != null) map["SUB|EXCEL"] = x;
            });
            if (x != null) { CreateForm.LastExcel = x; ParamsForm.LastExcel = x; }
            if (r.Families.Count > 0) ParamsForm.LastFamilies = new List<string>(r.Families);
        }

        public static string ExcelOf(BridgeRec r) => r == null ? null : File.Exists(r.ExcelPath) ? r.ExcelPath : File.Exists(r.Excel) ? r.Excel : null;

        private static void Edit(Document doc, string name, Action<Dictionary<string, string>> change)
        {
            Dictionary<string, string> map = AbStore.Load(doc);
            change(map);
            using (var t = new Transaction(doc, name))
            {
                t.Start();
                AbStore.Save(doc, map);
                t.Commit();
            }
        }
    }

    // ================================================================ Civil 3D (AutoCAD COM, running instance)
    internal static class Civil
    {
        public static string Dir
        {
            // %LOCALAPPDATA%\ABBridges\link: the same folder for Revit and Civil 3D (TEMP can differ between programs)
            get { string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABBridges", "link"); Directory.CreateDirectory(d); return d; }
        }

        [DllImport("ole32.dll")] private static extern int CLSIDFromProgID([MarshalAs(UnmanagedType.LPWStr)] string progId, out Guid clsid);
        [DllImport("oleaut32.dll", PreserveSig = false)] private static extern void GetActiveObject(ref Guid clsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object obj);

        private static object Running()
        {
            if (CLSIDFromProgID("AutoCAD.Application", out Guid id) != 0) return null;
            try { GetActiveObject(ref id, IntPtr.Zero, out object o); return o; } catch { return null; }
        }

        // Civil 3D is busy (a dialog, a drawing opening ...): COM answers "call rejected" -> try again
        private static T Retry<T>(Func<T> f)
        {
            for (int i = 0; ; i++)
            {
                try { return f(); }
                catch (COMException ex) when (i < 120 && ((uint)ex.ErrorCode == 0x80010001 || (uint)ex.ErrorCode == 0x8001010A)) { Thread.Sleep(500); }
            }
        }

        private static void Send(string dwg, string command, Action<string> fail)
        {
            try
            {
                dynamic acad = Running();
                if (acad == null) { fail("Civil 3D is not running. Start Civil 3D (with the AB Bridges add-in loaded), minimize it and try again."); return; }
                dynamic doc = null;
                if (!string.IsNullOrWhiteSpace(dwg))
                {
                    dynamic docs = Retry<object>(() => acad.Documents);
                    int n = Retry(() => (int)docs.Count);
                    for (int i = 0; i < n && doc == null; i++)
                    {
                        dynamic d = Retry<object>(() => docs.Item(i));
                        string full = Retry(() => (string)d.FullName) ?? "";
                        if (full != "" && string.Equals(Path.GetFullPath(full), Path.GetFullPath(dwg), StringComparison.OrdinalIgnoreCase)) doc = d;
                    }
                    if (doc == null)
                    {
                        if (!File.Exists(dwg)) { fail("The drawing was not found:\n" + dwg); return; }
                        doc = Retry<object>(() => docs.Open(dwg, false));
                    }
                    try { Retry<object>(() => { acad.ActiveDocument = doc; return null; }); } catch { }
                }
                else doc = Retry<object>(() => acad.ActiveDocument);
                Retry<object>(() => { doc.SendCommand(command); return null; });
            }
            catch (Exception ex) { fail("Could not reach Civil 3D: " + ex.Message); }
        }

        // the drawings open in Civil 3D now (for the list of page 1); empty when Civil 3D is not running
        public static List<string> OpenDrawings()
        {
            var res = new List<string>();
            var th = new Thread(() =>
            {
                try
                {
                    dynamic acad = Running();
                    if (acad == null) return;
                    dynamic docs = acad.Documents;
                    int n = (int)docs.Count;
                    for (int i = 0; i < n; i++)
                    {
                        try { string full = (string)docs.Item(i).FullName; if (!string.IsNullOrEmpty(full)) lock (res) res.Add(full); } catch { }
                    }
                }
                catch { }
            }) { IsBackground = true };
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
            th.Join(8000);
            lock (res) return new List<string>(res);
        }

        // writes the request, sends the command, waits (dialog with Cancel) for the answer. null = cancelled / failed.
        public static Dictionary<string, string> Ask(IWin32Window owner, string job, string dwg, string command, Dictionary<string, string> req, string waitText, Func<string, string> answerNeed = null)
        {
            string reqPath = Path.Combine(Dir, job + ".req"), resPath = Path.Combine(Dir, job + ".res");
            try { req["owner"] = Process.GetCurrentProcess().MainWindowHandle.ToInt64().ToString(); } catch { }
            File.WriteAllLines(reqPath, req.Select(kv => kv.Key + "=" + (kv.Value ?? "").Replace("\r", " ").Replace("\n", "  ")), Encoding.UTF8);

            string error = null;
            var th = new Thread(() => Send(dwg, command + " " + job + " ", e => error = e)) { IsBackground = true };
            th.SetApartmentState(ApartmentState.STA);
            th.Start();

            using (var w = new WaitForm(waitText, resPath, () => error, Path.Combine(Dir, job + ".need"), Path.Combine(Dir, job + ".pars"), answerNeed))
            {
                DialogResult dr = w.ShowDialog(owner);
                try { File.Delete(reqPath); } catch { }
                if (w.Error != null) { MessageBox.Show(owner, w.Error, "AB Bridges"); return null; }
                if (dr != DialogResult.OK) return null;
            }
            var res = Load(resPath);
            try { File.Delete(resPath); } catch { }
            return res;
        }

        public static Dictionary<string, string> Load(string path)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1);
            }
            return d;
        }

        public static string Get(Dictionary<string, string> d, string k) => d != null && d.TryGetValue(k, out string v) ? v : "";
    }

    internal sealed class WaitForm : Form
    {
        public string Error;
        private readonly System.Windows.Forms.Timer _timer;

        // needPath: Civil asks for the parameters of one family (Parameters page) -> answered into parsPath while waiting
        public WaitForm(string text, string resPath, Func<string> error, string needPath = null, string parsPath = null, Func<string, string> answerNeed = null)
        {
            Text = "AB Bridges - Civil 3D";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(460, 120);
            Font = LinkTheme.Body; BackColor = LinkTheme.Page;
            Controls.Add(new Label { Text = "Waiting for the AB Bridges dialog …", Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 11f), ForeColor = LinkTheme.Navy, Location = new Point(16, 12), AutoSize = true });
            Controls.Add(new Label { Text = text, Location = new Point(16, 42), Size = new Size(430, 36), ForeColor = Color.DimGray });
            var cancel = new LinkButton("Cancel", 354, 84, 92) { DialogResult = DialogResult.Cancel };
            Controls.Add(cancel); CancelButton = cancel;
            Brand.AddHeader(this, "Civil 3D");
            _timer = new System.Windows.Forms.Timer { Interval = 300 };
            _timer.Tick += (s, e) =>
            {
                string err = error();
                if (err != null) { _timer.Stop(); Error = err; DialogResult = DialogResult.Abort; Close(); return; }
                if (File.Exists(resPath)) { _timer.Stop(); DialogResult = DialogResult.OK; Close(); return; }
                if (answerNeed != null && needPath != null && File.Exists(needPath))
                {
                    _timer.Stop();
                    try
                    {
                        string fam = File.ReadAllText(needPath, Encoding.UTF8).Trim();
                        File.Delete(needPath);
                        string content = answerNeed(fam) ?? "";
                        string tmp = parsPath + ".tmp";
                        File.WriteAllText(tmp, content, Encoding.UTF8);
                        if (File.Exists(parsPath)) File.Delete(parsPath);
                        File.Move(tmp, parsPath);
                    }
                    catch { }
                    _timer.Start();
                }
            };
            Shown += (s, e) => _timer.Start();
            FormClosed += (s, e) => _timer.Stop();
        }
    }

    // ================================================================ families of the project: names at once, parameters only when asked
    internal static class LinkFamilies
    {
        private static readonly Dictionary<string, FamInfo> Cache = new Dictionary<string, FamInfo>();

        private static string Key(Document doc, string fam) => doc.PathName + "|" + doc.Title + "|" + fam;

        // the parameters of one family (opened once per session)
        public static FamInfo Read(Document doc, string name)
        {
            string k = Key(doc, name);
            if (Cache.TryGetValue(k, out FamInfo info)) return info;
            Family fam = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(f => f.Name == name);
            if (fam == null) return null;
            try { info = FamilyReader.Read(doc, fam); } catch { info = new FamInfo { Name = name }; }
            Cache[k] = info;
            return info;
        }

        // "P<tab>name<tab>header<tab>1|0" for the Parameters page of the Civil dialog
        public static string ParsText(Document doc, string name)
        {
            FamInfo f = Read(doc, name);
            if (f == null) return "";
            var sb = new StringBuilder();
            var on = new HashSet<string>(ParamSelection.Get(f));
            foreach (FamParam p in f.Choosable)
                sb.Append("P\t").Append(C(p.Name)).Append('\t').Append(C(p.Header)).Append('\t').Append(on.Contains(p.Name) ? "1" : "0").Append('\n');
            return sb.ToString();
        }

        // only the names (fast): "F<tab>name<tab>adaptive points"
        public static void WriteNames(string path, Document doc)
        {
            var sb = new StringBuilder();
            if (!doc.IsFamilyDocument)
                foreach (Family f in new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Where(f => f.IsEditable && !f.IsInPlace).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                {
                    int pts = -1;
                    try { pts = AdaptiveComponentFamilyUtils.IsAdaptiveComponentFamily(f) ? AdaptiveComponentFamilyUtils.GetNumberOfAdaptivePoints(f) : -1; } catch { }
                    sb.Append("F\t").Append(C(f.Name)).Append('\t').Append(pts).Append('\n');
                }
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        private static string C(string s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
    }

    // ================================================================ page 1: Bridge (Revit)
    internal sealed class BridgePageForm : Form
    {
        private readonly Document _doc;
        private readonly ComboBox _cbName;
        private readonly ComboBox _tbDwg;
        private string _dwgPath = "";                                  // the full path of the drawing (the list shows its name)
        private sealed class DwgItem { public string Path; public override string ToString() => System.IO.Path.GetFileName(Path); }
        private readonly TextBox _tbFolder;
        private readonly Label _lbExcel, _lbInfo;

        // where the page / the Civil 3D dialog was last (the next one opens there, the same size)
        internal static Rectangle LastBounds = Rectangle.Empty;
        internal static bool LastMax;

        public BridgePageForm(Document doc)
        {
            _doc = doc;
            // "Select": the first page of Civil 3D Setup - the same window as the Civil 3D dialog (size, place, header)
            Text = "AB Bridges - Civil 3D Setup";
            FormBorderStyle = FormBorderStyle.Sizable; MaximizeBox = true; MinimizeBox = true;
            ClientSize = new Size(1100, 820); MinimumSize = new Size(900, 680);
            if (LastBounds.Width > 200) { StartPosition = FormStartPosition.Manual; Bounds = LastBounds; if (LastMax) WindowState = FormWindowState.Maximized; }
            else StartPosition = FormStartPosition.CenterScreen;
            Font = LinkTheme.Body; BackColor = LinkTheme.Page;
            Brand.SetIcon(this);

            int y = 18;
            Controls.Add(LinkTheme.Lbl("Bridge", 16, y));
            _cbName = new ComboBox { Location = new Point(130, y), Size = new Size(420, 26), DropDownStyle = ComboBoxStyle.DropDown, Font = LinkTheme.Body };
            _cbName.SelectionChangeCommitted += (s, e) => BeginInvoke((Action)(() => LoadRec(_cbName.Text)));
            _cbName.TextChanged += (s, e) => UpdateExcel();
            Controls.Add(_cbName);
            var del = new LinkButton("Delete", 558, y - 1, 104, LinkLook.Danger);
            del.Click += (s, e) => DeleteRec();
            Controls.Add(del);
            y += 40;

            Controls.Add(LinkTheme.Lbl("Civil DWG", 16, y));
            _tbDwg = new ComboBox { Location = new Point(130, y), Size = new Size(420, 26), Font = LinkTheme.Body, DropDownStyle = ComboBoxStyle.DropDown };
            _tbDwg.DropDown += (s, e) =>
            {
                Cursor = Cursors.WaitCursor;
                string cur = _tbDwg.Text;
                _tbDwg.Items.Clear();
                foreach (string d in Civil.OpenDrawings()) _tbDwg.Items.Add(new DwgItem { Path = d });
                if (_tbDwg.Items.Count == 0) _tbDwg.Items.Add("(no drawing open in Civil 3D - start Civil 3D or Browse…)");
                _tbDwg.Text = cur;
                Cursor = Cursors.Default;
            };
            _tbDwg.SelectionChangeCommitted += (s, e) =>
            {
                if (_tbDwg.SelectedItem is DwgItem di) _dwgPath = di.Path;
                else BeginInvoke((Action)(() => { _tbDwg.Text = ""; _dwgPath = ""; }));
            };
            _tbDwg.TextChanged += (s, e) => { if (File.Exists(_tbDwg.Text)) { _dwgPath = _tbDwg.Text; } };
            Controls.Add(_tbDwg);
            var bd = new LinkButton("Browse…", 558, y - 1, 104);
            bd.Click += (s, e) => { using (var d = new OpenFileDialog { Filter = "Civil 3D drawing (*.dwg)|*.dwg" }) { try { if (File.Exists(_tbDwg.Text)) d.InitialDirectory = Path.GetDirectoryName(_tbDwg.Text); } catch { } if (d.ShowDialog(this) == DialogResult.OK) SetDwg(d.FileName); } };
            Controls.Add(bd);
            y += 40;

            Controls.Add(LinkTheme.Lbl("Excel folder", 16, y));
            _tbFolder = new TextBox { Location = new Point(130, y), Size = new Size(420, 26), Font = LinkTheme.Body };
            _tbFolder.TextChanged += (s, e) => UpdateExcel();
            Controls.Add(_tbFolder);
            var bf = new LinkButton("Browse…", 558, y - 1, 104);
            bf.Click += (s, e) => { using (var d = new FolderBrowserDialog { Description = "Folder of the bridge Excel", SelectedPath = Directory.Exists(_tbFolder.Text) ? _tbFolder.Text : "" }) if (d.ShowDialog(this) == DialogResult.OK) _tbFolder.Text = d.SelectedPath; };
            Controls.Add(bf);
            y += 36;

            _lbExcel = new Label { Location = new Point(130, y), Size = new Size(532, 20), ForeColor = Color.DimGray, AutoEllipsis = true };
            Controls.Add(_lbExcel);
            y += 22;
            _lbInfo = new Label { Location = new Point(130, y), Size = new Size(532, 20), ForeColor = Color.DimGray, AutoEllipsis = true };
            Controls.Add(_lbInfo);

            var foot = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Color.White };
            var next = new LinkButton("Next  ›", 0, 9, 120, LinkLook.Primary) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            next.Click += (s, e) => Next();
            var close = new LinkButton("Close", 0, 9, 90) { Anchor = AnchorStyles.Top | AnchorStyles.Right, DialogResult = DialogResult.Cancel };
            foot.Controls.AddRange(new Control[] { next, close });
            foot.Layout += (s, e) => { close.Left = foot.Width - 102; next.Left = close.Left - 128; };
            // the fields in a card in the middle of the page
            var card = new Panel { Size = new Size(690, 230), BackColor = Color.White };
            card.Paint += (s, e) => { using (var pn = new Pen(DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(217, 222, 229))) e.Graphics.DrawRectangle(pn, 0, 0, card.Width - 1, card.Height - 1); };
            foreach (Control c in Controls.Cast<Control>().ToList()) { Controls.Remove(c); c.Top += 8; card.Controls.Add(c); }
            var title = new Label { Text = "Bridge, Civil 3D drawing and Excel folder", Font = LinkTheme.Bold, ForeColor = Brand.Navy, AutoSize = true };
            var page = new Panel { Dock = DockStyle.Fill, BackColor = LinkTheme.Page };
            page.Controls.Add(card); page.Controls.Add(title);
            // the card across the page (like the Setup pages): the fields stretch, the buttons stay on the right
            foreach (Control c in card.Controls)
            {
                if (c is LinkButton) c.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                else if (c is ComboBox || c is TextBox || (c is Label && c.Left >= 120)) c.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            }
            int cardW0 = card.Width;
            page.Resize += (s, e) =>
            {
                title.Left = 18; title.Top = 16;
                card.Left = 16; card.Top = 44;
                card.Width = Math.Max(cardW0, page.Width - 32);
                card.Invalidate();
            };
            Controls.Add(page);
            Controls.Add(foot);
            CancelButton = close;
            var head = new PagesHeader("Civil 3D Setup", "Select", "Setup", "Construction Joint", "Internal Diaphragm", "Roads Below", "Sections", "Parameters") { Active = 0 };
            head.PageClicked += i => { if (i > 0) Next(); };
            Controls.Add(head);
            FormClosed += (s, e) => { LastMax = WindowState == FormWindowState.Maximized; LastBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds; };

            foreach (BridgeRec r in BridgeStore.All(doc)) _cbName.Items.Add(r.Name);
            // a new start every time (nothing of the last bridge); a saved bridge is loaded only when chosen in the list
            BridgeRec last = BridgeStore.Get(doc, BridgeStore.Current(doc));
            if (last != null && last.Folder != "") _tbFolder.Text = last.Folder;
            UpdateExcel();
            Load += (s, e) => { try { DarkMode.Apply(this); } catch { } };     // dark from the start (as the session is), not only after the switch
        }

        private void LoadRec(string name)
        {
            BridgeRec r = BridgeStore.Get(_doc, name);
            if (r == null) return;
            _cbName.Text = r.Name; SetDwg(r.Dwg); _tbFolder.Text = r.Folder != "" ? r.Folder : (File.Exists(r.Excel) ? Path.GetDirectoryName(r.Excel) : "");
            UpdateExcel();
        }

        private void SetDwg(string path)
        {
            _dwgPath = path ?? "";
            _tbDwg.Text = _dwgPath == "" ? "" : Path.GetFileName(_dwgPath);
        }

        private void UpdateExcel()
        {
            if (_lbExcel == null || _tbFolder == null || _lbInfo == null) return;
            string name = _cbName.Text.Trim();
            _lbExcel.Text = name == "" ? "Type a bridge name (it is also the name of the Excel)." : "Excel:  " + Path.Combine(_tbFolder.Text.Trim(), BridgeRec.SafeName(name) + ".xlsx");
            BridgeRec r = BridgeStore.Get(_doc, name);
            _lbInfo.Text = r == null ? (name == "" ? "" : "New bridge - it is saved in this Revit project when you press Next.")
                                     : "Saved:  " + r.PicksText() + (r.Families.Count(f => f != "") > 0 ? "   ·   families " + r.Families.Count(f => f != "") : "");
        }

        private void DeleteRec()
        {
            string name = _cbName.Text.Trim();
            if (BridgeStore.Get(_doc, name) == null) return;
            if (MessageBox.Show(this, $"Delete the saved bridge \"{name}\"?\n(The Excel file and the drawing are not touched.)", "AB Bridges", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            BridgeStore.Delete(_doc, name);
            _cbName.Items.Remove(name); _cbName.Text = ""; SetDwg(""); UpdateExcel();
        }

        internal static void OpenExcel(IWin32Window owner, string path)
        {
            if (!File.Exists(path)) { MessageBox.Show(owner, "No Excel yet: press Next and Generate Excel at the end.", "AB Bridges"); return; }
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(owner, ex.Message, "AB Bridges"); }
        }

        private void Next()
        {
            string name = _cbName.Text.Trim();
            if (name == "") { MessageBox.Show(this, "Type a name for the bridge.", "AB Bridges"); return; }
            if (!File.Exists(_dwgPath)) { MessageBox.Show(this, "Choose the Civil 3D drawing (DWG).", "AB Bridges"); return; }
            if (_tbFolder.Text.Trim() == "") { MessageBox.Show(this, "Choose the folder of the Excel.", "AB Bridges"); return; }
            BridgeRec r = BridgeStore.Get(_doc, name) ?? new BridgeRec { Name = name };
            r.Dwg = _dwgPath; r.Folder = _tbFolder.Text.Trim();
            BridgeStore.Save(_doc, r);
            if (!_cbName.Items.Contains(name)) _cbName.Items.Add(name);
            bool made = false;
            LastMax = WindowState == FormWindowState.Maximized;
            LastBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            Opacity = 0;
            try { made = LinkRun.Run(this, _doc, r); }
            finally
            {
                // back here (Back / closed): where the Civil 3D dialog was, the same size
                if (LastBounds.Width > 200)
                {
                    if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
                    Bounds = LastBounds;
                    if (LastMax) WindowState = FormWindowState.Maximized;
                }
                Opacity = 1;
            }
            if (made) { DialogResult = DialogResult.OK; Close(); return; }     // done: page 1 closes
            Activate(); LoadRec(name);
        }
    }

    internal static class LinkRun
    {
        // the Project Base Point of this Revit project (shared E|N|Z, m): the default base point of a bridge without one
        private static string ProjectBp(Document doc)
        {
            try
            {
                XYZ p = BasePoint.GetProjectBasePoint(doc).SharedPosition;
                string M(double ft) => UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Meters).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
                return M(p.X) + "|" + M(p.Y) + "|" + M(p.Z);
            }
            catch { return ""; }
        }

        public static bool Run(IWin32Window owner, Document doc, BridgeRec rec)
        {
            string job = "J" + DateTime.Now.ToString("yyyyMMddHHmmssfff");
            string famFile = Path.Combine(Civil.Dir, job + ".fam");
            AbDefaults.Load(doc);
            if (rec.Families.All(string.IsNullOrEmpty)) rec.Families = AbDefaults.Families(doc);     // a new bridge: the AB families are ready
            LinkFamilies.WriteNames(famFile, doc);

            var req = new Dictionary<string, string> { ["name"] = rec.Name, ["folder"] = rec.Folder, ["famfile"] = famFile, ["fams"] = string.Join("|", rec.Families), ["openx"] = rec.OpenExcel ? "1" : "0", ["bp"] = string.IsNullOrWhiteSpace(rec.BasePoint) ? ProjectBp(doc) : rec.BasePoint, ["dark"] = DarkMode.Dark ? "1" : "0",
                ["bounds"] = $"{BridgePageForm.LastBounds.X}|{BridgePageForm.LastBounds.Y}|{BridgePageForm.LastBounds.Width}|{BridgePageForm.LastBounds.Height}|{(BridgePageForm.LastMax ? 1 : 0)}" };
            foreach (string k in new[] { "alignment", "design", "ngl", "axes", "centerline", "roads", "left", "right" })
                if (rec.Handles.TryGetValue(k, out string h) && h != "") req[k] = h;
            Dictionary<string, string> res = Civil.Ask(owner, job, rec.Dwg, "ABLINK_RUN", req,
                "The AB Bridges dialog of \"" + rec.Name + "\" is open (Civil 3D stays minimized). Generate Excel on the last page, or close it, to come back.",
                fam => LinkFamilies.ParsText(doc, fam));
            try { File.Delete(famFile); } catch { }
            if (res == null) return false;
            if (Civil.Get(res, "ok") != "1") { MessageBox.Show(owner, "Civil 3D: " + Civil.Get(res, "message"), "AB Bridges"); return false; }

            foreach (string k in new[] { "alignment", "design", "ngl", "axes", "centerline", "roads", "left", "right" })
                rec.Handles[k] = Civil.Get(res, k);
            string excel = Civil.Get(res, "excel");
            string report = "";
            if (excel != "") rec.OpenExcel = Civil.Get(res, "open") == "1";
            if (res.ContainsKey("bp")) rec.BasePoint = Civil.Get(res, "bp");
            {
                string[] bf = Civil.Get(res, "bounds").Split('|');
                if (bf.Length >= 4 && int.TryParse(bf[0], out int bx) && int.TryParse(bf[1], out int by) && int.TryParse(bf[2], out int bw) && int.TryParse(bf[3], out int bh) && bw > 200)
                { BridgePageForm.LastBounds = new Rectangle(bx, by, bw, bh); BridgePageForm.LastMax = bf.Length > 4 && bf[4] == "1"; }
            }
            if (excel != "")
            {
                rec.Excel = excel;
                // last page Parameters -> sheet Parameters of the same Excel
                if (int.TryParse(Civil.Get(res, "famcount"), out int n) && n > 0)
                {
                    var fills = new List<GroupFill>();
                    var names = new List<string>();
                    for (int i = 1; i <= n; i++)
                    {
                        string fam = Civil.Get(res, "fam" + i);
                        names.Add(fam);
                        if (fam == "") continue;
                        string ptxt = Civil.Get(res, "par" + i);
                        FamInfo info = LinkFamilies.Read(doc, fam);
                        if (info == null) continue;
                        List<string> pars;
                        if (ptxt == "*") pars = ParamSelection.Get(info);          // parameters not opened: the saved / default choice
                        else { pars = ptxt.Split(new[] { '\u001e' }, StringSplitOptions.RemoveEmptyEntries).ToList(); ParamSelection.Set(fam, pars); }
                        fills.Add(new GroupFill { Number = i, Family = info.WithSelection(pars) });
                    }
                    rec.Families = names;
                    if (fills.Count > 0)
                    {
                        try { report = "\n\nParameters sheet: " + XlsxPatch.Write(excel, fills); }
                        catch (IOException) { report = "\n\nThe Parameters sheet was NOT written: the Excel is open. Close it and press Next again."; }
                        catch (Exception ex) { report = "\n\nThe Parameters sheet was NOT written: " + ex.Message; }
                    }
                }
            }
            BridgeStore.Save(doc, rec);
            BridgeStore.Use(doc, rec);
            if (excel != "")
            {
                if (rec.OpenExcel) try { Process.Start(new ProcessStartInfo(excel) { UseShellExecute = true }); } catch { }
                MessageBox.Show(owner, "The Excel of \"" + rec.Name + "\" is ready:\n" + excel + report +
                                       "\n\nCreate Deck, Substructure and Tendon read it when you choose \"" + rec.Name + "\".", "AB Bridges");
            }
            return excel != "";
        }
    }

    internal static class ReadParams
    {
        public static List<FamItem> Fams(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                .Where(f => f.IsEditable && !f.IsInPlace)
                .Select(f => new FamItem { Name = f.Name, Adaptive = IsAdaptive(f), Family = f })
                .OrderByDescending(f => f.Adaptive).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

        private static bool IsAdaptive(Family f)
        {
            try { return AdaptiveComponentFamilyUtils.IsAdaptiveComponentFamily(f); } catch { return false; }
        }
    }

    // ================================================================ bridge chooser (Create Deck, Substructure, Tendon)
    internal static class BridgeChooser
    {
        // false = cancelled. No saved bridge -> nothing asked (the Excel is chosen as before).
        public static bool Ask(Document doc)
        {
            List<BridgeRec> all;
            try { all = BridgeStore.All(doc); } catch { return true; }
            if (all.Count == 0) return true;
            string cur = BridgeStore.Current(doc);
            using (Form f = new Form
            {
                Text = "AB Bridges - Bridge", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(500, 150), Font = LinkTheme.Body, BackColor = LinkTheme.Page
            })
            {
                f.Controls.Add(LinkTheme.Lbl("Bridge", 16, 18, 70));
                var cb = new ComboBox { Location = new Point(90, 18), Size = new Size(392, 26), DropDownStyle = ComboBoxStyle.DropDownList, Font = LinkTheme.Body };
                foreach (BridgeRec r in all) cb.Items.Add(r.Name);
                cb.Items.Add("(none - choose the Excel myself)");
                int ci = all.FindIndex(r => r.Name == cur);
                cb.SelectedIndex = ci >= 0 ? ci : 0;
                var lb = new Label { Location = new Point(90, 52), Size = new Size(392, 36), ForeColor = Color.DimGray };
                void ShowExcel() { lb.Text = cb.SelectedIndex < all.Count ? (BridgeStore.ExcelOf(all[cb.SelectedIndex]) ?? "This bridge has no Excel yet (Civil 3D Setup > Next > Generate Excel).") : ""; }
                cb.SelectedIndexChanged += (s, e) => ShowExcel(); ShowExcel();
                var foot = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Color.White };
                var ok = new LinkButton("OK", 0, 9, 100, LinkLook.Primary) { DialogResult = DialogResult.OK };
                var cancel = new LinkButton("Cancel", 0, 9, 90) { DialogResult = DialogResult.Cancel };
                foot.Controls.AddRange(new Control[] { ok, cancel });
                foot.Layout += (s, e) => { cancel.Left = foot.Width - 102; ok.Left = cancel.Left - 108; };
                f.Controls.AddRange(new Control[] { cb, lb, foot });
                f.AcceptButton = ok; f.CancelButton = cancel;
                Brand.AddHeader(f, "Bridge");
                if (f.ShowDialog() != DialogResult.OK) return false;
                if (cb.SelectedIndex < all.Count) BridgeStore.Use(doc, all[cb.SelectedIndex]);
            }
            return true;
        }
    }

    // ================================================================ commands
    [Transaction(TransactionMode.Manual)]
    public class CivilSetupCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try { RevitInsight.Tool(data?.Application?.ActiveUIDocument?.Document, "Civil Setup"); } catch { }
            Document doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null) { message = "Open a project first."; return Result.Failed; }
            try { using (var f = new BridgePageForm(doc)) f.ShowDialog(); }
            catch (Exception ex) { new TaskDialog("AB Bridges - error") { MainInstruction = ex.GetType().Name + ": " + ex.Message, ExpandedContent = ex.ToString() }.Show(); }
            return Result.Succeeded;
        }
    }

    // ribbon "AB Bridges Dialog": the same as Civil 3D Setup
    [Transaction(TransactionMode.Manual)]
    public class RunInCivilCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements) => new CivilSetupCommand().Execute(data, ref message, elements);
    }

    [Transaction(TransactionMode.Manual)]
    public class OpenExcelCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try { RevitInsight.Tool(data?.Application?.ActiveUIDocument?.Document, "Open Excel"); } catch { }
            Document doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null) { message = "Open a project first."; return Result.Failed; }
            try
            {
                if (!BridgeChooser.Ask(doc)) return Result.Cancelled;
                string path = BridgeStore.ExcelOf(BridgeStore.Get(doc, BridgeStore.Current(doc)));
                if (path == null) AbStore.Load(doc).TryGetValue("SUB|EXCEL", out path);
                BridgePageForm.OpenExcel(null, path);
            }
            catch (Exception ex) { new TaskDialog("AB Bridges - error") { MainInstruction = ex.GetType().Name + ": " + ex.Message, ExpandedContent = ex.ToString() }.Show(); }
            return Result.Succeeded;
        }
    }
}
