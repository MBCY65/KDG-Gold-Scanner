// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Окно подключения к управляемому свичу и всё, что главное окно делает с его портами.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Адрес и слово доступа вводит человек. После удачного чтения окно закрывается само.</summary>
    class SwitchForm : Form
    {
        public Switch Result; public string Word = ""; public bool Keep; public uint Forget;
        readonly ComboBox at = new ComboBox { Name = "at", AccessibleName = "Адрес свича" }; readonly TextBox word = new TextBox { UseSystemPasswordChar = true, MaxLength = 64, Name = "word", AccessibleName = "Слово доступа" };
        readonly CheckBox keep = new CheckBox { Text = "Запомнить и читать порты после каждого сканирования", AutoSize = true, Checked = true, Name = "keep" }, show = new CheckBox { Text = "Показать слово", AutoSize = true, Name = "show" };
        readonly Button go = new Button { Text = "Прочитать порты", AutoSize = true, Name = "go" }, drop = new Button { Text = "Забыть", AutoSize = true, Name = "drop" }; readonly LinkLabel state = new LinkLabel { AutoSize = true, Name = "state" };
        readonly List<SwitchKey> saved; volatile bool gone;

        readonly LinkLabel more = new LinkLabel { Text = "Что это, зачем нужно и как включить", AutoSize = true, Name = "more" }; readonly Label who = new Label { AutoSize = true, Name = "who" };
        readonly List<Device> ask;

        public SwitchForm(Font font, Icon icon, float k, List<Device> near, List<SwitchKey> keys, List<Device> gear)
        {
            saved = keys; ask = gear; Func<int, int> z = v => (int)(v * k); int wide = z(470);
            Text = "Порты управляемого свича"; Font = font; Icon = icon; FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(z(12)) };
            Func<string, Label> text = s => new Label { Text = s, AutoSize = true, MaximumSize = new Size(wide, 0), Margin = new Padding(3, 0, 3, z(10)) };
            Action<Control, int> whole = (c, row) => { t.Controls.Add(c, 0, row); t.SetColumnSpan(c, 2); };
            var top = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty }; who.MaximumSize = new Size(wide, 0); who.MinimumSize = new Size(0, z(64)); who.Margin = new Padding(3, 0, 3, z(10)); more.Margin = new Padding(3, 0, 3, z(10));
            Action help = () => { uint ip; Device d = Net.TryParse(at.Text, out ip) ? ask.FirstOrDefault(x => x.Ip == ip) : null; using (var h = new SnmpHelp(Font, Icon, k, Learn.NameOf(d))) h.ShowDialog(this); };
            more.LinkClicked += delegate { help(); };
            // Ссылки есть только в подсказке о слове доступа, остальные сообщения - обычный текст
            state.Links.Clear(); state.TextChanged += delegate { state.Links.Clear(); string tr = Lang.T(state.Text); if (tr != state.Text) state.Text = tr; };      // перевод здесь: места ссылок считаются по уже переведённому тексту
            state.LinkClicked += (s, e) => { var url = e.Link.LinkData as string; if (url == null) { help(); return; } try { using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { } } catch (System.ComponentModel.Win32Exception) { state.Text = "Браузер не открылся. Адрес страницы свича: " + url; } };
            Action<Control, int> first = (c, row) => { top.Controls.Add(c); if (top.Parent == null) { top.Controls.Add(more); top.Controls.Add(who); whole(top, 0); } };
            first(text("Управляемый свич знает, что подключено к каждому его порту и с какой скоростью. Сканер прочитает это и покажет на карте. В самом свиче он ничего не меняет.\n\nВ настройках свича должен быть включён SNMP, версия 2c, с доступом только на чтение. Слово доступа (community) вы придумываете сами и задаёте там же."), 0);
            t.Controls.Add(new Label { Text = "Адрес свича:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1); at.Width = word.Width = z(300); t.Controls.Add(at, 1, 1);
            t.Controls.Add(new Label { Text = "Слово доступа:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2); t.Controls.Add(word, 1, 2);
            var row0 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty }; row0.Controls.AddRange(new Control[] { show, keep }); whole(row0, 3);
            whole(text("Слово доступа передаётся по сети открыто, поэтому не берите свой пароль. На этом компьютере оно хранится зашифрованным, прочитать его может только ваша учётная запись Windows."), 4);
            state.MaximumSize = new Size(wide, 0); state.MinimumSize = new Size(0, z(64)); whole(state, 5);
            var row1 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right }; var cancel = new Button { Text = "Закрыть", AutoSize = true, DialogResult = DialogResult.Cancel };
            row1.Controls.AddRange(new Control[] { cancel, go, drop }); whole(row1, 6); Controls.Add(t); AcceptButton = go; CancelButton = cancel;
            foreach (SwitchKey x in keys) at.Items.Add(Net.ToText(x.Ip));
            foreach (Device d in near) if (!at.Items.Contains(d.IpText)) at.Items.Add(d.IpText);
            at.TextChanged += delegate { Known(); }; word.TextChanged += delegate { Known(); }; show.CheckedChanged += delegate { word.UseSystemPasswordChar = !show.Checked; }; if (at.Items.Count > 0) at.SelectedIndex = 0; Known();
            go.Click += delegate { Go(); }; drop.Click += delegate { Forget = Chosen().Ip; DialogResult = DialogResult.Abort; }; FormClosed += delegate { gone = true; };
            Theme.Apply(this); state.LinkColor = state.ActiveLinkColor = state.VisitedLinkColor = more.LinkColor = more.ActiveLinkColor = more.VisitedLinkColor = Theme.Dark ? Theme.Text : SystemColors.HotTrack; Shown += delegate { Survey(); ActiveControl = at.Text == "" ? (Control)at : Chosen() == null ? word : (Control)go; };
        }

        /// <summary>Спросить сетевое оборудование, кто из него вообще умеет рассказывать о портах. Слово доступа для этого не нужно.</summary>
        void Survey()
        {
            List<Device> l = ask.Where(d => SwitchKey.Near(d.Ip)).Take(32).ToList();
            if (l.Count == 0) { who.Text = "Сетевое оборудование в списке пока не найдено. Сначала нажмите в главном окне \"Сканировать\"."; return; }
            who.Text = "Проверяю, какие устройства умеют рассказывать о портах..."; string was = at.Text;
            new Thread(() =>
            {
                HashSet<uint> yes = SwitchPorts.Speak(l, () => gone);
                try
                {
                    if (!gone) BeginInvoke((Action)(() =>
                    {
                        who.Text = SwitchPorts.Report(l, yes); Device d = l.FirstOrDefault(x => yes.Contains(x.Ip));
                        if (d != null && saved.Count == 0 && word.Text == "" && at.Text == was && at.Enabled) at.Text = d.IpText;
                    }));
                }
                catch (InvalidOperationException) { }
            }) { IsBackground = true, Name = "snmp?" }.Start();
        }
        SwitchKey Chosen() { uint ip; return Net.TryParse(at.Text, out ip) ? saved.FirstOrDefault(x => x.Ip == ip) : null; }
        void Known() { bool has = Chosen() != null; drop.Visible = has; state.Text = has && word.Text == "" ? "Слово для этого свича сохранено, вводить его снова не нужно." : SwitchPorts.Odd(word.Text); }
        /// <summary>Слово не введено: где его искать в настройках свича и две ссылки - объяснение и сама страница настроек.</summary>
        void Where(uint ip)
        {
            string how = Lang.T("Как его задать"), page = Lang.T("Открыть настройки свича"); Device d = ask.FirstOrDefault(x => x.Ip == ip);
            bool safe = d != null && d.Ports.Contains(443), web = safe || d != null && d.Ports.Contains(80);
            string s = Lang.T("Слово доступа вы придумываете сами. Сначала впишите его в настройках свича: раздел SNMP, пункт Communities (SNMP бывает отдельным разделом или внутри Management, System, Administration, Security). Потом введите то же слово здесь.") + "\n" + how;
            state.Text = s + (web ? "     " + page : ""); state.Links.Add(s.Length - how.Length, how.Length);
            if (web) state.Links.Add(state.Text.Length - page.Length, page.Length, (safe ? "https://" : "http://") + Net.ToText(ip));
        }

        void Go()
        {
            uint ip; SwitchKey old = Chosen();
            if (!Net.TryParse(at.Text, out ip)) { state.Text = "Нужен адрес вида 192.168.1.2"; at.Focus(); return; }
            if (!SwitchKey.Near(ip)) { state.Text = "Это адрес не домашней и не офисной сети. Слово доступа передаётся открыто, поэтому в интернет сканер его не отправляет."; at.Focus(); return; }
            string w = word.Text != "" ? word.Text : old == null ? "" : old.Word;
            if (w == "") { if (old == null) Where(ip); else state.Text = "Сохранённое слово прочитать не удалось, введите его ещё раз."; word.Focus(); return; }
            bool typed = word.Text != "";
            go.Enabled = drop.Enabled = at.Enabled = word.Enabled = false; state.Text = "Читаю порты...";
            new Thread(() =>
            {
                Switch r = null; string err = "";
                try
                {
                    string mac = SwitchPorts.MacOf(ip);      // сохранённое слово - только тому же свичу
                    if (!typed && (mac == "" || mac != old.Mac)) throw new SnmpException("По этому адресу сейчас не тот свич, для которого сохранено слово, или он не отвечает. Если свич заменён, введите слово ещё раз.");
                    SwitchPorts.Wake(Wake);
                    string again = SwitchPorts.MacOf(ip);      // пока ждали, сеть могла смениться
                    if (Elsewhere() || (typed ? mac != "" && again != "" && again != mac : again != old.Mac)) throw new SnmpException(Why.Lost);
                    r = Snmp.Read(ip, w, () => gone || Elsewhere()); r.Mac = mac; if (Elsewhere()) { r = null; throw new SnmpException(Why.Lost); }
                }
                catch (OperationCanceledException) { } catch (SnmpException ex) { err = ex.Message; } catch (Exception ex) { Debug.WriteLine(ex); err = "Не получилось: " + ex.Message; }
                try
                {
                    if (!gone) BeginInvoke((Action)(() =>
                    {
                        go.Enabled = drop.Enabled = at.Enabled = word.Enabled = true; state.Text = r == null && typed && SwitchPorts.Odd(w) != "" ? err + " " + SwitchPorts.Odd(w) : err; if (r == null) return;
                        Result = r; Word = w; Keep = keep.Checked; DialogResult = DialogResult.OK;
                    }));
                }
                catch (InvalidOperationException) { }
            }) { IsBackground = true, Name = "snmp" }.Start();
        }
        /// <summary>Кто в сети: спросить их перед чтением, чтобы свич вспомнил порты тех, кто давно молчал.</summary>
        public uint[] Wake = new uint[0];
        /// <summary>Сменилось ли подключение: слово доступа чужому свичу не отправляем и прочитанное в прежней сети не берём.</summary>
        public Func<bool> Elsewhere = () => false;
        protected override void Dispose(bool all) { gone = true; base.Dispose(all); }
    }

    /// <summary>Объяснение внутри программы: оно не пропадёт, даже если страница в интернете исчезнет. Ссылки открываются только по щелчку.</summary>
    class SnmpHelp : Form
    {
        public SnmpHelp(Font font, Icon icon, float k, string name, string topic = "ports")
        {
            Func<int, int> z = v => (int)(v * k);
            Text = Learn.Heading(topic); Font = font; Icon = icon; FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var t = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(z(14)) }; var bold = new Font(font, FontStyle.Bold); Disposed += delegate { bold.Dispose(); };
            Action<string, string> part = (h, s) => { t.Controls.Add(new Label { Text = h, Font = bold, AutoSize = true, Margin = new Padding(3, 0, 3, z(3)) }); t.Controls.Add(new Label { Text = s, AutoSize = true, MaximumSize = new Size(z(520), 0), Margin = new Padding(3, 0, 3, z(12)) }); };
            foreach (string[] p in Learn.Parts(topic)) part(p[0], p[1]);
            var tip = new ToolTip { AutoPopDelay = Hold.Long }; Disposed += delegate { tip.Dispose(); };
            Action<string, string> link = (s, url) => { var a = new LinkLabel { Text = s, AutoSize = true, MaximumSize = new Size(z(520), 0), Margin = new Padding(3, 0, 3, z(6)) }; a.LinkClicked += delegate { Open(url); }; tip.SetToolTip(a, Theme.Fold(Lang.T(url))); t.Controls.Add(a); };
            foreach (string[] a in Learn.Links(name, topic)) link(a[0], a[1]);
            var ok = new Button { Text = "Закрыть", AutoSize = true, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right }; t.Controls.Add(ok); Controls.Add(t); AcceptButton = CancelButton = ok;
            Theme.Apply(this); foreach (LinkLabel a in t.Controls.OfType<LinkLabel>()) a.LinkColor = a.ActiveLinkColor = a.VisitedLinkColor = Theme.Dark ? Theme.Text : SystemColors.HotTrack;
            Shown += delegate { ActiveControl = ok; };
        }
        void Open(string url)
        {
            try { using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { } }
            catch (Exception ex) { Theme.Say(this, "Браузер не открылся. Адрес страницы:\n" + url + "\n\n" + ex.Message, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }

    public partial class MainForm
    {
        List<Switch> switches = new List<Switch>(); List<Nic> cards = new List<Nic>();

        /// <summary>Окно подключения. true - порты прочитаны.</summary>
        bool AskSwitch(Form over)
        {
            List<SwitchKey> keys = SwitchKey.Parse(set.Switches);
            List<Device> near = devices.Where(d => !d.Remote && d.Online && NetMap.Class(d) == "Сетевое оборудование" && (cbNet.SelectedItem as Adapter == null || d.Ip != ((Adapter)cbNet.SelectedItem).Gateway)).OrderBy(d => Kind.Guess(d).Contains("точка") || d.What == "Точка Wi-Fi" ? 1 : 0).ThenBy(d => d.Ip).ToList();
            using (var f = new SwitchForm(Font, Icon, k, near, keys, devices.Where(d => !d.Remote && d.Online && d.Ip != 0 && NetMap.Class(d) == "Сетевое оборудование").OrderBy(d => d.Ip).ToList()) { Wake = devices.Where(d => !d.Remote && d.Online && d.Ip != 0).Select(d => d.Ip).ToArray(), Elsewhere = NetGuard() })
            {
                DialogResult r = f.ShowDialog(over);
                if (r == DialogResult.Abort) { keys.RemoveAll(x => x.Ip == f.Forget); switches.RemoveAll(x => x.Ip == f.Forget); set.Switches = SwitchKey.ToText(keys); SaveSettings(); FillPorts(); return false; }
                if (r != DialogResult.OK || f.Elsewhere()) return false;
                // Прежнее слово убираем, только когда новое уже зашифровано или человек снял галочку
                SwitchKey now = f.Keep && f.Result.Mac != "" ? new SwitchKey { Ip = f.Result.Ip, Mac = f.Result.Mac, Secret = SwitchKey.Hide(f.Word) } : null;
                if (now != null || !f.Keep) keys.RemoveAll(x => x.Ip == f.Result.Ip); if (now != null) keys.Insert(0, now);
                set.Switches = SwitchKey.ToText(keys); SaveSettings(); Took(f.Result);
                if (f.Keep && f.Result.Mac == "") Theme.Say(over, "Порты прочитаны, но запомнить этот свич нельзя.\n\nОн в другой сети, за роутером, и сканер не видит его MAC. А без этого нельзя проверить, что слово доступа получает тот же самый свич.", App.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return true;
            }
        }

        void Took(Switch s) { switches = switches.Where(x => x.Ip != s.Ip).Concat(new[] { s }).OrderBy(x => x.Ip).ToList(); FillPorts(); }
        void FillPorts() { SwitchPorts.Fill(devices, Recent(), cards); Rebuild(); }
        /// <summary>Для советов и столбца "Скорость" годятся только свежие данные: за четверть часа кабель могли переткнуть. На карте остаются и прежние, там написано время чтения.</summary>
        List<Switch> Recent() { return switches.Where(x => DateTime.Now - x.When < TimeSpan.FromMinutes(15)).ToList(); }
        /// <summary>Свича в этой сети больше нет, или по его адресу другое устройство: его порты забываем.</summary>
        void CheckSwitches() { switches = switches.Where(s => devices.Any(d => !d.Remote && d.Online && d.Ip == s.Ip && (s.Mac == "" || d.Mac == s.Mac))).ToList(); SwitchPorts.Fill(devices, Recent(), cards); }
        /// <summary>Выбрана другая сеть.</summary>
        void LeaveSwitches(Adapter a) { if (a == null || switches.Count == 0) return; List<Switch> l = switches.Where(s => a.Contains(s.Ip)).ToList(); if (l.Count == switches.Count) return; switches = l; FillPorts(); }

        /// <summary>Запомненные свичи, которые сейчас видны под своим MAC. Слово уходит только им: в чужой сети по этому адресу может оказаться другое устройство.</summary>
        List<SwitchKey> Here() { return SwitchKey.Parse(set.Switches).Where(x => x.Mac != "" && SwitchKey.Near(x.Ip) && devices.Any(d => !d.Remote && d.Online && d.Ip == x.Ip && d.Mac == x.Mac)).ToList(); }

        /// <summary>Не из главного потока. Возвращает прочитанные, в silent - адреса не ответивших.</summary>
        List<Switch> ReadAll(List<SwitchKey> l, Func<bool> stop, List<string> silent)
        {
            var r = new List<Switch>(); int at = turn;      // ответ из прежней сети не показываем
            foreach (SwitchKey x in l)
                try { string w = x.Word; if (w == "" || SwitchPorts.MacOf(x.Ip) != x.Mac) throw new SnmpException("не тот свич"); Switch s = Snmp.Read(x.Ip, w, stop); s.Mac = x.Mac; r.Add(s); Ui(() => { if (at == turn) Took(s); }); }
                catch (OperationCanceledException) { return r; } catch (Exception ex) { Debug.WriteLine(ex); silent.Add(Net.ToText(x.Ip)); }
            return r;
        }

        void ReadSwitches(Action then)
        {
            List<SwitchKey> l = Here(); if (l.Count == 0) { then(); return; } int at = turn;
            new Thread(() =>
            {
                var silent = new List<string>(); ReadAll(l, () => IsDisposed || at != turn, silent);
                Ui(() =>
                {
                    if (at != turn) return;
                    if (silent.Count > 0) { switches = switches.Where(s => !silent.Contains(Net.ToText(s.Ip))).ToList(); FillPorts(); lbStatus.Text += ". Порты свича " + string.Join(", ", silent.ToArray()) + " не прочитаны: он не ответил"; }
                    then();
                });
            }) { IsBackground = true, Name = "ports" }.Start();
        }
    }
}
