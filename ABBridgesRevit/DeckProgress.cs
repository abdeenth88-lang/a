// AB Bridges - Create Deck window: the deck in 3D (oblique view) on the left, the families filling in one by one as they
// are built; the percentage and the current step on the right. Opened by Next before anything is built (Create / Back),
// the report stays in it at the end (Show Family / Close).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using XYZ = Autodesk.Revit.DB.XYZ;

namespace ABBridgesRevit
{
    internal sealed class DeckProgress : Form
    {
        public static DeckProgress Current;
        public enum Ask { None, Create, Back, Cancel }

        private sealed class Prof { public List<double[]> Outer; public List<List<double[]>> Voids; }

        private List<StationRow> _st = new List<StationRow>();
        private readonly Dictionary<int, int> _ix = new Dictionary<int, int>();
        private List<string> _names;
        // page 1 (the bridge and the families: the Create Deck form inside this window) and page 2 (the 3D)
        private Panel _page1, _page2, _foot1, _pageP;
        private PiecesBox _pbox;
        private Label _pTitle;
        private List<PieceSpec> _pcs;
        private int _backTo = 2;
        // the pieces set on the Pieces page (null: the default)
        public static List<PieceSpec> PiecesSet => Current?._pcs;
        private PagesHeader _head;
        private CreateForm _form;
        // per family (group index): station index -> profile (offsets in m from the left point of the station)
        private readonly Dictionary<int, Dictionary<int, Prof>> _prof = new Dictionary<int, Dictionary<int, Prof>>();
        private readonly List<(int g, int a, int b, int state, string kind)> _pieces = new List<(int, int, int, int, string)>();   // 0 building, 1 solid, 2 solid + void
        private readonly List<string> _kinds = new List<string>();
        // when each piece became solid (for the fade from hologram to concrete), the piece being built now
        private readonly Dictionary<(int, int, int), DateTime> _solidAt = new Dictionary<(int, int, int), DateTime>();
        private (int g, int a, int b)? _now;
        private DateTime _orbitStart = DateTime.MinValue;
        private readonly PlanBox _plan;
        private readonly Label _lGroup, _lPct;
        private readonly StepTicker _lStep;
        private readonly ProgressBar _bar;
        private readonly TextBox _report;
        private readonly Button _close, _show, _create, _back;
        private readonly CheckBox _xray;
        private readonly LegendBar _legend;
        private Action _showAct;
        private bool _done, _running;
        private Ask _ask = Ask.None;
        private int _groups = 1, _group, _runs = 1, _run;
        private DateTime _last = DateTime.MinValue;

        private static readonly Color CBuild = Color.FromArgb(255, 214, 0);
        // one colour per kind of piece (the same in every run)
        public const string KDiaphragm = "Diaphragm", KNear = "Diaphragm - D1 - D2", KSpan = "Span", KInternal = "Internal diaphragm";
        private static readonly Dictionary<string, Color> KindCol = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
        {
            [KDiaphragm] = Color.FromArgb(196, 64, 64), [KNear] = Color.FromArgb(0, 160, 175), [KSpan] = Color.FromArgb(40, 116, 210),
            [KInternal] = Color.FromArgb(140, 98, 210)
        };
        internal static Color KColor(string kind)
        {
            if (kind == null) return Pal[0];
            if (KindCol.TryGetValue(kind, out Color c)) return c;
            string k = kind.ToLowerInvariant();
            if (k.Contains("corbel")) return Color.FromArgb(166, 104, 58);
            if (k.Contains("outrig")) return Color.FromArgb(206, 84, 136);
            if (k.Contains("barrier") || k.Contains("parapet")) return Color.FromArgb(132, 146, 160);
            if (k.Contains("asphalt") || k.Contains("wearing")) return Color.FromArgb(84, 84, 92);
            int h = 0; foreach (char ch in kind) h = h * 31 + ch;
            return Pal[(Math.Abs(h) % (Pal.Length - 1)) + 1];
        }
        private static readonly Color[] Pal =
        {
            Color.FromArgb(30, 110, 200), Color.FromArgb(120, 135, 150), Color.FromArgb(70, 70, 78), Color.FromArgb(160, 95, 50),
            Color.FromArgb(124, 92, 196), Color.FromArgb(46, 160, 90), Color.FromArgb(200, 70, 120), Color.FromArgb(0, 150, 170)
        };
        private static Color FamColor(int g) => Pal[Math.Abs(g) % Pal.Length];

        public static void Start(BridgeExcel bx, int groups, List<string> names = null)
        {
            try
            {
                if (Current != null) { Current._done = true; Current.Close(); }
                Current = new DeckProgress(bx, names) { _groups = Math.Max(1, groups), _running = names == null };
                Current.Show();
                Current.Pump(true);
            }
            catch { Current = null; }
        }

        private DeckProgress(BridgeExcel bx, List<string> names)
        {
            Text = "AB Bridges - Create Deck";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1080, 680);
            Brand.SetIcon(this);
            MinimumSize = new Size(780, 440);
            Font = LinkTheme.Body;
            BackColor = LinkTheme.Page;
            ShowInTaskbar = true;
            _names = names != null ? new List<string>(names) : new List<string>();
            if (bx != null) SetStations(bx);

            var right = new Panel { Dock = DockStyle.Right, Width = 330, Padding = new Padding(12), BackColor = LinkTheme.Page };
            _lGroup = new Label { Dock = DockStyle.Top, Height = 26, Font = ABBridgesRevit.Ui.F(Font.FontFamily, 11f, FontStyle.Bold), Text = names == null ? "Starting…" : "Ready - press Create" };
            _lStep = new StepTicker { Dock = DockStyle.Fill };       // the steps take the whole panel; % / bar / colours at the bottom
            if (names != null && names.Count > 0) _lStep.Text = $"{_names.Count} famil{(_names.Count == 1 ? "y" : "ies")}: " + string.Join(", ", _names);
            _lPct = new Label { Dock = DockStyle.Bottom, Height = 40, Font = ABBridgesRevit.Ui.F(Font.FontFamily, 20f, FontStyle.Bold), ForeColor = Brand.Navy, Text = "0 %" };
            _bar = new ProgressBar { Dock = DockStyle.Bottom, Height = 16, Maximum = 1000 };
            _legend = new LegendBar(this) { Dock = DockStyle.Bottom, Height = 44 };
            _report = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Visible = false, Font = ABBridgesRevit.Ui.F("Consolas", 8.5f), BackColor = Color.White };

            _close = new ABBridgesRevit.AbButton { Dock = DockStyle.Bottom, Height = 32, Text = "Close", Enabled = names != null };
            _close.Click += (s, e) => { if (!_running && !_done) _ask = Ask.Cancel; Close(); };
            _show = new ABBridgesRevit.AbButton { Dock = DockStyle.Bottom, Height = 32, Text = "Show Family", Visible = false };
            _show.Click += (s, e) => { _showAct?.Invoke(); _done = true; try { Close(); } catch { } };   // closes like Close, then Level 1 + select + zoom
            _create = new ABBridgesRevit.AbButton { Dock = DockStyle.Bottom, Height = 36, Text = "Create", Visible = names != null, BackColor = Brand.Navy, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            _create.Click += (s, e) => { Log($"Create click (ask {_ask}, running {_running})"); _ask = Ask.Create; };
            _back = new ABBridgesRevit.AbButton { Dock = DockStyle.Bottom, Height = 32, Text = "‹  Back", Visible = names != null };
            _back.Click += (s, e) => { Log("Back click"); _ask = Ask.Back; };

            // top: the family being built; the steps (or the report at the end) fill the middle;
            // bottom up: the buttons, then the colours, the bar and the %
            right.Controls.Add(_report);
            right.Controls.Add(_lStep);
            right.Controls.Add(_lGroup);
            right.Controls.Add(_lPct);
            right.Controls.Add(_bar);
            right.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 4 });
            right.Controls.Add(_legend);
            right.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 10 });
            right.Controls.Add(_create);
            right.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 6 });
            right.Controls.Add(_back);
            right.Controls.Add(_show);
            right.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 6 });
            right.Controls.Add(_close);

            var left = new Panel { Dock = DockStyle.Fill };
            _page2 = new Panel { Dock = DockStyle.Fill };
            _plan = new PlanBox(this) { Dock = DockStyle.Fill };
            _xray = new CheckBox { Text = "See-through (the voids)", Checked = true, AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(8, 4, 0, 0) };
            _xray.CheckedChanged += (s, e) => _plan.Invalidate();
            left.Controls.Add(_plan);
            left.Controls.Add(_xray);
            _page2.Controls.Add(left);
            _page2.Controls.Add(right);
            Controls.Add(_page2);
            _head = new PagesHeader("Create Deck", "Bridge and families", "Pieces", "3D") { Active = 2 };
            _head.PageClicked += i =>
            {
                if (_running || _done || _page1 == null) return;
                bool on1 = _page1.Visible, onP = _pageP != null && _pageP.Visible, on3 = _page2.Visible;
                if (i == 0) { if (on3) { _backTo = 1; _ask = Ask.Back; } else if (onP) ShowPage(1); }
                else if (i == 1) { if (on1) _form?.PressNext(); else if (on3) { _backTo = 2; _ask = Ask.Back; } }
                else if (i == 2) { if (onP) To3D(); else if (on1) _form?.PressNext(); }
            };
            Controls.Add(_head);
            FormClosing += (s, e) =>
            {
                if (_running && !_done && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
                if (!_running && !_done && _ask == Ask.None) _ask = Ask.Cancel;
            };
            FormClosed += (s, e) => { if (Current == this) Current = null; };
        }

        private void SetStations(BridgeExcel bx)
        {
            _st = bx.Stations.Values.Where(r => r.HasPoints).OrderBy(r => r.No).ToList();
            _ix.Clear();
            for (int i = 0; i < _st.Count; i++) _ix[_st[i].No] = i;
        }

        // ---------------------------------------------------------------- page 1: the bridge and the families
        // the Create Deck form inside this window; Next shows the 3D of the bridge chosen (nothing built yet)
        public static void Open(CreateForm form)
        {
            try
            {
                if (Current != null) { Current._done = true; Current.Close(); }
                var p = new DeckProgress(null, new List<string>());
                Current = p;
                p._form = form;
                form.TopLevel = false; form.FormBorderStyle = FormBorderStyle.None; form.Embedded = true;
                p._page1 = new Panel { Dock = DockStyle.Fill, BackColor = LinkTheme.Page };
                form.Dock = DockStyle.Fill;                    // the cards across the whole page
                p._page1.Controls.Add(form);
                p._foot1 = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Color.White };
                var next = new LinkButton("Next  ›", 0, 9, 120, LinkLook.Primary) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
                var close = new LinkButton("Close", 0, 9, 90) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
                next.Click += (s, e) => form.PressNext();
                close.Click += (s, e) => { p._ask = Ask.Cancel; p.Close(); };
                p._foot1.Controls.AddRange(new Control[] { next, close });
                p._foot1.Layout += (s, e) => { close.Left = p._foot1.Width - 102; next.Left = close.Left - 128; };
                p.Controls.Add(p._page1);
                p.Controls.Add(p._foot1);
                p._page1.BringToFront();
                p._head.SendToBack();
                p.BuildPiecesPage();
                form.NextPressed += () => p.ToPieces();
                form.Show();
                p.ShowPage(1);
                p.Show();
                DarkMode.Apply(p);
            }
            catch (Exception ex) { Log("Open failed: " + ex); Current = null; }
        }

        // 1 = bridge and families, 2 = pieces, 3 = 3D
        private void ShowPage(int page)
        {
            if (_page1 != null) { _page1.Visible = page == 1; _foot1.Visible = page == 1; }
            if (_pageP != null) _pageP.Visible = page == 2;
            _page2.Visible = page == 3;
            _head.Active = page - 1; _head.Invalidate();
        }

        // ---------------------------------------------------------------- page 2: the pieces of the deck
        private void BuildPiecesPage()
        {
            _pageP = new Panel { Dock = DockStyle.Fill, BackColor = LinkTheme.Page, Visible = false, Padding = new Padding(16, 10, 16, 0) };
            _pTitle = new Label { Dock = DockStyle.Top, Height = 46, Font = LinkTheme.Bold };
            _pbox = new PiecesBox { Dock = DockStyle.Fill };
            _pbox.Changed += () => UpdatePiecesTitle();
            // one piece: the whole bridge from the first station to the last (unticked: the pieces before come back)
            _one = new CheckBox { Text = "1 Piece", AutoSize = true, Font = LinkTheme.Bold, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _one.CheckedChanged += (s, e) =>
            {
                if (_syncOne) return;
                var st = DeckStations();
                if (st.Count < 2) return;
                if (_one.Checked)
                {
                    _before = _pcs?.Select(x => new PieceSpec { From = x.From, To = x.To, Cut = x.Cut }).ToList();
                    _pcs = new List<PieceSpec> { new PieceSpec { From = st[0].No, To = st[st.Count - 1].No, Cut = true } };
                }
                else _pcs = _before ?? DeckBuilder.DefaultPieces(st);
                _pbox.Set(st, _pcs);
                UpdatePiecesTitle();
            };
            _pTitle.Controls.Add(_one);
            _pTitle.Layout += (s, e) => _one.Location = new Point(_pTitle.Width - _one.Width - 6, 4);
            var foot = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Color.White };
            var next = new LinkButton("Next  ›", 0, 9, 120, LinkLook.Primary) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            var back = new LinkButton("‹  Back", 0, 9, 100) { Anchor = AnchorStyles.Top | AnchorStyles.Right };
            var reset = new LinkButton("Reset", 12, 9, 90);
            next.Click += (s, e) => To3D();
            back.Click += (s, e) => ShowPage(1);
            reset.Click += (s, e) => { if (_form?.Excel != null) { SetOne(false); _pcs = DeckBuilder.DefaultPieces(DeckStations()); _pbox.Set(DeckStations(), _pcs); UpdatePiecesTitle(); } };
            foot.Controls.AddRange(new Control[] { next, back, reset });
            foot.Layout += (s, e) => { next.Left = foot.Width - 132; back.Left = next.Left - 112; };
            _pageP.Controls.Add(_pbox);
            _pageP.Controls.Add(_pTitle);
            _pageP.Controls.Add(foot);
            Controls.Add(_pageP);
            _pageP.BringToFront();
            _head.SendToBack();
        }

        // the deck stations (no corbels: no deck over the corbels)
        private List<StationRow> DeckStations() =>
            _form?.Excel == null ? new List<StationRow>() :
            _form.Excel.Stations.Values.Where(r => r.HasPoints && r.Type != "Corbel").OrderBy(r => r.No).ToList();

        // Next on page 1: the pieces, from the default every time (nothing kept)
        private void ToPieces()
        {
            Log("ToPieces");
            if (_form?.Excel == null) return;
            var st = DeckStations();
            SetOne(false);
            _before = null;
            _pcs = DeckBuilder.DefaultPieces(st);
            _pbox.Set(st, _pcs);
            UpdatePiecesTitle();
            ShowPage(2);
        }

        private CheckBox _one;
        private bool _syncOne;
        private List<PieceSpec> _before;
        private void SetOne(bool on) { if (_one == null) return; _syncOne = true; _one.Checked = on; _syncOne = false; }
        private void UpdatePiecesTitle()
        {
            string fam = _form?.Chosen.Select(g => g.FamilyName).FirstOrDefault() ?? "";
            _pTitle.Text = $"Pieces of the deck - {fam}  ({_pcs?.Count ?? 0} piece{((_pcs?.Count ?? 0) == 1 ? "" : "s")})\r\n" +
                           "Drag the end of a piece to move it · drag a piece down to delete it (it joins the piece before) · ☑ Cut = the voids cut the solid;  ☐ = made, no cut.";
            _pbox.Invalidate();
        }

        // Next on page 1: the 3D of the chosen bridge, nothing built (Create / Back)
        private void To3D()
        {
            Log("To3D");
            if (_form?.Excel == null) return;
            SetStations(_form.Excel);
            _names = _form.Chosen.Select(g => g.FamilyName).ToList();
            _groups = Math.Max(1, _names.Count);
            _prof.Clear(); _pieces.Clear(); _kinds.Clear(); _solidAt.Clear(); _now = null;
            _bar.Value = 0; _lPct.Text = "0 %";
            _lGroup.Text = "Ready - press Create";
            _lStep.Clear();
            _lStep.Text = $"{_names.Count} famil{(_names.Count == 1 ? "y" : "ies")}: " + string.Join(", ", _names);
            _create.Visible = _back.Visible = true; _close.Enabled = true;
            _legend.Invalidate();
            ShowPage(3);
            _plan.Invalidate();
        }

        // ---------------------------------------------------------------- Create / Back (nothing built before)
        // a small log of the Create Deck window (%LOCALAPPDATA%\ABBridges\deck_ui.log)
        internal static void Log(string m)
        {
            try
            {
                string d = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABBridges");
                System.IO.Directory.CreateDirectory(d);
                System.IO.File.AppendAllText(System.IO.Path.Combine(d, "deck_ui.log"), DateTime.Now.ToString("HH:mm:ss.fff") + "  " + m + Environment.NewLine);
            }
            catch { }
        }

        public static Ask WaitForCreate()
        {
            var p = Current;
            if (p == null) return Ask.Create;
            try { p.Activate(); } catch { }
            Ask a;
            while (true)
            {
                while (p._ask == Ask.None && !p.IsDisposed)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(15);
                }
                a = p.IsDisposed && p._ask == Ask.None ? Ask.Cancel : p._ask;
                Log($"WaitForCreate: {a}");
                // the families page is in this window: Back shows it again (nothing closes)
                if (a == Ask.Back && p._page1 != null && !p.IsDisposed) { p._ask = Ask.None; p.ShowPage(p._pageP != null ? p._backTo : 1); p._backTo = 2; continue; }
                break;
            }
            if (a == Ask.Create && !p.IsDisposed)
            {
                p._running = true;
                p._create.Visible = p._back.Visible = false;
                p._close.Enabled = false;
                p._lGroup.Text = "Starting…";
                p.Pump(true);
            }
            return a;
        }

        public static void CloseNow()
        {
            var p = Current; if (p == null) return;
            p._done = true;
            try { p.Close(); } catch { }
            Current = null;
        }

        // ---------------------------------------------------------------- reporting (static: nothing happens without a window)
        public static void Group(int index, string name)
        {
            var p = Current; if (p == null) return;
            p._group = index; p._run = 0; p._runs = 1;
            p._lGroup.Text = $"Family {index + 1} of {p._groups}: {name}";
            if (p._names.Count <= index) { while (p._names.Count < index) p._names.Add(""); p._names.Add(name); }
            p._legend.Invalidate();
            p.Set(0, "Reading the profiles…", true);
        }

        public static void Runs(int run, int count)
        {
            var p = Current; if (p == null) return;
            p._run = run; p._runs = Math.Max(1, count);
        }

        // f: 0..1 inside the current run
        public static void Step(double f, string text) => Current?.Set(f, text, false);

        public static void Piece(int fromNo, int toNo, int state, string kind = null)
        {
            var p = Current; if (p == null) return;
            if (!p._ix.TryGetValue(fromNo, out int a) || !p._ix.TryGetValue(toNo, out int b)) return;
            if (a > b) (a, b) = (b, a);
            int g = p._group;
            int k = p._pieces.FindIndex(x => x.g == g && x.a == a && x.b == b);
            if (k >= 0) { var o = p._pieces[k]; if (o.state < state) p._pieces[k] = (g, a, b, state, kind ?? o.kind); }
            else p._pieces.Add((g, a, b, state, kind));
            if (state >= 1 && !p._solidAt.ContainsKey((g, a, b))) p._solidAt[(g, a, b)] = DateTime.Now;
            p._now = state == 0 ? (g, a, b) : ((int, int, int)?)null;
            if (kind != null && !p._kinds.Contains(kind)) { p._kinds.Add(kind); p._legend.Invalidate(); }
            p._plan.Invalidate();
        }

        // the profiles of the current family, read from the family (feet, origin moved): kept as offsets from L (m)
        public static void Profiles(List<(int no, XYZ l, List<XYZ> outer, List<List<XYZ>> voids)> rows)
        {
            var p = Current; if (p == null) return;
            const double M = 0.3048;
            List<double[]> Off(List<XYZ> loop, XYZ l) => loop.Select(q => new[] { (q.X - l.X) * M, (q.Y - l.Y) * M, (q.Z - l.Z) * M }).ToList();
            if (!p._prof.TryGetValue(p._group, out var d)) { d = new Dictionary<int, Prof>(); p._prof[p._group] = d; }
            foreach (var r in rows)
            {
                if (!p._ix.TryGetValue(r.no, out int i) || r.outer == null || r.outer.Count < 3) continue;
                d[i] = new Prof { Outer = Off(r.outer, r.l), Voids = (r.voids ?? new List<List<XYZ>>()).Where(v => v != null && v.Count >= 3).Select(v => Off(v, r.l)).ToList() };
            }
            p._plan.Invalidate();
            p.Pump(true);
        }

        public static void SetShow(Action a)
        {
            var p = Current; if (p == null) return;
            p._showAct = a;
        }

        // after the families: saving, loading, placing (overall 0.9 .. 1)
        public static void Tail(double f, string text)
        {
            var p = Current; if (p == null) return;
            p._lGroup.Text = "Finishing";
            p.Overall(0.9 + 0.1 * Math.Max(0, Math.Min(1, f)), text, true);
        }

        public static bool Finish(string report)
        {
            var p = Current; if (p == null) return false;
            p._done = true; p._running = false; p._now = null;
            p._orbitStart = DateTime.Now;                      // one slow turn round the finished bridge
            p.Overall(1, "Done.", true);
            p._lStep.Finish();
            p._lGroup.Text = "Create Deck - done";
            p._report.Text = (report ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            p._report.Visible = true;
            p._lStep.Visible = false;                                   // the report takes the place of the steps
            p._create.Visible = p._back.Visible = false;
            p._close.Enabled = true;
            if (p._showAct != null) { p._show.Visible = true; p._show.Enabled = true; }
            DarkMode.Apply(p);
            try { p.Activate(); } catch { }
            p.Pump(true);
            return true;
        }

        private void Set(double f, string text, bool force)
        {
            f = Math.Max(0, Math.Min(1, f));
            double inGroup = (_run + f) / _runs;
            Overall(0.9 * (_group + inGroup) / _groups, text, force);
        }

        private void Overall(double v, string text, bool force)
        {
            int n = (int)Math.Round(Math.Max(0, Math.Min(1, v)) * 1000);
            if (n > _bar.Value || force) _bar.Value = Math.Max(_bar.Value, Math.Min(1000, n));
            _lPct.Text = (_bar.Value / 10) + " %";
            if (text != null) _lStep.Text = text;
            Pump(force);
        }

        private void Pump(bool force)
        {
            if (!force && (DateTime.Now - _last).TotalMilliseconds < 60) return;
            _last = DateTime.Now;
            try { Refresh(); Application.DoEvents(); } catch { }
        }

        // ---------------------------------------------------------------- the steps: lines rising from below
        // the new step comes in at the bottom and pushes the others up; the older the paler; the oldest fades out at the top
        private sealed class StepTicker : Control
        {
            private readonly List<string> _lines = new List<string>();
            private DateTime _pushed = DateTime.MinValue;
            private bool _finished;
            private readonly Timer _t = new Timer { Interval = 30 };
            private const int Lh = 19;
            private int Rows => Math.Max(6, (Height - 4) / Lh);      // as many lines as the panel holds

            public StepTicker()
            {
                DoubleBuffered = true;
                _t.Tick += (s, e) => { if ((DateTime.Now - _pushed).TotalMilliseconds < 300) Invalidate(); };
                _t.Start();
                Disposed += (s, e) => _t.Dispose();
            }

            public override string Text
            {
                get => _lines.Count > 0 ? _lines[_lines.Count - 1] : "";
                set
                {
                    if (string.IsNullOrEmpty(value) || (_lines.Count > 0 && _lines[_lines.Count - 1] == value)) return;
                    _lines.Add(value);
                    while (_lines.Count > Math.Max(Rows, 40) + 1) _lines.RemoveAt(0);
                    _pushed = DateTime.Now; _finished = false;
                    Invalidate();
                }
            }

            public void Finish() { _finished = true; Invalidate(); }
            public void Clear() { _lines.Clear(); Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Parent?.BackColor ?? BackColor);
                double t = Math.Min(1, (DateTime.Now - _pushed).TotalMilliseconds / 260.0);
                t = 1 - (1 - t) * (1 - t);                                  // ease out
                float slide = (float)((1 - t) * Lh);
                bool dark = DarkMode.Dark;
                Color ink = dark ? Color.FromArgb(235, 240, 248) : Color.FromArgb(30, 40, 55);
                for (int k = 0; k < _lines.Count; k++)
                {
                    int fromBottom = _lines.Count - 1 - k;                 // 0 = the newest
                    float y = Height - Lh - 2 - fromBottom * Lh + slide;
                    if (y < -Lh) continue;
                    double fade = Math.Max(0.25, 1 - fromBottom * (0.75 / Math.Max(1, Rows)));
                    if (fromBottom >= Rows) fade *= 1 - t;                  // the one leaving at the top
                    if (fromBottom == 0) fade *= t;                         // the new one comes in
                    int a = (int)(255 * Math.Max(0, Math.Min(1, fade)));
                    if (a < 8) continue;
                    bool newest = fromBottom == 0 && !_finished;
                    string mark = newest ? "▸ " : "✓ ";
                    Color c = Color.FromArgb(a, newest ? ink : (dark ? Color.FromArgb(150, 165, 185) : Color.FromArgb(110, 118, 130)));
                    using (var br = new SolidBrush(c))
                    using (var f = ABBridgesRevit.Ui.F(Font.FontFamily, newest ? 9.5f : 9f, newest ? FontStyle.Bold : FontStyle.Regular))
                        g.DrawString(mark + _lines[k], f, br, new RectangleF(2, y, Width - 4, Lh), new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
                }
            }
        }

        // ---------------------------------------------------------------- legend: the families and their colours
        private sealed class LegendBar : Control
        {
            private readonly DeckProgress _p;
            public LegendBar(DeckProgress p) { _p = p; DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent?.BackColor ?? BackColor);
                var items = new List<(Color, string)> { (CBuild, "building") };
                foreach (string kd in _p._kinds) items.Add((KColor(kd), kd));
                int x = 0, y = 3;
                foreach (var (c, t) in items)
                {
                    int w = 16 + TextRenderer.MeasureText(t, Font).Width + 10;
                    if (x > 0 && x + w > Width) { x = 0; y += 18; }
                    using (var b = new SolidBrush(c)) e.Graphics.FillRectangle(b, x, y + 2, 12, 12);
                    TextRenderer.DrawText(e.Graphics, t, Font, new Point(x + 16, y), DarkMode.Dark ? Color.Gainsboro : Color.DimGray);
                    x += w;
                }
                int need = y + 20;
                if (Height != need) Height = need;
            }
        }

        // ---------------------------------------------------------------- the deck in 3D: hologram -> concrete
        // still to build: a glowing hologram (cyan); building now: orange; built: concrete (fades in from the hologram).
        // The camera turns with the mouse (left: turn, right: move, wheel: zoom, double click: back), the cross
        // sections are drawn larger than true (else a 100 m deck is a line), the length is true.
        private sealed class PlanBox : Control
        {
            private readonly DeckProgress _p;
            private double _yaw = -0.45, _pitch = 0.42, _zoom = 1;
            private float _panX, _panY;
            private Point _m; private MouseButtons _btn;
            private readonly Timer _tick = new Timer { Interval = 40 };

            private static readonly Color Holo = Color.FromArgb(0, 210, 240), HoloDim = Color.FromArgb(0, 120, 160);
            private static readonly Color Concrete = Color.FromArgb(168, 172, 178);

            public PlanBox(DeckProgress p)
            {
                _p = p; DoubleBuffered = true; ResizeRedraw = true;
                _tick.Tick += (s, e) => { if (Animating()) Invalidate(); };
                _tick.Start();
                MouseDown += (s, e) => { _m = e.Location; _btn = e.Button; Focus(); _p._orbitStart = DateTime.MinValue; };
                MouseUp += (s, e) => _btn = MouseButtons.None;
                MouseMove += (s, e) =>
                {
                    if (_btn == MouseButtons.None) return;
                    int dx = e.X - _m.X, dy = e.Y - _m.Y; _m = e.Location;
                    if (_btn == MouseButtons.Left) { _yaw += dx * 0.008; _pitch = Math.Max(-0.2, Math.Min(1.45, _pitch + dy * 0.006)); }
                    else { _panX += dx; _panY += dy; }
                    Invalidate();
                };
                MouseWheel += (s, e) => { _zoom = Math.Max(0.3, Math.Min(12, _zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15))); Invalidate(); };
                DoubleClick += (s, e) => { _yaw = -0.45; _pitch = 0.42; _zoom = 1; _panX = _panY = 0; Invalidate(); };
                Disposed += (s, e) => _tick.Dispose();
            }

            private bool Animating()
            {
                if (_p._orbitStart != DateTime.MinValue) return true;
                if (_p._now != null) return true;
                DateTime t = DateTime.Now;
                return _p._solidAt.Values.Any(v => (t - v).TotalMilliseconds < 700);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                bool dark = DarkMode.Dark, see = _p._xray.Checked;
                Color bg = dark ? Color.FromArgb(14, 20, 30) : Color.FromArgb(232, 237, 243);
                g.Clear(bg);
                var st = _p._st;
                int n = st.Count;
                if (n < 2) return;
                DateTime now = DateTime.Now;

                // the final turn
                double yaw = _yaw;
                if (_p._orbitStart != DateTime.MinValue)
                {
                    double f = (now - _p._orbitStart).TotalSeconds / 7.0;
                    if (f >= 1) { _p._orbitStart = DateTime.MinValue; }
                    else yaw = _yaw + 2 * Math.PI * (1 - Math.Cos(f * Math.PI)) / 2;
                }

                // frame: x along the bridge, y across (left), z up; every station: its loops (m) per family
                double cx0 = (st[0].LX + st[0].RX) / 2, cy0 = (st[0].LY + st[0].RY) / 2;
                double dx = (st[n - 1].LX + st[n - 1].RX) / 2 - cx0, dy = (st[n - 1].LY + st[n - 1].RY) / 2 - cy0;
                double dl = Math.Sqrt(dx * dx + dy * dy); if (dl < 1e-6) { dx = 1; dy = 0; dl = 1; }
                dx /= dl; dy /= dl;
                double nx = -dy, ny = dx;
                var groups = _p._prof.Keys.OrderBy(q => q).ToList();
                double[] Wd(StationRow s, double[] o) => new[] { s.LX + o[0], s.LY + o[1], s.LZ + o[2] };
                List<double[]> Loop(int gi, int i) => _p._prof.TryGetValue(gi, out var d) && d.TryGetValue(i, out var pr) ? pr.Outer.Select(o => Wd(st[i], o)).ToList() : null;
                List<List<double[]>> Voids(int gi, int i) => _p._prof.TryGetValue(gi, out var d) && d.TryGetValue(i, out var pr) ? pr.Voids.Select(v => v.Select(o => Wd(st[i], o)).ToList()).ToList() : new List<List<double[]>>();
                List<double[]> Slab(int i)
                {
                    StationRow s = st[i];
                    return new List<double[]> { new[] { s.LX, s.LY, s.LZ }, new[] { s.RX, s.RY, s.RZ }, new[] { s.RX, s.RY, s.RZ - 0.3 }, new[] { s.LX, s.LY, s.LZ - 0.3 } };
                }

                var cen = new double[n][];
                double depth = 0.5, width = 0.5, zmin = double.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    var pts = new List<double[]>(Slab(i));
                    foreach (int gi in groups) { var l = Loop(gi, i); if (l != null) pts.AddRange(l); }
                    double z1 = pts.Max(q => q[2]), z0 = pts.Min(q => q[2]);
                    StationRow s = st[i];
                    cen[i] = new[] { (s.LX + s.RX) / 2, (s.LY + s.RY) / 2, (z1 + z0) / 2 };
                    depth = Math.Max(depth, z1 - z0);
                    double yl = pts.Min(q => (q[0] - cen[i][0]) * nx + (q[1] - cen[i][1]) * ny), yr = pts.Max(q => (q[0] - cen[i][0]) * nx + (q[1] - cen[i][1]) * ny);
                    width = Math.Max(width, yr - yl);
                }
                double len = Math.Max(1, ((st[n - 1].LX + st[n - 1].RX) / 2 - cx0) * dx + ((st[n - 1].LY + st[n - 1].RY) / 2 - cy0) * dy);
                double F = Math.Max(1, Math.Min(30, Math.Min(0.07 * len / depth, 0.16 * len / width)));

                // world (m) -> exaggerated local (x along, y across, z up), centred on the bridge
                double[] Ex(double[] w, int i)
                {
                    double x = (w[0] - cx0) * dx + (w[1] - cy0) * dy - len / 2;
                    double y = (w[0] - cx0) * nx + (w[1] - cy0) * ny;
                    double yc = (cen[i][0] - cx0) * nx + (cen[i][1] - cy0) * ny;
                    return new[] { x, yc + F * (y - yc), F * (w[2] - cen[i][2]) + (cen[i][2] - cen[0][2]) };
                }
                for (int i = 0; i < n; i++) foreach (var w in Slab(i)) zmin = Math.Min(zmin, Ex(w, i)[2]);
                foreach (int gi in groups) for (int i = 0; i < n; i++) { var l = Loop(gi, i); if (l != null) foreach (var w in l) zmin = Math.Min(zmin, Ex(w, i)[2]); }
                double ground = zmin - 0.07 * len;

                // camera: turn round z, tilt; orthographic, fitted to the bridge
                double cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(_pitch), sp = Math.Sin(_pitch);
                double scale = Math.Min(Width / (len * 1.15), Height / (len * 0.55)) * _zoom;
                float ox = Width / 2f + _panX, oy = Height * 0.48f + _panY;
                PointF S(double[] l, out double depthKey)
                {
                    double x1 = l[0] * cy - l[1] * sy, y1 = l[0] * sy + l[1] * cy, z1 = l[2] - ground * 0.5;
                    depthKey = y1 * cp - z1 * sp;
                    return new PointF((float)(ox + x1 * scale), (float)(oy - (z1 * cp + y1 * sp) * scale));
                }
                PointF SP(double[] l) => S(l, out _);
                PointF Pw(double[] w, int i) => SP(Ex(w, i));

                // the ground: a grid
                using (var gp = new Pen(dark ? Color.FromArgb(30, 44, 62) : Color.FromArgb(205, 213, 224), 1f))
                {
                    double gs = len / 14, gw = len * 0.75;
                    for (double a = -gw; a <= gw + 1e-6; a += gs)
                    {
                        g.DrawLine(gp, SP(new[] { a, -gw * 0.6, ground }), SP(new[] { a, gw * 0.6, ground }));
                        if (Math.Abs(a) <= gw * 0.6 + 1e-6) g.DrawLine(gp, SP(new[] { -gw, a, ground }), SP(new[] { gw, a, ground }));
                    }
                }

                // the piers under the axes (ghost columns)
                var axes = Enumerable.Range(0, n).Where(i => string.Equals(st[i].Type, "Axis", StringComparison.OrdinalIgnoreCase)).ToList();
                using (var pb = new SolidBrush(dark ? Color.FromArgb(150, 44, 58, 76) : Color.FromArgb(150, 170, 180, 194)))
                    foreach (int i in axes)
                    {
                        double[] c = Ex(new[] { cen[i][0], cen[i][1], cen[i][2] }, i);
                        double bottom = zmin, hw = width * F * 0.12, hd = len * 0.006;
                        var q = new[] { new[] { c[0] - hd, c[1] - hw, ground }, new[] { c[0] + hd, c[1] - hw, ground }, new[] { c[0] + hd, c[1] - hw, bottom }, new[] { c[0] - hd, c[1] - hw, bottom } };
                        var q2 = new[] { new[] { c[0] - hd, c[1] + hw, ground }, new[] { c[0] - hd, c[1] - hw, ground }, new[] { c[0] - hd, c[1] - hw, bottom }, new[] { c[0] - hd, c[1] + hw, bottom } };
                        g.FillPolygon(pb, q.Select(SP).ToArray());
                        g.FillPolygon(pb, q2.Select(SP).ToArray());
                    }

                // the state of every segment i -> i+1 per family
                (int s, string kind, double fade) StateOf(int gi, int i)
                {
                    int best = -1; string kind = null; double fade = 1;
                    foreach (var (pg, a, b, s, kd) in _p._pieces.ToList())
                        if (pg == gi && i >= a && i + 1 <= b && s > best)
                        {
                            best = s; kind = kd;
                            fade = s >= 1 && _p._solidAt.TryGetValue((pg, a, b), out DateTime t0) ? Math.Min(1, (now - t0).TotalMilliseconds / 600.0) : 1;
                        }
                    return (best, kind, fade);
                }
                Color KindTint(string kind, int gi)
                {
                    Color k = KColor(kind ?? (gi < _p._names.Count ? _p._names[gi] : null));
                    return Color.FromArgb((Concrete.R * 3 + k.R) / 4, (Concrete.G * 3 + k.G) / 4, (Concrete.B * 3 + k.B) / 4);
                }

                // faces (concrete) and wires (hologram / building)
                var faces = new List<(double key, PointF[] pts, Color c)>();
                var voidFaces = new List<(double key, PointF[] pts)>();
                var holo = new List<(PointF a, PointF b, Color c, float w)>();
                foreach (int gi in (groups.Count > 0 ? groups : new List<int> { -1 }))
                    for (int i = 0; i < n - 1; i++)
                    {
                        var (s, kind, fade) = gi < 0 ? (-1, (string)null, 1.0) : StateOf(gi, i);
                        var A = gi < 0 ? null : Loop(gi, i); var B = gi < 0 ? null : Loop(gi, i + 1);
                        if (A == null || B == null) { A = Slab(i); B = Slab(i + 1); if (gi > 0) continue; }
                        bool same = A.Count == B.Count;
                        if (s >= 1 && same)
                        {
                            Color c0 = KindTint(kind, gi);
                            for (int q = 0; q < A.Count; q++)
                            {
                                double[] a0 = Ex(A[q], i), a1 = Ex(A[(q + 1) % A.Count], i), b0 = Ex(B[q], i + 1), b1 = Ex(B[(q + 1) % B.Count], i + 1);
                                // light: the face normal (exaggerated frame) against a light from above-left
                                double ux = b0[0] - a0[0], uy = b0[1] - a0[1], uz = b0[2] - a0[2], vx = a1[0] - a0[0], vy = a1[1] - a0[1], vz = a1[2] - a0[2];
                                double fx = uy * vz - uz * vy, fy = uz * vx - ux * vz, fz = ux * vy - uy * vx, fl = Math.Sqrt(fx * fx + fy * fy + fz * fz);
                                double lt = fl < 1e-12 ? 0.7 : 0.55 + 0.45 * Math.Abs((fx * 0.3 + fy * 0.4 + fz * 0.86) / fl);
                                PointF p0 = S(a0, out double k0), p1 = S(a1, out double k1), p2 = S(b1, out double k2), p3 = S(b0, out double k3);
                                int al = (int)(255 * fade);
                                faces.Add(((k0 + k1 + k2 + k3) / 4, new[] { p0, p1, p2, p3 },
                                    Color.FromArgb(al, Math.Min(255, (int)(c0.R * lt)), Math.Min(255, (int)(c0.G * lt)), Math.Min(255, (int)(c0.B * lt)))));
                            }
                            if (see && s >= 2)
                            {
                                var va = Voids(gi, i); var vb = Voids(gi, i + 1);
                                if (va.Count == vb.Count)
                                    for (int v = 0; v < va.Count; v++)
                                        if (va[v].Count == vb[v].Count)
                                            for (int q = 0; q < va[v].Count; q++)
                                            {
                                                PointF p0 = S(Ex(va[v][q], i), out double k0), p1 = S(Ex(va[v][(q + 1) % va[v].Count], i), out double k1);
                                                PointF p2 = S(Ex(vb[v][(q + 1) % vb[v].Count], i + 1), out double k2), p3 = S(Ex(vb[v][q], i + 1), out double k3);
                                                voidFaces.Add(((k0 + k1 + k2 + k3) / 4, new[] { p0, p1, p2, p3 }));
                                            }
                            }
                        }
                        // the hologram: still to build, or fading out under the concrete
                        if (s < 1 || fade < 1)
                        {
                            Color hc = s == 0 ? CBuild : Holo;
                            int al = s >= 1 ? (int)(200 * (1 - fade)) : 200;
                            int m = Math.Min(A.Count, B.Count);
                            for (int q = 0; q < m; q++) holo.Add((Pw(A[q], i), Pw(B[q], i + 1), Color.FromArgb(al, hc), s == 0 ? 1.6f : 1f));
                            if (i % 3 == 0 || s == 0) for (int q = 0; q < A.Count; q++) holo.Add((Pw(A[q], i), Pw(A[(q + 1) % A.Count], i), Color.FromArgb(al, s == 0 ? CBuild : HoloDim), 1f));
                            if (gi >= 0 && (i % 3 == 0 || s == 0))
                                foreach (var v in Voids(gi, i)) for (int q = 0; q < v.Count; q++) holo.Add((Pw(v[q], i), Pw(v[(q + 1) % v.Count], i), Color.FromArgb(al / 2, HoloDim), 1f));
                        }
                    }

                // draw: glow under the hologram, the concrete far -> near, the voids, the hologram on top
                foreach (var h in holo) using (var gl = new Pen(Color.FromArgb(h.c.A / 5, h.c), h.w * 5)) g.DrawLine(gl, h.a, h.b);
                if (see)
                {
                    foreach (var f in voidFaces.OrderByDescending(x => x.key)) using (var vb = new SolidBrush(Color.FromArgb(230, 10, 14, 22))) g.FillPolygon(vb, f.pts);
                    foreach (var f in faces.OrderByDescending(x => x.key)) using (var b = new SolidBrush(Color.FromArgb(Math.Min((int)f.c.A, 170), f.c))) g.FillPolygon(b, f.pts);
                }
                else foreach (var f in faces.OrderByDescending(x => x.key)) using (var b = new SolidBrush(f.c)) g.FillPolygon(b, f.pts);
                foreach (var h in holo) using (var pn = new Pen(h.c, h.w)) g.DrawLine(pn, h.a, h.b);

                // the cut face at the end of every built piece, the voids dark with a glowing edge
                foreach (var (pg, a, b, s, kd) in _p._pieces.ToList())
                {
                    if (s < 1 || b < 0 || b >= n) continue;
                    var l = Loop(pg, b);
                    if (l == null) continue;
                    Color c0 = KindTint(kd, pg);
                    using (var br = new SolidBrush(Color.FromArgb(see ? 200 : 255, c0.R * 3 / 4, c0.G * 3 / 4, c0.B * 3 / 4))) g.FillPolygon(br, l.Select(w => Pw(w, b)).ToArray());
                    if (s >= 2)
                        foreach (var v in Voids(pg, b))
                        {
                            var vp = v.Select(w => Pw(w, b)).ToArray();
                            using (var hole = new SolidBrush(Color.FromArgb(255, 10, 14, 22))) g.FillPolygon(hole, vp);
                            using (var ve = new Pen(Color.FromArgb(220, 255, 140, 60), 1.2f)) g.DrawPolygon(ve, vp);
                        }
                }

                // the scanner: a beam from above onto the piece being built
                if (_p._now.HasValue && _p._now.Value.a >= 0 && _p._now.Value.b < n)
                {
                    int na = _p._now.Value.a, nb = _p._now.Value.b;
                    int mi = (na + nb) / 2;
                    PointF tgt = Pw(new[] { cen[mi][0], cen[mi][1], cen[mi][2] }, mi);
                    PointF l0 = Pw(new[] { st[na].LX, st[na].LY, st[na].LZ }, na), r1 = Pw(new[] { st[nb].RX, st[nb].RY, st[nb].RZ }, nb);
                    var src = new PointF(tgt.X, 8);
                    using (var beam = new SolidBrush(Color.FromArgb(45, 0, 255, 210))) g.FillPolygon(beam, new[] { src, l0, r1 });
                    using (var bp = new Pen(Color.FromArgb(160, 0, 255, 210), 1f)) { g.DrawLine(bp, src, l0); g.DrawLine(bp, src, r1); }
                    using (var dot = new SolidBrush(Color.FromArgb(220, 0, 255, 210))) g.FillEllipse(dot, src.X - 4, src.Y - 4, 8, 8);
                }

                // the axes: a red line across the deck and the name above it; ID: the internal diaphragms
                using (var ap = new Pen(Color.FromArgb(230, 70, 70), 1.6f))
                using (var lead = new Pen(Color.FromArgb(170, 230, 70, 70), 1f) { DashStyle = DashStyle.Dot })
                using (var f = ABBridgesRevit.Ui.F(Font.FontFamily, 8.5f, FontStyle.Bold))
                    for (int i = 0; i < n; i++)
                    {
                        StationRow s = st[i];
                        bool axis = string.Equals(s.Type, "Axis", StringComparison.OrdinalIgnoreCase);
                        bool id = (s.Type ?? "").StartsWith("Internal", StringComparison.OrdinalIgnoreCase) && (s.Remark ?? "").TrimEnd().EndsWith(" L");
                        if (!axis && !id) continue;
                        double ztop = Math.Max(s.LZ, s.RZ);
                        foreach (int gi in groups) { var l = Loop(gi, i); if (l != null) ztop = Math.Max(ztop, l.Max(w => w[2])); }
                        if (axis)
                        {
                            PointF a = Pw(new[] { s.LX, s.LY, ztop }, i), b = Pw(new[] { s.RX, s.RY, ztop }, i);
                            g.DrawLine(ap, a, b);
                            PointF top = a.Y < b.Y ? a : b;
                            string nm = (s.Remark ?? "").Trim();
                            var sz = TextRenderer.MeasureText(nm, f);
                            var rc = new Rectangle((int)top.X - sz.Width / 2 - 4, (int)top.Y - 40, sz.Width + 8, sz.Height + 2);
                            g.DrawLine(lead, top, new PointF(top.X, rc.Bottom));
                            using (var bb = new SolidBrush(Color.FromArgb(205, 50, 50))) g.FillRectangle(bb, rc);
                            TextRenderer.DrawText(g, nm, f, rc, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                        }
                        else
                        {
                            PointF q = Pw(new[] { cen[i][0], cen[i][1], ztop }, i);
                            q = new PointF(q.X, q.Y - 14);
                            using (var pb2 = new SolidBrush(KColor(KInternal))) g.FillEllipse(pb2, q.X - 9, q.Y - 9, 18, 18);
                            TextRenderer.DrawText(g, "ID", f, new Rectangle((int)q.X - 9, (int)q.Y - 9, 18, 18), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                        }
                    }

                Color hint = dark ? Color.FromArgb(120, 140, 160) : Color.Gray;
                TextRenderer.DrawText(g, "left: turn · right: move · wheel: zoom · double click: back" + (F > 1.01 ? $"   ·   sections ×{F:0} (length true)" : ""), Font, new Point(8, Height - 20), hint);
            }
        }
    }

    // ================================================================ the Pieces page: the loft pieces of the deck as bars on two rows
    // (piece 1 up, 2 down, 3 up ...), coloured by kind; drag the end of a piece to move it (snaps to a station);
    // the box on a bar = Cut (the voids cut the solid) - an internal diaphragm has no void
    internal sealed class PiecesBox : Control
    {
        private List<StationRow> _st = new List<StationRow>();
        private List<PieceSpec> _pcs = new List<PieceSpec>();
        private readonly Dictionary<int, int> _ix = new Dictionary<int, int>();
        private int _drag = -1;            // the boundary being dragged: between piece _drag and _drag + 1
        private int _move = -1;            // the piece being dragged down (to delete it)
        private Point _moveAt, _moveFrom;
        private Rectangle DropZone => new Rectangle(Ml, Top0 + 2 * BarH + RowGap + 56, Math.Max(10, Width - Ml - Mr), 54);
        private const int Ml = 40, Mr = 40, LabelH = 120, BarH = 44, RowGap = 14;

        public PiecesBox()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            Font = LinkTheme.Body;
        }

        public void Set(List<StationRow> st, List<PieceSpec> pcs)
        {
            _st = st ?? new List<StationRow>();
            _pcs = pcs ?? new List<PieceSpec>();
            _ix.Clear();
            for (int i = 0; i < _st.Count; i++) _ix[_st[i].No] = i;
            Invalidate();
        }

        private float X(int i) => _st.Count < 2 ? Ml : Ml + i * (float)(Width - Ml - Mr) / (_st.Count - 1);
        private int I(int no) => _ix.TryGetValue(no, out int i) ? i : 0;
        private int Top0 => LabelH + 20;
        private Rectangle Bar(int k)
        {
            float a = X(I(_pcs[k].From)), b = X(I(_pcs[k].To));
            int y = Top0 + (k % 2) * (BarH + RowGap);
            return new Rectangle((int)a, y, Math.Max(4, (int)(b - a)), BarH);
        }
        private Rectangle Box(int k) { Rectangle r = Bar(k); return new Rectangle(r.X + 6, r.Y + (r.Height - 14) / 2, 14, 14); }
        private bool Internal(int k) => DeckBuilder.IsInternalPieceSt(_st[I(_pcs[k].From)], _st[I(_pcs[k].To)]);
        private List<StationRow> StOf(int k) => _st.GetRange(I(_pcs[k].From), I(_pcs[k].To) - I(_pcs[k].From) + 1);

        // the boundary under the mouse (the end of piece k = the start of piece k + 1)
        private int Boundary(Point p)
        {
            if (p.Y < Top0 - 6 || p.Y > Top0 + 2 * BarH + RowGap + 6) return -1;
            for (int k = 0; k < _pcs.Count - 1; k++)
                if (Math.Abs(X(I(_pcs[k].To)) - p.X) <= 6) return k;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || _st.Count < 2) return;
            for (int k = 0; k < _pcs.Count; k++)
                if (!Internal(k) && Box(k).Contains(e.Location) && Bar(k).Width > 40) { _pcs[k].Cut = !_pcs[k].Cut; Invalidate(); return; }
            _drag = Boundary(e.Location);
            if (_drag >= 0) { Capture = true; return; }
            // a piece taken by its middle: drag it down onto the drop zone to delete it
            for (int k = 0; k < _pcs.Count; k++)
                if (Bar(k).Contains(e.Location) && _pcs.Count > 1) { _move = k; _moveFrom = _moveAt = e.Location; Capture = true; Invalidate(); return; }
        }

        // the piece is deleted: its stations go to the piece before it (the first piece: to the one after it)
        private void Delete(int k)
        {
            if (_pcs.Count < 2 || k < 0 || k >= _pcs.Count) return;
            if (k == 0) _pcs[1].From = _pcs[0].From;
            else _pcs[k - 1].To = _pcs[k].To;
            _pcs.RemoveAt(k);
            Changed?.Invoke();
        }
        public event Action Changed;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_st.Count < 2) return;
            if (_move >= 0) { _moveAt = e.Location; Cursor = DropZone.Contains(e.Location) ? Cursors.No : Cursors.SizeAll; Invalidate(); return; }
            if (_drag < 0) { Cursor = Boundary(e.Location) >= 0 ? Cursors.SizeWE : Cursors.Default; return; }
            int lo = I(_pcs[_drag].From) + 1, hi = I(_pcs[_drag + 1].To) - 1;
            if (lo > hi) return;
            float step = (float)(Width - Ml - Mr) / (_st.Count - 1);
            int i = (int)Math.Round((e.X - Ml) / step);
            i = Math.Max(lo, Math.Min(hi, i));
            int no = _st[i].No;
            if (_pcs[_drag].To != no)
            {
                _pcs[_drag].To = no; _pcs[_drag + 1].From = no;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_move >= 0 && DropZone.Contains(e.Location)) Delete(_move);
            _move = -1; _drag = -1; Capture = false; Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool dark = DarkMode.Dark;
            Color bg = dark ? Color.FromArgb(30, 32, 36) : Color.White, fg = dark ? Color.Gainsboro : Color.FromArgb(40, 40, 40),
                  grid = dark ? Color.FromArgb(70, 74, 80) : Color.FromArgb(215, 220, 228);
            g.Clear(bg);
            if (_st.Count < 2) { TextRenderer.DrawText(g, "No stations.", Font, new Point(12, 12), fg); return; }

            // stations: a tick and the remark (turned) above
            using (var pen = new Pen(grid) { DashStyle = DashStyle.Dot })
            using (var fb = new SolidBrush(fg))
            using (var fs = ABBridgesRevit.Ui.F(Font.FontFamily, 8f))
                for (int i = 0; i < _st.Count; i++)
                {
                    float x = X(i);
                    g.DrawLine(pen, x, LabelH + 6, x, Top0 + 2 * BarH + RowGap + 8);
                    var st = g.Save();
                    g.TranslateTransform(x - 6, LabelH);
                    g.RotateTransform(-90);
                    g.DrawString(_st[i].Remark ?? _st[i].No.ToString(), fs, fb, 0, 0);
                    g.Restore(st);
                }

            // the pieces
            using (var fb = ABBridgesRevit.Ui.F(Font.FontFamily, 8.5f, FontStyle.Bold))
                for (int k = 0; k < _pcs.Count; k++)
                {
                    Rectangle r = Bar(k);
                    var stOf = StOf(k);
                    string kind = DeckBuilder.KindOf(stOf);
                    Color c = DeckProgress.KColor(kind);
                    using (var b = new SolidBrush(Color.FromArgb(dark ? 150 : 110, c))) g.FillRectangle(b, r);
                    using (var p = new Pen(c, 2f)) g.DrawRectangle(p, r);
                    // the ends (drag handles)
                    using (var p = new Pen(dark ? Color.White : Brand.Navy, 3f)) { g.DrawLine(p, r.Left, r.Top + 6, r.Left, r.Bottom - 6); g.DrawLine(p, r.Right, r.Top + 6, r.Right, r.Bottom - 6); }
                    bool inner = Internal(k);
                    int tx = r.X + 6;
                    if (!inner && r.Width > 40)
                    {
                        Rectangle bx = Box(k);
                        ControlPaint.DrawCheckBox(g, bx, (_pcs[k].Cut ? ButtonState.Checked : ButtonState.Normal) | ButtonState.Flat);
                        TextRenderer.DrawText(g, "Cut", Font, new Point(bx.Right + 3, bx.Y - 1), fg);
                        tx = bx.Right + 32;
                    }
                    string txt = inner ? "no void" : $"{stOf[0].Remark} → {stOf[stOf.Count - 1].Remark}";
                    var tr = new Rectangle(tx, r.Y, Math.Max(0, r.Right - tx - 4), r.Height);
                    TextRenderer.DrawText(g, txt, fb, tr, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                }

            // a piece being dragged: its ghost under the mouse, and the drop zone to delete it
            if (_move >= 0 && _move < _pcs.Count)
            {
                Rectangle z = DropZone;
                bool over = z.Contains(_moveAt);
                using (var b = new SolidBrush(Color.FromArgb(over ? 90 : 40, 220, 50, 50))) g.FillRectangle(b, z);
                using (var p = new Pen(Color.FromArgb(220, 60, 60), 2f) { DashStyle = DashStyle.Dash }) g.DrawRectangle(p, z);
                TextRenderer.DrawText(g, over ? "Release to delete this piece" : "Drop here to delete the piece", Font, z, Color.FromArgb(230, 90, 90),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                Rectangle r = Bar(_move);
                r.Offset(_moveAt.X - _moveFrom.X, _moveAt.Y - _moveFrom.Y);
                Color c = DeckProgress.KColor(DeckBuilder.KindOf(StOf(_move)));
                using (var b = new SolidBrush(Color.FromArgb(110, c))) g.FillRectangle(b, r);
                using (var p = new Pen(c, 2f) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, r);
            }

            // legend
            int lx = Ml, ly = Top0 + 2 * BarH + RowGap + 26;
            foreach (string kd in new[] { DeckProgress.KDiaphragm, DeckProgress.KNear, DeckProgress.KSpan, DeckProgress.KInternal })
            {
                using (var b = new SolidBrush(DeckProgress.KColor(kd))) g.FillRectangle(b, lx, ly + 3, 12, 12);
                TextRenderer.DrawText(g, kd, Font, new Point(lx + 16, ly), fg);
                lx += TextRenderer.MeasureText(kd, Font).Width + 34;
            }
        }
    }
}
