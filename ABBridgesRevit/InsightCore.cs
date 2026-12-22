// AB Insight - watches the work on each project (Revit) and turns it into suggestions to improve AB Bridges.
// Everything stays on this computer: %LOCALAPPDATA%\ABBridges\Insight\Revit\<project>.log, one line per event
// (time, kind, name, detail), kept 6 months. About > Settings > AB Insight shows the projects, what was done and the
// suggestions; "Copy for Claude" puts a short text + JSON on the clipboard. On / Off in Settings.
// Revit: its journals are read too (every command used), when AB Insight is opened.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ABBridgesRevit
{
    internal sealed class InsightProject
    {
        public string Key, Name, Path;
        public List<(DateTime t, string kind, string name, string detail)> Lines = new List<(DateTime, string, string, string)>();
        public double Hours; public DateTime Last, First;
        public List<string> Suggestions = new List<string>();
        public string Summary = "", Json = "";
    }

    internal static class Insight
    {
        public static string Program = "Revit";
        public static string JournalDir;                     // Revit: its journals folder (set at start-up)
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        private const int KeepDays = 183;
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, (string name, string path, List<string> lines)> Buf = new Dictionary<string, (string, string, List<string>)>();
        private static System.Threading.Timer _timer;

        public static string Root => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABBridges", "Insight", Program);
        private static string OffFile => System.IO.Path.Combine(Root, "off.txt");

        public static bool On
        {
            get { try { return !File.Exists(OffFile); } catch { return true; } }
            set
            {
                try
                {
                    Directory.CreateDirectory(Root);
                    if (value) { if (File.Exists(OffFile)) File.Delete(OffFile); }
                    else File.WriteAllText(OffFile, "off");
                }
                catch { }
            }
        }

        // a stable short hash (the same on every start)
        private static string Hash(string s)
        {
            uint h = 2166136261;
            foreach (char c in (s ?? "").ToLowerInvariant()) { h ^= c; h *= 16777619; }
            return h.ToString("x8");
        }

        private static string Safe(string s) => new string((s ?? "project").Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ' ' ? c : '_').ToArray()).Trim();
        public static string KeyOf(string name, string path) => Safe(name) + "_" + Hash(string.IsNullOrEmpty(path) ? name : path);
        private static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

        public static void Log(string name, string path, string kind, string item, string detail = "")
        {
            if (string.IsNullOrEmpty(name) || !On) return;
            try
            {
                string key = KeyOf(name, path);
                string line = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CI) + "\t" + Clean(kind) + "\t" + Clean(item) + "\t" + Clean(detail);
                lock (Gate)
                {
                    if (!Buf.TryGetValue(key, out var b)) { b = (name, path ?? "", new List<string>()); Buf[key] = b; }
                    b.lines.Add(line);
                    if (_timer == null) _timer = new System.Threading.Timer(_ => Flush(), null, 180000, 180000);
                }
            }
            catch { }
        }

        // the lines in memory go to the files (every 3 minutes, and when a project closes)
        public static void Flush()
        {
            try
            {
                List<KeyValuePair<string, (string name, string path, List<string> lines)>> todo;
                lock (Gate) { todo = Buf.Where(kv => kv.Value.lines.Count > 0).ToList(); Buf.Clear(); }
                if (todo.Count == 0) return;
                Directory.CreateDirectory(Root);
                foreach (var kv in todo)
                {
                    string f = System.IO.Path.Combine(Root, kv.Key + ".log");
                    bool fresh = !File.Exists(f);
                    using (var w = new StreamWriter(f, true, new UTF8Encoding(false)))
                    {
                        if (fresh) w.WriteLine("#\t" + Clean(kv.Value.name) + "\t" + Clean(kv.Value.path));
                        foreach (string l in kv.Value.lines) w.WriteLine(l);
                    }
                }
            }
            catch { }
        }

        public static void Clear(string key)
        {
            lock (Gate) Buf.Remove(key);
            try { string f = System.IO.Path.Combine(Root, key + ".log"); if (File.Exists(f)) File.Delete(f); } catch { }
        }

        // ---------------------------------------------------------------- reading

        public static List<InsightProject> Projects()
        {
            Flush();
            var res = new List<InsightProject>();
            if (!Directory.Exists(Root)) return res;
            try { ReadJournals(); } catch { }
            DateTime cut = DateTime.Now.AddDays(-KeepDays);
            foreach (string f in Directory.GetFiles(Root, "*.log"))
            {
                try
                {
                    var p = new InsightProject { Key = System.IO.Path.GetFileNameWithoutExtension(f) };
                    string[] all = File.ReadAllLines(f, Encoding.UTF8);
                    var keep = new List<string>();
                    int dropped = 0;
                    foreach (string l in all)
                    {
                        string[] c = l.Split('\t');
                        if (c.Length >= 2 && c[0] == "#") { p.Name = c[1]; p.Path = c.Length > 2 ? c[2] : ""; keep.Add(l); continue; }
                        if (c.Length < 3 || !DateTime.TryParseExact(c[0], "yyyy-MM-ddTHH:mm:ss", CI, DateTimeStyles.None, out DateTime t)) continue;
                        if (t < cut) { dropped++; continue; }
                        keep.Add(l);
                        p.Lines.Add((t, c[1], c[2], c.Length > 3 ? c[3] : ""));
                    }
                    if (dropped > 0) File.WriteAllLines(f, keep, new UTF8Encoding(false));       // older than 6 months: gone
                    if (p.Lines.Count == 0) continue;
                    if (string.IsNullOrEmpty(p.Name)) p.Name = p.Key;
                    Summarize(p);
                    res.Add(p);
                }
                catch { }
            }
            return res.OrderByDescending(x => x.Last).ToList();
        }

        // ---------------------------------------------------------------- Revit journals: every command, by time

        private static readonly Regex JTime = new Regex(@"^'[A-Z] (\d{1,2}-[A-Za-z]{3}-\d{4} \d{2}:\d{2}:\d{2})", RegexOptions.Compiled);
        private static readonly Regex JCmd = new Regex(@"Jrn\.Command\s+""(Ribbon|KeyboardShortcut|AccelKey|ContextMenu|SystemMenu|ToolBar|Menu|StatusBar|ProjectBrowser|DoubleClick)""\s*,\s*""([^""]*)""", RegexOptions.Compiled);

        private static void ReadJournals()
        {
            if (string.IsNullOrEmpty(JournalDir) || !Directory.Exists(JournalDir)) return;
            string stateFile = System.IO.Path.Combine(Root, "journals.state");
            var state = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(stateFile))
                foreach (string l in File.ReadAllLines(stateFile)) { string[] c = l.Split('\t'); if (c.Length == 2 && long.TryParse(c[1], out long n)) state[c[0]] = n; }

            // when each project was being worked on (its own events), to give each command to its project
            var marks = new List<(DateTime t, string key, string name, string path)>();
            foreach (string f in Directory.GetFiles(Root, "*.log"))
            {
                string key = System.IO.Path.GetFileNameWithoutExtension(f), name = key, path = "";
                foreach (string l in File.ReadLines(f, Encoding.UTF8))
                {
                    string[] c = l.Split('\t');
                    if (c[0] == "#") { if (c.Length > 1) name = c[1]; if (c.Length > 2) path = c[2]; continue; }
                    if (c.Length >= 2 && c[1] != "cmd" && DateTime.TryParseExact(c[0], "yyyy-MM-ddTHH:mm:ss", CI, DateTimeStyles.None, out DateTime t)) marks.Add((t, key, name, path));
                }
            }
            marks.Sort((a, b) => a.t.CompareTo(b.t));
            if (marks.Count == 0) return;

            foreach (string jf in Directory.GetFiles(JournalDir, "journal*.txt"))
            {
                var fi = new FileInfo(jf);
                state.TryGetValue(fi.Name, out long from);
                if (fi.Length <= from || fi.LastWriteTime < DateTime.Now.AddDays(-KeepDays)) continue;
                DateTime now = DateTime.MinValue;
                using (var fs = new FileStream(jf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.Seek(from, SeekOrigin.Begin);
                    using (var r = new StreamReader(fs, Encoding.Default, true))
                    {
                        string line;
                        while ((line = r.ReadLine()) != null)
                        {
                            Match mt = JTime.Match(line);
                            if (mt.Success && DateTime.TryParseExact(mt.Groups[1].Value, new[] { "dd-MMM-yyyy HH:mm:ss", "d-MMM-yyyy HH:mm:ss" }, CI, DateTimeStyles.None, out DateTime jt)) { now = jt; continue; }
                            Match mc = JCmd.Match(line);
                            if (!mc.Success || now == DateTime.MinValue) continue;
                            string[] parts = mc.Groups[2].Value.Split(',');
                            string cmd = parts[0].Trim(), id = parts.Length > 1 ? parts[parts.Length - 1].Trim() : "";
                            // the project worked on just before (within 30 minutes)
                            var m = marks.LastOrDefault(x => x.t <= now);
                            if (m.key == null || (now - m.t).TotalMinutes > 30) continue;
                            string f = System.IO.Path.Combine(Root, m.key + ".log");
                            File.AppendAllText(f, now.ToString("yyyy-MM-ddTHH:mm:ss", CI) + "\tcmd\t" + Clean(cmd) + "\t" + Clean(id) + "\r\n", new UTF8Encoding(false));
                        }
                    }
                }
                state[fi.Name] = fi.Length;
            }
            Directory.CreateDirectory(Root);
            File.WriteAllLines(stateFile, state.Select(kv => kv.Key + "\t" + kv.Value.ToString(CI)));
        }

        // ---------------------------------------------------------------- what it means

        private static bool IsAb(string tx) => tx.StartsWith("AB ", StringComparison.Ordinal);

        private static void Summarize(InsightProject p)
        {
            var L = p.Lines.OrderBy(x => x.t).ToList();
            p.First = L.First().t; p.Last = L.Last().t;
            // time: the gaps of 10 minutes or less between events
            double min = 0;
            for (int i = 1; i < L.Count; i++) { double d = (L[i].t - L[i - 1].t).TotalMinutes; if (d <= 10) min += d; }
            p.Hours = Math.Round(min / 60, 1);

            var tools = L.Where(x => x.kind == "tool").GroupBy(x => x.name).Select(g => (name: g.Key, n: g.Count())).OrderByDescending(x => x.n).ToList();
            var abTx = L.Where(x => x.kind == "tx" && IsAb(x.name)).GroupBy(x => x.name).Select(g => (name: g.Key, n: g.Count())).OrderByDescending(x => x.n).ToList();
            var undone = L.Where(x => x.kind == "undo" && IsAb(x.name)).GroupBy(x => x.name).Select(g => (name: g.Key, n: g.Count())).OrderByDescending(x => x.n).ToList();
            var manual = L.Where(x => x.kind == "tx" && !IsAb(x.name)).GroupBy(x => x.name).Select(g => (name: g.Key, n: g.Count())).OrderByDescending(x => x.n).ToList();
            var cmds = L.Where(x => x.kind == "cmd" && (x.detail == "" || x.detail.StartsWith("ID_") || x.detail.Contains("_"))).GroupBy(x => x.name).Select(g => (name: g.Key, n: g.Count())).OrderByDescending(x => x.n).ToList();
            var cancelled = L.Where(x => x.kind == "cmd" && (x.detail == "cancelled" || x.detail == "failed")).GroupBy(x => x.name + " (" + x.detail + ")").Select(g => (name: g.Key, n: g.Count())).OrderByDescending(x => x.n).ToList();
            // after an AB tool: hand edits of what the tool made ("after": name = the AB transaction, detail = action|category|count)
            var after = L.Where(x => x.kind == "after").Select(x => { string[] c = x.detail.Split('|'); int.TryParse(c.Length > 2 ? c[2] : "1", out int n); return (tool: x.name, action: c[0], cat: c.Length > 1 ? c[1] : "", n: Math.Max(1, n)); })
                         .GroupBy(x => (x.tool, x.action, x.cat)).Select(g => (g.Key.tool, g.Key.action, g.Key.cat, times: g.Count(), n: g.Sum(x => x.n))).OrderByDescending(x => x.times).ToList();
            var results = L.Where(x => x.kind == "result").Select(x => (tool: x.name, text: x.detail)).ToList();
            // a tool opened without making anything before the next tool / the end
            var empty = new Dictionary<string, int>();
            for (int i = 0; i < L.Count; i++)
            {
                if (L[i].kind != "tool") continue;
                bool made = false;
                for (int k = i + 1; k < L.Count && L[k].kind != "tool"; k++)
                    if ((L[k].kind == "tx" && IsAb(L[k].name)) || L[k].kind == "result") { made = true; break; }
                if (!made) empty[L[i].name] = (empty.TryGetValue(L[i].name, out int e) ? e : 0) + 1;
            }
            var warnings = results.SelectMany(r => r.text.Split('|').Skip(1).Select(w => (r.tool, w: Regex.Replace(w.Trim(), @"\d+(\.\d+)?", "#"))))
                                  .Where(x => x.w.Length > 3).GroupBy(x => (x.tool, x.w)).Select(g => (g.Key.tool, g.Key.w, n: g.Count())).OrderByDescending(x => x.n).ToList();

            var s = p.Suggestions;
            foreach (var a in after.Where(x => x.times >= 3).Take(6))
                s.Add($"After \"{a.tool}\" you did \"{a.action}\" on {a.cat} by hand {a.times} times ({a.n} elements) - the tool could do it.");
            foreach (var u in undone.Where(x => x.n >= 2).Take(4))
                s.Add($"\"{u.name}\" was undone {u.n} times - something in its result is not what you want.");
            foreach (var kv in empty.Where(x => x.Value >= 3).OrderByDescending(x => x.Value).Take(4))
                s.Add($"{kv.Key} was opened {kv.Value} times without making anything - the window may be confusing or missing an option.");
            foreach (var w in warnings.Where(x => x.n >= 2).Take(5))
                s.Add($"{w.tool} warned {w.n} times: \"{w.w}\".");
            foreach (var m in manual.Where(x => x.n >= 30 && !x.name.StartsWith("Modify", StringComparison.OrdinalIgnoreCase)).Take(5))
                s.Add($"\"{m.name}\" done by hand {m.n} times - a candidate for a tool.");
            foreach (var c in cmds.Where(x => x.n >= 40).Take(5))
                if (!manual.Any(m => m.name.Equals(c.name, StringComparison.OrdinalIgnoreCase)))
                    s.Add($"Command \"{c.name}\" used {c.n} times.");
            foreach (var c in cancelled.Where(x => x.n >= 5).Take(4))
                s.Add($"{c.name}: {c.n} times.");

            // the text shown
            var sb = new StringBuilder();
            sb.AppendLine($"{p.Name}   ·   {Program}   ·   {p.First:dd MMM yyyy} → {p.Last:dd MMM yyyy}   ·   about {p.Hours.ToString("0.#", CI)} h");
            sb.AppendLine();
            sb.AppendLine("SUGGESTIONS");
            if (s.Count == 0) sb.AppendLine("  none yet - keep working, they come from what you repeat.");
            foreach (string x in s) sb.AppendLine("  ● " + x);
            sb.AppendLine();
            void Block(string title, IEnumerable<(string name, int n)> items)
            {
                var l = items.Take(12).ToList();
                if (l.Count == 0) return;
                sb.AppendLine(title);
                foreach (var it in l) sb.AppendLine($"  {it.n,5}  {it.name}");
                sb.AppendLine();
            }
            Block("AB TOOLS OPENED", tools);
            Block("AB TOOLS - WHAT WAS MADE", abTx);
            Block("DONE BY HAND (changes)", manual);
            Block("COMMANDS", cmds);
            Block("CANCELLED / FAILED", cancelled);
            if (after.Count > 0)
            {
                sb.AppendLine("HAND EDITS AFTER AB TOOLS");
                foreach (var a in after.Take(12)) sb.AppendLine($"  {a.times,5}  {a.tool} → {a.action} on {a.cat}");
                sb.AppendLine();
            }
            p.Summary = sb.ToString();

            // the JSON for Claude (no coordinates, no model data)
            string J(string v) => "\"" + (v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            string Arr(IEnumerable<(string name, int n)> items, string k) => "[" + string.Join(",", items.Take(20).Select(i => "{\"" + k + "\":" + J(i.name) + ",\"count\":" + i.n + "}")) + "]";
            var js = new StringBuilder();
            js.Append("{\n");
            js.Append("  \"program\": ").Append(J(Program)).Append(",\n");
            js.Append("  \"project\": ").Append(J(p.Name)).Append(",\n");
            js.Append("  \"from\": ").Append(J(p.First.ToString("yyyy-MM-dd", CI))).Append(", \"to\": ").Append(J(p.Last.ToString("yyyy-MM-dd", CI))).Append(",\n");
            js.Append("  \"activeHours\": ").Append(p.Hours.ToString("0.#", CI)).Append(",\n");
            js.Append("  \"abToolsOpened\": ").Append(Arr(tools, "tool")).Append(",\n");
            js.Append("  \"abToolsOpenedWithoutResult\": ").Append(Arr(empty.Select(x => (x.Key, x.Value)), "tool")).Append(",\n");
            js.Append("  \"abTransactions\": ").Append(Arr(abTx, "name")).Append(",\n");
            js.Append("  \"abUndone\": ").Append(Arr(undone, "name")).Append(",\n");
            js.Append("  \"handEditsAfterTools\": [").Append(string.Join(",", after.Take(20).Select(a => "{\"tool\":" + J(a.tool) + ",\"action\":" + J(a.action) + ",\"category\":" + J(a.cat) + ",\"times\":" + a.times + ",\"elements\":" + a.n + "}"))).Append("],\n");
            js.Append("  \"handActions\": ").Append(Arr(manual, "name")).Append(",\n");
            js.Append("  \"commands\": ").Append(Arr(cmds, "name")).Append(",\n");
            js.Append("  \"cancelledOrFailed\": ").Append(Arr(cancelled, "name")).Append(",\n");
            js.Append("  \"warnings\": [").Append(string.Join(",", warnings.Take(15).Select(w => "{\"tool\":" + J(w.tool) + ",\"text\":" + J(w.w) + ",\"count\":" + w.n + "}"))).Append("],\n");
            js.Append("  \"suggestions\": [").Append(string.Join(",", s.Select(J))).Append("]\n");
            js.Append("}");
            p.Json = js.ToString();
        }

        public static string ForClaude(InsightProject p) =>
            $"AB Insight - {Program} - project \"{p.Name}\" ({p.First:dd MMM yyyy} to {p.Last:dd MMM yyyy}, about {p.Hours.ToString("0.#", CI)} h of work).\n" +
            "What I did with AB Bridges and by hand on this project - please suggest what to add, remove or change in the add-in.\n\n" +
            "```json\n" + p.Json + "\n```\n";

        // ---------------------------------------------------------------- the window

        public static void Show(IWin32Window owner)
        {
            using (var f = new InsightForm()) f.ShowDialog(owner);
        }
    }

    internal sealed class InsightForm : Form
    {
        private readonly ListView _list;
        private readonly TextBox _text;
        private readonly Label _msg;
        private List<InsightProject> _all = new List<InsightProject>();

        public InsightForm()
        {
            Text = "AB Insight - " + Insight.Program;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1040, 620); MinimumSize = new Size(800, 460);
            Font = ABBridgesRevit.Ui.F("Segoe UI", 9f); BackColor = Color.FromArgb(247, 248, 250);
            try { Brand.SetIcon(this); } catch { }

            var head = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Color.FromArgb(31, 58, 95) };
            head.Controls.Add(new Label { Text = "AB Insight", ForeColor = Color.White, Font = ABBridgesRevit.Ui.F("Segoe UI Semibold", 12f), AutoSize = true, Location = new Point(14, 12) });
            head.Controls.Add(new Label { Text = "what you did on each project, and what the add-in could do better", ForeColor = Color.FromArgb(175, 192, 214), AutoSize = true, Location = new Point(120, 16) });

            _list = new ListView { Dock = DockStyle.Left, Width = 430, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, BorderStyle = BorderStyle.None, BackColor = Color.White };
            _list.Columns.Add("Project", 200); _list.Columns.Add("Hours", 60, HorizontalAlignment.Right); _list.Columns.Add("Suggestions", 80, HorizontalAlignment.Right); _list.Columns.Add("Last", 80);
            _list.SelectedIndexChanged += (s, e) => ShowSel();

            _text = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = ABBridgesRevit.Ui.F("Consolas", 9.5f), BackColor = Color.White, BorderStyle = BorderStyle.None };
            var gap = new Panel { Dock = DockStyle.Left, Width = 8, BackColor = Color.FromArgb(247, 248, 250) };
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 6), BackColor = Color.FromArgb(247, 248, 250) };
            body.Controls.Add(_text); body.Controls.Add(gap); body.Controls.Add(_list);

            var foot = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Color.White };
            _msg = new Label { Location = new Point(14, 16), AutoSize = true, ForeColor = Color.DimGray };
            var copy = new ABBridgesRevit.AbButton { Text = "Copy for Claude", Size = new Size(140, 30), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            var clear = new ABBridgesRevit.AbButton { Text = "Clear", Size = new Size(90, 30), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            var close = new ABBridgesRevit.AbButton { Text = "Close", Size = new Size(90, 30), Anchor = AnchorStyles.Top | AnchorStyles.Right, DialogResult = DialogResult.Cancel };
            foot.Controls.AddRange(new Control[] { _msg, copy, clear, close });
            foot.Layout += (s, e) => { close.Location = new Point(foot.Width - 104, 9); clear.Location = new Point(close.Left - 98, 9); copy.Location = new Point(clear.Left - 148, 9); };
            copy.Click += (s, e) =>
            {
                InsightProject p = Sel();
                if (p == null) { _msg.Text = "Choose a project."; return; }
                try { Clipboard.SetText(Insight.ForClaude(p)); _msg.Text = "Copied - paste it in the chat with Claude."; }
                catch (Exception ex) { _msg.Text = "Could not copy: " + ex.Message; }
            };
            clear.Click += (s, e) =>
            {
                InsightProject p = Sel();
                if (p == null) { _msg.Text = "Choose a project."; return; }
                if (MessageBox.Show(this, $"Clear everything AB Insight kept for \"{p.Name}\"?\n\nThe project itself is not changed.", "AB Insight", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Insight.Clear(p.Key);
                Reload();
                _msg.Text = "Cleared: " + p.Name;
            };
            CancelButton = close;
            Controls.Add(body); Controls.Add(foot); Controls.Add(head);
            Shown += (s, e) => { Cursor = Cursors.WaitCursor; Reload(); Cursor = Cursors.Default; DarkMode.Apply(this); };
        }

        private InsightProject Sel() => _list.SelectedItems.Count == 0 ? null : _list.SelectedItems[0].Tag as InsightProject;

        private void Reload()
        {
            _all = Insight.Projects();
            _list.Items.Clear();
            foreach (InsightProject p in _all)
            {
                var it = new ListViewItem(new[] { p.Name, p.Hours.ToString("0.#", CultureInfo.InvariantCulture), p.Suggestions.Count.ToString(), p.Last.ToString("dd MMM") }) { Tag = p };
                _list.Items.Add(it);
            }
            if (_list.Items.Count > 0) _list.Items[0].Selected = true;
            else _text.Text = Insight.On ? "Nothing kept yet - AB Insight starts with the next work in " + Insight.Program + "." : "AB Insight is Off (About > Settings).";
            _msg.Text = Insight.On ? $"{_all.Count} project(s)  ·  kept 6 months on this computer" : "AB Insight is Off";
        }

        private void ShowSel()
        {
            InsightProject p = Sel();
            _text.Text = p == null ? "" : p.Summary.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
        }
    }
}
