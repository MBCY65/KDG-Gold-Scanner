// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Строка "Вышла версия ... Скачать" над списком и пункт "Проверить обновления". Ничего не скачивает и не ставит: открывает страницу программы.
using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace KdgNetScanner
{
    public partial class MainForm
    {
        readonly Panel updRow = new Panel { Dock = DockStyle.Top, Visible = false, Name = "update" };
        readonly Label updText = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand };
        readonly Button updGet = new Button { Text = "Скачать", AutoSize = true, FlatStyle = FlatStyle.Flat, Name = "updGet" };
        string updShown = ""; bool updBusy; Updates.Info updInfo;      // updInfo - то извещение, которое сейчас на экране (1.39, Джон 152: щелчок не берёт уже другое)

        void SetupUpdate()
        {
            Updates.Override = set.UpdateUrl; updRow.Height = (int)(38 * k);
            updGet.FlatAppearance.BorderSize = 0;
            var shut = new Label { Text = "\u2715", AutoSize = true, Cursor = Cursors.Hand, AccessibleName = "Закрыть", AccessibleRole = AccessibleRole.PushButton, Margin = new Padding((int)(10 * k), (int)(5 * k), (int)(8 * k), 0) };
            var side = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            side.Controls.AddRange(new Control[] { updGet, shut });
            updRow.Controls.Add(updText); updRow.Controls.Add(side);
            updText.Padding = new Padding((int)(6 * k), 0, 0, 0);
            EventHandler open = delegate { Updates.Info i = updInfo; if (i != null) Start(i.Page, ""); };
            updGet.Click += open; updText.Click += open;
            shut.Click += delegate { Updates.Info i = updInfo; if (i != null) { set.UpdateSkip = i.Version; SaveSettings(); } updRow.Visible = false; };
            ShowUpdate();
        }

        /// <summary>Есть версия новее и человек не закрывал извещение о ней: показать строку.</summary>
        void ShowUpdate()
        {
            Updates.Info i = Updates.Latest;
            bool show = Updates.Newer(i) && i.Version != set.UpdateSkip;
            if (show && (updShown != i.Version + "|" + Lang.Code || updInfo != i))
            {
                updInfo = i;
                updText.Text = Updates.Text(i); updShown = i.Version + "|" + Lang.Code;
                new ToolTip { AutoPopDelay = Hold.Long }.SetToolTip(updText, Theme.Fold(updText.Text));
            }
            if (updRow.Visible != show) updRow.Visible = show;
            if (show) { Strip(updRow, Theme.Mix(Theme.Back, Theme.Play, 0.22)); updText.ForeColor = Theme.Text; updGet.ForeColor = Theme.Link(updRow.BackColor); }
        }

        /// <summary>По нажатию: даже когда общая база выключена. Только этот один запрос.</summary>
        void CheckUpdates()
        {
            if (updBusy) return; updBusy = true; lbStatus.Text = "Проверяю обновления...";
            new Thread(() =>
            {
                string err = null; Updates.Info i = null;
                try { i = Updates.Check(); }
                catch (System.Net.WebException ex) { err = Updates.Why(ex); if (ex.Response != null) ex.Response.Close(); }      // 1.39: свой текст, а не английский текст .NET
                catch (OperationCanceledException) { err = Lang.T("Настройки сейчас заняты другой программой. Повторите через минуту."); }
                catch (Exception ex) { err = ex.Message; }      // поток фоновый: любая ошибка - только сообщение
                Ui(() =>
                {
                    updBusy = false;
                    if (err != null) { lbStatus.Text = Lang.T("Не удалось проверить обновления:") + " " + err; return; }
                    if (Updates.Newer(i)) { set.UpdateSkip = ""; ShowUpdate(); lbStatus.Text = Lang.F("Вышла версия {0}.", i.Version); }
                    else lbStatus.Text = Lang.F("У вас последняя версия: {0}.", App.Version);
                });
            }) { IsBackground = true, Name = "update check" }.Start();
        }
    }
}
