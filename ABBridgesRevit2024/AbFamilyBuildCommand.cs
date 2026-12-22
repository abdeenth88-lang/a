// AB Bridges - "Build Families": makes the AB copies of the families in "Parsons Details" (AbFamilyCopy.cs) and saves them to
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
            string det = Path.Combine(root, "Details");
            Document doc = data.Application.ActiveUIDocument?.Document;
            List<Family> fams = doc == null || doc.IsFamilyDocument ? null : AbFamilyCopy.InView(doc);
            if (fams == null || fams.Count == 0)
            {
                TaskDialog.Show("AB Bridges", "Open the project that has the drafting view \"" + AbFamilyCopy.ViewName + "\" first: the AB families are made from the families placed in it.");
                return Result.Cancelled;
            }
            var log = new StringBuilder();
            AbFamilyCopy.RemoveRetired(det);
            int ok = 0, n = 0;
            foreach (Family fam in fams)
            {
                n++;
                try { log.AppendLine("SAVED " + AbFamilyCopy.Make(doc, fam, det, log)); ok++; }
                catch (Exception ex) { log.AppendLine(fam.Name + ": FAILED " + ex.Message); }
                log.AppendLine();
            }
            // the abutment is still the one built by code: made only when its file is not there yet
            string tpl = AbFamilyBuilder.FindTemplate(app);
            foreach (var b in AbFamilyBuilder.All.Where(x => tpl != null && !File.Exists(Path.Combine(det, x.Name + ".rfa"))))
            {
                n++;
                try { log.AppendLine("SAVED " + AbFamilyBuilder.Build(app, tpl, det, b, log)); ok++; }
                catch (Exception ex) { log.AppendLine(b.Name + ": FAILED " + ex.Message); }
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
        // only the families the GA profile uses (the folder has many more)
        private static readonly string[] Ga = { "AB-Bearing-Annotation", "AB-Pier SideView", "AB-PileCap Detail", "AB-Pile-Annotation", "AB-Abutment Detail" };

        public static string EnsureLoaded(Document doc)
        {
            var dirs = new List<string>();
            try { dirs.Add(Path.Combine(Path.GetDirectoryName(typeof(AbFamilyLoader).Assembly.Location), "Families", "Details")); } catch { }
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "claude", "Families", "Details"));
            var have = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            var files = dirs.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "AB-*.rfa"))
                .Where(f => Ga.Contains(Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase))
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
