// AB Bridges - every drop-down list gets a search box: open it (or start typing on it) and type part of a name,
// the list shows only the items that contain it. Picking an item sets the combo box as a normal pick does.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace ABBridgesRevit
{
    internal static class SearchCombo
    {
        private static readonly ConditionalWeakTable<ComboBox, object> Done = new ConditionalWeakTable<ComboBox, object>();

        public static void Attach(ComboBox cb)
        {
            if (cb == null || cb is DataGridViewComboBoxEditingControl || cb.DropDownStyle != ComboBoxStyle.DropDownList) return;
            if (Done.TryGetValue(cb, out _)) return;
            Done.Add(cb, new object());
            bool busy = false;
            cb.DropDown += (s, e) =>
            {
                if (busy || cb.Items.Count < 2) return;
                busy = true;
                cb.BeginInvoke((Action)(() => { try { cb.DroppedDown = false; Show(cb, ""); } finally { busy = false; } }));
            };
            cb.KeyPress += (s, e) =>
            {
                if (char.IsControl(e.KeyChar) || cb.Items.Count < 2) return;
                e.Handled = true;
                Show(cb, e.KeyChar.ToString());
            };
        }

        private static void Show(ComboBox cb, string start)
        {
            var all = new List<(int i, string t)>();
            for (int i = 0; i < cb.Items.Count; i++) all.Add((i, cb.GetItemText(cb.Items[i])));

            Color back = cb.BackColor, fore = cb.ForeColor;
            var box = new TextBox { Text = start, Dock = DockStyle.Top, BorderStyle = BorderStyle.FixedSingle, Font = cb.Font, BackColor = back, ForeColor = fore };
            var list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = cb.Font, BackColor = back, ForeColor = fore, IntegralHeight = false };
            var hint = new Label { Text = "type to search", Dock = DockStyle.Bottom, Height = 18, ForeColor = Color.Gray, BackColor = back, Font = ABBridgesRevit.Ui.F(cb.Font.FontFamily, 8f) };
            var panel = new Panel { BackColor = back, Padding = new Padding(2) };
            panel.Controls.Add(list); panel.Controls.Add(hint); panel.Controls.Add(box);
            int rowH = Math.Max(16, cb.ItemHeight + 2);
            panel.Size = new Size(Math.Max(cb.Width, Math.Min(520, all.Select(a => TextRenderer.MeasureText(a.t, cb.Font).Width + 30).DefaultIfEmpty(0).Max())),
                                  Math.Min(340, box.PreferredHeight + 22 + rowH * Math.Max(3, all.Count) + 6));

            var host = new ToolStripControlHost(panel) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = panel.Size };
            var drop = new ToolStripDropDown { Padding = Padding.Empty, AutoClose = true };
            drop.Items.Add(host);

            List<(int i, string t)> shown = all;
            void Fill()
            {
                string q = box.Text.Trim();
                shown = q.Length == 0 ? all : all.Where(a => a.t.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                list.BeginUpdate();
                list.Items.Clear();
                foreach (var a in shown) list.Items.Add(a.t);
                list.EndUpdate();
                int cur = shown.FindIndex(a => a.i == cb.SelectedIndex);
                if (list.Items.Count > 0) list.SelectedIndex = cur >= 0 ? cur : 0;
            }
            void Pick()
            {
                int k = list.SelectedIndex;
                if (k < 0 || k >= shown.Count) return;
                int idx = shown[k].i;
                drop.Close();
                if (cb.SelectedIndex != idx) cb.SelectedIndex = idx;
                cb.Focus();
            }
            box.TextChanged += (s, e) => Fill();
            box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down && list.SelectedIndex < list.Items.Count - 1) { list.SelectedIndex++; e.Handled = true; }
                else if (e.KeyCode == Keys.Up && list.SelectedIndex > 0) { list.SelectedIndex--; e.Handled = true; }
                else if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; Pick(); }
                else if (e.KeyCode == Keys.Escape) { e.Handled = e.SuppressKeyPress = true; drop.Close(); }
            };
            list.MouseClick += (s, e) => Pick();
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = true; Pick(); } };
            // disposed later (Escape / Enter are still being handled when the drop-down closes)
            drop.Closed += (s, e) => { try { cb.BeginInvoke((Action)(() => { try { drop.Dispose(); } catch { } })); } catch { } };

            Fill();
            drop.Show(cb, new Point(0, cb.Height));
            box.Focus();
            box.SelectionStart = box.Text.Length;
        }
    }
}
