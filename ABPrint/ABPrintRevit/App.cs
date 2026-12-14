// AB PRINT for Revit - ribbon tab "AB PRINT", panel "PDF": PDF Print (sheets of every open project + PDF files -> one delivery).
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

namespace ABPrintRevit
{
    public class App : IExternalApplication
    {
        private const string Tab = "AB PRINT";

        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                try { app.CreateRibbonTab(Tab); } catch { }
                string asm = Assembly.GetExecutingAssembly().Location;
                RibbonPanel pdf = app.GetRibbonPanels(Tab).FirstOrDefault(p => p.Name == "PDF") ?? app.CreateRibbonPanel(Tab, "PDF");
                pdf.AddItem(new PushButtonData("ABP_PdfPrint", "PDF\nPrint", asm, typeof(PdfPrintCommand).FullName)
                {
                    ToolTip = "Sheets of every open project and PDF files from this computer, in the order you set, printed to one PDF (and/or one PDF per sheet).",
                    LargeImage = Icon(32), Image = Icon(16)
                });
            }
            catch { }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;

        // a small drawn icon: a page with "PDF"
        private static BitmapSource Icon(int size)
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
                    using (var b = new SolidBrush(Color.FromArgb(232, 119, 34))) g.FillRectangle(b, 3 * s, 16 * s, 26 * s, 11 * s);
                    if (size >= 24)
                        using (var f = new Font("Segoe UI", 7.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (var b = new SolidBrush(Color.White))
                            g.DrawString("PDF", f, b, 6 * s, 16.5f * s);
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

    [Transaction(TransactionMode.Manual)]
    public class PdfPrintCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                // a free window: minimize it and work in Revit; pressing PDF Print again brings it back
                // a window left from a failed start is thrown away
                if (PrintForm.Current != null && (PrintForm.Current.IsDisposed || !PrintForm.Current.Visible && PrintForm.Current.WindowState != System.Windows.Forms.FormWindowState.Minimized))
                {
                    try { PrintForm.Current.Dispose(); } catch { }
                    PrintForm.Current = null;
                }
                if (PrintForm.Current != null)
                {
                    if (PrintForm.Current.WindowState == System.Windows.Forms.FormWindowState.Minimized) PrintForm.Current.WindowState = System.Windows.Forms.FormWindowState.Normal;
                    PrintForm.Current.Activate();
                    return Result.Succeeded;
                }
                var f = new PrintForm(data.Application);
                f.Show();
                PrintForm.Current = f;
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                PrintForm.Current = null;
                // the whole error (where it happened) so it can be fixed
                System.Windows.Forms.MessageBox.Show(ex.ToString(), "AB PRINT - could not open");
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
                try { j(app); } catch (Exception ex) { System.Windows.Forms.MessageBox.Show("AB PRINT: " + ex.Message, "AB PRINT"); }
            }
        }
        public string GetName() => "AB PRINT";
    }
}
