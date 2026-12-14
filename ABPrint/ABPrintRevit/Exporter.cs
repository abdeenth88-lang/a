// AB PRINT - the items of a delivery, Revit PDF export of one sheet, joining PDFs (PDFsharp), saving / loading a set.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ABPrintRevit
{
    // one line of the delivery: a sheet of an open project, or a PDF file from this computer
    internal sealed class Item
    {
        public Document Doc;          // null for a PDF file
        public ViewSheet Sheet;
        public string PdfPath;        // a PDF file from this computer
        public string Project => Doc != null ? Doc.Title : "PDF";
        public string Number => Sheet != null ? Sheet.SheetNumber : "";
        public string Name => Sheet != null ? Sheet.Name : Path.GetFileNameWithoutExtension(PdfPath);
        public string Size;
        public string Key => Doc != null ? "S|" + Doc.Title + "|" + Sheet.UniqueId : "P|" + PdfPath;
        public bool IsPdf => Doc == null;
    }

    internal static class Exporter
    {
        // the PDF setups saved in the open projects (Revit: Export > PDF > setups)
        public static List<string> Setups(IEnumerable<Document> docs)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Document d in docs)
                try { foreach (ExportPDFSettings s in new FilteredElementCollector(d).OfClass(typeof(ExportPDFSettings))) names.Add(s.Name); } catch { }
            return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static PDFExportOptions Options(Document doc, string setup)
        {
            if (!string.IsNullOrEmpty(setup))
                try
                {
                    var st = new FilteredElementCollector(doc).OfClass(typeof(ExportPDFSettings)).Cast<ExportPDFSettings>()
                        .FirstOrDefault(x => string.Equals(x.Name, setup, StringComparison.OrdinalIgnoreCase));
                    if (st != null) return st.GetOptions();
                }
                catch { }
            // the default: each sheet on its own paper size (its title block), in colour
            return new PDFExportOptions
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

        public static int Join(IList<string> files, string output)
        {
            int pages = 0;
            using (var outDoc = new PdfDocument())
            {
                foreach (string f in files)
                    using (var inDoc = PdfReader.Open(f, PdfDocumentOpenMode.Import))
                        foreach (PdfPage p in inDoc.Pages) { outDoc.AddPage(p); pages++; }
                outDoc.Save(output);
            }
            return pages;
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
        public static void SaveSet(string path, IEnumerable<Item> items) =>
            File.WriteAllLines(path, new[] { "AB PRINT set 1" }.Concat(items.Select(i => i.Key)), Encoding.UTF8);

        public static List<Item> LoadSet(string path, IEnumerable<Document> docs, List<string> missing)
        {
            var r = new List<Item>();
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8).Skip(1))
            {
                string[] p = line.Split('|');
                if (p.Length < 2) continue;
                if (p[0] == "P")
                {
                    string f = line.Substring(2);
                    if (File.Exists(f)) r.Add(new Item { PdfPath = f, Size = PagesText(f) }); else missing.Add(f);
                }
                else if (p[0] == "S" && p.Length >= 3)
                {
                    Document d = docs.FirstOrDefault(x => x.Title == p[1]);
                    var s = d?.GetElement(p[2]) as ViewSheet;
                    if (s != null) r.Add(new Item { Doc = d, Sheet = s, Size = SizeOf(s) });
                    else missing.Add(p[1] + " : sheet not found (is the project open?)");
                }
            }
            return r;
        }

        public static string PagesText(string pdf) { int n = PageCount(pdf); return n < 0 ? "?" : n + (n == 1 ? " page" : " pages"); }
    }
}
