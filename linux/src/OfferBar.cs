// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Строка "Поделиться?" над списком и окно со всем, что уйдёт. Что предлагать - в Offer.cs, окно для Windows - в OfferForm.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KdgNetScanner
{
    partial class MainWindow
    {
        readonly Border offRow = new Border { IsVisible = false, Padding = new Thickness(8, 3) };
        readonly TextBlock offText = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxLines = 2, VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand) };
        readonly Button offLook = new Button { Content = "Посмотреть", Background = Brushes.Transparent };
        List<Offer> offers = new List<Offer>(); string offShown = "";      // offers - то, о чём говорит строка на экране

        void BuildOffer()
        {
            var shut = new Button { Content = "✕", Padding = new Thickness(6, 0), Background = Brushes.Transparent }; Avalonia.Automation.AutomationProperties.SetName(shut, Lang.T("Закрыть"));
            shut.Click += delegate { if (thankful) Thanked(); else SkipOffer(offers); }; thankTimer.Tick += delegate { Thanked(); };
            offLook.Click += delegate { OpenOffer(); };
            offText.PointerReleased += (s, e) => { if (e.InitialPressMouseButton == MouseButton.Left) Dispatcher.UIThread.Post(OpenOffer); };
            var side = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { offLook, shut } };
            DockPanel.SetDock(side, Dock.Right); offRow.Child = new DockPanel { Children = { side, offText } };
        }
        /// <summary>Благодарность за новую модель - в той же строке, без кнопки, на десять секунд. Пока она видна, предложение ждёт.</summary>
        void Grateful()
        {
            if (closing) return; thankful = true; string s = Lang.T(Outbox.Gratitude); offText.Text = offShown = s; ToolTip.SetTip(offText, s); offLook.IsVisible = false; PaintOffer(); offRow.IsVisible = true; thankTimer.Stop(); thankTimer.Start();
        }
        void Thanked() { thankTimer.Stop(); if (!thankful || closing) return; thankful = false; offShown = ""; offLook.IsVisible = true; offRow.IsVisible = false; ShowOffer(); }
        bool thankful; readonly DispatcherTimer thankTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        void PaintOffer() { Color bg = Look.Mix(Look.Back, Look.Play, 0.14); offRow.Background = new SolidColorBrush(bg); offText.Foreground = new SolidColorBrush(Look.Text); offLook.Foreground = new SolidColorBrush(Look.Link(bg)); }
        /// <summary>Общая база не подключена, а сканер кого-то не узнал: один раз предлагаем спросить её, той же строкой и без окна. 0 - предлагать нечего.</summary>
        int Unasked() { return !BaseOn || Asks || set.AskTold || set.Vote == "no" || scanner != null || !KdgNetScanner.Share.Allowed(Out.Url()) ? 0 : Answers.Devices(Answers.Due(devices)); }
        void SkipOffer(List<Offer> l) { if (Unasked() > 0) { set.AskTold = true; SaveSettings(); ShowOffer(); return; } if (l.Count > 0) { set.OfferSkip = Offer.Skip(set.OfferSkip, l); Out.Drop(l.Select(o => o.Key)); SaveSettings(); } offers = offers.Except(l).ToList(); ShowOffer(); }
        /// <summary>Из предложенного - то, что и сейчас в таблице: сеть или диапазон могли смениться.</summary>
        List<Offer> Offered() { return offers.Where(o => o.D.Online && devices.Contains(o.D)).ToList(); }

        /// <summary>Есть чем поделиться - строка над списком. Во время сканирования и отправки её не меняем; от участия отказались - не предлагаем.</summary>
        void ShowOffer()
        {
            if (closing || thankful) return;
            if (scanner != null || Sending) { if (offRow.IsVisible && Offered().Count == 0) offRow.IsVisible = false; return; }
            offers = BaseOn && set.Vote != "no" && KdgNetScanner.Share.Allowed(Out.Url()) ? Offer.Find(devices, memory.Union(devices), set.OfferSkip, Asks) : new List<Offer>();
            int ask = Unasked(); string s = ask > 0 ? Lang.F("Общая база KDG может знать модель {0} {0|устройства|устройств|устройств}. Спросить её?", ask) : Offer.Text(offers); bool show = s != "";
            if (show && offShown != s) { offText.Text = offShown = s; ToolTip.SetTip(offText, s); }
            offRow.IsVisible = show;
            if (show) PaintOffer();
        }

        async void OpenOffer()
        {
            if (thankful) return;
            if (Unasked() > 0) { if (asking > 0) return; asking++; try { await AskVote(this); } finally { asking--; } if (!closing) { ShowOffer(); AskServer(true); } return; }
            List<Offer> l = Offered(); int net = turn; string url = Out.Url(); if (l.Count == 0 || Sending || !KdgNetScanner.Share.Allowed(url)) return;
            Dictionary<Offer, string> tags = l.ToDictionary(o => o, o => KdgNetScanner.Near.TagFor(o.D));      // метку фиксируем до окна: что показали, то и уйдёт
            int refused = Settings.Stamp(set.Refused); bool near = l.Any(o => KdgNetScanner.Share.WithTag(o.Sends, tags[o])), send; var boxes = new List<CheckBox>(); string to = new Uri(url).AbsoluteUri;
            var p = new StackPanel { Spacing = 9, Margin = new Thickness(0, 0, 15, 0) };
            p.Children.Add(Paragraph("Отметьте модели, которыми хотите поделиться. Отправляя, вы подтверждаете, что они указаны верно."));
            var what = Paragraph(near ? Lang.F("Уйдёт то, что в таблице, и отпечаток роутера для обмена в вашей сети. Получатель: {0}", to) : Lang.F("Уйдёт только то, что в таблице. Получатель: {0}", to)); var tables = new StackPanel { Spacing = 9 };
            void Show() { tables.Children.Clear(); foreach (CheckBox c in boxes) if (c.IsChecked == true) tables.Children.Add(Sends(((Offer)c.Tag).Sends)); }      // всё, что уйдёт, по всем отмеченным моделям подряд
            foreach (Offer o in l)
            {
                var c = new CheckBox { IsChecked = true, Tag = o, Content = new TextBlock { Classes = { Words.Raw }, TextWrapping = TextWrapping.Wrap, Text = Lang.T(o.Row[0]) + " " + o.Row[1] + " " + o.Row[2] + " (" + Lang.T(o.State) + ")" } };
                boxes.Add(c); p.Children.Add(c); c.IsCheckedChanged += delegate { Show(); };
            }
            Show(); p.Children.Add(what); p.Children.Add(tables);
            p.Children.Add(Paragraph(NeverSent));
            asking++; try { send = await Question(this, "Поделиться с другими?", p, "Отправить", "Не отправлять"); } finally { asking--; }
            if (closing) return;
            List<Offer> chosen = send ? boxes.Where(c => c.IsChecked == true).Select(c => (Offer)c.Tag).ToList() : new List<Offer>();
            if (chosen.Count == 0) { SkipOffer(l); return; }
            if (turn != net) { ShowOffer(); return; }      // пока окно было открыто, компьютер перешёл в другую сеть
            SaveList();      // забираем правки другой копии программы: её ответ не затираем, отправленное ею не повторяем
            var parts = new List<Part>();
            foreach (Offer o in chosen)
                if (o.Accept(memory)) { o.D.IsNew = false; parts.Add(new Part { D = o.D, Row = o.Row, Url = url, Body = KdgNetScanner.Share.Body(o.Sends), Tag = KdgNetScanner.Share.WithTag(o.Sends, tags[o]) ? tags[o] : "", Refused = refused }); }
            SaveList(); SyncBase(); Rebuild(); List<Offer> left = l.Except(chosen).ToList();
            if (left.Count > 0) { set.OfferSkip = Offer.Skip(set.OfferSkip, left); Out.Drop(left.Select(o => o.Key)); SaveSettings(); }
            offRow.IsVisible = false; if (parts.Count > 0) Out.Send(parts); else ShowOffer();
        }
    }
}
