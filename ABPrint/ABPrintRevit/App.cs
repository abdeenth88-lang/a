// AB PRINT for Revit - ribbon tab "AB PRINT", panel "PDF": PDF Print (sheets of every open project + PDF files -> one delivery).
using System;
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
                using (var f = new PrintForm(data.Application)) f.ShowDialog();
                return Result.Succeeded;
            }
            catch (Exception ex) { message = ex.Message; return Result.Failed; }
        }
    }
}
