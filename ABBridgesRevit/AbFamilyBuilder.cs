// AB Families - the families, built by code from "Metric Detail Item.rft".
// Every size is a reference plane: labelled dimensions (the parameters), locked dimensions (fixed sizes) and EQ
// dimensions place the planes, and every horizontal / vertical edge of every filled region is aligned (locked) to its
// plane - so the family flexes in Revit like a family made by hand. A sloped edge is aligned to
// an invisible line whose two ends are locked to the planes of its corners. Each family is flexed after it is built and the result is written
// to the log (Desktop\claude\Families\_build log.txt).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

namespace ABBridgesRevit
{
    internal sealed class AbFam
    {
        public string Name, Type;
        public Action<AbFB> Draw;
        public List<(string p, double v)> Flex = new List<(string, double)>();
    }

    internal static class AbFamilyBuilder
    {
        public static readonly List<AbFam> All = new List<AbFam> { Abutment() };

        public static string FindTemplate(Application app)
        {
            var roots = new List<string>();
            try { if (!string.IsNullOrEmpty(app.FamilyTemplatePath)) roots.Add(app.FamilyTemplatePath); } catch { }
            foreach (string v in new[] { "2025", "2024", "2023" }) roots.Add(@"C:\ProgramData\Autodesk\RVT " + v + @"\Family Templates");
            foreach (string r in roots.Where(Directory.Exists))
            {
                try
                {
                    string f = Directory.GetFiles(r, "*.rft", SearchOption.AllDirectories)
                        .FirstOrDefault(x => Path.GetFileName(x).Equals("Metric Detail Item.rft", StringComparison.OrdinalIgnoreCase));
                    if (f != null) return f;
                }
                catch { }
            }
            return null;
        }

        public static string Build(Application app, string tpl, string dir, AbFam f, StringBuilder log)
        {
            AbFB.Dir = dir;
            log.AppendLine("==== " + f.Name);
            Document d = app.NewFamilyDocument(tpl);
            try
            {
                var fb = new AbFB(d, log);
                using (var t = new Transaction(d, "build " + f.Name))
                {
                    var q = new AbQuiet(log);
                    t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(q));
                    t.Start();
                    fb.Init(f.Type);
                    f.Draw(fb);
                    TransactionStatus st = t.Commit();
                    log.AppendLine("commit: " + st);
                    if (st != TransactionStatus.Committed) throw new InvalidOperationException("the family could not be built (see the lines above)");
                }
                log.AppendLine("defaults: " + fb.Box());
                fb.FlexTest(f.Flex);
                try
                {
                    string pv = Path.Combine(dir, "_preview");
                    Directory.CreateDirectory(pv);
                    var io = new ImageExportOptions
                    {
                        ExportRange = ExportRange.SetOfViews, FilePath = Path.Combine(pv, f.Name), ZoomType = ZoomFitType.FitToPage,
                        PixelSize = 1400, HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ImageResolution = ImageResolution.DPI_150
                    };
                    io.SetViewsAndSheets(new List<ElementId> { fb.V.Id });
                    d.ExportImage(io);
                }
                catch (Exception ex) { log.AppendLine("preview: " + ex.Message); }
                string file = Path.Combine(dir, f.Name + ".rfa");
                d.SaveAs(file, new SaveAsOptions { OverwriteExistingFile = true });
                return file;
            }
            finally { try { d.Close(false); } catch { } }
        }

        // ------------------------------------------------------------------ AB-Abutment Detail
        // The section of the 3D abutment family (Abutment-Profile: sloped nib, sloped corbel) with the details of the GA
        // drawing: approach slab with its slope and bearing strip, 150 mm drain pipe, MSE wall (the AB-MSE-Annotation
        // family itself) with its straps. Origin: the top of the backwall at the nib face; the deck is on +x, the
        // approach slab on -x. Sizes named and set as in the 3D family.
        private static AbFam Abutment() => new AbFam
        {
            Name = "AB-Abutment Detail", Type = "AB-Abutment Detail",
            Draw = b =>
            {
                var Width = b.Len("Width", 2.85); var Depth = b.Len("Depth", 1.5); var HP = b.Len("Height_Profile", 2.3);
                var W1 = b.Len("W1", 0.65); var W2 = b.Len("W2", 0.25); var W3 = b.Len("W3", 0.35);
                var D1 = b.Len("D1", 0.3); var D2 = b.Len("D2", 0.4); var D3 = b.Len("D3", 0.5); var D4 = b.Len("D4", 0.35); var D5 = b.Len("D5", 0.7);
                var AL = b.Len("Approach Length", 6.0); var AT = b.Len("Approach Thikness", 0.35); var MH = b.Len("MSE_Height", 3.0);
                var AS = b.Num("Approach Slope", -0.05);
                var app = b.YesNo("Approach", true); var mse = b.YesNo("MSE Wall", true); var pipe = b.YesNo("Drain Pipe", true); var pc = b.YesNo("PC", false);
                // helpers with a formula: the corbel top falls 5 %, the end of the approach slab from a plane 3 m above
                var D3e = b.Len("D3_End", 0.5175); b.FM.SetFormula(D3e, "D3 + W3 * 0.05");
                var AE = b.Len("Approach_End", 3.78); b.FM.SetFormula(AE, "3 m + D3 - 0.02 m - Approach Length * Approach Slope");

                var x0 = b.CX; var y0 = b.CY;
                var xW2 = b.PX(-0.25); var xW1 = b.PX(-0.65); var xW3 = b.PX(-1.0); var xR = b.PX(2.2);
                var xA0 = b.PX(-0.67); var xA = b.PX(-6.67);
                var yD1 = b.PY(-0.3); var yD2 = b.PY(-0.4); var yD3 = b.PY(-0.5); var yD3e = b.PY(-0.5175); var yD4 = b.PY(-0.8675); var yD5 = b.PY(-1.2);
                var yH = b.PY(-2.3); var yB = b.PY(-3.8);
                b.DX(xW2, x0, W2); b.DX(xW1, x0, W1); b.DX(xW3, xW1, W3); b.DX(xW1, xR, Width);
                b.DY(y0, yD1, D1); b.DY(y0, yD2, D2); b.DY(y0, yD3, D3); b.DY(y0, yD3e, D3e); b.DY(yD3e, yD4, D4); b.DY(yD3, yD5, D5);
                b.DY(y0, yH, HP); b.DY(yH, yB, Depth);

                // the blinding (off: not on the GA drawing)
                var xBl = b.PX(-0.75); var xBr = b.PX(2.3); var yBb = b.PY(-3.9);
                b.DX(xBl, xW1, lk: true); b.DX(xR, xBr, lk: true); b.DY(yB, yBb, lk: true);
                b.Vis(b.Reg(b.Lean, (xBl, yB), (xBr, yB), (xBr, yBb), (xBl, yBb)), pc);

                // the abutment
                b.Reg(b.Concrete,
                    (xW1, y0), (x0, y0), (x0, yD1), (xW2, yD2), (xW2, yH), (xR, yH), (xR, yB), (xW1, yB),
                    (xW1, yD5), (xW3, yD4), (xW3, yD3e), (xW1, yD3));

                // the approach slab: 2 cm from the backwall and above the corbel, with the black strip between them
                var yAt0 = b.PY(-0.13); var yAb0 = b.PY(-0.48); var yUp = b.PY(3.0); var yAb1 = b.PY(-0.78); var yAt1 = b.PY(-0.43);
                b.DX(xA0, xW1, lk: true); b.DX(xA, xA0, AL);
                b.DY(yAb0, yD3, lk: true); b.DY(yAt0, yAb0, AT); b.DY(yUp, y0, lk: true); b.DY(yUp, yAb1, AE); b.DY(yAt1, yAb1, AT);
                b.Vis(b.Reg(b.Concrete, (xA, yAt1), (xA0, yAt0), (xA0, yAb0), (xA, yAb1)), app);
                b.Vis(b.Reg(b.Black, (xA0, yAt0), (xW1, yAt0), (xW1, yD3), (xA0, yD3)), app);

                // the MSE wall: its coping against the front face, its top at the seat
                var xM = b.PX(2.475); var yM = b.PY(-5.3);
                b.DX(xR, xM, lk: true); b.DY(yH, yM, MH);
                b.Nested("AB-MSE-Annotation", xM, yH, "L", MH, mse);
                // its straps, behind the panel
                var xS0 = b.PX(-1.15); var xS1 = b.PX(2.35);
                b.DX(xS1, xM, lk: true); b.DX(xS0, xS1, lk: true);
                foreach (double h in new[] { 0.22, 0.58, 1.24 })
                {
                    var ya = b.PY(-5.3 + h + 0.015); var yb = b.PY(-5.3 + h - 0.015);
                    b.DY(ya, yM, lk: true); b.DY(yb, yM, lk: true);
                    b.Vis(b.Reg(b.Black, (xS0, ya), (xS1, ya), (xS1, yb), (xS0, yb)), mse);
                }

                // the drain pipe: from the seat through the backwall foot, down its back and out through the wall
                var xP0 = b.PX(-0.05); var xPo = b.PX(-0.8); var xE = b.PX(0.6); var xO = b.PX(2.9);
                var yU = b.PY(-2.95); var yL = b.PY(-3.0); var yi = b.PY(-3.87); var yo = b.PY(-3.94); var yT = b.PY(-4.78); var yBt = b.PY(-4.93);
                b.DX(xW2, xP0, lk: true); b.DX(xPo, xW1, lk: true); b.DX(xW1, xE, lk: true); b.DX(xM, xO, lk: true);
                b.DY(yH, yU, lk: true); b.DY(yH, yL, lk: true); b.DY(yi, yM, lk: true); b.DY(yo, yM, lk: true); b.DY(yT, yM, lk: true); b.DY(yBt, yM, lk: true);
                b.Vis(b.Reg(b.White, (xW2, yH), (xP0, yH), (xW1, yL), (xW1, yi), (xE, yT), (xO, yT), (xO, yBt), (xE, yBt), (xPo, yo), (xPo, yU)), pipe);
            },
            Flex = { ("Height_Profile", 3.0), ("Height_Profile", 2.0), ("Depth", 2.0), ("Width", 3.5), ("W1", 0.8), ("W2", 0.3), ("W3", 0.5), ("D1", 0.35), ("D3", 0.6),
                     ("D4", 0.45), ("D5", 0.9), ("Approach Length", 8.0), ("Approach Thikness", 0.49), ("Approach Slope", 0.03), ("MSE_Height", 2.4), ("MSE_Height", 8.0) }
        };
    }

    // ---------------------------------------------------------------------------------------------- the helper
    internal sealed class AbFB
    {
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        public readonly Document D;
        public readonly FamilyManager FM;
        public readonly View V;
        private readonly StringBuilder log;
        public ReferencePlane CX, CY;
        public ElementId Concrete, Lean, Dark, Light, Shade, Steel, White, Black;
        public static string Dir;                                  // where the nested AB families are
        private ElementId hidden;
        private ElementId lineStyle;
        private int dimRow;

        public AbFB(Document d, StringBuilder log)
        {
            D = d; FM = d.FamilyManager; this.log = log;
            V = new FilteredElementCollector(d).OfClass(typeof(ViewPlan)).Cast<View>().First(x => !x.IsTemplate);
        }

        public static double F(double m) => UnitUtils.ConvertToInternalUnits(m, UnitTypeId.Meters);
        public static double M(double ft) => UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Meters);
        private static Reference R(ReferencePlane p) => p.GetReference() ?? new Reference(p);
        private static double X(ReferencePlane p) => p.GetPlane().Origin.X;
        private static double Y(ReferencePlane p) => p.GetPlane().Origin.Y;

        public void Init(string typeName)
        {
            FamilyType ft = FM.NewType(typeName);
            FM.CurrentType = ft;
            foreach (ReferencePlane rp in new FilteredElementCollector(D).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>())
            {
                XYZ n = rp.Normal;
                if (CX == null && Math.Abs(Math.Abs(n.X) - 1) < 1e-6 && Math.Abs(X(rp)) < 1e-6) CX = rp;
                if (CY == null && Math.Abs(Math.Abs(n.Y) - 1) < 1e-6 && Math.Abs(Y(rp)) < 1e-6) CY = rp;
            }
            if (CX == null) CX = PX(0);
            if (CY == null) CY = PY(0);
            Concrete = RType("AB-Concrete", 225); White = RType("AB-White", 255); Black = RType("AB-Black", 0); Lean = RType("AB-Lean", 225); Dark = RType("AB-Dark", 110);
            Light = RType("AB-Light", 238); Shade = RType("AB-Shade", 150); Steel = RType("AB-Steel", 80);
            try
            {
                ElementId s = D.OwnerFamily.FamilyCategory.GetGraphicsStyle(GraphicsStyleType.Projection)?.Id;
                if (s != null && FilledRegion.IsValidLineStyleIdForFilledRegion(D, s)) lineStyle = s;
                else
                {
                    Category lines = D.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                    foreach (Category sc in lines.SubCategories)
                        if (sc.Name == "Thin Lines" || sc.Name == "Medium Lines")
                        {
                            ElementId id = sc.GetGraphicsStyle(GraphicsStyleType.Projection).Id;
                            if (FilledRegion.IsValidLineStyleIdForFilledRegion(D, id)) { lineStyle = id; if (sc.Name == "Thin Lines") break; }
                        }
                }
            }
            catch (Exception ex) { log.AppendLine("line style: " + ex.Message); }
            try { hidden = new FilteredElementCollector(D).OfClass(typeof(GraphicsStyle)).FirstOrDefault(x => x.Name == "<Invisible lines>")?.Id; } catch { }
        }

        private ElementId RType(string name, byte g)
        {
            var all = new FilteredElementCollector(D).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().ToList();
            FilledRegionType t = all.FirstOrDefault(x => x.Name == name);
            if (t != null) return t.Id;
            t = (FilledRegionType)all.First().Duplicate(name);
            FillPatternElement solid = new FilteredElementCollector(D).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .FirstOrDefault(f => f.GetFillPattern().IsSolidFill);
            if (solid == null)
                solid = FillPatternElement.Create(D, new FillPattern("<Solid fill>", FillPatternTarget.Drafting, FillPatternHostOrientation.ToHost));
            t.ForegroundPatternId = solid.Id;
            t.ForegroundPatternColor = new Color(g, g, g);
            try { t.BackgroundPatternId = ElementId.InvalidElementId; } catch { }
            return t.Id;
        }

        // ---- parameters
        public FamilyParameter Len(string name, double m)
        {
            FamilyParameter p = FM.get_Parameter(name) ?? FM.AddParameter(name, GroupTypeId.Geometry, SpecTypeId.Length, true);
            FM.Set(p, F(m));
            return p;
        }
        public FamilyParameter Int(string name, int v, ForgeTypeId group = null)
        {
            FamilyParameter p = FM.get_Parameter(name) ?? FM.AddParameter(name, group ?? GroupTypeId.Geometry, SpecTypeId.Int.Integer, true);
            FM.Set(p, v);
            return p;
        }
        public FamilyParameter YesNo(string name, bool v)
        {
            FamilyParameter p = FM.get_Parameter(name) ?? FM.AddParameter(name, GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, true);
            FM.Set(p, v ? 1 : 0);
            return p;
        }

        public FamilyParameter Num(string name, double v)
        {
            FamilyParameter p = FM.get_Parameter(name) ?? FM.AddParameter(name, GroupTypeId.Geometry, SpecTypeId.Number, true);
            FM.Set(p, v);
            return p;
        }

        // ---- planes and dimensions
        public ReferencePlane PX(double xm) { var p = D.FamilyCreate.NewReferencePlane(new XYZ(F(xm), F(4), 0), new XYZ(F(xm), F(-12), 0), XYZ.BasisZ, V); D.Regenerate(); return p; }
        public ReferencePlane PY(double ym) { var p = D.FamilyCreate.NewReferencePlane(new XYZ(F(-8), F(ym), 0), new XYZ(F(8), F(ym), 0), XYZ.BasisZ, V); D.Regenerate(); return p; }

        public Dimension DX(ReferencePlane a, ReferencePlane b, FamilyParameter lab = null, bool lk = false)
        {
            var ra = new ReferenceArray(); ra.Append(R(a)); ra.Append(R(b));
            double y = F(3 + 0.25 * (dimRow++ % 12));
            Dimension d = D.FamilyCreate.NewDimension(V, Line.CreateBound(new XYZ(X(a), y, 0), new XYZ(X(b), y, 0)), ra);
            if (lab != null) d.FamilyLabel = lab; else if (lk) d.IsLocked = true;
            return d;
        }
        public Dimension DY(ReferencePlane a, ReferencePlane b, FamilyParameter lab = null, bool lk = false)
        {
            var ra = new ReferenceArray(); ra.Append(R(a)); ra.Append(R(b));
            double x = F(-9 - 0.25 * (dimRow++ % 12));
            Dimension d = D.FamilyCreate.NewDimension(V, Line.CreateBound(new XYZ(x, Y(a), 0), new XYZ(x, Y(b), 0)), ra);
            if (lab != null) d.FamilyLabel = lab; else if (lk) d.IsLocked = true;
            return d;
        }
        public void EQ(ReferencePlane a, ReferencePlane c, ReferencePlane b)
        {
            var ra = new ReferenceArray(); ra.Append(R(a)); ra.Append(R(c)); ra.Append(R(b));
            double y = F(2.5);
            Dimension d = D.FamilyCreate.NewDimension(V, Line.CreateBound(new XYZ(X(a), y, 0), new XYZ(X(b), y, 0)), ra);
            d.AreSegmentsEqual = true;
        }

        // ---- a filled region on plane corners; every straight edge locked to its plane
        public FilledRegion Reg(ElementId type, params (ReferencePlane x, ReferencePlane y)[] pts)
        {
            int n = pts.Length;
            var loop = new CurveLoop();
            for (int i = 0; i < n; i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % n];
                loop.Append(Line.CreateBound(new XYZ(X(a.x), Y(a.y), 0), new XYZ(X(b.x), Y(b.y), 0)));
            }
            FilledRegion fr = FilledRegion.Create(D, type, V.Id, new List<CurveLoop> { loop });
            try { if (lineStyle != null) fr.SetLineStyleId(lineStyle); } catch { }
            D.Regenerate();
            var edges = Edges(fr);
            int locked = 0;
            for (int i = 0; i < n; i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % n];
                ReferencePlane pl = ReferenceEquals(a.x, b.x) ? a.x : ReferenceEquals(a.y, b.y) ? a.y : null;
                if (pl == null) { Slant(fr, edges, a, b); continue; }
                XYZ p = new XYZ(X(a.x), Y(a.y), 0), q = new XYZ(X(b.x), Y(b.y), 0);
                Reference er = edges.FirstOrDefault(e => Same(e.c, p, q)).r;
                if (er == null) { log.AppendLine("  no edge for " + P(p) + "-" + P(q)); continue; }
                try { D.FamilyCreate.NewAlignment(V, R(pl), er); locked++; }
                catch (Exception ex) { log.AppendLine("  align " + P(p) + "-" + P(q) + ": " + ex.Message); }
            }
            log.AppendLine($"  region {n} corners, {locked} edges locked");
            return fr;
        }

        // a sloped edge: an invisible line whose two ends are locked to the planes of the corners, the edge locked to it
        private void Slant(FilledRegion fr, List<(Curve c, Reference r)> edges, (ReferencePlane x, ReferencePlane y) a, (ReferencePlane x, ReferencePlane y) b)
        {
            XYZ p = new XYZ(X(a.x), Y(a.y), 0), q = new XYZ(X(b.x), Y(b.y), 0);
            DetailCurve dc = D.FamilyCreate.NewDetailCurve(V, Line.CreateBound(p, q));
            if (hidden != null) try { dc.LineStyle = D.GetElement(hidden); } catch (Exception ex) { log.AppendLine("  invisible style: " + ex.Message); }
            D.Regenerate();
            int ends = 0;
            for (int k = 0; k < 2; k++)
            {
                XYZ at = dc.GeometryCurve.GetEndPoint(k);
                var pt = at.DistanceTo(p) < 1e-5 ? a : b;
                foreach (ReferencePlane pl in new[] { pt.x, pt.y })
                {
                    try { D.FamilyCreate.NewAlignment(V, R(pl), dc.GeometryCurve.GetEndPointReference(k)); ends++; }
                    catch (Exception ex) { log.AppendLine("  slope end " + P(at) + ": " + ex.Message); }
                }
            }
            Reference er = edges.FirstOrDefault(e => Same(e.c, p, q)).r;
            if (er == null) { log.AppendLine("  no sloped edge for " + P(p) + "-" + P(q)); return; }
            try { D.FamilyCreate.NewAlignment(V, dc.GeometryCurve.Reference, er); log.AppendLine($"  slope {P(p)}-{P(q)}: {ends} of 4 end locks, edge locked"); }
            catch (Exception ex) { log.AppendLine("  slope edge " + P(p) + "-" + P(q) + ": " + ex.Message); }
        }

        // another AB family inside this one, its two centre planes locked to planes, one length and its visibility driven from here
        public void Nested(string family, ReferencePlane x, ReferencePlane y, string len, FamilyParameter lenBy, FamilyParameter yesNo)
        {
            string file = Path.Combine(Dir ?? "", family + ".rfa");
            if (!File.Exists(file)) { log.AppendLine("  nested " + family + ": no file"); return; }
            if (!D.LoadFamily(file, out Family f) || f == null) { log.AppendLine("  nested " + family + ": not loaded"); return; }
            var s = (FamilySymbol)D.GetElement(f.GetFamilySymbolIds().First());
            if (!s.IsActive) s.Activate();
            FamilyInstance fi = D.FamilyCreate.NewFamilyInstance(new XYZ(X(x), Y(y), 0), s, V);
            D.Regenerate();
            foreach (var (t, pl) in new[] { (FamilyInstanceReferenceType.CenterLeftRight, x), (FamilyInstanceReferenceType.CenterFrontBack, y) })
            {
                Reference r = fi.GetReferences(t).FirstOrDefault();
                if (r == null) { log.AppendLine("  nested " + family + ": no " + t); continue; }
                try { D.FamilyCreate.NewAlignment(V, R(pl), r); } catch (Exception ex) { log.AppendLine("  nested " + family + " " + t + ": " + ex.Message); }
            }
            try { FM.AssociateElementParameterToFamilyParameter(fi.LookupParameter(len), lenBy); } catch (Exception ex) { log.AppendLine("  nested " + len + ": " + ex.Message); }
            Vis(fi, yesNo);
        }

        public void Vis(Element e, FamilyParameter yesNo)
        {
            try { FM.AssociateElementParameterToFamilyParameter(e.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM), yesNo); }
            catch (Exception ex) { log.AppendLine("  visible: " + ex.Message); }
        }

        private List<(Curve c, Reference r)> Edges(Element e)
        {
            var res = new List<(Curve, Reference)>();
            var opt = new Options { ComputeReferences = true, View = V, IncludeNonVisibleObjects = true };
            void Walk(GeometryElement ge)
            {
                if (ge == null) return;
                foreach (GeometryObject go in ge)
                {
                    if (go is Solid s) { foreach (Edge ed in s.Edges) if (ed.Reference != null) res.Add((ed.AsCurve(), ed.Reference)); }
                    else if (go is Curve c && c.Reference != null) res.Add((c, c.Reference));
                    else if (go is GeometryInstance gi) Walk(gi.GetInstanceGeometry());
                }
            }
            Walk(e.get_Geometry(opt));
            return res;
        }

        private static bool Same(Curve c, XYZ p, XYZ q)
        {
            if (!(c is Line)) return false;
            XYZ a = c.GetEndPoint(0), b = c.GetEndPoint(1);
            bool Eq(XYZ u, XYZ v) => Math.Abs(u.X - v.X) < 1e-5 && Math.Abs(u.Y - v.Y) < 1e-5;
            return (Eq(a, p) && Eq(b, q)) || (Eq(a, q) && Eq(b, p));
        }

        private static string P(XYZ p) => string.Format(CI, "({0:0.###},{1:0.###})", M(p.X), M(p.Y));

        public string Box()
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            int k = 0;
            foreach (FilledRegion fr in new FilteredElementCollector(D).OfClass(typeof(FilledRegion)).Cast<FilledRegion>())
            {
                BoundingBoxXYZ bb = fr.get_BoundingBox(V);
                if (bb == null) continue;
                k++;
                x0 = Math.Min(x0, bb.Min.X); y0 = Math.Min(y0, bb.Min.Y); x1 = Math.Max(x1, bb.Max.X); y1 = Math.Max(y1, bb.Max.Y);
            }
            return k == 0 ? "no regions" : string.Format(CI, "{0} regions, x {1:0.###}..{2:0.###}  y {3:0.###}..{4:0.###}", k, M(x0), M(x1), M(y0), M(y1));
        }

        // the corners of the two concrete regions, to check the slopes
        private string Corners()
        {
            var sb = new StringBuilder();
            foreach (FilledRegion fr in new FilteredElementCollector(D).OfClass(typeof(FilledRegion)).Cast<FilledRegion>().Where(x => x.GetTypeId() == Concrete || x.GetTypeId() == White))
                sb.Append("\n      ").Append(string.Join(" ", fr.GetBoundaries()[0].Select(c => P(c.GetEndPoint(0)))));
            return sb.ToString();
        }

        public void FlexTest(List<(string p, double v)> tests)
        {
            foreach (var (name, val) in tests)
            {
                FamilyParameter p = FM.get_Parameter(name);
                if (p == null) { log.AppendLine("flex " + name + ": no parameter"); continue; }
                using (var t = new Transaction(D, "flex"))
                {
                    var q = new AbQuiet(log);
                    t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(q));
                    t.Start();
                    string res;
                    try { FM.Set(p, p.Definition.GetDataType().Equals(SpecTypeId.Length) ? F(val) : val); D.Regenerate(); res = Box() + Corners(); }
                    catch (Exception ex) { res = "FAIL " + ex.Message; }
                    t.RollBack();
                    log.AppendLine(string.Format(CI, "flex {0} = {1}: {2}", name, val, res));
                }
            }
        }
    }

    internal sealed class AbQuiet : IFailuresPreprocessor
    {
        private readonly StringBuilder log;
        public AbQuiet(StringBuilder log) { this.log = log; }
        public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
        {
            bool error = false;
            foreach (FailureMessageAccessor f in a.GetFailureMessages())
            {
                if (f.GetSeverity() == FailureSeverity.Warning) { a.DeleteWarning(f); continue; }
                error = true;
                log.AppendLine("    " + f.GetSeverity() + ": " + f.GetDescriptionText());
            }
            if (error) return FailureProcessingResult.ProceedWithRollBack;      // no question on the screen: undone and logged
            return FailureProcessingResult.Continue;
        }
    }
}
