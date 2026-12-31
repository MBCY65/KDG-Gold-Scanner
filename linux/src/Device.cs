// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Всё, что можно сделать с одним устройством на Linux: расследование, ответ "что это", SSH, ping, история, удаление, сохранение списка.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace KdgNetScanner
{
    /// <summary>Признаки, по которым сканер решил, что это за устройство.</summary>
    class ClueSheet : Sheet<Clue>
    {
        static readonly string[] H = { "Признак", "Что видно", "О чём говорит" }; public Case Of;
        public ClueSheet() { Widths = new double[] { 175, 400, 290 }; CanSort = false; Widen(); }
        protected override string[] Heads { get { return H; } }
        protected override string Text(Clue x, int c) { return x.Means == "" && c == 2 ? "" : Lang.T(c == 0 ? x.From : c == 1 ? x.Text : x.Means + (Of.Against.Contains(x) ? " (не сходится)" : "")); }
        protected override Color Ink(Clue x) { return Of.Against.Contains(x) ? Look.Warm : Look.Text; }
    }

    /// <summary>Окно "Расследование".</summary>
    class CaseWindow : Sub
    {
        readonly Device d; readonly TextBlock head = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Bold }, sub = new TextBlock { TextWrapping = TextWrapping.Wrap }; readonly SelectableTextBlock more = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        readonly ClueSheet list = new ClueSheet(); readonly Button again, yes; readonly Func<Device, Action<HostResult>, Scanner> probe; Scanner sc;

        public CaseWindow(Window on, Device dev, Func<Device, Action<HostResult>, Scanner> deep, Func<Window, Device, Task> answer, Action<Window, string> lookup) : base(on, "Расследование: " + dev.IpText + (dev.CustomName == "" ? "" : ", " + dev.CustomName), 920, 520)
        {
            d = dev; probe = deep; again = Act("Проверить ещё раз", Run); yes = Act("", async () => { await answer(this, d); Fill(); }); var keys = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { again, yes, Act("Определить по MAC...", () => lookup(this, Macs.Show(d.Mac))), Act("Копировать", async () => { if (Clipboard != null) await Clipboard.SetTextAsync(Words.Each(Story())); }), Act("Закрыть", Close) } };
            keys.Children[2].IsEnabled = d.Mac != "";
            foreach (Control key in keys.Children) key.Margin = new Thickness(0, 0, 6, 2);
            var dock = new DockPanel { Margin = new Thickness(12) }; var top = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 8), Children = { head, sub } }; DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(keys, Dock.Bottom); var low = new ScrollViewer { MaxHeight = 130, Content = more, Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(low, Dock.Bottom);
            dock.Children.Add(top); dock.Children.Add(keys); dock.Children.Add(low); dock.Children.Add(list.Framed()); Content = dock; Fill(); Opened += delegate { Run(); }; Closed += delegate { if (sc != null) sc.Stop(); };
        }
        void Fill()
        {
            var c = new Case(d); string known = Kind.FromBase(d, c.Guess), say = known == "" ? c.Guess : known; yes.Content = MainWindow.YesText(d);
            head.Text = say == "" ? "Что это, определить не удалось" : Kind.Up(say) + (c.Level == "" ? "" : " - " + c.Level); sub.Text = (d.Online ? "" : "Сейчас не в сети, показано то, что узнали раньше. ") + "MAC: " + (d.Mac == "" ? "не виден" : Macs.Show(d.Mac));
            list.Of = c; list.Show(c.Clues); more.Text = Kind.Hint(d);
        }
        string Story() { return head.Text + "\n" + sub.Text + "\n\n" + string.Join("\n", new Case(d).Clues.Select(x => x.From + ": " + x.Text + (x.Means == "" ? "" : " -> " + x.Means))); }
        void Run()
        {
            again.IsEnabled = false; sub.Text = "Проверяю глубже, это займёт до полуминуты..."; bool shut = false; Closed += delegate { shut = true; };
            sc = probe(d, r => { if (shut) return; again.IsEnabled = true; Fill(); if (r == null) sub.Text += ". На глубокую проверку не ответило."; });
        }
    }

    /// <summary>Окно "Что это за устройство". Память ответов - в общем Answer.cs.</summary>
    class AnswerWindow : Sub
    {
        readonly ComboBox what = new ComboBox { MinWidth = 280 }; readonly AutoCompleteBox brand = new AutoCompleteBox { MinWidth = 280, FilterMode = AutoCompleteFilterMode.StartsWith, MinimumPrefixLength = 1 }; readonly TextBox model = new TextBox { MaxLength = 60, MinWidth = 280 }, mine = new TextBox { MaxLength = 100, MinWidth = 280 };
        readonly CheckBox unknown = new CheckBox { Content = "Не знаю модель" }; readonly TextBlock note = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 36 }; readonly Button take; readonly Device d; readonly List<string[]> known = Base.Models(); string agreed, like = "";
        public bool Saved, Cleared; public string What { get { return what.SelectedItem as string ?? ""; } } public string Brand { get { return Cut(brand.Text, 40); } } public string Model { get { return unknown.IsChecked == true ? "" : Cut(model.Text, 60); } } public string Mine { get { return Cut(mine.Text, 100); } } string mineStart = ""; public bool MineChanged { get { return Mine != mineStart; } }      /* с тем, что окно показало при открытии (Джон 1387) */
        static string Cut(string s, int n) { s = (s ?? "").Trim(); return s.Length > n ? s.Substring(0, n) : s; }

        public AnswerWindow(Window on, Device dev, IEnumerable<Device> all) : base(on, "Что это за устройство: " + dev.IpText, 560, 100)
        {
            d = dev; this.all = all; Height = double.NaN; SizeToContent = SizeToContent.Height; CanResize = false; take = Act("", () => { model.Text = like; model.Focus(); });
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("125,*"), Margin = new Thickness(16, 12) }; int n = 0;
            Action<string, Control> row = (t, c) => { g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); var l = new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center }; Grid.SetRow(l, n); Grid.SetRow(c, n++); Grid.SetColumn(c, 1); c.Margin = new Thickness(0, 4); c.HorizontalAlignment = HorizontalAlignment.Left; g.Children.Add(l); g.Children.Add(c); };
            row("Что это:", what); row("Марка:", brand); row("", new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Модель перепишите с наклейки снизу или сзади: строка Model или M/N, не S/N. Например: SG108E, а не \"чёрный свитч\"." });
            row("Модель:", model); row("", unknown); row("", note); row("", take); row("Моё название:", mine); row("", new TextBlock { Text = "Любое, как вам удобно: \"Телевизор в спальне\". В интернет не уходит.", TextWrapping = TextWrapping.Wrap });
            var ok = Act("Сохранить", Done); ok.IsDefault = true; var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ok, Act("Отмена", Close) } }; if (d.Answered) keys.Children.Add(Act("Убрать ответ", () => { Saved = Cleared = true; Close(); })); row("", keys); Content = g;
            if (Lang.Code == "ru") what.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((s, _) => new TextBlock { Text = Lang.Short(s) });
            what.ItemsSource = Base.Kinds; brand.ItemsSource = Base.BrandList(all); Fill(Base.Prefill(d, all));
            unknown.IsChecked = d.Answered && d.Model == ""; mine.Text = d.CustomName; mineStart = Mine;
            model.TextChanged += delegate { Check(); }; brand.TextChanged += delegate { Check(); }; unknown.IsCheckedChanged += delegate { Check(); }; Check();
            Opened += delegate { Dispatcher.UIThread.Post(() => { if (what.SelectedIndex < 0) what.Focus(); else if (Brand == "") brand.Focus(); else model.Focus(); }, DispatcherPriority.Background); };
        }
        void Say(string s, bool bad) { note.Text = s; note.Foreground = new SolidColorBrush(bad ? Look.Warm : Look.Text); }
        void Check()
        {
            bool no = unknown.IsChecked == true; string t = model.Text ?? ""; model.IsEnabled = !no; agreed = null; like = ""; string s = no || t.Trim() == "" ? "" : Base.Check(t, Brand, d); if (s == "" && !no) like = Base.Near(t, Brand, known); take.IsVisible = like != ""; take.Content = "Да, это " + like;
            Say(no ? "Хорошо. В базу моделей ничего не попадёт." : like != "" ? "Может быть, это " + like + "? Такая модель уже записана. Если нет, просто сохраните." : s.TrimStart('!'), s != "");
        }
        string[] auto = { "", "", "" }, shown = { "", "", "" }; IEnumerable<Device> all;      // что подставлено автоматически (вид, марка, модель)
        void Set(int i, string v) { if (i == 0) { what.SelectedItem = v; if (what.SelectedItem as string != v) what.SelectedIndex = -1; } else if (i == 1) brand.Text = v; else model.Text = v; }
        void Fill(string[] f) { what.SelectedItem = f[0]; if (what.SelectedItem as string != f[0]) what.SelectedIndex = -1; brand.Text = f[1]; model.Text = f[2]; auto = Now; shown = (string[])f.Clone(); }
        string[] Now { get { return new[] { What, Brand, Cut(model.Text, 60) }; } }
        void Done()
        {
            // 1.39 (Джон 192-194): окно открыто раньше, чем пришёл спор, другая модель или переезд на другой адрес. Живая строка - по MAC в текущем списке.
            // Каждое поле отдельно: если человек его не трогал, а подстановка теперь другая - заменяем и просим нажать ещё раз
            if (!d.Answered)
            {
                Device live = d.Mac == "" || all.Contains(d) ? d : all.Where(x => x.Mac == d.Mac).OrderByDescending(x => x.LastSeen).FirstOrDefault() ?? d;
                string[] f = Base.Prefill(live, all), now = Now; bool changed = false;
                for (int i = 0; i < 3; i++) if (now[i] == auto[i] && f[i] != shown[i]) { Set(i, f[i]); auto[i] = Now[i]; shown[i] = f[i]; changed = true; }      /* только подставленные поля: введённое вручную остаётся ручным (Джон 195 C9) */
                if (changed) { Say("Сведения об устройстве изменились, поля обновлены. Проверьте и нажмите \"Сохранить\" ещё раз.", true); return; }
            }
            if (what.SelectedIndex < 0) { Say("Выберите из списка, что это.", true); what.Focus(); return; } string s = unknown.IsChecked == true ? "" : Base.Check(model.Text ?? "", Brand, d); if (s.StartsWith("!")) { Say(s.Substring(1), true); model.Focus(); return; }
            // Сомнение показываем один раз: второе нажатие означает "да, именно так"
            if (s != "" && agreed != model.Text) { agreed = model.Text; Say(s + " Если верно, нажмите \"Сохранить\" ещё раз.", true); return; } Saved = true; Close();
        }
    }

    partial class MainWindow
    {
        public static string YesText(Device d) { return Base.YesText(d); }
        Device One { get { return tabs.Current < TabBlue && table.Picked.Count == 1 ? Own(table.Picked.First()) : null; } }
        void See(Device d, bool pass = true)
        {
            d.LastNetwork = NetworkData.Id(nets.SelectedItem as Adapter);
            d.Online = d.Checked = true; d.Missed = 0; d.LastSeen = DateTime.Now; d.Visits = Visits.Add(d.Visits, d.LastSeen); if (pass) KdgNetScanner.Near.Seen(d);
        }
        void SaveList()
        {
            try { Store.SaveMain(memory); exchange?.Publish(); } catch (Exception ex) { Say("Список устройств не сохранён:\n" + Store.FileName + "\n\n" + ex.Message); }
            var known = new HashSet<Device>(memory); if (devices.RemoveAll(d => !known.Contains(d)) > 0) { dropped = true; whole = false; Rebuild(); }      // удалены в другой копии программы: иначе правка такой строки никуда бы не записалась
            Base.Own(memory);      // снимок своей базы и споры - по списку после слияния с файлом (Джон 196 C21, C24)
            if (Base.Stale) { Base.Stale = false; SyncBase(); }      // 1.39: слияние с файлом изменило модель или спор отвеченного - снимок своей базы обновить
        }

        /// <summary>Всё, что может назвать человека или его технику: эти слова убираются из описания сбоя.</summary>
        List<string> Names()
        {
            var l = new List<string> { set.SshUser, set.BaseDir, airChosen }; foreach (Device d in devices.Concat(memory)) { l.AddRange(new[] { d.HostName, d.HostName.Split('.')[0], d.CustomName, d.Comment, d.Place, d.Subnet, d.Via, d.BlueName, d.Says, d.Web, d.Dhcp, d.Dhcp.Split(',')[0] }); l.AddRange(Inventory.Values(d)); l.Add(d.Purpose); l.AddRange(d.Shares); }
            if (air != null) l.AddRange(air.Select(b => b.Ssid)); l.AddRange(lastBlue.Select(b => b.Name)); foreach (Switch s in switches) { l.Add(s.Name); l.AddRange(s.Ports.SelectMany(p => new[] { p.Label, p.Neighbor })); } return l;
        }

        void Investigate() => Investigate(One);
        async void Investigate(Device d)
        {
            if (d == null || scanner != null) return; Kind.Refresh();
            await new CaseWindow(this, d, Deeper, Answer, LookupMac).ShowDialog(this);
        }
        Scanner Deeper(Device d, Action<HostResult> then)
        {
            var sc = new Scanner(set) { Plan = plan }; uint ip = d.Ip; string mac = d.Mac; int at = turn;
            new Thread(() =>
            {
                HostResult r = null; try { r = sc.Investigate(ip); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                // Пока проверяли, адрес мог перейти к другому устройству: чужие признаки не приписываем
                Ui(() => { if (at != turn) r = null; if (d.Mac == mac && NetworkData.Answers(d, ip, r, nets.SelectedItem as Adapter)) { Apply(d, r); See(d, false); SaveList(); Rebuild(); if (Base.Stale) { Base.Stale = false; SyncBase(); } } then(r); });      // глубокая проверка - не проход: принадлежность сети не меняет
            }) { IsBackground = true, Name = "case" }.Start(); return sc;
        }
        Task Answer(Window on, Device d) => Answer(on, d, null);
        async Task Answer(Window on, Device d, string[] was)
        {
            string tag = KdgNetScanner.Near.TagFor(d);      // сеть, где начали исправлять: пока человек печатает, компьютер может перейти в другую
            string[] had = Inventory.Had(d); string nameWas = d.CustomName; var f = new AnswerWindow(on, d, memory); await f.ShowDialog(on); if (!f.Saved) return;
            foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac)) { bool takes = Inventory.Takes(x, d, had); if (f.Cleared) { if (takes) x.What = x.Brand = x.Model = ""; continue; } if (takes) { x.What = f.What; x.Brand = f.Brand; x.Model = f.Model; } if (f.MineChanged && (x == d || Inventory.Follows(x.CustomName, nameWas))) x.CustomName = f.Mine; }
            int stamp = Settings.Stamp(set.Refused); d.IsNew = false; SaveList(); SyncBase(); await OfferShare(on, d, was, tag, stamp);      // номер отказа - на момент ответа, до записи списка (Джон 314)
        }

        /// <summary>Команда в окне терминала. Всё передаётся отдельными словами, в строку оболочки ничего не вставляется.</summary>
        void Terminal(params string[] cmd)
        {
            string[][] how = { new[] { "xdg-terminal-exec" }, new[] { "gnome-terminal", "--" }, new[] { "konsole", "-e" }, new[] { "xfce4-terminal", "-x" }, new[] { "x-terminal-emulator", "-e" }, new[] { "xterm", "-e" } };
            foreach (string[] h in how)
                try
                {
                    var i = new System.Diagnostics.ProcessStartInfo(Tool.Find(h[0])) { UseShellExecute = false }; foreach (string a in h.Skip(1)) i.ArgumentList.Add(a);
                    // Окно не закрывается само: результат надо успеть прочитать
                    foreach (string a in new[] { "/bin/sh", "-c", "trap : INT; \"$@\"; printf '\\n[Enter]'; read x", "sh" }.Concat(cmd)) i.ArgumentList.Add(a); using (System.Diagnostics.Process.Start(i)) { } return;
                }
                catch (System.ComponentModel.Win32Exception) { }
            state.Text = "Не нашлась программа терминала. Команда: " + string.Join(" ", cmd);
        }
        static readonly Regex Login = new Regex(@"^[A-Za-z\d_][A-Za-z\d_.-]{0,31}\z");
        async void Ssh(Device d)
        {
            var name = new TextBox { Text = set.SshUser };
            if (!await Ask.Box(this, "Вход по SSH: " + d.IpText, new StackPanel { Spacing = 4, Width = 340, Children = { Word("Имя пользователя:"), name, Faint("Учётная запись на этом устройстве. Пароль спросит следующее окно."), About(new[] { d }) } }, "Войти", "Отмена", name)) return; string u = (name.Text ?? "").Trim();
            if (!Login.IsMatch(u)) { Say("Имя пользователя: латинские буквы, цифры, точка, дефис и подчёркивание"); return; } set.SshUser = u; try { set.Save(); } catch (Exception) { } Terminal("ssh", u + "@" + d.IpText);      // пароль спросит сам ssh в своём окне
        }
        async void Place()
        {
            List<Device> t = Chosen(); if (t.Count == 0) return; bool same = t.All(d => d.Place == t[0].Place); var b = new TextBox { Text = same ? t[0].Place : "" };
            if (!await Box(this, "Место для выбранных: " + t.Count, new StackPanel { Width = 340, Children = { Word("Место (этаж, комната):"), b, Faint(Inventory.PlaceHint), About(t) } }, true, b)) return;
            if (!same && (b.Text ?? "").Trim() == "") return;      /* места были разные и поле оставлено пустым - ничего не меняем (Джон 1391) */
            var old = t.ToDictionary(d => d, d => d.Place);      // невыбранная строка того же MAC - только если её место было таким же (Джон 1390 C19)
            foreach (Device d in t) foreach (Device x in memory) if (x == d || d.Mac != "" && x.Mac == d.Mac && !old.ContainsKey(x) && Inventory.Follows(x.Place, old[d])) x.Place = (b.Text ?? "").Trim(); SaveList(); Rebuild();
        }
        async void Delete()
        {
            List<Device> t = Chosen(); if (t.Count == 0 || scanner != null) return;
            if (!await Ask.Sure(this, "Удалить из списка: " + (t.Count == 1 ? t[0].IpText + " " + t[0].CustomName : t.Count + " устройств") + "?\nИмя и комментарий пропадут. Если устройство в сети, следующее сканирование найдёт его снова.")) return;
            foreach (Device d in t) { devices.Remove(d); memory.Remove(d); } whole = false; dropped = true; SaveList(); SyncBase();
        }
        void Again() { if (scanner != null) return; List<uint> l = Chosen().Where(d => d.Ip != 0).Select(d => d.Ip).Distinct().ToList(); if (l.Count > 0) Run(l, l); }
        async void Put(string s) { if (s != "" && Clipboard != null) { await Clipboard.SetTextAsync(s); state.Text = "Скопировано"; } }

        /// <summary>Видимые строки в файл: CSV для таблиц или страница HTML.</summary>
        async void SavePdf()
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
                Title = Lang.T(NetworkReport.Title), SuggestedFileName = Lang.T("Сеть") + " " + Dates.File(DateTime.Now) + ".pdf",
                DefaultExtension = "pdf", ShowOverwritePrompt = true,
                FileTypeChoices = new[] { new FilePickerFileType("PDF") { Patterns = new[] { "*.pdf" } } }
            });
            if (file == null) return;
            if (!file.Path.IsAbsoluteUri || !file.Path.IsFile) { Say("Сохранить можно только в обычную папку."); return; }
            try
            {
                var report = new NetworkReport(nets.SelectedItem as Adapter, set.Compact, table.Shown.ToArray(),
                    table.Rows.Where(d => d is not Folder).ToList(), table.ScreenText, Recent(), warnings.Rules, dropped ? null : completed);
                report.Save(file.Path.LocalPath);
                state.Text = "Сохранено: " + file.Path.LocalPath;
            }
            catch (Exception ex) { Say("Файл не сохранён:\n" + ex.Message); }
        }

        async void SaveTable()
        {
            IStorageFile f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Lang.T("Экспорт в CSV или HTML..."), SuggestedFileName = Lang.T("Сеть " + Dates.File(DateTime.Now) + ".csv"), DefaultExtension = "csv", ShowOverwritePrompt = true, FileTypeChoices = new[] { new FilePickerFileType("CSV") { Patterns = new[] { "*.csv" } }, new FilePickerFileType("HTML") { Patterns = new[] { "*.html" } } } }); if (f == null) return; string path = f.Path.IsAbsoluteUri && f.Path.IsFile ? f.Path.LocalPath : null;
            if (path == null) { Say("Сохранить можно только в обычную папку."); return; }
            try { Export.Write(path, table.Rows.Where(d => !(d is Folder))); state.Text = "Сохранено: " + path; } catch (Exception ex) { if (!(ex is IOException || ex is UnauthorizedAccessException)) throw; Say("Файл не сохранён:\n" + ex.Message); }
        }

        ContextMenu DeviceMenu()
        {
            var m = new ContextMenu(); int c = Chosen().Count; if (c == 0) { m.Items.Add(new MenuItem { Header = "Выберите устройство в таблице", IsEnabled = false }); return m; } FillMenu(m); return m;
        }
        void FillMenu(ItemsControl m)
        {
            m.Items.Clear(); List<Device> l = Chosen(); if (l.Count == 0) { m.Items.Add(new MenuItem { Header = "Выберите устройство в таблице", IsEnabled = false }); return; }
            Device row = table.Current != null && table.Picked.Contains(table.Current) ? table.Current : table.Picked.First();
            Device d = Own(row); bool free = scanner == null;
            // Порядок - от самого нужного к редкому (Тим 31.12.2026), как в Windows
            MenuItem copy = Item("Копировать", null); copy.Items.Add(Item("IP: " + d.IpText, () => Put(d.IpText))); if (d.Mac != "") foreach (string form in Macs.Forms(d.Mac)) { string x = form; copy.Items.Add(Item("MAC: " + x, () => Put(x))); } if (d.HostName != "") copy.Items.Add(Item("Имя: " + d.HostName.Replace("_", "__"), () => Put(d.HostName)));
            copy.Items.Add(Item("Строки целиком", CopyRows, new KeyGesture(Key.C, KeyModifiers.Control))); m.Items.Add(copy);
            OpenMenu(m, row, l);
            m.Items.Add(Item("Удалённый рабочий стол (RDP)", () => Remote(d)));
            if (d.Ports.Contains(22)) m.Items.Add(Item("Вход по SSH...", () => Ssh(d)));
            m.Items.Add(new Separator());
            if (l.Count == 1 && row is not Folder) m.Items.Add(Item("Всё об этом устройстве", () => OpenCard(d, true)));
            if (l.Count == 1 && d.Doubt) AddYesNo(m, d);
            m.Items.Add(Item("Моё название, место и комментарий...", () => Edit(this, d), new KeyGesture(Key.F2)));
            if (l.Count > 1) m.Items.Add(Item("Место для выбранных...", Place));
            m.Items.Add(Item(YesText(d), async () => await Answer(this, d), new KeyGesture(Key.F4)));
            MenuItem inv = Item("Расследовать: что это?", () => Investigate(d), new KeyGesture(Key.F3)); inv.IsEnabled = free; m.Items.Add(inv);
            m.Items.Add(new Separator());
            MenuItem re = Item("Проверить ещё раз", Again); re.IsEnabled = free; m.Items.Add(re);
            m.Items.Add(Item("Ping без остановки", () => Terminal("ping", d.IpText))); m.Items.Add(Item("Трассировка", () => Terminal("tracepath", "-n", d.IpText)));
            if (l.Count == 1 && row is not Folder) { MenuItem quality = Item(Quality.Menu, () => ShowQuality(d)); quality.IsEnabled = free && !Kind.IsSelf(d); m.Items.Add(quality); }
            if (l.Any(x => !x.Remote && x.Mac != "")) m.Items.Add(Item(l.Count > 1 ? "Разбудить выбранные (WoL)" : "Разбудить (WoL)", Wake));
            m.Items.Add(new Separator());
            var importantItem = Item(ImportantWatch.Star, () => ToggleImportant(l));
            importantItem.ToggleType = MenuItemToggleType.CheckBox;
            importantItem.IsChecked = l.All(x => x.Important);
            m.Items.Add(importantItem);
            var marks = Item("Метка", null);
            foreach (DeviceMark mark in Enum.GetValues(typeof(DeviceMark)))
            {
                var choice = Item(Inventory.Marks[(int)mark], () => SetMark(l, mark));
                choice.ToggleType = Avalonia.Controls.MenuItemToggleType.Radio;
                choice.IsChecked = l.All(x => x.Mark == mark);
                marks.Items.Add(choice);
            }
            m.Items.Add(marks);
            m.Items.Add(Item("Когда появлялось в сети...", () => Say(Visits.Text(d))));
            if (d.Mac != "") m.Items.Add(Item("Определить по MAC...", () => LookupMac(this, Macs.Show(d.Mac))));
            m.Items.Add(new Separator());
            MenuItem del = Item("Удалить из списка", Delete, new KeyGesture(Key.Delete)); del.IsEnabled = free;
            m.Items.Add(del);
        }
        void CopyRows() { Copy(d => string.Join("\t", table.Shown.Select(c => table.ScreenText(d, c)))); }
    }
}
