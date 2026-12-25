// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Вкладка "Снимки": все сохранённые сканирования, сравнение любых двух и сколько их хранить. Само сравнение - в Compare.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Слева снимки, два отмечены галочками; справа, чем они отличаются.</summary>
    class ComparePane : Panel
    {
        const string On = "\u2611", Off = "\u2610";
        static readonly int[] Sizes = { 5, 10, 20, 50, 100 };
        readonly ListView shots = new ListView { Name = "shots", Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, MultiSelect = false, HideSelection = false, ShowItemToolTips = true, AccessibleName = "Снимки сети" };
        readonly ListView lv = new ListView { Name = "diff", Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, ShowItemToolTips = true, AccessibleName = "Различия" };
        readonly Label sum = new Label { Name = "sum", Dock = DockStyle.Top, UseMnemonic = false }, how = new Label { Name = "how", Dock = DockStyle.Top, UseMnemonic = false };
        readonly CheckBox all = new CheckBox { Text = "Показать и те, что не изменились", AutoSize = true, Name = "all" };
        readonly ComboBox keep = new ComboBox { Name = "keep", DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Сколько снимков хранить" };
        readonly Button drop = new Button { Text = "Удалить отмеченные", AutoSize = true, Name = "drop" }, last = new Button { Text = "Сравнить два последних", AutoSize = true, Name = "last" };
        readonly SplitContainer split = new SplitContainer { Dock = DockStyle.Fill };
        readonly Func<string, string> myName; readonly Action keepChanged; readonly float k;
        readonly Baseline baseline;
        readonly List<Shot> picked = new List<Shot>();      // не больше двух, в порядке отметки
        List<Shot> items = new List<Shot>(); readonly List<Shot> foreign = new List<Shot>();      // открытые из файла
        bool filling, placed;

        /// <param name="nameOf">Нынешнее название устройства по MAC: человек мог дать его уже после того сканирования.</param>
        /// <param name="changed">Человек выбрал, сколько снимков хранить (Shot.Keep).</param>
        public ComparePane(float scale, Baseline baseline, Func<string, string> nameOf, Action changed)
        {
            this.baseline = baseline;
            k = scale; myName = nameOf; keepChanged = changed; Func<int, int> z = v => (int)(v * k);
            how.Padding = new Padding(z(8), z(6), z(8), 0); how.Height = z(46);
            how.Text = "Каждое полное сканирование сохраняется само, это снимок сети. Отметьте щелчком любые два снимка, и справа будет видно, что изменилось.";
            string[] n = { "", "Дата и время", "Устройств", "Изменений", "Адреса" }; int[] w = { 72, 164, 88, 94, 185 };
            for (int i = 0; i < n.Length; i++) shots.Columns.Add(n[i], z(w[i]));
            shots.MouseClick += (s, e) => { ListViewItem it = shots.GetItemAt(e.X, e.Y); if (it != null && e.Button == MouseButtons.Left) Toggle((Shot)it.Tag); };
            shots.KeyDown += (s, e) => { if (e.KeyCode == Keys.Space && shots.FocusedItem != null) { Toggle((Shot)shots.FocusedItem.Tag); e.Handled = e.SuppressKeyPress = true; } };
            n = new[] { "Что", "Адрес", "Моё название", "Вероятно, это", "Что изменилось", "Имя в сети", "MAC", "Производитель" }; w = new[] { 90, 110, 130, 160, 310, 130, 135, 150 };
            for (int i = 0; i < n.Length; i++) lv.Columns.Add(n[i], z(w[i]));
            sum.Height = z(58); sum.Padding = new Padding(z(8), z(6), z(8), 0);
            // Строк бывает от двух до пяти, в узком окне они переносятся
            EventHandler fit = delegate { int h = Math.Max(z(58), TextRenderer.MeasureText(sum.Text, sum.Font, new Size(Math.Max(z(100), sum.Width - z(20)), 9999), TextFormatFlags.WordBreak).Height + z(10)); if (sum.Height != h) sum.Height = h; };
            sum.TextChanged += fit; sum.SizeChanged += fit;

            last.Click += delegate { Latest(); Show2(); };
            drop.Click += delegate { Drop(); };
            var open = new Button { Text = "Из файла...", AutoSize = true, AccessibleName = "Открыть снимок из файла" }; open.Click += delegate { OpenFile(); };
            var dir = new Button { Text = "Папка со снимками", AutoSize = true }; dir.Click += delegate { Directory.CreateDirectory(Shot.Dir); Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + Shot.Dir + "\""); };
            var copy = new Button { Text = "Копировать", AutoSize = true }; copy.Click += delegate { CopyAll(); };
            foreach (int x in Sizes) keep.Items.Add(x.ToString());
            if (!Sizes.Contains(Shot.Keep)) keep.Items.Add(Shot.Keep.ToString());
            keep.Width = z(60); keep.SelectedItem = Shot.Keep.ToString(); keep.SelectionChangeCommitted += delegate { Limit(int.Parse((string)keep.SelectedItem)); };
            all.CheckedChanged += delegate { ShowDiff(); };
            FlowLayoutPanel a = Row(last, drop, open, dir), b = Row(Word("Хранить последних снимков:"), keep, Word("для каждой сети, старые удаляются сами")), c = Row(all, copy);
            split.Panel1.Controls.Add(shots);
            split.Panel1.Controls.Add(Row(BaseButton(Baseline.Set), BaseButton(Baseline.Compare), BaseButton(Baseline.Remove)));
            split.Panel1.Controls.Add(b); split.Panel1.Controls.Add(a);
            split.Panel2.Controls.Add(lv); split.Panel2.Controls.Add(sum); split.Panel2.Controls.Add(c);
            Controls.Add(split); Controls.Add(how);
            split.SizeChanged += delegate { if (placed || split.Width < z(700)) return; placed = true; split.Panel1MinSize = z(250); split.Panel2MinSize = z(250); split.SplitterDistance = Math.Min(z(631), split.Width / 2); };
        }

        public event Action BaselineChanged;
        public void CompareBaseline() { RunBaseline(Baseline.Compare); }
        Button BaseButton(string command)
        {
            var button = new Button { Text = command, AutoSize = true };
            button.Click += delegate { RunBaseline(command); };
            return button;
        }

        async void RunBaseline(string command)
        {
            string message = await baseline.Run(command, picked, text => System.Threading.Tasks.Task.FromResult(
                Theme.Say(FindForm(), text, Baseline.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, null, null, true) == DialogResult.Yes));
            if (message == null) return;
            Show2();
            if (command != Baseline.Compare && BaselineChanged != null) BaselineChanged();
            if (message != "") Theme.Say(FindForm(), message, Baseline.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        FlowLayoutPanel Row(params Control[] l)
        {
            var p = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding((int)(5 * k), (int)(3 * k), 0, (int)(3 * k)) };
            foreach (Control c in l) { if (c is CheckBox) c.Margin = new Padding((int)(3 * k), (int)(7 * k), (int)(14 * k), 0); p.Controls.Add(c); }
            return p;
        }
        Label Word(string s) { return new Label { Text = s, AutoSize = true, UseMnemonic = false, Margin = new Padding((int)(3 * k), (int)(7 * k), (int)(3 * k), 0) }; }

        /// <summary>Перечитать снимки с диска. fresh - отметить два последних, иначе оставить прежние отметки.</summary>
        public void Reload(bool fresh)
        {
            baseline.Reset();
            items = Shot.All(); List<string> was = picked.Select(p => p.Path).ToList();
            picked.Clear(); picked.AddRange(was.Select(p => Everything().FirstOrDefault(s => s.Path == p)).Where(s => s != null));
            if (fresh || picked.Count == 0) Latest();
            Show2();
        }
        public void LeaveNetwork()
        {
            if (baseline.Was == null) return;
            baseline.Reset();
            ShowDiff();
        }
        IEnumerable<Shot> Everything() { return foreign.Concat(items); }

        /// <summary>Последний снимок и предыдущий снимок той же сети.</summary>
        void Latest()
        {
            baseline.Reset();
            picked.Clear(); if (items.Count == 0) return;
            Shot b = items[0], a = items.Skip(1).FirstOrDefault(s => s.Same(b)) ?? items.Skip(1).FirstOrDefault();
            if (a != null) picked.Add(a); picked.Add(b);
        }

        void Toggle(Shot s)
        {
            baseline.Reset();
            if (!picked.Remove(s)) { picked.Add(s); if (picked.Count > 2) picked.RemoveAt(0); }      // третий снимок снимает самую давнюю отметку
            Show2();
        }
        Shot Was { get { return picked.Count < 2 ? baseline.Was : picked.OrderBy(x => x.When).First(); } }
        Shot Now { get { return picked.Count < 2 ? baseline.Now : picked.OrderBy(x => x.When).Last(); } }

        void Show2() { ShowShots(); ShowDiff(); }
        /// <summary>Сменилась схема: у строк свои цвета.</summary>
        public void Repaint() { if (shots.Items.Count > 0) Show2(); }

        void ShowShots()
        {
            List<Shot> l = Everything().ToList();
            if (shots.Items.Count != l.Count || !l.SequenceEqual(shots.Items.Cast<ListViewItem>().Select(i => (Shot)i.Tag)))
            {
                shots.BeginUpdate(); shots.Items.Clear();
                foreach (Shot s in l)
                {
                    int at = items.IndexOf(s); Shot before = at < 0 ? null : items.Skip(at + 1).FirstOrDefault(x => x.Same(s));
                    string n = before == null ? "" : Diff.Find(before, s).Count(d => d.Kind != Change.Same).ToString();
                    shots.Items.Add(new ListViewItem(new[] { "", Dates.Exact(s.When), s.Items.Count.ToString(), n, Lang.T(at < 0 ? "файл " + Path.GetFileName(s.Path) : Net.ToText(s.From) + " - " + Net.ToText(s.To)) })
                        { Tag = s, ToolTipText = Theme.Fold(Lang.T(before == null ? "Предыдущего снимка этой сети нет, сравнить не с чем" : "Изменений с предыдущего снимка этой сети: " + n)) });
                }
                shots.EndUpdate();
            }
            foreach (ListViewItem it in shots.Items)
            {
                var s = (Shot)it.Tag; bool on = picked.Contains(s);
                it.SubItems[0].Text = Lang.T(on ? On + (s == Now ? " стало" : s == Was ? " было" : "") : Off);
                it.BackColor = on ? Theme.Mix(Theme.Back, Theme.Caption, 0.35) : Theme.Back; it.ForeColor = on ? Theme.On(it.BackColor) : Theme.Text;
            }
            drop.Enabled = picked.Any(items.Contains); drop.Text = picked.Count(items.Contains) == 1 ? "Удалить отмеченный" : "Удалить отмеченные"; last.Enabled = items.Count > 1;
        }

        static readonly string[] Words = { "новое", "пропало", "изменилось", "без изменений" };
        static Color Tint(Change c) { return c == Change.Same ? Theme.Back : Theme.Mix(Theme.Back, c == Change.New ? Color.FromArgb(40, 170, 70) : c == Change.Gone ? Color.FromArgb(220, 60, 60) : Color.FromArgb(240, 180, 0), Theme.Dark ? 0.35 : 0.25); }

        void ShowDiff()
        {
            lv.Items.Clear(); Shot a = Was, b = Now;
            if (a == null || b == null)
            {
                sum.Text = items.Count == 0 ? "Снимков ещё нет. Нажмите \"Сканировать\": каждое полное сканирование сохраняется само." : items.Count + foreign.Count == 1 ? "Пока один снимок. Сканируйте ещё раз, и их можно будет сравнить." : "Отмечено снимков: " + picked.Count + ". Чтобы сравнить, отметьте два.";
                return;
            }
            List<Diff> l = Diff.Find(a, b); Func<Change, int> n = c => l.Count(d => d.Kind == c);
            sum.Text = (baseline.Was == null ? "" : Lang.T(Baseline.Title) + "\n") + "Было " + Dates.Exact(a.When) + ", стало " + Dates.Exact(b.When) + ".\nНовых: " + n(Change.New) + ", пропало: " + n(Change.Gone) + ", изменилось: " + n(Change.Changed) + ", без изменений: " + n(Change.Same) + "." +
                (!a.Same(b) ? "\nПохоже, это разные сети или разные диапазоны адресов: почти всё будет новым или пропавшим." : n(Change.Gone) > 0 ? "\nПропало - значит не ответило в тот раз: телефон мог спать, а компьютер быть выключен." : "") + Diff.Blind(a, b);
            lv.BeginUpdate();
            foreach (Diff d in l.Where(x => all.Checked || x.Kind != Change.Same))
            {
                Seen s = d.Any; string name = s.Mac == "" ? "" : myName(s.Mac); if (name == "") name = s.Name != "" ? s.Name : d.Was != null ? d.Was.Name : "";
                lv.Items.Add(new ListViewItem(new[] { Lang.T(Words[(int)d.Kind]), s.IpText, name, Lang.T(KdgNetScanner.Kind.Up(s.Kind)), d.Description, s.Host, Macs.Show(s.Mac), KdgNetScanner.Kind.VendorOf(s.Mac) }) { BackColor = Tint(d.Kind), ForeColor = Theme.Text, ToolTipText = Theme.Fold(d.Description) });
            }
            lv.EndUpdate();
        }

        void Limit(int n)
        {
            if (filling || n == Shot.Keep) return;
            int extra = Shot.Extra(items, n).Count;
            if (extra > 0 && Theme.Say(FindForm(), "Хранить по " + n + " последних снимков каждой сети?\n\nСтарых снимков будет удалено сейчас: " + extra + ". Вернуть их нельзя.", App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, null, null, true) != DialogResult.Yes)
            { filling = true; keep.SelectedItem = Shot.Keep.ToString(); filling = false; return; }
            Shot.Keep = n; keepChanged(); Shot.Trim(); Reload(false);
        }

        void Drop()
        {
            List<Shot> l = picked.Where(items.Contains).OrderBy(x => x.When).ToList(); if (l.Count == 0) return;
            if (Theme.Say(FindForm(), (l.Count == 1 ? "Удалить этот снимок?" : "Удалить эти снимки?") + "\n\n" + string.Join("\n", l.Select(x => x.Title).ToArray()) + "\n\nВернуть их будет нельзя.", App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, null, null, true) != DialogResult.Yes) return;
            foreach (Shot s in l) try { File.Delete(s.Path); } catch (IOException ex) { Failed(ex); break; } catch (UnauthorizedAccessException ex) { Failed(ex); break; }
            Reload(false);
        }
        void Failed(Exception ex) { Theme.Say(FindForm(), "Снимок не удалён:\n" + ex.Message, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); }

        void OpenFile()
        {
            using (var dlg = new OpenFileDialog { Filter = Lang.T("Снимок сети (*.xml)|*.xml") })
            {
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                Shot s = Everything().FirstOrDefault(x => string.Equals(x.Path, dlg.FileName, StringComparison.OrdinalIgnoreCase));
                if (s == null) { s = Shot.Load(dlg.FileName); if (s != null) foreign.Insert(0, s); }
                if (s == null) { Theme.Say(FindForm(), "Это не снимок сети, или файл испорчен.", App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (!picked.Contains(s)) Toggle(s); else Show2();
            }
        }

        void CopyAll()
        {
            if (Was == null) return;
            var t = new List<string> { "Было: " + Was.Title, "Стало: " + Now.Title, string.Join("\r\n", sum.Text.Split('\n').Skip(1).ToArray()), "", string.Join("\t", lv.Columns.Cast<ColumnHeader>().Select(c => c.Text).ToArray()) };
            t.AddRange(lv.Items.Cast<ListViewItem>().Select(i => string.Join("\t", i.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(x => x.Text).ToArray())));
            try { Clipboard.SetText(string.Join("\r\n", t.ToArray())); } catch (System.Runtime.InteropServices.ExternalException) { }
        }
    }
}
