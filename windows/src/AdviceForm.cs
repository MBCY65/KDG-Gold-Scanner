// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Окно "Советы по сети". Сами советы - в Advice.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Окно "Советы по сети".</summary>
    class AdviceForm : Form
    {
        readonly Func<Facts> start; readonly RichTextBox box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Name = "tips", AccessibleName = "Советы по сети", DetectUrls = false };
        readonly Button again = new Button { Text = "Проверить снова", AutoSize = true, Enabled = false, Name = "again" }, copy = new Button { Text = "Скопировать", AutoSize = true, Name = "copy" };
        readonly Label state = new Label { AutoSize = true, Name = "state" }; readonly Action<List<Tip>> done; volatile bool gone;
        readonly Font bold, big;

        readonly Func<Form, bool> connect; readonly Hints hints; readonly Func<Tip, bool> hide = t => false; readonly CheckBox quiet = new CheckBox { Text = Hints.All, AutoSize = true, Name = "quiet" }; readonly float scale;
        public AdviceForm(Font font, Icon icon, float k, Func<Facts> facts, Action<List<Tip>> ready, Func<Form, bool> plug = null, Hints chosen = null)
        {
            hints = chosen; quiet.Visible = hints != null;
            // Что отключено раньше, не показываем; отключённое сейчас остаётся до закрытия окна, чтобы можно было передумать. Настоящие ошибки видны всегда: сюда человек пришёл сам
            if (hints != null) { quiet.Checked = hints.Quiet; bool q = hints.Quiet; var was = new Dictionary<string, bool>(); hide = t => { bool m; if (!was.TryGetValue(t.Key, out m)) was[t.Key] = m = q || hints.Muted(t.Key); return m && t.Weight >= Weight.Note; }; quiet.CheckedChanged += delegate { hints.Quiet = quiet.Checked; state.Text = quiet.Checked ? Hints.Back : ""; }; }
            connect = plug; scale = k; box.MouseMove += (s, e) => { Cursor c = At(e.Location) != null ? Cursors.Hand : Cursors.IBeam; if (box.Cursor != c) box.Cursor = c; }; box.MouseUp += (s, e) => { Spot x = e.Button == MouseButtons.Left && box.SelectionLength == 0 ? At(e.Location) : null; if (x != null) x.Go(); };
            start = facts; done = ready; Func<int, int> z = v => (int)(v * k);
            Text = "Советы по сети"; Font = font; Icon = icon; StartPosition = FormStartPosition.CenterParent; MinimizeBox = false; ShowInTaskbar = false; KeyPreview = true;
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea; ClientSize = new Size(Math.Min(z(760), wa.Width - z(60)), Math.Min(z(600), wa.Height - z(80))); MinimumSize = new Size(Math.Min(z(420), wa.Width), Math.Min(z(300), wa.Height));
            bold = new Font(font, FontStyle.Bold); big = new Font(font.FontFamily, font.Size * 1.15f, FontStyle.Bold, font.Unit);
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(z(8), z(5), z(8), z(5)), BackColor = SystemColors.MenuBar };
            state.Margin = new Padding(z(8), z(9), 0, 0); quiet.Margin = new Padding(z(10), z(7), 0, 0); row.Controls.AddRange(new Control[] { again, copy, quiet, state });
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(z(14), z(10), z(4), z(4)), BackColor = SystemColors.Window }; pad.Controls.Add(box); Controls.Add(pad); Controls.Add(row);
            again.Click += delegate { Check(); }; copy.Click += delegate { try { Clipboard.SetText(string.Join("\r\n", box.Text.Split('\n').Where(x => !x.EndsWith(Hints.This)).ToArray())); state.Text = "Скопировано"; } catch (System.Runtime.InteropServices.ExternalException) { state.Text = "Буфер обмена занят другой программой"; } };
            if (Lang.Face != "Segoe UI") box.LanguageOption = 0;      // иначе поле само меняет шрифт иероглифов на старый растровый
            Theme.Apply(this); pad.BackColor = box.BackColor = Theme.Back; box.ForeColor = Theme.Text;
            Shown += delegate { ActiveControl = copy; Check(); }; FormClosed += delegate { gone = true; };
        }

        void Check()
        {
            again.Enabled = false; state.Text = "Проверяю сетевую карту и связь с роутером..."; Facts f = start(); if (box.TextLength == 0) Show(f, false);
            new Thread(() =>
            {
                string err = "";
                try
                {
                    if (f.Reread != null) f.Switches = f.Reread(() => gone);      // кабель могли только что поменять
                    f.AskGear(() => gone); f.Cards = Advice.Cards(); Nic c = f.Cards.FirstOrDefault(x => x.Gateway != 0); if (f.Router == 0 && c != null) f.Router = c.Gateway;
                    if (f.Router != 0) f.Ping = Advice.Ask(f.Router, 40, () => gone, out f.Sent);
                    f.Wifi = Air.Linked(); Ui(() => { state.Text = "Слушаю эфир Wi-Fi, ещё от 10 до 20 секунд..."; if (f.Same()) Show(f, false); });
                    string on; if (!gone) f.Air = Air.Listen(out on, out f.AirWhy); else on = "";
                    if (f.AirWhy != "") f.Air = null;
                    if (f.Air != null) f.Own = Air.Own(f.Air, on, f.Devices.Where(d => d.Online).Select(d => Net.ParseMac(d.Mac)).Where(m => m != null).Select(m => m.Aggregate(0UL, (a, x) => a << 8 | x)));
                }
                catch (Exception ex) { Debug.WriteLine(ex); err = ex.Message; }
                Ui(() => { again.Enabled = true; if (!f.Same()) { state.Text = "Сеть сменилась, проверьте ещё раз"; return; } Show(f, true); state.Text = err == "" ? "Проверено в " + Dates.Time(DateTime.Now) : "Проверка не закончена: " + err; done(Advice.Of(f)); });
            }) { IsBackground = true, Name = "advice" }.Start();
        }
        void Ui(Action a) { try { if (!gone && IsHandleCreated) BeginInvoke(a); } catch (InvalidOperationException) { } }

        // Ссылки рисуем сами: у Windows они тёмно-синие и на тёмном фоне не читаются
        class Spot { public int From, To; public Action Go; }
        readonly List<Spot> links = new List<Spot>(); Font under;
        void Link(string s, Action a, bool plain = false) { int at = box.TextLength; Say(s, plain ? Font : under ?? (under = new Font(Font, FontStyle.Underline)), Theme.Dark ? Theme.Mix(Theme.Back, Color.FromArgb(120, 190, 255), Theme.Text.R > 128 ? 1 : 0.2) : SystemColors.HotTrack); links.Add(new Spot { From = at, To = box.TextLength, Go = a }); }
        Spot At(Point p)
        {
            foreach (Spot x in links)
                for (int i = x.From; i < x.To; i++) { Point c = box.GetPositionFromCharIndex(i), n = box.GetPositionFromCharIndex(i + 1); if (p.Y >= c.Y && p.Y < c.Y + Font.Height + 2 && p.X >= c.X && (p.X < n.X || n.Y != c.Y && p.X < c.X + Font.Height)) return x; }
            return null;
        }

        void Say(string s, Font f, Color c) { box.SelectionStart = box.TextLength; box.SelectionLength = 0; box.SelectionFont = f; box.SelectionColor = c; box.AppendText(Lang.T(s)); }
        void Show(Facts f, bool full)
        {
            List<Tip> l = Advice.Of(f).Where(t => !hide(t)).ToList(); box.Clear(); links.Clear();
            if (l.Count == 0) Say((full ? "Явных ошибок и узких мест не найдено." : "Проверяю...") + "\n\n", big, Theme.Text);
            foreach (Tip t in l)
            {
                Say(Tip.Words[(int)t.Weight] + "\n", bold, t.Weight == Weight.Bad ? Theme.Bad : t.Weight == Weight.Better ? Theme.Warm : t.Weight == Weight.New ? Theme.Play : Theme.Muted); Say(t.Title + "\n", big, Theme.Text);
                Say("Что видно: ", bold, Theme.Text); Say(Up(t.See) + (t.When == DateTime.MinValue ? "" : " Замечено в " + Dates.Time(t.When) + ".") + "\n", Font, Theme.Text);
                if (t.Why != "") { Say("Вероятная причина: ", bold, Theme.Text); Say(t.Why + "\n", Font, Theme.Text); }
                if (t.Do != "") { Say("Что сделать: ", bold, Theme.Text); Say(t.Do + "\n", Font, Theme.Text); }
                if (t.Learn != "")
                {
                    string topic = t.Learn, who = t.Who; Link(topic == "cable" ? "Как проверить кабель" : "Как это работает и как включить", () => { using (var h = new SnmpHelp(Font, Icon, scale, who, topic)) h.ShowDialog(this); });
                    if (topic == "ports" && connect != null) { Say("     ", Font, Theme.Text); Link("Подключить свич к сканеру...", () => { if (connect(this) && again.Enabled) Check(); }); }
                    Say("\n", Font, Theme.Text);
                }
                if (hints != null)
                {
                    string key = t.Key; int at = box.TextLength;
                    Link((hints.Muted(key) ? "\u2611 " : "\u2610 ") + Hints.This, () => { bool off = !hints.Muted(key); hints.Mute(key, off); int keep = box.SelectionStart; box.Select(at, 1); box.SelectedText = off ? "\u2611" : "\u2610"; box.Select(keep, 0); state.Text = off ? Hints.Back : ""; }, true);
                    Say("\n", Font, Theme.Text);
                }
                Say("\n", Font, Theme.Text);
            }
            if (full) { Say("Что проверено\n", bold, Theme.Muted); Say(Advice.Scope(f), Font, Theme.Muted); }
            box.SelectionStart = 0; box.ScrollToCaret();
        }
        static string Up(string s) { return s == "" ? "" : Lang.Big(s[0]) + s.Substring(1); }

        protected override bool ProcessCmdKey(ref Message m, Keys key) { if (key == Keys.Escape) { Close(); return true; } if (key == Keys.F5 && again.Enabled) { Check(); return true; } return base.ProcessCmdKey(ref m, key); }
        protected override void Dispose(bool all) { gone = true; if (all) { bold.Dispose(); big.Dispose(); if (under != null) under.Dispose(); } base.Dispose(all); }
    }
}
