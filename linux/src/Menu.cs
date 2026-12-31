// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Пункты меню, которым не нужно своё окно программы: MAC, имена из файла, настройки, "Полезно знать", "О программе".
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace KdgNetScanner
{
    /// <summary>Что говорит сам MAC-адрес, и две кнопки поиска в интернете. Отправляется только начало адреса.</summary>
    class MacWindow : Sub
    {
        public MacWindow(Window on, string mac, IEnumerable<Device> memory) : base(on, "Определить устройство по MAC", 560, 100)
        {
            Height = double.NaN; MinHeight = 0; SizeToContent = SizeToContent.Height; CanResize = false; string full = null; var box = new TextBox { Width = 240 }; var res = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 76 };
            Button site = Act("Справочник MAC", () => Go("https://fccid.io/mac/" + Oui.Prefix(full).Replace(":", ""))), google = Act("Поиск в Google", () => Go("https://www.google.com/search?q=" + Uri.EscapeDataString("\"" + Oui.Prefix(full) + "\" MAC device")));
            Action show = () =>
            {
                string t = Kind.AboutMac(box.Text ?? "", out full); byte[] b = Net.ParseMac(box.Text ?? ""); Device d = b == null ? null : memory.FirstOrDefault(x => x.Mac == BitConverter.ToString(b) && x.CustomName != "");
                res.Text = t + (d == null ? "" : "\nВ вашем списке: " + d.CustomName + (d.Comment == "" ? "" : " (" + d.Comment + ")")); site.IsEnabled = google.IsEnabled = full != null;
            };
            box.TextChanged += delegate { show(); }; box.Text = mac; show();
            Content = new StackPanel { Margin = new Thickness(16, 12), Spacing = 10, Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "MAC-адрес:", VerticalAlignment = VerticalAlignment.Center }, box } }, res,
                new TextBlock { Text = "Поиск откроется в браузере. Отправляется только начало адреса, по которому узнают производителя, а не номер вашего устройства.", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Look.Muted) },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { site, google, Act("Закрыть", Close) } } } };
            Opened += delegate { Avalonia.Threading.Dispatcher.UIThread.Post(() => box.Focus(), Avalonia.Threading.DispatcherPriority.Background); };
        }
        async void Go(string url) { if (!await Tool.Open(url)) await Ask.Say(this, "Браузер не открылся. Адрес страницы:\n" + url); }
    }

    partial class MainWindow
    {
        bool ouiBusy; MenuItem paceItem;      // пункт замера: название и доступность меняются вместе с кнопкой, а не при открытии меню

        void FillScan(MenuItem go)
        {
            go.Items.Add(Item("Показать запомненные устройства, которых нет в таблице", ShowMemory));
            go.Items.Add(new Separator());
            MenuItem after = AfterItem(), chime = Item("Звук, когда сканирование закончено", () =>
            {
                set.Chime = !set.Chime; SaveSettings(); if (set.Chime) Chime();
            });
            chime.ToggleType = MenuItemToggleType.CheckBox;
            go.SubmenuOpened += delegate { after.IsChecked = set.PaceAfter; chime.IsChecked = set.Chime; };
            go.Items.Add(chime); go.Items.Add(after);
            BuildUpdate(); BuildOffer(); BuildWatch(go); go.Items.Add(new Separator()); go.Items.Add(Item("Настройки...", EditSettings));
        }
        void FillFile(MenuItem file) { file.Items.Add(Item("Загрузить имена из файла...", ImportNames)); file.Items.Add(Item("Сохранить список с именами в файл...", SaveCopy)); file.Items.Add(new Separator()); }
        void ChangeReports(bool allow) { set.CrashAuto = allow; SaveSettings(); }

        void ShowQuality(Device d)
        {
            var card = nets.SelectedItem as Adapter; if (!NetworkData.Here(d, card)) { Say("Сначала выполните сканирование или нажмите F3."); return; }      // строка из прежней сети может указывать на чужой адрес
            new QualityWindow(this, Story.Name(d), d.Ip, Quality.Gate(d, nets.SelectedItem as Adapter), () => scanner != null, NetGuard(), () => Quality.Road(d, card)).ShowDialog(this);
        }
        /// <summary>Сменилось ли подключение с этой минуты. Можно спрашивать из любого потока.</summary>
        Func<bool> NetGuard() { var a = nets.SelectedItem as Adapter; uint mine = a == null ? 0 : a.Ip; LinkWatch.Look(); int was = turn, since = LinkWatch.Turn; return () => turn != was || LinkWatch.Lost(mine, since); }
        void ShowWhy() { new WhyWindow(this) { Near = () => Around.From(devices, Recent(), nets.SelectedItem as Adapter) }.ShowDialog(this); }

        void CheckSecurity() { new SecurityWindow(this, new SecurityView(devices, () => Recent())).ShowDialog(this); }

        void FillTools(MenuItem tools)
        {
            tools.Items.Add(Item(ImportantWatch.Title, ShowWatch));
            tools.Items.Add(Item(Why.Title, ShowWhy, new KeyGesture(Key.I, KeyModifiers.Control)));
            tools.Items.Add(Item("Советы по сети...", ShowTips, new KeyGesture(Key.T, KeyModifiers.Control)));
            tools.Items.Add(Item("Проверка безопасности...", CheckSecurity));
            tools.Items.Add(Item(Igd.Title, CheckUpnp));
            tools.Items.Add(new Separator());
            tools.Items.Add(Item(IpPlan.Title, ShowIpPlan));
            tools.Items.Add(Item(LocalUI.Title, () => new LocalWindow(this, exchange).ShowDialog(this)));
            tools.Items.Add(new Separator());
            tools.Items.Add(Item("Карта сети...", ShowMap, new KeyGesture(Key.M, KeyModifiers.Control)));
            tools.Items.Add(Item("Порты свича...", async () => { if (await AskSwitch(this)) { ShowMap(); if (map != null) map.Ports(); } }));
            tools.Items.Add(Item("Сравнить снимки сети", CompareScans, new KeyGesture(Key.D, KeyModifiers.Control)));
            tools.Items.Add(Item(Baseline.Title, CompareBaseline));
            tools.Items.Add(Item(RegisterDesk.Title, ShowRegister));
            tools.Items.Add(new Separator());
            paceItem = Item(Pace.Go, PaceClick); paceItem.IsEnabled = false; ToolTip.SetTip(paceItem, Pace.About); tools.Items.Add(paceItem);      // меню строится раньше кнопки, дальше их сводят PaceLook и смена доступности
            var folders = Item("Показать папки", Folders);
            tools.SubmenuOpened += delegate { folders.Header = dirs.Content; folders.IsEnabled = dirs.IsEnabled; };
            tools.Items.Add(folders);
            tools.Items.Add(Item("Разбудить по MAC...", WakeByMac));
        }

        void FillHelp(MenuItem help)
        {
            MenuItem know = Item("Полезно знать", null); know.Items.Add(Item("Что включено в каждый порт свича...", () => new LearnWindow(this, "", "ports").ShowDialog(this))); know.Items.Add(Item("Как проверить кабель, не доставая его из стены...", () => new LearnWindow(this, "", "cable").ShowDialog(this))); help.Items.Add(know);
            MenuItem all = Item("Показывать подсказки", () => { if (hints.Full) { hints.Quiet = true; state.Text = "Подсказки отключены"; HintsChanged(); } else { hints.Restore(); state.Text = "Все подсказки снова включены"; HintsChanged(); } }); all.ToggleType = MenuItemToggleType.CheckBox; help.SubmenuOpened += (s, e) => { if (e.Source == help) all.IsChecked = hints.Full; }; ToolTip.SetTip(all, Lang.T("Снята - программа сама ничего не показывает, или часть подсказок отключена. Щелчок возвращает все")); help.Items.Add(all);
            help.Items.Add(Item("Определить устройство по MAC...", () => LookupMac(this, ""))); help.Items.Add(Item("Обновить базу производителей (MAC)", UpdateOui)); HelpBase(help); help.Items.Add(new Separator());
            help.Items.Add(Item("Сайт KDG Gold (kdggold.com)", async () => { if (!await Tool.Open(App.Home)) Say("Браузер не открылся. Адрес страницы:\n" + App.Home); }));
            help.Items.Add(Item(FlagButton.Tip, AboutUs));
            help.Items.Add(Item("Сообщить об ошибке или пожелании...", async () => await new ReportWindow(this, null).ShowDialog(this)));
            var reports = Item("Отправлять отчёты о сбоях автоматически", () => ChangeReports(!set.CrashAuto));
            reports.ToggleType = MenuItemToggleType.CheckBox;
            ToolTip.SetTip(reports, Lang.T("При сбое программа сама отправит описание ошибки и сведения о компьютере, без окна. Без имён устройств, адресов и вашего текста"));
            help.SubmenuOpened += delegate { reports.IsChecked = set.CrashAuto; };
            if (App.Feedback != "") help.Items.Add(reports);
            help.Items.Add(Item("Проверить обновления", CheckUpdates));
            help.Items.Add(Item("О программе", About));
        }

        void LookupMac(Window on, string mac) { new MacWindow(on, mac, memory).ShowDialog(on); }

        static TextBlock Faint(string s) { return new TextBlock { Text = Lang.T(s), TextWrapping = TextWrapping.Wrap, Opacity = 0.7 }; }
        /// <summary>О каких устройствах спрашивает окно (Тим 29.12); полный список - в подсказке.</summary>
        static TextBlock About(IList<Device> l) { var t = new TextBlock { Text = Inventory.Who(l, 5), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }; if (l.Count > 5) ToolTip.SetTip(t, Inventory.Who(l, 40)); return t; }

        /// <summary>Окно с полями. check возвращает текст ошибки или null; с ошибкой окно открывается снова, введённое остаётся. null - отмена.</summary>
        async Task<string[]> Fields(string title, string[] labels, string[] values, Func<string[], string> check, CheckBox extra = null, Window over = null, string hint = "", IList<Device> about = null)
        {
            for (string err = null; ; )
            {
                var p = new StackPanel { Spacing = 4, Width = 400 }; TextBox[] t = values.Select(v => new TextBox { Text = v }).ToArray(); for (int i = 0; i < t.Length; i++) { p.Children.Add(Word(labels[i])); p.Children.Add(t[i]); }
                if (hint != "") p.Children.Add(Faint(hint)); if (about != null) p.Children.Add(About(about));
                if (extra != null) { if (extra.Parent is Panel old) old.Children.Remove(extra); extra.Margin = new Thickness(0, 8, 0, 0); p.Children.Add(extra); } if (err != null) p.Children.Add(new TextBlock { Text = err, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Look.Stop), Margin = new Thickness(0, 8, 0, 0) });
                Control content = t.Length < 8 ? p : new ScrollViewer { Content = p, MaxHeight = Math.Min(500, Math.Max(220, Bounds.Height - 150)) };
                if (!await Ask.Box(over ?? this, title, content, "OK", "Отмена", t[0])) return null; values = t.Select(x => (x.Text ?? "").Trim()).ToArray(); err = check(values); if (err == null) return values;
            }
        }

        async void WakeByMac()
        {
            string[] v = await Fields("Разбудить по MAC", new[] { "MAC устройства:" }, new[] { "" }, x => Net.ParseMac(x[0]) == null ? "MAC: 12 знаков, например 3C-7C-3F-00-11-22" : null, hint: "MAC: 12 знаков, например 3C-7C-3F-00-11-22"); if (v == null) return;
            StartWake(WakeCheck.ByMac(memory, Net.ParseMac(v[0])));
        }

        static bool InRange(string s, int a, int b, out int n) { return int.TryParse(s, out n) && n >= a && n <= b; }
        async void EditSettings()
        {
            if (scanner != null) { state.Text = "Настройки можно менять, когда сканирование закончится"; return; } var names = new CheckBox { Content = "Узнавать имена устройств (DNS, NetBIOS, mDNS)", IsChecked = set.ResolveNames }; int th = 0, dt = 0, tr = 0, pt = 0, po = 0; List<int> ports;
            string[] v = await Fields("Настройки сканирования", new[] { "Порты:", "Адресов одновременно (1-64):", "Подробности одновременно (1-32):", "Проходов поиска (1-5):", "Ждать ping, мс:", "Ждать порт, мс:", "Общая папка базы для своих ПК:" }, new[] { set.Ports, "" + set.HostThreads, "" + set.DetailThreads, "" + set.Tries, "" + set.PingTimeout, "" + set.PortTimeout, set.BaseDir },
                x => !Settings.TryPorts(x[0], out ports) ? "Порты: числа от 1 до 65535 через запятую" : !InRange(x[1], 1, 64, out th) ? "Адресов одновременно: от 1 до 64" : !InRange(x[2], 1, 32, out dt) ? "Подробности одновременно: от 1 до 32" : !InRange(x[3], 1, 5, out tr) ? "Проходов поиска: от 1 до 5" : !InRange(x[4], 200, 10000, out pt) ? "Ждать ping: от 200 до 10000 мс" : !InRange(x[5], 200, 10000, out po) ? "Ждать порт: от 200 до 10000 мс" : null, names);
            if (v == null) return; Settings.TryPorts(v[0], out ports); set.Ports = string.Join(", ", ports); set.HostThreads = th; set.DetailThreads = dt; set.Tries = tr; set.PingTimeout = pt; set.PortTimeout = po; set.ResolveNames = names.IsChecked == true;
            set.BaseDir = v[6].Trim('"'); SyncBase();
            try { set.Save(); state.Text = "Настройки сохранены"; } catch (Exception ex) { Say("Настройки не сохранены:\n" + ex.Message); }
        }

        void UpdateOui()
        {
            if (ouiBusy) return; ouiBusy = true;
            new Thread(() =>
            {
                string err = null; try { Oui.Update(t => Ui(() => state.Text = t)); } catch (Exception ex) { err = ex.Message; }
                Ui(() =>
                {
                    ouiBusy = false; Rebuild(); state.Text = err == null ? "База производителей обновлена: " + Dates.Day(Oui.Date) + ", записей " + Oui.Count : "База производителей не обновлена, работает прежняя от " + Dates.Day(Oui.Date);
                    if (err != null) Say("База производителей не обновлена:\n" + err + "\n\nПрежняя база (" + Dates.Day(Oui.Date) + ") цела и работает. Проверьте интернет и не закрыт ли программе выход в файрволе: нужен адрес standards-oui.ieee.org, порт 443.");
                });
            }) { IsBackground = true, Name = "oui" }.Start();
        }

        static readonly FilePickerFileType Xml = new FilePickerFileType(Lang.T("Список устройств (*.xml)|*.xml").Split('|')[0]) { Patterns = new[] { "*.xml" } };
        static string PathOf(IStorageItem f) { return f.Path.IsAbsoluteUri && f.Path.IsFile ? f.Path.LocalPath : null; }
        async void ImportNames()
        {
            if (scanner != null) { state.Text = "Загрузить имена можно, когда сканирование закончится"; return; } IReadOnlyList<IStorageFile> f = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Lang.T("Загрузить имена из файла..."), FileTypeFilter = new[] { Xml } }); if (f.Count == 0) return;
            string path = PathOf(f[0]); List<Device> l; if (path == null) { Say("Открыть можно только файл из обычной папки."); return; } try { l = Store.Load(path); } catch (Exception ex) { Say("Файл не читается:\n" + ex.Message); return; }
            int added, named; Store.Merge(memory, l, out added, out named); SaveList(); SyncBase();
            state.Text = "Загружено в память: добавлено устройств " + added + ", обновлено имён " + named;
        }
        async void SaveCopy()
        {
            IStorageFile f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Lang.T("Сохранить список с именами в файл..."), SuggestedFileName = Lang.T("Устройства " + Dates.File(DateTime.Now) + ".xml"), DefaultExtension = "xml", ShowOverwritePrompt = true, FileTypeChoices = new[] { Xml } }); if (f == null) return;
            string path = PathOf(f); if (path == null) { Say("Сохранить можно только в обычную папку."); return; } try { Store.Save(path, memory); state.Text = "Сохранено: " + path; } catch (Exception ex) { Say("Файл не сохранён:\n" + ex.Message); }
        }

        void About()
        {
            Say(App.Title + " " + App.Version + " для Linux\n\nПрограмма кипрской компании KDG Gold, " + App.Site + "\nОрганизатор: Дмитрий Калиниченко\n\nБесплатна и для дома, и для бизнеса: на любом числе компьютеров, без регистрации.\nЛицензия Apache 2.0, без гарантий. У общей базы KDG свои условия: DATABASE-TERMS.md на странице программы.\n\nЧтобы узнать устройство, читает в вашей сети то, что оно показывает любому: имя, заглавную страницу, сертификат. Имена спрашивает и у DNS-сервера, который настроен на этом компьютере. Пароли не подбирает.\n\nЕсли вы не подключили общую базу KDG и не отвечаете на вопросы о моделях, сведения об устройствах вашей сети сама никуда не отправляет. Раз в день скачивает с нашего сайта небольшой открытый файл: номер базы, способы узнавания и известие о новой версии. Кроме этого, в интернет обращается, только когда вы обновляете базу производителей (скачивает её с сайта IEEE), проверяете, есть ли новая версия, отправляете нам сообщение или ответ в общую базу, или включили автоматические отчёты о сбоях. Поиск по MAC открывает браузер и передаёт только начало адреса.\nЕсли вы подключили общую базу, спрашивает наш сервер об устройствах, которых нет во встроенных списках: отправляет первые 6 знаков MAC-адреса, открытые порты и службы. Ваши \"да\" и \"нет\" о моделях уходят сразу.\n" + Lang.T("За ответ сервер выдаёт талон участника: в нём только срок и подпись сервера, у всех, кто получил его в тот же день, он одинаковый.") + "\n\nСписок устройств и имён:\n" + Store.FileName +
                "\n\nБаза производителей (IEEE): от " + Dates.Day(Oui.Date) + ", записей " + Oui.Count + ".\nОткрытые базы признаков от " + Dates.Day(Library.Date) + ": Home Assistant, Recog (Rapid7), Nordic Semiconductor, AppleDB, usb.ids, mac-tracker (runZero).");
        }
    }
}
