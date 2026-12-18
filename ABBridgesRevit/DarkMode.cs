// AB Bridges - dark mode for every AB Bridges window (Revit and Civil 3D each keep their own choice).
// The choice is made in About > Settings and kept in %LOCALAPPDATA%\ABBridges\theme_<Revit|Civil>.txt (each program its own).
// Apply(form) swaps the colours of the standard controls (light <-> dark pairs); the custom drawn controls read Dark.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace ABBridgesRevit
{
    internal static class DarkMode
    {
        private static bool? _dark;
        private static bool _temp;
        private static DateTime _stamp = DateTime.MinValue;
        private static int _checked;

        // each program keeps its own choice (About > Settings): Revit (AB Bridges and AB EXPORT) / Civil 3D
        public static string Scope = "Revit";
        private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABBridges", "theme_" + Scope + ".txt");

        // dark unless Light is chosen in Settings; read again when the file changes (another add-in of the same program)
        public static bool Dark { get { Refresh(); return _dark ?? true; } }

        private static void Refresh()
        {
            if (_temp) return;
            int now = Environment.TickCount;
            if (_dark.HasValue && unchecked(now - _checked) < 1000) return;
            _checked = now;
            try
            {
                if (File.Exists(FilePath))
                {
                    DateTime t = File.GetLastWriteTimeUtc(FilePath);
                    if (t != _stamp || !_dark.HasValue) { _stamp = t; _dark = File.ReadAllText(FilePath).Trim() != "light"; }
                }
                else if (!_dark.HasValue) _dark = true;
            }
            catch { if (!_dark.HasValue) _dark = true; }
        }

        // for this session only (a dialog shown over the other program takes its look)
        public static void Set(bool dark) { _dark = dark; _temp = true; }

        // the setting: kept for this program, and every open window changes now
        public static void Save(bool dark)
        {
            _dark = dark; _temp = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, dark ? "dark" : "light");
                _stamp = File.GetLastWriteTimeUtc(FilePath);
            }
            catch { }
            foreach (Form f in Application.OpenForms) Apply(f);
        }

        // Settings > Theme: Dark / Light (for the About window)
        public static Control ThemeRow(int x, int y)
        {
            var p = new Panel { Location = new Point(x, y), Size = new Size(300, 28), BackColor = Color.Transparent };
            p.Controls.Add(new Label { Text = "Theme", Location = new Point(0, 5), AutoSize = true });
            var d = new RadioButton { Text = "Dark", Location = new Point(70, 3), AutoSize = true, Checked = Dark };
            var l = new RadioButton { Text = "Light", Location = new Point(140, 3), AutoSize = true, Checked = !Dark };
            d.CheckedChanged += (s, e) => { if (d.Checked && !Dark) Save(true); };
            l.CheckedChanged += (s, e) => { if (l.Checked && Dark) Save(false); };
            p.Controls.Add(d); p.Controls.Add(l);
            return p;
        }

        // the dark palette
        public static readonly Color DPage = Color.FromArgb(21, 28, 38), DCard = Color.FromArgb(28, 37, 49), DInput = Color.FromArgb(34, 45, 58),
                                     DInk = Color.FromArgb(227, 232, 239), DMuted = Color.FromArgb(140, 152, 168), DLine = Color.FromArgb(50, 62, 77),
                                     DTitle = Color.FromArgb(207, 224, 245), DOk = Color.FromArgb(88, 190, 120), DBad = Color.FromArgb(240, 110, 100),
                                     DZebra = Color.FromArgb(33, 43, 56), DIdle = Color.FromArgb(44, 56, 70);

        // light -> dark pairs (background)
        private static readonly (Color l, Color d)[] Back =
        {
            (Color.FromArgb(247, 248, 250), DPage), (Color.FromArgb(255, 255, 255), DCard), (Color.FromArgb(240, 240, 240), DPage),
            (Color.FromArgb(247, 249, 252), DZebra), (Color.FromArgb(232, 234, 238), DIdle), (Color.FromArgb(234, 240, 248), DInput),
            (Color.FromArgb(220, 224, 230), DLine), (Color.FromArgb(31, 58, 95), Color.FromArgb(14, 22, 33))
        };

        // light -> dark pairs (text)
        private static readonly (Color l, Color d)[] Fore =
        {
            (Color.FromArgb(0, 0, 0), DInk), (Color.FromArgb(105, 105, 105), DMuted), (Color.FromArgb(128, 128, 128), DMuted),
            (Color.FromArgb(31, 58, 95), DTitle), (Color.FromArgb(178, 34, 34), DBad), (Color.FromArgb(34, 139, 34), DOk),
            (Color.FromArgb(120, 126, 136), DMuted), (Color.FromArgb(68, 68, 68), DInk), (Color.FromArgb(64, 64, 64), DInk)
        };

        private static bool Same(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

        public static Color MapBack(Color c, bool dark)
        {
            foreach (var p in Back) { if (dark && Same(c, p.l)) return p.d; if (!dark && Same(c, p.d)) return p.l; }
            return c;
        }

        public static Color MapFore(Color c, bool dark)
        {
            foreach (var p in Fore) { if (dark && Same(c, p.l)) return p.d; if (!dark && Same(c, p.d)) return p.l; }
            return c;
        }

        private static readonly ConditionalWeakTable<DataGridView, object> Hooked = new ConditionalWeakTable<DataGridView, object>();

        // the colours of a window and everything in it
        public static void Apply(Control root) { if (root != null) Walk(root, Dark); }

        private static void Walk(Control c, bool dark)
        {
            try
            {
                bool input = c is TextBoxBase || c is ComboBox || c is ListBox || c is NumericUpDown;
                if (input)
                {
                    if (dark && (Same(c.BackColor, Color.FromArgb(255, 255, 255)) || Same(c.BackColor, Color.FromArgb(240, 240, 240)))) c.BackColor = DInput;
                    else if (!dark && Same(c.BackColor, DInput)) c.BackColor = Color.White;
                    c.ForeColor = MapFore(c.ForeColor, dark);
                    if (c is ComboBox cb) { cb.FlatStyle = dark ? FlatStyle.Flat : FlatStyle.Standard; SearchCombo.Attach(cb); }
                    if (c is TextBoxBase tb && tb.BorderStyle == BorderStyle.Fixed3D && dark) tb.BorderStyle = BorderStyle.FixedSingle;
                }
                else if (c is DataGridView g) Grid(g, dark);
                else
                {
                    if (!(c is ButtonBase) || c is CheckBox || c is RadioButton) c.BackColor = MapBack(c.BackColor, dark);
                    c.ForeColor = MapFore(c.ForeColor, dark);
                    if (c is Button b && b.FlatStyle != FlatStyle.Flat && dark) { b.FlatStyle = FlatStyle.Flat; b.BackColor = DInput; b.ForeColor = DInk; b.FlatAppearance.BorderColor = DLine; }
                }
                if (c is TabPage tp) tp.UseVisualStyleBackColor = false;
                foreach (Control k in c.Controls) Walk(k, dark);
                c.Invalidate();
            }
            catch { }
        }

        private static void Grid(DataGridView g, bool dark)
        {
            g.EnableHeadersVisualStyles = false;
            g.BackgroundColor = dark ? DCard : Color.White;
            g.GridColor = dark ? DLine : Color.FromArgb(220, 224, 230);
            g.DefaultCellStyle.BackColor = dark ? DCard : Color.White;
            g.DefaultCellStyle.ForeColor = dark ? DInk : Color.Black;
            g.DefaultCellStyle.SelectionBackColor = dark ? Color.FromArgb(52, 78, 110) : SystemColors.Highlight;
            g.DefaultCellStyle.SelectionForeColor = dark ? Color.White : SystemColors.HighlightText;
            Color alt = g.AlternatingRowsDefaultCellStyle.BackColor;
            if (!alt.IsEmpty) g.AlternatingRowsDefaultCellStyle.BackColor = MapBack(alt, dark);
            g.ColumnHeadersDefaultCellStyle.BackColor = dark ? Color.FromArgb(14, 22, 33) : Color.FromArgb(31, 58, 95);
            g.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            g.RowHeadersDefaultCellStyle.BackColor = dark ? DPage : SystemColors.Control;
            g.RowHeadersDefaultCellStyle.ForeColor = dark ? DInk : Color.Black;
            // rows coloured by the program (axis, diaphragm ...): dark text on those light colours
            if (!Hooked.TryGetValue(g, out _))
            {
                Hooked.Add(g, new object());
                g.CellFormatting += (s, e) =>
                {
                    if (!Dark) return;
                    Color bc = e.CellStyle.BackColor;
                    if (!bc.IsEmpty && bc.GetBrightness() > 0.72f) e.CellStyle.ForeColor = Color.FromArgb(20, 24, 30);
                };
            }
            g.Invalidate();
        }

        // ribbon icons in dark mode: dark lines become light so they show on the dark ribbon
        public static Bitmap Icon(Bitmap src)
        {
            if (!Dark || src == null) return src;
            var bmp = new Bitmap(src);
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.A < 30) continue;
                    float br = c.GetBrightness();
                    if (br < 0.32f && c.GetSaturation() < 0.45f) { int v = (int)(255 - br * 160); bmp.SetPixel(x, y, Color.FromArgb(c.A, v, v, Math.Min(255, v + 6))); }
                }
            return bmp;
        }
    }

    // the small "Dark" switch at the top right of the headers
    internal sealed class DarkSwitch : Control
    {
        public DarkSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Size = new Size(70, 22); Cursor = Cursors.Hand; Font = new Font("Segoe UI", 8.5f);
            Click += (s, e) =>
            {
                DarkMode.Set(!DarkMode.Dark);
                Form f = FindForm();
                DarkMode.Apply(f);
                foreach (Form o in Application.OpenForms) if (o != f) DarkMode.Apply(o);
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Color.FromArgb(31, 58, 95));
            TextRenderer.DrawText(g, "Dark", Font, new Rectangle(0, 0, 36, Height), Color.FromArgb(175, 192, 214), TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            var r = new Rectangle(40, (Height - 14) / 2, 28, 14);
            using (var b = new SolidBrush(DarkMode.Dark ? Color.FromArgb(232, 121, 43) : Color.FromArgb(79, 106, 140)))
            using (var p = new System.Drawing.Drawing2D.GraphicsPath())
            {
                p.AddArc(r.X, r.Y, 14, 14, 90, 180); p.AddArc(r.Right - 14, r.Y, 14, 14, 270, 180); p.CloseFigure();
                g.FillPath(b, p);
            }
            int kx = DarkMode.Dark ? r.Right - 12 : r.X + 2;
            using (var w = new SolidBrush(Color.White)) g.FillEllipse(w, kx, r.Y + 2, 10, 10);
        }
    }
}
