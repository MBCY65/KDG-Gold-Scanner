// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Строка "Поделиться?" над списком и окно со всем, что уйдёт. Что предлагать - в Offer.cs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Какими моделями поделиться. Закрытие окна значит "нет".</summary>
    public class OfferForm : Form
    {
        readonly ListView models = new ListView { Name = "models", View = View.Details, CheckBoxes = true, FullRowSelect = true, GridLines = true, MultiSelect = false, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "Модели" };
        readonly Button yes = new Button { Name = "yes", Text = "Отправить", DialogResult = DialogResult.Yes };
        internal List<Offer> Chosen { get { return models.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (Offer)i.Tag).ToList(); } }

        internal OfferForm(List<Offer> l, Font font, float k, string to, bool near)
        {
            Func<int, int> z = v => (int)(v * k);
            Font = font; Text = "Поделиться с другими?"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = ShowInTaskbar = false; ClientSize = new Size(z(660), z(560));
            Controls.Add(new Label { Name = "how", Left = z(12), Top = z(12), Width = z(636), Height = z(36), UseMnemonic = false, Text = "Отметьте модели, которыми хотите поделиться. Отправляя, вы подтверждаете, что они указаны верно." });
            models.SetBounds(z(12), z(50), z(636), z(150)); int[] w = { 160, 105, 170, 178 }; string[] n = { "Что это", "Марка", "Модель", "Общая база" };
            for (int i = 0; i < 4; i++) models.Columns.Add(n[i], z(w[i]));
            foreach (Offer o in l) models.Items.Add(new ListViewItem(new[] { Lang.T(o.Row[0]), o.Row[1], o.Row[2], Lang.T(o.State) }) { Tag = o, Checked = true });
            Controls.Add(models);
            Controls.Add(new Label { Name = "what", Left = z(12), Top = z(210), Width = z(636), Height = z(34), UseMnemonic = false, Text = near ? Lang.F("Уйдёт то, что в таблице, и отпечаток роутера для обмена в вашей сети. Получатель: {0}", to) : Lang.F("Уйдёт только то, что в таблице. Получатель: {0}", to) });
            var t = new ListView { Name = "table", Left = z(12), Top = z(246), Width = z(636), Height = z(166), View = View.Details, FullRowSelect = true, GridLines = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "Что будет отправлено" };
            t.Columns.Add("Что", z(230)); t.Columns.Add("Значение", z(380)); Controls.Add(t);
            Action show = delegate
            {
                t.BeginUpdate(); t.Items.Clear();      // всё, что уйдёт, по всем отмеченным моделям подряд
                foreach (Offer o in Chosen) { if (t.Items.Count > 0) t.Items.Add(""); foreach (string[] x in o.Sends) t.Items.Add(new ListViewItem(new[] { Lang.T(x[1]), x[2] == "" ? Lang.T("(ничего)") : x[0] == "what" ? Lang.T(x[2]) : x[2] })); }
                t.EndUpdate();
            };
            models.ItemChecked += delegate { yes.Enabled = models.CheckedItems.Count > 0; show(); };
            Controls.Add(new Label { Name = "never", Left = z(12), Top = z(420), Width = z(636), Height = z(100), UseMnemonic = false, Text = ShareForm.Never });
            yes.SetBounds(z(438), z(524), z(100), z(27));
            var no = new Button { Name = "no", Text = "Не отправлять", Left = z(544), Top = z(524), Width = z(104), Height = z(27), DialogResult = DialogResult.Cancel };
            Controls.Add(yes); Controls.Add(no); CancelButton = no;
            Theme.Apply(this);
            show();
            Shown += delegate { no.Focus(); };
        }
    }

    public partial class MainForm
    {
        readonly Panel offRow = new Panel { Dock = DockStyle.Top, Visible = false, Name = "offer" };
        readonly Label offText = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand };
        readonly Button offLook = new Button { Text = "Посмотреть", AutoSize = true, FlatStyle = FlatStyle.Flat, Name = "offLook" };
        List<Offer> offers = new List<Offer>(); string offShown = "";      // offers - то, о чём говорит строка на экране

        void SetupOffer()
        {
            offRow.Height = (int)(38 * k); offLook.FlatAppearance.BorderSize = 0;
            var shut = new Label { Text = "\u2715", AutoSize = true, Cursor = Cursors.Hand, AccessibleName = "Закрыть", AccessibleRole = AccessibleRole.PushButton, Margin = new Padding((int)(10 * k), (int)(5 * k), (int)(8 * k), 0) };
            var side = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Margin = Padding.Empty }; side.Controls.AddRange(new Control[] { offLook, shut });
            offRow.Controls.Add(offText); offRow.Controls.Add(side); offText.Padding = new Padding((int)(6 * k), 0, 0, 0);
            offLook.Click += delegate { OpenOffer(); }; offText.Click += delegate { OpenOffer(); };
            shut.Click += delegate { if (thankful) Thanked(); else SkipOffer(offers); }; thankTimer.Tick += delegate { Thanked(); }; Disposed += delegate { thankTimer.Dispose(); };
        }
        /// <summary>Благодарность за новую модель - в той же строке, без кнопки, на десять секунд. Пока она видна, предложение ждёт.</summary>
        void Grateful()
        {
            if (IsDisposed) return; thankful = true; string s = Lang.T(Outbox.Gratitude); offText.Text = offShown = s; offTip.SetToolTip(offText, Theme.Fold(s)); offText.Cursor = Cursors.Default; offLook.Visible = false;
            Strip(offRow, Theme.Mix(Theme.Back, Theme.Play, 0.14)); offText.ForeColor = Theme.Text; offRow.Visible = true; thankTimer.Stop(); thankTimer.Start();
        }
        void Thanked() { thankTimer.Stop(); if (!thankful || IsDisposed) return; thankful = false; offShown = ""; offText.Cursor = Cursors.Hand; offLook.Visible = true; offRow.Visible = false; ShowOffer(); }
        bool thankful; readonly Timer thankTimer = new Timer { Interval = 10000 }; readonly ToolTip offTip = new ToolTip { AutoPopDelay = Hold.Long };

        /// <summary>Цвет всей строки: у вложенных полос в тёмной схеме свой фон, он закрыл бы её.</summary>
        static void Strip(Control row, Color c) { row.BackColor = c; foreach (Control x in row.Controls) { x.BackColor = c; foreach (Control y in x.Controls) y.BackColor = c; } }
        /// <summary>Общая база не подключена, а сканер кого-то не узнал: один раз предлагаем спросить её, той же строкой и без окна. 0 - предлагать нечего.</summary>
        int Unasked() { return !BaseOn || Asks || set.AskTold || set.Vote == "no" || scanner != null || !Share.Allowed(Out.Url()) ? 0 : Answers.Devices(Answers.Due(devices)); }
        void SkipOffer(List<Offer> l) { if (Unasked() > 0) { set.AskTold = true; SaveSettings(); ShowOffer(); return; } if (l.Count > 0) { set.OfferSkip = Offer.Skip(set.OfferSkip, l); Out.Drop(l.Select(o => o.Key)); SaveSettings(); } offers = offers.Except(l).ToList(); ShowOffer(); }
        /// <summary>Из предложенного - то, что и сейчас в таблице: сеть или диапазон могли смениться.</summary>
        List<Offer> Offered() { return offers.Where(o => o.D.Online && devices.Contains(o.D)).ToList(); }

        /// <summary>Есть чем поделиться - строка над списком. Во время сканирования и отправки её не меняем; от участия отказались - не предлагаем.</summary>
        void ShowOffer()
        {
            if (thankful) return;
            if (scanner != null || Sending) { if (offRow.Visible && Offered().Count == 0) offRow.Visible = false; return; }
            offers = BaseOn && set.Vote != "no" && Share.Allowed(Out.Url()) ? Offer.Find(devices, memory.Union(devices), set.OfferSkip, Asks) : new List<Offer>();
            int ask = Unasked(); string s = ask > 0 ? Lang.F("Общая база KDG может знать модель {0} {0|устройства|устройств|устройств}. Спросить её?", ask) : Offer.Text(offers); bool show = s != "";
            if (show && offShown != s) { offText.Text = offShown = s; offTip.SetToolTip(offText, Theme.Fold(s)); }
            if (offRow.Visible != show) offRow.Visible = show;
            if (show) { Strip(offRow, Theme.Mix(Theme.Back, Theme.Play, 0.14)); offText.ForeColor = Theme.Text; offLook.ForeColor = Theme.Link(offRow.BackColor); }
        }

        void OpenOffer()
        {
            if (thankful) return;
            if (Unasked() > 0) { Asking(() => AskVote()); ShowOffer(); AskServer(true); return; }
            List<Offer> l = Offered(); int net = turn; string url = Out.Url(); Uri to; if (l.Count == 0 || Sending || !Share.Allowed(url) || !Uri.TryCreate(url, UriKind.Absolute, out to)) return;
            Dictionary<Offer, string> tags = l.ToDictionary(o => o, o => Near.TagFor(o.D));      // метку фиксируем до окна: что показали, то и уйдёт
            int refused = Settings.Stamp(set.Refused); bool near = l.Any(o => Share.WithTag(o.Sends, tags[o])), send = false; List<Offer> chosen = null;
            Asking(() => { using (var f = new OfferForm(l, Font, k, to.AbsoluteUri, near)) { send = f.ShowDialog(this) == DialogResult.Yes; chosen = f.Chosen; } });
            if (!send) { SkipOffer(l); return; }
            if (turn != net) { ShowOffer(); return; }      // пока окно было открыто, компьютер перешёл в другую сеть
            SaveList();      // забираем правки другой копии программы: её ответ не затираем, отправленное ею не повторяем
            var parts = new List<Part>();
            foreach (Offer o in chosen)
                if (o.Accept(memory)) { o.D.IsNew = false; parts.Add(new Part { D = o.D, Row = o.Row, Url = url, Body = Share.Body(o.Sends), Tag = Share.WithTag(o.Sends, tags[o]) ? tags[o] : "", Refused = refused }); }
            SaveList(); Rebuild(); SyncBase(); List<Offer> left = l.Except(chosen).ToList();
            if (left.Count > 0) { set.OfferSkip = Offer.Skip(set.OfferSkip, left); Out.Drop(left.Select(o => o.Key)); SaveSettings(); }
            offRow.Visible = false; if (parts.Count > 0) Out.Send(parts); else ShowOffer();
        }
    }
}
