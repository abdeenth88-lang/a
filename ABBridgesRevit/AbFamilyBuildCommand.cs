// AB Bridges - "Build Families": builds the AB detail families by code (AbFamilyBuilder.cs) and saves them to
// Desktop\claude\Families\Details (Sub / Super for the next families). Built in Revit 2024 the files open in 2024 and 2025.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace ABBridgesRevit
{
    [Transaction(TransactionMode.Manual)]
    public class BuildFamiliesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var app = data.Application.Application;
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "claude", "Families");
            foreach (string s in new[] { "Sub", "Super", "Details" }) Directory.CreateDirectory(Path.Combine(root, s));
            var log = new StringBuilder();
            string tpl = AbFamilyBuilder.FindTemplate(app);
            if (tpl == null)
            {
                TaskDialog.Show("AB Bridges", "The family template \"Metric Detail Item.rft\" was not found (Revit family templates).");
                return Result.Failed;
            }
            log.AppendLine("Template: " + tpl);
            int ok = 0, n = 0;
            foreach (var b in AbFamilyBuilder.All)
            {
                n++;
                try { string f = AbFamilyBuilder.Build(app, tpl, Path.Combine(root, "Details"), b, log); log.AppendLine("SAVED " + f); ok++; }
                catch (Exception ex) { log.AppendLine(b.Name + ": FAILED " + ex); }
                log.AppendLine();
            }
            File.WriteAllText(Path.Combine(root, "_build log.txt"), log.ToString());
            TaskDialog.Show("AB Bridges", $"{ok} of {n} families saved (Revit {app.VersionNumber} files) to {root}\\Details.\n\nLog: {root}\\_build log.txt");
            return Result.Succeeded;
        }
    }

    public class AlwaysAvailable : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication a, CategorySet c) => true;
    }

    // loads the AB families the project does not have yet: from the add-in folder (Families\Details) or from
    // Desktop\claude\Families\Details. A file of a newer Revit is skipped.
    internal static class AbFamilyLoader
    {
        public static string EnsureLoaded(Document doc)
        {
            var dirs = new List<string>();
            try { dirs.Add(Path.Combine(Path.GetDirectoryName(typeof(AbFamilyLoader).Assembly.Location), "Families", "Details")); } catch { }
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "claude", "Families", "Details"));
            var have = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            var files = dirs.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "AB-*.rfa"))
                .GroupBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .Where(f => !have.Contains(Path.GetFileNameWithoutExtension(f))).ToList();
            if (files.Count == 0) return "";
            var loaded = new List<string>();
            using (var t = new Transaction(doc, "AB Bridges - load the AB families"))
            {
                t.Start();
                foreach (string f in files)
                {
                    try { if (doc.LoadFamily(f, out Family fam) && fam != null) loaded.Add(fam.Name); } catch { }
                }
                t.Commit();
            }
            return string.Join(", ", loaded);
        }
    }
}
