// AB Bridges - themes for every AB Bridges window (Revit and Civil 3D each keep their own choice).
// The theme is chosen in About > Settings and kept in %LOCALAPPDATA%\ABBridges\theme_<Revit|Civil>.txt.
// The windows are written in the Classic (light) colours; Apply(form) puts every known colour of any theme into the
// same slot of the chosen theme (page, card, line, ink ...). The custom drawn controls read Dark and the D* colours.
// A new theme = one more entry in Themes.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace ABBridgesRevit
{
    // one theme: its colours by slot
    internal sealed class ThemeDef
    {
        public string Name, Note; public bool Dark;
        public Color Page, Card, Ctl, Zebra, Idle, Tint, Line, Head, Field;      // backgrounds
        public Color Ink, Muted, Title, Bad, Ok, Accent;                         // text and accent
        public Color Blue, Red;                                                   // drawing colours (figures)
    }

    internal static class DarkMode
    {
        private static Color C(int r, int g, int b) => Color.FromArgb(r, g, b);

        public static readonly ThemeDef[] Themes =
        {
            new ThemeDef { Name = "Classic", Note = "light, navy and orange", Dark = false,
                Page = C(247, 248, 250), Card = C(255, 255, 255), Ctl = C(240, 240, 240), Zebra = C(247, 249, 252), Idle = C(232, 234, 238), Tint = C(234, 240, 248), Line = C(220, 224, 230), Head = C(31, 58, 95), Field = C(255, 255, 255),
                Ink = C(0, 0, 0), Muted = C(105, 105, 105), Title = C(31, 58, 95), Bad = C(178, 34, 34), Ok = C(34, 139, 34), Accent = C(232, 121, 43), Blue = C(30, 90, 200), Red = C(200, 40, 40) },
            new ThemeDef { Name = "Midnight", Note = "dark (default)", Dark = true,
                Page = C(21, 28, 38), Card = C(28, 37, 49), Ctl = C(21, 28, 38), Zebra = C(33, 43, 56), Idle = C(44, 56, 70), Tint = C(34, 45, 58), Line = C(50, 62, 77), Head = C(14, 22, 33), Field = C(34, 45, 58),
                Ink = C(227, 232, 239), Muted = C(140, 152, 168), Title = C(207, 224, 245), Bad = C(240, 110, 100), Ok = C(88, 190, 120), Accent = C(232, 121, 43), Blue = C(110, 170, 255), Red = C(255, 120, 110) },
            new ThemeDef { Name = "Blueprint", Note = "drawing blue, cyan lines", Dark = true,
                Page = C(15, 42, 74), Card = C(19, 53, 96), Ctl = C(15, 42, 74), Zebra = C(22, 59, 105), Idle = C(29, 70, 119), Tint = C(26, 66, 114), Line = C(44, 92, 143), Head = C(10, 30, 54), Field = C(24, 64, 110),
                Ink = C(220, 235, 255), Muted = C(143, 179, 217), Title = C(159, 216, 255), Bad = C(255, 138, 128), Ok = C(124, 224, 160), Accent = C(255, 213, 79), Blue = C(79, 195, 247), Red = C(255, 138, 128) },
            new ThemeDef { Name = "Graphite", Note = "neutral dark, teal", Dark = true,
                Page = C(30, 31, 34), Card = C(38, 40, 44), Ctl = C(30, 31, 34), Zebra = C(44, 46, 51), Idle = C(52, 55, 60), Tint = C(47, 50, 55), Line = C(58, 61, 66), Head = C(24, 25, 27), Field = C(48, 51, 56),
                Ink = C(230, 230, 230), Muted = C(154, 157, 163), Title = C(240, 240, 240), Bad = C(240, 112, 103), Ok = C(92, 201, 138), Accent = C(43, 179, 163), Blue = C(110, 180, 255), Red = C(240, 112, 103) },
            new ThemeDef { Name = "Concrete", Note = "warm grey, amber", Dark = false,
                Page = C(236, 234, 230), Card = C(248, 247, 245), Ctl = C(236, 234, 230), Zebra = C(242, 240, 236), Idle = C(226, 223, 217), Tint = C(230, 227, 221), Line = C(210, 207, 201), Head = C(74, 79, 85), Field = C(253, 252, 250),
                Ink = C(45, 45, 45), Muted = C(110, 106, 100), Title = C(62, 68, 75), Bad = C(178, 58, 46), Ok = C(46, 125, 79), Accent = C(201, 130, 43), Blue = C(40, 90, 170), Red = C(178, 58, 46) },
            new ThemeDef { Name = "Desert", Note = "sand and brown, teal", Dark = false,
                Page = C(245, 239, 228), Card = C(255, 251, 244), Ctl = C(245, 239, 228), Zebra = C(249, 243, 232), Idle = C(234, 223, 204), Tint = C(240, 230, 212), Line = C(226, 214, 195), Head = C(122, 82, 48), Field = C(255, 253, 248),
                Ink = C(59, 42, 26), Muted = C(125, 102, 80), Title = C(107, 68, 38), Bad = C(169, 50, 38), Ok = C(46, 125, 79), Accent = C(15, 124, 122), Blue = C(30, 90, 160), Red = C(169, 50, 38) },
        };

        public const string DefaultTheme = "Midnight";
        private static ThemeDef _cur;
        private static bool _temp;
        private static DateTime _stamp = DateTime.MinValue;
        private static int _checked;

        // each program keeps its own choice (About > Settings): Revit (AB Bridges and AB EXPORT) / Civil 3D
        public static string Scope = "Revit";
        private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABBridges", "theme_" + Scope + ".txt");

        private static ThemeDef Find(string name)
        {
            name = (name ?? "").Trim();
            if (name.Equals("dark", StringComparison.OrdinalIgnoreCase)) name = "Midnight";      // the files of the Dark / Light switch
            if (name.Equals("light", StringComparison.OrdinalIgnoreCase)) name = "Classic";
            return Themes.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Themes.First(t => t.Name == DefaultTheme);
        }

        // the theme in use; read again when the file changes (another add-in of the same program)
        public static ThemeDef Cur { get { Refresh(); return _cur ?? Find(DefaultTheme); } }
        public static bool Dark => Cur.Dark;
        public static string ThemeName => Cur.Name;

        private static void Refresh()
        {
            if (_temp) return;
            int now = Environment.TickCount;
            if (_cur != null && unchecked(now - _checked) < 1000) return;
            _checked = now;
            try
            {
                if (File.Exists(FilePath))
                {
                    DateTime t = File.GetLastWriteTimeUtc(FilePath);
                    if (t != _stamp || _cur == null) { _stamp = t; _cur = Find(File.ReadAllText(FilePath)); }
                }
                else if (_cur == null) _cur = Find(DefaultTheme);
            }
            catch { if (_cur == null) _cur = Find(DefaultTheme); }
        }

        // for this session only
        public static void Set(bool dark) { _cur = Find(dark ? "Midnight" : "Classic"); _temp = true; }

        // the setting: kept for this program, and every open window changes now
        public static void Save(string name)
        {
            _cur = Find(name); _temp = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, _cur.Name);
                _stamp = File.GetLastWriteTimeUtc(FilePath);
            }
            catch { }
            foreach (Form f in Application.OpenForms) Apply(f);
        }
        public static void Save(bool dark) => Save(dark ? "Midnight" : "Classic");

        // Settings > Theme (for the About window)
        public static Control ThemeRow(int x, int y)
        {
            var p = new Panel { Location = new Point(x, y), Size = new Size(340, 28), BackColor = Color.Transparent };
            p.Controls.Add(new Label { Text = "Theme", Location = new Point(0, 5), AutoSize = true });
            var cb = new ComboBox { Location = new Point(70, 1), Size = new Size(260, 26), DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (ThemeDef t in Themes) cb.Items.Add(t.Name + "  ·  " + t.Note);
            cb.SelectedIndex = Array.IndexOf(Themes, Cur);
            cb.SelectedIndexChanged += (s, e) => { if (cb.SelectedIndex >= 0 && Themes[cb.SelectedIndex] != Cur) Save(Themes[cb.SelectedIndex].Name); };
            p.Controls.Add(cb);
            return p;
        }

        // the dark colours (custom drawn controls: used when Dark)
        private static ThemeDef DarkT => Cur.Dark ? Cur : Find("Midnight");
        public static Color DPage => DarkT.Page;
        public static Color DCard => DarkT.Card;
        public static Color DInput => DarkT.Field;
        public static Color DInk => DarkT.Ink;
        public static Color DMuted => DarkT.Muted;
        public static Color DLine => DarkT.Line;
        public static Color DTitle => DarkT.Title;
        public static Color DOk => DarkT.Ok;
        public static Color DBad => DarkT.Bad;
        public static Color DZebra => DarkT.Zebra;
        public static Color DIdle => DarkT.Idle;
        public static Color Accent => Cur.Accent;

        // a colour of a drawing (figures, sections): black / navy / grey / red / blue made readable on the theme
        public static Color Fg(Color c)
        {
            ThemeDef t = Cur;
            if (Same(c, Color.Black) || Same(c, C(64, 64, 64)) || Same(c, C(68, 68, 68))) return t.Ink;
            if (Same(c, C(31, 58, 95))) return t.Title;
            if (Same(c, Color.DimGray) || Same(c, Color.Gray) || c.GetSaturation() < 0.12f && c.GetBrightness() > 0.3f && c.GetBrightness() < 0.7f) return t.Muted;
            if (!t.Dark) return c;
            if (c.R > 150 && c.G < 110 && c.B < 110) return t.Red;
            if (c.B > 150 && c.R < 110) return t.Blue;
            if (c.GetBrightness() < 0.5f) return Color.FromArgb(c.A, (c.R + 255) / 2, (c.G + 255) / 2, (c.B + 255) / 2);   // other dark colours: lighter
            return c;
        }
        public static Brush FgBrush(Color c) => new SolidBrush(Fg(c));
        public static Brush InkBrush => new SolidBrush(Cur.Ink);

        // every colour of every theme -> its slot
        private static Dictionary<int, string> _back, _fore;
        private static void Build()
        {
            if (_back != null) return;
            _back = new Dictionary<int, string>(); _fore = new Dictionary<int, string>();
            void B(Color c, string s) { if (!_back.ContainsKey(c.ToArgb())) _back[c.ToArgb()] = s; }
            void F(Color c, string s) { if (!_fore.ContainsKey(c.ToArgb())) _fore[c.ToArgb()] = s; }
            foreach (ThemeDef t in Themes)
            {
                B(t.Page, "Page"); B(t.Card, "Card"); B(t.Ctl, "Ctl"); B(t.Zebra, "Zebra"); B(t.Idle, "Idle"); B(t.Tint, "Tint"); B(t.Line, "Line"); B(t.Head, "Head"); B(t.Field, "Field");
                F(t.Ink, "Ink"); F(t.Muted, "Muted"); F(t.Title, "Title"); F(t.Bad, "Bad"); F(t.Ok, "Ok");
            }
            // the other greys and tints the windows are written in
            B(C(243, 244, 246), "Zebra"); B(C(244, 246, 249), "Zebra"); B(C(226, 232, 240), "Idle"); B(C(248, 250, 252), "Page"); B(C(255, 247, 237), "Tint");
            F(C(107, 114, 128), "Muted"); F(C(90, 98, 110), "Muted"); F(C(77, 124, 15), "Ok"); F(C(22, 120, 60), "Ok"); F(C(194, 65, 12), "Bad");
            F(C(128, 128, 128), "Muted"); F(C(120, 126, 136), "Muted"); F(C(68, 68, 68), "Ink"); F(C(64, 64, 64), "Ink");
        }

        private static Color Slot(ThemeDef t, string s)
        {
            switch (s)
            {
                case "Page": return t.Page; case "Card": return t.Card; case "Ctl": return t.Ctl; case "Zebra": return t.Zebra; case "Idle": return t.Idle;
                case "Tint": return t.Tint; case "Line": return t.Line; case "Head": return t.Head; case "Field": return t.Field;
                case "Ink": return t.Ink; case "Muted": return t.Muted; case "Title": return t.Title; case "Bad": return t.Bad; case "Ok": return t.Ok;
            }
            return Color.Empty;
        }

        private static bool Same(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

        public static Color MapBack(Color c, bool dark = false) { Build(); return _back.TryGetValue(c.ToArgb(), out string s) ? Slot(Cur, s) : c; }
        public static Color MapFore(Color c, bool dark = false) { Build(); return _fore.TryGetValue(c.ToArgb(), out string s) ? Slot(Cur, s) : c; }

        private static bool IsField(Color c) { Build(); return _back.TryGetValue(c.ToArgb(), out string s) && (s == "Field" || s == "Card" || s == "Ctl" || s == "Page"); }

        private static bool IsDarkField(Color c) => Themes.Any(t => t.Dark && (Same(c, t.Field) || Same(c, t.Card) || Same(c, t.Page)));

        private static readonly ConditionalWeakTable<DataGridView, object> Hooked = new ConditionalWeakTable<DataGridView, object>();

        // the colours of a window and everything in it
        public static void Apply(Control root) { if (root != null) Walk(root, Cur); if (root is Form f) ABBridgesRevit.Ui.Watch(f); }

        private static void Walk(Control c, ThemeDef t)
        {
            try
            {
                ABBridgesRevit.Ui.Skin(c);
                bool input = c is TextBoxBase || c is ComboBox || c is ListBox || c is NumericUpDown;
                if (input)
                {
                    if (IsField(c.BackColor)) c.BackColor = t.Field;
                    c.ForeColor = MapFore(c.ForeColor);
                    if (c is ComboBox cb) { cb.FlatStyle = t.Dark ? FlatStyle.Flat : FlatStyle.Standard; SearchCombo.Attach(cb); }
                    if (c is TextBoxBase tb && tb.BorderStyle == BorderStyle.Fixed3D && t.Dark) tb.BorderStyle = BorderStyle.FixedSingle;
                }
                else if (c is DataGridView g) Grid(g, t);
                else
                {
                    if (!(c is ButtonBase) || c is CheckBox || c is RadioButton) c.BackColor = MapBack(c.BackColor);
                    c.ForeColor = MapFore(c.ForeColor);
                    if (c is Button b)
                    {
                        if (t.Dark && (b.FlatStyle != FlatStyle.Flat || IsDarkField(b.BackColor)))
                        { b.FlatStyle = FlatStyle.Flat; b.BackColor = t.Field; b.ForeColor = t.Ink; b.FlatAppearance.BorderColor = t.Line; }
                        else if (!t.Dark && b.FlatStyle == FlatStyle.Flat && IsDarkField(b.BackColor))
                        { b.FlatStyle = FlatStyle.Standard; b.BackColor = SystemColors.Control; b.UseVisualStyleBackColor = true; b.ForeColor = t.Ink; }
                    }
                }
                if (c is TabPage tp) tp.UseVisualStyleBackColor = false;
                foreach (Control k in c.Controls) Walk(k, t);
                c.Invalidate();
            }
            catch { }
        }

        private static void Grid(DataGridView g, ThemeDef t)
        {
            g.EnableHeadersVisualStyles = false;
            g.BackgroundColor = t.Card;
            g.GridColor = t.Line;
            g.DefaultCellStyle.BackColor = t.Card;
            g.DefaultCellStyle.ForeColor = t.Ink;
            g.DefaultCellStyle.SelectionBackColor = t.Dark ? Color.FromArgb(52, 78, 110) : SystemColors.Highlight;
            g.DefaultCellStyle.SelectionForeColor = t.Dark ? Color.White : SystemColors.HighlightText;
            Color alt = g.AlternatingRowsDefaultCellStyle.BackColor;
            if (!alt.IsEmpty) g.AlternatingRowsDefaultCellStyle.BackColor = MapBack(alt);
            g.ColumnHeadersDefaultCellStyle.BackColor = t.Head;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = t.Head;          // the open column is not marked in the header
            g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.White;
            g.RowHeadersDefaultCellStyle.BackColor = t.Page;
            g.RowHeadersDefaultCellStyle.ForeColor = t.Ink;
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
            Size = new Size(70, 22); Cursor = Cursors.Hand; Font = ABBridgesRevit.Ui.F("Segoe UI", 8.5f);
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
