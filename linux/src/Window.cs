// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Главное окно для Linux: те же строка кнопок, таблица и строка состояния, что в версии для Windows.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace KdgNetScanner
{
    class ScannerApp : Application
    {
        public override void Initialize() { Styles.Add(new FluentTheme { DensityStyle = DensityStyle.Compact }); Resources["FlyoutThemeMaxWidth"] = 700.0; Words.Start(this); }      // иначе меню обрезает длинную строку
        public override void OnFrameworkInitializationCompleted()
        {
            var d = ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime; if (d != null) d.MainWindow = new MainWindow();
            base.OnFrameworkInitializationCompleted();
        }
    }

    partial class MainWindow : Window
    {
        readonly Settings set = Settings.Load();
        readonly Table table = new Table();
        readonly List<Device> devices = new List<Device>(), memory = new List<Device>();
        readonly HashSet<uint> seen = new HashSet<uint>();
        readonly ComboBox nets = new ComboBox { MinWidth = 230 };
        readonly TextBox from = new TextBox { Width = 125 }, to = new TextBox { Width = 125 }, filter = new TextBox { Width = 130 };
        readonly Button scan = new Button { Content = "Сканировать" }, tips = new Button { Content = "Советы" }; readonly Hints hints;
        readonly CheckBox online = new CheckBox { Content = "Только в сети" };
        readonly TextBlock count = new TextBlock { FontWeight = FontWeight.Bold }, state = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }, left = new TextBlock();
        readonly ProgressBar bar = new ProgressBar { Maximum = 1000, Height = 10 };
        readonly Grid work = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 2), IsVisible = false };
        readonly ToggleButtonRow tabs; readonly Grid main; readonly ShotPane shots; readonly Panel root = new Panel(); readonly WrapPanel tools = new WrapPanel { Margin = new Thickness(5, 2) };
        readonly Menu menu = new Menu(); readonly Border foot = new Border { Padding = new Thickness(8, 4) }, top = new Border();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) }; readonly Stopwatch time = new Stopwatch();
        List<uint> part; Scanner scanner; uint scanFrom, scanTo; volatile int paceRun; bool pacing; readonly Button pace; string whole = "";

        public MainWindow()
        {
            Title = App.Title; Width = 1380; Height = 680; MinWidth = 700; MinHeight = 350; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) if (s != null) Icon = new WindowIcon(s);
            int n; PropertyChanged += (s, e) => { if (e.Property == WindowStateProperty && (WindowState)e.OldValue != WindowState.Minimized) before = (WindowState)e.OldValue; }; foreach (string x in set.Hidden.Split(',')) if (int.TryParse(x, out n) && n > 0 && n < Table.Names.Length) table.Hidden.Add(n);
            string[] w = set.Columns.Split(','); for (int i = 0; i < w.Length && i < table.Widths.Length; i++) if (int.TryParse(w[i], out n) && n >= 30) table.Widths[i] = n;
            tabs = new ToggleButtonRow("Все", "Кабель", "Wi-Fi", "Bluetooth", "USB", "Снимки") { Changed = Turn };
            hints = new Hints(set, () => { try { set.Save(); } catch (Exception) { } }); tips.Click += delegate { ShowTips(); }; BuildMenu();
            foreach (Control c in new Control[] { Word("Сеть:"), nets, Act("Авто", () => FindNet(true)), Word("От:"), from, Word("До:"), to, scan, dirs = Act("Показать папки", Folders), Act("Карта сети", ShowMap), tips, Act("Сравнить", CompareScans), pace = Act(Pace.Go, PaceClick) }) { c.VerticalAlignment = VerticalAlignment.Center; c.Margin = new Thickness(3, 2); tools.Children.Add(c); } from.Left(); to.Left();
            tools.Children.Remove(pace);      // замер: кнопка-спидометр в заголовке "Скорость" и пункт меню, кнопка остаётся как состояние
            // Фильтр прижат к правому краю строки
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 2, 8, 2), Children = { Word("Фильтр:"), filter, online } }; online.Margin = new Thickness(6, 0, 0, 0);
            var toolRow = new DockPanel(); DockPanel.SetDock(right, Dock.Right); toolRow.Children.Add(right); toolRow.Children.Add(tools);
            table.ActCol = 13; table.ActBusy = () => pacing; table.ActCan = () => pace.IsEnabled; table.ActPress = PaceClick; table.ActHint = "Замер скорости: от этого компьютера до каждого устройства, 20 ping, из них 10 крупных. Нажмите ещё раз, чтобы остановить";
            pace.PropertyChanged += (s, e) => { if (e.Property == IsEnabledProperty) { table.InvalidateVisual(); if (paceItem != null) paceItem.IsEnabled = pace.IsEnabled; } };
            table.Widths[13] = Math.Max(table.Widths[13], table.ActNeed());
            top.Child = new StackPanel { Children = { menu, toolRow, warnRow, tabs } };
            work.Children.Add(bar); Grid.SetColumn(left, 1); left.Margin = new Thickness(10, 0, 0, 0); work.Children.Add(left);
            var line = new DockPanel { Children = { count, giver, state } }; DockPanel.SetDock(giver, Dock.Right); count.Margin = new Thickness(0, 0, 14, 0); state.TextWrapping = TextWrapping.Wrap; state.MaxLines = 3; foot.Child = new StackPanel { Children = { work, line } };
            main = table.Framed(); shots = new ShotPane(m => { Device d = memory.FirstOrDefault(x => x.Mac == m && x.CustomName != ""); return d == null ? "" : d.CustomName; }, () => { set.Shots = Shot.Keep; try { set.Save(); } catch (Exception) { } }) { IsVisible = false };
            var body = new Panel { Children = { main, shots, bluePanel, usbPanel } };
            BuildBlue(); BuildAir(); var dock = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(top); dock.Children.Add(foot); DockPanel.SetDock(airPanel, Dock.Bottom); dock.Children.Add(airPanel); dock.Children.Add(BuildCard(body)); Content = dock;
            ToolTip.SetTip(pace, Pace.About); pace.IsEnabled = false; scan.Click += delegate { if (scanner != null) { scanner.Stop(); state.Text = "Останавливаю..."; } else StartScan(); };
            nets.SelectionChanged += delegate { Use(nets.SelectedItem as Adapter); AskGiver(); }; filter.TextChanged += delegate { Rebuild(); }; online.IsCheckedChanged += delegate { set.OnlyOnline = online.IsChecked == true; Rebuild(); };
            table.Sorted += Rebuild; table.Activated += OpenIt; timer.Tick += delegate { Tick(); };
            table.ContextRequested += (s, e) => { e.Handled = true; DeviceMenu().Open(table); };
            Paint(); online.IsChecked = set.OnlyOnline;
            Feedback.Known = Names; Feedback.Watch(this); Opened += delegate { Begin(); table.Focus(); }; Closing += delegate { End(); };
            KeyDown += (s, e) => { if (e.Key == Key.F5) { if (tabs.Current == TabBlue) ScanBlue(); else if (tabs.Current == TabUsb) ShowUsb(); else StartScan(); } if (e.Key == Key.Escape && scanner == null && cardKey != null) { cardShut = true; HideCard(); e.Handled = true; } if (tabs.Current < TabBlue) { if (e.Key == Key.F2) EditName(); if (e.Key == Key.F3) Investigate(); if (e.Key == Key.F4 && One != null) Answer(this, One).ToString(); if (e.Key == Key.Delete && table.IsFocused) Delete(); if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control) SaveTable(); } if (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Control) CompareScans(); if (e.Key == Key.M && e.KeyModifiers == KeyModifiers.Control) ShowMap(); if (e.Key == Key.T && e.KeyModifiers == KeyModifiers.Control) ShowTips(); if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control) filter.Focus(); if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control && table.IsFocused) CopyRows(); };
        }

        static TextBlock Word(string s) { return new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center }; }
        static Button Act(string s, Action a) { var b = new Button { Content = s }; b.Click += delegate { a(); }; return b; }
        static MenuItem Item(string s, Action a, KeyGesture k = null) { var m = new MenuItem { Header = s, InputGesture = k }; if (a != null) m.Click += delegate { a(); }; return m; }

        void BuildMenu()
        {
            var view = Item("Вид", null); var lang = Item("Язык (Language)", null); foreach (string[] l in Lang.All.Where(x => Lang.Have(x[0]))) { string code = l[0]; MenuItem one = null; one = Item(l[1], () => { one.IsChecked = code == Lang.Code; if (code == Lang.Code && set.Lang == code) return; set.Lang = code; try { set.Save(); } catch (Exception ex) { Say("Настройки не сохранены:\n" + ex.Message); return; } if (code != Lang.Code) Say("Язык сменится, когда вы закроете и снова откроете программу."); }); one.ToggleType = MenuItemToggleType.Radio; one.IsChecked = code == Lang.Code; lang.Items.Add(one); }
            var cols = Item("Столбцы", null);
            for (int i = 1; i < Table.Names.Length; i++)
            {
                int c = i; var m = new MenuItem { Header = Table.Names[c], ToggleType = MenuItemToggleType.CheckBox, IsChecked = !table.Hidden.Contains(c), StaysOpenOnClick = true };
                m.Click += delegate { if (!table.Hidden.Remove(c)) table.Hidden.Add(c); m.IsChecked = !table.Hidden.Contains(c); set.Hidden = string.Join(",", table.Hidden.OrderBy(x => x)); table.Show(table.Rows); }; cols.Items.Add(m);
            }
            var dark = new MenuItem { Header = "Тёмная схема", ToggleType = MenuItemToggleType.CheckBox, IsChecked = set.Dark }; dark.Click += delegate { set.Dark = !set.Dark; dark.IsChecked = set.Dark; Paint(); };
            view.Items.Add(dark); view.Items.Add(cols); view.Items.Add(lang); view.Items.Add(Item("Показать запомненные устройства, которых нет в таблице", ShowMemory));
            var file = Item("Файл", null); file.Items.Add(Item("Экспорт в CSV или HTML...", SaveTable, new KeyGesture(Key.S, KeyModifiers.Control))); file.Items.Add(new Separator()); FillFile(file); MenuItem icon = Item("Добавить значок в меню программ", ToggleIcon); file.SubmenuOpened += delegate { icon.Header = File.Exists(Entry) ? "Убрать значок из меню программ" : "Добавить значок в меню программ"; }; file.Items.Add(icon); file.Items.Add(new Separator()); file.Items.Add(Item("Выход", Close));
            var go = Item("Сканирование", null); go.Items.Add(Item("Сканировать", StartScan, new KeyGesture(Key.F5))); go.Items.Add(Item("Карта сети...", ShowMap, new KeyGesture(Key.M, KeyModifiers.Control))); go.Items.Add(Item("Советы по сети...", ShowTips, new KeyGesture(Key.T, KeyModifiers.Control))); go.Items.Add(Item("Порты свича...", async () => { if (await AskSwitch(this)) { ShowMap(); if (map != null) map.Ports(); } })); go.Items.Add(Item("Сравнить снимки сети", CompareScans, new KeyGesture(Key.D, KeyModifiers.Control))); FillScan(go);
            var dev = Item("Устройство", null); dev.Items.Add(new MenuItem { Header = "" }); dev.SubmenuOpened += (o, e) => { if (e.Source == dev) FillMenu(dev); };
            var help = Item("Справка", null); FillHelp(help);
            foreach (MenuItem m in new[] { file, go, dev, view, help }) menu.Items.Add(m);
        }

        void Paint()
        {
            Look.Set(set.Dark, Look.Parse(set.DarkColor)); PaintCard(); RequestedThemeVariant = set.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
            Background = new SolidColorBrush(Look.Back); Foreground = new SolidColorBrush(Look.Text); top.Background = foot.Background = airPanel.Background = new SolidColorBrush(Look.Panel); warnRow.Background = new SolidColorBrush(Look.NewRow); warnText.Foreground = warnOne.Foreground = warnAll.Foreground = new SolidColorBrush(Look.NewText); giver.Foreground = new SolidColorBrush(Look.Muted); tabs.Paint(); ScanLook(); table.InvalidateVisual(); blue.InvalidateVisual(); shots.Repaint();
        }
        const int TabBlue = 3, TabUsb = 4, TabShots = 5;
        void Turn() { bool s = tabs.Current == TabShots, b = tabs.Current == TabBlue, u = tabs.Current == TabUsb; main.IsVisible = !s && !b && !u; usbPanel.IsVisible = u; TurnCard(); shots.IsVisible = s; bluePanel.IsVisible = b; ShareLook(); if (s) shots.Reload(false); else if (u) ShowUsb(); else if (b) { if (!blueDone) ScanBlue(); } else Rebuild(); TurnAir(); }
        MapWindow map;
        void ShowMap()
        {
            if (map != null) { map.Activate(); return; } if (!devices.Any(d => d.Online)) { Say("Карта строится по результатам сканирования. Сначала нажмите \"Сканировать\"."); return; }
            map = new MapWindow(this, (v, place, away) => { NetMap m = NetMap.Build(devices, v, place, away, nets.SelectedItem as Adapter); if (scanner != null) m.Busy = "Сканирование ещё идёт, карта пополняется."; return m; }, Edit, () => switches, s => NetMap.Build(devices, memory, s), AskSwitch); map.Closed += delegate { map = null; }; map.Show(this);
        }
        Facts Known()
        {
            var a = nets.SelectedItem as Adapter; var f = new Facts { Router = a != null && a.HasGateway ? a.Gateway : 0, Devices = devices.ToList(), Alarms = warned.Values.ToList() }; f.Switches = Recent(); if (set.Switches == "" && f.Switches.Count == 0) f.Gear = Advice.Gear(devices, f.Router);
            List<SwitchKey> l = Near(); f.Reread = stop => { var silent = new List<string>(); List<Switch> r = ReadAll(l, stop, silent); return f.Switches.Where(s => !silent.Contains(Net.ToText(s.Ip)) && r.All(x => x.Ip != s.Ip)).Concat(r).ToList(); };
            if (a != null) { f.From = (a.Ip & a.Mask) + 1; f.To = (a.Ip | ~a.Mask) - 1; } return f;
        }
        TipsWindow tipsOpen;
        void ShowTips()
        {
            if (tipsOpen != null) { tipsOpen.Activate(); return; }
            // Ошибки самого компьютера проверяются заново, а одинаковые адреса замечает только слежение
            warnRow.IsVisible = false; tipsOpen = new TipsWindow(this, () => { foreach (string x in warned.Keys.Where(x => !x.StartsWith("ip")).ToArray()) warned.Remove(x); int at = turn, at2 = airTurn; Facts f = Known(); f.Same = () => at == turn && at2 == airTurn; return f; }, hints, l => CountTips(l), AskSwitch); tipsOpen.Closed += delegate { TipsClosed(); }; tipsOpen.Show(this);
        }
        void CompareScans() { tabs.Go(TabShots); shots.Reload(true); }
        void ScanLook() { scan.Content = scanner == null ? "▶  " + Lang.T("Сканировать") : "■  " + Lang.T("Остановить"); scan.Foreground = new SolidColorBrush(scanner == null ? Look.Play : Look.Stop); }

        void Begin()
        {
            from.Text = set.LastFrom; to.Text = set.LastTo; FindNet(false);
            try { string note; memory.AddRange(Store.LoadMain(out note)); if (note != null) Say(note); Base.Own(memory); } catch (Exception ex) { Say("Список устройств не прочитан:\n" + Store.FileName + "\n\n" + ex.Message); }
            Count(); Watch();
            netTimer.Tick += delegate { netTimer.Stop(); Look_(); }; wifiTimer.Tick += delegate { Look_(); }; wifiTimer.Start(); System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetChanged;
        }
        void End()
        {
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetChanged; netTimer.Stop(); wifiTimer.Stop(); paceRun++; pacing = false; if (scanner != null) scanner.Stop(); if (sweeper != null) sweeper.Stop(); Notify.Clear(); set.LastFrom = from.Text ?? ""; set.LastTo = to.Text ?? ""; set.Columns = string.Join(",", table.Widths.Select(x => ((int)x).ToString()));
            try { set.Save(); } catch (Exception) { } try { if (memory.Count > 0) Store.SaveMain(memory); } catch (Exception) { }
        }

        readonly DispatcherTimer netTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };      // карта поднимается не сразу
        readonly DispatcherTimer wifiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };      // другой Wi-Fi может выдать те же адреса: имя сети сверяем сами
        int looking;
        // Ядро может отвечать долго: спрашиваем не из потока окна, окно берёт уже готовый ответ
        void Look_(Action then = null) { if (Interlocked.Exchange(ref looking, 1) == 1) return; ThreadPool.QueueUserWorkItem(_ => { List<Adapter> all = null; try { all = Net.Adapters(); } catch (Exception) { } Ui(() => { looking = 0; if (all != null) Moving(all); if (then != null) then(); }); }); }
        void NetChanged(object s, EventArgs e) { Ui(() => { netTimer.Stop(); netTimer.Start(); }); }
        /// <summary>Сети, с которой работали, больше нет, а другая есть: переходим в неё.</summary>
        void Moving(List<Adapter> all) { AirMoved(all); var net = nets.SelectedItem as Adapter; if (all.Count > 0 && (net == null || all.All(x => x.Sign != net.Sign))) FindNet(false); }

        string lastNet = "";      // сеть, которая была выбрана в последний раз
        // Компьютер перешёл в другую сеть: с прежней её не сравниваем, слежение начинается с полного сканирования
        void OtherNet()
        {
            era++; turn++; DropAir(); if (pacing) state.Text = "Замер скорости остановлен"; paceRun++; PaceLook(false); pace.IsEnabled = false; if (sweeper != null) sweeper.Stop(); if (scanner != null) scanner.Stop(); clash = new Clash(); scannedOnce = false; if (set.Watch) watchNext = DateTime.Now.AddSeconds(3);      // замер шёл по адресам прежней сети
            foreach (Device d in devices.Union(memory)) { d.Online = d.Checked = d.Expanded = false; d.DropShares(); }      // в другой сети под этими адресами чужие устройства
            warned.Clear(); tipsNow = new List<Tip>(); warnRow.IsVisible = false; CountTips(null); Rebuild();      // предупреждения были о прежней сети
        }
        volatile int turn;      // растёт только со сменой сети. Имени сети мало: можно уйти в другую и вернуться
        volatile int era; int scanEra;      // растёт с каждым сканированием и сменой сети: ответ, начатый раньше, уже не годится
        Adapter scanNet;      // через какую сеть оно идёт: в списке за это время могут выбрать другую
        HashSet<uint> scanIps = new HashSet<uint>();      // адреса, которые действительно проверяет полное сканирование
        void FindNet(bool asked)
        {
            List<Adapter> ad = Net.Adapters(); AirMoved(ad); var picked = nets.SelectedItem as Adapter; string f = from.Text, t = to.Text; nets.ItemsSource = ad;
            if (ad.Count == 0) { state.Text = "Сеть не найдена: подключите кабель или Wi-Fi, адреса подставятся сами"; return; }
            uint a, b; Adapter hand = !asked && Net.TryParse(f, out a) && Net.TryParse(t, out b) ? ad.Where(x => x.Contains(a) && x.Contains(b)).OrderByDescending(x => picked != null && x.Id == picked.Id).FirstOrDefault() : null;      // адреса подходят двум картам - остаёмся на выбранной
            nets.SelectedItem = hand ?? ad[0]; Use(hand ?? ad[0]); if (hand != null) { from.Text = f; to.Text = t; }
            state.Text = "Ваша сеть определена: " + (hand ?? ad[0]).Name + ", " + from.Text + " - " + to.Text;
        }
        void Use(Adapter a)
        {
            if (a == null) return; if (lastNet != "" && lastNet != a.Sign) OtherNet(); lastNet = Net.Chosen = a.Sign;      // неважно, сменилась сеть сама или её выбрал человек
            uint f = a.From, l = a.To; if (l - f > 1023) { f = a.Ip & 0xFFFFFF00; l = f + 255; }
            from.Text = Net.ToText(f); to.Text = Net.ToText(l);
        }

        void StartScan()
        {
            if (scanner != null) return; uint a, b;
            if (!Net.TryParse(from.Text, out a)) { Say("Начало диапазона: нужен адрес вида 192.168.1.0"); return; }
            if (!Net.TryParse(to.Text, out b)) { Say("Конец диапазона: нужен адрес вида 192.168.1.255"); return; }
            if (b < a) { Say("Конец диапазона меньше начала"); return; } if (b - a > 4095) { Say("Слишком большой диапазон: не больше 4096 адресов за раз"); return; }
            ScanRange(a, b, false);
        }
        /// <summary>Вся выбранная сеть без окон: сканирование начинает слежение, а не человек.</summary>
        void ScanQuiet() { uint a, b; if (Net.TryParse(from.Text, out a) && Net.TryParse(to.Text, out b) && b >= a && b - a <= 4095) ScanRange(a, b, true); }
        void ScanRange(uint a, uint b, bool quiet)
        {
            if (scanner != null) return; var net = nets.SelectedItem as Adapter;
            var ips = new List<uint>(); List<Adapter> mine = Net.Adapters(); if (net != null && net.Contains(a) && net.Contains(b)) mine = new List<Adapter> { net }; scanNet = net;      // у другой карты маска может быть иной, и служебные адреса тоже
            for (uint i = 0; i <= b - a; i++) if (!mine.Any(x => x.Service(a + i))) ips.Add(a + i);
            if (ips.Count == 0) { if (!quiet) Say("Это служебный адрес сети, устройств на нём не бывает"); return; }
            if (scanFrom != ips[0] || scanTo != ips[ips.Count - 1]) scannedOnce = false;      // эти адреса целиком ещё не смотрели
            scanIps = new HashSet<uint>(ips); scanFrom = ips[0]; scanTo = ips[ips.Count - 1]; foreach (Device d in devices.Where(x => !scanIps.Contains(x.Ip))) d.Online = d.Checked = false;      // в памяти остаются, но в сети ли они, уже не знаем
            devices.RemoveAll(d => d.Ip < scanFrom || d.Ip > scanTo); foreach (Device d in devices) d.IsNew = false; Run(ips, null);
        }
        /// <summary>only - проверяем только эти адреса, остальные устройства не трогаем; null - весь диапазон.</summary>
        void Run(List<uint> ips, List<uint> only)
        {
            scanEra = ++era; if (sweeper != null) sweeper.Stop(); late.Clear(); if (only == null) ScanBlue(); part = only; paceRun++; PaceLook(false); pace.IsEnabled = false; if (only == null) foreach (Device d in devices) d.Path = ""; seen.Clear(); local = Net.Adapters(); Kind.Refresh();
            var sc = new Scanner(set); sc.Found += r => Ui(() => Found(sc, r)); sc.Detailed += r => Ui(() => Told(sc, r)); sc.Finished += s => Ui(() => Done(sc, s)); scanner = sc;
            ScanLook(); bar.Value = 0; left.Text = "0%"; work.IsVisible = true; time.Restart(); timer.Start(); Rebuild(); sc.Start(ips);
        }
        static void Ui(Action a) { Dispatcher.UIThread.Post(a); }

        List<Adapter> local = new List<Adapter>();      // сети этого ПК на время сканирования
        /// <summary>Проверяется ли этот адрес сейчас. О непроверенном нельзя сказать, что он молчит.</summary>
        bool Asked(uint ip) { return part == null ? scanIps.Contains(ip) : watchRun ? swept.Contains(ip) : part.Contains(ip); }

        void Found(Scanner sc, HostResult r)
        {
            if (sc != scanner || scanEra != era) return; seen.Add(r.Ip);      // era другая: компьютер уже в другой сети
            Device d = devices.FirstOrDefault(x => x.Ip == r.Ip && x.Mac == r.Mac) ?? devices.FirstOrDefault(x => x.Ip == r.Ip && x.Mac == "")
                // MAC не виден за роутером: там под тем же адресом может быть другое устройство. В своей сети это оно же
                ?? (r.Mac == "" && local.Any(a => a.Contains(r.Ip)) ? devices.FirstOrDefault(x => x.Ip == r.Ip) : null);
            // Прежний адрес ещё проверяется - решим в конце сканирования (Moved). Тихий обход к этому времени уже закончен
            // Этот адрес с этим MAC уже записан: берём его запись, а не переселяем сюда другой адрес той же карты
            if (d == null && r.Mac != "" && !memory.Any(x => x.Ip == r.Ip && x.Mac == r.Mac)) { Device moved = devices.FirstOrDefault(x => x.Mac == r.Mac && !seen.Contains(x.Ip) && (Asked(x.Ip) ? watchRun : !x.Online)); if (moved != null) { moved.Ip = r.Ip; moved.DropShares(); d = moved; } }
            if (d == null)
            {
                // Прежний адрес ещё проверяется - запись о нём не трогаем, он может ответить позже (Moved)
                Device old = memory.Where(x => !devices.Contains(x) && (r.Mac != "" ? x.Mac == r.Mac && (x.Ip == r.Ip || !seen.Contains(x.Ip) && (part == null && !Asked(x.Ip) || watchRun)) : x.Mac == "" && x.Ip == r.Ip)).OrderByDescending(x => x.Ip == r.Ip).FirstOrDefault();
                if (old != null) { d = old; d.Ip = r.Ip; Forget(d, r.Mac != ""); }      // в late не идёт: запись уже своя, сливать её с другим адресом той же карты нельзя
                else
                {
                    Device twin = r.Mac == "" ? null : memory.FirstOrDefault(x => x.Mac == r.Mac); d = new Device { Ip = r.Ip, Fresh = twin == null, FirstSeen = twin == null ? DateTime.Now : twin.FirstSeen }; memory.Add(d);
                    if (twin != null) { late.Add(d); d.CustomName = twin.CustomName; d.Comment = twin.Comment; d.Place = twin.Place; d.What = twin.What; d.Brand = twin.Brand; d.Model = twin.Model; d.Not = twin.Not; }
                }
                devices.Add(d);
            }
            foreach (Device o in devices) if (o != d && o.Ip == r.Ip) o.Online = false;
            if (r.Mac != "") d.Mac = r.Mac; See(d); d.Ping = r.Ping; if (!memory.Contains(d)) memory.Add(d); CheckClash(r.Ip, r.Mac); Rebuild();
        }
        readonly HashSet<Device> late = new HashSet<Device>();      // новые адреса уже известных устройств
        // Прежний адрес так и не ответил: это не второй адрес, а переезд. Две строки сливаются в одну
        void Moved()
        {
            foreach (Device n in late)
            {
                Device old = devices.Union(memory).FirstOrDefault(x => x != n && x.Mac == n.Mac && !late.Contains(x) && !seen.Contains(x.Ip) && Asked(x.Ip)); if (old == null) continue;
                Store.Follow(n, old); devices.Remove(old); memory.Remove(old);
            }
        }
        // same - это точно то же устройство (совпал MAC): то, что оно о себе рассказало, помним
        static void Forget(Device d, bool same)
        {
            if (!same) { d.HostName = d.Says = d.Web = d.Dhcp = d.BlueName = d.BlueGuess = ""; d.Services = new HashSet<string>(); d.Ports = new List<int>(); d.TvPorts = new List<int>(); d.Odd = new List<int>(); d.Ttl = 0; }
            d.DropShares(); d.Lag = new double[0]; d.Expanded = d.AppleHint = false; d.Ping = -1;
        }

        void Told(Scanner sc, HostResult r)
        {
            if (sc != scanner || scanEra != era || !r.Detailed) return; Device d = devices.FirstOrDefault(x => x.Ip == r.Ip && x.Online); if (d == null) return; Apply(d, r); Rebuild();
        }
        static void Apply(Device d, HostResult r)
        {
            d.Probed = DateTime.Now; d.Ping = r.Ping; d.Lag = r.Lag; d.Ports = r.Ports; d.AppleHint = r.AppleHint; d.TvPorts = r.TvPorts; if (r.Says != "") { d.Says = r.Says; d.SaysModel = r.SaysModel; } if (r.Web != "") d.Web = r.Web; if (r.Services.Count > 0) d.Services = r.Services;
            if (r.Ttl > 0) d.Ttl = r.Ttl; if (r.Odd != null) d.Odd = r.Odd; if (!d.Ports.Contains(445)) d.DropShares(); else if (d.Shares.Count == 0 && d.ShareNote == "") d.ShareNote = Device.Unread; if (!string.IsNullOrEmpty(r.HostName)) d.HostName = r.HostName;
        }

        void Done(Scanner sc, bool stopped)
        {
            if (sc != scanner) return; bool other = scanEra != era; if (other) stopped = true; scanner = null; timer.Stop();      // other: сеть сменилась, результат относится к прежней
            ScanLook(); work.IsVisible = false;
            if (!stopped) Moved(); late.Clear();
            if (!stopped) foreach (Device d in devices) if (!seen.Contains(d.Ip) && (part ?? (ICollection<uint>)scanIps).Contains(d.Ip)) { d.Online = false; d.Checked = true; }
            List<Device> fresh = devices.Where(x => x.Fresh).ToList(); bool home = devices.Count(x => x.Online && !x.Fresh) >= fresh.Count; foreach (Device x in fresh) { x.IsNew = home; x.Fresh = false; }
            string kept = "";
            if (blueOk) { Bt.Twins(lastBlue, devices); BlueRows(); } SaveList();
            if (!stopped && part == null) try { Adapter a = scanNet; var now = new Shot(devices.Where(d => seen.Contains(d.Ip) && scanIps.Contains(d.Ip)), scanFrom, scanTo, a != null && a.HasGateway ? a.Gateway : 0, sc.Ports); if (now.Items.Count > 0) { now.Save(); kept = ". Снимок сохранён"; if (tabs.Current == TabShots) shots.Reload(true); } } catch (UnauthorizedAccessException) { kept = ". Снимок НЕ сохранён: в папку программы нельзя писать"; } catch (IOException) { kept = ". Снимок НЕ сохранён: диск заполнен или недоступен"; }
            Rebuild(); int nw = devices.Count(x => x.IsNew && x.Online);
            state.Text = (stopped ? "Остановлено. " : "Готово " + Dates.Time(DateTime.Now) + ". ") + "Не в сети: " + devices.Count(x => !x.Online && x.Checked) + (nw > 0 ? ", новых: " + nw : "") + kept; if (!stopped && part == null) { Measure(set.PaceAfter, state.Text); int at = era; ReadSwitches(() => { if (at == era) QuickTips(); }); } AfterScan(fresh, home, stopped); if (other && set.Watch) watchNext = DateTime.Now.AddSeconds(3); if (part == null) AskGiver(); pace.IsEnabled = Pace.Where(devices) != null;
        }

        void PaceLook(bool on) { pacing = on; pace.Content = on ? Pace.Halt : Pace.Go; if (paceItem != null) paceItem.Header = pace.Content; table.InvalidateVisual(); }
        void PaceClick() { if (pacing) { paceRun++; PaceLook(false); state.Text = "Замер скорости остановлен"; } else Measure(true); }
        /// <summary>Скорость своей карты узнаём всегда, это бесплатно; до устройств - по кнопке или если человек попросил в меню. По очереди, чтобы замеры не мешали друг другу.</summary>
        void Measure(bool all, string before = "")
        {
            int run = ++paceRun, done = 0, good = 0; Adapter a = Pace.Where(devices); if (a == null) { if (all) { pace.IsEnabled = false; if (before == "") state.Text = Pace.Nothing; } return; }
            List<Device> l = all ? devices.Where(d => d.Online && d.Ip != a.Ip && a.Contains(d.Ip)).OrderBy(d => d.Ip).ToList() : new List<Device>(); if (l.Count > 0) { foreach (Device d in devices) d.Path = ""; FillPorts(); PaceLook(true); state.Text = "Измеряю скорость: 0 из " + l.Count; }
            new Thread(() =>
            {
                try
                {
                    bool air; List<Nic> now = Advice.Cards(); long mine = Pace.Mine(a.Ip, out air); Func<bool> stop = () => run != paceRun; Ui(() => { if (run != paceRun) return; cards = now; FillPorts(); });
                    foreach (Device x in l) { Device d = x; double v = Pace.Measure(d.Ip, stop); if (stop()) return; Ui(() => { if (run != paceRun) return; d.Path = Pace.Tell(v, mine, air || Kind.Link(d) == "Wi-Fi"); if (d.Path != "") good++; FillPorts(); state.Text = ++done < l.Count ? "Измеряю скорость: " + done + " из " + l.Count : (before == "" ? "" : before + ". ") + Pace.Sum(good, done); }); }
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                finally { Ui(() => { if (run == paceRun) PaceLook(false); }); }
            }) { IsBackground = true, Name = "pace" }.Start();
        }

        void Tick()
        {
            Scanner s = scanner; if (s == null) return; int f = s.FoundCount; double part = (double)s.Checked / Math.Max(1, s.Total);
            bar.Value = Math.Max(bar.Value, Math.Min(1000, part * (750 + (f == 0 ? 0 : 250.0 * s.DetailedCount / f)))); double t = time.Elapsed.TotalSeconds, p = bar.Value / 1000; int n = p > 0 ? (int)Math.Ceiling((t / p - t) / 5) * 5 : 0;
            left.Text = (int)(p * 100) + "%" + (t > 3 && p > 0.05 ? n < 5 ? ", почти готово" : ", осталось около " + (n < 60 ? n + " с" : n / 60 + " мин" + (n % 60 > 0 ? " " + n % 60 + " с" : "")) : "");
            state.Text = "Сканирование. Подробности получены: " + s.DetailedCount + " из " + f;
        }

        static int Tab(Device d) { string l = Kind.Link(d); return l == "кабель" ? 1 : l == "Wi-Fi" ? 2 : 0; }
        void Count() { count.Text = scanner == null && devices.Count > 0 && !devices.Any(d => d.Checked) ? "Устройств в списке: " + devices.Count : "Найдено устройств: " + (scanner != null ? seen.Count : devices.Count(d => d.Online)); }

        int Compare(Device a, Device b)
        {
            int c = table.SortCol, r;
            if (c == 5) r = Rank(a).CompareTo(Rank(b)); else if (c == 9) r = a.LastSeen.CompareTo(b.LastSeen); else if (c == 11) r = a.FirstSeen.CompareTo(b.FirstSeen); else if (c == 13) r = Pace.Number(a.Speed).CompareTo(Pace.Number(b.Speed)); else if (c == 0) r = 0;
            else { string x = Table.Cell(a, c), y = Table.Cell(b, c); if ((x == "") != (y == "")) return x == "" ? 1 : -1; r = string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase); }
            if (r == 0) r = a.Ip.CompareTo(b.Ip); return table.SortDown ? -r : r;
        }
        static long Rank(Device d) { return !d.Online ? long.MaxValue : d.Ping < 0 ? long.MaxValue - 1 : d.Ping; }

        void Rebuild()
        {
            Kind.Era++;      // уверенность в догадках пересчитывается
            string f = (filter.Text ?? "").Trim();
            List<Device> view = devices.Where(d => (online.IsChecked != true || d.Online) && (tabs.Current == 0 || tabs.Current >= TabBlue || Tab(d) == tabs.Current) && (f == "" || Macs.Like(d.Mac, f) || Enumerable.Range(0, Table.Names.Length).Any(c => Table.Cell(d, c).IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0))).ToList();
            view.Sort(Compare); table.Show(WithFolders(view)); RefreshCard(); Count(); List<Device> on = devices.Where(d => online.IsChecked != true || d.Online).ToList(); tabs.Counts(on.Count, on.Count(d => Tab(d) == 1), on.Count(d => Tab(d) == 2));
        }

        void ShowMemory() { if (scanner != null) return; List<Device> add = memory.Where(d => !devices.Contains(d) && d.Ip != 0).ToList(); Kind.Refresh(); devices.AddRange(add); Rebuild(); state.Text = "Добавлено запомненных устройств: " + add.Count; }
        async void Copy(Func<Device, string> what) { string s = string.Join("\n", table.Rows.Where(table.Picked.Contains).Select(what).Where(x => x != "").Distinct()); if (s != "" && Clipboard != null) await Clipboard.SetTextAsync(s); }
        void Wake()
        {
            var ok = new List<string>(); foreach (Device d in Chosen()) { byte[] mac = Net.ParseMac(d.Mac); if (mac != null && Net.Wake(mac).Count > 0) ok.Add(d.CustomName != "" ? d.CustomName : d.IpText); }
            state.Text = ok.Count == 0 ? "Пакет WoL не отправлен: нет подключения к сети" : "Пакет WoL отправлен: " + string.Join(", ", ok) + ". Проверьте через минуту (\"Проверить ещё раз\")";
        }

        void EditName() { if (table.Picked.Count == 1) Edit(this, Own(table.Picked.First())); }
        async void Edit(Window on, Device d)
        {
            var name = new TextBox { Text = d.CustomName }; var place = new TextBox { Text = d.Place }; var note = new TextBox { Text = d.Comment };
            if (await Box(on, d.IpText + (d.HostName == "" ? "" : "  " + d.HostName), new StackPanel { Spacing = 4, Width = 380, Children = { Word("Моё название"), name, Word("Место"), place, Word("Комментарий"), note } }, true, name))
            { if (!memory.Contains(d) && !memory.Any(x => d.Mac != "" && x.Mac == d.Mac)) memory.Add(d);      // с карты портов: сканирование его ещё не видело
              foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac)) { x.CustomName = (name.Text ?? "").Trim(); x.Place = (place.Text ?? "").Trim(); x.Comment = (note.Text ?? "").Trim(); } SaveList(); Rebuild(); if (map != null) map.Fresh(); }
        }
        async void Say(string s) { await Ask.Say(this, s); }
        System.Threading.Tasks.Task<bool> Box(Window on, string title, Control inside, bool ask, Control first) { return Ask.Box(on, title, inside, ask ? "Сохранить" : "OK", ask ? "Отмена" : null, first); }
    }

    /// <summary>Окна с сообщением и вопросом.</summary>
    static class Ask
    {
        static Control Words(string s) { return new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, MaxWidth = 480 }; }
        public static System.Threading.Tasks.Task<bool> Say(Window on, string s) { return Box(on, App.Title, Words(s), "OK", null, null); }
        /// <summary>Вопрос о том, что нельзя вернуть: Enter и Esc отвечают "Нет".</summary>
        public static System.Threading.Tasks.Task<bool> Sure(Window on, string s) { return Box(on, App.Title, Words(s), "Да", "Нет", null, true); }
        public static async System.Threading.Tasks.Task<bool> Box(Window on, string title, Control inside, string yes, string no, Control first, bool careful = false)
        {
            var w = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = on.Background, Foreground = on.Foreground, RequestedThemeVariant = on.RequestedThemeVariant, Icon = on.Icon, ShowInTaskbar = false };
            var keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 }; var ok = new Button { Content = yes, IsDefault = !careful, IsCancel = no == null }; ok.Click += delegate { w.Close(true); }; keys.Children.Add(ok); Control focus = ok;
            if (no != null) { var b = new Button { Content = no, IsCancel = true, IsDefault = careful }; b.Click += delegate { w.Close(false); }; keys.Children.Add(b); if (careful) focus = b; }
            w.Content = new StackPanel { Margin = new Thickness(16), Spacing = 14, Children = { inside, keys } }; w.Opened += delegate { w.Activate(); (first ?? focus).Focus(); };      // не каждая оболочка Linux сама отдаёт клавиатуру новому окну
            return await w.ShowDialog<bool>(on);
        }
    }

    /// <summary>Ярлычки над таблицей, цвета как в версии для Windows.</summary>
    class ToggleButtonRow : StackPanel
    {
        static Color Own(string name, int i) { return name == "Bluetooth" ? Color.FromRgb(60, 85, 125) : name == "USB" ? Color.FromRgb(105, 70, 125) : Tint[Math.Min(i, Tint.Length - 1)]; }
        static readonly Color[] Tint = { Color.FromRgb(112, 128, 144), Color.FromRgb(125, 90, 50), Color.FromRgb(60, 110, 70), Color.FromRgb(45, 110, 115) };
        readonly string[] names; readonly Border[] b; readonly TextBlock[] t; public int Current; public Action Changed;
        public ToggleButtonRow(params string[] n)
        {
            names = n; b = new Border[n.Length]; t = new TextBlock[n.Length]; Orientation = Orientation.Horizontal; Spacing = 2; Margin = new Thickness(10, 2, 0, 0);
            for (int i = 0; i < n.Length; i++)
            {
                int k = i; t[i] = new TextBlock { Text = n[i], FontWeight = FontWeight.Bold }; b[i] = new Border { Child = t[i], CornerRadius = new CornerRadius(9, 9, 0, 0), Padding = new Thickness(18, 5), BorderThickness = new Thickness(1, 1, 1, 0), VerticalAlignment = VerticalAlignment.Bottom };
                b[i].PointerPressed += delegate { Go(k); }; Children.Add(b[i]);
            }
        }
        public void Go(int k) { Current = k; Paint(); if (Changed != null) Changed(); }
        public void Counts(params int[] c) { for (int i = 0; i < c.Length; i++) t[i].Text = names[i] + " (" + c[i] + ")"; }
        public void Count(int i, int n) { t[i].Text = n < 0 ? names[i] : names[i] + " (" + n + ")"; }
        public void Paint() { for (int i = 0; i < b.Length; i++) { Color own = Own(names[i], i), c = i == Current ? own : Look.Mix(own, Look.Panel, 0.45); b[i].Background = new SolidColorBrush(c); b[i].BorderBrush = new SolidColorBrush(Look.Mix(own, Look.Text, 0.4)); t[i].Foreground = new SolidColorBrush(Look.Best(c)); } }
    }
}
