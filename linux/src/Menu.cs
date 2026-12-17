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
            paceItem = Item(Pace.Go, PaceClick); paceItem.IsEnabled = false; ToolTip.SetTip(paceItem, Pace.About); go.Items.Add(paceItem);      // меню строится раньше кнопки, дальше их сводят PaceLook и смена доступности
            MenuItem after = Item(Pace.After, () => { set.SpeedAfter = !set.SpeedAfter; try { set.Save(); } catch (Exception ex) { Say("Настройки не сохранены:\n" + ex.Message); } }); after.ToggleType = MenuItemToggleType.CheckBox; ToolTip.SetTip(after, Pace.AfterAbout); go.SubmenuOpened += (s, e) => { if (e.Source == go) after.IsChecked = set.SpeedAfter; }; go.Items.Add(new Separator()); go.Items.Add(after);
            BuildWatch(go); go.Items.Add(new Separator()); go.Items.Add(Item("Разбудить по MAC...", WakeByMac)); go.Items.Add(new Separator()); go.Items.Add(Item("Настройки...", EditSettings));
        }
        void FillFile(MenuItem file) { file.Items.Add(Item("Загрузить имена из файла...", ImportNames)); file.Items.Add(Item("Сохранить список с именами в файл...", SaveCopy)); file.Items.Add(new Separator()); }
        void FillHelp(MenuItem help)
        {
            MenuItem know = Item("Полезно знать", null); know.Items.Add(Item("Что включено в каждый порт свича...", () => new LearnWindow(this, "", "ports").ShowDialog(this))); know.Items.Add(Item("Как проверить кабель, не доставая его из стены...", () => new LearnWindow(this, "", "cable").ShowDialog(this))); help.Items.Add(know);
            MenuItem all = Item("Показывать подсказки", () => { if (hints.Full) { hints.Quiet = true; state.Text = "Подсказки отключены"; HintsChanged(); } else { hints.Restore(); state.Text = "Все подсказки снова включены"; HintsChanged(); } }); all.ToggleType = MenuItemToggleType.CheckBox; help.SubmenuOpened += (s, e) => { if (e.Source == help) all.IsChecked = hints.Full; }; help.Items.Add(all);
            help.Items.Add(Item("Определить устройство по MAC...", () => LookupMac(this, ""))); help.Items.Add(Item("Обновить базу производителей (MAC)", UpdateOui)); help.Items.Add(new Separator());
            help.Items.Add(Item("Сайт KDG Gold (kdggold.com)", async () => { if (!await Tool.Open(App.Site)) Say("Браузер не открылся. Адрес страницы:\n" + App.Site); }));
            help.Items.Add(Item("Сообщить об ошибке или пожелании...", async () => await new ReportWindow(this, null).ShowDialog(this))); help.Items.Add(Item("О программе", About));
        }

        void LookupMac(Window on, string mac) { new MacWindow(on, mac, memory).ShowDialog(on); }

        /// <summary>Окно с полями. check возвращает текст ошибки или null; с ошибкой окно открывается снова, введённое остаётся. null - отмена.</summary>
        async Task<string[]> Fields(string title, string[] labels, string[] values, Func<string[], string> check, CheckBox extra = null)
        {
            for (string err = null; ; )
            {
                var p = new StackPanel { Spacing = 4, Width = 400 }; TextBox[] t = values.Select(v => new TextBox { Text = v }).ToArray(); for (int i = 0; i < t.Length; i++) { p.Children.Add(Word(labels[i])); p.Children.Add(t[i]); }
                if (extra != null) { if (extra.Parent is Panel old) old.Children.Remove(extra); extra.Margin = new Thickness(0, 8, 0, 0); p.Children.Add(extra); } if (err != null) p.Children.Add(new TextBlock { Text = err, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Look.Stop), Margin = new Thickness(0, 8, 0, 0) });
                if (!await Ask.Box(this, title, p, "OK", "Отмена", t[0])) return null; values = t.Select(x => (x.Text ?? "").Trim()).ToArray(); err = check(values); if (err == null) return values;
            }
        }

        async void WakeByMac()
        {
            string[] v = await Fields("Разбудить по MAC", new[] { "MAC устройства:" }, new[] { "" }, x => Net.ParseMac(x[0]) == null ? "MAC: 12 знаков, например 3C-7C-3F-00-11-22" : null); if (v == null) return;
            byte[] mac = Net.ParseMac(v[0]); List<string> to = Net.Wake(mac); state.Text = to.Count == 0 ? "Пакет WoL не отправлен: нет подключения к сети" : "Пакет WoL для " + Macs.Show(BitConverter.ToString(mac)) + " отправлен: " + string.Join(", ", to);
        }

        static bool InRange(string s, int a, int b, out int n) { return int.TryParse(s, out n) && n >= a && n <= b; }
        async void EditSettings()
        {
            if (scanner != null) { state.Text = "Настройки можно менять, когда сканирование закончится"; return; } var names = new CheckBox { Content = "Узнавать имена устройств (DNS, NetBIOS, mDNS)", IsChecked = set.ResolveNames }; int th = 0, dt = 0, tr = 0, pt = 0, po = 0; List<int> ports;
            string[] v = await Fields("Настройки сканирования", new[] { "Порты:", "Адресов одновременно (1-64):", "Подробности одновременно (1-32):", "Проходов поиска (1-5):", "Ждать ping, мс:", "Ждать порт, мс:" }, new[] { set.Ports, "" + set.HostThreads, "" + set.DetailThreads, "" + set.Tries, "" + set.PingTimeout, "" + set.PortTimeout },
                x => !Settings.TryPorts(x[0], out ports) ? "Порты: числа от 1 до 65535 через запятую" : !InRange(x[1], 1, 64, out th) ? "Адресов одновременно: от 1 до 64" : !InRange(x[2], 1, 32, out dt) ? "Подробности одновременно: от 1 до 32" : !InRange(x[3], 1, 5, out tr) ? "Проходов поиска: от 1 до 5" : !InRange(x[4], 200, 10000, out pt) ? "Ждать ping: от 200 до 10000 мс" : !InRange(x[5], 200, 10000, out po) ? "Ждать порт: от 200 до 10000 мс" : null, names);
            if (v == null) return; Settings.TryPorts(v[0], out ports); set.Ports = string.Join(", ", ports); set.HostThreads = th; set.DetailThreads = dt; set.Tries = tr; set.PingTimeout = pt; set.PortTimeout = po; set.ResolveNames = names.IsChecked == true;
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
            int added, named; Store.Merge(memory, l, out added, out named); SaveList(); Base.Own(memory); Kind.Refresh(); Rebuild(); if (map != null) map.Fresh();
            state.Text = "Загружено в память: добавлено устройств " + added + ", обновлено имён " + named;
        }
        async void SaveCopy()
        {
            IStorageFile f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Lang.T("Сохранить список с именами в файл..."), SuggestedFileName = Lang.T("Устройства " + Dates.File(DateTime.Now) + ".xml"), DefaultExtension = "xml", ShowOverwritePrompt = true, FileTypeChoices = new[] { Xml } }); if (f == null) return;
            string path = PathOf(f); if (path == null) { Say("Сохранить можно только в обычную папку."); return; } try { Store.Save(path, memory); state.Text = "Сохранено: " + path; } catch (Exception ex) { Say("Файл не сохранён:\n" + ex.Message); }
        }

        void About()
        {
            Say(App.Title + " " + App.Version + " для Linux\n\nПрограмма кипрской компании KDG Gold, " + App.Site + "\nОрганизатор: Дмитрий Калиниченко\n\nБесплатна и для дома, и для бизнеса: на любом числе компьютеров, без регистрации.\nЛицензия Apache 2.0, без гарантий.\n\nЧтобы узнать устройство, читает в вашей сети то, что оно показывает любому: имя, заглавную страницу, сертификат. Имена спрашивает и у DNS-сервера, который настроен на этом компьютере. Пароли не подбирает.\n\nДанные о вашей сети сама никуда не отправляет. В интернет обращается, только когда вы обновляете базу производителей (скачивает её с сайта IEEE) или отправляете нам сообщение. Поиск по MAC открывает браузер и передаёт только начало адреса.\n\nСписок устройств и имён:\n" + Store.FileName +
                "\n\nБаза производителей (IEEE): от " + Dates.Day(Oui.Date) + ", записей " + Oui.Count + ".\nОткрытые базы признаков от " + Dates.Day(Library.Date) + ": Home Assistant, Recog (Rapid7), Nordic Semiconductor, AppleDB, usb.ids, mac-tracker (runZero).");
        }
    }
}
