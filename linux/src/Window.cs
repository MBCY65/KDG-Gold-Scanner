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
        readonly ComboBox nets = new ComboBox { Width = 230 };
        readonly TextBox from = new TextBox { Width = 125 }, to = new TextBox { Width = 125 }, filter = new TextBox { Width = 130 };
        readonly Button scan = new Button { Content = "Сканировать" }, tips = new Button { Content = "Советы" }; readonly Hints hints;
        readonly CheckBox online = new CheckBox { Content = "Только в сети" };
        readonly TextBlock count = new TextBlock { FontWeight = FontWeight.Bold }, state = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }, left = new TextBlock();
        readonly ProgressBar bar = new ProgressBar { Maximum = 1000, Height = 10 };
        readonly Grid work = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 2), IsVisible = false };
        readonly ToggleButtonRow tabs; readonly Grid main; readonly ShotPane shots; readonly Panel root = new Panel();
        readonly Menu menu = new Menu(); readonly Border foot = new Border { Padding = new Thickness(8, 4) }, top = new Border();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) }; readonly Stopwatch time = new Stopwatch();
        List<uint> part; Scanner scanner; uint scanFrom, scanTo; volatile int paceRun; bool pacing; readonly Button pace;

        public MainWindow()
        {
            People.Off = !set.BaseOn; People.At = set.ShareUrl; Title = App.Title; var screen = Screens.Primary ?? Screens.All.FirstOrDefault();      // главный монитор назначен не у всех
            Width = screen == null ? 1380 : Math.Min(1380, screen.WorkingArea.Width * .94 / screen.Scaling);
            Height = screen == null ? 680 : Math.Min(680, screen.WorkingArea.Height * .94 / screen.Scaling); MinWidth = 700; MinHeight = 260; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) if (s != null) Icon = new WindowIcon(s);
            PropertyChanged += (s, e) => { if (e.Property == WindowStateProperty && (WindowState)e.OldValue != WindowState.Minimized) before = (WindowState)e.OldValue; };
            LoadColumns();
            tabs = new ToggleButtonRow("Все", "Кабель", "Wi-Fi", "Bluetooth", "USB", "Снимки") { Changed = Turn }; ColorTabs();
            hints = new Hints(set, () => { try { set.Save(); } catch (Exception) { } }); tips.Click += delegate { ShowTips(); }; BuildMenu();
            pace = Act(Pace.Go, PaceClick);
            var toolRow = BuildToolbar();
            table.ActCol = 13; table.ActBusy = () => pacing; table.ActCan = () => pace.IsEnabled; table.ActPress = PaceClick; table.ActHint = Pace.About;
            pace.PropertyChanged += (s, e) => { if (e.Property == IsEnabledProperty) { table.InvalidateVisual(); if (paceItem != null) paceItem.IsEnabled = pace.IsEnabled; } };
            table.Preferred[13] = Math.Max(table.Preferred[13], (int)table.ActNeed());
            top.Child = new StackPanel { Children = { MenuBar(), toolRow, updRow, offRow, warnRow, tabs } };
            work.Children.Add(bar); Grid.SetColumn(left, 1); left.Margin = new Thickness(10, 0, 0, 0); work.Children.Add(left);
            var line = new DockPanel { Children = { count, giver, state } }; DockPanel.SetDock(giver, Dock.Right); count.Margin = new Thickness(0, 0, 14, 0); state.TextWrapping = TextWrapping.Wrap; state.MaxLines = 3; foot.Child = new StackPanel { Children = { work, line } };
            main = table.Framed(); shots = new ShotPane(new Baseline(() => nets.SelectedItem as Adapter, CurrentShot), m => { Device d = memory.FirstOrDefault(x => x.Mac == m && x.CustomName != ""); return d == null ? "" : d.CustomName; }, () => { set.Shots = Shot.Keep; try { set.Save(); } catch (Exception) { } }) { IsVisible = false };
            shots.BaselineChanged += RefreshWarnings;
            var body = new Panel { Children = { main, shots, bluePanel, usbPanel } };
            BuildBlue(); BuildAir(); var dock = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(top); dock.Children.Add(foot); DockPanel.SetDock(airPanel, Dock.Bottom); dock.Children.Add(airPanel); dock.Children.Add(BuildCard(body)); Content = dock;
            ToolTip.SetTip(pace, Pace.About); pace.IsEnabled = false; scan.Click += delegate { if (scanner != null) StopScan(); else StartScan(); };
            nets.SelectionChanged += delegate { Use(nets.SelectedItem as Adapter); ToolTip.SetTip(nets, nets.SelectedItem?.ToString()); AskGiver(); }; filter.TextChanged += delegate { Rebuild(); }; online.IsCheckedChanged += delegate { set.OnlyOnline = online.IsChecked == true; Rebuild(); };
            table.Resized += delegate { manualWidths = true; FitLights(); };
            table.SizeChanged += delegate { FitColumns(); }; table.Sorted += Rebuild; table.Activated += OpenIt; timer.Tick += delegate { Tick(); };
            Commands();
            Paint(); online.IsChecked = set.OnlyOnline;
            Feedback.Known = Names; Feedback.Watch(this, () => set.CrashAuto, ChangeReports); Resized += (s, e) => { if (fitAsked > 0 && !fitting && set.FitRows && WindowState == WindowState.Normal && (DateTime.Now - fitAt).TotalSeconds > 2 && Math.Abs(e.ClientSize.Height - fitAsked) > 3) { set.FitRows = false; if (tall != null) tall.IsChecked = false; SaveSettings(); } };      // потянули за край сами - больше не подгоняем (X11 причину не сообщает, сверяем с тем, что просили)
            Opened += delegate { SyncNear(); Begin(); table.Focus(); table.Pacing = () => pacing; var a0 = nets.SelectedItem as Adapter; if (a0 != null) Fit(set.RowsOf(a0.Sign), true); if (fitAsked <= 0) fitAsked = ClientSize.Height; fitAt = DateTime.Now; }; Closing += delegate { End(); };      // без запомненных строк своя высота тоже считается заданной: потянули - подгонку выключаем
            KeyDown += (s, e) =>
            {
                if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.I) { ShowWhy(); e.Handled = true; return; }
                if (e.KeyModifiers == KeyModifiers.Control && e.Key >= Key.D1 && e.Key <= Key.D6) { tabs.Go(e.Key - Key.D1); e.Handled = true; return; }
                if (e.Key == Key.Enter && (from.IsFocused || to.IsFocused)) { StartScan(); e.Handled = true; return; }
                if (e.Key == Key.Escape && filter.IsFocused && !string.IsNullOrEmpty(filter.Text)) { filter.Clear(); e.Handled = true; return; }
                if (table.IsFocused && table.Current is Device d && d is not Folder && (e.Key == Key.Right || e.Key == Key.Left))
                {
                    if (d.CanRead && e.Key == Key.Right || d.Shares.Count != 0 && d.Expanded != (e.Key == Key.Right)) table.FolderClick(d);
                    e.Handled = true; return;
                }
                if (e.Key == Key.F5) { if (tabs.Current == TabBlue) ScanBlue(); else if (tabs.Current == TabUsb) ShowUsb(); else StartScan(); } if (e.Key == Key.Escape && scanner != null) { StopScan(); e.Handled = true; } else if (e.Key == Key.Escape && cardKey != null) { cardShut = true; HideCard(); e.Handled = true; } if (tabs.Current < TabBlue) { if (e.Key == Key.F2 && table.IsFocused) EditName(); if (e.Key == Key.F3 && table.IsFocused) Investigate(); if (e.Key == Key.F4 && table.IsFocused && One != null) _ = Answer(this, One); if (e.Key == Key.Delete && table.IsFocused) Delete(); if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control) SaveTable(); } if (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Control) CompareScans(); if (e.Key == Key.M && e.KeyModifiers == KeyModifiers.Control) ShowMap(); if (e.Key == Key.T && e.KeyModifiers == KeyModifiers.Control) ShowTips(); if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control) { filter.Focus(); filter.SelectAll(); } if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control && table.IsFocused) CopyRows(); };
        }

        static TextBlock Word(string s) { return new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center }; }
        static Button Act(string s, Action a) { var b = new Button { Content = s }; b.Click += delegate { a(); }; return b; }
        static MenuItem Item(string s, Action a, KeyGesture k = null) { var m = new MenuItem { Header = s, InputGesture = k }; if (a != null) m.Click += delegate { a(); }; return m; }

        void BuildMenu()
        {
            var view = Item("Вид", null); var lang = Item("Язык (Language)", null); foreach (string[] l in Lang.All.Where(x => Lang.Have(x[0]))) { string code = l[0]; MenuItem one = null; one = Item(l[1], () => { one.IsChecked = code == Lang.Code; if (code == Lang.Code && set.Lang == code) return; set.Lang = code; try { set.Save(); } catch (Exception ex) { Say("Настройки не сохранены:\n" + ex.Message); return; } if (code != Lang.Code) Say("Язык сменится, когда вы закроете и снова откроете программу."); }); one.ToggleType = MenuItemToggleType.Radio; one.IsChecked = code == Lang.Code; lang.Items.Add(one); }
            var cols = Item("Столбцы", null);
            FillColumns(cols);
            view.SubmenuOpened += (s, e) => { if (e.Source == view) FillColumns(cols); };
            tall = new MenuItem { Header = "Высота окна по списку", ToggleType = MenuItemToggleType.CheckBox, IsChecked = set.FitRows }; ToolTip.SetTip(tall, Lang.T("Окно само становится ниже или выше, чтобы под таблицей оставалась одна пустая строка. Потянете за край окна - высота останется вашей, а галочка снимется"));
            tall.Click += delegate { set.FitRows = !set.FitRows; tall.IsChecked = set.FitRows; try { set.Save(); } catch (Exception) { } if (set.FitRows) ScheduleFit(); };
            var light = Item("Светлая схема", () => Scheme(false));
            var dark = Item("Тёмная схема", () => Scheme(true));
            light.ToggleType = dark.ToggleType = MenuItemToggleType.CheckBox;
            view.SubmenuOpened += delegate { light.IsChecked = !set.Dark; dark.IsChecked = set.Dark; };
            var glow = Item("Яркость огоньков", null); GlowItems(glow);
            var compact = Item("Компактный", () => SelectView(true, false));
            var detailed = Item("Подробный", () => SelectView(false, false));
            compact.ToggleType = detailed.ToggleType = MenuItemToggleType.Radio;
            view.SubmenuOpened += delegate { compact.IsChecked = set.Compact; detailed.IsChecked = !set.Compact; };
            view.Items.Add(compact); view.Items.Add(detailed); view.Items.Add(new Separator());
            var byMark = Item("Фильтр по метке", null);
            foreach (DeviceMark? mark in Inventory.MarkOptions())
            {
                var choice = Item(Inventory.MarkLabel(mark), () => { markFilter = mark; Rebuild(); });
                choice.ToggleType = MenuItemToggleType.Radio;
                byMark.Items.Add(choice);
                byMark.SubmenuOpened += delegate { choice.IsChecked = markFilter == mark; };
            }
            view.Items.Add(byMark);
            view.Items.Add(cols); view.Items.Add(Item("Вернуть исходный вид", () => SelectView(set.Compact, true)));
            view.Items.Add(tall); view.Items.Add(new Separator()); view.Items.Add(light); view.Items.Add(dark);
            view.Items.Add(Item("Цвет фона...", PickColor)); view.Items.Add(glow); view.Items.Add(new Separator());
            view.Items.Add(lang);
            var file = Item("Файл", null); file.Items.Add(Item("Экспорт в CSV или HTML...", SaveTable, new KeyGesture(Key.S, KeyModifiers.Control))); file.Items.Add(Item(NetworkReport.Title, SavePdf)); file.Items.Add(new Separator()); FillFile(file); MenuItem icon = Item("Добавить значок в меню программ", ToggleIcon); file.SubmenuOpened += delegate { icon.Header = File.Exists(Entry) ? "Убрать значок из меню программ" : "Добавить значок в меню программ"; }; file.Items.Add(icon); file.Items.Add(new Separator()); file.Items.Add(Item("Выход", Close));
            var go = Item("Сканирование", null); go.Items.Add(Item("Сканировать диапазон", StartScan, new KeyGesture(Key.F5))); go.Items.Add(Item("Диапазон адресов...", EditRange));
            go.Items.Add(Item("Авто", () => FindNet(true)));
            go.Items.Add(Item(Routes.Title, ChooseSubnets)); go.Items.Add(Item("Остановить", StopScan, new KeyGesture(Key.Escape)));
            go.Items.Add(new Separator()); FillScan(go);
            var tools = Item("Инструменты", null); FillTools(tools);
            var dev = Item("Устройство", null); dev.Items.Add(new MenuItem { Header = "" }); dev.SubmenuOpened += (o, e) => { if (e.Source == dev) FillMenu(dev); };
            var help = Item("Справка", null); FillHelp(help);
            foreach (MenuItem m in new[] { file, go, dev, tools, view, help }) menu.Items.Add(m);
        }

        void Paint(Color? preview = null)
        {
            Look.Set(preview.HasValue || set.Dark, preview ?? Look.Parse(set.DarkColor)); PaintCard(); PaintOffer(); FitLights(); homeLink.Foreground = new SolidColorBrush(Look.Link(Look.Panel)); RequestedThemeVariant = Look.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
            why.Foreground = new SolidColorBrush(Look.Warm);
            Background = new SolidColorBrush(Look.Back); Foreground = new SolidColorBrush(Look.Text); top.Background = foot.Background = airPanel.Background = new SolidColorBrush(Look.Panel); warnRow.Background = new SolidColorBrush(Look.NewRow); warnText.Foreground = details.Foreground = moreWarnings.Foreground = new SolidColorBrush(Look.NewText); giver.Foreground = new SolidColorBrush(Look.Muted); tabs.Paint(); ScanLook(); table.InvalidateVisual(); blue.InvalidateVisual(); shots.Repaint();
        }
        const int TabBlue = 3, TabUsb = 4, TabShots = 5;
        void Turn()
        {
            if (tabs.Current >= 2 && set.FitRows && WindowState == WindowState.Normal && Height < 480)
            {
                var screen = Screens.ScreenFromWindow(this);
                if (screen != null)
                {
                    double room = screen.WorkingArea.Height / screen.Scaling - 50;
                    fitAsked = Math.Max(Height, Math.Min(480, room)); fitAt = DateTime.Now;
                    Height = fitAsked;
                    int y = screen.WorkingArea.Bottom - (int)((Height + 50) * screen.Scaling);
                    if (Position.Y > y) Position = new PixelPoint(Position.X, Math.Max(screen.WorkingArea.Y, y));
                }
            }
            bool s = tabs.Current == TabShots, b = tabs.Current == TabBlue, u = tabs.Current == TabUsb; main.IsVisible = !s && !b && !u; usbPanel.IsVisible = u; TurnCard(); shots.IsVisible = s; bluePanel.IsVisible = b; ShareLook(); if (s) shots.Reload(false); else if (u) ShowUsb(); else if (b) { if (!blueDone) ScanBlue(); } else Rebuild(); TurnAir(); }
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
            warnings.Dismiss(warned, hints);
            warnRow.IsVisible = false; tipsOpen = new TipsWindow(this, () => { foreach (string x in warned.Keys.Where(x => !x.StartsWith("ip") && !Warnings.Special(x)).ToArray()) warned.Remove(x); int at = turn, at2 = airTurn; Facts f = Known(); f.Same = () => at == turn && at2 == airTurn; return f; }, hints, l => CountTips(l), AskSwitch); tipsOpen.Closed += delegate { TipsClosed(); }; tipsOpen.Show(this);
        }
        void CompareBaseline() { tabs.Go(TabShots); shots.CompareBaseline(); }
        void CompareScans() { tabs.Go(TabShots); shots.Reload(true); }
        void ScanLook() { scan.Content = scanner == null ? "▶  " + Lang.T("Сканировать") : "■  " + Lang.T("Остановить"); scan.Foreground = new SolidColorBrush(scanner == null ? Look.Play : Look.Stop); }

        void Begin()
        {
            from.Text = set.LastFrom; to.Text = set.LastTo; FindNet(false);
            try { string note; memory.AddRange(Store.LoadMain(out note)); if (note != null) Say(note); Base.Own(memory); } catch (Exception ex) { Say("Список устройств не прочитан:\n" + Store.FileName + "\n\n" + ex.Message); }
            exchange = new LocalUI(memory, Ui, LocalNotice, Rebuild, () => nets.SelectedItem as Adapter);
            exchange.Load();
            SyncBase(); Lamp(); Count(); Watch(); Library.Warm(() => Ui(() => { if (!closing) Lamp(); }));
            netTimer.Tick += delegate { netTimer.Stop(); Look_(); }; wifiTimer.Tick += delegate { Settled(); Fresh(); Look_(); Plugs(); }; wifiTimer.Start(); System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetChanged;
        }
        void End()
        {
            if (waking != null) waking.Cancel();
            exchange?.Dispose();
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetChanged; closing = true; important.Reset(); DropTray(); watchTimer.Stop(); lampBlink.Stop(); blink.Stop(); netTimer.Stop(); wifiTimer.Stop(); paceRun++; pacing = false; if (scanner != null) scanner.Stop(); if (sweeper != null) sweeper.Stop(); Notify.Clear(); set.LastFrom = from.Text ?? ""; set.LastTo = to.Text ?? ""; StoreWidths();
            try { set.Save(); } catch (Exception) { } try { if (memory.Count > 0) Store.SaveMain(memory); } catch (Exception) { }
        }

        readonly DispatcherTimer netTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };      // карта поднимается не сразу
        readonly DispatcherTimer wifiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };      // другой Wi-Fi может выдать те же адреса: имя сети сверяем сами
        int looking;
        // Ядро может отвечать долго: спрашиваем не из потока окна, окно берёт уже готовый ответ
        void Look_(Action then = null) { if (Interlocked.Exchange(ref looking, 1) == 1) return; ThreadPool.QueueUserWorkItem(_ => { List<Adapter> all = null; try { all = Net.Adapters(); } catch (Exception) { } Ui(() => { looking = 0; if (all != null) Moving(all); if (then != null) then(); }); }); }
        void NetChanged(object s, EventArgs e) { LinkWatch.Look(); Ui(() => { netTimer.Stop(); netTimer.Start(); }); }
        /// <summary>Сети, с которой работали, больше нет, а другая есть: переходим в неё.</summary>
        void Moving(List<Adapter> all) { AirMoved(all); var net = nets.SelectedItem as Adapter; if (all.Count == 0 && lastNet != "") { OtherNet(); lastNet = ""; FindNet(false); } else if (all.Count > 0 && (net == null || all.All(x => x.Sign != net.Sign))) FindNet(false); }      // сеть пропала совсем: всё о прежней забыть

        string lastNet = "";      // сеть, которая была выбрана в последний раз
        // Компьютер перешёл в другую сеть: с прежней её не сравниваем, слежение начинается с полного сканирования
        void OtherNet()
        {
            switches = new List<Switch>(); SwitchPorts.Fill(devices, switches, cards);      // свичи были прежней сети, даже если адреса там такие же
            exchange?.NetworkChanged();
            if (shots != null) shots.LeaveNetwork();
            era++; turn++; important.Reset(); KdgNetScanner.Near.Reset(); plan = null; completed = null; scanNet = null; routerNet = "";      // прежний адаптер не наш: роутер проверим при следующем полном сканировании

            DropAir(); paceDue = false; if (pacing) state.Text = "Проверка ping остановлена"; paceRun++; PaceLook(false); pace.IsEnabled = false; if (sweeper != null) sweeper.Stop(); if (scanner != null) scanner.Stop(); clash = new Clash(); scannedOnce = false; if (set.Watch) watchNext = DateTime.Now.AddSeconds(3);      // замер шёл по адресам прежней сети
            foreach (Device d in devices.Union(memory)) { d.Online = d.Checked = d.Expanded = false; d.Check = null; d.DropShares(); }      // в другой сети под этими адресами чужие устройства
            table.Paced = lights.Tinted = false; whole = false; Pulse.Start(true);
            warnings.Rules.Clear(); warned.Clear(); tipsNow = new List<Tip>(); warnRow.IsVisible = false; CountTips(null); Rebuild(); ShowOffer();      // предупреждения были о прежней сети
        }
        volatile int turn;      // растёт только со сменой сети. Имени сети мало: можно уйти в другую и вернуться
        volatile int era; int scanEra;      // растёт с каждым сканированием и сменой сети: ответ, начатый раньше, уже не годится
        Shot completed;
        Shot CurrentShot()
        {
            if (completed == null || dropped || scanner != null || scanNet == null) return null;
            return new Shot(devices.Where(d => scanIps.Contains(d.Ip)), completed.From, completed.To,
                scanNet.Gateway, completed.Asked, completed.Scope) { Network = completed.Network };
        }

        async void ShowRegister()
        {
            var net = nets.SelectedItem as Adapter; if (net == null) { Say(Baseline.NoNet); return; }
            try
            {
                var desk = new RegisterDesk(net, () => dropped || scanner != null ? null : completed, () => memory, () => Recent().ToList(), SaveList);
                await new RegisterWindow(this, desk, () => new Scanner(set) { Plan = plan }, NetGuard, (over, title, labels, values, check) => Fields(title, labels, values, check, null, over)).ShowDialog(this);
            }
            catch (Exception ex) { Say(Lang.T("Ошибка") + "\n" + ex.Message); }
            Rebuild(); RefreshWarnings();
        }

        void ShowIpPlan()
        {
            var net = nets.SelectedItem as Adapter;
            if (net == null) { Say(Baseline.NoNet); return; }
            try
            {
                bool ready = completed != null && !dropped && scanner == null && completed.Network == NetworkData.Id(net);
                var view = new IpPlan(net, devices.Union(memory),
                    ready ? scanIps.AsEnumerable() : Enumerable.Empty<uint>(), warned.Keys);
                new IpPlanWindow(this, view).ShowDialog(this);
            }
            catch (Exception ex) { Say(Lang.T("Ошибка") + "\n" + ex.Message); }
        }

        Adapter scanNet;      // через какую сеть оно идёт: в списке за это время могут выбрать другую
        ScanPlan plan;
        HashSet<uint> scanIps = new HashSet<uint>();      // адреса, которые действительно проверяет полное сканирование
        void FindNet(bool asked)
        {
            List<Adapter> ad = Net.Adapters(); AirMoved(ad); var picked = nets.SelectedItem as Adapter; string f = from.Text, t = to.Text; nets.ItemsSource = ad;
            if (ad.Count == 0) { KdgNetScanner.Near.Reset(); routerNet = ""; RefreshWarnings(); state.Text = "Сеть не найдена: подключите кабель или Wi-Fi, адреса подставятся сами"; return; }
            uint a, b; Adapter hand = !asked && Net.TryParse(f, out a) && Net.TryParse(t, out b) ? ad.Where(x => x.Contains(a) && x.Contains(b)).OrderByDescending(x => picked != null && x.Id == picked.Id).FirstOrDefault() : null;      // адреса подходят двум картам - остаёмся на выбранной
            nets.SelectedItem = hand ?? ad[0]; Use(hand ?? ad[0]); if (hand != null) { from.Text = f; to.Text = t; }
            state.Text = "Ваша сеть определена: " + (hand ?? ad[0]).Name + ", " + from.Text + " - " + to.Text;
        }
        void Use(Adapter a)
        {
            if (a == null) return; if (lastNet != "" && lastNet != a.Sign) OtherNet();
            else if (lastNet == "" && exchange != null) exchange.NetworkChanged();
            lastNet = Net.Chosen = a.Sign;      // неважно, сменилась сеть сама или её выбрал человек
            string[] bounds = ViewLayout.Range(a);
            from.Text = bounds[0]; to.Text = bounds[1];
            if (warned.Remove(Warnings.Offline)) RefreshWarnings();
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
        void ScanQuiet() { uint a, b; if (Net.Adapters().Count == 0) return; if (Net.TryParse(from.Text, out a) && Net.TryParse(to.Text, out b) && b >= a && b - a <= 4095) ScanRange(a, b, true); }
        void ScanRange(uint a, uint b, bool quiet, List<Subnet> chosen = null)
        {
            if (scanner != null) return; quietRange = quiet || autoNext; autoNext = false; var net = nets.SelectedItem as Adapter;
            var ips = new List<uint>(); List<Adapter> mine = Net.Adapters(); if (net != null && net.Contains(a) && net.Contains(b)) mine = new List<Adapter> { net }; scanNet = net;      // у другой карты маска может быть иной, и служебные адреса тоже
            for (uint i = 0; i <= b - a; i++) if (!mine.Any(x => x.Service(a + i))) ips.Add(a + i);
            if (ips.Count == 0) { if (!quiet) Say("Это служебный адрес сети, устройств на нём не бывает"); return; }
            if (scanFrom != ips[0] || scanTo != ips[ips.Count - 1]) scannedOnce = false;      // эти адреса целиком ещё не смотрели
            scanFrom = ips[0]; scanTo = ips[ips.Count - 1];
            plan = ScanPlan.ForRange(ips, net, Net.Adapters(), chosen, set);
            completed = null;
            if (warned.Remove(Warnings.Base)) { CountTips(null); ShowWarning(); }
            foreach (Device d in devices) d.ScanServices = null;
            scanIps = new HashSet<uint>(ips);
            foreach (Device d in devices.Where(x => scanIps.Contains(x.Ip))) plan.Mark(d, scanNet); foreach (Device d in devices.Where(x => !scanIps.Contains(x.Ip))) d.Online = d.Checked = false;      // в памяти остаются, но в сети ли они, уже не знаем
            devices.RemoveAll(d => !scanIps.Contains(d.Ip)); foreach (Device d in devices) d.IsNew = false; Run(ips, null);
        }
        /// <summary>only - проверяем только эти адреса, остальные устройства не трогаем; null - весь диапазон.</summary>
        void Run(List<uint> ips, List<uint> only)
        {
            scanEra = ++era; if (!watchRun) KdgNetScanner.Near.Open(); CheckRouter(scanNet, only == null); if (sweeper != null) sweeper.Stop(); late.Clear(); if (only == null) { whole = dropped = false; ScanBlue(); ShowUsb(); } part = only; paceRun++; PaceLook(false); pace.IsEnabled = false; growing = only == null; if (growing) fitRows = 0; if (only == null) foreach (Device d in devices) { d.PathRate = 0; d.PaceFailed = false; }
            if (!watchRun) { if (only == null) exchange.ClearScan(); else exchange.ClearScan(new HashSet<uint>(only)); }
            seen.Clear(); local = Net.Adapters(); Kind.Refresh();
            var sc = new Scanner(set) { Plan = plan, Deep = deepNext }; deepNext = false; sc.Found += r => Ui(() => Found(sc, r)); sc.Detailed += r => Ui(() => Told(sc, r)); sc.Finished += s => Ui(() => Done(sc, s)); scanner = sc;
            ScanLook(); bar.Value = 0; left.Text = "0%"; work.IsVisible = true; time.Restart(); timer.Start(); if (only == null) table.Paced = lights.Tinted = false; sc.Start(ips, only == null); Rebuild();
        }
        static void Ui(Action a) { Dispatcher.UIThread.Post(a); }

        List<Adapter> local = new List<Adapter>();      // сети этого ПК на время сканирования
        /// <summary>Проверяется ли этот адрес сейчас. О непроверенном нельзя сказать, что он молчит.</summary>
        bool Asked(uint ip) { return part == null ? scanIps.Contains(ip) : watchRun ? swept.Contains(ip) : part.Contains(ip); }

        void Found(Scanner sc, HostResult r)
        {
            if (sc != scanner || scanEra != era) return; seen.Add(r.Ip);      // era другая: компьютер уже в другой сети
            Device d = devices.FirstOrDefault(x => x.Ip == r.Ip && x.Mac == r.Mac)
                ?? devices.FirstOrDefault(x => x.Ip == r.Ip && x.Mac == "" && !Inventory.HasRecord(x)
                    && !memory.Any(y => y.Mac == r.Mac && Inventory.HasRecord(y)))
                // MAC не виден за роутером: там под тем же адресом может быть другое устройство. В своей сети это оно же
                ?? (r.Mac == "" && sc.Plan != null && sc.Plan.Route(r.Ip) != null
                    ? devices.Where(x => x.Remote && x.Ip == r.Ip && !Inventory.HasRecord(x)).OrderByDescending(x => x.LastSeen).FirstOrDefault() : null)
                ?? (r.Mac == "" && local.Any(a => a.Contains(r.Ip)) ? devices.FirstOrDefault(x => x.Ip == r.Ip) : null);
            // Прежний адрес ещё проверяется - решим в конце сканирования (Moved). Тихий обход к этому времени уже закончен
            // Этот адрес с этим MAC уже записан: берём его запись, а не переселяем сюда другой адрес той же карты
            if (d == null && r.Mac != "" && !memory.Any(x => x.Ip == r.Ip && x.Mac == r.Mac)) { Device moved = devices.FirstOrDefault(x => x.Mac == r.Mac && !seen.Contains(x.Ip) && (Asked(x.Ip) ? watchRun : !x.Online)); if (moved != null) { KdgNetScanner.Names.Move(moved, r.Ip); moved.DropShares(); d = moved; } }
            if (d == null)
            {
                // Прежний адрес ещё проверяется - запись о нём не трогаем, он может ответить позже (Moved)
                Device old = memory.Where(x => !devices.Contains(x) && (r.Mac != "" ? x.Mac == r.Mac && (x.Ip == r.Ip || !seen.Contains(x.Ip) && (part == null && !Asked(x.Ip) || watchRun)) : x.Mac == "" && x.Ip == r.Ip)).OrderByDescending(x => x.Ip == r.Ip).FirstOrDefault();
                if (old != null) { d = old; KdgNetScanner.Names.Move(d, r.Ip); Forget(d, r.Mac != ""); }      // в late не идёт: запись уже своя, сливать её с другим адресом той же карты нельзя
                else
                {
                    Device twin = r.Mac == "" ? null : memory.FirstOrDefault(x => x.Mac == r.Mac); d = new Device { Ip = r.Ip, Fresh = twin == null, FirstSeen = twin == null ? DateTime.Now : twin.FirstSeen }; memory.Add(d);
                    if (twin != null) { late.Add(d); Inventory.Copy(d, twin); d.CustomName = twin.CustomName; d.Comment = twin.Comment; d.What = twin.What; d.Brand = twin.Brand; d.Model = twin.Model; d.Not = twin.Not; d.Shared = twin.Shared; }
                }
                devices.Add(d);
            }
            foreach (Device o in devices) if (o != d && o.Ip == r.Ip) o.Online = false;
            if (sc.Plan != null) sc.Plan.Mark(d, scanNet);
            if (r.Mac != "" || d.Remote && part == null) d.Mac = r.Mac;
            if (r.Mac != "") exchange.Seen(d);
            See(d); d.Ping = r.Ping; if (!memory.Contains(d)) memory.Add(d); if (!d.Remote && r.Mac != "") CheckClash(r.Ip, r.Mac); Rebuild();
        }
        readonly HashSet<Device> late = new HashSet<Device>();      // новые адреса уже известных устройств
        // Прежний адрес так и не ответил: это не второй адрес, а переезд. Две строки сливаются в одну
        void Moved()
        {
            foreach (Device n in late)
            {
                Device old = devices.Union(memory).FirstOrDefault(x => x != n && x.Mac == n.Mac && !late.Contains(x) && !seen.Contains(x.Ip) && Asked(x.Ip)); if (old == null) continue;
                if (!memory.Contains(n) || !Inventory.UserData(old).SequenceEqual(Inventory.UserData(n))) continue;      // 1.38.1: введённое человеком в строках разное - не сливаем, прежняя строка остаётся (лишняя строка вместо потери); новую строку удалили во время скана - ничего не сливаем
                Store.Follow(n, old); devices.Remove(old); memory.Remove(old);
            }
        }
        // same - это точно то же устройство (совпал MAC): то, что оно о себе рассказало, помним
        static void Forget(Device d, bool same)
        {
            d.Check = null;
            if (!same) { d.Opened.Clear(); d.Probed = DateTime.MinValue; d.SetSays("", "", "", "", DateTime.MinValue); d.TableExact = d.ProbeOwn = false; d.ProbeCodes = new List<string>(); d.TableFrom = new List<string[]>(); d.HostName = d.SaysTable = d.SwitchDescription = d.Web = d.Dhcp = d.BlueName = d.BlueGuess = ""; d.Services = new HashSet<string>(); d.Ports = new List<int>(); d.TvPorts = new List<int>(); d.Odd = new List<int>(); d.Ttl = 0; }
            d.PaceFailed = false; d.DropShares(); d.Lag = new double[0]; d.Expanded = d.AppleHint = d.WsdPc = false; d.Ping = -1;
        }

        void Told(Scanner sc, HostResult r)
        {
            if (sc != scanner || scanEra != era || !r.Detailed) return; Device d = devices.FirstOrDefault(x => x.Ip == r.Ip && x.Online); if (d == null) return; Apply(d, r); Rebuild();
        }
        static void Apply(Device d, HostResult r)
        {
            d.PaceFailed = false; d.Probed = DateTime.Now;
            r.Check.Apply(d, r);
            d.ScanServices = r.Browsed ? r.Services : null;
            d.Ping = r.Ping; d.Lag = r.Lag; d.Ports = r.Ports; PortHistory.Record(d, d.Ports, d.Probed); d.AppleHint = r.AppleHint; d.WsdPc = r.WsdPc; d.TvPorts = r.TvPorts; KdgNetScanner.Scanner.Refute(d, r); bool clashNow = false; { var got = new Device { Says = r.Says, SaysModel = r.SaysModel, SaysFrom = r.SaysFrom, SaysAlso = r.SaysAlso, SaysAt = DateTime.UtcNow }; if (got.SaysRank == 0) { if (d.SaysRank == 0 && r.Says != "") d.SetSays(r.Says, "", "", "", d.SaysAt); else if (d.SaysRank == 2 && r.Detailed) { System.Text.RegularExpressions.Match was = System.Text.RegularExpressions.Regex.Match(d.OwnSays, @"\(([^)]+)\)$"); string also = Evidence.Others(r.Models, d.OwnModel, "", was.Success ? was.Groups[1].Value : "");      /* марка тоже: Sony ABC123 и Samsung ABC123 - спор (Джон 195 E5) */ if (also != "") { d.SetSays("", "", "", also, DateTime.UtcNow); clashNow = true; } } }      /* прежняя модель и новая точная из этого прохода (таблица) - спор (Джон 194 E3) */ else if (d.OlderSays(got)) d.TakeSays(got); }      /* 1.39 A3: спор отменяет и прежнюю модель, одно имя спор не снимает */ if (r.Detailed) { d.SaysTable = r.SaysTable; d.TableFrom = r.TableModels; d.TableExact = r.TableExact; d.ProbeOwn = r.SaysModel != "" || r.SaysAlso != "" || clashNow;      /* и спор, созданный этим опросом со старой моделью (Джон 213) */ d.ProbeCodes = r.Models.All.Select(x => x.Value).Distinct().ToList(); }      /* 1.39: ответ с одним именем не стирает прежнюю модель */ if (r.Web != "") d.Web = r.Web; if (r.Services.Count > 0) d.Services = r.Services;
            if (r.Ttl > 0) d.Ttl = r.Ttl; if (r.Odd != null) d.Odd = r.Odd; if (!d.Ports.Contains(445)) d.DropShares(); else if (d.Shares.Count == 0 && d.ShareNote == "") d.ShareNote = Device.Unread; KdgNetScanner.Names.Take(d, r.HostName);
        }

        // ---------- 1.39 этап C: молчащие устройства (как в Windows) ----------
        string silentSign = ""; List<Device> silentAsked = new List<Device>(); bool deepNext, quietRange, autoNext;
        async void AskSilent(bool stopped, bool watched, bool range, bool again)
        {
            asksOpen++;
            try
            {
                List<Device> asked = silentAsked; silentAsked = new List<Device>();
                if (stopped || scanEra != era) return;
                int at = era; Func<bool> fresh = () => at == era && scanner == null;
                if (again)
                {
                    List<Device> still = asked.Where(d => devices.Contains(d) && Quiet.Is(d)).OrderBy(d => d.Ip).ToList();
                    if (still.Count == 0) return;
                    if (still.Count == 1) { if (await Ask.Box(this, App.Title, Ask.Words(Quiet.Still(1)), "Подсказать", "Не сейчас", null)) { if (!fresh() || !devices.Contains(still[0]) || !Quiet.Is(still[0])) silentSign = "";      /* согласие не состоялось: устройство ушло или назвалось - предложение можно повторить (Джон 228 Р1) */ else await Answer(this, still[0]); } return; }
                    await Ask.Say(this, Quiet.Still(still.Count) + "\n\n" + string.Join(", ", still.Select(d => d.IpText))); return;
                }
                if (!range || watched || quietRange) return;      // наблюдение сканирует раз в 5 минут: окно только после скана, запущенного человеком
                List<Device> l = Quiet.Of(devices); string sign = (scanNet == null ? "" : scanNet.Sign) + "|" + Quiet.Sign(l);
                if (l.Count == 0 || sign == silentSign) return;      // тот же набор в той же сети второй раз не показываем
                silentSign = sign;
                if (!await Ask.Box(this, App.Title, Ask.Words(Quiet.Text(l)), "Проверить ещё раз", "Закрыть", null)) return;
                if (!fresh()) { silentSign = ""; return; }
                l = l.Where(d => devices.Contains(d) && Quiet.Is(d)).ToList(); if (l.Count == 0) { silentSign = ""; return; }      // все ушли, пока окно было открыто: подпись не держим (Джон 228 Р1)
                silentAsked = l; deepNext = true; var ips = l.Select(d => d.Ip).Distinct().ToList();
                Run(ips, ips);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }      // async void: исключение не должно уронить программу
            finally { asksOpen--; PaceSoon(); }
        }
        bool paceDue; string paceSaid = ""; int asksOpen;
        /// <summary>Замер после сканирования начинается, когда закрыты окна с вопросами: иначе они закрывают таблицу и замера не видно (Тим 29.12.2026). Выбрали "Проверить ещё раз" - после этой проверки.</summary>
        void PaceSoon()
        {
            if (!paceDue || asksOpen > 0 || scanner != null || closing) return;
            paceDue = false; Measure(true, paceSaid);
        }

        void Done(Scanner sc, bool stopped)
        {
            if (sc != scanner) return; bool watched = watchRun, range = part == null, again = sc.Deep; bool other = scanEra != era; if (other) stopped = true; if (sc.Plan != null) sc.Plan.ForgetNeighbors();
            scanner = null; timer.Stop();      // other: сеть сменилась, результат относится к прежней
            ScanLook(); work.IsVisible = false; if (set.Chime && !stopped && part == null) Chime();
            if (part == null) whole = !stopped && !dropped && scanNet != null && scanFrom <= scanNet.First && scanTo >= scanNet.Last &&
                scanNet.Last - scanNet.First < 4096 && Enumerable.Range(0, (int)(scanNet.Last - scanNet.First) + 1).All(i => scanIps.Contains(scanNet.First + (uint)i));
            if (!stopped) Moved(); late.Clear();
            if (!stopped) foreach (Device d in devices) if (!seen.Contains(d.Ip) && (part ?? (ICollection<uint>)scanIps).Contains(d.Ip)) { d.Online = false; d.Checked = true; }
            List<Device> fresh = devices.Where(x => x.Fresh).ToList(); bool home = devices.Count(x => x.Online && !x.Fresh) >= fresh.Count; foreach (Device x in fresh) { x.IsNew = home; x.Fresh = false; }
            string kept = "";
            if (blueOk) { Bt.Twins(lastBlue, devices); BlueRows(); } SaveList();
            if (!stopped && part == null) try { Adapter a = scanNet; var now = new Shot(devices.Where(d => seen.Contains(d.Ip) && scanIps.Contains(d.Ip)), scanFrom, scanTo, a != null && a.HasGateway ? a.Gateway : 0, sc.Ports, plan.Scope) { Network = NetworkData.Id(a) };
                completed = now;
                if (now.Items.Count > 0) { now.Save(); CompareCount(now); kept = ". Снимок сохранён"; if (tabs.Current == TabShots) shots.Reload(true); } } catch (UnauthorizedAccessException) { kept = ". Снимок НЕ сохранён: в папку программы нельзя писать"; } catch (IOException) { kept = ". Снимок НЕ сохранён: диск заполнен или недоступен"; }
            if (!stopped) RefreshWarnings();
            Rebuild(); if (KdgNetScanner.Near.Close(stopped)) CheckRouter(scanNet, false);      // итоговая проверка роутера отметит устройства прохода и спросит сервер
            int nw = devices.Count(x => x.IsNew && x.Online);
            state.Text = (stopped ? "Остановлено. " : "Готово " + Dates.Time(DateTime.Now) + ". ") + "Не в сети: " + devices.Count(x => !x.Online && x.Checked) + (nw > 0 ? ", новых: " + nw : "") + kept; string said = state.Text; growing = false; if (!stopped && part == null) { if (whole) { set.KeepRows(scanNet.Sign, devices.Count(x => x.Online)); try { set.Save(); } catch (Exception) { } } if (set.PaceAfter) paceDue = true; else Measure(false); int at = era; ReadSwitches(() => { if (at == era) QuickTips(); }); } AfterScan(fresh, home, stopped); if (other && set.Watch) watchNext = DateTime.Now.AddSeconds(3); if (part == null) AskGiver(); pace.IsEnabled = Pace.Where(devices) != null; Settled(); if (stopped) paceDue = false; paceSaid = said; AskSilent(stopped, watched, range, again);
        }

        /// <summary>Высота окна по числу строк (Тим 20.12.2026): у кого 3-5 устройств, тому окно на весь экран не нужно. Под списком одна пустая строка; найдено больше - окно растёт вниз, но не за край экрана.</summary>
        bool growing, fitting; int fitRows; double fitAsked; DateTime fitAt; MenuItem tall;      // growing: идёт полное сканирование, окно может вырасти под новые строки
        bool fitPending;
        void ScheduleFit()
        {
            if (!set.FitRows || fitPending || tabs.Current != 0) return;
            fitPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                fitPending = false;
                if (closing || !IsVisible || tabs.Current != 0) return;
                int n = devices.Where(d => online.IsChecked != true || d.Online).Sum(d => 1 + (d.Expanded ? d.Shares.Count : 0));
                Fit(n, !growing, false);
            }, DispatcherPriority.Background);
        }
        void Fit(int rows, bool start, bool center = true)
        {
            if (tabs.Current != 0 || !set.FitRows || rows <= 0 || WindowState != WindowState.Normal || !IsVisible || Bounds.Height < 1) return;
            if (!start && rows <= fitRows) return; fitRows = rows;      // растём только от новых строк, не от сортировки и фильтра
            double chrome = Bounds.Height - table.Bounds.Height, want = chrome + 28 + (rows + 1) * 22 + 2 - (work.IsVisible ? work.Bounds.Height : 0);      // шапка таблицы 28, строка 22; полоса прокрутки уже в chrome
            Avalonia.Platform.Screen sc = Screens.ScreenFromWindow(this) ?? Screens.Primary; if (sc == null) return;
            double k = sc.Scaling, frame = FrameSize.HasValue ? Math.Max(0, FrameSize.Value.Height - ClientSize.Height) : 30;      // заголовок и рамка оболочки
            if (cardBox.IsVisible) want = Math.Max(want, 380);
            double room = start ? sc.WorkingArea.Height / k - frame - 16 : (sc.WorkingArea.Bottom - Position.Y) / k - frame - 8;      // растёт только вниз, до края экрана
            want = Math.Max(MinHeight, Math.Min(room, want)); if ((!start && want <= Height) || Math.Abs(Height - want) < 1) return;
            fitting = true; Height = want; fitAsked = want; fitAt = DateTime.Now; fitting = false;      // ответы оболочки X11 приходят позже: 2 с их не считаем ручными
            if (start)
            {
                int bottom = sc.WorkingArea.Bottom - (int)((want + frame) * k) - 8;
                int y = center ? (sc.WorkingArea.Y + bottom) / 2 : Math.Min(Position.Y, bottom);
                if (y != Position.Y) Position = new PixelPoint(Position.X, Math.Max(sc.WorkingArea.Y, y));
            }
        }

        void PaceLook(bool on) { pacing = on; if (on) { lights.Tinted = true; table.Paced = false; } Relight(); pace.Content = on ? Pace.Halt : Pace.Go; if (paceItem != null) paceItem.Header = pace.Content; table.InvalidateVisual(); }
        void PaceClick() { if (pacing) { paceRun++; PaceLook(false); state.Text = "Проверка ping остановлена"; } else Measure(true); }
        /// <summary>Скорость своей карты узнаём всегда, это бесплатно; до устройств - по кнопке или если человек попросил в меню. По очереди, чтобы замеры не мешали друг другу.</summary>
        void Measure(bool all, string before = "")
        {
            if (all) paceDue = false; int run = ++paceRun, done = 0, good = 0; Adapter a = Pace.Where(devices); if (a == null) { if (all) { pace.IsEnabled = false; if (before == "") state.Text = Pace.Nothing; } return; }
            int by = 0; List<Device> l = all ? devices.Where(d => !d.Remote && d.Online && d.Ip != a.Ip && a.Contains(d.Ip)).OrderBy(d => d.Ip).ToList() : new List<Device>(); if (l.Count > 0) { foreach (Device d in devices) { d.PathRate = 0; d.PaceFailed = false; } FillPorts(); by = Pulse.Wait(devices.Where(d => d.Online).Select(d => d.Ip)); PaceLook(true); state.Text = Pace.Progress(0, l.Count); }
            new Thread(() =>
            {
                try
                {
                    bool air; List<Nic> now = Advice.Cards(); long mine = Pace.Mine(a.Ip, out air); Func<bool> stop = () => run != paceRun; Ui(() => { if (run != paceRun) return; cards = now; FillPorts(); });
                    foreach (Device x in l) { Device d = x; double v; if (stop()) return; Pulse.Turn(d.Ip, by); try { v = Pace.Measure(d.Ip, stop); } finally { Pulse.Done(d.Ip, by); } if (stop()) return; Ui(() => { if (run != paceRun) return; d.PathWifi = air; d.PathRate = Pace.Limited(v, mine); d.PaceFailed = d.PathRate <= 0; if (!d.PaceFailed) good++; FillPorts(); state.Text = ++done < l.Count ? Pace.Progress(done, l.Count) : (before == "" ? "" : before + ". ") + Pace.Sum(good, done); }); }
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                finally { Ui(() => { if (run == paceRun) { if (l.Count > 0) table.Paced = true; PaceLook(false); } }); }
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
        DeviceMark? markFilter;
        void Count()
        {
            if (markFilter.HasValue)
            {
                count.Text = Lang.T(Inventory.MarkLabel(markFilter)) + " - " + table.Rows.Count(d => d is not Folder);
                return;
            }
            count.Text = scanner == null && devices.Count > 0 && !devices.Any(d => d.Checked) ? "Устройств в списке: " + devices.Count : "Найдено устройств: " + (scanner != null ? seen.Count : devices.Count(d => d.Online)); }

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
            Base.Own(memory); if (Base.Stale) { Base.Stale = false; SyncBase(); return; }      // 1.39 A3: снимок своей базы и споров - после любого изменения списка
            Relight(); Kind.Era++;
            bool subnet = devices.Any(d => d.Remote);
            bool place = Story.HasPlace(devices);
            if (table.SubShown != subnet || table.PlaceShown != place)
            {
                table.SubShown = subnet;
                table.PlaceShown = place;
                FitColumns();
            }
            if (set.Compact && !place && table.SortCol == 12) { table.SortCol = 0; table.SortDown = false; }
            if (!table.SubShown && table.SortCol == Table.SubCol) { table.SortCol = 0; table.SortDown = false; }
            string f = (filter.Text ?? "").Trim();
            List<Device> view = devices.Where(d => Inventory.Matches(d, markFilter) && (online.IsChecked != true || d.Online) && (tabs.Current == 0 || tabs.Current >= TabBlue || Tab(d) == tabs.Current) && (f == "" || d.RemoteNet.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || Macs.Like(d.Mac, f) || Enumerable.Range(0, Table.Names.Length).Any(c => Table.Cell(d, c).IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0))).ToList();
            view.Sort(Compare); table.Show(WithFolders(view)); ScheduleFit(); RefreshCard(); Count(); List<Device> on = devices.Where(d => online.IsChecked != true || d.Online).ToList(); tabs.Counts(on.Count, on.Count(d => Tab(d) == 1), on.Count(d => Tab(d) == 2));
        }

        void ShowMemory() { if (scanner != null) return; List<Device> add = memory.Where(d => !devices.Contains(d) && d.Ip != 0).ToList(); Kind.Refresh(); devices.AddRange(add); Rebuild(); state.Text = "Добавлено запомненных устройств: " + add.Count; }
        async void Copy(Func<Device, string> what) { string s = string.Join("\n", table.Rows.Where(table.Picked.Contains).Select(what).Where(x => x != "").Distinct()); if (s != "" && Clipboard != null) await Clipboard.SetTextAsync(s); }
        CancellationTokenSource waking;
        async void StartWake(WakeCheck check)
        {
            if (waking != null) waking.Cancel();
            using (var run = new CancellationTokenSource())
            {
                waking = run;
                await check.Run(text =>
                {
                    if (waking == run) state.Text = text;
                }, run.Token);
                if (waking == run) waking = null;
            }
        }

        void Wake() { StartWake(new WakeCheck(Chosen())); }

        void EditName() { if (table.Picked.Count == 1) Edit(this, Own(table.Picked.First())); }
        async void Edit(Window on, Device d)
        {
            var name = new TextBox { Text = d.CustomName }; var place = new TextBox { Text = d.Place }; var note = new TextBox { Text = d.Comment };
            if (await Box(on, d.IpText + (d.HostName == "" ? "" : "  " + d.HostName), new StackPanel { Spacing = 4, Width = 380, Children = { Word("Моё название"), name, Word("Место (этаж, комната):"), place, Faint(Inventory.PlaceHint), Word("Комментарий"), note, About(new[] { d }) } }, true, name))
            { if (!memory.Contains(d) && !memory.Any(x => d.Mac != "" && x.Mac == d.Mac)) memory.Add(d);      // с карты портов: сканирование его ещё не видело
              string[] was = { d.CustomName.Trim(), d.Place.Trim(), d.Comment.Trim() }, v = { (name.Text ?? "").Trim(), (place.Text ?? "").Trim(), (note.Text ?? "").Trim() };
              foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac)) { bool me = x == d; if (v[0] != was[0] && (me || Inventory.Follows(x.CustomName, was[0]))) x.CustomName = v[0]; if (v[1] != was[1] && (me || Inventory.Follows(x.Place, was[1]))) x.Place = v[1]; if (v[2] != was[2] && (me || Inventory.Follows(x.Comment, was[2]))) x.Comment = v[2]; }      /* только изменённые поля (Джон 1388 C15) */ SaveList(); Rebuild(); if (map != null) map.Fresh(); }
        }
        async void Say(string s) { await Ask.Say(this, s); }
        System.Threading.Tasks.Task<bool> Box(Window on, string title, Control inside, bool ask, Control first) { return Ask.Box(on, title, inside, ask ? "Сохранить" : "OK", ask ? "Отмена" : null, first); }
    }

    /// <summary>Окна с сообщением и вопросом.</summary>
    static class Ask
    {
        internal static Control Words(string s)
        {
            var text = new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, MaxWidth = 480 };
            return s.Length < 450 ? text : new ScrollViewer { Width = 510, MaxHeight = 520, Content = text };
        }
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
        public Func<int, Color> Custom;
        public Action<int, string, Border> Customize;
        public ToggleButtonRow(params string[] n)
        {
            names = n; b = new Border[n.Length]; t = new TextBlock[n.Length]; Orientation = Orientation.Horizontal; Spacing = 2; Margin = new Thickness(10, 2, 0, 0);
            for (int i = 0; i < n.Length; i++)
            {
                int k = i; t[i] = new TextBlock { Text = n[i], FontWeight = FontWeight.Bold }; b[i] = new Border { Child = t[i], CornerRadius = new CornerRadius(9, 9, 0, 0), Padding = new Thickness(18, 5), BorderThickness = new Thickness(1, 1, 1, 0), VerticalAlignment = VerticalAlignment.Bottom };
                b[i].PointerPressed += (s, e) =>
                {
                    if (Customize != null && e.GetCurrentPoint(b[k]).Properties.IsRightButtonPressed) Customize(k, names[k], b[k]);
                    else Go(k);
                }; Children.Add(b[i]);
            }
        }
        public void Go(int k) { Current = k; Paint(); if (Changed != null) Changed(); }
        public void Counts(params int[] c) { for (int i = 0; i < c.Length; i++) t[i].Text = names[i] + " (" + c[i] + ")"; }
        public void Count(int i, int n) { t[i].Text = n < 0 ? names[i] : names[i] + " (" + n + ")"; }
        public void Paint() { for (int i = 0; i < b.Length; i++) { Color own = Custom?.Invoke(i) ?? Own(names[i], i), c = i == Current ? own : Look.Mix(own, Look.Panel, 0.45); b[i].Background = new SolidColorBrush(c); b[i].BorderBrush = new SolidColorBrush(Look.Mix(own, Look.Text, 0.4)); t[i].Foreground = new SolidColorBrush(Look.Best(c)); } }
    }
}
