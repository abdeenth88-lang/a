// AB Bridges - the AB super structure profiles (AB-Box-1Vent ... 4Vent, AB-Corbel, AB-Outrigger, AB-Asphalt, AB-Barrier-Left
// and Right), saved to Desktop\claude\Families\Super. The boxes:
// They start from the project's Box-1Vent (same two adaptive points, category, inputs, line subcategories) but the shape is
// built again without locked dimensions - those are what breaks the original when the deck has a crossfall or a size changes:
//   - a level line for every depth (edge, cantilever root, slab, haunch, soffit): its two ends hang under the two adaptive points
//   - every corner is a point on its level line, at a length from the left or the right end given by a formula
//   - the inner webs of 2 / 3 / 4 vents share the clear width by a fraction of a line, so they need no length to be measured
// Nothing is solved, so nothing can be "not satisfied". Too small inputs (haunch 0, thin web...) are limited by the formulas.
// Check(): the new profile and the original are placed side by side in an empty adaptive family and compared.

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
    internal static class AbBoxFamily
    {
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        // the original families: each gets an AB one of the same name
        public static readonly string[] Kinds = { "Box-1Vent", "Box-2Vent", "Box-3Vent", "Box-4Vent", "Corbel", "Outrigger", "Asphalt", "Barrier-Left", "Barrier-Right" };
        private static string NameOf(string kind) => "AB-" + kind;
        private static int Vents(string kind) => kind.StartsWith("Box-") ? kind[4] - '0' : 0;
        // the boxes are all made from the 1 vent; the others from their own original
        private static string SourceOf(string kind) => Vents(kind) > 0 ? "Box-1Vent" : kind;

        public static Family Original(Document doc, string kind) => new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
            .FirstOrDefault(f => f.Name.Equals(kind, StringComparison.OrdinalIgnoreCase));

        // returns the file; throws when the family could not be made
        public static string Make(Document host, string kind, string dir, StringBuilder log)
        {
            string name = NameOf(kind);
            log.AppendLine("==== " + name);
            Family src = Original(host, SourceOf(kind)) ?? throw new InvalidOperationException("the family " + SourceOf(kind) + " is not in this project");
            Document d = host.EditFamily(src);
            try
            {
                using (var t = new Transaction(d, "AB box"))
                {
                    t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(new AbQuiet(log)));
                    t.Start();
                    new Rig(d, kind, log).Build();
                    if (t.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("the family was not accepted (see the lines above)");
                }
                string file = Path.Combine(dir, name + ".rfa");
                string tmpDir = Path.Combine(Path.GetTempPath(), "AB families"), tmp = Path.Combine(tmpDir, name + ".rfa");
                Directory.CreateDirectory(tmpDir);
                d.SaveAs(tmp, new SaveAsOptions { OverwriteExistingFile = true });
                d.Close(false);
                d = null;
                File.Copy(tmp, file, true);
                return file;
            }
            finally { try { d?.Close(false); } catch { } }
        }

        // ------------------------------------------------------------------------------------------------ the family
        private sealed class Rig
        {
            private readonly Document D;
            private readonly FamilyManager FM;
            private readonly int N;                                       // vents (0: not a box)
            private readonly string K;
            private readonly StringBuilder log;
            private ReferencePoint A1, A2;
            private readonly Dictionary<string, FamilyParameter> par = new Dictionary<string, FamilyParameter>();

            public Rig(Document d, string kind, StringBuilder log) { D = d; FM = d.FamilyManager; K = kind; N = Vents(kind); this.log = log; }

            private static string S(double v) => v.ToString("0.####", CI);

            public void Build()
            {
                var pts = new FilteredElementCollector(D).OfClass(typeof(ReferencePoint)).Cast<ReferencePoint>().ToList();
                A1 = pts.First(p => AdaptiveComponentFamilyUtils.IsAdaptivePoint(D, p.Id) && AdaptiveComponentFamilyUtils.GetPlacementNumber(D, p.Id) == 1);
                A2 = pts.First(p => AdaptiveComponentFamilyUtils.IsAdaptivePoint(D, p.Id) && AdaptiveComponentFamilyUtils.GetPlacementNumber(D, p.Id) == 2);
                foreach (var a in new[] { A1, A2 })
                    log.AppendLine("  point: " + AdaptiveComponentFamilyUtils.GetPointOrientationType(D, a.Id));

                // the line subcategories the deck builder reads (solid / void), taken from the lines of the original
                var cur = new FilteredElementCollector(D).OfClass(typeof(CurveElement)).OfType<CurveByPoints>().ToList();
                foreach (var g in cur.Where(c => !c.IsReferenceLine).GroupBy(c => Sty(c))) log.AppendLine("  lines: " + g.Key + " x" + g.Count());

                // everything of the original shape goes: lines, points and locked dimensions
                var keep = new HashSet<ElementId> { A1.Id, A2.Id };
                var gone = new FilteredElementCollector(D).OfClass(typeof(Dimension)).ToElementIds().ToList();
                gone.AddRange(cur.Select(c => c.Id));
                gone.AddRange(pts.Where(p => !keep.Contains(p.Id) && p.GetPointElementReference() != null).Select(p => p.Id));
                foreach (ElementId id in gone) try { if (D.GetElement(id) != null) D.Delete(id); } catch (Exception ex) { log.AppendLine("  delete: " + ex.Message); }
                D.Regenerate();
                if (!K.StartsWith("Barrier"))                                  // the barrier needs the direction of the section (its own points have it)
                  foreach (var a in new[] { A1, A2 })
                    AdaptiveComponentFamilyUtils.SetPointOrientationType(D, a.Id, AdaptivePointOrientationType.ToGlobalXYZ);
                D.Regenerate();

                if (N > 0) { Parameters(); Shape(); } else Simple();
            }

            // ---- corbel, outrigger, asphalt, barriers
            private void Simple()
            {
                string[] input = K == "Corbel" ? new[] { "Depth" } : K == "Outrigger" ? new[] { "Depth", "Left_Offset", "Right_Offset" }
                    : K == "Asphalt" ? new[] { "Asphalt Layer", "W1", "Skew_Angle" } : new[] { "Height", "h1", "h2", "W1", "W2", "W3", "Skew_Angle" };
                Inputs(new HashSet<string>(input));
                FamilyParameter yes = FM.AddParameter("Solid1", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, true);
                FM.Set(yes, 1); par["Solid1"] = yes;
                CurveByPoints road = Ref(A1, A2);

                if (K == "Corbel")
                {
                    Fx("z_Depth", "0 m - (" + Min5("Depth") + ")");
                    ReferencePoint a = Under(A1, "z_Depth"), b = Under(A2, "z_Depth");
                    Loop(A1, A2, b, a);
                }
                else if (K == "Asphalt")
                {
                    Fx("x_W1", "W1 / cos(Skew_Angle)");
                    Fx("z_Top", Min5("[Asphalt Layer]"));
                    CurveByPoints top = Level("z_Top");
                    Loop(On(road, "x_W1", true), On(road, "x_W1", false), On(top, "x_W1", false), On(top, "x_W1", true));
                }
                else if (K == "Outrigger")
                {
                    In("Top_h", 0.1); In("Gap", 0.001);                     // were fixed numbers: under the road line, above the deck soffit
                    Fx("z_Top", "0 m - Top_h");
                    Fx("z_Bottom", "if(Depth - Gap < Top_h + 0.05 m, 0 m - Top_h - 0.05 m, Gap - Depth)");
                    CurveByPoints top = Level("z_Top"), bot = Level("z_Bottom");
                    Loop(On(top, "Left_Offset", true), On(top, "Right_Offset", false), On(bot, "Right_Offset", false), On(bot, "Left_Offset", true));
                }
                else
                {
                    bool left = K == "Barrier-Left";
                    ReferencePoint a = left ? A1 : A2;                       // the outer edge
                    In("C", 0.025);                                          // the chamfer (was fixed)
                    Fx("c_C", "if(C > 0.45 * W3, 0.45 * W3, if(C < 0.005 m, 0.005 m, C))");
                    Fx("c_h1", Min5("h1")); Fx("c_h2", "if(h2 < c_h1 + 0.005 m, c_h1 + 0.005 m, h2)");
                    Fx("c_H", "if(Height < c_h2 + c_C + 0.005 m, c_h2 + c_C + 0.005 m, Height)");
                    Fx("z_HC", "c_H - c_C");
                    foreach (string w in new[] { "W1", "W2", "W3" }) Fx("x_" + w, w + " / cos(Skew_Angle)");
                    Fx("x_C", "c_C / cos(Skew_Angle)"); Fx("x_W3C", "(W3 - c_C) / cos(Skew_Angle)");
                    ReferencePoint t = Under(a, "z_HC"), u = Under(a, "c_H");
                    Loop(a, On(road, "x_W1", left), On(Level("c_h1"), "x_W1", left), On(Level("c_h2"), "x_W2", left),
                         Beside(t, "x_W3", left), Beside(u, "x_W3C", left), Beside(u, "x_C", left), t);
                }
            }

            private static string Min5(string p) => "if(" + p + " < 0.005 m, 0.005 m, " + p + ")";

            private void Loop(params ReferencePoint[] p) { for (int i = 0; i < p.Length; i++) Line("Solid1", p[i], p[(i + 1) % p.Length]); }

            // a point beside another one, level, towards the inside of the deck
            private ReferencePoint Beside(ReferencePoint h, string x, bool left)
            {
                D.Regenerate();
                ReferencePoint Put(string f)
                {
                    ReferencePoint q = D.FamilyCreate.NewReferencePoint(D.Application.Create.NewPointOnPlane(h.GetCoordinatePlaneReferenceYZ(), UV.Zero, UV.BasisU, Val(f)));
                    Bind(q, "Offset", f);
                    q.Visible = false;
                    D.Regenerate();
                    return q;
                }
                ReferencePoint p = Put(x);
                double dx = p.Position.X - h.Position.X;
                if (left ? dx < 0 : dx > 0) return p;                        // the deck is at -X of the left edge, at +X of the right one
                D.Delete(p.Id);
                string neg = "m_" + x;
                if (!par.ContainsKey(neg)) Fx(neg, "0 m - " + x);
                return Put(neg);
            }

            private static string Sty(CurveByPoints c) { try { return c.Subcategory?.Name ?? "-"; } catch { return "?"; } }

            // ---- inputs keep the names of the original (the Excel fills them by name)
            private void Parameters()
            {
                string[] input = { "Depth", "Lc", "Tts", "Tbs", "th", "tw", "Th_h", "Th_w", "Bh_h", "Bh_w", "Skew_Angle" };
                var stay = new HashSet<string>(input) { "Solid1" };
                for (int k = 1; k <= N; k++) stay.Add("Void" + k);
                Inputs(stay);

                double[] def = N == 1 || N == 4 ? new[] { 0.6, 0.55 } : new[] { 0.5, 0.45 };       // th, tw as in the project's families
                FM.Set(par["Lc"], AbFB.F(N == 1 ? 2.0 : 2.25)); FM.Set(par["th"], AbFB.F(def[0])); FM.Set(par["tw"], AbFB.F(def[1]));
                if (par["Solid1"] != null) FM.Set(par["Solid1"], 1);
                for (int k = 1; k <= N; k++) FM.Set(par["Void" + k], 1);

                // what was a fixed number inside the original
                In("Edge_h", 0.25); In("Cant_h", 0.4); In("R_Top", 0.6); In("R_Bottom", 0.4);
                In("Web_Slope", 4, SpecTypeId.Number);                          // 1 horizontal : 4 vertical
                Fx("No.Of Cells", S(N), SpecTypeId.Number);

                // helpers (a haunch of 0 would make a line of no length: 5 mm at least)
                string Sk(string p) => p + " / cos(Skew_Angle)";
                Fx("x_Lc", Sk("Lc")); Fx("x_th", Sk("th"));
                Fx("x_tw", Sk("tw"));
                Fx("x_twh", "x_tw * sqrt(1 + 1 / (Web_Slope ^ 2))");             // the sloped web measured along the slab
                Fx("x_Thw", Sk("(" + Min5("Th_w") + ")")); Fx("x_Bhw", Sk("(" + Min5("Bh_w") + ")"));
                // depths under the road line
                Fx("d_Top2", "Tts + " + Min5("Th_h"));
                Fx("d_Bot2", "Depth - Tbs"); Fx("d_Bot1", "d_Bot2 - " + Min5("Bh_h"));
                // the bottom corner, the inner face of the web
                Fx("x_Bottom", "x_Lc + (Depth - Cant_h) / Web_Slope");
                Fx("x_BottomWeb", "x_Bottom + x_twh");
                Fx("x_WebBot1", "x_Lc + (d_Bot1 - Cant_h) / Web_Slope + x_twh");
                Fx("x_WebBot2", "x_WebBot1 + x_Bhw");
                // the top of the void: th from the cantilever root, kept between the haunch and the bottom of the void
                Fx("x_WebMin", "x_Lc + x_twh + (d_Top2 + 0.01 m - Cant_h) / Web_Slope");
                Fx("x_WebMax", "x_Lc + x_twh + (d_Bot1 - 0.01 m - Cant_h) / Web_Slope");
                Fx("x_Web", "if(x_Lc + x_th < x_WebMin, x_WebMin, if(x_Lc + x_th > x_WebMax, x_WebMax, x_Lc + x_th))");
                Fx("x_Top1", "x_Web + x_Thw");
                Fx("d_Web", "Cant_h + (x_Web - x_Lc - x_twh) * Web_Slope");
                // fillets: tangent length and where the middle of the arc is between the corner and the chord
                Fx("a_Bottom", "90° + atan(1 / Web_Slope)", SpecTypeId.Angle);
                Fx("a_Top", "90° + atan(1 / Web_Slope) + atan((Cant_h - Edge_h) / x_Lc)", SpecTypeId.Angle);
                Fx("l_Web", "(Depth - Cant_h) * sqrt(1 + 1 / (Web_Slope ^ 2)) * 0.45");
                Fx("l_Top0", "R_Top / tan(a_Top / 2)"); Fx("l_Bottom0", "R_Bottom / tan(a_Bottom / 2)");
                Fx("l_Top", "if(l_Top0 > l_Web, l_Web, if(l_Top0 > 0.9 * x_Lc, 0.9 * x_Lc, l_Top0))");
                Fx("l_Bottom", "if(l_Bottom0 > l_Web, l_Web, l_Bottom0)");
                Fx("n_Top", "1 / (1 + sin(a_Top / 2))", SpecTypeId.Number); Fx("n_Bottom", "1 / (1 + sin(a_Bottom / 2))", SpecTypeId.Number);
                if (N > 1)
                {
                    // inner faces of the vents, from the other end: the line is one web longer than the clear width
                    Fx("x_WebO", "x_Web - x_tw"); Fx("x_Top1I", "x_Web + x_Thw"); Fx("x_Top1O", "x_Web - x_tw - x_Thw");
                    Fx("x_Bot2I", "x_Web + x_Bhw"); Fx("x_Bot2O", "x_Web - x_tw - x_Bhw");
                    for (int k = 1; k < N; k++) Fx("n_" + k, S(k) + " / " + S(N), SpecTypeId.Number);
                }
                foreach (string z in new[] { "Edge_h", "Cant_h", "Depth", "Tts", "d_Top2", "d_Web", "d_Bot1", "d_Bot2" }) Fx("z_" + z.Replace("d_", ""), "0 m - " + z);
            }

            // the inputs keep their names and values; every other parameter of the original goes
            private void Inputs(HashSet<string> stay)
            {
                if (FM.CurrentType == null) FM.CurrentType = FM.NewType(NameOf(K));
                var drop = FM.GetParameters().Where(p => !stay.Contains(p.Definition.Name) && p.Id.Value > 0 && !p.IsShared).ToList();
                foreach (var p in drop) try { if (p.IsDeterminedByFormula) FM.SetFormula(p, null); } catch { }
                foreach (var p in drop) try { FM.RemoveParameter(p); } catch (Exception ex) { log.AppendLine("  parameter " + p.Definition.Name + ": " + ex.Message); }
                foreach (string s in stay) par[s] = FM.get_Parameter(s) ?? throw new InvalidOperationException("no parameter " + s + " in the original");
            }

            private void In(string name, double v, ForgeTypeId spec = null)
            {
                FamilyParameter p = FM.AddParameter(name, GroupTypeId.Geometry, spec ?? SpecTypeId.Length, true);
                FM.Set(p, spec == null ? AbFB.F(v) : v);
                par[name] = p;
            }

            private void Fx(string name, string formula, ForgeTypeId spec = null)
            {
                try
                {
                    FamilyParameter p = FM.get_Parameter(name) ?? FM.AddParameter(name, GroupTypeId.Data, spec ?? SpecTypeId.Length, true);
                    FM.SetFormula(p, formula);
                    par[name] = p;
                }
                catch (Exception ex) { throw new InvalidOperationException(name + " = " + formula + ": " + ex.Message); }
            }

            // ---- points and lines
            private void Shape()
            {
                CurveByPoints edge = Level("z_Edge_h", out ReferencePoint e1, out ReferencePoint e2);
                Named(e1, "EdgeLeft"); Named(e2, "EdgeRight");
                CurveByPoints cant = Level("z_Cant_h"), bot = Level("z_Depth"), top1 = Level("z_Tts"), top2 = Level("z_Top2"), web = Level("z_Web"),
                              bot1 = Level("z_Bot1"), bot2 = Level("z_Bot2");

                var side = new (ReferencePoint edge, ReferencePoint a, ReferencePoint b, ReferencePoint c, ReferencePoint d)[2];
                for (int s = 0; s < 2; s++)
                {
                    bool l = s == 0;
                    string lr = l ? "Left" : "Right";
                    ReferencePoint cr = On(cant, "x_Lc", l), bc = On(bot, "x_Bottom", l), E = l ? e1 : e2;
                    Named(cr, "TopCant" + lr); Named(bc, "Bottom" + lr); Named(On(bot, "x_BottomWeb", l), "BottomWeb" + lr);
                    CurveByPoints soffit = Ref(cr, E), webUp = Ref(cr, bc), webDn = Ref(bc, cr);
                    // the fillets: tangent points from the corner, the middle of the arc on the line corner - middle of the chord
                    ReferencePoint a = On(soffit, "l_Top", true), b = On(webUp, "l_Top", true), m1 = Arc(cr, a, b, "n_Top");
                    ReferencePoint c = On(webDn, "l_Bottom", true), dd = On(bot, null, l, bc, "l_Bottom"), m2 = Arc(bc, c, dd, "n_Bottom");
                    Line("Solid1", l ? A1 : A2, E); Line("Solid1", E, a); Line("Solid1", a, m1, b); Line("Solid1", b, c); Line("Solid1", c, m2, dd);
                    side[s] = (E, a, b, c, dd);
                }
                Line("Solid1", side[0].d, side[1].d);
                Line("Solid1", A1, A2);

                for (int k = 1; k <= N; k++)
                {
                    string v = "Void" + k;
                    var L = Face(k, true); var R = Face(k, false);
                    Line(v, L.t1, R.t1);
                    Line(v, L.b2, R.b2);
                    foreach (var f in new[] { L, R })
                    {
                        Line(v, f.t1, f.t2);
                        if (f.w != null) { Line(v, f.t2, f.w); Line(v, f.w, f.b1); } else Line(v, f.t2, f.b1);
                        Line(v, f.b1, f.b2);
                    }
                }

                (ReferencePoint t1, ReferencePoint t2, ReferencePoint w, ReferencePoint b1, ReferencePoint b2) Face(int k, bool left)
                {
                    if (left ? k == 1 : k == N)                 // the outside web
                    {
                        ReferencePoint tw = On(top2, "x_Web", left);
                        Named(tw, "TopWeb" + (left ? "Left" : "Right"));
                        return (On(top1, "x_Top1", left), tw, On(web, "x_Web", left), On(bot1, "x_WebBot1", left), On(bot2, "x_WebBot2", left));
                    }
                    string f = "n_" + (left ? k - 1 : k);        // the inner web: the start of vent k is (k-1)/N, its end is k/N
                    ReferencePoint In(CurveByPoints lev, string near, string far) => Frac(Ref(On(lev, near, true), On(lev, far, false)), f);
                    ReferencePoint b1 = left ? In(bot1, "x_Web", "x_WebO") : In(bot1, "x_WebO", "x_Web");
                    Named(b1, "Web" + (left ? k - 1 : k) + (left ? "Right" : "Left"));
                    return left ? (In(top1, "x_Top1I", "x_Top1O"), In(top2, "x_Web", "x_WebO"), null, b1, In(bot2, "x_Bot2I", "x_Bot2O"))
                                : (In(top1, "x_Top1O", "x_Top1I"), In(top2, "x_WebO", "x_Web"), null, b1, In(bot2, "x_Bot2O", "x_Bot2I"));
                }
            }

            private void Named(ReferencePoint p, string n) { try { p.Name = n; } catch { } }

            private void Bind(Element e, string param, string fam)
            {
                Parameter p = e.LookupParameter(param) ?? throw new InvalidOperationException("a point has no \"" + param + "\": " +
                    string.Join(", ", e.Parameters.Cast<Parameter>().Select(x => x.Definition.Name)));
                FM.AssociateElementParameterToFamilyParameter(p, par[fam]);
            }

            private double Val(string f) => FM.CurrentType.AsDouble(par[f]) ?? 0;

            // the line at a depth under the two adaptive points
            private CurveByPoints Level(string z) => Level(z, out _, out _);
            private CurveByPoints Level(string z, out ReferencePoint a, out ReferencePoint b) { a = Under(A1, z); b = Under(A2, z); return Ref(a, b); }

            private ReferencePoint Under(ReferencePoint h, string z)
            {
                PointOnPlane pp = D.Application.Create.NewPointOnPlane(h.GetCoordinatePlaneReferenceXY(), UV.Zero, UV.BasisU, Val(z));
                ReferencePoint p = D.FamilyCreate.NewReferencePoint(pp);
                Bind(p, "Offset", z);
                p.Visible = false;
                return p;
            }

            private CurveByPoints Ref(params ReferencePoint[] p) { CurveByPoints c = New(p); c.IsReferenceLine = true; return c; }

            private CurveByPoints New(ReferencePoint[] p)
            {
                var a = new ReferencePointArray();
                foreach (var x in p) a.Append(x);
                return D.FamilyCreate.NewCurveByPoints(a);
            }

            // a point on a line, x from its beginning or its end
            private ReferencePoint On(CurveByPoints c, string x, bool fromStart)
            {
                D.Regenerate();
                var loc = new PointLocationOnCurve(PointOnCurveMeasurementType.SegmentLength, Val(x), fromStart ? PointOnCurveMeasureFrom.Beginning : PointOnCurveMeasureFrom.End);
                ReferencePoint p = D.FamilyCreate.NewReferencePoint(D.Application.Create.NewPointOnEdge(c.GeometryCurve.Reference, loc));
                Bind(p, "Segment Length", x);
                p.Visible = false;
                return p;
            }

            // on the soffit, inwards from the corner
            private ReferencePoint On(CurveByPoints soffit, string _, bool left, ReferencePoint corner, string x)
            {
                string f = "s_" + x;
                if (!par.ContainsKey(f)) Fx(f, "x_Bottom + " + x);
                return On(soffit, f, left);
            }

            private ReferencePoint Frac(CurveByPoints c, string f)
            {
                D.Regenerate();
                var loc = new PointLocationOnCurve(PointOnCurveMeasurementType.NormalizedCurveParameter, Val(f), PointOnCurveMeasureFrom.Beginning);
                ReferencePoint p = D.FamilyCreate.NewReferencePoint(D.Application.Create.NewPointOnEdge(c.GeometryCurve.Reference, loc));
                Bind(p, "Normalized Curve Parameter", f);
                p.Visible = false;
                return p;
            }

            private ReferencePoint Arc(ReferencePoint corner, ReferencePoint a, ReferencePoint b, string n)
            {
                if (!par.ContainsKey("n_Half")) Fx("n_Half", "0.5", SpecTypeId.Number);
                ReferencePoint mid = Frac(Ref(a, b), "n_Half");
                return Frac(Ref(corner, mid), n);
            }

            private void Line(string yes, params ReferencePoint[] p)
            {
                CurveByPoints c = p.Length == 3 ? (CurveByPoints)CurveByPointsUtils.CreateArcThroughPoints(D, p[0], p[2], p[1]) : New(p);
                c.IsReferenceLine = false;
                GraphicsStyle g = Style(yes);
                if (g != null) c.Subcategory = g;
                Bind(c, "Visible", yes);
            }

            private readonly Dictionary<string, GraphicsStyle> styles = new Dictionary<string, GraphicsStyle>();
            private GraphicsStyle Style(string yes)
            {
                if (styles.TryGetValue(yes, out GraphicsStyle g)) return g;
                Category cat = D.OwnerFamily.FamilyCategory;
                Category sub = cat.SubCategories.Cast<Category>().FirstOrDefault(c => c.Name.Equals(yes, StringComparison.OrdinalIgnoreCase));
                if (sub == null)
                {
                    try { sub = D.Settings.Categories.NewSubcategory(cat, yes); sub.LineColor = yes[0] == 'S' ? new Color(0, 0, 0) : new Color(0, 128, 192); }
                    catch (Exception ex) { log.AppendLine("  subcategory " + yes + ": " + ex.Message); }
                }
                g = sub?.GetGraphicsStyle(GraphicsStyleType.Projection);
                return styles[yes] = g;
            }
        }

        // ------------------------------------------------------------------------------------------------ the check
        // places the new profile and the original at the same two points, with the same values, and compares the corners
        public static void Check(Application app, Document host, string adaptiveTemplate, string kind, string file, string pics, StringBuilder log)
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "AB families");
            int n = Vents(kind);
            Family of = Original(host, kind);
            string oldFile = null;
            if (of != null)
            {
                Document od = host.EditFamily(of);
                try { oldFile = Path.Combine(tmpDir, of.Name + ".rfa"); od.SaveAs(oldFile, new SaveAsOptions { OverwriteExistingFile = true }); } finally { od.Close(false); }
            }
            Document d = app.NewFamilyDocument(adaptiveTemplate);
            try
            {
                FamilySymbol sNew, sOld = null;
                using (var t = new Transaction(d, "load"))
                {
                    t.Start();
                    d.LoadFamily(file, out Family f1); sNew = (FamilySymbol)d.GetElement(f1.GetFamilySymbolIds().First()); if (!sNew.IsActive) sNew.Activate();
                    if (oldFile != null && d.LoadFamily(oldFile, out Family f2)) { sOld = (FamilySymbol)d.GetElement(f2.GetFamilySymbolIds().First()); if (!sOld.IsActive) sOld.Activate(); }
                    t.Commit();
                }
                double W = n == 1 ? 16 : n == 2 ? 16 : n == 3 ? 18 : 24;
                var none = new (string, double)[0];
                var tests = new List<(string name, double w, double dz, double rot, (string p, double v)[] set)>
                {
                    ("as it is", 16, 0, 0, none), ("wide", W + 3, 0, 0, none), ("crossfall +5%", W, 0.05 * W, 0, none), ("crossfall -5%", W, -0.05 * W, 0, none),
                    ("turned 37 deg, crossfall 3%", W, 0.03 * W, 37, none), ("Depth 1.4", W, 0, 0, new[] { ("Depth", 1.4) }), ("Depth 3 + crossfall", W, 0.04 * W, 0, new[] { ("Depth", 3.0) }),
                    ("tw 0.8", W, 0, 0, new[] { ("tw", 0.8) }), ("tw 1.0 th 0.5 Tbs 0.5 (near the pier)", W, 0.03 * W, 0, new[] { ("tw", 1.0), ("th", 0.5), ("Tbs", 0.5) }),
                    ("Tts 0.35", W, 0, 0, new[] { ("Tts", 0.35) }), ("Lc 1.2", W, 0, 0, new[] { ("Lc", 1.2) }), ("Lc 3", W, 0, 0, new[] { ("Lc", 3.0) }),
                    ("skew 20", W, 0, 0, new[] { ("Skew_Angle", 20.0) }), ("no haunches", W, 0, 0, new[] { ("Th_w", 0.0), ("Th_h", 0.0), ("Bh_w", 0.0), ("Bh_h", 0.0) })
                };
                if (n == 0) tests = SimpleTests(kind);
                foreach (var ts in tests)
                {
                    var a = Place(d, sNew, ts.w, ts.dz, ts.rot, ts.set, n);
                    string line = "  " + ts.name + ": " + (a.err ?? (a.open == 0 ? "closed, " + a.loops + " loops" : "OPEN (" + a.open + " ends)") + ", sizes " + a.area);
                    if (sOld != null)
                    {
                        var b = Place(d, sOld, ts.w, ts.dz, ts.rot, ts.set, n);
                        if (b.err != null) line += "   | original: " + b.err;
                        else
                        {
                            double far = 0; XYZ at = null;
                            foreach (XYZ p in b.ends) { if (a.ends.Count == 0) break; double m = a.ends.Min(q => q.DistanceTo(p)); if (m > far) { far = m; at = p; } }
                            line += "   | original: " + (b.open == 0 ? "" : "OPEN (" + b.open + " ends), ") + "farthest corner " + S(AbFB.M(far) * 1000) + " mm" + (at != null && AbFB.M(far) > 0.002 ? " at " + S(AbFB.M(at.X)) + ", " + S(AbFB.M(at.Y)) + ", " + S(AbFB.M(at.Z)) : "")
                                 + (b.warn.Length > 0 ? " [" + b.warn + "]" : "");
                        }
                    }
                    if (a.warn.Length > 0) line += "   | WARNING: " + a.warn;
                    log.AppendLine(line);
                }
                Picture(d, sNew, kind, pics, log);
            }
            finally { d.Close(false); }

            string S(double v) => v.ToString("0.#", CI);
        }

        private static List<(string name, double w, double dz, double rot, (string p, double v)[] set)> SimpleTests(string kind)
        {
            var none = new (string, double)[0];
            var t = new List<(string name, double w, double dz, double rot, (string p, double v)[] set)>
            {
                ("as it is", 16, 0, 0, none), ("narrow", 10, 0, 0, none), ("crossfall +5%", 16, 0.8, 0, none), ("crossfall -5%", 16, -0.8, 0, none), ("turned 37 deg, crossfall 3%", 16, 0.48, 37, none),
                ("turned 200 deg, crossfall -4%", 16, -0.64, 200, none)
            };
            void Add(string n, params (string, double)[] set) { t.Add((n, 16, 0, 0, set)); t.Add((n + ", crossfall 5%", 16, 0.8, 0, set)); }
            if (kind == "Corbel") { Add("Depth 1", ("Depth", 1)); Add("Depth 0", ("Depth", 0)); }
            else if (kind == "Outrigger") { Add("Depth 1.5", ("Depth", 1.5)); Add("offsets 1 / 3", ("Left_Offset", 1), ("Right_Offset", 3)); Add("offsets 0", ("Left_Offset", 0), ("Right_Offset", 0)); }
            else if (kind == "Asphalt") { Add("0.1 thick", ("Asphalt Layer", 0.1)); Add("W1 0.6", ("W1", 0.6)); Add("skew 25", ("Skew_Angle", 25)); Add("W1 0", ("W1", 0)); }
            else { Add("Height 1.0", ("Height", 1.0)); Add("W1 0.5 W2 0.3 W3 0.2", ("W1", 0.5), ("W2", 0.3), ("W3", 0.2)); Add("h1 0.2 h2 0.45", ("h1", 0.2), ("h2", 0.45)); Add("skew 25", ("Skew_Angle", 25)); Add("W3 0.05", ("W3", 0.05)); }
            return t;
        }

        private sealed class Q : IFailuresPreprocessor
        {
            public readonly StringBuilder Warn = new StringBuilder();
            public bool Error;
            public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
            {
                foreach (FailureMessageAccessor f in a.GetFailureMessages())
                {
                    if (f.GetSeverity() == FailureSeverity.Warning) { Warn.Append(f.GetDescriptionText()).Append("; "); a.DeleteWarning(f); }
                    else { Error = true; Warn.Append("ERROR " + f.GetDescriptionText()).Append("; "); }
                }
                return Error ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
            }
        }

        private static FamilyInstance Put(Document d, FamilySymbol s, double w, double dz, double rot, (string p, double v)[] set)
        {
            FamilyInstance fi = AdaptiveComponentInstanceUtils.CreateAdaptiveComponentInstance(d, s);
            IList<ElementId> ids = AdaptiveComponentInstanceUtils.GetInstancePlacementPointElementRefIds(fi);
            double c = Math.Cos(rot * Math.PI / 180), sn = Math.Sin(rot * Math.PI / 180), h = AbFB.F(w / 2), z = AbFB.F(dz / 2);
            ((ReferencePoint)d.GetElement(ids[0])).Position = new XYZ(h * c, h * sn, z);
            ((ReferencePoint)d.GetElement(ids[1])).Position = new XYZ(-h * c, -h * sn, -z);
            foreach (var (p, v) in set) fi.LookupParameter(p)?.Set(p == "Skew_Angle" ? v * Math.PI / 180 : AbFB.F(v));
            return fi;
        }

        private static (string err, int open, int loops, string area, List<XYZ> ends, string warn) Place(Document d, FamilySymbol s, double w, double dz, double rot, (string p, double v)[] set, int n)
        {
            var ends = new List<XYZ>();
            var q = new Q();
            string err = null, size = "";
            int open = 0, loops = 0;
            using (var g = new TransactionGroup(d, "check"))
            {
                g.Start();
                try
                {
                    FamilyInstance fi;
                    using (var t = new Transaction(d, "check"))
                    {
                        t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(q).SetClearAfterRollback(true));
                        t.Start();
                        fi = Put(d, s, w, dz, rot, set);
                        if (t.Commit() != TransactionStatus.Committed) err = "BREAKS";
                    }
                    if (err == null)
                    {
                        var by = new Dictionary<string, List<Curve>>();
                        Curves(d, fi.get_Geometry(new Options { IncludeNonVisibleObjects = false }), by);
                        // the originals have no solid / void subcategories: all their lines together
                        bool any = by.Keys.Any(k => k.StartsWith("solid", StringComparison.OrdinalIgnoreCase));
                        foreach (var kv in by)
                        {
                            bool named = !any || kv.Key.StartsWith("solid", StringComparison.OrdinalIgnoreCase) || kv.Key.StartsWith("void", StringComparison.OrdinalIgnoreCase);
                            if (!named) continue;
                            loops++;
                            var e = kv.Value.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).ToList();
                            open += e.Count(p => e.Count(o => o.DistanceTo(p) < 0.003) != 2);
                            ends.AddRange(e);
                            var len = kv.Value.Sum(c => c.Length);
                            size += kv.Key + " " + AbFB.M(len).ToString("0.###", CI) + " m  ";
                        }
                        if (loops == 0) err = "no solid / void lines (" + string.Join(", ", by.Keys) + ")";
                    }
                }
                catch (Exception ex) { err = "BREAKS (" + ex.Message + ")"; }
                g.RollBack();
            }
            return (err == null ? null : err + (q.Warn.Length > 0 ? " " + q.Warn : ""), open, loops, size.Trim(), ends, err == null ? q.Warn.ToString() : "");
        }

        private static void Curves(Document d, GeometryElement ge, Dictionary<string, List<Curve>> by)
        {
            if (ge == null) return;
            foreach (GeometryObject o in ge)
            {
                if (o is GeometryInstance gi) { Curves(d, gi.GetInstanceGeometry(), by); continue; }
                if (!(o is Curve c) || !c.IsBound) continue;
                string n = (d.GetElement(o.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name ?? "-";
                if (!by.TryGetValue(n, out var l)) by[n] = l = new List<Curve>();
                l.Add(c);
            }
        }

        // a picture of the profile (level, and with a crossfall under it)
        private static void Picture(Document d, FamilySymbol s, string kind, string dir, StringBuilder log)
        {
            try
            {
                using (var g = new TransactionGroup(d, "picture"))
                {
                    g.Start();
                    View v = new FilteredElementCollector(d).OfClass(typeof(ViewSection)).Cast<View>().FirstOrDefault(x => x.Name == "Front");
                    if (v == null) { log.AppendLine("  picture: no Front view"); return; }
                    using (var t = new Transaction(d, "picture"))
                    {
                        t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(new Q()));
                        t.Start();
                        int n = Vents(kind);
                        double w = n == 4 ? 20 : n > 0 || kind == "Outrigger" ? 16 : kind.StartsWith("Barrier") ? 1.2 : 3;
                        double gap = n > 0 ? 4 : kind == "Outrigger" ? 4.5 : kind.StartsWith("Barrier") ? 1.8 : 0.8;
                        Put(d, s, w, 0, 0, new (string, double)[0]);
                        FamilyInstance b = Put(d, s, w, 0.05 * w, 0, new (string, double)[0]);
                        foreach (ElementId id in AdaptiveComponentInstanceUtils.GetInstancePlacementPointElementRefIds(b)) ElementTransformUtils.MoveElement(d, id, new XYZ(0, 0, -AbFB.F(gap)));
                        try { v.Scale = w < 10 ? 10 : 50; } catch { }
                        foreach (Category c in d.Settings.Categories) if (c.CategoryType != CategoryType.Model) try { v.SetCategoryHidden(c.Id, true); } catch { }
                        t.Commit();
                    }
                    Directory.CreateDirectory(dir);
                    var io = new ImageExportOptions
                    {
                        ExportRange = ExportRange.SetOfViews, FilePath = Path.Combine(dir, NameOf(kind)), ZoomType = ZoomFitType.FitToPage, PixelSize = 1600,
                        HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ImageResolution = ImageResolution.DPI_150
                    };
                    io.SetViewsAndSheets(new List<ElementId> { v.Id });
                    d.ExportImage(io);
                    g.RollBack();
                }
            }
            catch (Exception ex) { log.AppendLine("  picture: " + ex.Message); }
        }
    }
}
