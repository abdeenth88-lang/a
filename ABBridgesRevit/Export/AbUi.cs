// AB EXPORT - the AB Bridges look: brand colours and logo, flat buttons, the header with the pages and the Dark switch.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace ABExportRevit
{
    internal static class Brand
    {
        public const string Author = "Abdein Badawi";
        public const string Email = "Abdeenth88@gmail.com";
        public static readonly Color Navy = Color.FromArgb(31, 58, 95);
        public static Color Accent => DarkMode.Accent;          // orange in Classic / Midnight, the theme's accent otherwise

        private static Stream Res(string file)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            string name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(file, StringComparison.OrdinalIgnoreCase));
            return name == null ? null : asm.GetManifestResourceStream(name);
        }

        // logo picture (embedded AB_logo_256.png), scaled to size x size
        public static Bitmap Logo(int size)
        {
            try
            {
                using (Stream s = Res("AB_logo_256.png"))
                {
                    if (s == null) return null;
                    using (var src = new Bitmap(s))
                    {
                        var bmp = new Bitmap(size, size);
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.DrawImage(src, 0, 0, size, size);
                        }
                        return bmp;
                    }
                }
            }
            catch { return null; }
        }

        // window icon (embedded AB.ico)
        public static void SetIcon(Form f)
        {
            try
            {
                using (Stream s = Res("AB.ico"))
                    if (s != null) { f.Icon = new Icon(s); f.ShowIcon = true; }
            }
            catch { }
        }
    }

    internal static class LinkTheme
    {
        public static readonly Color Navy = Brand.Navy;
        public static Color Accent => Brand.Accent;
        public static readonly Color Page = Color.FromArgb(247, 248, 250);
        public static readonly Font Body = ABBridgesRevit.Ui.F("Segoe UI", 9f);
        public static readonly Font Bold = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9.5f);
    }

    internal enum LinkLook { Normal, Primary, Accent, Danger }

    // the rounded flat button of the Civil 3D dialog
    internal sealed class LinkButton : Button
    {
        private bool _hot, _down;
        public LinkLook Look;

        public LinkButton(string text, int x, int y, int w, LinkLook look = LinkLook.Normal)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9f); Cursor = Cursors.Hand;
            Text = text; Location = new Point(x, y); Size = new Size(w, 28); Look = look; BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Color.White);
            Color fill, line, text;
            switch (Look)
            {
                case LinkLook.Primary: fill = LinkTheme.Navy; line = LinkTheme.Navy; text = Color.White; break;
                case LinkLook.Accent: fill = LinkTheme.Accent; line = LinkTheme.Accent; text = Color.White; break;
                case LinkLook.Danger: fill = DarkMode.Dark ? DarkMode.DCard : Color.White; line = Color.FromArgb(200, 70, 60); text = DarkMode.Dark ? DarkMode.DBad : Color.FromArgb(190, 50, 40); break;
                default: fill = DarkMode.Dark ? DarkMode.DInput : Color.White; line = DarkMode.Dark ? Color.FromArgb(61, 77, 96) : Color.FromArgb(120, 142, 170); text = DarkMode.Dark ? DarkMode.DTitle : LinkTheme.Navy; break;
            }
            if (DarkMode.Dark && Look == LinkLook.Primary) { fill = LinkTheme.Accent; line = LinkTheme.Accent; }
            bool plain = Look == LinkLook.Normal || Look == LinkLook.Danger;
            if (!Enabled) { fill = DarkMode.Dark ? DarkMode.DCard : Color.FromArgb(238, 240, 243); line = DarkMode.Dark ? DarkMode.DLine : Color.FromArgb(210, 214, 220); text = DarkMode.Dark ? Color.FromArgb(90, 100, 114) : Color.FromArgb(160, 166, 175); }
            else if (_down) fill = Mix(fill, LinkTheme.Navy, plain ? 0.18f : 0.25f);
            else if (_hot) fill = plain ? (DarkMode.Dark ? Color.FromArgb(44, 58, 74) : Color.FromArgb(234, 240, 248)) : Mix(fill, Color.White, 0.15f);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Round(r, 5))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(line)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, r, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private static Color Mix(Color a, Color b, float t) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        private static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath(); int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
    }

    internal sealed class PagesHeader : Panel
    {
        private readonly List<(Rectangle r, string num, string text)> _chips = new List<(Rectangle, string, string)>();
        private readonly string[] _pages;
        public int Active;
        public event Action<int> PageClicked;
        private readonly int _chipX = 250;

        public PagesHeader(string title, params string[] pages)
        {
            _pages = pages;
            Dock = DockStyle.Top; Height = 48; BackColor = Brand.Navy; DoubleBuffered = true;
            Controls.Add(new PictureBox { Image = Brand.Logo(28), Size = new Size(28, 28), Location = new Point(10, 10), SizeMode = PictureBoxSizeMode.Zoom });
            // the title after "AB Bridges" (measured: it was placed at a fixed x and ran into the name)
            var name = new Label { Text = "AB Bridges", ForeColor = Color.White, Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 12f), AutoSize = true, Location = new Point(44, 13), BackColor = Color.Transparent };
            Controls.Add(name);
            int tx = 44 + TextRenderer.MeasureText("AB Bridges", name.Font).Width + 10;
            var tl = new Label { Text = title, ForeColor = Color.FromArgb(175, 192, 214), Font = ABBridgesRevit.Ui.F("Segoe UI", 9f), AutoSize = true, Location = new Point(tx, 17), BackColor = Color.Transparent };
            Controls.Add(tl);
            _chipX = tx + TextRenderer.MeasureText(title ?? "", tl.Font).Width + 24;
            MouseClick += (s, e) => { for (int i = 0; i < _chips.Count; i++) if (_chips[i].r.Contains(e.Location)) PageClicked?.Invoke(i); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            _chips.Clear();
            int x = _chipX;
            using (var fb = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9f))
                for (int i = 0; i < _pages.Length; i++)
                {
                    string num = (i + 1).ToString(CultureInfo.InvariantCulture);
                    int w = TextRenderer.MeasureText(_pages[i], fb).Width + TextRenderer.MeasureText(num, fb).Width + 18;
                    var r = new Rectangle(x, 9, w, 30);
                    bool on = i == Active;
                    using (var p = new GraphicsPath())
                    {
                        int d = 8; p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
                        if (on) using (var b = new SolidBrush(Color.White)) g.FillPath(b, p);
                        using (var pen = new Pen(on ? Color.White : Color.FromArgb(79, 106, 140))) g.DrawPath(pen, p);
                    }
                    TextRenderer.DrawText(g, num, fb, new Point(r.X + 7, r.Y + 7), Brand.Accent);
                    TextRenderer.DrawText(g, _pages[i], fb, new Point(r.X + 9 + TextRenderer.MeasureText(num, fb).Width, r.Y + 7), on ? Brand.Navy : Color.FromArgb(175, 192, 214));
                    _chips.Add((r, num, _pages[i]));
                    x += w + 6;
                }
        }
    }


    // the logo button of the AB EXPORT tab: who made it, and Settings (Dark / Light, the same as AB Bridges in Revit)
    internal sealed class AboutForm : Form
    {
        public AboutForm()
        {
            Text = "About AB EXPORT";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(380, 268);
            BackColor = Color.White;
            Font = ABBridgesRevit.Ui.F("Segoe UI", 9f);
            Brand.SetIcon(this);
            Controls.Add(new PictureBox { Image = Brand.Logo(72), Size = new Size(72, 72), Location = new Point(20, 20), SizeMode = PictureBoxSizeMode.Zoom });
            Controls.Add(new Label { Text = "AB EXPORT", Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 16f), ForeColor = Brand.Navy, AutoSize = true, Location = new Point(106, 22) });
            Controls.Add(new Label { Text = "for Revit   ·   PDF · DWG · DGN · IFC", ForeColor = Color.DimGray, AutoSize = true, Location = new Point(108, 56) });
            Controls.Add(new Label { Text = "Created by " + Brand.Author, ForeColor = Brand.Navy, Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9.5f), AutoSize = true, Location = new Point(20, 112) });
            var mail = new LinkLabel { Text = Brand.Email, AutoSize = true, Location = new Point(20, 134), LinkColor = Brand.Accent };
            mail.LinkClicked += (s, e) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("mailto:" + Brand.Email) { UseShellExecute = true }); } catch { } };
            Controls.Add(mail);
            Controls.Add(new Label { BackColor = Color.FromArgb(220, 224, 230), Location = new Point(20, 166), Size = new Size(340, 1) });
            Controls.Add(new Label { Text = "Settings", ForeColor = Brand.Navy, Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 9.5f), AutoSize = true, Location = new Point(20, 174) });
            Controls.Add(DarkMode.ThemeRow(20, 198));
            var ok = new ABBridgesRevit.AbButton { Text = "OK", Size = new Size(80, 28), Location = new Point(280, 228), DialogResult = DialogResult.OK, BackColor = Brand.Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Controls.Add(ok);
            AcceptButton = CancelButton = ok;
            DarkMode.Apply(this);
        }
    }
}
