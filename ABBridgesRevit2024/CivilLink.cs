// AB Bridges for Revit - Civil Link: works with Civil 3D (same PC) from inside Revit.
//   Civil 3D Setup : saved bridges (name -> DWG, every pick, Excel, families). "Pick in Civil 3D" sends ABLINK_PICK to the
//                    running Civil 3D, waits for the answer file and comes back. "Run in Civil 3D" sends ABLINK_RUN: the
//                    AB Bridges dialog opens in Civil with the picks of the bridge; after Generate Excel the path comes back.
//   Families       : per bridge, all families are chosen and written to the Parameters sheet in one go.
//   Bridge chooser : Create Deck, Substructure, Tendon Excel and Draw Tendon ask which saved bridge (its Excel is used).
// Exchange: %TEMP%\ABBridges\link\<job>.req (Revit) / <job>.res (Civil), lines "key=value", lists with "|".

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
using GroupBox = System.Windows.Forms.GroupBox;

namespace ABBridgesRevit
{
    // ================================================================ one saved bridge
    internal sealed class BridgeRec
    {
        public string Name = "", Dwg = "", Excel = "";
        public Dictionary<string, string> Handles = new Dictionary<string, string>();   // what -> "h1|h2"
        public Dictionary<string, string> Labels = new Dictionary<string, string>();    // what -> text shown
        public List<string> Families = new List<string>();

        private const char Sep = '\u001f';

        public string Pack()
        {
            var parts = new List<string> { "name=" + Clean(Name), "dwg=" + Clean(Dwg), "excel=" + Clean(Excel), "fams=" + string.Join("|", Families.Select(Clean)) };
            foreach (var kv in Handles) parts.Add("h." + kv.Key + "=" + Clean(kv.Value));
            foreach (var kv in Labels) parts.Add("l." + kv.Key + "=" + Clean(kv.Value));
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
                else if (k == "excel") r.Excel = v;
                else if (k == "fams") r.Families = v.Split(new[] { '|' }, StringSplitOptions.None).ToList();
                else if (k.StartsWith("h.")) r.Handles[k.Substring(2)] = v;
                else if (k.StartsWith("l.")) r.Labels[k.Substring(2)] = v;
            }
            if (r.Families.Count == 1 && r.Families[0] == "") r.Families.Clear();
            return r;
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

        public static void Save(Document doc, BridgeRec r, bool makeCurrent = true) => Edit(doc, "AB Bridges - save bridge", map =>
        {
            map[Prefix + r.Name.Trim()] = r.Pack();
            if (makeCurrent) map[CurrentKey] = r.Name.Trim();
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
            Edit(doc, "AB Bridges - use bridge", map =>
            {
                map[CurrentKey] = r.Name.Trim();
                if (File.Exists(r.Excel)) map["SUB|EXCEL"] = r.Excel;
            });
            if (File.Exists(r.Excel)) { CreateForm.LastExcel = r.Excel; ParamsForm.LastExcel = r.Excel; }
            if (r.Families.Count > 0) ParamsForm.LastFamilies = new List<string>(r.Families);
        }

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
            get { string d = Path.Combine(Path.GetTempPath(), "ABBridges", "link"); Directory.CreateDirectory(d); return d; }
        }

        [DllImport("ole32.dll")] private static extern int CLSIDFromProgID([MarshalAs(UnmanagedType.LPWStr)] string progId, out Guid clsid);
        [DllImport("oleaut32.dll", PreserveSig = false)] private static extern void GetActiveObject(ref Guid clsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);

        private static object Running()
        {
            if (CLSIDFromProgID("AutoCAD.Application", out Guid id) != 0) return null;
            try { GetActiveObject(ref id, IntPtr.Zero, out object o); return o; } catch { return null; }
        }

        public static bool IsRunning() => Process.GetProcessesByName("acad").Any();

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
                if (acad == null) { fail("Civil 3D is not running. Start Civil 3D (with the AB Bridges add-in loaded) and try again."); return; }
                dynamic doc = null;
                if (!string.IsNullOrWhiteSpace(dwg))
                {
                    dynamic docs = Retry<object>(() => acad.Documents);
                    int n = Retry(() => (int)docs.Count);
                    for (int i = 0; i < n && doc == null; i++)
                    {
                        dynamic d = Retry<object>(() => docs.Item(i));
                        string full = Retry(() => (string)d.FullName) ?? "";
                        if (string.Equals(Path.GetFullPath(full == "" ? "x" : full), Path.GetFullPath(dwg), StringComparison.OrdinalIgnoreCase)) doc = d;
                    }
                    if (doc == null)
                    {
                        if (!File.Exists(dwg)) { fail("The drawing was not found:\n" + dwg); return; }
                        doc = Retry<object>(() => docs.Open(dwg, false));
                    }
                    try { Retry<object>(() => { acad.ActiveDocument = doc; return null; }); } catch { }
                }
                else doc = Retry<object>(() => acad.ActiveDocument);
                try
                {
                    IntPtr h = new IntPtr(Convert.ToInt64(Retry<object>(() => acad.HWND)));
                    ShowWindow(h, 9); SetForegroundWindow(h);
                }
                catch { }
                Retry<object>(() => { doc.SendCommand(command); return null; });
            }
            catch (Exception ex) { fail("Could not reach Civil 3D: " + ex.Message); }
        }

        // writes the request, sends the command, waits (dialog with Cancel) for the answer. null = cancelled / failed.
        public static Dictionary<string, string> Ask(IWin32Window owner, string dwg, string command, Dictionary<string, string> req, string waitText)
        {
            string job = "J" + DateTime.Now.ToString("yyyyMMddHHmmssfff");
            string reqPath = Path.Combine(Dir, job + ".req"), resPath = Path.Combine(Dir, job + ".res");
            File.WriteAllLines(reqPath, req.Select(kv => kv.Key + "=" + (kv.Value ?? "").Replace("\r", " ").Replace("\n", "\\n")), Encoding.UTF8);

            string error = null;
            var th = new Thread(() => Send(dwg, command + " " + job + " ", e => error = e)) { IsBackground = true };
            th.SetApartmentState(ApartmentState.STA);
            th.Start();

            using (var w = new WaitForm(waitText, resPath, () => error))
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
                if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Replace("\\n", "\n");
            }
            return d;
        }

        public static string Get(Dictionary<string, string> d, string k) => d != null && d.TryGetValue(k, out string v) ? v : "";
    }

    internal sealed class WaitForm : Form
    {
        public string Error;
        private readonly System.Windows.Forms.Timer _timer;

        public WaitForm(string text, string resPath, Func<string> error)
        {
            Text = "AB Bridges - Civil 3D";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(420, 130); TopMost = true;
            Font = new Font("Segoe UI", 9.5f);
            Controls.Add(new Label { Text = "Waiting for Civil 3D …", Font = new Font("Segoe UI", 11f, FontStyle.Bold), Location = new Point(16, 14), AutoSize = true });
            Controls.Add(new Label { Text = text + "\nPress Esc in Civil 3D or Cancel here to stop.", Location = new Point(16, 44), Size = new Size(390, 44) });
            var cancel = new Button { Text = "Cancel", Location = new Point(316, 92), Size = new Size(90, 28), DialogResult = DialogResult.Cancel };
            Controls.Add(cancel); CancelButton = cancel;
            _timer = new System.Windows.Forms.Timer { Interval = 300 };
            _timer.Tick += (s, e) =>
            {
                string err = error();
                if (err != null) { _timer.Stop(); Error = err; DialogResult = DialogResult.Abort; Close(); return; }
                if (File.Exists(resPath)) { _timer.Stop(); DialogResult = DialogResult.OK; Close(); }
            };
            Shown += (s, e) => { TopMost = false; _timer.Start(); };
            FormClosed += (s, e) => _timer.Stop();
        }
    }

    // ================================================================ Civil 3D Setup dialog
    internal sealed class CivilSetupForm : Form
    {
        private static readonly Color Navy = Color.FromArgb(31, 58, 95);
        private static readonly string[] Picks = { "alignment", "design", "ngl", "edges", "axes", "centerline", "roads" };
        private static readonly string[] Titles = { "Alignment", "Design surface(s)", "NGL surface(s)", "Edges", "Axes", "Centerline", "Roads below" };

        private readonly Document _doc;
        private BridgeRec _rec = new BridgeRec();
        private readonly ComboBox _cbName;
        private readonly TextBox _tbDwg, _tbExcel;
        private readonly Label _lbState, _lbFams;
        private readonly Dictionary<string, TextBox> _rows = new Dictionary<string, TextBox>();

        public CivilSetupForm(Document doc)
        {
            _doc = doc;
            Text = "AB Bridges - Civil 3D Setup";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(640, 560);
            Font = new Font("Segoe UI", 9.5f);

            int y = 14;
            Controls.Add(new Label { Text = "Bridge", Location = new Point(14, y + 4), AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
            _cbName = new ComboBox { Location = new Point(110, y), Size = new Size(260, 26), DropDownStyle = ComboBoxStyle.DropDown };
            _cbName.SelectionChangeCommitted += (s, e) => LoadRec(_cbName.SelectedItem as string);
            Controls.Add(_cbName);
            Controls.Add(Btn("Save", 380, y, 70, (s, e) => SaveRec(true)));
            Controls.Add(Btn("New", 456, y, 70, (s, e) => { _rec = new BridgeRec(); _cbName.Text = ""; Fill(); }));
            Controls.Add(Btn("Delete", 532, y, 90, (s, e) => DeleteRec()));
            y += 32;
            _lbState = new Label { Location = new Point(110, y), Size = new Size(510, 20), ForeColor = Color.DimGray };
            Controls.Add(_lbState);
            y += 26;

            Controls.Add(new Label { Text = "Civil DWG", Location = new Point(14, y + 4), AutoSize = true });
            _tbDwg = new TextBox { Location = new Point(110, y), Size = new Size(416, 26) };
            _tbDwg.Leave += (s, e) => { _rec.Dwg = _tbDwg.Text.Trim(); AutoSave(); };
            Controls.Add(_tbDwg);
            Controls.Add(Btn("Browse…", 532, y, 90, (s, e) => Browse(_tbDwg, "Civil 3D drawing|*.dwg", v => _rec.Dwg = v)));
            y += 36;

            var g = new GroupBox { Text = "Picks in Civil 3D", Location = new Point(10, y), Size = new Size(616, 40 + Picks.Length * 34) };
            Controls.Add(g);
            for (int i = 0; i < Picks.Length; i++)
            {
                string what = Picks[i];
                int gy = 24 + i * 34;
                g.Controls.Add(new Label { Text = Titles[i], Location = new Point(10, gy + 4), Size = new Size(120, 20) });
                var tb = new TextBox { Location = new Point(132, gy), Size = new Size(280, 26), ReadOnly = true, BackColor = Color.White };
                g.Controls.Add(tb); _rows[what] = tb;
                g.Controls.Add(Btn("Pick in Civil 3D", 418, gy - 1, 130, (s, e) => Pick(what)));
                g.Controls.Add(Btn("Clear", 552, gy - 1, 56, (s, e) => { _rec.Handles.Remove(what); _rec.Labels.Remove(what); if (what == "edges") { _rec.Handles.Remove("left"); _rec.Handles.Remove("right"); } Fill(); AutoSave(); }));
            }
            y += g.Height + 12;

            Controls.Add(new Label { Text = "Excel", Location = new Point(14, y + 4), AutoSize = true });
            _tbExcel = new TextBox { Location = new Point(110, y), Size = new Size(320, 26) };
            _tbExcel.Leave += (s, e) => { _rec.Excel = _tbExcel.Text.Trim(); AutoSave(); };
            Controls.Add(_tbExcel);
            Controls.Add(Btn("Browse…", 436, y, 90, (s, e) => Browse(_tbExcel, "Excel|*.xlsx", v => _rec.Excel = v)));
            Controls.Add(Btn("Open", 532, y, 90, (s, e) => OpenExcel(this, _rec.Excel)));
            y += 36;

            Controls.Add(new Label { Text = "Families", Location = new Point(14, y + 4), AutoSize = true });
            _lbFams = new Label { Location = new Point(110, y + 4), Size = new Size(320, 20), ForeColor = Color.DimGray };
            Controls.Add(_lbFams);
            Controls.Add(Btn("Read parameters…", 436, y, 186, (s, e) => Families()));
            y += 44;

            var run = new Button { Text = "Run in Civil 3D", Location = new Point(14, y), Size = new Size(200, 36), BackColor = Navy, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font(Font, FontStyle.Bold) };
            run.Click += (s, e) => { if (RunInCivil.Run(this, _doc, _rec, SaveRec)) Fill(); };
            Controls.Add(run);
            var close = new Button { Text = "Close", Location = new Point(532, y + 4), Size = new Size(90, 30), DialogResult = DialogResult.Cancel };
            Controls.Add(close); CancelButton = close;
            ClientSize = new Size(640, y + 52);

            ReloadNames();
            string cur = BridgeStore.Current(doc);
            if (cur != "" && BridgeStore.Get(doc, cur) != null) LoadRec(cur); else Fill();
        }

        private static Button Btn(string text, int x, int y, int w, EventHandler click)
        {
            var b = new Button { Text = text, Location = new Point(x, y), Size = new Size(w, 28) };
            b.Click += click;
            return b;
        }

        private void ReloadNames()
        {
            string t = _cbName.Text;
            _cbName.Items.Clear();
            foreach (BridgeRec r in BridgeStore.All(_doc)) _cbName.Items.Add(r.Name);
            _cbName.Text = t;
        }

        private bool Saved => _rec.Name != "" && BridgeStore.Get(_doc, _rec.Name) != null;

        private void LoadRec(string name)
        {
            BridgeRec r = BridgeStore.Get(_doc, name);
            if (r == null) return;
            _rec = r; _cbName.Text = r.Name;
            BridgeStore.Use(_doc, r);
            Fill();
        }

        private void Fill()
        {
            _tbDwg.Text = _rec.Dwg; _tbExcel.Text = _rec.Excel;
            foreach (string w in Picks) _rows[w].Text = _rec.Labels.TryGetValue(w, out string l) ? l : "";
            _lbFams.Text = _rec.Families.Count(f => f != "") == 0 ? "none chosen" : string.Join(", ", _rec.Families.Where(f => f != ""));
            _lbState.Text = Saved ? "Saved in this Revit project - changes are saved at once." : "Not saved yet: type a name and press Save.";
        }

        private bool SaveRec(bool ask)
        {
            string name = _cbName.Text.Trim();
            if (name == "") { MessageBox.Show(this, "Type a name for the bridge first.", "AB Bridges"); return false; }
            if (ask && name != _rec.Name && BridgeStore.Get(_doc, name) != null &&
                MessageBox.Show(this, $"\"{name}\" is already saved. Replace it?", "AB Bridges", MessageBoxButtons.YesNo) != DialogResult.Yes) return false;
            _rec.Name = name; _rec.Dwg = _tbDwg.Text.Trim(); _rec.Excel = _tbExcel.Text.Trim();
            BridgeStore.Save(_doc, _rec);
            BridgeStore.Use(_doc, _rec);
            ReloadNames(); Fill();
            return true;
        }

        private void AutoSave() { if (Saved) { BridgeStore.Save(_doc, _rec); Fill(); } }

        private void DeleteRec()
        {
            string name = _cbName.Text.Trim();
            if (BridgeStore.Get(_doc, name) == null) return;
            if (MessageBox.Show(this, $"Delete the saved bridge \"{name}\"?\n(The Excel file and the drawing are not touched.)", "AB Bridges", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            BridgeStore.Delete(_doc, name);
            _rec = new BridgeRec(); _cbName.Text = "";
            ReloadNames(); Fill();
        }

        private void Browse(TextBox tb, string filter, Action<string> set)
        {
            using (var d = new OpenFileDialog { Filter = filter })
            {
                try { if (File.Exists(tb.Text)) d.InitialDirectory = Path.GetDirectoryName(tb.Text); } catch { }
                if (d.ShowDialog(this) != DialogResult.OK) return;
                tb.Text = d.FileName; set(d.FileName); AutoSave();
            }
        }

        internal static void OpenExcel(IWin32Window owner, string path)
        {
            if (!File.Exists(path)) { MessageBox.Show(owner, "No Excel yet: use Run in Civil 3D (Generate Excel), or Browse.", "AB Bridges"); return; }
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(owner, ex.Message, "AB Bridges"); }
        }

        private void Pick(string what)
        {
            _rec.Dwg = _tbDwg.Text.Trim();
            var req = new Dictionary<string, string> { ["what"] = what };
            Dictionary<string, string> res = Civil.Ask(this, _rec.Dwg, "ABLINK_PICK", req, "Select the " + Titles[Array.IndexOf(Picks, what)].ToLower() + " in Civil 3D.");
            Activate();
            if (res == null) return;
            if (Civil.Get(res, "ok") != "1") { MessageBox.Show(this, "Civil 3D: " + Civil.Get(res, "message"), "AB Bridges"); return; }
            if (what == "edges") { _rec.Handles["left"] = Civil.Get(res, "left"); _rec.Handles["right"] = Civil.Get(res, "right"); _rec.Handles["edges"] = "1"; }
            else _rec.Handles[what] = Civil.Get(res, "handles");
            _rec.Labels[what] = Civil.Get(res, "names");
            string dwg = Civil.Get(res, "dwg");
            if (_rec.Dwg == "" && dwg != "") _rec.Dwg = dwg;
            Fill(); AutoSave();
        }

        private void Families()
        {
            if (_doc.IsFamilyDocument) { MessageBox.Show(this, "Open the project that has the families loaded.", "AB Bridges"); return; }
            List<FamItem> fams = ReadParams.Fams(_doc);
            if (fams.Count == 0) { MessageBox.Show(this, "No editable families are loaded in this project.", "AB Bridges"); return; }
            _rec.Excel = _tbExcel.Text.Trim();
            if (File.Exists(_rec.Excel)) ParamsForm.LastExcel = _rec.Excel;
            if (_rec.Families.Count > 0) ParamsForm.LastFamilies = new List<string>(_rec.Families);
            using (var form = new ParamsForm(fams, item => item?.Family is Family f ? FamilyReader.Read(_doc, f) : null))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                if (!ReadParams.Write(this, form)) return;
                _rec.Excel = form.ExcelPath;
                _rec.Families = new List<string>(ParamsForm.LastFamilies);
            }
            Fill(); AutoSave();
        }
    }

    // the Parameters sheet (shared by Civil 3D Setup > Read parameters)
    internal static class ReadParams
    {
        public static List<FamItem> Fams(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                .Where(f => f.IsEditable && !f.IsInPlace)
                .Select(f => new FamItem { Name = f.Name, Adaptive = IsAdaptive(f), Family = f })
                .OrderByDescending(f => f.Adaptive).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

        public static bool Write(IWin32Window owner, ParamsForm form)
        {
            var fills = new List<GroupFill>();
            for (int i = 0; i < form.Result.Count; i++) fills.Add(new GroupFill { Number = i + 1, Family = form.Result[i] });
            string report;
            try { report = XlsxPatch.Write(form.ExcelPath, fills); }
            catch (IOException) { MessageBox.Show(owner, "The Excel file is open. Close it in Excel and try again.", "AB Bridges"); return false; }
            catch (Exception ex) { MessageBox.Show(owner, "Could not write the Excel: " + ex.Message, "AB Bridges"); return false; }
            MessageBox.Show(owner, "Parameters sheet updated\n" + report + "\n" + form.ExcelPath, "AB Bridges");
            return true;
        }

        private static bool IsAdaptive(Family f)
        {
            try { return AdaptiveComponentFamilyUtils.IsAdaptiveComponentFamily(f); } catch { return false; }
        }
    }

    internal static class RunInCivil
    {
        // the picks of the bridge go to Civil, the AB Bridges dialog opens there; after Generate Excel the path comes back
        public static bool Run(IWin32Window owner, Document doc, BridgeRec rec, Func<bool, bool> save)
        {
            if (rec.Name == "" || BridgeStore.Get(doc, rec.Name) == null)
            {
                if (save == null || !save(false)) return false;
            }
            var req = new Dictionary<string, string> { ["name"] = rec.Name };
            foreach (string k in new[] { "alignment", "design", "ngl", "axes", "centerline", "roads", "left", "right" })
                if (rec.Handles.TryGetValue(k, out string h) && h != "") req[k] = h;
            Dictionary<string, string> res = Civil.Ask(owner, rec.Dwg, "ABLINK_RUN", req,
                "The AB Bridges dialog is open in Civil 3D with the picks of \"" + rec.Name + "\". Press Generate Excel there.");
            if (res == null) return false;
            if (Civil.Get(res, "ok") != "1") { MessageBox.Show(owner, "Civil 3D: " + Civil.Get(res, "message"), "AB Bridges"); return false; }
            rec.Excel = Civil.Get(res, "excel");
            if (rec.Dwg == "") rec.Dwg = Civil.Get(res, "dwg");
            BridgeStore.Save(doc, rec);
            BridgeStore.Use(doc, rec);
            MessageBox.Show(owner, "The Excel of \"" + rec.Name + "\" is ready:\n" + rec.Excel + "\n\nCreate Deck, Substructure and Tendon use it when you choose this bridge.", "AB Bridges");
            return true;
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
            using (var f = new Form
            {
                Text = "AB Bridges - Bridge", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(440, 150), Font = new Font("Segoe UI", 9.5f)
            })
            {
                f.Controls.Add(new Label { Text = "Bridge", Location = new Point(14, 18), AutoSize = true });
                var cb = new ComboBox { Location = new Point(80, 14), Size = new Size(346, 26), DropDownStyle = ComboBoxStyle.DropDownList };
                foreach (BridgeRec r in all) cb.Items.Add(r.Name);
                cb.Items.Add("(none - choose the Excel myself)");
                int ci = all.FindIndex(r => r.Name == cur);
                cb.SelectedIndex = ci >= 0 ? ci : 0;
                var lb = new Label { Location = new Point(80, 46), Size = new Size(346, 40), ForeColor = Color.DimGray };
                void Show() { lb.Text = cb.SelectedIndex < all.Count ? (File.Exists(all[cb.SelectedIndex].Excel) ? all[cb.SelectedIndex].Excel : "This bridge has no Excel yet (Civil 3D Setup > Run in Civil 3D).") : ""; }
                cb.SelectedIndexChanged += (s, e) => Show(); Show();
                var ok = new Button { Text = "OK", Location = new Point(240, 108), Size = new Size(90, 30), DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Cancel", Location = new Point(336, 108), Size = new Size(90, 30), DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new System.Windows.Forms.Control[] { cb, lb, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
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
            Document doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null) { message = "Open a project first."; return Result.Failed; }
            try { using (var f = new CivilSetupForm(doc)) f.ShowDialog(); }
            catch (Exception ex) { new TaskDialog("AB Bridges - error") { MainInstruction = ex.GetType().Name + ": " + ex.Message, ExpandedContent = ex.ToString() }.Show(); }
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class RunInCivilCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            Document doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null) { message = "Open a project first."; return Result.Failed; }
            try
            {
                if (BridgeStore.All(doc).Count == 0) { TaskDialog.Show("AB Bridges", "No saved bridge yet: open Civil 3D Setup, make the picks, type a name and Save."); return Result.Cancelled; }
                if (!BridgeChooser.Ask(doc)) return Result.Cancelled;
                BridgeRec rec = BridgeStore.Get(doc, BridgeStore.Current(doc));
                if (rec == null) return Result.Cancelled;
                RunInCivil.Run(null, doc, rec, null);
            }
            catch (Exception ex) { new TaskDialog("AB Bridges - error") { MainInstruction = ex.GetType().Name + ": " + ex.Message, ExpandedContent = ex.ToString() }.Show(); }
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class OpenExcelCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            Document doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null) { message = "Open a project first."; return Result.Failed; }
            try
            {
                if (!BridgeChooser.Ask(doc)) return Result.Cancelled;
                BridgeRec rec = BridgeStore.Get(doc, BridgeStore.Current(doc));
                string path = rec?.Excel;
                if (!File.Exists(path)) AbStore.Load(doc).TryGetValue("SUB|EXCEL", out path);
                CivilSetupForm.OpenExcel(null, path);
            }
            catch (Exception ex) { new TaskDialog("AB Bridges - error") { MainInstruction = ex.GetType().Name + ": " + ex.Message, ExpandedContent = ex.ToString() }.Show(); }
            return Result.Succeeded;
        }
    }
}
