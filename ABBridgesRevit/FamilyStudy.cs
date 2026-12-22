// AB Bridges - "Study Families": writes a text report of every detail / abutment family used by the GA profile
// (parameters with formulas and values per type, reference planes, dimensions and their labels, lines, filled regions,
// forms, reference points, nested families and every parameter association). Used to make the AB families again by code.
// Output: Desktop\claude\FamilyStudy\<family>.txt  (nothing in the project is changed; each family is closed unsaved)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace ABBridgesRevit
{
    [Transaction(TransactionMode.Manual)]
    public class StudyFamiliesCommand : IExternalCommand
    {
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        private static readonly string[] Keys = { "PAR-", "Pier SideView", "Abutment", "orbel" };

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            Document doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument) { TaskDialog.Show("AB Bridges", "Open the project first."); return Result.Cancelled; }
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "claude", "FamilyStudy");
            var ask = new TaskDialog("AB Bridges") { MainInstruction = "Which families should be studied?", CommonButtons = TaskDialogCommonButtons.Cancel };
            ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "3D families", "Bearings, piers, pile caps, piles ... of the project");
            ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Details", "The families of the open drafting view, or the detail families by name");
            TaskDialogResult what = ask.Show();
            if (what == TaskDialogResult.CommandLink1) return Model(doc, Path.Combine(dir, "3D"));
            if (what != TaskDialogResult.CommandLink2) return Result.Cancelled;
            Directory.CreateDirectory(dir);
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var log = new StringBuilder();
            // in a drafting view: the families placed in it (and a list of the placed copies); else the families by name
            View av = data.Application.ActiveUIDocument.ActiveView;
            List<Family> fams;
            if (av is ViewDrafting)
            {
                var inst = new FilteredElementCollector(doc, av.Id).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().ToList();
                var vs = new StringBuilder("VIEW " + av.Name + "  (" + inst.Count + " family copies)\n");
                foreach (FamilyInstance fi in inst.OrderBy(x => x.Symbol.FamilyName))
                {
                    string loc = fi.Location is LocationPoint lp ? "at " + P(lp.Point) + Rot(lp) : "";
                    vs.Append("  #" + fi.Id + " " + fi.Symbol.FamilyName + " : " + fi.Symbol.Name + " " + loc + " mirrored=" + fi.Mirrored + " |");
                    foreach (Parameter ip in fi.Parameters)
                    {
                        if (ip.Definition == null || ip.IsReadOnly && ip.StorageType != StorageType.Double) continue;
                        if (ip.Definition is InternalDefinition idf && idf.BuiltInParameter != BuiltInParameter.INVALID) continue;
                        string v = ip.StorageType == StorageType.Double ? ip.AsValueString() : ip.StorageType == StorageType.Integer ? ip.AsInteger().ToString(CI) : ip.AsString();
                        vs.Append(" " + ip.Definition.Name + "=" + v);
                    }
                    vs.AppendLine();
                }
                foreach (Element e in new FilteredElementCollector(doc, av.Id).WhereElementIsNotElementType().ToElements().Where(e => !(e is FamilyInstance)))
                    vs.AppendLine("  other: " + e.GetType().Name + " " + e.Category?.Name + " \"" + e.Name + "\"");
                File.WriteAllText(Path.Combine(dir, "_view " + Safe(av.Name) + ".txt"), vs.ToString());
                fams = inst.Select(x => x.Symbol.Family).GroupBy(x => x.Id).Select(g => g.First()).Where(f => f.IsEditable && !f.IsInPlace).OrderBy(f => f.Name).ToList();
            }
            else
                fams = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                         .Where(f => f.IsEditable && !f.IsInPlace && Keys.Any(k => f.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0))
                         .OrderBy(f => f.Name).ToList();
            foreach (Family f in fams)
            {
                try { Dump(doc, f, dir, 0, done, log); }
                catch (Exception ex) { log.AppendLine(f.Name + ": " + ex.Message); }
            }
            File.WriteAllText(Path.Combine(dir, "_index.txt"), log.ToString());
            TaskDialog.Show("AB Bridges", "Study written to " + dir + "\n\n" + log);
            return Result.Succeeded;
        }

        // every 3D family of the project (not the deck profiles) and the copies placed, with their values
        private static Result Model(Document doc, string dir)
        {
            Directory.CreateDirectory(dir);
            var log = new StringBuilder();
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var used = new StringBuilder();
            foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                         .Where(x => x.Category?.CategoryType == CategoryType.Model && x.SuperComponent == null && x.Category.BuiltInCategory != BuiltInCategory.OST_DetailComponents)
                         .GroupBy(x => x.Symbol.FamilyName + " : " + x.Symbol.Name).OrderBy(x => x.Key))
            {
                used.AppendLine(g.Key + "   x" + g.Count() + "   " + g.First().Category.Name);
                foreach (FamilyInstance fi in g.Take(3))
                {
                    used.Append("    #" + fi.Id + (fi.Location is LocationPoint lp ? " at " + P(lp.Point) + Rot(lp) : "") + " |");
                    foreach (Parameter p in fi.Parameters)
                    {
                        if (p.Definition is InternalDefinition d && d.BuiltInParameter != BuiltInParameter.INVALID) continue;
                        used.Append(" " + p.Definition.Name + "=" + (p.StorageType == StorageType.Integer ? p.AsInteger().ToString(CI) : p.AsValueString() ?? p.AsString()));
                    }
                    used.AppendLine();
                }
            }
            File.WriteAllText(Path.Combine(dir, "_used.txt"), used.ToString());
            string[] skip = { "Box-", "Voided", "AB ", "AB-", "PAR-" };
            var fams = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                .Where(f => f.IsEditable && !f.IsInPlace && f.FamilyCategory?.CategoryType == CategoryType.Model && f.FamilyCategory.BuiltInCategory != BuiltInCategory.OST_DetailComponents
                            && !skip.Any(k => f.Name.StartsWith(k, StringComparison.OrdinalIgnoreCase))).OrderBy(f => f.Name).ToList();
            foreach (Family f in fams)
            {
                log.AppendLine("[" + f.FamilyCategory.Name + "]");
                try { Dump(doc, f, dir, 0, done, log); } catch (Exception ex) { log.AppendLine(f.Name + ": " + ex.Message); }
            }
            File.WriteAllText(Path.Combine(dir, "_index.txt"), log.ToString());
            TaskDialog.Show("AB Bridges", fams.Count + " families written to " + dir);
            return Result.Succeeded;
        }

        private static double M(double ft) => UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Meters);
        private static string P(XYZ p) => p == null ? "-" : string.Format(CI, "({0:0.####}, {1:0.####}, {2:0.####})", M(p.X), M(p.Y), M(p.Z));
        private static string V(XYZ p) => p == null ? "-" : string.Format(CI, "<{0:0.###}, {1:0.###}, {2:0.###}>", p.X, p.Y, p.Z);
        private static string Rot(LocationPoint lp) { try { return string.Format(CI, " rot={0:0.##}°", lp.Rotation * 180 / Math.PI); } catch { return ""; } }
        private static string Safe(string s) { foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s; }

        private static void Dump(Document host, Family fam, string dir, int depth, HashSet<string> done, StringBuilder log)
        {
            if (depth > 3 || !done.Add(fam.Name)) return;
            Document fd = host.EditFamily(fam);
            try
            {
                var sb = new StringBuilder();
                Family own = fd.OwnerFamily;
                sb.AppendLine("FAMILY " + fam.Name + (depth > 0 ? "   (nested, level " + depth + ")" : ""));
                sb.AppendLine("Category: " + own.FamilyCategory?.Name + "   Placement: " + own.FamilyPlacementType);
                foreach (Parameter p in own.Parameters)
                {
                    try { string v = p.AsValueString() ?? p.AsString() ?? (p.StorageType == StorageType.Integer ? p.AsInteger().ToString(CI) : ""); if (!string.IsNullOrEmpty(v)) sb.AppendLine("  family param " + p.Definition.Name + " = " + v); } catch { }
                }
                try { int n = AdaptiveComponentFamilyUtils.GetNumberOfAdaptivePoints(fam); if (n > 0) sb.AppendLine("Adaptive points: " + n); } catch { }

                FamilyManager fm = fd.FamilyManager;
                var types = fm.Types.Cast<FamilyType>().ToList();
                sb.AppendLine();
                sb.AppendLine("TYPES: " + string.Join(" | ", types.Select(t => t.Name)) + "   (current: " + fm.CurrentType?.Name + ")");
                sb.AppendLine();
                sb.AppendLine("PARAMETERS (name | instance/type | spec | group | formula | value per type | associated element params)");
                foreach (FamilyParameter p in fm.GetParameters().OrderBy(x => x.Definition.Name))
                {
                    string spec = "", grp = "";
                    try { ForgeTypeId s = p.Definition.GetDataType(); spec = s != null && !s.Empty() ? LabelUtils.GetLabelForSpec(s) : p.StorageType.ToString(); } catch { spec = p.StorageType.ToString(); }
                    try { grp = LabelUtils.GetLabelForGroup(p.Definition.GetGroupTypeId()); } catch { }
                    bool builtIn = p.Definition is InternalDefinition idf && idf.BuiltInParameter != BuiltInParameter.INVALID;
                    var vals = new List<string>();
                    foreach (FamilyType t in types)
                    {
                        string v = "?";
                        try
                        {
                            if (!t.HasValue(p)) v = "(none)";
                            else switch (p.StorageType)
                            {
                                case StorageType.Double:
                                    double d = t.AsDouble(p) ?? 0;
                                    ForgeTypeId s = p.Definition.GetDataType();
                                    v = s != null && s.Equals(SpecTypeId.Length) ? M(d).ToString("0.#####", CI) + " m"
                                      : s != null && s.Equals(SpecTypeId.Angle) ? (d * 180 / Math.PI).ToString("0.###", CI) + "°" : d.ToString("0.#####", CI);
                                    break;
                                case StorageType.Integer: v = (t.AsInteger(p) ?? 0).ToString(CI); break;
                                case StorageType.String: v = "\"" + t.AsString(p) + "\""; break;
                                case StorageType.ElementId: ElementId id = t.AsElementId(p); v = id == null ? "-" : (fd.GetElement(id)?.Name ?? id.ToString()); break;
                            }
                        }
                        catch { }
                        vals.Add(t.Name + "=" + v);
                    }
                    var assoc = new List<string>();
                    try { foreach (Parameter ap in p.AssociatedParameters) assoc.Add("#" + ap.Element.Id + "." + ap.Definition.Name); } catch { }
                    sb.AppendLine((builtIn ? "  [bi] " : "  ") + p.Definition.Name + " | " + (p.IsInstance ? "inst" : "type") + (p.IsShared ? " shared" : "") + (p.IsReporting ? " reporting" : "")
                        + " | " + spec + " | " + grp + " | " + (string.IsNullOrEmpty(p.Formula) ? "-" : "= " + p.Formula) + " | " + string.Join(", ", vals)
                        + (assoc.Count > 0 ? " | -> " + string.Join(", ", assoc) : ""));
                }

                sb.AppendLine();
                sb.AppendLine("ELEMENTS");
                foreach (Element e in new FilteredElementCollector(fd).WhereElementIsNotElementType().ToElements().OrderBy(x => x.GetType().Name))
                {
                    string line = Describe(fd, e);
                    if (line == null) continue;
                    sb.AppendLine(line);
                    foreach (Parameter ep in e.Parameters)
                    {
                        try
                        {
                            FamilyParameter fp = fm.GetAssociatedFamilyParameter(ep);
                            if (fp != null) sb.AppendLine("      param " + ep.Definition.Name + " <- " + fp.Definition.Name);
                        }
                        catch { }
                    }
                }

                sb.AppendLine();
                sb.AppendLine("FILLED REGION TYPES");
                foreach (FilledRegionType t in new FilteredElementCollector(fd).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>())
                {
                    string fp = "";
                    try { fp = (fd.GetElement(t.ForegroundPatternId) as FillPatternElement)?.Name ?? "-"; } catch { }
                    string c = "";
                    try { Color col = t.ForegroundPatternColor; c = col.Red + "," + col.Green + "," + col.Blue; } catch { }
                    sb.AppendLine("  #" + t.Id + " \"" + t.Name + "\" pattern=" + fp + " color=" + c + " masking=" + t.IsMasking + " lineWeight=" + t.LineWeight);
                }
                sb.AppendLine("LINE STYLES (subcategories of Lines / Detail Items)");
                foreach (BuiltInCategory bic in new[] { BuiltInCategory.OST_Lines, BuiltInCategory.OST_DetailComponents })
                {
                    Category cat = null;
                    try { cat = fd.Settings.Categories.get_Item(bic); } catch { }
                    if (cat == null) continue;
                    foreach (Category sc in cat.SubCategories)
                    {
                        string lw = "", col = "", pat = "";
                        try { lw = (sc.GetLineWeight(GraphicsStyleType.Projection) ?? 0).ToString(CI); } catch { }
                        try { col = sc.LineColor.Red + "," + sc.LineColor.Green + "," + sc.LineColor.Blue; } catch { }
                        try { pat = fd.GetElement(sc.GetLinePatternId(GraphicsStyleType.Projection))?.Name ?? "solid"; } catch { }
                        sb.AppendLine("  " + cat.Name + "/" + sc.Name + " weight=" + lw + " color=" + col + " pattern=" + pat);
                    }
                }
                File.WriteAllText(Path.Combine(dir, Safe(fam.Name) + ".txt"), sb.ToString());
                log.AppendLine(new string(' ', depth * 2) + fam.Name);

                foreach (Family nf in new FilteredElementCollector(fd).OfClass(typeof(Family)).Cast<Family>().Where(x => x.IsEditable && !x.IsInPlace).ToList())
                {
                    try { Dump(fd, nf, dir, depth + 1, done, log); } catch (Exception ex) { log.AppendLine("  " + nf.Name + ": " + ex.Message); }
                }
            }
            finally { fd.Close(false); }
        }

        private static string Crv(Curve c)
        {
            if (c == null) return "-";
            if (c is Line ln) return "Line " + P(ln.GetEndPoint(0)) + " -> " + P(ln.GetEndPoint(1));
            if (c is Arc a) return "Arc " + P(a.GetEndPoint(0)) + " -> " + P(a.GetEndPoint(1)) + " c" + P(a.Center) + string.Format(CI, " r={0:0.####}", M(a.Radius));
            return c.GetType().Name + " " + P(c.GetEndPoint(0)) + " -> " + P(c.GetEndPoint(1));
        }

        private static string Owner(Document fd, Element e)
        {
            try { return e.OwnerViewId != null && e.OwnerViewId != ElementId.InvalidElementId ? " view=" + fd.GetElement(e.OwnerViewId)?.Name : ""; } catch { return ""; }
        }

        private static string Sub(Element e)
        {
            try { Category c = e.Category; return c == null ? "" : " cat=" + (c.Parent != null ? c.Parent.Name + "/" : "") + c.Name; } catch { return ""; }
        }

        private static string Describe(Document fd, Element e)
        {
            string head = "  #" + e.Id + " " + e.GetType().Name;
            try
            {
                switch (e)
                {
                    case ReferencePlane rp:
                        string isRef = rp.get_Parameter(BuiltInParameter.ELEM_REFERENCE_NAME)?.AsValueString() ?? "";
                        return head + " \"" + rp.Name + "\" " + P(rp.BubbleEnd) + " -> " + P(rp.FreeEnd) + " n" + V(rp.Normal) + " isRef=" + isRef + Owner(fd, e);
                    case Dimension dm:
                        var refs = new List<string>();
                        try
                        {
                            foreach (Reference r in dm.References)
                            {
                                Element re = fd.GetElement(r);
                                refs.Add("#" + r.ElementId + (re is ReferencePlane rpl ? "\"" + rpl.Name + "\"" : re != null ? "(" + re.GetType().Name + ")" : ""));
                            }
                        }
                        catch { }
                        string val = "", lab = "", lk = "";
                        int ns = 0;
                        try { ns = dm.NumberOfSegments; } catch { }
                        if (ns > 1)
                        {
                            try { val = "segs=" + ns + " eq=" + dm.AreSegmentsEqual; } catch { val = "segs=" + ns; }
                            try { val += " [" + string.Join(" ", dm.Segments.Cast<DimensionSegment>().Select(g => (g.Value.HasValue ? M(g.Value.Value).ToString("0.####", CI) : "-") + (g.IsLocked ? "L" : ""))) + "]"; } catch { }
                        }
                        else
                        {
                            try { val = "value=" + (dm.Value.HasValue ? M(dm.Value.Value).ToString("0.####", CI) : "-"); } catch { }
                            try { lk = " locked=" + dm.IsLocked; } catch { }
                        }
                        try { lab = dm.FamilyLabel != null ? " LABEL=" + dm.FamilyLabel.Definition.Name : ""; } catch { }
                        string dl = "";
                        try { dl = dm.Curve is Line dln ? " dir" + V(dln.Direction) : ""; } catch { }
                        return head + " " + val + lab + lk + dl + " refs=[" + string.Join(", ", refs) + "]" + Owner(fd, e);
                    case CurveByPoints cbp:
                        return head + " " + Crv(cbp.GeometryCurve) + " isRefLine=" + cbp.IsReferenceLine;
                    case CurveElement ce:
                        string style = "";
                        try { style = (fd.GetElement(ce.LineStyle.Id) as GraphicsStyle)?.GraphicsStyleCategory?.Name ?? ""; } catch { }
                        return head + " style=" + style + " " + Crv(ce.GeometryCurve) + Owner(fd, e);
                    case FilledRegion fr:
                        var sbf = new StringBuilder(head + " type=" + fd.GetElement(fr.GetTypeId())?.Name + " masking=" + fr.IsMasking + Owner(fd, e));
                        int k = 0;
                        foreach (CurveLoop loop in fr.GetBoundaries())
                        {
                            sbf.Append("\n      loop" + (k++) + ": ");
                            sbf.Append(string.Join(" ", loop.Select(c => P(c.GetEndPoint(0)))));
                        }
                        return sbf.ToString();
                    case FamilyInstance fi:
                        string loc = fi.Location is LocationPoint lp ? "at " + P(lp.Point) + Rot(lp)
                                   : fi.Location is LocationCurve lc ? "on " + Crv(lc.Curve) : "";
                        return head + " " + fi.Symbol?.FamilyName + " : " + fi.Symbol?.Name + " " + loc + " mirrored=" + fi.Mirrored + Owner(fd, e);
                    case ReferencePoint pt:
                        string ad = "";
                        try { ad = AdaptiveComponentFamilyUtils.IsAdaptivePoint(fd, pt.Id) ? " ADAPTIVE#" + AdaptiveComponentFamilyUtils.GetPlacementNumber(fd, pt.Id) : ""; } catch { }
                        return head + " " + P(pt.Position) + ad + " name=" + pt.Name;
                    case Extrusion ex:
                        return head + Sub(e) + " solid=" + ex.IsSolid + string.Format(CI, " start={0:0.###} end={1:0.###}", M(ex.StartOffset), M(ex.EndOffset))
                               + " plane n" + V(ex.Sketch.SketchPlane.GetPlane().Normal) + " o" + P(ex.Sketch.SketchPlane.GetPlane().Origin) + Profile(ex.Sketch.Profile);
                    case Sweep sw:
                        string prof = "";
                        try { FamilySymbol ps = sw.ProfileSymbol?.Profile; prof = ps != null ? " profile=" + ps.FamilyName + " : " + ps.Name : Profile(sw.ProfileSketch?.Profile); } catch { }
                        try { prof += " path=" + Profile(sw.PathSketch?.Profile); } catch { }
                        return head + Sub(e) + " solid=" + sw.IsSolid + prof;
                    case Blend bl:
                        return head + Sub(e) + " solid=" + bl.IsSolid + " top=" + Profile(bl.TopProfile) + " bottom=" + Profile(bl.BottomProfile);
                    case Revolution rv:
                        return head + Sub(e) + " solid=" + rv.IsSolid + Profile(rv.Sketch.Profile);
                    case GenericForm gf:
                        return head + Sub(e) + " solid=" + gf.IsSolid + Box(e);
                    case BaseArray ba:
                        string al = "";
                        try { al = ba.Label != null ? " LABEL=" + ba.Label.Definition.Name : ""; } catch { }
                        string mem = "";
                        try { mem = " members=" + (ba is LinearArray la ? la.NumMembers.ToString(CI) : ""); } catch { }
                        string orig = "";
                        try { orig = " copies=[" + string.Join(",", ba.GetCopiedMemberIds().Select(x => "#" + x)) + "] originals=[" + string.Join(",", ba.GetOriginalMemberIds().Select(x => "#" + x)) + "]"; } catch { }
                        return head + al + mem + orig;
                    case Group gr:
                        return head + " \"" + gr.Name + "\" members=[" + string.Join(",", gr.GetMemberIds().Select(x => "#" + x)) + "]" + Box(e) + Owner(fd, e);
                    case TextElement te:
                        return head + " \"" + te.Text + "\"" + Owner(fd, e);
                    case Sketch _:
                    case SketchPlane _:
                        return null;
                    case View v:
                        return head + " \"" + v.Name + "\" " + v.ViewType + (v.IsTemplate ? " template" : "");
                    default:
                        if (e.Category == null) return null;
                        return head + Sub(e) + " \"" + e.Name + "\"" + Box(e) + Owner(fd, e);
                }
            }
            catch (Exception ex) { return head + " (error " + ex.Message + ")"; }
        }

        private static string Box(Element e)
        {
            try { BoundingBoxXYZ b = e.get_BoundingBox(null); return b == null ? "" : " box " + P(b.Min) + "-" + P(b.Max); } catch { return ""; }
        }

        private static string Profile(CurveArrArray arr)
        {
            if (arr == null) return "";
            var sb = new StringBuilder();
            int k = 0;
            foreach (CurveArray ca in arr)
            {
                sb.Append("\n      loop" + (k++) + ":");
                foreach (Curve c in ca) sb.Append("\n        " + Crv(c));
            }
            return sb.ToString();
        }
    }
}
