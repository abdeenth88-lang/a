// AB Bridges - what every window shares: the font and the button.
// Font: the windows are laid out in pixels, so their text is in pixels too (Ui.F). A font in points grows with the Windows
// display scale (125 %, 150 %) while the fields do not, and the text runs over the next field.
// AbButton: one look for every button (rounded, the main one filled), in all themes.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Forms;

namespace ABBridgesRevit
{
    internal static class Ui
    {
        private const float Px = 96f / 72f * 1.08f;                        // 9 pt = 13 px on every screen

        public static Font F(string family, float pt, FontStyle style = FontStyle.Regular) => new Font(family, pt * Px, style, GraphicsUnit.Pixel);
        public static Font F(FontFamily family, float pt, FontStyle style = FontStyle.Regular) => new Font(family, pt * Px, style, GraphicsUnit.Pixel);

        // ---- the parts Windows draws itself (white in the dark themes): list headers, the arrows of the lists and numbers
        private static readonly ConditionalWeakTable<Control, object> Skinned = new ConditionalWeakTable<Control, object>();

        public static void Skin(Control c)
        {
            if (c == null || Skinned.TryGetValue(c, out _)) return;
            if (c is ListView lv && lv.View == View.Details)
            {
                Skinned.Add(c, new object());
                lv.OwnerDraw = true;
                lv.DrawItem += (s, e) => e.DrawDefault = true;
                lv.DrawSubItem += (s, e) => e.DrawDefault = true;
                // the last column goes to the edge: no empty (white) header after it
                void Fill()
                {
                    var cols = lv.Columns.Cast<ColumnHeader>().Where(h => h.Width > 0).ToList();
                    if (cols.Count == 0 || lv.ClientSize.Width < 50) return;
                    int left = lv.ClientSize.Width - cols.Sum(h => h.Width);
                    if (left > 0) cols[cols.Count - 1].Width += left;
                }
                lv.Resize += (s, e) => Fill();
                lv.HandleCreated += (s, e) => Fill();
                if (lv.IsHandleCreated) Fill();
                lv.DrawColumnHeader += (s, e) =>
                {
                    ThemeDef t = DarkMode.Cur;
                    using (var b = new SolidBrush(t.Idle)) e.Graphics.FillRectangle(b, e.Bounds);
                    using (var p = new Pen(t.Line)) { e.Graphics.DrawLine(p, e.Bounds.Right - 1, e.Bounds.Top + 3, e.Bounds.Right - 1, e.Bounds.Bottom - 4); e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1); }
                    var r = new Rectangle(e.Bounds.X + 5, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 8), e.Bounds.Height);
                    TextRenderer.DrawText(e.Graphics, e.Header.Text, lv.Font, r, t.Title, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                };
            }
            else if (c is TreeView tv)
            {
                Skinned.Add(c, new object());
                tv.DrawMode = TreeViewDrawMode.OwnerDrawText;
                tv.DrawNode += (s, e) =>
                {
                    if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0 || e.Node == null) return;
                    ThemeDef t = DarkMode.Cur;
                    bool on = (e.State & TreeNodeStates.Selected) != 0;
                    Font f = e.Node.NodeFont ?? tv.Font;
                    var r = new Rectangle(e.Bounds.X, e.Bounds.Y, Math.Max(e.Bounds.Width, TextRenderer.MeasureText(e.Node.Text, f).Width + 4), e.Bounds.Height);
                    using (var b = new SolidBrush(on ? t.Idle : tv.BackColor)) e.Graphics.FillRectangle(b, r);
                    TextRenderer.DrawText(e.Graphics, e.Node.Text, f, r, on ? t.Title : e.Node.ForeColor.IsEmpty ? tv.ForeColor : e.Node.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                };
            }
            else if (c is ComboBox cb) { Skinned.Add(c, new ComboSkin(cb)); }
            else if (c is NumericUpDown nu && nu.Controls.Count > 0)
            {
                Skinned.Add(c, new object());
                nu.Enter += (s, e) => nu.Select(0, nu.Text.Length);       // typing replaces the number
                Control ud = nu.Controls[0];
                ud.Paint += (s, e) =>
                {
                    if (!DarkMode.Dark) return;
                    e.Graphics.Clear(DarkMode.Cur.Field);
                    int h = ud.Height / 2;
                    Color ink = nu.Enabled ? DarkMode.Cur.Title : DarkMode.Cur.Line;
                    Chevron(e.Graphics, new Rectangle(0, 0, ud.Width, h), ink, true);
                    Chevron(e.Graphics, new Rectangle(0, h, ud.Width, h), ink, false);
                };
            }
        }

        internal static void Chevron(Graphics g, Rectangle r, Color c, bool up)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f, d = up ? -1 : 1;
            using (var p = new Pen(c, 1.6f)) g.DrawLines(p, new[] { new PointF(x - 3.5f, y - 1.6f * d), new PointF(x, y + 1.9f * d), new PointF(x + 3.5f, y - 1.6f * d) });
        }

        // the frame and the arrow of a list, drawn over the Windows ones in the dark themes
        private sealed class ComboSkin : NativeWindow
        {
            private readonly ComboBox _c;
            public ComboSkin(ComboBox c)
            {
                _c = c;
                if (c.IsHandleCreated) AssignHandle(c.Handle);
                c.HandleCreated += (s, e) => { ReleaseHandle(); AssignHandle(c.Handle); };
                c.HandleDestroyed += (s, e) => ReleaseHandle();
            }
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != 0x000F || !DarkMode.Dark || _c.IsDisposed || _c.DropDownStyle == ComboBoxStyle.Simple) return;
                try
                {
                    using (Graphics g = Graphics.FromHwnd(_c.Handle))
                    {
                        ThemeDef t = DarkMode.Cur;
                        int w = SystemInformation.VerticalScrollBarWidth + 2;
                        var r = new Rectangle(_c.Width - w, 0, w, _c.Height);
                        using (var b = new SolidBrush(t.Field)) g.FillRectangle(b, r);
                        using (var p = new Pen(t.Field)) g.DrawRectangle(p, 1, 1, _c.Width - 3, _c.Height - 3);
                        using (var p = new Pen(_c.Focused ? t.Accent : Color.FromArgb(Math.Min(255, t.Line.R + 22), Math.Min(255, t.Line.G + 26), Math.Min(255, t.Line.B + 30)))) g.DrawRectangle(p, 0, 0, _c.Width - 1, _c.Height - 1);
                        Chevron(g, r, _c.Enabled ? t.Title : t.Line, false);
                    }
                }
                catch { }
            }
        }

        // ---- the check of the windows: only when the folder Desktop\claude\uicheck exists. Every new state of a window is
        // saved as a picture, with a list of the controls that cover each other and of the texts that are cut.
        private static readonly string CheckDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "claude", "uicheck");
        private static readonly ConditionalWeakTable<Form, object> Watched = new ConditionalWeakTable<Form, object>();

        public static void Watch(Form f)
        {
            try
            {
                if (f == null || !Directory.Exists(CheckDir) || Watched.TryGetValue(f, out _)) return;
                Watched.Add(f, new object());
                string last = "", done = "|";
                int n = 0;
                var t = new Timer { Interval = 700 };
                t.Tick += (s, e) =>
                {
                    if (f.IsDisposed) { t.Stop(); return; }
                    if (!f.Visible) return;
                    var sb = new StringBuilder(); Sign(f, sb);
                    string sig = sb.ToString();
                    if (sig != last) { last = sig; return; }                 // still changing
                    string h = sig.GetHashCode().ToString();
                    if (done.Contains("|" + h + "|") || n > 40) return;
                    done += h + "|"; n++;
                    Save(f, n);
                };
                f.Disposed += (s, e) => t.Dispose();
                t.Start();
            }
            catch { }
        }

        private static void Sign(Control c, StringBuilder sb)
        {
            foreach (Control k in c.Controls) if (k.Visible) { sb.Append(k.GetType().Name).Append(k.Bounds).Append(k is TextBoxBase ? "" : k.Text); Sign(k, sb); }
        }

        private static void Save(Form f, int n)
        {
            try
            {
                string name = Path.Combine(CheckDir, f.GetType().Name + "_" + string.Concat(f.Text.Where(char.IsLetterOrDigit)) + "_" + n.ToString("00"));
                using (var bmp = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height)); bmp.Save(name + ".png"); }
                var log = new StringBuilder();
                log.AppendLine(f.GetType().Name + "  \"" + f.Text + "\"  client " + f.ClientSize + "  dpi " + f.DeviceDpi);
                Check(f, log);
                File.WriteAllText(name + ".txt", log.ToString());
            }
            catch (Exception ex) { try { File.AppendAllText(Path.Combine(CheckDir, "_errors.txt"), f.GetType().Name + ": " + ex.Message + "\n"); } catch { } }
        }

        private static string Id(Control c) => c.GetType().Name + " \"" + (c.Text ?? "").Replace("\n", " ") + "\" " + c.Bounds;

        private static void Check(Control p, StringBuilder log)
        {
            List<Control> k = p.Controls.Cast<Control>().Where(c => c.Visible && c.Width > 0 && c.Height > 0).ToList();
            bool scrolls = p is ScrollableControl sc && sc.AutoScroll;
            for (int i = 0; i < k.Count; i++)
            {
                Control a = k[i];
                for (int j = i + 1; j < k.Count; j++)
                {
                    Rectangle x = Rectangle.Intersect(a.Bounds, k[j].Bounds);
                    if (x.Width > 2 && x.Height > 2) log.AppendLine("OVER  in " + p.GetType().Name + ": " + Id(a) + "  <>  " + Id(k[j]) + "  by " + x.Size);
                }
                if (!scrolls && a.Dock == DockStyle.None && (a.Right > p.ClientSize.Width + 1 || a.Bottom > p.ClientSize.Height + 1 || a.Left < 0 || a.Top < 0))
                    log.AppendLine("OUT   of " + p.GetType().Name + " " + p.ClientSize + ": " + Id(a));
                string t = a is ComboBox cb ? cb.SelectedItem?.ToString() : a.Text;
                if (!string.IsNullOrEmpty(t))
                {
                    int need = TextRenderer.MeasureText(t, a.Font).Width;
                    if (a is ComboBox && need > a.Width - 20) log.AppendLine("CUT   " + Id(a) + " text " + need);
                    else if (a is Button && need > a.Width - 4) log.AppendLine("CUT   " + Id(a) + " text " + need);
                    else if (a is Label l && !l.AutoSize && TextRenderer.MeasureText(t, a.Font, new Size(a.Width, 0), TextFormatFlags.WordBreak).Height > a.Height + 2) log.AppendLine("CUT   " + Id(a) + " text " + need);
                }
                if (!(a is ComboBox || a is NumericUpDown || a is DataGridView)) Check(a, log);
            }
        }
    }

    internal sealed class AbButton : Button
    {
        private bool _hot, _down;

        public AbButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Font = Ui.F("Segoe UI Semibold", 9f); Cursor = Cursors.Hand; Height = 28;
        }

        // the main button of a window: filled (its colour is set where it is made)
        private bool Main => ForeColor.R > 240 && ForeColor.G > 240 && ForeColor.B > 240 && FlatStyle == FlatStyle.Flat && BackColor.A == 255
                             && (BackColor.ToArgb() == Brand.Navy.ToArgb() || BackColor.GetSaturation() > 0.45f && BackColor.GetBrightness() > 0.3f);

        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Control p = Parent;
            while (p != null && p.BackColor.A < 255) p = p.Parent;
            g.Clear(p?.BackColor ?? Color.White);
            bool dark = DarkMode.Dark, main = Main;
            Color fill = main ? (dark ? Brand.Accent : BackColor) : dark ? DarkMode.DInput : Color.White;
            Color line = main ? fill : dark ? Color.FromArgb(61, 77, 96) : Color.FromArgb(120, 142, 170);
            Color text = main ? Color.White : dark ? DarkMode.DTitle : Brand.Navy;
            if (!Enabled)
            {
                fill = dark ? DarkMode.DCard : Color.FromArgb(238, 240, 243); line = dark ? DarkMode.DLine : Color.FromArgb(210, 214, 220);
                text = dark ? Color.FromArgb(90, 100, 114) : Color.FromArgb(160, 166, 175);
            }
            else if (_down) fill = Mix(fill, Brand.Navy, main ? 0.25f : 0.18f);
            else if (_hot) fill = main ? Mix(fill, Color.White, 0.15f) : dark ? Color.FromArgb(44, 58, 74) : Color.FromArgb(234, 240, 248);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = new GraphicsPath())
            {
                int d = 10;
                path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90); path.CloseFigure();
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var pen = new Pen(line)) g.DrawPath(pen, path);
            }
            TextRenderer.DrawText(g, Text, Font, r, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private static Color Mix(Color a, Color b, float t) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
}
