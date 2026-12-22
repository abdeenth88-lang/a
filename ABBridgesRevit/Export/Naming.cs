// AB EXPORT - the naming convention of the bookmarks (the name of every sheet inside the combined PDF):
// fields side by side, each a sheet parameter or a text (- . _ ...), joined in order. The last one is kept for next time.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Color = System.Drawing.Color;
using Rectangle = System.Drawing.Rectangle;
using Form = System.Windows.Forms.Form;
using Point = System.Drawing.Point;
using ComboBox = System.Windows.Forms.ComboBox;
using TextBox = System.Windows.Forms.TextBox;
using Panel = System.Windows.Forms.Panel;
using Control = System.Windows.Forms.Control;

namespace ABExportRevit
{
    internal static class Naming
    {
        // a part is "{Parameter name}" or a text as it is
        // Default first: it is read by Load() (static fields are set in the order they are written)
        public static readonly List<string> Default = new List<string> { "{Sheet Number}", " - ", "{Sheet Name}" };
        public static List<string> Parts = Load();

        private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ABExport", "naming.txt");

        private static List<string> Load()
        {
            try
            {
                string f = File.Exists(FilePath) ? FilePath    // or the one kept by AB PRINT (the old name)
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ABPrint", "naming.txt");
                if (File.Exists(f))
                {
                    var l = File.ReadAllLines(f, Encoding.UTF8).Where(x => x.Length > 0).ToList();
                    if (l.Count > 0) return l;
                }
            }
            catch { }
            return new List<string>(Default);
        }

        public static void Save(List<string> parts)
        {
            Parts = parts.Count > 0 ? parts : new List<string>(Default);
            try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)); File.WriteAllLines(FilePath, Parts, Encoding.UTF8); } catch { }
        }

        public static bool IsParam(string p) => p != null && p.Length > 2 && p[0] == '{' && p[p.Length - 1] == '}';
        public static string ParamName(string p) => p.Substring(1, p.Length - 2);

        // the formula as text: [Sheet Number] - [Sheet Name]
        public static string Formula(IEnumerable<string> parts) => string.Concat(parts.Select(p => IsParam(p) ? "[" + ParamName(p) + "]" : p));

        // the bookmark of a line of the delivery: Sheet Number / Sheet Name as shown in the delivery (typed by hand or
        // from Revit), the other parameters from the sheet; a PDF file has only the number and name typed for it
        public static string Eval(Item it, IEnumerable<string> parts = null)
        {
            if (it == null) return "";
            ViewSheet s = null;
            try { if (!it.IsPdf && it.Sheet != null && it.Sheet.IsValidObject) s = it.Sheet; } catch { }
            var sb = new StringBuilder();
            foreach (string p in parts ?? Parts)
            {
                if (!IsParam(p)) { sb.Append(p); continue; }
                string n = ParamName(p);
                if (Is(n, "Sheet Number", s, BuiltInParameter.SHEET_NUMBER)) sb.Append(it.ShowNumber);
                else if (Is(n, "Sheet Name", s, BuiltInParameter.SHEET_NAME)) sb.Append(it.ShowName);
                else if (s != null) sb.Append(Value(s, n));
            }
            string r = sb.ToString().Trim(' ', '-', '_', '.');
            return r.Length > 0 ? r : (it.ShowNumber + " - " + it.ShowName).Trim(' ', '-');
        }

        private static bool Is(string name, string english, ViewSheet s, BuiltInParameter bip)
        {
            if (string.Equals(name, english, StringComparison.OrdinalIgnoreCase)) return true;
            try { return s != null && string.Equals(s.get_Parameter(bip)?.Definition?.Name, name, StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }

        public static string Value(Element e, string name)
        {
            try
            {
                Parameter p = e.LookupParameter(name);
                if (p == null || !p.HasValue) return "";
                string v = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
                return v ?? "";
            }
            catch { return ""; }
        }

        // the parameters of the sheets of the open projects (read from a few sheets of each)
        public static List<string> ParamNames(IEnumerable<Document> docs)
        {
            var r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Document d in docs)
                try
                {
                    foreach (ViewSheet s in new FilteredElementCollector(d).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !x.IsTemplate).Take(15))
                        foreach (Parameter p in s.Parameters) { string n = p.Definition?.Name; if (!string.IsNullOrWhiteSpace(n)) r.Add(n); }
                }
                catch { }
            return r.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    // the window of the naming convention: fields side by side, + Add field, a preview; OK keeps it
    internal sealed class NamingForm : Form
    {
        private const string TextItem = "<Text>";
        private readonly FlowLayoutPanel _row = new FlowLayoutPanel();
        private readonly Label _preview = new Label(), _formula = new Label();
        private readonly List<string> _params;
        private readonly Func<List<string>, string> _sample;
        private Button _add;
        public List<string> Result;

        public NamingForm(List<string> parts, List<string> paramNames, Func<List<string>, string> sample)
        {
            _params = paramNames; _sample = sample;
            Text = "AB EXPORT - Naming convention";
            Size = new Size(900, 380); MinimumSize = new Size(560, 330);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = LinkTheme.Page; Font = LinkTheme.Body; ShowInTaskbar = false; MinimizeBox = false;
            Brand.SetIcon(this);

            var head = new PagesHeader("Naming convention", "Bookmarks") { Active = 0 };
            var info = new Label
            {
                Dock = DockStyle.Top, Height = 40, ForeColor = Color.FromArgb(105, 105, 105), Padding = new Padding(14, 8, 14, 0),
                Text = "The name of every sheet inside the combined PDF (its bookmark). Pick a sheet parameter in each field, or <Text> and type - . _ or any text. They are joined in order."
            };

            _row.Dock = DockStyle.Fill; _row.AutoScroll = true; _row.WrapContents = true; _row.BackColor = Color.White; _row.Padding = new Padding(10);
            _add = new LinkButton("+ Add field", 0, 0, 110) { Margin = new Padding(4, 30, 4, 4) };
            _add.Click += (s, e) => { AddField("{Sheet Name}"); Upd(); };

            var prev = new Panel { Dock = DockStyle.Bottom, Height = 66, BackColor = LinkTheme.Page, Padding = new Padding(14, 6, 14, 0) };
            _formula.Dock = DockStyle.Top; _formula.Height = 20; _formula.ForeColor = Color.FromArgb(105, 105, 105); _formula.AutoEllipsis = true;
            _preview.Dock = DockStyle.Top; _preview.Height = 30; _preview.Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 10.5f); _preview.AutoEllipsis = true;
            _preview.ForeColor = Color.FromArgb(34, 139, 34); _preview.BackColor = Color.FromArgb(234, 240, 248); _preview.TextAlign = ContentAlignment.MiddleLeft; _preview.Padding = new Padding(6, 0, 6, 0);
            prev.Controls.Add(_preview); prev.Controls.Add(_formula);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = 50, BackColor = LinkTheme.Page };
            var ok = new LinkButton("OK", 0, 0, 100, LinkLook.Primary);
            var cancel = new LinkButton("Cancel", 0, 0, 90);
            var def = new LinkButton("Default", 0, 0, 90);
            ok.Click += (s, e) => { Result = Parts(); DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            def.Click += (s, e) => { Fill(Naming.Default); };
            bar.Controls.Add(ok); bar.Controls.Add(cancel); bar.Controls.Add(def);
            bar.Layout += (s, e) => { ok.Location = new Point(bar.Width - 114, 11); cancel.Location = new Point(bar.Width - 210, 11); def.Location = new Point(14, 11); };
            AcceptButton = null; CancelButton = cancel;

            Controls.Add(_row); Controls.Add(prev); Controls.Add(bar); Controls.Add(info); Controls.Add(head);
            Fill(parts);
            Shown += (s, e) => DarkMode.Apply(this);
        }

        private void Fill(IEnumerable<string> parts)
        {
            _row.SuspendLayout();
            foreach (Control c in _row.Controls.Cast<Control>().ToList()) if (c != _add) { _row.Controls.Remove(c); c.Dispose(); }
            _row.Controls.Remove(_add);
            foreach (string p in parts) AddField(p);
            _row.ResumeLayout();
            DarkMode.Apply(_row);
            Upd();
        }

        // one field: the parameter (or <Text>), the text under it, ‹ › to move it, × to take it out
        private void AddField(string part)
        {
            _row.Controls.Remove(_add);
            var f = new Panel { Size = new Size(200, 88), BackColor = Color.FromArgb(247, 249, 252), Margin = new Padding(4) };
            var cb = new ComboBox { Location = new Point(6, 28), Width = 188, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.White, ForeColor = Color.Black, DropDownWidth = 280 };
            cb.Items.Add(TextItem);
            foreach (string n in _params) cb.Items.Add(n);
            var tb = new TextBox { Location = new Point(6, 58), Width = 188, BackColor = Color.White, ForeColor = Color.Black, BorderStyle = BorderStyle.FixedSingle };
            if (Naming.IsParam(part))
            {
                string n = Naming.ParamName(part);
                if (!cb.Items.Contains(n)) cb.Items.Add(n);
                cb.SelectedItem = n;
            }
            else { cb.SelectedIndex = 0; tb.Text = part; }
            tb.Enabled = cb.SelectedIndex == 0;
            cb.SelectedIndexChanged += (s, e) => { tb.Enabled = cb.SelectedIndex == 0; if (!tb.Enabled) tb.Text = ""; else tb.Focus(); Upd(); };
            tb.TextChanged += (s, e) => Upd();
            var left = Small("‹", 6, () => MoveField(f, -1));
            var right = Small("›", 34, () => MoveField(f, 1));
            var del = Small("×", 166, () => { _row.Controls.Remove(f); f.Dispose(); Upd(); });
            f.Controls.Add(cb); f.Controls.Add(tb); f.Controls.Add(left); f.Controls.Add(right); f.Controls.Add(del);
            f.Tag = new Func<string>(() => cb.SelectedIndex <= 0 ? tb.Text : "{" + cb.SelectedItem + "}");
            _row.Controls.Add(f);
            _row.Controls.Add(_add);
            DarkMode.Apply(f);
        }

        private static Button Small(string t, int x, Action a)
        {
            var b = new LinkButton(t, x, 0, 26);
            b.Click += (s, e) => a();
            return b;
        }

        private void MoveField(Control f, int dir)
        {
            int i = _row.Controls.GetChildIndex(f), j = i + dir;
            if (j < 0 || j >= _row.Controls.Count - 1) return;      // the last one is + Add field
            _row.Controls.SetChildIndex(f, j);
            Upd();
        }

        private List<string> Parts() =>
            _row.Controls.Cast<Control>().Where(c => c.Tag is Func<string>).Select(c => ((Func<string>)c.Tag)()).Where(p => p.Length > 0).ToList();

        private void Upd()
        {
            var p = Parts();
            _formula.Text = "Formula:  " + (p.Count > 0 ? Naming.Formula(p) : "(empty - sheet number - sheet name is used)");
            string s = "";
            try { s = _sample?.Invoke(p) ?? ""; } catch { }
            _preview.Text = s.Length > 0 ? s : "(open a project to see an example)";
        }
    }
}
