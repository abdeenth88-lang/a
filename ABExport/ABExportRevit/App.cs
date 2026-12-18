// AB EXPORT for Revit - ribbon tab "AB EXPORT", one panel: PDF Print, Export CAD, Export DGN, Export IFC (sheets of every open project + files -> one delivery).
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

    // the four buttons: the AB EXPORT tab, and the Export panel of AB Bridges
    public static class ExportRibbon
    {
        public static void Add(RibbonPanel panel)
        {
            string asm = Assembly.GetExecutingAssembly().Location;
            panel.AddItem(new PushButtonData("ABE_PdfPrint", "PDF\nPrint", asm, typeof(PdfPrintCommand).FullName)
            {
                ToolTip = "Sheets of every open project and PDF files from this computer, in the order you set, printed to one PDF (and/or one PDF per sheet).",
                LargeImage = Icon(32, "PDF", Color.FromArgb(232, 119, 34)), Image = Icon(16, "PDF", Color.FromArgb(232, 119, 34))
            });
            panel.AddItem(new PushButtonData("ABE_ExportCad", "Export\nCAD", asm, typeof(ExportCadCommand).FullName)
            {
                ToolTip = "Sheets of every open project to DWG files (one file for each sheet, named by its bookmark), with the DWG export setups saved in Revit; DWG files from this computer are copied with them.",
                LargeImage = Icon(32, "DWG", Color.FromArgb(46, 125, 190)), Image = Icon(16, "DWG", Color.FromArgb(46, 125, 190))
            });
            panel.AddItem(new PushButtonData("ABE_ExportDgn", "Export\nDGN", asm, typeof(ExportDgnCommand).FullName)
            {
                ToolTip = "Sheets of every open project to DGN files (one file for each sheet, named by its bookmark), with the DGN export setups saved in Revit; DGN files from this computer are copied with them.",
                LargeImage = Icon(32, "DGN", Color.FromArgb(46, 150, 90)), Image = Icon(16, "DGN", Color.FromArgb(46, 150, 90))
            });
            panel.AddItem(new PushButtonData("ABE_ExportIfc", "Export\nIFC", asm, typeof(ExportIfcCommand).FullName)
            {
                ToolTip = "3D views of every open project to IFC files (one file for each view, named by the project or by what you type), in the IFC version you choose; IFC files from this computer are copied with them.",
                LargeImage = Icon(32, "IFC", Color.FromArgb(124, 82, 180)), Image = Icon(16, "IFC", Color.FromArgb(124, 82, 180))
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

        // a small drawn icon: a page with "PDF" / "DWG"
        private static BitmapSource Icon(int size, string label, Color band)
        {
            using (var bmp = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    float s = size / 32f;
                    using (var b = new SolidBrush(Color.FromArgb(31, 58, 95))) g.FillRectangle(b, 6 * s, 2 * s, 20 * s, 28 * s);
                    using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, 9 * s, 6 * s, 14 * s, 2 * s);
                    using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, 9 * s, 10 * s, 14 * s, 2 * s);
                    using (var b = new SolidBrush(band)) g.FillRectangle(b, 3 * s, 16 * s, 26 * s, 11 * s);
                    if (size >= 24)
                        using (var f = new Font("Segoe UI", 7.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (var b = new SolidBrush(Color.White))
                            g.DrawString(label, f, b, 5 * s, 16.5f * s);
                }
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
    public class PdfPrintCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements) => Opener.Open(data, ExportMode.Pdf);
    }

    [Transaction(TransactionMode.Manual)]
    public class ExportCadCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements) => Opener.Open(data, ExportMode.Cad);
    }

    [Transaction(TransactionMode.Manual)]
    public class ExportDgnCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements) => Opener.Open(data, ExportMode.Dgn);
    }

    [Transaction(TransactionMode.Manual)]
    public class ExportIfcCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements) => Opener.Open(data, ExportMode.Ifc);
    }

    internal static class Opener
    {
        // a free window: minimize it and work in Revit; pressing the button again brings it back (one window of each kind)
        public static Result Open(ExternalCommandData data, ExportMode mode)
        {
            int k = (int)mode;
            try
            {
                PrintForm cur = PrintForm.Open[k];
                // a window left from a failed start is thrown away
                if (cur != null && (cur.IsDisposed || !cur.Visible && cur.WindowState != System.Windows.Forms.FormWindowState.Minimized))
                {
                    try { cur.Dispose(); } catch { }
                    PrintForm.Open[k] = cur = null;
                }
                if (cur != null)
                {
                    if (cur.WindowState == System.Windows.Forms.FormWindowState.Minimized) cur.WindowState = System.Windows.Forms.FormWindowState.Normal;
                    cur.Activate();
                    return Result.Succeeded;
                }
                var f = new PrintForm(data.Application, mode);
                f.Show();
                PrintForm.Open[k] = f;
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                PrintForm.Open[k] = null;
                // the whole error (where it happened) so it can be fixed
                System.Windows.Forms.MessageBox.Show(ex.ToString(), "AB EXPORT - could not open");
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
