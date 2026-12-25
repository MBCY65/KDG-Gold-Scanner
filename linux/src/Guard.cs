// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Слежение за сетью, предупреждения над таблицей, счётчик советов и "кто раздаёт адреса" для Linux. Журнал и правила - в общем Watch.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tmds.DBus.Protocol;

namespace KdgNetScanner
{
    /// <summary>Уведомление рабочего стола: сначала сами, а если не вышло, через notify-send.</summary>
    static partial class Notify
    {
        static readonly List<Process> live = new List<Process>();
        static volatile bool closing;
        static string Plain(string s) { return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"); }      // в тексте уведомления разрешена разметка, а имя устройства придумал чужой человек

        /// <summary>said - что нажали: "default" (само уведомление), "mute", "quiet". Вызывается не из потока окна.</summary>
        public static void Pop(string title, string text, string icon, Action<string> said)
        {
            if (closing) return;
            new Thread(() =>
            {
                try { if (!Bus(title, text, icon, said) && !Send(title, text, icon, true, said)) Send(title, text, icon, false, said); }
                catch (Exception ex) { Debug.WriteLine(ex); }
            }) { IsBackground = true, Name = "notify" }.Start();
        }
        const string To = "org.freedesktop.Notifications", At = "/org/freedesktop/Notifications";
        static DBusConnection bus; static bool keys; static readonly object gate = new object(); static readonly Dictionary<uint, Action<string>> wait = new Dictionary<uint, Action<string>>();
        static T Get<T>(Task<T> t) { if (!t.Wait(5000)) throw new TimeoutException(); return t.Result; }
        static MessageBuffer Can(DBusConnection c) { using (MessageWriter w = c.GetMessageWriter()) { w.WriteMethodCallHeader(To, At, To, "GetCapabilities"); return w.CreateMessage(); } }
        static MessageBuffer Show(DBusConnection c, string title, string text, string icon, bool silent)
        {
            MessageWriter w = c.GetMessageWriter(); w.WriteMethodCallHeader(To, At, To, "Notify", "susssasa{sv}i");
            w.WriteString(App.Title); w.WriteUInt32(0); w.WriteString(icon); w.WriteString(title); w.WriteString(Plain(text));
            w.WriteArray(keys && !silent ? new[] { "default", Lang.T("Открыть"), "mute", Lang.T("Не показывать такие"), "quiet", Lang.T("Никакие не показывать") } : new string[0]);
            var hints = new Dictionary<string, VariantValue>();
            if (silent) hints["suppress-sound"] = true;
            w.WriteDictionary(hints); w.WriteInt32(-1);
            MessageBuffer b = w.CreateMessage(); w.Dispose(); return b;
        }
        /// <summary>Рабочий стол сообщает о щелчке только тому, кто показал уведомление, поэтому держим одно соединение. Через notify-send в Ubuntu 26.04 щелчок не работает: защита системы не даёт ей узнать, есть ли у рабочего стола кнопки. false - не вышло.</summary>
        static bool Bus(string title, string text, string icon, Action<string> said)
        {
            lock (gate)
                try
                {
                    if (closing) return true;
                    if (bus == null)
                    {
                        if (string.IsNullOrEmpty(DBusAddress.Session)) return false; var c = new DBusConnection(DBusAddress.Session);
                        try
                        {
                            if (!c.ConnectAsync().AsTask().Wait(5000)) throw new TimeoutException(); keys = Get(c.CallMethodAsync(Can(c), (Message m, object o) => m.GetBodyReader().ReadArrayOfString(), null)).Contains("actions");
                            Get(c.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Interface = To, Path = At, Member = "ActionInvoked" }, (Message m, object o) => { Reader r = m.GetBodyReader(); return new KeyValuePair<uint, string>(r.ReadUInt32(), r.ReadString()); }, (Exception e, KeyValuePair<uint, string> v, object a, object b) => { if (e == null) Told(v.Key, v.Value); }, ObserverFlags.None, null, null, false).AsTask());
                            Get(c.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Interface = To, Path = At, Member = "NotificationClosed" }, (Message m, object o) => m.GetBodyReader().ReadUInt32(), (Exception e, uint v, object a, object b) => { if (e == null) Told(v, ""); }, ObserverFlags.None, null, null, false).AsTask());
                            bus = c;
                        }
                        catch { c.Dispose(); throw; }
                    }
                    if (closing) return true;
                    uint id = Get(bus.CallMethodAsync(Show(bus, title, text, icon, said == null), (Message m, object o) => m.GetBodyReader().ReadUInt32(), null));
                    if (keys && said != null) lock (wait) if (!closing) wait[id] = said;
                    return true;
                }
                catch (Exception ex) { Debug.WriteLine(ex); Disconnect(); return false; }
        }
        // Только под gate, в том числе при ошибке вызова.
        static void Disconnect()
        {
            var c = bus; bus = null;
            lock (wait) wait.Clear();
            try { c?.Dispose(); } catch (Exception ex) { Debug.WriteLine(ex); }
        }
        static void Told(uint id, string key)
        {
            Action<string> a; lock (wait) if (!wait.Remove(id, out a)) return;
            if (key != "") ThreadPool.QueueUserWorkItem(x => { if (!closing) a(key); });
        }
        static bool Send(string title, string text, string icon, bool keys, Action<string> said)
        {
            if (closing) return true;
            string tool; try { tool = Tool.Find("notify-send"); } catch (System.ComponentModel.Win32Exception) { return true; }      // без неё уведомлений нет, остальное работает
            var i = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string a in new[] { "-a", App.Title, "-i", icon }) i.ArgumentList.Add(a);
            if (said == null) { keys = false; i.ArgumentList.Add("--hint=boolean:suppress-sound:true"); }
            if (keys) foreach (string a in new[] { "-A", "default=" + Lang.T("Открыть"), "-A", "mute=" + Lang.T("Не показывать такие"), "-A", "quiet=" + Lang.T("Никакие не показывать") }) i.ArgumentList.Add(a);
            i.ArgumentList.Add("--"); i.ArgumentList.Add(title); i.ArgumentList.Add(Plain(text));
            try { return Run(i, keys, said, 60000); }
            catch (System.ComponentModel.Win32Exception) { return true; }
        }
        static bool Run(ProcessStartInfo i, bool keys, Action<string> said, int timeout)
        {
            Process p;
            lock (live)
            {
                if (closing) return true;
                p = Process.Start(i);
                live.Add(p); if (live.Count > 5) Kill(live[0]);
            }
            using (p)
            {
                try
                {
                    p.ErrorDataReceived += delegate { }; p.BeginErrorReadLine();
                    var output = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(timeout) || !output.Wait(1000)) return true;
                    string s = output.Result.Trim();
                    if (!closing && s != "") said?.Invoke(s);
                    return closing || p.ExitCode == 0 || !keys || s != "" || p.ExitCode > 128;
                }
                finally
                {
                    lock (live) live.Remove(p);
                    if (!p.HasExited) Kill(p);
                }
            }
        }
        static void Kill(Process p) { try { p.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
        public static void Clear()
        {
            closing = true;
            lock (wait) wait.Clear();
            lock (live) foreach (Process p in live) Kill(p);
            // Занятый вызов D-Bus завершится в своём потоке. Окно его не ждёт.
            if (Monitor.TryEnter(gate))
            {
                try { Disconnect(); } finally { Monitor.Exit(gate); }
            }
            else ThreadPool.QueueUserWorkItem(_ => { lock (gate) Disconnect(); });
        }
    }

    /// <summary>Кто выдал адрес этому компьютеру: спрашиваем тех, кто на Linux получает адреса.</summary>
    static class Giver
    {
        public static uint Of(Adapter a)
        {
            uint ip; Match m = Regex.Match(Tool.Run("nmcli", "-t -f DHCP4 device show " + a.Name, 4000), @"dhcp_server_identifier = ([\d.]+)"); if (m.Success && Net.TryParse(m.Groups[1].Value, out ip)) return ip;
            foreach (string f in new[] { "/run/systemd/netif/leases/" + a.Index, "/var/lib/dhcp/dhclient." + a.Name + ".leases", "/var/lib/dhclient/dhclient-" + a.Name + ".leases" })
                try { m = Regex.Matches(File.ReadAllText(f), @"(?:SERVER_ADDRESS=|dhcp-server-identifier )([\d.]+)").LastOrDefault(); if (m != null && Net.TryParse(m.Groups[1].Value, out ip)) return ip; }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
            return 0;
        }
    }

    sealed class WatchWindow : Sub
    {
        internal readonly CheckBox Discover = new CheckBox { Content = ImportantWatch.Discover };
        internal readonly CheckBox Enable = new CheckBox { Content = ImportantWatch.Enable };
        internal readonly CheckBox Reply = new CheckBox { Content = "Отклик" };
        internal readonly CheckBox Ports = new CheckBox { Content = ImportantWatch.Services };
        internal readonly NumericUpDown Seconds = new NumericUpDown { Minimum = 10, Maximum = 3600, Width = 112, FormatString = "0" };
        internal readonly NumericUpDown Minutes = new NumericUpDown { Minimum = 1, Maximum = 1440, Width = 112, FormatString = "0" };
        readonly ListBox devices = new ListBox(), journal = new ListBox();
        internal WatchWindow(Window owner, Settings s) : base(owner, ImportantWatch.Title, 800, 570)
        {
            Discover.IsChecked = s.Watch; Enable.IsChecked = s.WatchImportant;
            Reply.IsChecked = s.WatchReply; Ports.IsChecked = s.WatchPorts;
            Seconds.Value = s.WatchSeconds; Minutes.Value = s.WatchMinutes;
            var grid = new Grid { Margin = new Thickness(14), RowDefinitions = new RowDefinitions("Auto,*,Auto,*,Auto") };
            var options = new StackPanel { Spacing = 5, Children = {
                Discover, Enable, new WrapPanel { Children = { Reply, Ports } },
                new WrapPanel { Children = { new TextBlock { Text = ImportantWatch.Frequency, VerticalAlignment = VerticalAlignment.Center },
                    Seconds, new TextBlock { Text = ImportantWatch.Delay, VerticalAlignment = VerticalAlignment.Center }, Minutes } },
                new TextBlock { Text = ImportantWatch.Info, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5) } } };
            var ok = Act("OK", () => Close(true));
            void Validate(object sender, EventArgs e)
            {
                ok.IsEnabled = (Reply.IsChecked == true || Ports.IsChecked == true) && Seconds.Value is >= 10 and <= 3600 &&
                    Minutes.Value is >= 1 and <= 1440 && Seconds.Value % 1 == 0 && Minutes.Value % 1 == 0;
            }
            Reply.IsCheckedChanged += Validate; Ports.IsCheckedChanged += Validate;
            Seconds.ValueChanged += Validate; Minutes.ValueChanged += Validate;
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8),
                HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, Act("Отмена", () => Close(false)) } };
            foreach (var list in new[] { devices, journal })
                list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            foreach (Control c in new Control[] { options, devices, new TextBlock { Text = ImportantWatch.Log, Margin = new Thickness(0, 6) }, journal, actions })
            {
                Grid.SetRow(c, grid.Children.Count);
                grid.Children.Add(c);
            }
            Content = grid;
        }
        internal void Refresh(string[] rows, string[] events)
        {
            if (devices.ItemsSource is not string[] old || !old.SequenceEqual(rows)) devices.ItemsSource = rows;
            if (journal.ItemsSource is not string[] log || !log.SequenceEqual(events)) journal.ItemsSource = events;
        }
    }

    partial class MainWindow
    {
        readonly DispatcherTimer watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        Clash clash = new Clash(); HashSet<uint> swept = new HashSet<uint>(); readonly Dictionary<string, Tip> warned = new Dictionary<string, Tip>(); List<Tip> tipsNow = new List<Tip>();
        bool watchBusy, watchRun, scannedOnce; DateTime watchNext = DateTime.MaxValue; Scanner sweeper; WindowState before = WindowState.Normal;
        readonly Border warnRow = new Border { IsVisible = false, Padding = new Thickness(8, 3) }; readonly TextBlock warnText = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent }; string warnKey = "";
        readonly Button details = new Button { Content = "Подробнее", Background = Brushes.Transparent };
        readonly Button moreWarnings = new Button { Background = Brushes.Transparent };
        readonly TextBlock giver = new TextBlock { TextDecorations = TextDecorations.Underline, Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) }; uint gives; bool asked;

        void Keep() { try { set.Save(); } catch (Exception ex) { Say("Настройки не сохранены:\n" + ex.Message); } }

        void BuildWatch(MenuItem go)
        {
            MenuItem w = Item("", () => { set.Watch = !set.Watch; Watch(); Keep(); }); w.ToggleType = MenuItemToggleType.CheckBox; go.SubmenuOpened += (s, e) => { if (e.Source == go) w.IsChecked = set.Watch; }; w.Header = "Следить за сетью и сообщать о новых устройствах"; go.Items.Add(w);
            ToolTip.SetTip(w, "Каждые 5 минут сканер смотрит, кто в сети. О новом устройстве сообщит уведомлением. Окно можно свернуть, сканер продолжит следить");
            watchTimer.Tick += delegate
            {
                if (set.Watch && DateTime.Now >= watchNext) WatchNow();
                important.Tick(set, memory, nets.SelectedItem as Adapter, plan, Ui, Silent);
            };
            var shut = new Button { Content = "✕", Padding = new Thickness(6, 0), Background = Brushes.Transparent }; Avalonia.Automation.AutomationProperties.SetName(shut, Lang.T("Закрыть")); shut.Click += delegate { warnings.Dismiss(warned, hints); warnRow.IsVisible = false; };
            warnText.MaxLines = 2;
            details.Click += delegate { WarningDetails(); };
            moreWarnings.Click += delegate { ShowTips(); };
            var side = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { details, moreWarnings, shut } };
            DockPanel.SetDock(side, Dock.Right); warnRow.Child = new DockPanel { Children = { side, warnText } };
            warnText.PointerReleased += (s, e) => { if (e.InitialPressMouseButton == MouseButton.Left) Dispatcher.UIThread.Post(WarningDetails); };
            giver.PointerReleased += (s, e) => { if (e.InitialPressMouseButton == MouseButton.Left) Dispatcher.UIThread.Post(() => Say(GiverWords())); };
        }

        TrayIcon tray;
        void DropTray()
        {
            tray?.Dispose(); tray = null;
        }
        void Silent(string message)
        {
            Notify.Pop(Lang.T(ImportantWatch.Title), message, File.Exists(Picture) ? Picture : "network-wired", null);
        }

        async void ShowWatch()
        {
            var f = new WatchWindow(this, set);
            void Refresh(object sender, EventArgs e)
            {
                f.Refresh(important.Rows(memory, nets.SelectedItem as Adapter, plan), important.Journal());
            }
            Refresh(null, null);
            watchTimer.Tick += Refresh;
            try { if (!await f.ShowDialog<bool>(this)) return; }
            finally { watchTimer.Tick -= Refresh; }
            bool start = !set.Watch && f.Discover.IsChecked == true;
            set.Watch = f.Discover.IsChecked == true;
            important.Configure(set, f.Enable.IsChecked == true, f.Reply.IsChecked == true, f.Ports.IsChecked == true,
                (int)f.Seconds.Value.Value, (int)f.Minutes.Value.Value);
            Watch(start); Keep();
        }

        readonly ImportantWatch important = new ImportantWatch();
        void ToggleImportant(List<Device> selection)
        {
            ImportantWatch.Mark(memory, selection);
            important.Changed(memory, selection);
            SaveList(); Rebuild();
        }
        void Watch(bool restart = true)
        {
            if (!set.Watch && !set.WatchImportant) DropTray();
            else if (tray == null)
            {
                try
                {
                    var open = new NativeMenuItem(Lang.T("Открыть"));
                    var exit = new NativeMenuItem(Lang.T("Выход"));
                    open.Click += delegate { Reveal(null); }; exit.Click += delegate { Close(); };
                    tray = new TrayIcon { Icon = Icon, Menu = new NativeMenu { Items = { open, exit } }, ToolTipText = Lang.T(App.Title + ": следит за сетью"), IsVisible = true };
                    tray.Clicked += delegate { Reveal(null); };
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
            watchTimer.Interval = TimeSpan.FromSeconds(set.WatchImportant ? 1 : 5);
            watchTimer.IsEnabled = set.Watch || set.WatchImportant;
            if (!set.Watch) watchNext = DateTime.MaxValue;
            if (!set.Watch || !restart) return;
            // Сравнивать можно только с уже известной сетью, поэтому сначала обычное сканирование
            if (scannedOnce) watchNext = DateTime.Now; else if (scanner == null) { watchNext = DateTime.Now.AddMinutes(1); autoNext = true; StartScan(); autoNext = false; }      // сканирование не началось (нет карты, пустой диапазон) - наблюдение само попробует снова
        }

        // Тихий проход: только кто отвечает, без портов и имён. Полная проверка достаётся лишь новым
        void WatchNow()
        {
            if (watchBusy || scanner != null) return; Look_(WatchGo);
        }
        void WatchGo()
        {
            if (!set.Watch || watchBusy || scanner != null) return;
            // Сеть ещё не просмотрена целиком: первое сканирование остановили или сеть другая
            if (!scannedOnce || scanNet == null) { watchNext = DateTime.Now.AddMinutes(5); ScanQuiet(); return; }      // карта пропадала: без неё обход сеть не подтверждает, нужно полное сканирование
            watchBusy = true; watchNext = DateTime.MaxValue; uint a = scanFrom, b = scanTo; int run = era; var sc = new Scanner(set) { Plan = plan }; sweeper = sc; KdgNetScanner.Near.Open();      // обход - отдельный проход с самого начала опроса
            var known = devices.Where(d => scanIps.Contains(d.Ip)).GroupBy(d => d.Ip)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.LastSeen).First().Mac);
            new Thread(() =>
            {
                Dictionary<uint, string> up = null; var asked = new HashSet<uint>(); try { up = sc.Sweep(a, b, asked); sc.WatchRemote(up, asked, known); } catch (Exception ex) { Debug.WriteLine(ex); }
                Ui(() =>
                {
                    watchBusy = false; if (run == era || watchNext == DateTime.MaxValue) watchNext = DateTime.Now.AddMinutes(5);
                    if (run == era && up != null && (up.Count > 0 || known.Keys.Any(ip => sc.Plan != null && sc.Plan.Route(ip) != null)) && scanner == null && set.Watch) { swept = asked; OnSweep(up); }
                    else if (run == era && up != null && up.Count == 0 && scanner == null && set.Watch) { exchange.ClearScan(); Rebuild(); if (KdgNetScanner.Near.Close(false)) CheckRouter(scanNet, false); }      // никто не ответил: роутер всё равно проверить (сеть могла смениться)
                    else if (run == era && scanner == null) KdgNetScanner.Near.Close(true);      // обход не удался или наблюдение выключили: проход ничего не отмечает
                });
            }) { IsBackground = true, Name = "watch" }.Start();
        }

        void OnSweep(Dictionary<uint, string> up)
        {
            exchange.ClearScan();
            var look = new List<uint>();
            foreach (KeyValuePair<uint, string> x in up) { if (x.Value != "" && (plan == null || plan.Route(x.Key) == null)) CheckClash(x.Key, x.Value); Device d = devices.FirstOrDefault(y => y.Ip == x.Key && y.Mac == x.Value); if (d == null) look.Add(x.Key); else { if (x.Value != "") exchange.Seen(d); See(d); } }
            foreach (Device d in devices.Where(y => y.Online && scanIps.Contains(y.Ip)))
            {
                if (!swept.Contains(d.Ip)) continue; string m; if (up.TryGetValue(d.Ip, out m)) { if (m != d.Mac) d.Online = false; }
                else if (++d.Missed >= 3) d.Online = false;        // телефон засыпает и пропускает одну-две проверки
            }
            if (look.Count == 0) { if (KdgNetScanner.Near.Close(false)) CheckRouter(scanNet, false); Rebuild(); SaveList(); return; }      // новых нет, но роутер мог смениться (та же адресация, другая сеть)
            watchRun = true; Run(look, look); seen.UnionWith(up.Keys);      // прежние адреса живы: второй адрес той же карты - это не переезд
        }

        void AfterScan(List<Device> fresh, bool home, bool stopped)
        {
            if (Base.Stale) { Base.Stale = false; SyncBase(); }      // 1.39 A3: спор у устройства с ответом
            if (part == null && !stopped && scanEra == era && scanNet != null) scannedOnce = true;      // без карты сеть не просмотрена: наблюдение повторит полное сканирование
            if (set.Watch) watchNext = DateTime.Now.AddMinutes(5);
            if (!watchRun) return; watchRun = false; List<Device> l = fresh.Where(d => d.Online).ToList(); if (!home || l.Count == 0) return;
            if (l.Count > 3) { Tell("Подключились новые устройства: " + l.Count, "Откройте сканер, они выделены в списке.", l[0], Hints.NewDevice); return; }
            Tell(l.Count == 1 ? "Подключилось новое устройство" : "Подключились новые устройства", string.Join("\n", l.Select(Brief)), l[0], Hints.NewDevice);
        }
        static string Brief(Device d) { string g = Kind.Up(d.Guess); return d.IpText + ": " + (g != "" ? g : d.HostName != "" ? d.HostName : Kind.IsRandom(d.Mac) ? "похоже на телефон или планшет" : d.Vendor != "" ? d.Vendor : "что это, неясно"); }

        void Tell(string title, string text, Device d, string key)
        {
            if (set.Watch) ShowHint(title, text, d, key);
        }

        void ShowHint(string title, string text, Device d, string key)
        {
            if (hints.Off(key)) return;
            Notify.Pop(Lang.T(title), Words.Each(text), File.Exists(Picture) ? Picture : "network-wired", what => Ui(() =>
            {
                if (what == "mute") { hints.Mute(key, true); HintsChanged(); state.Text = "Эта подсказка отключена. " + Hints.Back; }
                else if (what == "quiet") { hints.Quiet = true; HintsChanged(); state.Text = "Подсказки отключены. " + Hints.Back; }
                else Reveal(d);
            }));
        }
        void Reveal(Device d)
        {
            if (WindowState == WindowState.Minimized) WindowState = before; Show(); Activate(); if (d == null) return;
            if (tabs.Current != 0) tabs.Go(0); filter.Text = ""; int i = table.Rows.FindIndex(x => Own(x) == d); if (i >= 0) table.Pick(i);
        }

        /// <summary>Человек отключил или вернул подсказки.</summary>
        void HintsChanged() { if (warnRow.IsVisible && hints.Off(warnKey)) warnRow.IsVisible = false; CountTips(null); }

        readonly Warnings warnings = new Warnings();

        void RefreshWarnings()
        {
            warnings.Update(warned, nets.SelectedItem as Adapter, dropped ? null : completed, devices, Recent());
            tipsNow.RemoveAll(t => Warnings.Special(t.Key));
            CountTips(null);
            ShowWarning();
        }

        void ShowWarning()
        {
            var active = warnings.Banner(warned, hints);
            if (active.Count == 0) { warnRow.IsVisible = false; return; }
            warnKey = active[0].Key;
            warnText.Text = "!  " + Lang.T(active[0].Title);
            moreWarnings.Content = active.Count > 1 ? Warnings.More(active.Count - 1) : "";
            moreWarnings.IsVisible = active.Count > 1;
            warnRow.IsVisible = true;
        }

        void CheckUpnp()
        {
            var view = new SecurityView(devices, () => nets.SelectedItem as Adapter, rules => {
                warnings.Rules = rules;
                RefreshWarnings();
                RefreshCard();
            });
            new SecurityWindow(this, view).ShowDialog(this);
        }

        void WarningDetails()
        {
            if (warnKey == Warnings.Base) CompareBaseline();
            else if (warnKey == Warnings.Offline) ShowWhy();
            else if (warnKey.StartsWith(Warnings.Ports)) CheckUpnp();
            else if (warnKey.StartsWith(Warnings.Risk)) CheckSecurity();
            else ShowTips();
        }

        void Alarm(Tip t)
        {
            if (warned.ContainsKey(t.Key)) return; t.When = DateTime.Now; warned[t.Key] = t;
            if (!hints.Off(t.Key)) { ShowWarning(); Tell("Обратите внимание", t.Title, null, t.Key); }
            CountTips(null);
        }

        string[] Learned() { return (set.Learned ?? "").Split(','); }
        void CountTips(List<Tip> l)
        {
            if (l != null) tipsNow = l;
            int n = tipsNow.Count(t => t.Weight != Weight.Note && (t.Weight != Weight.New || !Learned().Contains(t.Key)) && !hints.Off(t.Key) && !warned.ContainsKey(t.Key)) + warned.Keys.Count(x => !hints.Off(x)); tips.Content = "Советы" + (n == 0 ? "" : " (" + n + ")");
        }
        /// <summary>После сканирования: то, что видно сразу, без ping и эфира. Явная ошибка появляется строкой над таблицей.</summary>
        void QuickTips()
        {
            foreach (string key in warned.Keys.Where(x => !Warnings.Special(x) && !x.StartsWith("ip") && !x.StartsWith("dhcp")).ToArray())
                warned.Remove(key);
            RefreshWarnings();
            Facts f = Known(); int run = era; bool ask = !hints.Quiet && new[] { "learnports", "learncable" }.Any(x => !Learned().Contains(x) && !hints.Muted(x));      // всё уже прочитано или отключено - оборудование не опрашиваем
            new Thread(() =>
            {
                List<Tip> l = null; try { if (ask) f.AskGear(() => false); f.Cards = Advice.Cards(); l = Advice.Of(f); } catch (Exception ex) { Debug.WriteLine(ex); }
                if (l != null) Ui(() => { if (run != era) return; foreach (Tip t in l.Where(x => x.Weight == Weight.Bad && !Warnings.Special(x.Key))) Alarm(t); CountTips(l.Where(x => !Warnings.Special(x.Key)).ToList()); });
            }) { IsBackground = true, Name = "tips" }.Start();
        }
        void TipsClosed()
        {
            tipsOpen = null; HintsChanged();
            // О возможностях напоминаем один раз: прочитанные в счётчике больше не появляются
            string[] fresh = tipsNow.Where(t => t.Weight == Weight.New).Select(t => t.Key).Except(Learned()).ToArray(); if (fresh.Length > 0) { set.Learned = string.Join(",", Learned().Concat(fresh).Where(x => x != "")); Keep(); CountTips(null); }
        }

        void CheckClash(uint ip, string mac)
        {
            string[] two = clash.See(ip, mac, DateTime.Now); if (two == null) return;
            Func<string, string> who = m => { Device d = memory.FirstOrDefault(x => x.Mac == m); string n = d == null ? "" : d.CustomName != "" ? d.CustomName : Kind.Up(d.Guess), v = Kind.VendorOf(m); return Macs.Show(m) + (n != "" ? " (" + n + ")" : v != "" ? " " + v : ""); };
            Alarm(Clash.Say(ip, who(two[0]), who(two[1])));
        }

        // ---------- кто раздаёт адреса ----------
        void AskGiver()
        {
            Adapter a = nets.SelectedItem as Adapter; asked = false; ShowGiver(); if (a == null) return;
            new Thread(() => { uint g = Giver.Of(a); Ui(() => { if (a != nets.SelectedItem as Adapter) return; gives = g; asked = true; ShowGiver(); }); }) { IsBackground = true, Name = "giver" }.Start();
        }
        string GiverName() { Device d = devices.FirstOrDefault(y => y.Ip == gives); string n = Kind.Giver(d, Net.ToText(gives)); return Net.ToText(gives) + (n == "" ? "" : " (" + (n.Length > 30 ? n.Substring(0, 30) + "..." : n) + ")"); }
        void ShowGiver() { giver.Text = !asked ? "Кто раздаёт адреса: проверяю..." : gives == 0 ? "Кто раздаёт адреса: неизвестно" : "Адреса раздаёт: " + GiverName(); }
        string GiverWords()
        {
            return (!asked ? "Ещё проверяю." : gives == 0 ? "Узнать, кто раздаёт адреса, не получилось. Скорее всего, адрес этого компьютера задан вручную."
                : "Адрес этому компьютеру выдал " + GiverName() + ". Обычно это роутер.") + "\n\nНет ли в сети второго раздатчика, из Linux не видно: слушать его ответы система разрешает только администратору. Если интернет то есть, то нет, проверьте это в сканере на компьютере с Windows.";
        }
    }
}
