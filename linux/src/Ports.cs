// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Порты управляемого свича для Linux: окно подключения и всё, что главное окно делает с портами. Чтение - в общем Snmp.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KdgNetScanner
{
    /// <summary>Адрес и слово доступа вводит человек. После удачного чтения окно закрывается само.</summary>
    class SwitchWindow : Sub
    {
        public Switch Result; public string Word = ""; public bool Keep; public uint Forget; public uint[] Wake = new uint[0];
        readonly AutoCompleteBox at = new AutoCompleteBox { MinWidth = 300, MinimumPrefixLength = 0, FilterMode = AutoCompleteFilterMode.None }; readonly TextBox word = new TextBox { PasswordChar = '\u25CF', MaxLength = 64, MinWidth = 300 };
        readonly CheckBox keep = new CheckBox { Content = "Запомнить и читать порты после каждого сканирования", IsChecked = true }, show = new CheckBox { Content = "Показать слово" };
        readonly Button go, drop; readonly TextBlock state = Text(""), who = Text(""); readonly StackPanel links = new StackPanel(); readonly List<SwitchKey> saved; readonly List<Device> ask; volatile bool gone;
        static TextBlock Text(string s) { return new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap }; }

        public SwitchWindow(Window on, List<Device> near, List<SwitchKey> keys, List<Device> gear) : base(on, "Порты управляемого свича", 560, 100)
        {
            saved = keys; ask = gear; Height = double.NaN; SizeToContent = SizeToContent.Height; CanResize = false; go = Act("Прочитать порты", Go); go.IsDefault = true; drop = Act("Забыть", () => { Forget = Chosen().Ip; Close(true); });
            var t = new StackPanel { Margin = new Thickness(16, 12), Spacing = 8 };
            t.Children.Add(Text("Управляемый свич знает, что подключено к каждому его порту и с какой скоростью. Сканер прочитает это и покажет на карте. В самом свиче он ничего не меняет.\n\nВ настройках свича должен быть включён SNMP, версия 2c, с доступом только на чтение. Слово доступа (community) вы придумываете сами и задаёте там же."));
            t.Children.Add(Link("Что это, зачем нужно и как включить", Help)); t.Children.Add(who);
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*"), RowDefinitions = new RowDefinitions("Auto,6,Auto") }; Action<Control, int, int> put = (c, x, y) => { c.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(c, x); Grid.SetRow(c, y); g.Children.Add(c); };
            put(Text("Адрес свича:"), 0, 0); put(at, 1, 0); put(Text("Слово доступа:"), 0, 2); put(word, 1, 2); t.Children.Add(g); t.Children.Add(show); t.Children.Add(keep);
            t.Children.Add(Text("Слово доступа передаётся по сети открыто, поэтому не берите свой пароль. На этом компьютере оно хранится зашифрованным, а ключ лежит в файле, который может читать только ваша учётная запись."));
            t.Children.Add(state); t.Children.Add(links); t.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { drop, go, Act("Закрыть", Close) } }); Content = t;
            List<string> l = keys.Select(x => Net.ToText(x.Ip)).Concat(near.Select(d => d.IpText)).Distinct().ToList(); at.ItemsSource = l; at.GotFocus += delegate { if (l.Count > 1) at.IsDropDownOpen = true; };
            at.TextChanged += delegate { Known(); }; word.TextChanged += delegate { Known(); }; show.IsCheckedChanged += delegate { word.PasswordChar = show.IsChecked == true ? '\0' : '\u25CF'; }; if (l.Count > 0) at.Text = l[0]; Known();
            Opened += delegate { Survey(); Dispatcher.UIThread.Post(() => { if (string.IsNullOrEmpty(at.Text)) at.Focus(); else if (Chosen() == null) word.Focus(); else go.Focus(); }, DispatcherPriority.Background); }; Closed += delegate { gone = true; };
        }
        void Help() { uint ip; Device d = Net.TryParse(at.Text, out ip) ? ask.FirstOrDefault(x => x.Ip == ip) : null; new LearnWindow(this, Learn.NameOf(d), "ports").ShowDialog(this); }
        void Ui(Action a) { Dispatcher.UIThread.Post(() => { if (!gone) a(); }); }

        /// <summary>Сменилось ли подключение: слово доступа чужому свичу не отправляем и прочитанное в прежней сети не берём.</summary>
        public Func<bool> Elsewhere = () => false;

        void Survey()
        {
            List<Device> l = ask.Where(d => SwitchKey.Near(d.Ip)).Take(32).ToList();
            if (l.Count == 0) { who.Text = "Сетевое оборудование в списке пока не найдено. Сначала нажмите в главном окне \"Сканировать\"."; return; }
            who.Text = "Проверяю, какие устройства умеют рассказывать о портах..."; string was = at.Text;
            new Thread(() =>
            {
                HashSet<uint> yes = SwitchPorts.Speak(l, () => gone);
                Ui(() => { who.Text = SwitchPorts.Report(l, yes); Device d = l.FirstOrDefault(x => yes.Contains(x.Ip)); if (d != null && saved.Count == 0 && string.IsNullOrEmpty(word.Text) && at.Text == was && at.IsEnabled) at.Text = d.IpText; });
            }) { IsBackground = true, Name = "snmp?" }.Start();
        }

        SwitchKey Chosen() { uint ip; return Net.TryParse(at.Text, out ip) ? saved.FirstOrDefault(x => x.Ip == ip) : null; }
        void Known() { bool has = Chosen() != null; string w = word.Text ?? ""; drop.IsVisible = has; links.Children.Clear(); state.Text = has && w == "" ? "Слово для этого свича сохранено, вводить его снова не нужно." : SwitchPorts.Odd(w); }

        /// <summary>Слово не введено: где его искать в настройках свича.</summary>
        void Where(uint ip)
        {
            Device d = ask.FirstOrDefault(x => x.Ip == ip); bool safe = d != null && d.Ports.Contains(443); string url = (safe ? "https://" : "http://") + Net.ToText(ip);
            state.Text = "Слово доступа вы придумываете сами. Сначала впишите его в настройках свича: раздел SNMP, пункт Communities (SNMP бывает отдельным разделом или внутри Management, System, Administration, Security). Потом введите то же слово здесь.";
            links.Children.Clear(); links.Children.Add(Link("Как его задать", Help)); if (safe || d != null && d.Ports.Contains(80)) links.Children.Add(Link("Открыть настройки свича", async () => { if (!await Tool.Open(url)) state.Text = "Браузер не открылся. Адрес страницы свича: " + url; }));
        }

        void Go()
        {
            uint ip; SwitchKey old = Chosen(); string w = word.Text ?? ""; bool typed = w != ""; links.Children.Clear();
            if (!Net.TryParse(at.Text, out ip)) { state.Text = "Нужен адрес вида 192.168.1.2"; at.Focus(); return; }
            if (!SwitchKey.Near(ip)) { state.Text = "Это адрес не домашней и не офисной сети. Слово доступа передаётся открыто, поэтому в интернет сканер его не отправляет."; at.Focus(); return; }
            if (!typed && old != null) w = old.Word; if (w == "") { if (old == null) Where(ip); else state.Text = "Сохранённое слово прочитать не удалось, введите его ещё раз."; word.Focus(); return; }
            Action<bool> lockAll = on => go.IsEnabled = drop.IsEnabled = at.IsEnabled = word.IsEnabled = on; lockAll(false); state.Text = "Читаю порты...";
            new Thread(() =>
            {
                Switch r = null; string err = "";
                try
                {
                    string mac = SwitchPorts.MacOf(ip);      // сохранённое слово - только тому же свичу
                    if (!typed && (mac == "" || mac != old.Mac)) throw new SnmpException("По этому адресу сейчас не тот свич, для которого сохранено слово, или он не отвечает. Если свич заменён, введите слово ещё раз.");
                    SwitchPorts.Wake(Wake); string again = SwitchPorts.MacOf(ip);      // пока ждали, сеть могла смениться
                    if (Elsewhere() || (typed ? mac != "" && again != "" && again != mac : again != old.Mac)) throw new SnmpException(Why.Lost);
                    r = Snmp.Read(ip, w, () => gone || Elsewhere()); r.Mac = mac; if (Elsewhere()) { r = null; throw new SnmpException(Why.Lost); }
                }
                catch (OperationCanceledException) { } catch (SnmpException ex) { err = ex.Message; } catch (Exception ex) { Debug.WriteLine(ex); err = "Не получилось: " + ex.Message; }
                Ui(() => { lockAll(true); state.Text = r == null && typed && SwitchPorts.Odd(w) != "" ? err + " " + SwitchPorts.Odd(w) : err; if (r == null) return; Result = r; Word = w; Keep = keep.IsChecked == true; Close(true); });
            }) { IsBackground = true, Name = "snmp" }.Start();
        }
    }

    partial class MainWindow
    {
        List<Switch> switches = new List<Switch>(); List<Nic> cards = new List<Nic>();
        Adapter Here1 { get { return nets.SelectedItem as Adapter; } }

        /// <summary>Окно подключения. true - порты прочитаны.</summary>
        async System.Threading.Tasks.Task<bool> AskSwitch(Window over)
        {
            List<SwitchKey> keys = SwitchKey.Parse(set.Switches); Adapter a = Here1; List<Device> gear = devices.Where(d => !d.Remote && d.Online && d.Ip != 0 && NetMap.Class(d) == "Сетевое оборудование").OrderBy(d => d.Ip).ToList();
            List<Device> near = gear.Where(d => a == null || d.Ip != a.Gateway).OrderBy(d => Kind.Guess(d).Contains("точка") || d.What == "Точка Wi-Fi" ? 1 : 0).ThenBy(d => d.Ip).ToList();
            var f = new SwitchWindow(over, near, keys, gear) { Wake = devices.Where(d => !d.Remote && d.Online && d.Ip != 0).Select(d => d.Ip).ToArray(), Elsewhere = NetGuard() }; await f.ShowDialog<bool?>(over);
            if (f.Forget != 0) { keys.RemoveAll(x => x.Ip == f.Forget); switches.RemoveAll(x => x.Ip == f.Forget); KeepKeys(keys); FillPorts(); return false; }
            if (f.Result == null || f.Elsewhere()) return false;
            // Прежнее слово убираем, только когда новое уже зашифровано
            try { SwitchKey now = f.Keep && f.Result.Mac != "" ? new SwitchKey { Ip = f.Result.Ip, Mac = f.Result.Mac, Secret = SwitchKey.Hide(f.Word) } : null; if (now != null || !f.Keep) keys.RemoveAll(x => x.Ip == f.Result.Ip); if (now != null) keys.Insert(0, now); } catch (Exception ex) { await Ask.Say(over, "Порты прочитаны, но запомнить слово не удалось:\n" + ex.Message); }
            KeepKeys(keys); Took(f.Result);
            if (f.Keep && f.Result.Mac == "") await Ask.Say(over, "Порты прочитаны, но запомнить этот свич нельзя.\n\nОн в другой сети, за роутером, и сканер не видит его MAC. А без этого нельзя проверить, что слово доступа получает тот же самый свич.");
            return true;
        }
        void KeepKeys(List<SwitchKey> l) { set.Switches = SwitchKey.ToText(l); try { set.Save(); } catch (Exception ex) { Say("Настройки не сохранены:\n" + ex.Message); } }

        void Took(Switch s) { switches = switches.Where(x => x.Ip != s.Ip).Concat(new[] { s }).OrderBy(x => x.Ip).ToList(); FillPorts(); }
        void FillPorts() { SwitchPorts.Fill(devices, Recent(), cards); Rebuild(); if (map != null) map.Fresh(); }
        /// <summary>Для советов годятся только свежие данные: за четверть часа кабель могли переткнуть. На карте остаются и прежние, там написано время чтения.</summary>
        List<Switch> Recent() { return switches.Where(x => DateTime.Now - x.When < TimeSpan.FromMinutes(15)).ToList(); }
        /// <summary>Запомненные свичи, которые сейчас видны под своим MAC. Слово уходит только им: в чужой сети по этому адресу может оказаться другое устройство.</summary>
        List<SwitchKey> Near() { return SwitchKey.Parse(set.Switches).Where(x => x.Mac != "" && SwitchKey.Near(x.Ip) && devices.Any(d => !d.Remote && d.Online && d.Ip == x.Ip && d.Mac == x.Mac)).ToList(); }

        /// <summary>Не из главного потока. Возвращает прочитанные, в silent - адреса не ответивших.</summary>
        List<Switch> ReadAll(List<SwitchKey> l, Func<bool> stop, List<string> silent)
        {
            var r = new List<Switch>(); int at = turn;      // ответ из прежней сети не показываем
            foreach (SwitchKey x in l)
                try { string w = x.Word; if (w == "" || SwitchPorts.MacOf(x.Ip) != x.Mac) throw new SnmpException("не тот свич"); Switch s = Snmp.Read(x.Ip, w, stop); s.Mac = x.Mac; r.Add(s); Ui(() => { if (at == turn) Took(s); }); }
                catch (OperationCanceledException) { return r; } catch (Exception ex) { Debug.WriteLine(ex); silent.Add(Net.ToText(x.Ip)); }
            return r;
        }

        /// <summary>После сканирования: ушедшие свичи забываем, запомненные читаем заново.</summary>
        void ReadSwitches(Action then)
        {
            switches = switches.Where(s => devices.Any(d => !d.Remote && d.Online && d.Ip == s.Ip && (s.Mac == "" || d.Mac == s.Mac))).ToList(); FillPorts(); List<SwitchKey> l = Near(); if (l.Count == 0) { then(); return; } int at = turn;
            new Thread(() =>
            {
                var silent = new List<string>(); ReadAll(l, () => at != turn, silent);
                Ui(() => { if (at != turn) return; then(); if (silent.Count == 0) return; switches = switches.Where(s => !silent.Contains(Net.ToText(s.Ip))).ToList(); FillPorts(); state.Text += ". Порты свича " + string.Join(", ", silent) + " не прочитаны: он не ответил"; });
            }) { IsBackground = true, Name = "ports" }.Start();
        }
    }
}
