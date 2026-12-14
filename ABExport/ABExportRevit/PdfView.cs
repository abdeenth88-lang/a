// AB EXPORT - a page of a PDF as a picture (PDFium, through Docnet.Core) for the preview
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Docnet.Core;
using Docnet.Core.Models;

namespace ABExportRevit
{
    internal static class PdfView
    {
        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibrary(string path);

        private static bool _loaded;

        // pdfium.dll sits next to this add-in (Revit does not look there by itself)
        private static void LoadNative()
        {
            if (_loaded) return;
            _loaded = true;
            string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
            foreach (string f in new[] { Path.Combine(dir, "pdfium.dll"), Path.Combine(dir, "runtimes", "win-x64", "native", "pdfium.dll") })
                if (File.Exists(f)) { LoadLibrary(f); return; }
        }

        // page: 0-based; the picture fits in maxW x maxH, on white
        public static Bitmap Render(string pdf, int page, int maxW, int maxH)
        {
            LoadNative();
            int a = Math.Max(200, Math.Min(4000, Math.Max(maxW, maxH))), b = Math.Max(200, Math.Min(4000, Math.Min(maxW, maxH)));
            using (var doc = DocLib.Instance.GetDocReader(pdf, new PageDimensions(b, a)))
            using (var pr = doc.GetPageReader(Math.Max(0, Math.Min(page, doc.GetPageCount() - 1))))
            {
                int w = pr.GetPageWidth(), h = pr.GetPageHeight();
                byte[] raw = pr.GetImage();
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < h; y++) Marshal.Copy(raw, y * w * 4, bd.Scan0 + y * bd.Stride, w * 4);
                }
                finally { bmp.UnlockBits(bd); }
                var white = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                using (Graphics g = Graphics.FromImage(white)) { g.Clear(Color.White); g.DrawImage(bmp, 0, 0, w, h); }
                bmp.Dispose();
                return white;
            }
        }
    }
}
