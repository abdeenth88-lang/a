// AB EXPORT - the items of a delivery, Revit PDF export of one sheet, joining PDFs (PDFsharp), saving / loading a set.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ABExportRevit
{
    // one line of the delivery: a sheet of an open project, or a PDF file from this computer
    internal sealed class Item
    {
        public Document Doc;          // null for a PDF file
        public ViewSheet Sheet;
        public View3D View;           // Export IFC: a 3D view of the project
        public string PdfPath;        // a file from this computer (PDF in PDF Print, DWG in Export CAD)
        // read once (while the project is open) and kept: a closed project's lines still show their names
        private string _p, _n, _m, _k;
        public string Project => _p ?? (_p = Doc != null ? Doc.Title : "PDF");
        public string Number => _n ?? (_n = Sheet != null ? Sheet.SheetNumber : "");     // as in Revit
        // a 3D view (Export IFC): the name of the project, the name of the IFC file
        public string Name => _m ?? (_m = Sheet != null ? Sheet.Name : View != null ? Doc.Title : Path.GetFileNameWithoutExtension(PdfPath) + (Page > 0 ? " - p" + Page : ""));
        public int Page;              // a page of a PDF file (1, 2 ...); 0 = the whole file
        public string Size;
        // typed by hand in the delivery only (null = as it is); nothing is changed in Revit.
        // kept in one place for both windows (PDF Print and Export CAD): changed in one, changed in the other
        private Edit E => Shared.Edits.TryGetValue(Key, out Edit e) ? e : null;
        private Edit W => E ?? (Shared.Edits[Key] = new Edit());
        public string NumberEdit { get => E?.Number; set => W.Number = value; }
        public string NameEdit { get => E?.Name; set => W.Name = value; }
        public string Bookmark { get => E?.Bookmark; set => W.Bookmark = value; }
        public string ShowNumber => NumberEdit ?? Number;   // a PDF file has no number until one is typed
        public string ShowName => NameEdit ?? Name;
        public string Auto;           // the bookmark from the naming convention
        public string Mark => !string.IsNullOrEmpty(Bookmark) ? Bookmark : (Auto ?? (ShowNumber + " - " + ShowName).Trim(' ', '-'));
        public string Key => _k ?? (_k = Doc != null ? (View != null ? "V|" + Doc.Title + "|" + View.UniqueId : "S|" + Doc.Title + "|" + Sheet.UniqueId) : Page > 0 ? "Q|" + Page + "|" + PdfPath : "P|" + PdfPath);
        public bool IsPdf => Doc == null;
    }

    internal enum ExportMode { Pdf = 0, Cad = 1, Dgn = 2, Ifc = 3 }

    internal sealed class Edit { public string Number, Name, Bookmark; }

    // what was typed by hand, for both windows; Changed tells the other window (reauto: make the bookmarks again)
    internal static class Shared
    {
        public static readonly Dictionary<string, Edit> Edits = new Dictionary<string, Edit>();
        public static event Action<object, bool> Changed;
        public static void Touch(object from, bool reauto) { try { Changed?.Invoke(from, reauto); } catch { } }
    }

    internal static class Exporter
    {
        public const string SheetSize = "<Sheet size (title block) - colour>";
        public const string CurrentPrint = "<Current print setting in Revit>";
        public const string PrintPrefix = "Print: ", PdfPrefix = "PDF: ";
        public static readonly List<string> Notes = new List<string>();   // projects that did not have the chosen setting

        // the print settings (Print > Setup) and PDF export setups saved in the open projects
        public static List<string> Setups(IEnumerable<Document> docs)
        {
            var prints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pdfs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Document d in docs)
            {
                try { foreach (PrintSetting s in new FilteredElementCollector(d).OfClass(typeof(PrintSetting))) prints.Add(s.Name); } catch { }
                try { foreach (ExportPDFSettings s in new FilteredElementCollector(d).OfClass(typeof(ExportPDFSettings))) pdfs.Add(s.Name); } catch { }
            }
            var r = new List<string> { SheetSize, CurrentPrint };
            r.AddRange(prints.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => PrintPrefix + n));
            r.AddRange(pdfs.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => PdfPrefix + n));
            return r;
        }

        private static PDFExportOptions SheetSizeOptions() => new PDFExportOptions
        {
            PaperFormat = ExportPaperFormat.Default,
            ColorDepth = ColorDepthType.Color,
            ZoomType = ZoomType.Zoom,
            ZoomPercentage = 100,
            HideCropBoundaries = true,
            HideScopeBoxes = true,
            HideReferencePlane = true,
            HideUnreferencedViewTags = true
        };

        // the open projects: a setting made in one project is used for the sheets of the others too
        // (read from the project that has it; nothing is added to the other projects)
        public static List<Document> All = new List<Document>();

        private static IEnumerable<Document> DocsFor(Document doc)
        {
            yield return doc;
            foreach (Document d in All.ToList())
            {
                bool ok = false;
                try { ok = d != null && d.IsValidObject && !d.Equals(doc); } catch { }
                if (ok) yield return d;
            }
        }

        private static PDFExportOptions Options(Document doc, string choice)
        {
            if (string.IsNullOrEmpty(choice) || choice == SheetSize) return SheetSizeOptions();
            try
            {
                if (choice.StartsWith(PdfPrefix))
                {
                    string n = choice.Substring(PdfPrefix.Length);
                    foreach (Document d in DocsFor(doc))
                    {
                        var st = new FilteredElementCollector(d).OfClass(typeof(ExportPDFSettings)).Cast<ExportPDFSettings>()
                            .FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
                        if (st != null) return st.GetOptions();
                    }
                    Note(doc, choice);
                    return SheetSizeOptions();
                }
                IPrintSetting ps = null;
                if (choice == CurrentPrint) ps = doc.PrintManager.PrintSetup.CurrentPrintSetting;
                else if (choice.StartsWith(PrintPrefix))
                {
                    string n = choice.Substring(PrintPrefix.Length);
                    foreach (Document d in DocsFor(doc))
                    {
                        ps = new FilteredElementCollector(d).OfClass(typeof(PrintSetting)).Cast<PrintSetting>()
                            .FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
                        if (ps != null) break;
                    }
                }
                if (ps == null) { Note(doc, choice); return SheetSizeOptions(); }
                return FromPrint(ps.PrintParameters);
            }
            catch (Exception ex) { Note(doc, choice + " (" + ex.Message + ")"); return SheetSizeOptions(); }
        }

        private static void Note(Document doc, string choice, string used = "sheet size, colour used")
        {
            string s = $"{doc.Title}: \"{choice}\" not in this project - {used}";
            if (!Notes.Contains(s)) Notes.Add(s);
        }

        // the print setting turned into PDF export options (same names where Revit has them; read and set by name so a
        // property missing in one Revit version is just skipped)
        private static PDFExportOptions FromPrint(PrintParameters pp)
        {
            var o = SheetSizeOptions();
            Copy(pp, "ColorDepth", o, "ColorDepth");
            Copy(pp, "PageOrientation", o, "PaperOrientation");
            Copy(pp, "ZoomType", o, "ZoomType");
            Copy(pp, "Zoom", o, "ZoomPercentage");
            Copy(pp, "RasterQuality", o, "RasterQuality");
            Copy(pp, "PaperPlacement", o, "PaperPlacement");
            Copy(pp, "HideCropBoundaries", o, "HideCropBoundaries");
            Copy(pp, "HideReforWorkPlanes", o, "HideReferencePlane");
            Copy(pp, "HideScopeBoxes", o, "HideScopeBoxes");
            Copy(pp, "HideUnreferencedViewTags", o, "HideUnreferencedViewTags");
            Copy(pp, "ViewLinksinBlue", o, "ViewLinksInBlue");
            Copy(pp, "ReplaceHalftoneWithThinLines", o, "ReplaceHalftoneWithThinLines");
            Copy(pp, "MaskCoincidentLines", o, "MaskCoincidentLines");
            // paper: the size named in the print setting (A0 ... A4, ANSI, ARCH ...), else each sheet on its own size
            try
            {
                string paper = (pp.GetType().GetProperty("PaperSize")?.GetValue(pp) as PaperSize)?.Name ?? "";
                ExportPaperFormat f = PaperFormatOf(paper);
                o.PaperFormat = f;
            }
            catch { }
            return o;
        }

        private static void Copy(object from, string fromProp, object to, string toProp)
        {
            try
            {
                var pf = from.GetType().GetProperty(fromProp);
                var pt = to.GetType().GetProperty(toProp);
                if (pf == null || pt == null || !pt.CanWrite) return;
                object v = pf.GetValue(from);
                if (v == null) return;
                if (pt.PropertyType.IsEnum)
                {
                    string name = v.ToString();
                    if (!Enum.GetNames(pt.PropertyType).Contains(name)) return;
                    v = Enum.Parse(pt.PropertyType, name);
                }
                else v = Convert.ChangeType(v, pt.PropertyType);
                pt.SetValue(to, v);
            }
            catch { }
        }

        private static ExportPaperFormat PaperFormatOf(string paper)
        {
            string p = new string((paper ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
            if (p.Length == 0) return ExportPaperFormat.Default;
            var m = System.Text.RegularExpressions.Regex.Match((paper ?? "").ToUpperInvariant(), @"\bA\s?([0-4])\b");
            foreach (string n in Enum.GetNames(typeof(ExportPaperFormat)))
            {
                string k = new string(n.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
                if (m.Success && k == "ISOA" + m.Groups[1].Value) return (ExportPaperFormat)Enum.Parse(typeof(ExportPaperFormat), n);
                if (k.Length > 2 && (p == k || p.StartsWith(k))) return (ExportPaperFormat)Enum.Parse(typeof(ExportPaperFormat), n);
            }
            return ExportPaperFormat.Default;
        }

        // one sheet to <folder>\<name>.pdf
        public static string ExportSheet(Document doc, ViewSheet sheet, string folder, string name, string setup)
        {
            PDFExportOptions o = Options(doc, setup);
            o.Combine = true;
            o.FileName = name;
            string path = Path.Combine(folder, name + ".pdf");
            if (File.Exists(path)) File.Delete(path);
            bool ok = doc.Export(folder, new List<ElementId> { sheet.Id }, o);
            if (!ok || !File.Exists(path))
            {
                // Revit may add to the name: take the newest PDF that starts with it
                string found = Directory.GetFiles(folder, name + "*.pdf").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                if (found == null) throw new Exception("Revit did not export the sheet.");
                path = found;
            }
            return path;
        }

        // the files one after the other; marks: the bookmark of each file (on its first page)
        // ---- DWG: the export setups saved in the open projects, and one sheet to one DWG (its views inside it)
        public const string DwgDefault = "<Revit default DWG settings>";

        public static List<string> DwgSetups(IEnumerable<Document> docs)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Document d in docs)
            {
                // the names Revit keeps for the export dialog (Export > CAD formats > Modify setup), and the setup elements
                // (read by name: GetPredefinedSetupNames / ListNames, whichever this Revit has)
                foreach (var t in new[] { typeof(DWGExportOptions), typeof(BaseExportOptions), typeof(ExportDWGSettings) })
                    foreach (string m in new[] { "GetPredefinedSetupNames", "ListNames" })
                        try
                        {
                            var mi = t.GetMethod(m, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.FlattenHierarchy, null, new[] { typeof(Document) }, null);
                            if (mi?.Invoke(null, new object[] { d }) is IEnumerable<string> list)
                                foreach (string n in list) if (!string.IsNullOrWhiteSpace(n)) names.Add(n);
                        }
                        catch { }
                try { foreach (ExportDWGSettings s in new FilteredElementCollector(d).OfClass(typeof(ExportDWGSettings))) names.Add(s.Name); } catch { }
                try { foreach (Element s in new FilteredElementCollector(d).OfClass(typeof(ExportDWGSettings)).WhereElementIsNotElementType()) names.Add(s.Name); } catch { }
            }
            var r = new List<string> { DwgDefault };
            r.AddRange(names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            return r;
        }

        // the sheet to a new folder under tmp; gives the .dwg made (the views go inside the same file)
        public static string ExportDwg(Document doc, ViewSheet sheet, string tmp, string setup)
        {
            DWGExportOptions o = null;
            if (!string.IsNullOrEmpty(setup) && setup != DwgDefault)
            {
                foreach (Document d in DocsFor(doc))
                {
                    try { o = DWGExportOptions.GetPredefinedOptions(d, setup); } catch { }
                    if (o == null)
                        try
                        {
                            var st = new FilteredElementCollector(d).OfClass(typeof(ExportDWGSettings)).Cast<ExportDWGSettings>()
                                .FirstOrDefault(x => string.Equals(x.Name, setup, StringComparison.OrdinalIgnoreCase));
                            if (st != null) o = st.GetDWGExportOptions();
                        }
                        catch { }
                    if (o != null) break;
                }
                if (o == null) Note(doc, setup, "the Revit default used");
            }
            if (o == null) o = new DWGExportOptions();
            o.MergedViews = true;
            string sub = Path.Combine(tmp, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(sub);
            doc.Export(sub, "sheet", new List<ElementId> { sheet.Id }, o);
            string f = Directory.GetFiles(sub, "*.dwg").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
            if (f == null) throw new Exception("Revit did not export the sheet.");
            return f;
        }

        // ---- DGN: the export setups saved in the open projects, and one sheet to one DGN (its views inside it)
        public const string DgnDefault = "<Revit default DGN settings>";

        public static List<string> DgnSetups(IEnumerable<Document> docs)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Document d in docs)
            {
                foreach (var t in new[] { typeof(DGNExportOptions), typeof(ExportDGNSettings) })
                    foreach (string m in new[] { "GetPredefinedSetupNames", "ListNames" })
                        try
                        {
                            var mi = t.GetMethod(m, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly, null, new[] { typeof(Document) }, null);
                            if (mi?.Invoke(null, new object[] { d }) is IEnumerable<string> list)
                                foreach (string n in list) if (!string.IsNullOrWhiteSpace(n)) names.Add(n);
                        }
                        catch { }
                try { foreach (ExportDGNSettings s in new FilteredElementCollector(d).OfClass(typeof(ExportDGNSettings))) names.Add(s.Name); } catch { }
            }
            var r = new List<string> { DgnDefault };
            r.AddRange(names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            return r;
        }

        public static string ExportDgn(Document doc, ViewSheet sheet, string tmp, string setup)
        {
            DGNExportOptions o = null;
            if (!string.IsNullOrEmpty(setup) && setup != DgnDefault)
            {
                foreach (Document d in DocsFor(doc))
                {
                    try { o = DGNExportOptions.GetPredefinedOptions(d, setup); } catch { }
                    if (o == null)
                        try
                        {
                            var st = new FilteredElementCollector(d).OfClass(typeof(ExportDGNSettings)).Cast<ExportDGNSettings>()
                                .FirstOrDefault(x => string.Equals(x.Name, setup, StringComparison.OrdinalIgnoreCase));
                            if (st != null) o = st.GetDGNExportOptions();
                        }
                        catch { }
                    if (o != null) break;
                }
                if (o == null) Note(doc, setup, "the Revit default used");
            }
            if (o == null) o = new DGNExportOptions();
            // the views inside the same file (where this Revit has the option)
            try { var pi = o.GetType().GetProperty("MergedViews"); if (pi != null && pi.CanWrite) pi.SetValue(o, true); } catch { }
            string sub = Path.Combine(tmp, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(sub);
            doc.Export(sub, "sheet", new List<ElementId> { sheet.Id }, o);
            string f = Directory.GetFiles(sub, "*.dgn").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
            if (f == null) throw new Exception("Revit did not export the sheet.");
            return f;
        }

        // ---- IFC: the 3D view to one IFC file (only what the view shows), in the IFC version chosen
        public static readonly string[][] IfcVersions =
        {
            new[] { "IFC4 Reference View", "IFC4RV" }, new[] { "IFC4 Design Transfer View", "IFC4DTV" },
            new[] { "IFC2x3 Coordination View 2.0", "IFC2x3CV2" }, new[] { "IFC2x3 Coordination View", "IFC2x3" },
            new[] { "IFC4x3", "IFC4x3" }, new[] { "IFC4", "IFC4" }, new[] { "IFC2x3 Basic FM Handover View", "IFC2x3BFM" },
        };

        public static List<string> IfcSetups() =>
            IfcVersions.Where(v => Enum.GetNames(typeof(IFCVersion)).Contains(v[1])).Select(v => v[0]).ToList();

        public static string ExportIfc(Document doc, View3D view, string tmp, string version)
        {
            var o = new IFCExportOptions();
            var v = IfcVersions.FirstOrDefault(x => x[0] == version);
            if (v != null && Enum.GetNames(typeof(IFCVersion)).Contains(v[1])) o.FileVersion = (IFCVersion)Enum.Parse(typeof(IFCVersion), v[1]);
            o.FilterViewId = view.Id;
            o.AddOption("VisibleElementsOfCurrentView", "true");
            string sub = Path.Combine(tmp, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(sub);
            // Revit asks for an open transaction for IFC; it is rolled back, nothing changes in the project
            bool done = false;
            try
            {
                using (var t = new Transaction(doc, "AB EXPORT - IFC"))
                {
                    t.Start();
                    doc.Export(sub, "model.ifc", o);
                    t.RollBack();
                    done = true;
                }
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { }
            if (!done) doc.Export(sub, "model.ifc", o);
            string f = Directory.GetFiles(sub, "*.ifc").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
            if (f == null) throw new Exception("Revit did not export the 3D view.");
            return f;
        }

        // name, name (2), name (3) ... so no file is written over another of the same delivery
        public static string Unique(HashSet<string> used, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "Sheet";
            string n = name; int k = 2;
            while (!used.Add(n.ToLowerInvariant())) n = $"{name} ({k++})";
            return n;
        }

        public static int Join(IList<string> files, string output, IList<string> marks = null)
        {
            int pages = 0;
            using (var outDoc = new PdfDocument())
            {
                for (int i = 0; i < files.Count; i++)
                    using (var inDoc = PdfReader.Open(files[i], PdfDocumentOpenMode.Import))
                    {
                        PdfPage first = null;
                        foreach (PdfPage p in inDoc.Pages) { PdfPage np = outDoc.AddPage(p); if (first == null) first = np; pages++; }
                        if (first != null && marks != null && i < marks.Count && !string.IsNullOrWhiteSpace(marks[i]))
                            try { outDoc.Outlines.Add(marks[i], first, true); } catch { }
                    }
                if (marks != null) try { outDoc.PageMode = PdfPageMode.UseOutlines; } catch { }
                outDoc.Save(output);
            }
            return pages;
        }

        // one page of a PDF to its own file
        public static string ExtractPage(string src, int page, string dest)
        {
            using (var inDoc = PdfReader.Open(src, PdfDocumentOpenMode.Import))
            using (var outDoc = new PdfDocument())
            {
                outDoc.AddPage(inDoc.Pages[page - 1]);
                outDoc.Save(dest);
            }
            return dest;
        }

        // a PDF file of several pages: one line for each page
        public static List<Item> FileItems(string f)
        {
            if (!f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return new List<Item> { new Item { PdfPath = f, Size = FileSize(f) } };
            int n = PageCount(f);
            if (n <= 1) return new List<Item> { new Item { PdfPath = f, Size = FileSize(f) } };
            return Enumerable.Range(1, n).Select(i => new Item { PdfPath = f, Page = i, Size = "1 page" }).ToList();
        }

        public static int PageCount(string pdf)
        {
            try { using (var d = PdfReader.Open(pdf, PdfDocumentOpenMode.Import)) return d.PageCount; } catch { return -1; }
        }

        // paper size of a sheet from its outline (A0 ... A4, else width x height mm)
        public static string SizeOf(ViewSheet s)
        {
            try
            {
                BoundingBoxUV bb = s.Outline;
                double w = (bb.Max.U - bb.Min.U) * 304.8, h = (bb.Max.V - bb.Min.V) * 304.8;
                double a = Math.Max(w, h), b = Math.Min(w, h);
                var sizes = new[] { ("A0", 1189.0, 841.0), ("A1", 841.0, 594.0), ("A2", 594.0, 420.0), ("A3", 420.0, 297.0), ("A4", 297.0, 210.0) };
                foreach (var z in sizes) if (Math.Abs(a - z.Item2) / z.Item2 < 0.06 && Math.Abs(b - z.Item3) / z.Item3 < 0.06) return z.Item1;
                return $"{a:0}x{b:0}";
            }
            catch { return ""; }
        }

        public static string Safe(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Trim().TrimEnd('.');
        }

        // ---- a saved set: one line per item (S|project|sheet unique id  or  P|pdf path)
        // what was typed by hand goes on the next lines: N|number  M|name  B|bookmark
        public static void SaveSet(string path, IEnumerable<Item> items) =>
            File.WriteAllLines(path, new[] { "AB EXPORT set 1" }.Concat(items.SelectMany(Lines)), Encoding.UTF8);

        private static IEnumerable<string> Lines(Item i)
        {
            yield return i.Key;
            if (i.NumberEdit != null) yield return "N|" + i.NumberEdit;
            if (i.NameEdit != null) yield return "M|" + i.NameEdit;
            if (!string.IsNullOrEmpty(i.Bookmark)) yield return "B|" + i.Bookmark;
        }

        public static List<Item> LoadSet(string path, IEnumerable<Document> docs, List<string> missing)
        {
            var r = new List<Item>();
            bool last = false;
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8).Skip(1))
            {
                string[] p = line.Split('|');
                if (p.Length < 2) continue;
                if (p[0] == "B" || p[0] == "N" || p[0] == "M")
                {
                    if (r.Count > 0 && last)
                    {
                        Item it = r[r.Count - 1]; string v = line.Substring(2);
                        if (p[0] == "B") it.Bookmark = v; else if (p[0] == "N") it.NumberEdit = v; else it.NameEdit = v;
                    }
                    continue;
                }
                last = false;
                if (p[0] == "Q" && p.Length >= 3)          // a page of a PDF file: Q|page|path
                {
                    int pg; int.TryParse(p[1], out pg);
                    string f = line.Substring(line.IndexOf('|', 2) + 1);
                    if (File.Exists(f) && pg > 0) { r.Add(new Item { PdfPath = f, Page = pg, Size = "1 page" }); last = true; } else missing.Add(f + " (page " + p[1] + ")");
                    continue;
                }
                if (p[0] == "P")
                {
                    string f = line.Substring(2);
                    if (File.Exists(f)) { r.Add(new Item { PdfPath = f, Size = FileSize(f) }); last = true; } else missing.Add(f);
                }
                else if (p[0] == "V" && p.Length >= 3)        // a 3D view (Export IFC)
                {
                    Document d = docs.FirstOrDefault(x => x.Title == p[1]);
                    var v = d?.GetElement(p[2]) as View3D;
                    if (v != null) { r.Add(new Item { Doc = d, View = v, Size = v.Name }); last = true; }
                    else missing.Add(p[1] + " : 3D view not found (is the project open?)");
                }
                else if (p[0] == "S" && p.Length >= 3)
                {
                    Document d = docs.FirstOrDefault(x => x.Title == p[1]);
                    var s = d?.GetElement(p[2]) as ViewSheet;
                    if (s != null) { r.Add(new Item { Doc = d, Sheet = s, Size = SizeOf(s) }); last = true; }
                    else missing.Add(p[1] + " : sheet not found (is the project open?)");
                }
            }
            return r;
        }

        public static string FileSize(string f)
        {
            string e = Path.GetExtension(f).ToLowerInvariant();
            return e == ".pdf" ? PagesText(f) : e.TrimStart('.').ToUpperInvariant() + " file";
        }

        public static string PagesText(string pdf) { int n = PageCount(pdf); return n < 0 ? "?" : n + (n == 1 ? " page" : " pages"); }
    }
}
