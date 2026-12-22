// AB Bridges - the families every new bridge starts with: box 1 vent, corbel, outrigger, asphalt, right and left barrier.
// They are loaded into the project from Families\Super (next to the add-in, or Desktop\claude\Families\Super) when they are not
// there yet, and "Read Family Parameters" / the page Parameters of Civil 3D Setup open with them already chosen.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;

namespace ABBridgesRevit
{
    internal static class AbDefaults
    {
        // Family 1, 2, 3 ... of a new bridge
        private static readonly string[] Order = { "Box-1Vent", "Corbel", "Outrigger", "Asphalt", "Barrier-Right", "Barrier-Left" };

        private static HashSet<string> Names(Document doc) =>
            new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Select(f => f.Name), StringComparer.OrdinalIgnoreCase);

        // the AB family; the project's own one when the AB file is not there
        public static List<string> Families(Document doc)
        {
            var have = Names(doc);
            return Order.Select(n => have.Contains("AB-" + n) ? "AB-" + n : have.Contains(n) ? n : null).Where(n => n != null).ToList();
        }

        // loads the AB super structure families the project does not have (a file of a newer Revit is skipped)
        public static void Load(Document doc)
        {
            if (doc == null || doc.IsFamilyDocument && !doc.OwnerFamily.IsConceptualMassFamily && !AdaptiveComponentFamilyUtils.IsAdaptiveComponentFamily(doc.OwnerFamily)) return;
            var dirs = new List<string>();
            try { dirs.Add(Path.Combine(Path.GetDirectoryName(typeof(AbDefaults).Assembly.Location), "Families", "Super")); } catch { }
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "claude", "Families", "Super"));
            var have = Names(doc);
            var files = dirs.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "AB-*.rfa"))
                .GroupBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .Where(f => !have.Contains(Path.GetFileNameWithoutExtension(f)) && !System.Text.RegularExpressions.Regex.IsMatch(f, @"\.\d{4}\.rfa$")).ToList();
            if (files.Count == 0) return;
            using (var t = new Transaction(doc, "AB Bridges - load the AB families"))
            {
                t.Start();
                foreach (string f in files) try { doc.LoadFamily(f); } catch { }
                t.Commit();
            }
        }

        // the Type above a family in the sheet Parameters, when the Excel does not say
        public static string Kind(string family) =>
            family.IndexOf("corbel", StringComparison.OrdinalIgnoreCase) >= 0 ? "Corbel" :
            family.IndexOf("outrigger", StringComparison.OrdinalIgnoreCase) >= 0 ? "Outrigger" : "Deck";
    }
}
