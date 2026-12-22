// AB EXPORT for Revit - one button "Export": one window with the pages PDF, DWG, DGN, IFC (sheets of every open project + files -> one delivery).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Color = System.Drawing.Color;

namespace ABExportRevit
{
    public class App : IExternalApplication
    {
        private const string Tab = "AB EXPORT";

        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                try { app.CreateRibbonTab(Tab); } catch { }
                // the logo: About + Settings (only the AB EXPORT tab; inside AB Bridges its own logo does it)
                RibbonPanel about = app.GetRibbonPanels(Tab).FirstOrDefault(p => p.Name == "AB EXPORT") ?? app.CreateRibbonPanel(Tab, "AB EXPORT");
                if (about.GetItems().Count == 0)
                    about.AddItem(new PushButtonData("ABE_About", "About", Assembly.GetExecutingAssembly().Location, typeof(AboutExportCommand).FullName)
                    {
                        ToolTip = "AB EXPORT - created by " + Brand.Author + " (" + Brand.Email + "). Settings: Dark / Light for every AB EXPORT window.",
                        LargeImage = ExportRibbon.Picture(Brand.Logo(32)), Image = ExportRibbon.Picture(Brand.Logo(16))
                    });
                RibbonPanel panel = app.GetRibbonPanels(Tab).FirstOrDefault(p => p.Name == "Export") ?? app.CreateRibbonPanel(Tab, "Export");
                ExportRibbon.Add(panel);
            }
            catch { }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;
    }

    // the Export button: the AB EXPORT tab, and the Export panel of AB Bridges
    public static class ExportRibbon
    {
        public static void Add(RibbonPanel panel)
        {
            string asm = Assembly.GetExecutingAssembly().Location;
            panel.AddItem(new PushButtonData("ABE_Export", "Export", asm, typeof(ExportCommand).FullName)
            {
                ToolTip = "One window with a page for each kind: PDF, DWG, DGN and IFC. Sheets (3D views for IFC) of every open project and files from this computer, in the order you set; every page exports on its own.",
                LargeImage = Icon(32), Image = Icon(16)
            });
        }

        // a picture (the logo) for the ribbon
        internal static BitmapSource Picture(Bitmap bmp)
        {
            if (bmp == null) return null;
            using (bmp)
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                ms.Position = 0;
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.EndInit();
                bi.Freeze();
                return bi;
            }
        }

        // a small drawn icon: a page with an arrow going out of it
        private static BitmapSource Icon(int size)
        {
            var bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float s = size / 32f;
                using (var b = new SolidBrush(Color.FromArgb(31, 58, 95))) g.FillRectangle(b, 4 * s, 2 * s, 19 * s, 28 * s);
                using (var b = new SolidBrush(Color.White)) { g.FillRectangle(b, 7 * s, 6 * s, 13 * s, 2 * s); g.FillRectangle(b, 7 * s, 10 * s, 13 * s, 2 * s); g.FillRectangle(b, 7 * s, 25 * s, 9 * s, 2 * s); }
                using (var b = new SolidBrush(Color.FromArgb(232, 119, 34)))
                    g.FillPolygon(b, new[] { new PointF(10 * s, 15 * s), new PointF(20 * s, 15 * s), new PointF(20 * s, 11 * s), new PointF(31 * s, 18 * s), new PointF(20 * s, 25 * s), new PointF(20 * s, 21 * s), new PointF(10 * s, 21 * s) });
            }
            return Picture(bmp);
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class AboutExportCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            using (var f = new AboutForm()) f.ShowDialog();
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class ExportCommand : IExternalCommand
    {
        // a free window: minimize it and work in Revit; pressing the button again brings it back
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                ExportForm cur = ExportForm.Current;
                // a window left from a failed start is thrown away
                if (cur != null && (cur.IsDisposed || !cur.Visible && cur.WindowState != System.Windows.Forms.FormWindowState.Minimized))
                {
                    try { cur.Dispose(); } catch { }
                    ExportForm.Current = cur = null;
                }
                if (cur != null)
                {
                    if (cur.WindowState == System.Windows.Forms.FormWindowState.Minimized) cur.WindowState = System.Windows.Forms.FormWindowState.Normal;
                    cur.Activate();
                    return Result.Succeeded;
                }
                var f = new ExportForm(data.Application);
                f.Show();
                ExportForm.Current = f;
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                ExportForm.Current = null;
                // the whole error (where it happened) so it can be fixed
                System.Windows.Forms.MessageBox.Show(ex.ToString(), "AB Bridges - Export could not open");
                return Result.Cancelled;
            }
        }
    }

    // runs work in Revit's context for the free window (Revit allows its API only from such an event)
    internal sealed class Runner : IExternalEventHandler
    {
        private readonly Queue<Action<UIApplication>> _jobs = new Queue<Action<UIApplication>>();
        private readonly ExternalEvent _ev;
        public Runner() { _ev = ExternalEvent.Create(this); }
        public void Run(Action<UIApplication> job) { _jobs.Enqueue(job); _ev.Raise(); }
        public void Execute(UIApplication app)
        {
            while (_jobs.Count > 0)
            {
                var j = _jobs.Dequeue();
                try { j(app); } catch (Exception ex) { System.Windows.Forms.MessageBox.Show("AB EXPORT: " + ex.Message, "AB EXPORT"); }
            }
        }
        public string GetName() => "AB EXPORT";
    }
}
