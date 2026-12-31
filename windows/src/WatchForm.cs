// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Слежение за сетью в главном окне. Журнал и правила - в Watch.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace KdgNetScanner
{
    public partial class MainForm
    {
        // ---------- слежение ----------
        readonly ToolStripMenuItem watchItem = new ToolStripMenuItem("Следить за сетью и сообщать о новых устройствах") { ToolTipText = Lang.T("Каждые 5 минут сканер смотрит, кто в сети. О новом устройстве сообщит уведомлением Windows. Если свернуть окно, сканер уйдёт к часам и продолжит следить.") };
        readonly System.Windows.Forms.Timer watchTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        Hints hints; Hints Tips { get { return hints ?? (hints = new Hints(set, SaveSettings)); } }
        readonly Panel warnRow = new Panel { Dock = DockStyle.Top, Visible = false, Name = "warn" }; string warnKey = "";
        readonly FlowLayoutPanel warnSide = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        readonly Button details = new Button { Text = "Подробнее", AutoSize = true, FlatStyle = FlatStyle.Flat };
        readonly Button moreWarnings = new Button { AutoSize = true, FlatStyle = FlatStyle.Flat };
        readonly Label warnBar = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand };
        Clash clash = new Clash();
        readonly Dictionary<uint, List<string>> dhcpBy = new Dictionary<uint, List<string>>();      // ответы по каждому подключению этого ПК
        string dhcpSaid = "", dhcpWhy = "", dhcpNow = "";      // кто ответил в последний раз; почему не спрашивали
        readonly Dictionary<string, Tip> warned = new Dictionary<string, Tip>();
        NotifyIcon tray; Device trayPick;
        bool watchBusy, watchRun, scannedOnce, wasMax;
        DateTime watchNext = DateTime.MaxValue;
        Scanner sweeper; HashSet<uint> swept = new HashSet<uint>();      // адреса, которые проверил последний обход

        void SetupWatch()
        {
            watchItem.Click += delegate { set.Watch = !set.Watch; Watch(); SaveSettings(); };
            watchTimer.Tick += delegate
            {
                if (set.Watch && DateTime.Now >= watchNext) WatchNow();
                important.Tick(set, memory, cbNet.SelectedItem as Adapter, plan, Ui, Silent);
            };
            warnRow.Height = (int)(38 * k);
            details.FlatAppearance.BorderSize = moreWarnings.FlatAppearance.BorderSize = 0;
            details.Click += delegate { WarningDetails(); };
            moreWarnings.Click += delegate { ShowTips(); };
            var shut = new Label { Text = "\u2715", AutoSize = true, Cursor = Cursors.Hand, AccessibleName = "Закрыть", AccessibleRole = AccessibleRole.PushButton, Margin = new Padding((int)(10 * k), (int)(5 * k), (int)(8 * k), 0) }; shut.Click += delegate { warnings.Dismiss(warned, Tips); warnRow.Visible = false; };
            warnSide.Controls.AddRange(new Control[] { details, moreWarnings, shut });
            warnRow.Controls.Add(warnBar); warnRow.Controls.Add(warnSide);
            warnBar.Padding = new Padding((int)(6 * k), 0, 0, 0);
            warnBar.Click += delegate { WarningDetails(); };
            shotPane.BaselineChanged += RefreshWarnings;
            Resize += delegate { if (WindowState == FormWindowState.Minimized) { if (tray != null) Hide(); } else wasMax = WindowState == FormWindowState.Maximized; };
        }

        void ShowWatch()
        {
            using (var f = new Form { Text = ImportantWatch.Title, Icon = Icon, Font = Font, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size((int)(760*k), (int)(520*k)), MinimumSize = new Size(520, 390) })
            {
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9, Padding = new Padding(10) };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                for (int i = 0; i < 9; i++) layout.RowStyles.Add(i == 5 || i == 7 ? new RowStyle(SizeType.Percent, 50) : new RowStyle(SizeType.AutoSize));
                var discover = new CheckBox { Text = ImportantWatch.Discover, Checked = set.Watch, AutoSize = true };
                var enable = new CheckBox { Text = ImportantWatch.Enable, Checked = set.WatchImportant, AutoSize = true };
                var reply = new CheckBox { Text = "Отклик", Checked = set.WatchReply, AutoSize = true };
                var ports = new CheckBox { Text = ImportantWatch.Services, Checked = set.WatchPorts, AutoSize = true };
                var seconds = new NumericUpDown { Minimum = 10, Maximum = 3600, Value = set.WatchSeconds, Width = (int)(78*k) };
                var minutes = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = set.WatchMinutes, Width = (int)(78*k) };
                var devicesList = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
                var journal = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
                var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
                var options = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
                options.Controls.AddRange(new Control[] { reply, ports });
                var timing = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
                timing.Controls.AddRange(new Control[] { new Label { Text = ImportantWatch.Frequency, AutoSize = true }, seconds,
                    new Label { Text = ImportantWatch.Delay, AutoSize = true }, minutes });
                var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right };
                actions.Controls.AddRange(new Control[] { ok, cancel });
                layout.Controls.AddRange(new Control[] { discover, enable, options, timing, new Label { AutoSize = true, Text = ImportantWatch.Info },
                    devicesList, new Label { AutoSize = true, Text = ImportantWatch.Log }, journal, actions });
                f.Controls.Add(layout);
                f.AcceptButton = ok; f.CancelButton = cancel;
                Theme.Apply(f);
                EventHandler validate = delegate { ok.Enabled = reply.Checked || ports.Checked; };
                reply.CheckedChanged += validate; ports.CheckedChanged += validate;
                Action<ListBox, string[]> fill = (box, lines) =>
                {
                    if (box.Items.Cast<string>().SequenceEqual(lines)) return;
                    int first = box.TopIndex;
                    box.BeginUpdate(); box.Items.Clear(); box.Items.AddRange(lines);
                    if (first > 0 && first < lines.Length) box.TopIndex = first;
                    box.EndUpdate();
                };
                EventHandler refresh = delegate
                {
                    fill(devicesList, important.Rows(memory, cbNet.SelectedItem as Adapter, plan));
                    fill(journal, important.Journal());
                };
                refresh(null, null);
                watchTimer.Tick += refresh;
                try { if (f.ShowDialog(this) != DialogResult.OK) return; }
                finally { watchTimer.Tick -= refresh; }
                bool start = !set.Watch && discover.Checked;
                set.Watch = discover.Checked;
                important.Configure(set, enable.Checked, reply.Checked, ports.Checked, (int)seconds.Value, (int)minutes.Value);
                Watch(start); SaveSettings();
            }
        }

        // В Framework 4.8 ShowBalloonTip не передаёт NIIF_NOSOUND.
        // Меняем только сообщение у уже созданного NotifyIcon, сохраняя значок и его меню.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct Balloon
        {
            internal int Size;
            internal IntPtr Window;
            internal int Id, Flags, Callback;
            internal IntPtr Icon;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string Tip;
            internal int State, Mask;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 256)]
            internal string Text;
            internal int Timeout;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 64)]
            internal string Title;
            internal int Info;
        }
        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool Shell_NotifyIcon(int action, ref Balloon data);

        void Silent(string message)
        {
            if (tray == null) return;
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var window = typeof(NotifyIcon).GetField("window", flags);
            var id = typeof(NotifyIcon).GetField("id", flags);
            if (window == null || id == null) return;
            var handle = window.GetValue(tray) as NativeWindow;
            if (handle == null) return;
            trayPick = null;
            const int NifInfo = 0x10, NiifNoSound = 0x10, NiifInfo = 1, NimModify = 1;
            var data = new Balloon { Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Balloon)),
                Window = handle.Handle, Id = (int)id.GetValue(tray), Flags = NifInfo, Info = NiifNoSound | NiifInfo,
                Title = Lang.T(ImportantWatch.Title), Text = message, Timeout = 10000 };
            if (!Shell_NotifyIcon(NimModify, ref data)) Debug.WriteLine("Shell_NotifyIcon");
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
            watchItem.Checked = set.Watch;
            watchTimer.Interval = set.WatchImportant ? 1000 : 5000;
            watchTimer.Enabled = set.Watch || set.WatchImportant;
            if (!set.Watch) watchNext = DateTime.MaxValue;
            if (!watchTimer.Enabled) { DropTray(); return; }
            if (tray == null)
            {
                var m = new ContextMenuStrip();
                m.Items.Add(Item("Открыть", delegate { trayPick = null; Reveal(); })); m.Items.Add(Item("Выход", delegate { Close(); }));
                tray = new NotifyIcon { Icon = Icon, Text = App.Title + ": следит за сетью", ContextMenuStrip = m, Visible = true };
                tray.DoubleClick += delegate { trayPick = null; Reveal(); };
                tray.BalloonTipClicked += delegate { Reveal(); };
            }
            if (!set.Watch || !restart) return;
            // Сравнивать можно только с уже известной сетью, поэтому сначала обычное сканирование
            if (scannedOnce) watchNext = DateTime.Now;
            else if (scanner == null) { watchNext = DateTime.Now.AddMinutes(1); if (tabs.Current >= TabBlue) tabs.Current = 0; autoNext = true; StartScan(); autoNext = false; }      // сканирование не началось (нет карты, пустой диапазон) - наблюдение само попробует снова
        }

        void DropTray() { if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; } }

        public void Reveal()
        {
            Show(); if (WindowState == FormWindowState.Minimized) WindowState = wasMax ? FormWindowState.Maximized : FormWindowState.Normal;
            Activate();
            Device d = trayPick; trayPick = null;
            if (d == null) return;
            if (tabs.Current != 0) tabs.Current = 0;
            int i = rows.FindIndex(r => r.D == d && r.Share == null);
            if (i >= 0) { list.SelectedIndices.Clear(); list.SelectedIndices.Add(i); list.EnsureVisible(i); }
        }

        /// <summary>Человек отключил или вернул подсказки.</summary>
        void HintsChanged() { if (warnRow.Visible && Tips.Off(warnKey)) warnRow.Visible = false; if (Tips.Quiet) Notice.Clear(); CountTips(null); }

        void Tell(string title, string text, Device d, string key)
        {
            if (!set.Watch || tray == null || Tips.Off(key)) return;
            if (!Notice.Busy()) { Notice.Pop(Font, k, title, text, Tips, key, () => { trayPick = d; Reveal(); }, HintsChanged); return; }
            trayPick = d; tray.ShowBalloonTip(10000, Lang.T(title), Lang.T(text), ToolTipIcon.Info);
        }

        // Тихий проход: только кто отвечает на ARP, без портов и имён. Полная проверка достаётся лишь новым
        void WatchNow()
        {
            if (watchBusy || scanner != null) return;
            // Сеть ещё не просмотрена целиком: первое сканирование остановили или компьютер перешёл в другую сеть
            if (!scannedOnce || scanNet == null) { watchNext = DateTime.Now.AddMinutes(5); ScanQuiet(); return; }      // карта пропадала: без неё обход сеть не подтверждает, нужно полное сканирование
            watchBusy = true; watchNext = DateTime.MaxValue; AskDhcp();
            uint a = scanFrom, b = scanTo; int run = era; var sc = new Scanner(set) { Plan = plan }; sweeper = sc; Near.Open();      // обход - отдельный проход с самого начала опроса
            var known = devices.Where(d => scanIps.Contains(d.Ip)).GroupBy(d => d.Ip)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.LastSeen).First().Mac);
            new Thread(() =>
            {
                Dictionary<uint, string> up = null;
                var asked = new HashSet<uint>();
                try { up = sc.Sweep(a, b, asked); sc.WatchRemote(up, asked, known); } catch (Exception ex) { Debug.WriteLine(ex); }
                Ui(() =>
                {
                    watchBusy = false; if (run == era || watchNext == DateTime.MaxValue) watchNext = DateTime.Now.AddMinutes(5);
                    if (run == era && up != null && (up.Count > 0 || known.Keys.Any(ip => sc.Plan != null && sc.Plan.Route(ip) != null)) && scanner == null && set.Watch) { swept = asked; OnSweep(up); }
                    else if (run == era && up != null && up.Count == 0 && scanner == null && set.Watch) { exchange.ClearScan(); Rebuild(); if (Near.Close(false)) CheckRouter(scanNet, false); }      // никто не ответил: роутер всё равно проверить (сеть могла смениться)
                    else if (run == era && scanner == null) Near.Close(true);      // обход не удался или наблюдение выключили: проход ничего не отмечает
                });
            }) { IsBackground = true, Name = "watch" }.Start();
        }

        void OnSweep(Dictionary<uint, string> up)
        {
            exchange.ClearScan();
            var look = new List<uint>();
            foreach (KeyValuePair<uint, string> x in up)
            {
                if (x.Value != "" && (plan == null || plan.Route(x.Key) == null)) CheckClash(x.Key, x.Value);
                Device d = devices.FirstOrDefault(y => y.Ip == x.Key && y.Mac == x.Value);
                if (d == null) look.Add(x.Key); else { if (x.Value != "") exchange.Seen(d); See(d); }
            }
            foreach (Device d in devices.Where(y => y.Online && scanIps.Contains(y.Ip)))
            {
                string m;
                if (!swept.Contains(d.Ip)) continue;
                if (up.TryGetValue(d.Ip, out m)) { if (m != d.Mac) d.Online = false; }
                else if (++d.Missed >= 3) d.Online = false;        // телефон засыпает и пропускает одну-две проверки
            }
            dirty = true;
            if (look.Count == 0) { if (Near.Close(false)) CheckRouter(scanNet, false); Rebuild(); SaveList(); return; }      // новых нет, но роутер мог смениться (та же адресация, другая сеть)
            watchRun = true; Run(look, false);
            seen.UnionWith(up.Keys);      // прежние адреса живы: второй адрес той же карты - это не переезд
        }

        /// <summary>Устройство сейчас в сети.</summary>
        void See(Device d, bool pass = true)
        {
            d.LastNetwork = NetworkData.Id(cbNet.SelectedItem as Adapter);
            d.Online = d.Checked = true; d.Missed = 0; d.LastSeen = DateTime.Now; d.Visits = Visits.Add(d.Visits, d.LastSeen); if (pass) Near.Seen(d);
        }

        void AfterScan(List<Device> fresh, bool home, bool stopped)
        {
            ShowDhcp();      // теперь известно, как зовётся раздатчик
            if (rangeScan && !stopped && scanEra == era && scanNet != null) scannedOnce = true;      // без карты сеть не просмотрена: наблюдение повторит полное сканирование
            if (set.Watch) watchNext = DateTime.Now.AddMinutes(5);
            if (!watchRun) return;
            watchRun = false;
            List<Device> l = fresh.Where(d => d.Online).ToList();
            if (!home || l.Count == 0) return;
            if (l.Count > 3) { Tell("Подключились новые устройства: " + l.Count, "Откройте сканер, они выделены в списке.", l[0], Hints.NewDevice); return; }
            Tell(l.Count == 1 ? "Подключилось новое устройство" : "Подключились новые устройства", string.Join("\n", l.Select(Brief).ToArray()), l[0], Hints.NewDevice);
        }

        static string Brief(Device d)
        {
            string g = Kind.Up(d.Firm);
            return d.IpText + ": " + (g != "" ? g : d.HostName != "" ? d.HostName : Kind.IsRandom(d.Mac) ? "похоже на телефон или планшет" : d.Vendor != "" ? d.Vendor : "что это, неясно");
        }

        // ---------- предупреждения ----------
        readonly Warnings warnings = new Warnings();

        void RefreshWarnings()
        {
            warnings.Update(warned, cbNet.SelectedItem as Adapter, dropped ? null : completed, devices, Recent());
            tipsNow.RemoveAll(t => Warnings.Special(t.Key));
            CountTips(null);
            ShowWarning();
        }

        void ShowWarning()
        {
            var active = warnings.Banner(warned, Tips);
            if (active.Count == 0) { warnRow.Visible = false; return; }
            warnKey = active[0].Key;
            warnBar.Text = "!  " + Lang.T(active[0].Title);
            moreWarnings.Text = active.Count > 1 ? Warnings.More(active.Count - 1) : "";
            foreach (Control c in new Control[] { warnRow, warnBar, warnSide, details, moreWarnings })
            {
                c.BackColor = Theme.NewRow; c.ForeColor = Theme.NewText;
            }
            moreWarnings.Visible = active.Count > 1;
            warnRow.Visible = true;
        }

        void CheckUpnp()
        {
            var view = new SecurityView(devices, () => cbNet.SelectedItem as Adapter, rules => {
                warnings.Rules = rules;
                RefreshWarnings();
                if (card.Key is Device) FillCard(card.Key);
            });
            ShowSecurity(view);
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
            if (warned.ContainsKey(t.Key)) return;
            t.When = DateTime.Now; warned[t.Key] = t;
            if (!Tips.Off(t.Key))
            {
                ShowWarning();
                Tell("Обратите внимание", t.Title, null, t.Key);
            }
            CountTips(null);
        }

        // ---------- советы ----------
        readonly ToolStripButton btTips = new ToolStripButton("Советы") { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = Lang.T("Ошибки и узкие места в сети: что видно, вероятная причина и что сделать. Ctrl+T") };
        List<Tip> tipsNow = new List<Tip>();

        Facts Known()
        {
            var a = cbNet.SelectedItem as Adapter; var f = new Facts { Router = a != null && a.HasGateway ? a.Gateway : 0, Devices = devices.ToList(), Alarms = warned.Values.ToList(), Switches = Recent() };
            List<SwitchKey> l = Here(); f.Reread = stop => { var silent = new List<string>(); List<Switch> r = ReadAll(l, stop, silent); return f.Switches.Where(s => !silent.Contains(Net.ToText(s.Ip)) && r.All(x => x.Ip != s.Ip)).Concat(r).ToList(); };
            // Пока ни один свич не подключён: вдруг есть чем воспользоваться. Роутеры и точки Wi-Fi не в счёт
            if (set.Switches == "" && f.Switches.Count == 0) f.Gear = Advice.Gear(devices, f.Router);
            if (a != null) { f.From = (a.Ip & a.Mask) + 1; f.To = (a.Ip | ~a.Mask) - 1; }
            return f;
        }

        string[] Learned() { return (set.Learned ?? "").Split(','); }
        void CountTips(List<Tip> l)
        {
            if (l != null) tipsNow = l;
            int n = tipsNow.Where(t => t.Weight != Weight.Note && (t.Weight != Weight.New || !Learned().Contains(t.Key)) && !Tips.Off(t.Key) && !warned.ContainsKey(t.Key)).Count() + warned.Keys.Count(x => !Tips.Off(x));
            btTips.Text = "Советы" + (n == 0 ? "" : " (" + n + ")");
        }

        /// <summary>После сканирования: то, что видно сразу, без ping и эфира. Явная ошибка появляется строкой над таблицей.</summary>
        void QuickTips()
        {
            foreach (string key in warned.Keys.Where(x => !Warnings.Special(x) && !x.StartsWith("ip") && !x.StartsWith("dhcp")).ToArray())
                warned.Remove(key);
            RefreshWarnings();
            Facts f = Known(); int run = era; bool ask = !Tips.Quiet && new[] { "learnports", "learncable" }.Any(x => !Learned().Contains(x) && !Tips.Muted(x));      // всё уже прочитано или отключено - оборудование не опрашиваем
            new Thread(() =>
            {
                List<Tip> l = null;
                try { if (ask) f.AskGear(() => IsDisposed); f.Cards = Advice.Cards(); l = Advice.Of(f); } catch (Exception ex) { Debug.WriteLine(ex); }
                if (l != null) Ui(() => { if (run != era) return; cards = f.Cards; FillPorts(); foreach (Tip t in l.Where(x => x.Weight == Weight.Bad && !Warnings.Special(x.Key))) Alarm(t); CountTips(l.Where(x => !Warnings.Special(x.Key)).ToList()); });
            }) { IsBackground = true, Name = "tips" }.Start();
        }

        void ShowTips()
        {
            warnings.Dismiss(warned, Tips);
            warnRow.Visible = false;
            // Ошибки самого компьютера проверяются заново, а одинаковые адреса и второй раздатчик замечает только слежение
            using (var w = new AdviceForm(Font, Icon, k, () => { foreach (string x in warned.Keys.Where(x => !x.StartsWith("ip") && !x.StartsWith("dhcp") && !Warnings.Special(x)).ToArray()) warned.Remove(x); int at = turn, at2 = airTurn; Facts f = Known(); f.Same = () => at == turn && at2 == airTurn; return f; }, l => CountTips(l), AskSwitch, Tips)) w.ShowDialog(this);
            HintsChanged();
            // О возможностях напоминаем один раз: прочитанные в счётчике больше не появляются
            string[] fresh = tipsNow.Where(t => t.Weight == Weight.New).Select(t => t.Key).Except(Learned()).ToArray();
            if (fresh.Length > 0) { set.Learned = string.Join(",", Learned().Concat(fresh).Where(x => x != "").ToArray()); SaveSettings(); CountTips(null); }
        }

        void CheckClash(uint ip, string mac)
        {
            string[] two = clash.See(ip, mac, DateTime.Now);
            if (two == null) return;
            Func<string, string> who = m => { Device d = memory.FirstOrDefault(x => x.Mac == m); string n = d == null ? "" : d.CustomName != "" ? d.CustomName : Kind.Up(d.Firm), v = Kind.VendorOf(m); return Macs.Show(m) + (n != "" ? " (" + n + ")" : v != "" ? " " + v : ""); };
            Alarm(Clash.Say(ip, who(two[0]), who(two[1])));
        }

        // Адреса в домашней сети раздаёт кто-то один. Второй раздатчик - частая причина "интернет то есть, то нет"
        void AskDhcp() { Ears e = ears; int at = turn; if (e != null) e.AskServers((ip, l) => Ui(() => { if (ears == e && at == turn) OnDhcp(ip, l); })); }

        /// <summary>Внизу справа всегда видно, кто раздаёт адреса, а если не знаем, то почему.</summary>
        void ShowDhcp()
        {
            // Подключений может быть два: показываем ответ для сети, выбранной в списке "Сеть"
            var net = cbNet.SelectedItem as Adapter; List<string> here = null; bool known = net != null && dhcpBy.TryGetValue(net.Ip, out here);
            string said = known ? here == null ? "" : string.Join(", ", here.OrderBy(x => x).ToArray()) : net != null && (dhcpBy.Count > 0 || !net.HasGateway) ? "" : dhcpSaid;
            string why = dhcpNow = known && here == null ? Wall.Public : net != null && !net.HasGateway ? "в выбранной сети нет роутера, спрашивать некого" : dhcpWhy;
            bool win = said == "" && net != null && net.Dhcp != 0; if (win) said = Net.ToText(net.Dhcp);      // сами не спрашивали, но Windows знает, кто выдал адрес ей
            dhcpText = Lang.T(said == "" ? why == "" ? "Кто раздаёт адреса: проверяю..." : "Кто раздаёт адреса: неизвестно" : "Адреса раздаёт: " + string.Join(", ", said.Split(new[] { ", " }, StringSplitOptions.None).Select(x =>
            {
                Device d = devices.FirstOrDefault(y => y.IpText == x); string n = Kind.Giver(d, x);
                return x + (n == "" ? "" : " (" + (n.Length > 30 ? n.Substring(0, 30) + "..." : n) + ")");
            }).ToArray()));
            lbDhcp.IsLink = (said == "" || win) && why != "";
            dhcpTip = Theme.Fold(Lang.T(win ? "По данным Windows: он выдал адрес этому компьютеру. Есть ли в сети второй раздатчик, сейчас не видно" + (why == "" ? "" : ": " + why + ". Нажмите, чтобы узнать больше") : lbDhcp.IsLink ? "Причина: " + why + ". Нажмите, чтобы узнать больше" : "Раздатчик адресов (DHCP): кто выдаёт устройствам адреса в вашей сети. Обычно это роутер, и он один"));
            FitFoot();
        }

        void OnDhcp(uint ip, List<string> found)
        {
            // Сетей бывает две, проводная и Wi-Fi: помним ответ каждой, а отключённую забываем
                        List<uint> live = Net.Adapters().Select(x => x.Ip).ToList(); if (!live.Contains(ip)) return;      // ответ из сети, которой уже нет
            List<string> was; if (!dhcpBy.TryGetValue(ip, out was) || was == null) was = new List<string>();
            dhcpBy[ip] = found;
            foreach (uint x in dhcpBy.Keys.Where(x => !live.Contains(x)).ToArray()) dhcpBy.Remove(x);
            dhcpSaid = string.Join(", ", dhcpBy.Values.Where(x => x != null).SelectMany(x => x).Distinct().OrderBy(x => x).ToArray());
            if (found != null && found.Count == 0) dhcpWhy = was.Count > 0 ? "сейчас никто не ответил, раньше отвечал " + string.Join(", ", was.ToArray()) : dhcpWhy != "" ? dhcpWhy : Wall.Silent + ": адреса могут быть заданы вручную или ответ закрыл файрвол";
            ShowDhcp();
            if (found == null || found.Count < 2) return;
            string[] l = found.OrderBy(x => x).ToArray();
            Func<string, string> who = x => { Device d = devices.FirstOrDefault(y => y.IpText == x); string n = d == null ? "" : d.CustomName != "" ? d.CustomName : Kind.Up(d.Firm); return x + (n == "" ? "" : " (" + n + ")"); };
            Alarm(new Tip { Key = "dhcp" + string.Join(",", l), Title = "В сети несколько раздатчиков адресов (DHCP): " + l.Length, See = string.Join(", ", l.Select(who).ToArray()) + ". Обычно адреса раздаёт только роутер. Когда раздатчиков два, часть устройств может оставаться без интернета.", Why = "к сети подключили ещё один роутер.", Do = "Во втором роутере выключите DHCP или включите режим точки доступа." });
        }

        // ---------- управление своим ПК ----------
        static readonly Regex Login = new Regex(@"^[A-Za-z\d_][A-Za-z\d_.-]{0,31}\z");

        void Ssh(Device d)
        {
            string exe = Sys(@"OpenSSH\ssh.exe");
            if (!File.Exists(exe)) { Warn(Setup.Seven ? "В этой Windows нет программы SSH." : "В этой Windows нет программы SSH. Её можно добавить: Параметры, Приложения, Дополнительные компоненты, Клиент OpenSSH."); return; }
            string[] v = AskAbout(this, "Вход по SSH: " + d.IpText, new[] { "Имя пользователя:" }, new[] { set.SshUser }, x => Login.IsMatch(x[0].Trim()) ? null : "Имя пользователя: латинские буквы, цифры, точка, дефис и подчёркивание", "Учётная запись на этом устройстве. Пароль спросит следующее окно.", new[] { d });
            if (v == null) return;
            set.SshUser = v[0].Trim(); SaveSettings();
            Start(Sys("cmd.exe"), SshArgs(exe, set.SshUser, d.IpText));      // пароль спросит сам ssh в своём окне
        }
        static string SshArgs(string exe, string user, string ip) { return "/k \"\"" + exe + "\" " + user + "@" + ip + "\""; }

        // Только чужой для этого окна компьютер с Windows. Свой узнаём по адресу: назвать его человек мог как угодно
        static bool CanPower(Device d)
        {
            string g = d.Answered ? d.What : Kind.Guess(d);      // ответам с других ПК здесь не верим
            if (new[] { "Mac", "Linux", "Apple" }.Any(x => (g + " " + d.Brand + " " + d.Model).IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)) return false;      // общие папки есть и у них, а команда - только для Windows
            return d.Online && d.Ports.Contains(445) && !d.Ports.Contains(5001) && !Net.Adapters().Any(a => a.Ip == d.Ip) && new[] { "компьютер", "ноутбук", "сервер" }.Any(x => g.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        const string PowerNeeds = "Выключить или перезагрузить по сети можно только компьютер с Windows, который на это настроен:\n- на нём разрешён общий доступ к файлам и принтерам, и его брандмауэр это пропускает;\n- у вашей учётной записи есть на нём права администратора. Если их нет, сканер попросит имя и пароль администратора того компьютера.\n\nНе каждое устройство это поддерживает: телефон, роутер, принтер, телевизор или интернет-радио этой командой не выключить.\n\nВключает компьютер по сети другая команда, \"Разбудить (WoL)\", если она разрешена в его настройках.";
        static string PowerArgs(string ip, string what) { return what + " /m \\\\" + ip + (what == "/a" ? "" : " /t 60 /d p:0:0"); }

        void Power(Device d, string what)
        {
            string ip = d.IpText, mac = d.Mac, host = d.HostName != "" ? d.HostName.Split('.')[0] : ip; uint num = d.Ip;      // до вопроса: пока он открыт, сканирование может перенести устройство на другой адрес
            string name = d.CustomName != "" ? d.CustomName + " (" + d.IpText + ")" : d.HostName != "" ? d.HostName + " (" + d.IpText + ")" : d.IpText;
            // Команда предъявляет тому компьютеру вход вашей учётной записи, поэтому шлём её только тому, кого человек сам признал своим
            if (d.CustomName == "" && !d.Answered) { Warn("Сначала дайте этому компьютеру имя (F2), если он ваш.\n\nWindows предъявит ему вашу учётную запись. Чужому или незнакомому устройству эту команду посылать нельзя."); return; }
            string act = what == "/s" ? "Выключить" : "Перезагрузить";
            if (what != "/a" && Theme.Say(this, act + " компьютер " + name + " через минуту?\n\nНесохранённые документы на нём пропадут. Для проверки прав Windows предъявит ему вашу учётную запись. Минуту можно передумать: правая кнопка, Выключить или перезагрузить, Отменить.", act + " компьютер", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            SendPower(name, host, ip, num, mac, what, null);
        }

        /// <summary>login null - от имени того, кто работает за этим компьютером. Отказали в доступе - Windows спрашивает имя и пароль администратора того компьютера, и команда уходит ещё раз.
        /// Адрес и MAC - те, что человек подтвердил: пока открыто окно входа, сканирование могло перенести устройство на другой адрес.</summary>
        void SendPower(string name, string host, string ip, uint num, string mac, string what, PowerLogin login)
        {
            lbStatus.Text = name + ": отправляю команду...";
            new Thread(() =>
            {
                int code = 0; string err; bool tried = login != null;
                try { err = mac == "" || Scanner.MacByRoute(num) != mac ? "На этом адресе сейчас не тот компьютер или он не отвечает. Просканируйте сеть заново (F5)." : RunPower(PowerArgs(ip, what), login, out code); }
                finally { if (login != null) login.Dispose(); }
                Ui(() =>
                {
                    if (err == "") { lbStatus.Text = name + (what == "/a" ? ": отменено" : what == "/s" ? ": выключится через минуту" : ": перезагрузится через минуту"); return; }
                    lbStatus.Text = name + ": команда не выполнена";
                    if (PowerLogin.Refused(code))
                    {
                        PowerLogin next;
                        try { next = PowerLogin.Ask(Handle, Lang.T("Выключить или перезагрузить"), PowerLogin.Why(code, tried, name), host, tried && code != 5 ? code : 0); }
                        catch (System.ComponentModel.Win32Exception ex) { Warn(name + ": команда не выполнена.\n\n" + ex.Message); return; }
                        if (next != null) SendPower(name, host, ip, num, mac, what, next); return;
                    }
                    Warn(name + ": команда не выполнена.\n\n" + err);
                });
            }) { IsBackground = true, Name = "power" }.Start();
        }

        static string RunPower(string args, PowerLogin login, out int code)
        {
            code = 0;
            try
            {
                if (login != null) { code = login.Run(Sys("shutdown.exe"), args); return code == -1 ? "Компьютер не ответил за минуту." : PowerSaid(code, ""); }
                Encoding oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                using (Process p = Process.Start(new ProcessStartInfo(Sys("shutdown.exe"), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, StandardErrorEncoding = oem }))
                {
                    var t = new StringBuilder(); p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (t) t.AppendLine(e.Data); }; p.BeginErrorReadLine();
                    if (!p.WaitForExit(60000)) { p.Kill(); return "Компьютер не ответил за минуту."; }
                    p.WaitForExit();
                    string said; lock (t) said = t.ToString().Trim();
                    code = p.ExitCode; return PowerSaid(code, said);
                }
            }
            catch (System.ComponentModel.Win32Exception ex) { return ex.Message; }
        }
        static string PowerSaid(int code, string said)
        {
            return code == 0 ? "" : code == 53 || code == 1722 ? "Компьютер не принимает такие команды: выключен, закрыт файрволом или это не Windows." : code == 1116 ? "Отменять нечего: выключение не запланировано." : said != "" ? said : new System.ComponentModel.Win32Exception(code).Message + " (" + code + ")";
        }

        // ---------- столбцы ----------
        int[] widths = new int[0];
        bool sizing;
        HashSet<int> Hidden(bool auto = true)
        {
            var h = new HashSet<int>();
            foreach (string value in (set.ViewHidden ?? "").Split(','))
            {
                int col;
                if (int.TryParse(value, out col) && col > 0 && col < ColNames.Length) h.Add(col);
            }
            if (!set.Compact) h.Add(16);
            else { h.Add(9); if (placeShown) h.Remove(12); else h.Add(12); }
            if (auto && !subShown) h.Add(SubCol);
            return h;
        }
        const int SubCol = 14; bool subShown;      // столбец "Подсеть" нужен, только когда в таблице есть устройства за роутером
        bool placeShown;
        void SubnetColumn()
        {
            bool subnet = devices.Any(d => d.Remote), place = Story.HasPlace(devices);
            if (subnet == subShown && place == placeShown) return;
            subShown = subnet;
            placeShown = place;
            if (Hidden().Contains(sortCol)) { sortCol = 0; sortDesc = false; }
            ApplyColumns();
        }

        void ArrangeColumns()
        {
            int[] order = set.ViewOrder;
            for (int i = 0; i < order.Length; i++) list.Columns[order[i]].DisplayIndex = i;
        }

        void SetupColumns()
        {
            manualWidths = set.ViewColumns != "";
            list.SizeChanged += delegate { if (!sizing) ApplyColumns(); };
            ApplyColumns();
            list.ColumnWidthChanging += (s, e) => { if (!sizing && Hidden().Contains(e.ColumnIndex)) { e.Cancel = true; e.NewWidth = 0; } };
            list.ColumnWidthChanged += (s, e) =>
            {
                if (sizing || Hidden().Contains(e.ColumnIndex)) return;
                // Ширину меняет и сама Windows (создание окна, масштаб): ручной считаем, только когда человек держит кнопку мыши.
                bool dragging = Control.MouseButtons != MouseButtons.None;
#if VIEW_TEST
                dragging |= dragForTest;
#endif
                if (!dragging) { if (list.IsHandleCreated) list.BeginInvoke((Action)ApplyColumns); return; }
                manualWidths = true;
                pinned[e.ColumnIndex] = true;
                widths[e.ColumnIndex] = Math.Max(20, list.Columns[e.ColumnIndex].Width);
                if (list.IsHandleCreated) list.BeginInvoke((Action)ApplyColumns);
            };
        }

        bool manualWidths;
#if VIEW_TEST
        internal bool dragForTest;      // испытания имитируют перетаскивание без мыши
#endif
        readonly bool[] pinned = new bool[ViewLayout.Names.Length];
        void StoreWidths()
        {
            if (manualWidths) set.ViewColumns = string.Join(",", widths.Select((x, i) => pinned[i] ? x : 0));
        }
        void SelectView(bool compact, bool reset)
        {
            if (!reset && set.Compact == compact) return;
            StoreWidths();
            set.Compact = compact;
            if (reset && !compact) set.PreviousOrder = set.FB1Details = false;
            ArrangeColumns();
            if (reset) { set.ViewHidden = compact ? ViewLayout.CompactHidden : "11"; set.ViewColumns = ""; }
            manualWidths = set.ViewColumns != "";
            widths = InitialWidths();
            ApplyColumns(); fitToolbar(); list.Invalidate(true); DarkList.Redraw(list);
            SaveSettings(); FitHeight();
        }

        void ApplyColumns()
        {
            if (sizing || list.IsDisposed) return;
            HashSet<int> h = Hidden();
            sizing = true;
            try
            {
                // ClientRectangle уже исключает видимые полосы и рамку. Пока меняются
                // ширины, горизонтальная полоса может вызвать появление вертикальной.
                for (int pass = 0; pass < 3; pass++)
                {
                    int room = list.ClientRectangle.Width;
                    int[] fit = ViewLayout.Fit(widths.Select((x, i) => h.Contains(i) ? 0 : x).ToArray(), room, pinned, k);
                    // Сначала освобождаем место, потом показываем новые столбцы.
                    for (int i = 0; i < widths.Length; i++)
                        if (list.Columns[i].Width > fit[i]) list.Columns[i].Width = fit[i];
                    for (int i = 0; i < widths.Length; i++)
                        if (list.Columns[i].Width < fit[i]) list.Columns[i].Width = fit[i];
                    if (room == list.ClientRectangle.Width) break;
                }
            }
            finally { sizing = false; }
        }

        void FlipMac()
        {
            Macs.Colon = set.MacColon = !Macs.Colon; SaveSettings(); Rebuild(); list.Invalidate(true); DarkList.Redraw(list);
            lbStatus.Text = "MAC показывается и копируется через " + (Macs.Colon ? "двоеточие: AA:BB:CC:DD:EE:FF" : "тире: AA-BB-CC-DD-EE-FF");
        }

        void FillColumns(ToolStripItemCollection m)
        {
            m.Clear(); HashSet<int> h = Hidden(false);
            m.Add(new ToolStripMenuItem("MAC через двоеточие", null, delegate { FlipMac(); }) { Checked = Macs.Colon }); m.Add("-");
            foreach (int i in list.Columns.Cast<ColumnHeader>().OrderBy(c => c.DisplayIndex).Select(c => c.Index).Where(i => i > 0 && (set.Compact ? i != 12 && i != 9 : i != 16) && (i != SubCol || subShown)))
            {
                int n = i;
                m.Add(new ToolStripMenuItem(ColNames[i], null, delegate { if (!h.Remove(n)) h.Add(n); set.ViewHidden = string.Join(",", h.Where(x => !set.Compact || x != 12).OrderBy(x => x).Select(x => x.ToString()).ToArray()); ApplyColumns(); SaveSettings(); }) { Checked = !h.Contains(i) });
            }
        }

        // Щелчок правой кнопкой по заголовкам столбцов
        bool OverHeader() { Point p = list.PointToClient(Cursor.Position); return list.ClientRectangle.Contains(p) && p.Y < (rows.Count > 0 && list.TopItem != null ? list.TopItem.Bounds.Top : (int)(24 * k)); }
    }
}
