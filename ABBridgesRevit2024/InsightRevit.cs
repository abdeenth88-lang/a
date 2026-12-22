// AB Bridges for Revit - AB Insight (what is done on each project) and the project Library for "Assign from Project".
//   Insight: every transaction (its name, the categories added / changed, undo / redo), AB tools opened and their
//   results, hand edits of what an AB tool made, views opened, open / save / close. The journals are read by AB Insight.
//   Library: after Save, when Revit is idle, the AB settings of the project and what they use (families as .rfa,
//   view templates and types in a small .rvt) are kept in %LOCALAPPDATA%\ABBridges\Library\<project>.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace ABBridgesRevit
{
    internal static class RevitInsight
    {
        // per project: the elements an AB tool made in this session -> the AB transaction
        private static readonly Dictionary<string, Dictionary<long, string>> Made = new Dictionary<string, Dictionary<long, string>>();
        private static readonly Dictionary<string, DateTime> LastAct = new Dictionary<string, DateTime>();
        private static readonly HashSet<string> ToKeep = new HashSet<string>();      // saved projects whose library is kept when Revit is idle
        private static bool _idleOn;
        private static UIControlledApplication _ctl;

        public static void Hook(UIControlledApplication app)
        {
            try
            {
                _ctl = app;
                Insight.Program = "Revit";
                Insight.JournalDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                  "Autodesk", "Revit", "Autodesk Revit " + app.ControlledApplication.VersionNumber, "Journals");
                var c = app.ControlledApplication;
                c.DocumentOpened += (s, e) => Log(e.Document, "open", "");
                c.DocumentClosing += (s, e) => { Log(e.Document, "close", ""); Insight.Flush(); };
                c.DocumentSaved += (s, e) => { Log(e.Document, "save", ""); KeepLater(app, e.Document); };
                c.DocumentSavedAs += (s, e) => { Log(e.Document, "save", ""); KeepLater(app, e.Document); };
                c.DocumentChanged += Changed;
                app.ViewActivated += (s, e) =>
                {
                    Document d = e.Document;
                    string k = KeyOf(d);
                    if (k == null) return;
                    if (LastAct.TryGetValue(k, out DateTime t) && (DateTime.Now - t).TotalMinutes < 2) return;
                    LastAct[k] = DateTime.Now;
                    Log(d, "act", e.CurrentActiveView?.ViewType.ToString() ?? "");
                };
                app.ApplicationClosing += (s, e) => Insight.Flush();
            }
            catch { }
        }

        private static string KeyOf(Document d)
        {
            if (d == null || d.IsLinked) return null;
            return Insight.KeyOf(NameOf(d), d.PathName);
        }

        public static string NameOf(Document d) => Path.GetFileNameWithoutExtension(string.IsNullOrEmpty(d.PathName) ? d.Title : d.PathName);

        public static void Log(Document d, string kind, string name, string detail = "")
        {
            try { if (d != null && !d.IsLinked) Insight.Log(NameOf(d), d.PathName, kind, name, detail); } catch { }
        }

        // an AB tool opened
        public static void Tool(Document d, string tool) => Log(d, "tool", tool);

        // what an AB tool reported: the first line, then the warnings (" | ")
        public static void Result(Document d, string tool, string report)
        {
            if (string.IsNullOrWhiteSpace(report)) return;
            var lines = report.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            Log(d, "result", tool, string.Join(" | ", lines.Take(12)));
        }

        private static string Cats(Document d, ICollection<ElementId> ids)
        {
            var count = new Dictionary<string, int>();
            foreach (ElementId id in ids.Take(300))
            {
                string c = "Other";
                try { c = d.GetElement(id)?.Category?.Name ?? "Other"; } catch { }
                count[c] = (count.TryGetValue(c, out int n) ? n : 0) + 1;
            }
            return string.Join(",", count.OrderByDescending(x => x.Value).Take(6).Select(x => x.Key + ":" + x.Value));
        }

        private static void Changed(object sender, DocumentChangedEventArgs e)
        {
            try
            {
                if (!Insight.On) return;
                Document d = e.GetDocument();
                string key = KeyOf(d);
                if (key == null) return;
                string tx = string.Join(" + ", e.GetTransactionNames());
                if (string.IsNullOrEmpty(tx)) return;
                if (e.Operation == UndoOperation.TransactionUndone) { Log(d, "undo", tx); return; }
                if (e.Operation == UndoOperation.TransactionRedone) { Log(d, "redo", tx); return; }
                if (e.Operation != UndoOperation.TransactionCommitted) return;
                ICollection<ElementId> add = e.GetAddedElementIds(), mod = e.GetModifiedElementIds();
                int del = e.GetDeletedElementIds().Count;
                Log(d, "tx", tx, "+" + Cats(d, add) + ";~" + Cats(d, mod) + ";-" + del);

                if (!Made.TryGetValue(key, out var made)) { made = new Dictionary<long, string>(); Made[key] = made; }
                if (tx.StartsWith("AB ", StringComparison.Ordinal))
                {
                    foreach (ElementId id in add.Take(5000)) made[id.Value] = tx;
                    return;
                }
                // a hand edit of what an AB tool made
                var hit = new Dictionary<(string tool, string cat), int>();
                foreach (ElementId id in mod.Concat(e.GetDeletedElementIds()).Take(2000))
                {
                    if (!made.TryGetValue(id.Value, out string tool)) continue;
                    string cat = "deleted";
                    try { Element el = d.GetElement(id); if (el != null) cat = el.Category?.Name ?? "Other"; } catch { }
                    var k = (tool, cat);
                    hit[k] = (hit.TryGetValue(k, out int n) ? n : 0) + 1;
                }
                foreach (var kv in hit) Log(d, "after", kv.Key.tool, tx + "|" + kv.Key.cat + "|" + kv.Value);
            }
            catch { }
        }

        // ---------------------------------------------------------------- Library: after Save, when Revit is idle

        private static void KeepLater(UIControlledApplication app, Document d)
        {
            try
            {
                if (d == null || d.IsFamilyDocument || d.IsLinked || string.IsNullOrEmpty(d.PathName)) return;
                var map = AbStore.Load(d);
                if (!ProjectLibrary.HasWork(map)) return;
                lock (ToKeep) ToKeep.Add(d.PathName);
                if (_idleOn) return;
                _idleOn = true;
                app.Idling += Idle;
            }
            catch { }
        }

        private static void Idle(object sender, IdlingEventArgs e)
        {
            var uiapp = sender as UIApplication;
            if (uiapp == null) return;
            string path;
            lock (ToKeep) { path = ToKeep.FirstOrDefault(); if (path != null) ToKeep.Remove(path); }
            if (path == null) { try { _ctl.Idling -= Idle; } catch { } _idleOn = false; return; }
            try
            {
                Document d = uiapp.Application.Documents.Cast<Document>().FirstOrDefault(x => x.PathName == path);
                if (d != null && !d.IsModifiable && !d.IsReadOnly) ProjectLibrary.Keep(uiapp.Application, d);
            }
            catch { }
        }
    }

    // ================================================================ the project Library (for Assign from Project)
    internal static class ProjectLibrary
    {
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABBridges", "Library");

        // the AB settings that are kept (not the ids of what was made in this project)
        public static bool IsSetting(string k) =>
            (k.StartsWith("SUB|AX|", StringComparison.Ordinal) || k.StartsWith("GA|", StringComparison.Ordinal) || k.StartsWith("FL|", StringComparison.Ordinal) ||
             k.StartsWith("DECK|", StringComparison.Ordinal) || k.StartsWith("TEN|SPLIT|", StringComparison.Ordinal) || k == "TEN|TABLEFAM" ||
             (k.StartsWith("SHEETS|", StringComparison.Ordinal) && !k.StartsWith("SHEETS|DS|", StringComparison.Ordinal) && !k.StartsWith("SHEETS|GA|", StringComparison.Ordinal) && !k.StartsWith("SHEETS|FL|", StringComparison.Ordinal)));

        public static bool HasWork(Dictionary<string, string> map) => map.Keys.Any(IsSetting);

        // the items done in a project (from its settings): Create Deck, Substructure, Create Sheets pages, Tendon
        public static List<string> Items(Dictionary<string, string> s)
        {
            var r = new List<string>();
            if (s.ContainsKey("DECK|FAMS")) r.Add("Create Deck");
            if (s.Keys.Any(k => k.StartsWith("SUB|AX|", StringComparison.Ordinal))) r.Add("Substructure");
            if (s.ContainsKey("GA|NAME") || s.ContainsKey("GA|PLAN|NAME")) r.Add("Create Sheets › General Arrangement");
            if (s.ContainsKey("FL|NAME") || s.ContainsKey("FL|FOUND|NAME")) r.Add("Create Sheets › Foundation Layout");
            if (s.ContainsKey("SHEETS|NAME")) r.Add("Create Sheets › Deck Sections");
            if (s.Keys.Any(k => k.StartsWith("TEN|SPLIT|", StringComparison.Ordinal))) r.Add("Tendon Profile");
            return r;
        }

        // the names the settings use: families ("Family : Type" or family names), view templates, types
        public static (HashSet<string> fams, HashSet<string> templates, HashSet<string> types) Uses(Dictionary<string, string> s)
        {
            var fams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tmpl = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Fam(string v) { if (string.IsNullOrWhiteSpace(v) || v == "<None>") return; int i = v.IndexOf(" : ", StringComparison.Ordinal); fams.Add(i > 0 ? v.Substring(0, i) : v); }
            foreach (var kv in s)
            {
                string k = kv.Key, v = kv.Value ?? "";
                if (k.StartsWith("SUB|AX|", StringComparison.Ordinal))
                {
                    try { foreach (SubRow r in SubAxis.Decode(k.Substring(7), v).Rows) Fam(r.Family); } catch { }
                }
                else if (k == "GA|BEAR" || k == "GA|PIER" || k == "GA|CAP" || k == "GA|ABEAR" || k == "GA|ABUT" || k == "GA|APILE" || k == "SHEETS|TB") Fam(v);
                else if (k == "GA|PERAXIS") foreach (string line in v.Split('\n')) { string[] p = line.Split('|'); for (int i = 2; i < p.Length; i++) Fam(p[i]); }
                else if (k == "DECK|FAMS") foreach (string f in v.Split('|')) Fam(f);
                else if (k == "TEN|TABLEFAM") Fam(v);
                else if (k.EndsWith("|VT", StringComparison.Ordinal) || k == "SHEETS|VT") { if (v != SheetsForm.VtNone && v != SheetsForm.VtDefault && v != "") tmpl.Add(v); }
                else if (k == "GA|FILL" || k == "FL|SPOT") { if (v != "") types.Add(v); }
            }
            return (fams, tmpl, types);
        }

        public static string DirOf(string name, string path) => Path.Combine(Root, Insight.KeyOf(name, path));

        // after Save: the settings, the axes of its bridge, the families as .rfa and the templates / types in a .rvt
        public static void Keep(Autodesk.Revit.ApplicationServices.Application app, Document d)
        {
            Dictionary<string, string> map = AbStore.Load(d);
            var set = map.Where(kv => IsSetting(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            if (set.Count == 0) return;
            string name = RevitInsight.NameOf(d), dir = DirOf(name, d.PathName);
            Directory.CreateDirectory(Path.Combine(dir, "families"));
            var sb = new StringBuilder();
            sb.Append("#NAME\t").Append(name).Append('\n').Append("#PATH\t").Append(d.PathName).Append('\n').Append("#DATE\t").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm", CI)).Append('\n');
            // the axes of the bridge, in order (Assign matches them in order)
            try
            {
                string ex = map.TryGetValue("SUB|EXCEL", out string e0) && File.Exists(e0) ? e0 : null;
                if (ex != null)
                {
                    sb.Append("#EXCEL\t").Append(ex).Append('\n');
                    BridgeExcel bx = BridgeExcel.Load(ex, false);
                    sb.Append("#AXES\t").Append(string.Join("|", bx.Stations.Values.Where(r => r.Type.Equals("Axis", StringComparison.OrdinalIgnoreCase) && r.HasPoints).OrderBy(r => r.Sta).Select(r => r.Remark.Trim()))).Append('\n');
                }
            }
            catch { }
            foreach (var kv in set) sb.Append(kv.Key.Replace("\t", " ")).Append('\t').Append((kv.Value ?? "").Replace("\r", "").Replace("\n", "\\n")).Append('\n');
            File.WriteAllText(Path.Combine(dir, "recipe.txt"), sb.ToString(), new UTF8Encoding(false));

            var (fams, tmpl, types) = Uses(set);
            // the families: each one saved as .rfa
            foreach (Family f in new FilteredElementCollector(d).OfClass(typeof(Family)).Cast<Family>().Where(x => fams.Contains(x.Name) && x.IsEditable))
            {
                try
                {
                    string fp = Path.Combine(dir, "families", Safe(f.Name) + ".rfa");
                    Document fd = d.EditFamily(f);
                    try { fd.SaveAs(fp, new SaveAsOptions { OverwriteExistingFile = true }); } finally { fd.Close(false); }
                }
                catch { }
            }
            // the view templates and types: copied into a small project kept next to them
            var ids = new List<ElementId>();
            ids.AddRange(new FilteredElementCollector(d).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate && tmpl.Contains(v.Name)).Select(v => v.Id));
            ids.AddRange(new FilteredElementCollector(d).OfClass(typeof(FilledRegionType)).Cast<Element>().Where(x => types.Contains(x.Name)).Select(x => x.Id));
            ids.AddRange(new FilteredElementCollector(d).OfClass(typeof(SpotDimensionType)).Cast<Element>().Where(x => types.Contains(x.Name)).Select(x => x.Id));
            if (ids.Count == 0) return;
            Document lib = null;
            try
            {
                lib = app.NewProjectDocument(UnitSystem.Metric);
                using (var t = new Transaction(lib, "AB Library"))
                {
                    t.Start();
                    var opt = new CopyPasteOptions();
                    opt.SetDuplicateTypeNamesHandler(new KeepTheirs());
                    ElementTransformUtils.CopyElements(d, ids, lib, Transform.Identity, opt);
                    t.Commit();
                }
                lib.SaveAs(Path.Combine(dir, "standards.rvt"), new SaveAsOptions { OverwriteExistingFile = true });
            }
            catch { }
            finally { try { lib?.Close(false); } catch { } }
        }

        public static string Safe(string s) => new string((s ?? "").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray());

        internal sealed class KeepTheirs : IDuplicateTypeNamesHandler
        {
            public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args) => DuplicateTypeAction.UseDestinationTypes;
        }

        // ---------------------------------------------------------------- reading a kept project
        internal sealed class Recipe
        {
            public string Dir, Name, Path, Date, Excel;
            public List<string> Axes = new List<string>();
            public Dictionary<string, string> Set = new Dictionary<string, string>();
            public List<string> Items => ProjectLibrary.Items(Set);
        }

        public static List<Recipe> All()
        {
            var r = new List<Recipe>();
            if (!Directory.Exists(Root)) return r;
            foreach (string dir in Directory.GetDirectories(Root))
            {
                string f = System.IO.Path.Combine(dir, "recipe.txt");
                if (!File.Exists(f)) continue;
                var x = new Recipe { Dir = dir };
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    int i = line.IndexOf('\t');
                    if (i < 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    switch (k)
                    {
                        case "#NAME": x.Name = v; break;
                        case "#PATH": x.Path = v; break;
                        case "#DATE": x.Date = v; break;
                        case "#EXCEL": x.Excel = v; break;
                        case "#AXES": x.Axes = v.Split('|').Where(a => a.Length > 0).ToList(); break;
                        default: x.Set[k] = v.Replace("\\n", "\n"); break;
                    }
                }
                if (x.Set.Count > 0) r.Add(x);
            }
            return r.OrderByDescending(x => x.Date).ToList();
        }
    }
}
