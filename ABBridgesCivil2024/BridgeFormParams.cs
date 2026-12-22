// AB Bridges - last page when the dialog is opened from Revit: "Parameters".
// The families of the Revit project (read by Revit before the dialog opened) are chosen here: Family 1, Family 2 ...
// and the parameters of each. With Generate Excel the choice goes back to Revit, which writes the Parameters sheet
// into the same Excel.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Font = System.Drawing.Font;

namespace ABBridges
{
    internal sealed class LinkPar { public string Name, Header; public bool On; }

    internal sealed class LinkFam
    {
        public string Name; public int Adaptive = -1;
        public List<LinkPar> Pars = new List<LinkPar>();
        public bool Loaded;            // parameters come from Revit only when "Parameters" is pressed
        public override string ToString() => Adaptive > 0 ? Name : Name + "   (not adaptive)";
    }

    internal sealed partial class BridgeForm
    {
        private sealed class ParRow { public ComboBox Combo; public NiceButton Params; public NiceButton Remove; public Label Num; }

        private readonly List<ParRow> _parRows = new List<ParRow>();
        private readonly Dictionary<string, HashSet<string>> _parSel = new Dictionary<string, HashSet<string>>();
        private Panel _parList;
        private CheckBox _cbOpenX;

        private void BuildParams()
        {
            var p = _tpPar;
            var card = new GroupBox { Text = "Families of the Revit project  ->  sheet Parameters of the same Excel", Dock = DockStyle.Fill, Font = Theme.Bold, ForeColor = Theme.Navy, BackColor = Color.White, Padding = new Padding(10) };
            var hint = new Label
            {
                Text = "The AB families are ready (box 1 vent, corbel, outrigger, asphalt, barriers): press × on what this bridge does not have, or choose another one." +
                       "  \"Parameters\" chooses which of its parameters go to the Excel (formulas are never written).",
                Dock = DockStyle.Top, Height = 40, Font = Theme.Body, ForeColor = Color.DimGray
            };
            _parList = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = Color.White };
            var add = Btn("+ Add family", 0, 6, (s, e) => { AddParRow(null); LayParRows(); }, 130);
            bar.Controls.Add(add);
            var none = new Label { Dock = DockStyle.Fill, Text = "", Font = Theme.Body, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleRight };
            if (LinkFams.Count == 0) none.Text = "No editable families are loaded in the Revit project - load them there, then open this dialog again.";
            bar.Controls.Add(none);
            card.Controls.Add(_parList); card.Controls.Add(bar); card.Controls.Add(hint);

            // base point (Revit 0,0,0) and "open the Excel", just before Generate Excel
            var end = new GroupBox { Text = "Base point (Revit 0,0,0)  ->  sheet Super Structure", Dock = DockStyle.Bottom, Height = 104, Font = Theme.Bold, ForeColor = Theme.Navy, BackColor = Color.White, Padding = new Padding(10) };
            _tbBpE = BpBox(end, "E", 12, 30); _tbBpN = BpBox(end, "N", 132, 30); _tbBpZ = BpBox(end, "Z", 252, 30);
            var pick = Btn("Pick in Civil 3D", 372, 28, (s, e) => PickBasePoint(), 150, Look.Accent);
            end.Controls.Add(pick);
            end.Controls.Add(new Label { Text = "Type E / N / Z, or pick the point in the drawing (Z is taken from the design surface when it is there; type it if not).", Location = new Point(12, 62), AutoSize = true, Font = Theme.Body, ForeColor = Color.DimGray });
            _cbOpenX = new CheckBox { Text = "Open the Excel when it is done", Dock = DockStyle.Bottom, Height = 30, Font = Theme.Body, ForeColor = Theme.Ink, Checked = LinkOpenExcel, Padding = new Padding(4, 0, 0, 0) };
            p.Controls.Add(card);
            p.Controls.Add(end);
            p.Controls.Add(_cbOpenX);

            foreach (LinkFam f in LinkFams) if (f.Loaded) _parSel[f.Name] = new HashSet<string>(f.Pars.Where(x => x.On).Select(x => x.Name));
            int n = Math.Max(3, LinkPrev.Count);
            for (int i = 0; i < n; i++) AddParRow(i < LinkPrev.Count ? LinkPrev[i] : null);
            LayParRows();
        }

        private void AddParRow(string family)
        {
            var r = new ParRow
            {
                Num = new Label { Font = Theme.Bold, ForeColor = Theme.Navy, AutoSize = false, Size = new Size(80, 24), TextAlign = ContentAlignment.MiddleLeft },
                Combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = Theme.Body, Width = 380 }
            };
            r.Combo.Items.Add("(none)");
            foreach (LinkFam f in LinkFams) r.Combo.Items.Add(f);
            int idx = string.IsNullOrEmpty(family) ? -1 : LinkFams.FindIndex(f => f.Name == family);
            r.Combo.SelectedIndex = idx >= 0 ? idx + 1 : 0;
            r.Params = Btn("Parameters", 0, 0, (s, e) => EditPars(r), 150);
            r.Remove = Btn("×", 0, 0, (s, e) => { if (_parRows.Count <= 1) { r.Combo.SelectedIndex = 0; return; } _parRows.Remove(r); _parList.Controls.Remove(r.Num); _parList.Controls.Remove(r.Combo); _parList.Controls.Remove(r.Params); _parList.Controls.Remove(r.Remove); LayParRows(); }, 34, Look.Danger);
            r.Combo.SelectedIndexChanged += (s, e) => ParLabel(r);
            SearchCombo.Attach(r.Combo);                         // the search list on every family row, added later too
            _parRows.Add(r);
            _parList.Controls.AddRange(new Control[] { r.Num, r.Combo, r.Params, r.Remove });
            ParLabel(r);
        }

        private void LayParRows()
        {
            int y = 6;
            for (int i = 0; i < _parRows.Count; i++)
            {
                ParRow r = _parRows[i];
                r.Num.Text = "Family " + (i + 1);
                r.Num.Location = new Point(4, y + 2);
                r.Combo.Location = new Point(88, y + 2);
                r.Params.Location = new Point(r.Combo.Right + 10, y);
                r.Remove.Location = new Point(r.Params.Right + 6, y);
                y += 38;
            }
        }

        private LinkFam FamOf(ParRow r) => r.Combo.SelectedItem as LinkFam;

        private void ParLabel(ParRow r)
        {
            LinkFam f = FamOf(r);
            r.Params.Enabled = f != null;
            r.Params.Text = f == null ? "Parameters" : _parSel.TryGetValue(f.Name, out var set) ? $"Parameters ({set.Count})" : "Parameters…";
        }

        private void EditPars(ParRow r)
        {
            LinkFam f = FamOf(r);
            if (f == null) return;
            if (!f.Loaded && !LoadPars(f)) return;
            if (!_parSel.TryGetValue(f.Name, out HashSet<string> set)) _parSel[f.Name] = set = new HashSet<string>(f.Pars.Where(x => x.On).Select(x => x.Name));
            using (var dlg = new Form
            {
                Text = "AB Bridges - parameters of " + f.Name, FormBorderStyle = FormBorderStyle.Sizable, MinimizeBox = false, MaximizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(460, 560), Font = Theme.Body, BackColor = Theme.Page, ShowInTaskbar = false
            })
            {
                Brand.SetIcon(dlg);
                var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
                foreach (LinkPar lp in f.Pars) list.Items.Add(lp.Header, set.Contains(lp.Name));
                var bar = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.Page };
                var all = Btn("All", 8, 8, (s, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); }, 70);
                var nn = Btn("None", 84, 8, (s, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); }, 70);
                var ok = Btn("OK", 0, 8, (s, e) => { dlg.DialogResult = DialogResult.OK; dlg.Close(); }, 90, Look.Primary);
                var cancel = Btn("Cancel", 0, 8, (s, e) => { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); }, 90);
                ok.Anchor = cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                bar.Controls.AddRange(new Control[] { all, nn, ok, cancel });
                bar.Layout += (s, e) => { cancel.Left = bar.Width - 98; ok.Left = cancel.Left - 96; };
                var top = new Panel { Dock = DockStyle.Top, Height = 8 };
                dlg.Controls.Add(list); dlg.Controls.Add(bar); dlg.Controls.Add(top);
                DarkMode.Apply(dlg);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                set.Clear();
                for (int i = 0; i < f.Pars.Count; i++) if (list.GetItemChecked(i)) set.Add(f.Pars[i].Name);
            }
            foreach (ParRow x in _parRows) ParLabel(x);
        }

        // base point picked in the drawing (Civil window comes up for the pick); Z from the design surface(s) when found
        private void PickBasePoint()
        {
            Point3d? wp = null;
            using (CivilFront.Show(true, this))
            using (EditorUserInteraction ui = _ed.StartUserInteraction(this))
            {
                CivilFront.Refront(true);
                PromptPointResult r = _ed.GetPoint("\nAB Bridges: pick the base point (Revit 0,0,0): ");
                ui.End();
                if (r.Status == PromptStatus.OK) wp = r.Value.TransformBy(_ed.CurrentUserCoordinateSystem);
            }
            Activate();
            if (!wp.HasValue) return;
            double? z = null;
            try
            {
                using (Transaction tr = _db.TransactionManager.StartOpenCloseTransaction())
                {
                    foreach (ObjectId id in BridgeSettings.DesignIds.Where(Valid))
                    {
                        try { if (tr.GetObject(id, OpenMode.ForRead) is Autodesk.Civil.DatabaseServices.Surface s) { z = s.FindElevationAtXY(wp.Value.X, wp.Value.Y); break; } }
                        catch { }
                    }
                    tr.Commit();
                }
            }
            catch { }
            _tbBpE.Text = wp.Value.X.ToString("0.000", CI);
            _tbBpN.Text = wp.Value.Y.ToString("0.000", CI);
            if (z.HasValue) _tbBpZ.Text = z.Value.ToString("0.000", CI);
            else { _tbBpZ.Text = ""; _tbBpZ.Focus(); }
            if (z.HasValue) SaveBasePoint(); else SetMessage("The point is outside the design surface: type its Z.", true);
        }

        // asks Revit (waiting there) for the parameters of this family: <job>.need -> <job>.pars
        private bool LoadPars(LinkFam f)
        {
            string need = Path.Combine(LinkDir, LinkJob + ".need"), pars = Path.Combine(LinkDir, LinkJob + ".pars");
            try
            {
                if (File.Exists(pars)) File.Delete(pars);
                File.WriteAllText(need + ".tmp", f.Name, Encoding.UTF8);
                if (File.Exists(need)) File.Delete(need);
                File.Move(need + ".tmp", need);
            }
            catch (Exception ex) { SetMessage("Could not ask Revit: " + ex.Message, true); return false; }
            Cursor = Cursors.WaitCursor;
            SetMessage("Reading the parameters of " + f.Name + " in Revit …", false);
            DateTime end = DateTime.Now.AddSeconds(180);
            try
            {
                while (!File.Exists(pars))
                {
                    if (DateTime.Now > end) { SetMessage("Revit did not answer (is the Revit window busy?).", true); return false; }
                    System.Windows.Forms.Application.DoEvents();
                    System.Threading.Thread.Sleep(100);
                }
                System.Threading.Thread.Sleep(100);
                f.Pars.Clear();
                foreach (string line in File.ReadAllLines(pars, Encoding.UTF8))
                {
                    string[] p = line.Split('\t');
                    if (p.Length >= 4 && p[0] == "P") f.Pars.Add(new LinkPar { Name = p[1], Header = p[2], On = p[3] == "1" });
                }
                try { File.Delete(pars); } catch { }
                f.Loaded = true;
                SetMessage(f.Pars.Count + " parameters of " + f.Name + ".", false);
                return true;
            }
            catch (Exception ex) { SetMessage("Could not read the answer of Revit: " + ex.Message, true); return false; }
            finally { Cursor = Cursors.Default; }
        }

        private List<KeyValuePair<string, List<string>>> ParamsChosen()
        {
            var res = new List<KeyValuePair<string, List<string>>>();
            foreach (ParRow r in _parRows)
            {
                LinkFam f = FamOf(r);
                if (f == null) res.Add(new KeyValuePair<string, List<string>>("", new List<string>()));
                else if (!f.Loaded || !_parSel.ContainsKey(f.Name)) res.Add(new KeyValuePair<string, List<string>>(f.Name, new List<string> { "*" }));   // Revit uses the saved / default choice
                else res.Add(new KeyValuePair<string, List<string>>(f.Name, f.Pars.Where(x => _parSel[f.Name].Contains(x.Name)).Select(x => x.Name).ToList()));
            }
            return res;
        }
    }
}
