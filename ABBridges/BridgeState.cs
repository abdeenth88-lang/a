// AB Bridges - everything set in the dialog for one bridge (Revit link), kept per bridge name on this computer:
// a saved bridge comes back with all its values, another bridge starts from the defaults (nothing of the last one stays).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;

namespace ABBridges
{
    internal static class BridgeState
    {
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        private static string PathOf(string name)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABBridges", "state");
            Directory.CreateDirectory(dir);
            string safe = string.Concat((name ?? "Bridge").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            return Path.Combine(dir, safe + ".txt");
        }

        private static string E(string s) => Uri.EscapeDataString(s ?? "");
        private static string U(string s) { try { return Uri.UnescapeDataString(s ?? ""); } catch { return s ?? ""; } }
        private static string N(double v) => double.IsNaN(v) ? "nan" : v.ToString("R", CI);
        private static double D(string s, double def) => s == "nan" ? double.NaN : double.TryParse(s, NumberStyles.Float, CI, out double v) ? v : def;
        private static string B(bool b) => b ? "1" : "0";

        // the values of a new bridge
        public static void Defaults()
        {
            BridgeSettings.NearDist = new List<double> { 2.70, 5.40 };
            BridgeSettings.Internal.Clear();
            BridgeSettings.InternalAll = true;
            BridgeSettings.DivExtra.Clear();
            BridgeSettings.Axis.Clear();
            BridgeSettings.DefaultDiaphragm = 1.50;
            BridgeSettings.CorbelStart = 0.50; BridgeSettings.CorbelEnd = 0.50; BridgeSettings.Spacing = 2.00;
            BridgeSettings.SkewTransition = 5;
            BridgeSettings.Cj.Clear();
            BridgeSettings.RoadDepth.Clear();
            BridgeSettings.StartStation = 0.0;
            BridgeSettings.ReverseAlignment = false;
        }

        public static void Save(string name)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("NEAR|" + string.Join(";", BridgeSettings.NearDist.Select(N)));
                sb.AppendLine(string.Join("|", "DEF", N(BridgeSettings.DefaultDiaphragm), N(BridgeSettings.CorbelStart), N(BridgeSettings.CorbelEnd),
                    N(BridgeSettings.Spacing), BridgeSettings.SkewTransition.ToString(CI), N(BridgeSettings.StartStation), B(BridgeSettings.ReverseAlignment),
                    B(BridgeSettings.InternalAll)));
                foreach (var kv in BridgeSettings.Axis)
                {
                    if (!BridgeSettings.Valid(kv.Key)) continue;
                    AxisParams p = kv.Value;
                    sb.AppendLine(string.Join("|", "AX", kv.Key.Handle.ToString(), E(p.Name), N(p.Diaphragm), N(p.BeforeD1), N(p.BeforeD2), N(p.AfterD1), N(p.AfterD2)));
                }
                foreach (var kv in BridgeSettings.Cj)
                {
                    CjSpan c = kv.Value;
                    sb.AppendLine(string.Join("|", "CJ", E(kv.Key), B(c.Enabled), N(c.AutoLength), c.UserLength.HasValue ? N(c.UserLength.Value) : "", N(c.Factor), N(c.Dist1), N(c.Dist2)));
                }
                foreach (var kv in BridgeSettings.Internal)
                    sb.AppendLine(string.Join("|", "ID", E(kv.Key), B(kv.Value.Enabled), kv.Value.Count.ToString(CI), N(kv.Value.Gap)));
                foreach (var kv in BridgeSettings.DivExtra) sb.AppendLine(string.Join("|", "DIV", E(kv.Key), kv.Value.ToString(CI)));
                foreach (var kv in BridgeSettings.RoadDepth) sb.AppendLine(string.Join("|", "RD", E(kv.Key), N(kv.Value)));
                File.WriteAllText(PathOf(name), sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        // false: nothing kept for this bridge (the defaults stay)
        public static bool Load(string name, Database db)
        {
            string path = PathOf(name);
            if (!File.Exists(path)) return false;
            try
            {
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string[] f = line.Split('|');
                    switch (f[0])
                    {
                        case "NEAR":
                            if (f.Length > 1) BridgeSettings.NearDist = f[1].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => D(x, 0)).ToList();
                            break;
                        case "DEF":
                            if (f.Length < 9) break;
                            BridgeSettings.DefaultDiaphragm = D(f[1], 1.5); BridgeSettings.CorbelStart = D(f[2], 0.5); BridgeSettings.CorbelEnd = D(f[3], 0.5);
                            BridgeSettings.Spacing = D(f[4], 2.0); int.TryParse(f[5], NumberStyles.Integer, CI, out int sk); BridgeSettings.SkewTransition = sk;
                            BridgeSettings.StartStation = D(f[6], 0); BridgeSettings.ReverseAlignment = f[7] == "1"; BridgeSettings.InternalAll = f[8] == "1";
                            break;
                        case "AX":
                            if (f.Length < 8) break;
                            try
                            {
                                if (db.TryGetObjectId(new Handle(Convert.ToInt64(f[1], 16)), out ObjectId id) && BridgeSettings.Valid(id))
                                    BridgeSettings.Axis[id] = new AxisParams { Name = U(f[2]) == "" ? null : U(f[2]), Diaphragm = D(f[3], double.NaN),
                                        BeforeD1 = D(f[4], 2.7), BeforeD2 = D(f[5], 2.7), AfterD1 = D(f[6], 2.7), AfterD2 = D(f[7], 2.7) };
                            }
                            catch { }
                            break;
                        case "CJ":
                            if (f.Length < 8) break;
                            CjSpan c = BridgeSettings.CjOf(U(f[1]));
                            c.Enabled = f[2] == "1"; c.AutoLength = D(f[3], double.NaN); c.UserLength = f[4] == "" ? (double?)null : D(f[4], 0);
                            c.Factor = D(f[5], 0.275); c.Dist1 = D(f[6], 1.0); c.Dist2 = D(f[7], 6.6);
                            break;
                        case "ID":
                            if (f.Length < 5) break;
                            IdSpan s = BridgeSettings.IdOf(U(f[1]));
                            s.Enabled = f[2] == "1"; int.TryParse(f[3], NumberStyles.Integer, CI, out int cn); s.Count = cn; s.Gap = D(f[4], 0.3);
                            break;
                        case "DIV":
                            if (f.Length >= 3 && int.TryParse(f[2], NumberStyles.Integer, CI, out int dv)) BridgeSettings.DivExtra[U(f[1])] = dv;
                            break;
                        case "RD":
                            if (f.Length >= 3) BridgeSettings.RoadDepth[U(f[1])] = D(f[2], 0);
                            break;
                    }
                }
                return true;
            }
            catch { return false; }
        }
    }
}
