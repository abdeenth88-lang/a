// AB Bridges - Civil 3D side of the Revit link (Revit: tab AB Bridges > Civil Link).
// Revit writes a request file and sends one of these commands to Civil 3D; Civil answers with a result file and
// brings Revit back to the front.
//   ABLINK_PICK <job> : the pick asked in the request (alignment, design, ngl, edges, axes, centerline, roads)
//   ABLINK_RUN  <job> : the picks of a saved bridge are put back, the AB Bridges dialog opens; after Generate Excel
//                       the Excel path goes back to Revit
// Files: %TEMP%\ABBridges\link\<job>.req (from Revit) and <job>.res (to Revit), lines "key=value", lists with "|".

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;
using AcCoreApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using AcDocument = Autodesk.AutoCAD.ApplicationServices.Document;
using CivSurface = Autodesk.Civil.DatabaseServices.Surface;

[assembly: CommandClass(typeof(ABBridges.LinkCommands))]

namespace ABBridges
{
    // link mode: the Civil 3D window comes up while picking in the drawing, and goes back down (minimized) after
    internal sealed class CivilFront : IDisposable
    {
        private readonly IntPtr _h, _form, _oldOwner;
        private System.Windows.Forms.Form _f;
        private System.Windows.Forms.FormWindowState _state;
        // when the last pick ended: the dialog does not close just after it (the Enter that ends a pick must not reach it)
        public static DateTime LastPickEnd = DateTime.MinValue;
        private CivilFront(IntPtr h, IntPtr form, IntPtr oldOwner) { _h = h; _form = form; _oldOwner = oldOwner; }

        // form: the AB Bridges dialog (owned by Revit). While picking it is owned by Civil 3D, so when it hides
        // Windows gives the focus to Civil 3D and not to Revit.
        public static IDisposable Show(bool link, System.Windows.Forms.Form form = null)
        {
            if (!link) return new CivilFront(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            IntPtr h = IntPtr.Zero, f = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                h = AcApp.MainWindow.Handle;
                Front(h);
                if (form != null && form.IsHandleCreated)
                {
                    f = form.Handle;
                    old = GetWindowLongPtr(f, -8);
                    SetWindowLongPtr(f, -8, h);
                    form.Activate();                  // the editor needs the dialog active when the pick starts
                    SetForegroundWindow(f);
                }
            }
            catch { }
            return new CivilFront(h, f, old) { _f = form, _state = form?.WindowState ?? System.Windows.Forms.FormWindowState.Normal };
        }

        // again after the dialog is hidden
        public static void Refront(bool link)
        {
            if (!link) return;
            try { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(120); Front(AcApp.MainWindow.Handle); } catch { }
        }

        private static void Front(IntPtr h)
        {
            IntPtr fg = GetForegroundWindow();
            uint fgThread = GetWindowThreadProcessId(fg, out _), me = GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
            ShowWindow(h, IsIconic(h) ? 9 : 5);
            BringWindowToTop(h);
            SetForegroundWindow(h);
            if (attached) AttachThreadInput(me, fgThread, false);
        }

        public void Dispose()
        {
            LastPickEnd = DateTime.Now;
            try { if (_form != IntPtr.Zero) SetWindowLongPtr(_form, -8, _oldOwner); } catch { }
            try { if (_h != IntPtr.Zero) ShowWindow(_h, 6); } catch { }
            try
            {
                // the dialog as it was (maximized stays maximized), in front
                if (_f != null && !_f.IsDisposed)
                {
                    if (!_f.Visible) _f.Visible = true;
                    if (_f.WindowState != _state) _f.WindowState = _state;
                    _f.Activate();
                }
            }
            catch { }
            try { if (_form != IntPtr.Zero) SetForegroundWindow(_form); } catch { }
        }

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
    }

    public class LinkCommands
    {
        internal static string LastExcel;          // set by Generate Excel (BridgeForm)
        private static string _lastLinkBridge;     // another bridge from Revit -> nothing of the last one is kept

        // %LOCALAPPDATA%\ABBridges\link (the same for Revit and Civil 3D; TEMP can differ between programs)
        private static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABBridges", "link");

        [CommandMethod("ABLINK_PICK", CommandFlags.Modal)]
        public void Pick()
        {
            AcDocument doc = AcCoreApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            string job = AskJob(ed);
            if (job == null) return;
            Dictionary<string, string> req = Load(Path.Combine(Dir, job + ".req"));
            string what = Get(req, "what");
            var res = new Dictionary<string, string> { ["what"] = what, ["ok"] = "0" };
            try
            {
                BridgeSettings.ResetIfOtherDrawing(doc.Database);
                Database db = doc.Database;
                switch (what)
                {
                    case "alignment":
                    {
                        ObjectId id = PickCurve(ed, "\nAB Bridges (Revit): select the alignment (polyline): ");
                        if (id.IsNull) { res["message"] = "Nothing picked."; break; }
                        if (id != BridgeSettings.AlignmentId) BridgeSettings.ReverseAlignment = false;
                        BridgeSettings.AlignmentId = id;
                        Done(res, db, new List<ObjectId> { id });
                        break;
                    }
                    case "centerline":
                    {
                        ObjectId id = PickCurve(ed, "\nAB Bridges (Revit): select the bridge centerline (polyline): ");
                        if (id.IsNull) { res["message"] = "Nothing picked."; break; }
                        BridgeSettings.CenterlineId = id;
                        Done(res, db, new List<ObjectId> { id });
                        break;
                    }
                    case "design":
                    case "ngl":
                    case "roads":
                    {
                        string t = what == "design" ? "the design surface(s)" : what == "ngl" ? "the NGL surface(s)" : "the road surfaces under the bridge";
                        List<ObjectId> ids = PickSurfaces(ed, db, $"\nAB Bridges (Revit): select {t}: ");
                        if (ids.Count == 0) { res["message"] = "No surface picked (select the surface itself: its border or triangles)."; break; }
                        if (what == "design") BridgeSettings.DesignIds = ids;
                        else if (what == "ngl") BridgeSettings.NglIds = ids;
                        else BridgeSettings.UnderIds = ids;
                        Done(res, db, ids);
                        break;
                    }
                    case "axes":
                    {
                        List<ObjectId> ids = PickMany(ed, "\nAB Bridges (Revit): select ALL bearing axes of this bridge (lines / polylines): ", "LINE,LWPOLYLINE,POLYLINE");
                        if (ids.Count == 0) { res["message"] = "No axis picked."; break; }
                        BridgeSettings.AxisIds = ids;
                        Done(res, db, ids);
                        break;
                    }
                    case "edges":
                    {
                        if (!BridgeSettings.Valid(BridgeSettings.AlignmentId)) { res["message"] = "Pick the alignment first, then the edges."; break; }
                        List<ObjectId> ids = PickMany(ed, "\nAB Bridges (Revit): select the two bridge edges (all their pieces): ", "LINE,ARC,LWPOLYLINE,POLYLINE,SPLINE");
                        if (ids.Count == 0) { res["message"] = "No edge picked."; break; }
                        var left = new List<ObjectId>(); var right = new List<ObjectId>();
                        using (Transaction tr = db.TransactionManager.StartOpenCloseTransaction())
                        using (var cl = new CenterLine(Geo.LoadAlignment(tr), BridgeSettings.StartStation))
                        {
                            foreach (ObjectId id in ids)
                                using (Curve c = Geo.LoadFlat(tr, id))
                                {
                                    Point3d mid = c.GetPointAtDist(c.GetDistanceAtParameter(c.EndParam) / 2.0);
                                    double st = cl.StationAt(mid);
                                    double side = (mid - cl.PointAt(st)).DotProduct(cl.RightNormalAt(st));
                                    (side < 0 ? left : right).Add(id);
                                }
                            tr.Commit();
                        }
                        if (left.Count == 0 || right.Count == 0) { res["message"] = "Both edges are needed: the picked pieces are all on one side of the alignment."; break; }
                        BridgeSettings.LeftIds = left; BridgeSettings.RightIds = right;
                        res["ok"] = "1";
                        res["left"] = string.Join("|", left.Select(H));
                        res["right"] = string.Join("|", right.Select(H));
                        res["names"] = $"{left.Count} left + {right.Count} right piece(s)";
                        break;
                    }
                    default:
                        res["message"] = "Unknown pick: " + what;
                        break;
                }
            }
            catch (System.Exception ex) { res["ok"] = "0"; res["message"] = ex.Message; }
            res["dwg"] = doc.Database.Filename ?? "";
            Answer(job, res);
        }

        [CommandMethod("ABLINK_RUN", CommandFlags.Modal)]
        public void Run()
        {
            AcDocument doc = AcCoreApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            string job = AskJob(ed);
            if (job == null) return;
            Dictionary<string, string> req = Load(Path.Combine(Dir, job + ".req"));
            var res = new Dictionary<string, string> { ["what"] = "run", ["ok"] = "0" };
            if (req.Count == 0)
            {
                System.Windows.Forms.MessageBox.Show("AB Bridges: the request from Revit was not found:\n" + Path.Combine(Dir, job + ".req") +
                                                     "\n\nInstall the same AB Bridges version in Revit and Civil 3D.", "AB Bridges");
                res["message"] = "Civil 3D did not find the request file (different AB Bridges versions in Revit and Civil 3D?).";
                Answer(job, res);
                return;
            }
            try
            {
                Database db = doc.Database;
                string bname = Get(req, "name");
                bool other = !string.Equals(bname, _lastLinkBridge, StringComparison.OrdinalIgnoreCase);
                if (other) BridgeSettings.Db = null;   // clean start
                _lastLinkBridge = bname;
                BridgeSettings.ResetIfOtherDrawing(db);
                // another bridge: the defaults, then everything kept for this bridge (nothing of the last bridge stays)
                if (other) { BridgeState.Defaults(); BridgeState.Load(bname, db); }
                // the picks of the saved bridge (handles) go back into the AB Bridges setup
                ObjectId One(string k) => Ids(db, Get(req, k)).FirstOrDefault();
                if (req.ContainsKey("alignment")) { ObjectId a = One("alignment"); if (!a.IsNull) BridgeSettings.AlignmentId = a; }
                if (req.ContainsKey("centerline")) BridgeSettings.CenterlineId = One("centerline");
                if (req.ContainsKey("design")) BridgeSettings.DesignIds = Ids(db, Get(req, "design"));
                if (req.ContainsKey("ngl")) BridgeSettings.NglIds = Ids(db, Get(req, "ngl"));
                if (req.ContainsKey("roads")) BridgeSettings.UnderIds = Ids(db, Get(req, "roads"));
                if (req.ContainsKey("left")) BridgeSettings.LeftIds = Ids(db, Get(req, "left"));
                if (req.ContainsKey("right")) BridgeSettings.RightIds = Ids(db, Get(req, "right"));
                if (req.ContainsKey("axes")) BridgeSettings.AxisIds = Ids(db, Get(req, "axes"));
                if (!string.IsNullOrWhiteSpace(Get(req, "name"))) BridgeSettings.BridgeName = Get(req, "name");

                LastExcel = null;
                // the same AB Bridges dialog, over Revit (Civil 3D stays minimized); picks are made in a plan in the dialog
                long.TryParse(Get(req, "owner"), out long owner);
                BridgeForm.LinkMode = true;
                BridgeForm.LinkFolder = Get(req, "folder");
                BridgeForm.LinkJob = job; BridgeForm.LinkDir = Dir;
                BridgeForm.LinkFams = ReadFams(Get(req, "famfile"));
                BridgeForm.LinkPrev = Get(req, "fams").Split(new[] { '|' }, StringSplitOptions.None).ToList();
                if (BridgeForm.LinkPrev.Count == 1 && BridgeForm.LinkPrev[0] == "") BridgeForm.LinkPrev.Clear();
                BridgeForm.LinkChosen = null;
                BridgeForm.LinkOpenExcel = Get(req, "openx") == "1";
                BridgeForm.LinkBp = Get(req, "bp");
                BridgeForm.LinkBack = false;
                BridgeForm.LinkBounds = ParseBounds(Get(req, "bounds"), out bool max); BridgeForm.LinkMax = max;
                if (req.ContainsKey("dark")) DarkMode.Set(Get(req, "dark") == "1");   // the dialog over Revit as dark / light as Revit
                try
                {
                    using (var form = new BridgeForm(doc))
                    {
                        if (BridgeForm.LinkBounds.Width <= 200) form.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
                        form.Shown += (s, e) => { form.TopMost = true; form.Activate(); form.TopMost = false; };
                        if (owner != 0) AcApp.ShowModalDialog(new Owner(new IntPtr(owner)), form, false);
                        else AcApp.ShowModalDialog(form);
                    }
                }
                finally { BridgeForm.LinkMode = false; BridgeState.Save(bname); }
                // what is set now goes back to Revit (saved with the bridge there)
                Action<string, IEnumerable<ObjectId>> put = (k, ids) => res[k] = string.Join("|", ids.Where(BridgeSettings.Valid).Select(H));
                put("alignment", new[] { BridgeSettings.AlignmentId });
                put("centerline", new[] { BridgeSettings.CenterlineId });
                put("design", BridgeSettings.DesignIds); put("ngl", BridgeSettings.NglIds); put("roads", BridgeSettings.UnderIds);
                put("left", BridgeSettings.LeftIds); put("right", BridgeSettings.RightIds); put("axes", BridgeSettings.AxisIds);
                res["name"] = BridgeSettings.BridgeName ?? "";
                res["bp"] = BridgeForm.LinkBp ?? "";
                res["dark"] = DarkMode.Dark ? "1" : "0";
                res["back"] = BridgeForm.LinkBack ? "1" : "0";
                var bb = BridgeForm.LinkBounds;
                res["bounds"] = $"{bb.X}|{bb.Y}|{bb.Width}|{bb.Height}|{(BridgeForm.LinkMax ? 1 : 0)}";
                res["ok"] = "1";
                if (!string.IsNullOrEmpty(LastExcel) && File.Exists(LastExcel))
                {
                    res["excel"] = LastExcel;
                    res["open"] = BridgeForm.LinkOpenExcel ? "1" : "0";
                    List<KeyValuePair<string, List<string>>> ch = BridgeForm.LinkChosen;
                    if (ch != null)
                    {
                        res["famcount"] = ch.Count.ToString(CultureInfo.InvariantCulture);
                        for (int i = 0; i < ch.Count; i++)
                        {
                            res["fam" + (i + 1)] = ch[i].Key;
                            res["par" + (i + 1)] = string.Join("\u001e", ch[i].Value);
                        }
                    }
                }
            }
            catch (System.Exception ex) { res["ok"] = "0"; res["message"] = ex.Message; }
            res["dwg"] = doc.Database.Filename ?? "";
            Answer(job, res);
        }

        // families of the Revit project: "F<tab>name<tab>adaptive points", then "P<tab>name<tab>header<tab>1|0" lines
        private static List<LinkFam> ReadFams(string path)
        {
            var res = new List<LinkFam>();
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return res;
                LinkFam cur = null;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string[] p = line.Split('\t');
                    if (p[0] == "F" && p.Length >= 3)
                    {
                        cur = new LinkFam { Name = p[1] };
                        int.TryParse(p[2], out cur.Adaptive);
                        res.Add(cur);
                    }
                    else if (p[0] == "P" && p.Length >= 4 && cur != null)
                    { cur.Pars.Add(new LinkPar { Name = p[1], Header = p[2], On = p[3] == "1" }); cur.Loaded = true; }
                }
            }
            catch { }
            return res;
        }

        // ---------------------------------------------------------------- picks
        private static ObjectId PickCurve(Editor ed, string prompt)
        {
            var peo = new PromptEntityOptions(prompt);
            peo.SetRejectMessage("\nSelect a polyline, line or arc.");
            peo.AddAllowedClass(typeof(Curve), false);
            PromptEntityResult r = ed.GetEntity(peo);
            return r.Status == PromptStatus.OK ? r.ObjectId : ObjectId.Null;
        }

        private static List<ObjectId> PickMany(Editor ed, string prompt, string types)
        {
            var pso = new PromptSelectionOptions { MessageForAdding = prompt };
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, types) });
            PromptSelectionResult r = ed.GetSelection(pso, filter);
            return r.Status == PromptStatus.OK ? r.Value.GetObjectIds().ToList() : new List<ObjectId>();
        }

        private static List<ObjectId> PickSurfaces(Editor ed, Database db, string prompt)
        {
            var res = new List<ObjectId>();
            PromptSelectionResult r = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = prompt });
            if (r.Status != PromptStatus.OK) return res;
            using (Transaction tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in r.Value.GetObjectIds())
                    if (tr.GetObject(id, OpenMode.ForRead) is CivSurface && !res.Contains(id)) res.Add(id);
                tr.Commit();
            }
            return res;
        }

        private static void Done(Dictionary<string, string> res, Database db, List<ObjectId> ids)
        {
            res["ok"] = "1";
            res["handles"] = string.Join("|", ids.Select(H));
            var names = new List<string>();
            using (Transaction tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in ids)
                {
                    DBObject o = tr.GetObject(id, OpenMode.ForRead);
                    names.Add(o is CivSurface s ? s.Name : o is Entity e ? $"{e.GetType().Name} ({e.Layer})" : o.GetType().Name);
                }
                tr.Commit();
            }
            res["names"] = ids.Count == 1 ? names[0] : $"{ids.Count}: " + string.Join(", ", names.Distinct().Take(4));
        }

        // ---------------------------------------------------------------- files
        private static string AskJob(Editor ed)
        {
            var o = new PromptStringOptions("\nAB Bridges link job: ") { AllowSpaces = false };
            PromptResult r = ed.GetString(o);
            return r.Status == PromptStatus.OK && !string.IsNullOrWhiteSpace(r.StringResult) ? r.StringResult.Trim() : null;
        }

        private static string H(ObjectId id) => id.Handle.ToString();

        private static List<ObjectId> Ids(Database db, string handles)
        {
            var res = new List<ObjectId>();
            foreach (string h in (handles ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    ObjectId id = db.GetObjectId(false, new Handle(Convert.ToInt64(h.Trim(), 16)), 0);
                    if (BridgeSettings.Valid(id)) res.Add(id);
                }
                catch { }
            }
            return res;
        }

        private static string Get(Dictionary<string, string> d, string k) => d.TryGetValue(k, out string v) ? v : "";

        private static Dictionary<string, string> Load(string path)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1);
                }
            }
            catch { }
            return d;
        }

        // "x|y|w|h|max" -> the bounds of the window (empty: none)
        internal static System.Drawing.Rectangle ParseBounds(string t, out bool max)
        {
            max = false;
            string[] f = (t ?? "").Split('|');
            if (f.Length < 4) return System.Drawing.Rectangle.Empty;
            int.TryParse(f[0], out int x); int.TryParse(f[1], out int y); int.TryParse(f[2], out int w); int.TryParse(f[3], out int h);
            max = f.Length > 4 && f[4] == "1";
            return new System.Drawing.Rectangle(x, y, w, h);
        }

        private static void Answer(string job, Dictionary<string, string> res)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string tmp = Path.Combine(Dir, job + ".tmp"), dst = Path.Combine(Dir, job + ".res");
                File.WriteAllLines(tmp, res.Select(kv => kv.Key + "=" + (kv.Value ?? "").Replace("\r", " ").Replace("\n", "  ")), Encoding.UTF8);
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(tmp, dst);
            }
            catch { }
            // back to Revit
            try
            {
                Process rv = Process.GetProcessesByName("Revit").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
                if (rv != null) { IntPtr hr = rv.MainWindowHandle; if (IsIconic(hr)) ShowWindow(hr, 9); SetForegroundWindow(hr); }   // restored only when minimized (a maximized Revit stays maximized)
            }
            catch { }
        }

        private sealed class Owner : System.Windows.Forms.IWin32Window { public Owner(IntPtr h) { Handle = h; } public IntPtr Handle { get; } }
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    }
}
