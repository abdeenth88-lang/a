// AB Bridges for Civil 3D - AB Insight: every command used on each drawing (ended / cancelled / failed), open / save /
// close. See InsightCore.cs (kept 6 months on this computer, About > Settings > AB Insight).

using System;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace ABBridges
{
    internal static class CivilInsight
    {
        public static void Hook()
        {
            try
            {
                Insight.Program = "Civil";
                DocumentCollection dm = AcApp.DocumentManager;
                foreach (Document d in dm) Attach(d);
                dm.DocumentCreated += (s, e) => { Attach(e.Document); Log(e.Document, "open", ""); };
                dm.DocumentToBeDestroyed += (s, e) => { Log(e.Document, "close", ""); Insight.Flush(); };
                AcApp.QuitWillStart += (s, e) => Insight.Flush();
            }
            catch { }
        }

        private static void Attach(Document d)
        {
            if (d == null) return;
            try
            {
                d.CommandEnded += (s, e) => Log(d, "cmd", e.GlobalCommandName, "ended");
                d.CommandCancelled += (s, e) => Log(d, "cmd", e.GlobalCommandName, "cancelled");
                d.CommandFailed += (s, e) => Log(d, "cmd", e.GlobalCommandName, "failed");
                d.Database.SaveComplete += (s, e) => Log(d, "save", "");
            }
            catch { }
        }

        private static void Log(Document d, string kind, string name, string detail = "")
        {
            try
            {
                if (d == null) return;
                string path = d.Name ?? "";
                if (string.IsNullOrEmpty(name) && kind == "cmd") return;
                Insight.Log(Path.GetFileNameWithoutExtension(path), path, kind, name ?? "", detail);
            }
            catch { }
        }
    }
}
