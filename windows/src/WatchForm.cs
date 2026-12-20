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
        readonly Panel warnRow = new Panel { Dock = DockStyle.Top, Visible = false, Name = "warn" }; string warnKey = ""; bool warnSet;
        readonly FlowLayoutPanel warnSide = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        readonly CheckBox warnOne = new CheckBox { Text = Hints.This, AutoSize = true, Name = "warnOne" }, warnAll = new CheckBox { Text = Hints.All, AutoSize = true, Name = "warnAll" };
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
            watchTimer.Tick += delegate { if (set.Watch && DateTime.Now >= watchNext) WatchNow(); };
            warnRow.Height = (int)(26 * k); foreach (CheckBox c in new[] { warnOne, warnAll }) c.Margin = new Padding((int)(8 * k), (int)(4 * k), 0, 0);
            var shut = new Label { Text = "\u2715", AutoSize = true, Cursor = Cursors.Hand, AccessibleName = "Закрыть", AccessibleRole = AccessibleRole.PushButton, Margin = new Padding((int)(10 * k), (int)(5 * k), (int)(8 * k), 0) }; shut.Click += delegate { warnRow.Visible = false; };
            warnSide.Controls.AddRange(new Control[] { warnOne, warnAll, shut }); warnRow.Controls.Add(warnBar); warnRow.Controls.Add(warnSide);
            warnOne.CheckedChanged += delegate { if (!warnSet) return; Tips.Mute(warnKey, true); warnRow.Visible = false; HintsChanged(); lbStatus.Text = "Эта подсказка отключена. " + Hints.Back; };
            warnAll.CheckedChanged += delegate { if (!warnSet) return; Tips.Quiet = true; warnRow.Visible = false; HintsChanged(); lbStatus.Text = "Подсказки отключены. " + Hints.Back; };
            warnBar.Padding = new Padding((int)(6 * k), 0, 0, 0);
            warnBar.Click += delegate { ShowTips(); };
            Resize += delegate { if (WindowState == FormWindowState.Minimized) { if (set.Watch && tray != null) Hide(); } else wasMax = WindowState == FormWindowState.Maximized; };
        }

        void Watch()
        {
            watchItem.Checked = set.Watch; watchTimer.Enabled = set.Watch;
            if (!set.Watch) { DropTray(); watchNext = DateTime.MaxValue; return; }
            if (tray == null)
            {
                var m = new ContextMenuStrip();
                m.Items.Add(Item("Открыть", delegate { trayPick = null; Reveal(); })); m.Items.Add(Item("Выход", delegate { Close(); }));
                tray = new NotifyIcon { Icon = Icon, Text = App.Title + ": следит за сетью", ContextMenuStrip = m, Visible = true };
                tray.DoubleClick += delegate { trayPick = null; Reveal(); };
                tray.BalloonTipClicked += delegate { Reveal(); };
            }
            // Сравнивать можно только с уже известной сетью, поэтому сначала обычное сканирование
            if (scannedOnce) watchNext = DateTime.Now;
            else if (scanner == null) { if (tabs.Current >= TabBlue) tabs.Current = 0; StartScan(); }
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
            if (tray == null || Tips.Off(key)) return;
            if (!Notice.Busy()) { Notice.Pop(Font, k, title, text, Tips, key, () => { trayPick = d; Reveal(); }, HintsChanged); return; }
            trayPick = d; tray.ShowBalloonTip(10000, Lang.T(title), Lang.T(text), ToolTipIcon.Info);
        }

        // Тихий проход: только кто отвечает на ARP, без портов и имён. Полная проверка достаётся лишь новым
        void WatchNow()
        {
            if (watchBusy || scanner != null) return;
            // Сеть ещё не просмотрена целиком: первое сканирование остановили или компьютер перешёл в другую сеть
            if (!scannedOnce) { watchNext = DateTime.Now.AddMinutes(5); ScanQuiet(); return; }
            watchBusy = true; watchNext = DateTime.MaxValue; AskDhcp();
            uint a = scanFrom, b = scanTo; int run = era; var sc = new Scanner(set); sweeper = sc;
            new Thread(() =>
            {
                Dictionary<uint, string> up = null;
                var asked = new HashSet<uint>();
                try { up = sc.Sweep(a, b, asked); } catch (Exception ex) { Debug.WriteLine(ex); }
                Ui(() =>
                {
                    watchBusy = false; if (run == era || watchNext == DateTime.MaxValue) watchNext = DateTime.Now.AddMinutes(5);
                    if (run == era && up != null && up.Count > 0 && scanner == null && set.Watch) { swept = asked; OnSweep(up); }      // за это время сеть не сменилась и нового сканирования не было
                });
            }) { IsBackground = true, Name = "watch" }.Start();
        }

        void OnSweep(Dictionary<uint, string> up)
        {
            var look = new List<uint>();
            foreach (KeyValuePair<uint, string> x in up)
            {
                CheckClash(x.Key, x.Value);
                Device d = devices.FirstOrDefault(y => y.Ip == x.Key && y.Mac == x.Value);
                if (d == null) look.Add(x.Key); else See(d);
            }
            foreach (Device d in devices.Where(y => y.Online && y.Ip >= scanFrom && y.Ip <= scanTo))
            {
                string m;
                if (!swept.Contains(d.Ip)) continue;
                if (up.TryGetValue(d.Ip, out m)) { if (m != d.Mac) d.Online = false; }
                else if (++d.Missed >= 3) d.Online = false;        // телефон засыпает и пропускает одну-две проверки
            }
            dirty = true;
            if (look.Count == 0) { Rebuild(); SaveList(); return; }
            watchRun = true; Run(look, false);
            seen.UnionWith(up.Keys);      // прежние адреса живы: второй адрес той же карты - это не переезд
        }

        /// <summary>Устройство сейчас в сети.</summary>
        static void See(Device d) { d.Online = d.Checked = true; d.Missed = 0; d.LastSeen = DateTime.Now; d.Visits = Visits.Add(d.Visits, d.LastSeen); }

        void AfterScan(List<Device> fresh, bool home, bool stopped)
        {
            ShowDhcp();      // теперь известно, как зовётся раздатчик
            if (rangeScan && !stopped && scanEra == era) scannedOnce = true;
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
            string g = Kind.Up(d.Guess);
            return d.IpText + ": " + (g != "" ? g : d.HostName != "" ? d.HostName : Kind.IsRandom(d.Mac) ? "похоже на телефон или планшет" : d.Vendor != "" ? d.Vendor : "что это, неясно");
        }

        // ---------- предупреждения ----------
        void Alarm(Tip t)
        {
            if (warned.ContainsKey(t.Key)) return;
            t.When = DateTime.Now; warned[t.Key] = t;
            if (!Tips.Off(t.Key))
            {
                warnKey = t.Key; warnSet = false; warnOne.Checked = warnAll.Checked = false; warnSet = true;
                warnBar.Text = t.Title + ". Нажмите, чтобы узнать, что сделать."; warnRow.BackColor = Theme.NewRow; warnRow.ForeColor = Theme.NewText; foreach (Control c in new Control[] { warnBar, warnSide, warnOne, warnAll }) { c.BackColor = Theme.NewRow; c.ForeColor = Theme.NewText; } warnRow.Visible = true;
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
            Facts f = Known(); int run = era; bool ask = !Tips.Quiet && new[] { "learnports", "learncable" }.Any(x => !Learned().Contains(x) && !Tips.Muted(x));      // всё уже прочитано или отключено - оборудование не опрашиваем
            new Thread(() =>
            {
                List<Tip> l = null;
                try { if (ask) f.AskGear(() => IsDisposed); f.Cards = Advice.Cards(); l = Advice.Of(f); } catch (Exception ex) { Debug.WriteLine(ex); }
                if (l != null) Ui(() => { if (run != era) return; cards = f.Cards; FillPorts(); foreach (Tip t in l.Where(x => x.Weight == Weight.Bad)) Alarm(t); CountTips(l); });
            }) { IsBackground = true, Name = "tips" }.Start();
        }

        void ShowTips()
        {
            warnRow.Visible = false;
            // Ошибки самого компьютера проверяются заново, а одинаковые адреса и второй раздатчик замечает только слежение
            using (var w = new AdviceForm(Font, Icon, k, () => { foreach (string x in warned.Keys.Where(x => !x.StartsWith("ip") && !x.StartsWith("dhcp")).ToArray()) warned.Remove(x); int at = turn, at2 = airTurn; Facts f = Known(); f.Same = () => at == turn && at2 == airTurn; return f; }, l => CountTips(l), AskSwitch, Tips)) w.ShowDialog(this);
            HintsChanged();
            // О возможностях напоминаем один раз: прочитанные в счётчике больше не появляются
            string[] fresh = tipsNow.Where(t => t.Weight == Weight.New).Select(t => t.Key).Except(Learned()).ToArray();
            if (fresh.Length > 0) { set.Learned = string.Join(",", Learned().Concat(fresh).Where(x => x != "").ToArray()); SaveSettings(); CountTips(null); }
        }

        void CheckClash(uint ip, string mac)
        {
            string[] two = clash.See(ip, mac, DateTime.Now);
            if (two == null) return;
            Func<string, string> who = m => { Device d = memory.FirstOrDefault(x => x.Mac == m); string n = d == null ? "" : d.CustomName != "" ? d.CustomName : Kind.Up(d.Guess), v = Oui.Find(m); return Macs.Show(m) + (n != "" ? " (" + n + ")" : v != "" ? " " + v : ""); };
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
            lbDhcp.Text = said == "" ? why == "" ? "Кто раздаёт адреса: проверяю..." : "Кто раздаёт адреса: неизвестно" : "Адреса раздаёт: " + string.Join(", ", said.Split(new[] { ", " }, StringSplitOptions.None).Select(x =>
            {
                Device d = devices.FirstOrDefault(y => y.IpText == x); string n = d == null ? "" : d.CustomName != "" ? d.CustomName : Base.KindOf(d.Guess) == "" ? "" : Kind.Up(d.Guess);
                return x + (n == "" ? "" : " (" + (n.Length > 30 ? n.Substring(0, 30) + "..." : n) + ")");
            }).ToArray());
            lbDhcp.IsLink = (said == "" || win) && why != "";
            lbDhcp.ToolTipText = Theme.Fold(Lang.T(win ? "По данным Windows: он выдал адрес этому компьютеру. Есть ли в сети второй раздатчик, сейчас не видно" + (why == "" ? "" : ": " + why + ". Нажмите, чтобы узнать больше") : lbDhcp.IsLink ? "Причина: " + why + ". Нажмите, чтобы узнать больше" : "Раздатчик адресов (DHCP): кто выдаёт устройствам адреса в вашей сети. Обычно это роутер, и он один"));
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
            Func<string, string> who = x => { Device d = devices.FirstOrDefault(y => y.IpText == x); string n = d == null ? "" : d.CustomName != "" ? d.CustomName : Kind.Up(d.Guess); return x + (n == "" ? "" : " (" + n + ")"); };
            Alarm(new Tip { Key = "dhcp" + string.Join(",", l), Title = "В сети несколько раздатчиков адресов (DHCP): " + l.Length, See = string.Join(", ", l.Select(who).ToArray()) + ". Обычно адреса раздаёт только роутер. Когда раздатчиков два, часть устройств может оставаться без интернета.", Why = "к сети подключили ещё один роутер.", Do = "Во втором роутере выключите DHCP или включите режим точки доступа." });
        }

        // ---------- управление своим ПК ----------
        static readonly Regex Login = new Regex(@"^[A-Za-z\d_][A-Za-z\d_.-]{0,31}\z");

        void Ssh(Device d)
        {
            string exe = Sys(@"OpenSSH\ssh.exe");
            if (!File.Exists(exe)) { Warn("В этой Windows нет программы SSH. Её можно добавить: Параметры, Приложения, Дополнительные компоненты, Клиент OpenSSH."); return; }
            string[] v = Ask("Вход по SSH: " + d.IpText, new[] { "Имя пользователя:" }, new[] { set.SshUser }, x => Login.IsMatch(x[0].Trim()) ? null : "Имя пользователя: латинские буквы, цифры, точка, дефис и подчёркивание");
            if (v == null) return;
            set.SshUser = v[0].Trim(); SaveSettings();
            Start(Sys("cmd.exe"), SshArgs(exe, set.SshUser, d.IpText));      // пароль спросит сам ssh в своём окне
        }
        static string SshArgs(string exe, string user, string ip) { return "/k \"\"" + exe + "\" " + user + "@" + ip + "\""; }

        // Только чужой для этого окна компьютер с Windows. Свой узнаём по адресу: назвать его человек мог как угодно
        static bool CanPower(Device d)
        {
            string g = d.Answered ? d.What : Kind.Guess(d);      // ответам с других ПК здесь не верим
            return d.Online && d.Ports.Contains(445) && !d.Ports.Contains(5001) && !Net.Adapters().Any(a => a.Ip == d.Ip) && new[] { "компьютер", "ноутбук", "сервер" }.Any(x => g.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static string PowerArgs(string ip, string what) { return what + " /m \\\\" + ip + (what == "/a" ? "" : " /t 60 /d p:0:0"); }

        void Power(Device d, string what)
        {
            string name = d.CustomName != "" ? d.CustomName + " (" + d.IpText + ")" : d.HostName != "" ? d.HostName + " (" + d.IpText + ")" : d.IpText;
            // Команда предъявляет тому компьютеру вход вашей учётной записи, поэтому шлём её только тому, кого человек сам признал своим
            if (d.CustomName == "" && !d.Answered) { Warn("Сначала дайте этому компьютеру имя (F2), если он ваш.\n\nWindows предъявит ему вашу учётную запись. Чужому или незнакомому устройству эту команду посылать нельзя."); return; }
            string act = what == "/s" ? "Выключить" : "Перезагрузить";
            if (what != "/a" && Theme.Say(this, act + " компьютер " + name + " через минуту?\n\nНесохранённые документы на нём пропадут. Для проверки прав Windows предъявит ему вашу учётную запись. Минуту можно передумать: правая кнопка, Выключить или перезагрузить, Отменить.", act + " компьютер", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            string ip = d.IpText, mac = d.Mac; uint num = d.Ip; lbStatus.Text = name + ": отправляю команду...";
            new Thread(() =>
            {
                string err = mac == "" || Scanner.MacAt(num) != mac ? "На этом адресе сейчас не тот компьютер или он не отвечает. Просканируйте сеть заново (F5)." : RunPower(PowerArgs(ip, what));
                Ui(() => { if (err == "") lbStatus.Text = name + (what == "/a" ? ": отменено" : what == "/s" ? ": выключится через минуту" : ": перезагрузится через минуту"); else { lbStatus.Text = name + ": команда не выполнена"; Warn(name + ": команда не выполнена.\n\n" + err); } });
            }) { IsBackground = true, Name = "power" }.Start();
        }

        static string RunPower(string args)
        {
            try
            {
                Encoding oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                using (Process p = Process.Start(new ProcessStartInfo(Sys("shutdown.exe"), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, StandardErrorEncoding = oem }))
                {
                    var t = new StringBuilder(); p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (t) t.AppendLine(e.Data); }; p.BeginErrorReadLine();
                    if (!p.WaitForExit(60000)) { p.Kill(); return "Компьютер не ответил за минуту."; }
                    p.WaitForExit();
                    string said; lock (t) said = t.ToString().Trim();
                    return p.ExitCode == 0 ? "" : p.ExitCode == 5 ? "Отказано в доступе. Нужна учётная запись администратора с тем же именем и паролем на том компьютере." : p.ExitCode == 53 || p.ExitCode == 1722 ? "Компьютер не принимает такие команды: выключен, закрыт файрволом или это не Windows." : p.ExitCode == 1116 ? "Отменять нечего: выключение не запланировано." : said != "" ? said : "Код ошибки " + p.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception ex) { return ex.Message; }
        }

        // ---------- столбцы ----------
        int[] widths = new int[0];
        bool sizing;
        HashSet<int> Hidden() { return new HashSet<int>((set.Hidden ?? "").Split(',').Select(x => { int v; return int.TryParse(x, out v) ? v : -1; }).Where(v => v > 0 && v < ColNames.Length)); }

        void SetupColumns()
        {
            widths = list.Columns.Cast<ColumnHeader>().Select(c => c.Width).ToArray();
            ApplyColumns();
            list.ColumnWidthChanging += (s, e) => { if (!sizing && Hidden().Contains(e.ColumnIndex)) { e.Cancel = true; e.NewWidth = 0; } };
            list.ColumnWidthChanged += (s, e) => { if (!sizing && !Hidden().Contains(e.ColumnIndex)) widths[e.ColumnIndex] = Math.Max(20, list.Columns[e.ColumnIndex].Width); };
        }

        void ApplyColumns()
        {
            HashSet<int> h = Hidden(); sizing = true;
            for (int i = 0; i < widths.Length; i++) { int w = h.Contains(i) ? 0 : widths[i]; if (list.Columns[i].Width != w) list.Columns[i].Width = w; }
            sizing = false;
        }

        void FlipMac()
        {
            Macs.Colon = set.MacColon = !Macs.Colon; SaveSettings(); Rebuild(); list.Invalidate(true); DarkList.Redraw(list);
            lbStatus.Text = "MAC показывается и копируется через " + (Macs.Colon ? "двоеточие: AA:BB:CC:DD:EE:FF" : "тире: AA-BB-CC-DD-EE-FF");
        }

        void FillColumns(ToolStripItemCollection m)
        {
            m.Clear(); HashSet<int> h = Hidden();
            m.Add(new ToolStripMenuItem("MAC через двоеточие", null, delegate { FlipMac(); }) { Checked = Macs.Colon }); m.Add("-");
            foreach (int i in list.Columns.Cast<ColumnHeader>().OrderBy(c => c.DisplayIndex).Select(c => c.Index).Where(i => i > 0))
            {
                int n = i;
                m.Add(new ToolStripMenuItem(ColNames[i], null, delegate { if (!h.Remove(n)) h.Add(n); set.Hidden = string.Join(",", h.OrderBy(x => x).Select(x => x.ToString()).ToArray()); ApplyColumns(); SaveSettings(); }) { Checked = !h.Contains(i) });
            }
        }

        // Щелчок правой кнопкой по заголовкам столбцов
        bool OverHeader() { Point p = list.PointToClient(Cursor.Position); return list.ClientRectangle.Contains(p) && p.Y < (rows.Count > 0 && list.TopItem != null ? list.TopItem.Bounds.Top : (int)(24 * k)); }
    }
}
