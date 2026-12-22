// AB Bridges - the AB copies of the families placed in the drafting view "Parsons Details".
// Each family is opened from the project (EditFamily), kept exactly as it is drawn, given its AB name and saved to
// Desktop\claude\Families\Details. Only a constraint that breaks is changed (Fix). Every length parameter is then flexed
// (0.7x and 1.3x, really committed and rolled back) so the log names any parameter that breaks a family.
// The project is not changed: the family documents are closed after the copy is saved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;

namespace ABBridgesRevit
{
    internal static class AbFamilyCopy
    {
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        public const string ViewName = "Parsons Details";

        private static readonly string[] Also = { "Pier SideView" };          // used by the GA profile, not placed in the view
        // the first try of the AB families, drawn again by code: replaced by the exact copies
        private static readonly string[] Retired = { "AB-Bearing Elevation.rfa", "AB-Bearing Elevation.0001.rfa", "AB-Pile Detail.rfa", "AB-Pile Detail.0001.rfa",
            "AB-Pier SideView.0001.rfa", "AB-PileCap Detail.0001.rfa", "AB-PileCap Detail.0002.rfa", "AB-Abutment Detail.0001.rfa" };
        public static void RemoveRetired(string dir) { foreach (string f in Retired) try { File.Delete(Path.Combine(dir, f)); } catch { } }

        public static string AbName(string n)
        {
            n = (n ?? "").Trim();
            if (n.StartsWith("AB-", StringComparison.OrdinalIgnoreCase)) return n;
            return "AB-" + (n.StartsWith("PAR-", StringComparison.OrdinalIgnoreCase) ? n.Substring(4) : n);
        }

        // the families with a copy in the view "Parsons Details"
        public static List<Family> InView(Document doc)
        {
            View v = new FilteredElementCollector(doc).OfClass(typeof(ViewDrafting)).Cast<View>()
                .FirstOrDefault(x => !x.IsTemplate && x.Name.Equals(ViewName, StringComparison.OrdinalIgnoreCase));
            if (v == null) return null;
            var also = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                .Where(f => Also.Contains(f.Name, StringComparer.OrdinalIgnoreCase));
            return new FilteredElementCollector(doc, v.Id).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Select(x => x.Symbol.Family).Concat(also).GroupBy(f => f.Id).Select(g => g.First())
                .Where(f => f.IsEditable && !f.IsInPlace && !f.Name.StartsWith("AB-", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Name).ToList();
        }

        public static string Make(Document host, Family fam, string dir, StringBuilder log)
        {
            string name = AbName(fam.Name);
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            log.AppendLine("==== " + name + "   (from " + fam.Name + ", " + fam.FamilyCategory?.Name + ")");
            Document d = host.EditFamily(fam);
            try
            {
                Preview(d, dir, name + " (original)", log);
                using (var t = new Transaction(d, "AB copy"))
                {
                    var q = new AbQuiet(log);
                    t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(q));
                    t.Start();
                    RenameTypes(d.FamilyManager, name, log);
                    Fix(d, fam.Name, log);
                    if (t.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("the change was not accepted (see the lines above)");
                }
                Preview(d, dir, name, log);
                Flex(d, fam.Name, dir, name, log);
                string file = Path.Combine(dir, name + ".rfa");
                string tmpDir = Path.Combine(Path.GetTempPath(), "AB families"), tmp = Path.Combine(tmpDir, name + ".rfa");
                Directory.CreateDirectory(tmpDir);
                d.SaveAs(tmp, new SaveAsOptions { OverwriteExistingFile = true });
                d.Close(false);
                d = null;
                File.Copy(tmp, file, true);                                        // no numbered backups in the folder
                return file;
            }
            finally { try { d?.Close(false); } catch { } }
        }

        private static void RenameTypes(FamilyManager fm, string famName, StringBuilder log)
        {
            FamilyType cur = fm.CurrentType;
            foreach (FamilyType t in fm.Types.Cast<FamilyType>().ToList())
            {
                if (string.IsNullOrWhiteSpace(t.Name)) continue;             // no named type: Revit uses the family name
                string n = AbName(t.Name);
                if (n == t.Name) continue;
                try { fm.CurrentType = t; fm.RenameCurrentType(n); } catch (Exception ex) { log.AppendLine("  type " + t.Name + ": " + ex.Message); }
            }
            try { if (cur != null) fm.CurrentType = cur; } catch { }
        }

        // ---- the only changes made to the originals
        private static void Fix(Document d, string original, StringBuilder log)
        {
            if (original.Equals("Pier SideView", StringComparison.OrdinalIgnoreCase)) FixPierLength(d, log);
            if (original.Equals("PAR-Water Proofing1", StringComparison.OrdinalIgnoreCase)) FixReturn(d, log);
        }

        // Pier SideView: the head is a locked 4.4161 m and L1 = L - (4.4161 m + L2), so L under ~5.42 m breaks the family.
        // The head gets a parameter: the same 4.4161 m while the pier is long enough, shorter with L below that.
        private static void FixPierLength(Document d, StringBuilder log)
        {
            FamilyManager fm = d.FamilyManager;
            FamilyParameter L = fm.get_Parameter("L"), L1 = fm.get_Parameter("L1"), L2 = fm.get_Parameter("L2");
            if (L == null || L1 == null || L2 == null) { log.AppendLine("  FIX: no L / L1 / L2 - left as it is"); return; }
            Dimension head = null; double h = 0;
            foreach (Dimension dm in new FilteredElementCollector(d).OfClass(typeof(Dimension)).Cast<Dimension>())
            {
                try
                {
                    if (dm.NumberOfSegments > 1 || !dm.IsLocked || !dm.Value.HasValue || dm.FamilyLabel != null) continue;
                    if (dm.References.Cast<Reference>().Any(r => !(d.GetElement(r) is ReferencePlane))) continue;
                    if (dm.Value.Value > h) { h = dm.Value.Value; head = dm; }
                }
                catch { }
            }
            double hm = UnitUtils.ConvertFromInternalUnits(h, UnitTypeId.Meters);
            log.AppendLine("  L1 was = " + L1.Formula + "; locked head = " + hm.ToString("0.####", CI) + " m");
            if (head == null || hm < 2) { log.AppendLine("  FIX: the locked head was not found - left as it is"); return; }
            string H = hm.ToString("0.######", CI) + " m";
            FamilyParameter Lh = fm.get_Parameter("L_Head") ?? fm.AddParameter("L_Head", GroupTypeId.Geometry, SpecTypeId.Length, true);
            fm.Set(Lh, h);
            head.IsLocked = false;
            head.FamilyLabel = Lh;
            fm.SetFormula(L1, "L - (L_Head + L2)");
            // 0.2 m of shaft lines are always left between the head and L2
            fm.SetFormula(Lh, "if(L < " + H + " + L2 + 0.2 m, L - L2 - 0.2 m, " + H + ")");
            log.AppendLine("  FIX: L_Head " + Lh.Formula + "; L1 = " + L1.Formula);
        }

        // Water Proofing1: the plane of the 0.2 m return at the right side has no dimension (the left one has), so it
        // stays behind when Length changes. It gets the same locked 0.2 m to the right edge.
        private static void FixReturn(Document d, StringBuilder log)
        {
            Dimension len = new FilteredElementCollector(d).OfClass(typeof(Dimension)).Cast<Dimension>()
                .FirstOrDefault(x => { try { return x.FamilyLabel?.Definition.Name == "Length"; } catch { return false; } });
            if (len == null) { log.AppendLine("  FIX: no Length dimension - left as it is"); return; }
            double X(ReferencePlane r) => r.GetPlane().Origin.X;
            ReferencePlane right = len.References.Cast<Reference>().Select(r => d.GetElement(r) as ReferencePlane).Where(r => r != null).OrderByDescending(X).FirstOrDefault();
            if (right == null) { log.AppendLine("  FIX: no right edge plane - left as it is"); return; }
            double ret = AbFB.F(0.2);
            ReferencePlane pl = new FilteredElementCollector(d).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>()
                .FirstOrDefault(r => Math.Abs(Math.Abs(r.Normal.X) - 1) < 1e-6 && Math.Abs(X(right) - X(r) - ret) < 1e-4);
            if (pl == null) { log.AppendLine("  FIX: no return plane - left as it is"); return; }
            var ra = new ReferenceArray(); ra.Append(pl.GetReference()); ra.Append(right.GetReference());
            double y = AbFB.F(2.5);
            Dimension n = d.FamilyCreate.NewDimension(MainView(d), Line.CreateBound(new XYZ(X(pl), y, 0), new XYZ(X(right), y, 0)), ra);
            n.IsLocked = true;
            log.AppendLine("  FIX: the right 0.2 m return is locked to the right edge");
        }

        // ---- the check
        private static void Flex(Document d, string original, string dir, string name, StringBuilder log)
        {
            FamilyManager fm = d.FamilyManager;
            if (fm.CurrentType == null) { log.AppendLine("  no type - not flexed"); return; }
            var tests = new List<(FamilyParameter p, double v)>();
            foreach (FamilyParameter p in fm.GetParameters())
            {
                try
                {
                    if (p.StorageType != StorageType.Double || p.IsDeterminedByFormula || p.IsReporting || !p.Definition.GetDataType().Equals(SpecTypeId.Length)) continue;
                    double? v = fm.CurrentType.AsDouble(p);
                    if (!v.HasValue || Math.Abs(v.Value) < 1e-6) continue;
                    tests.Add((p, v.Value * 0.7)); tests.Add((p, v.Value * 1.3));
                    if (original.Equals("Pier SideView", StringComparison.OrdinalIgnoreCase) && p.Definition.Name == "L")
                        foreach (double m in new[] { 3.0, 4.894, 5.5, 12.0 }) tests.Add((p, AbFB.F(m)));
                }
                catch { }
            }
            log.AppendLine("  size " + Size(d));
            foreach (var (p, v) in tests)
            {
                string res;
                using (var g = new TransactionGroup(d, "flex"))
                {
                    g.Start();
                    try
                    {
                        using (var t = new Transaction(d, "flex"))
                        {
                            t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(new AbQuiet(log)).SetClearAfterRollback(true));
                            t.Start();
                            fm.Set(p, v);
                            res = t.Commit() == TransactionStatus.Committed ? "ok, size " + Size(d) : "BREAKS";
                        }
                        if (res != "BREAKS" && Math.Abs(v - AbFB.F(4.894)) < 1e-9) Preview(d, dir, name + " (L 4.894)", log);
                    }
                    catch (Exception ex) { res = "BREAKS (" + ex.Message + ")"; }
                    g.RollBack();
                }
                log.AppendLine(string.Format(CI, "  {0} = {1:0.####}: {2}", p.Definition.Name, AbFB.M(v), res));
            }
        }

        private static View MainView(Document d) =>
            new FilteredElementCollector(d).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && v.CanBePrinted)
                .OrderBy(v => v is ViewPlan ? 0 : v is ViewSheet ? 1 : 2).FirstOrDefault();

        private static string Size(Document d)
        {
            View v = MainView(d);
            if (v == null) return "-";
            double x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9;
            foreach (Element e in new FilteredElementCollector(d, v.Id).WhereElementIsNotElementType().ToElements()
                         .Where(e => e is CurveElement || e is FilledRegion || e is FamilyInstance))
            {
                try
                {
                    BoundingBoxXYZ b = e.get_BoundingBox(v);
                    if (b == null) continue;
                    x0 = Math.Min(x0, b.Min.X); y0 = Math.Min(y0, b.Min.Y); x1 = Math.Max(x1, b.Max.X); y1 = Math.Max(y1, b.Max.Y);
                }
                catch { }
            }
            return x1 < x0 ? "-" : string.Format(CI, "x {0:0.###}..{1:0.###} y {2:0.###}..{3:0.###}", AbFB.M(x0), AbFB.M(x1), AbFB.M(y0), AbFB.M(y1));
        }

        private static void Preview(Document d, string dir, string name, StringBuilder log)
        {
            try
            {
                View v = MainView(d);
                if (v == null) return;
                string pv = Path.Combine(dir, "_preview");
                Directory.CreateDirectory(pv);
                using (var g = new TransactionGroup(d, "preview"))
                {
                    g.Start();
                    using (var t = new Transaction(d, "preview"))
                    {
                        t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(new AbQuiet(new StringBuilder())).SetClearAfterRollback(true));
                        t.Start();
                        // only the drawing: the picture is without the dimensions (rolled back)
                        var dims = new FilteredElementCollector(d).OfClass(typeof(Dimension)).ToElementIds();
                        if (dims.Count > 0) try { d.Delete(dims); } catch { }
                        t.Commit();
                    }
                    var io = new ImageExportOptions
                    {
                        ExportRange = ExportRange.SetOfViews, FilePath = Path.Combine(pv, name.Replace('.', '_')), ZoomType = ZoomFitType.FitToPage,
                        PixelSize = 1000, HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ImageResolution = ImageResolution.DPI_150
                    };
                    io.SetViewsAndSheets(new List<ElementId> { v.Id });
                    d.ExportImage(io);
                    g.RollBack();
                }
            }
            catch (Exception ex) { log.AppendLine("  preview: " + ex.Message); }
        }
    }
}
