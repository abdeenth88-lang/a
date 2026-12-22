// AB EXPORT - the Export window: one page for each kind (PDF, DWG, DGN, IFC). Every page is a PrintForm with its own
// projects, delivery, output and export button; going to another page keeps what was set on this one.
using System;
using System.Drawing;
using System.Windows.Forms;
using Autodesk.Revit.UI;
using Form = System.Windows.Forms.Form;
using Panel = System.Windows.Forms.Panel;
using Rectangle = System.Drawing.Rectangle;

namespace ABExportRevit
{
    internal sealed class ExportForm : Form
    {
        public static ExportForm Current;
        private static int s_page;                              // the page open the last time
        private readonly PrintForm[] _pages;
        private readonly PagesHeader _head;
        private int _page = -1;

        public ExportForm(UIApplication ui)
        {
            Text = "AB Bridges - Export";
            ShowInTaskbar = true; MinimizeBox = true;
            // fits the screen; every button stays on the screen however small the window is made
            Rectangle wa = Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            Size = new Size(Math.Min(1240, wa.Width - 40), Math.Min(840, wa.Height - 30));
            MinimumSize = new Size(Math.Min(1020, wa.Width - 40), Math.Min(660, wa.Height - 30));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = LinkTheme.Page; Font = LinkTheme.Body;
            Brand.SetIcon(this);

            _head = new PagesHeader("Export", "PDF", "DWG", "DGN", "IFC");
            _head.PageClicked += Go;
            var body = new Panel { Dock = DockStyle.Fill, BackColor = LinkTheme.Page };
            Controls.Add(body); Controls.Add(_head);

            // all the pages are made here: Revit can be read only while its command runs
            _pages = new PrintForm[4];
            for (int i = 0; i < 4; i++) { _pages[i] = new PrintForm(ui, (ExportMode)i); body.Controls.Add(_pages[i]); }

            Activated += (s, e) => { foreach (PrintForm p in _pages) p.OnBack(); };
            FormClosing += (s, e) => { if (_page >= 0 && _pages[_page].Working && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            FormClosed += (s, e) => { if (Current == this) Current = null; };
            Shown += (s, e) => { DarkMode.Apply(this); Go(s_page); };
        }

        private void Go(int i)
        {
            if (i < 0 || i >= _pages.Length || i == _page || _page >= 0 && _pages[_page].Working) return;
            _page = s_page = i;
            _pages[i].OnPage();
            _pages[i].BringToFront();
            for (int k = 0; k < _pages.Length; k++) if (k != i) _pages[k].Hide();
            _head.Active = i; _head.Invalidate();
        }
    }
}
