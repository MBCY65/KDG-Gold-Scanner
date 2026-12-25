// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Вкладка "Снимки" для Linux: все сохранённые сканирования, сравнение любых двух и сколько их хранить. Само сравнение - в общем Compare.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace KdgNetScanner
{
    class ShotRow { public Shot Shot; public string Mark = "", Count = "", Where = ""; public bool On; }
    class ShotSheet : Sheet<ShotRow>
    {
        static readonly string[] H = { "", "Дата и время", "Устройств", "Изменений", "Адреса" };
        public ShotSheet() { Widths = new double[] { 78, 165, 85, 90, 200 }; CanSort = false; Widen(); foreach (string s in new[] { "до", "после" }) Widths[0] = Math.Max(Widths[0], Width(Lang.T(s), false) + 38); }
        protected override string[] Heads { get { return H; } }
        protected override string Text(ShotRow r, int c) { return c == 0 ? Lang.T(r.Mark) : c == 1 ? Dates.Exact(r.Shot.When) : c == 2 ? r.Shot.Items.Count.ToString() : Lang.T(c == 3 ? r.Count : r.Where); }
        protected override Color? Fill(ShotRow r) { return r.On ? Look.Mix(Look.Back, Look.Caption, 0.35) : (Color?)null; }
        protected override double Lead(DrawingContext g, double x, double y, ShotRow r, int c)
        {
            if (c != 0) return 6; var pen = new Pen(new SolidColorBrush(Ink(r)), 1.2); g.DrawRectangle(null, pen, new Rect(x + 7.5, y + 4.5, 12, 12));
            if (r.On) { g.DrawLine(pen, new Point(x + 10, y + 10.5), new Point(x + 12.5, y + 13.5)); g.DrawLine(pen, new Point(x + 12.5, y + 13.5), new Point(x + 17, y + 7)); }
            return 25;
        }
    }

    class DiffSheet : Sheet<Diff>
    {
        public static readonly string[] H = { "Что", "Адрес", "Моё название", "Вероятно, это", "Что изменилось", "Имя в сети", "MAC", "Производитель" }, Marks = { "новое", "пропало", "изменилось", "без изменений" };
        public Func<Diff, string> Name = d => "";
        public DiffSheet() { Widths = new double[] { 115, 115, 130, 160, 310, 130, 140, 150 }; CanSort = false; Widen(); }
        protected override string[] Heads { get { return H; } }
        public string Cell(Diff d, int c) { Seen s = d.Any; return c == 0 ? Lang.T(Marks[(int)d.Kind]) : c == 1 ? s.IpText : c == 2 ? Name(d) : c == 3 ? Lang.T(Kind.Up(s.Kind)) : c == 4 ? d.Description : c == 5 ? s.Host : c == 6 ? Macs.Show(s.Mac) : Lang.T(Kind.VendorOf(s.Mac)); }
        protected override string Text(Diff d, int c) { return Cell(d, c); }
        protected override Color? Fill(Diff d) { return d.Kind == Change.Same ? (Color?)null : Look.Mix(Look.Back, d.Kind == Change.New ? Color.FromRgb(40, 170, 70) : d.Kind == Change.Gone ? Color.FromRgb(220, 60, 60) : Color.FromRgb(240, 180, 0), Look.Dark ? 0.35 : 0.25); }
        protected override Color Ink(Diff d) { return Look.Text; }
    }

    /// <summary>Слева снимки, два отмечены галочками; справа, чем они отличаются.</summary>
    class ShotPane : DockPanel
    {
        static readonly int[] Sizes = { 5, 10, 20, 50, 100 };
        readonly ShotSheet shots = new ShotSheet(); readonly DiffSheet diff = new DiffSheet();
        readonly TextBlock sum = Word(""); readonly CheckBox all = new CheckBox { Content = "Показать и те, что не изменились" };
        readonly ComboBox keep = new ComboBox { MinWidth = 70 }; readonly Button drop, last; readonly Action keepChanged;
        readonly Baseline baseline;
        readonly List<Shot> picked = new List<Shot>();      // не больше двух, в порядке отметки
        List<Shot> items = new List<Shot>(); readonly List<Shot> foreign = new List<Shot>();      // открытые из файла
        bool filling;

        static TextBlock Word(string s) { return new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }; }
        static Button Act(string s, Action a) { var b = new Button { Content = s }; b.Click += delegate { a(); }; return b; }
        static WrapPanel Row(params Control[] l) { var p = new WrapPanel { Margin = new Thickness(6, 3) }; foreach (Control c in l) { c.Margin = new Thickness(3, 2); p.Children.Add(c); } return p; }
        static DockPanel Half(Control top, Control body, params Control[] bottom)
        {
            var p = new DockPanel(); if (top != null) { SetDock(top, Dock.Top); p.Children.Add(top); } foreach (Control c in bottom) { SetDock(c, Dock.Bottom); p.Children.Add(c); } p.Children.Add(body); return p;
        }
        Window Host { get { return (Window)TopLevel.GetTopLevel(this); } }

        /// <param name="nameOf">Нынешнее название устройства по MAC: человек мог дать его уже после того сканирования.</param>
        /// <param name="changed">Человек выбрал, сколько снимков хранить (Shot.Keep).</param>
        public ShotPane(Baseline baseline, Func<string, string> nameOf, Action changed)
        {
            this.baseline = baseline;
            keepChanged = changed; last = Act("Сравнить два последних", () => { Latest(); Show2(); }); drop = Act("Удалить отмеченные", Drop);
            diff.Name = d => { Seen s = d.Any; string n = s.Mac == "" ? "" : nameOf(s.Mac); return n != "" ? n : s.Name != "" ? s.Name : d.Was != null ? d.Was.Name : ""; };
            TextBlock how = Word("Каждое полное сканирование сохраняется само, это снимок сети. Отметьте щелчком любые два снимка, и справа будет видно, что изменилось."); how.Margin = new Thickness(9, 6, 9, 4); SetDock(how, Dock.Top); Children.Add(how);
            foreach (int x in Sizes.Concat(new[] { Shot.Keep }).Distinct().OrderBy(x => x)) keep.Items.Add(x); keep.SelectedItem = Shot.Keep;
            keep.SelectionChanged += delegate { if (!filling && keep.SelectedItem != null) Limit((int)keep.SelectedItem); }; all.IsCheckedChanged += delegate { ShowDiff(); }; shots.Clicked += r => Toggle(r.Shot);
            sum.Margin = new Thickness(9, 4); sum.MinHeight = 52;
            DockPanel a = Half(null, shots.Framed(), Row(Word("Хранить последних снимков:"), keep, Word("для каждой сети, старые удаляются сами")), Row(last, drop, Act("Из файла...", OpenFile), Act("Папка со снимками", OpenDir)),
                Row(BaseButton(Baseline.Set), BaseButton(Baseline.Compare), BaseButton(Baseline.Remove)));
            DockPanel b = Half(sum, diff.Framed(), Row(all, Act("Копировать", CopyAll)));
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,5,7*") }; g.ColumnDefinitions[0].MinWidth = g.ColumnDefinitions[2].MinWidth = 250; var bar = new GridSplitter(); Grid.SetColumn(bar, 1); Grid.SetColumn(b, 2); g.Children.Add(a); g.Children.Add(bar); g.Children.Add(b); Children.Add(g);
        }

        public event Action BaselineChanged;
        public void CompareBaseline() { RunBaseline(Baseline.Compare); }
        Button BaseButton(string command)
        {
            return Act(command, () => RunBaseline(command));
        }

        async void RunBaseline(string command)
        {
            string message = await baseline.Run(command, picked, text => Ask.Sure(Host, text));
            if (message == null) return;
            Show2();
            if (command != Baseline.Compare && BaselineChanged != null) BaselineChanged();
            if (message != "") await Ask.Say(Host, message);
        }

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

        void Show2()
        {
            var rows = new List<ShotRow>();
            foreach (Shot s in Everything())
            {
                int at = items.IndexOf(s); Shot before = at < 0 ? null : items.Skip(at + 1).FirstOrDefault(x => x.Same(s)); bool on = picked.Contains(s);
                rows.Add(new ShotRow { Shot = s, On = on, Mark = !on ? "" : s == Now ? "стало" : s == Was ? "было" : "", Count = before == null ? "" : Diff.Find(before, s).Count(d => d.Kind != Change.Same).ToString(), Where = at < 0 ? "файл " + Path.GetFileName(s.Path) : Net.ToText(s.From) + " - " + Net.ToText(s.To) });
            }
            ShotRow cur = shots.Current; shots.Picked.Clear(); shots.Show(rows); shots.Current = cur == null ? null : rows.FirstOrDefault(r => r.Shot.Path == cur.Shot.Path);      // строку выделяет галочка, а не выбор
            int n = picked.Count(items.Contains); drop.IsEnabled = n > 0; drop.Content = n == 1 ? "Удалить отмеченный" : "Удалить отмеченные"; last.IsEnabled = items.Count > 1; ShowDiff();
        }
        /// <summary>Сменилась схема: у строк свои цвета.</summary>
        public void Repaint() { shots.InvalidateVisual(); diff.InvalidateVisual(); }

        void ShowDiff()
        {
            Shot a = Was, b = Now;
            if (a == null || b == null)
            {
                diff.Show(new List<Diff>());
                sum.Text = items.Count == 0 ? "Снимков ещё нет. Нажмите \"Сканировать\": каждое полное сканирование сохраняется само." : items.Count + foreign.Count == 1 ? "Пока один снимок. Сканируйте ещё раз, и их можно будет сравнить." : "Отмечено снимков: " + picked.Count + ". Чтобы сравнить, отметьте два.";
                return;
            }
            List<Diff> l = Diff.Find(a, b); Func<Change, int> n = c => l.Count(d => d.Kind == c);
            sum.Text = (baseline.Was == null ? "" : Lang.T(Baseline.Title) + "\n") + "Было " + Dates.Exact(a.When) + ", стало " + Dates.Exact(b.When) + ".\nНовых: " + n(Change.New) + ", пропало: " + n(Change.Gone) + ", изменилось: " + n(Change.Changed) + ", без изменений: " + n(Change.Same) + "." +
                (!a.Same(b) ? "\nПохоже, это разные сети или разные диапазоны адресов: почти всё будет новым или пропавшим." : n(Change.Gone) > 0 ? "\nПропало - значит не ответило в тот раз: телефон мог спать, а компьютер быть выключен." : "") + Diff.Blind(a, b);
            diff.Show(l.Where(x => all.IsChecked == true || x.Kind != Change.Same).ToList());
        }

        async void Limit(int n)
        {
            if (n == Shot.Keep) return; int extra = Shot.Extra(items, n).Count;
            if (extra > 0 && !await Ask.Sure(Host, "Хранить по " + n + " последних снимков каждой сети?\n\nСтарых снимков будет удалено сейчас: " + extra + ". Вернуть их нельзя.")) { filling = true; keep.SelectedItem = Shot.Keep; filling = false; return; }
            Shot.Keep = n; keepChanged(); Shot.Trim(); Reload(false);
        }

        async void Drop()
        {
            List<Shot> l = picked.Where(items.Contains).OrderBy(x => x.When).ToList(); if (l.Count == 0) return;
            if (!await Ask.Sure(Host, (l.Count == 1 ? "Удалить этот снимок?" : "Удалить эти снимки?") + "\n\n" + string.Join("\n", l.Select(x => x.Title)) + "\n\nВернуть их будет нельзя.")) return;
            string bad = null; foreach (Shot s in l) try { File.Delete(s.Path); } catch (IOException ex) { bad = ex.Message; break; } catch (UnauthorizedAccessException ex) { bad = ex.Message; break; }
            Reload(false); if (bad != null) await Ask.Say(Host, "Снимок не удалён:\n" + bad);
        }

        async void OpenDir() { try { Directory.CreateDirectory(Shot.Dir); if (!await Tool.Open(Shot.Dir)) await Ask.Say(Host, "Папка не открылась:\n" + Shot.Dir); } catch (Exception ex) { await Ask.Say(Host, "Папка не открылась:\n" + Shot.Dir + "\n\n" + ex.Message); } }

        async void OpenFile()
        {
            var f = await Host.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Lang.T("Открыть снимок из файла"), FileTypeFilter = new[] { new FilePickerFileType(Lang.T("Снимок сети (*.xml)|*.xml").Split('|')[0]) { Patterns = new[] { "*.xml" } } } });
            string path = f.Count == 0 ? null : f[0].TryGetLocalPath(); if (path == null) return;
            Shot s = Everything().FirstOrDefault(x => x.Path == path); if (s == null) { s = Shot.Load(path); if (s != null) foreign.Insert(0, s); }
            if (s == null) { await Ask.Say(Host, "Это не снимок сети, или файл испорчен."); return; }
            if (!picked.Contains(s)) Toggle(s); else Show2();
        }

        async void CopyAll()
        {
            if (Was == null || Host.Clipboard == null) return;
            var t = new List<string> { "Было: " + Was.Title, "Стало: " + Now.Title, string.Join("\n", sum.Text.Split('\n').Skip(1)), "", string.Join("\t", DiffSheet.H) };
            t.AddRange(diff.Rows.Select(d => string.Join("\t", Enumerable.Range(0, DiffSheet.H.Length).Select(c => diff.Cell(d, c))))); await Host.Clipboard.SetTextAsync(string.Join("\n", t));
        }
    }
}
