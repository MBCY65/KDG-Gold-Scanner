// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Строка "Вышла версия ... Скачать" над списком и пункт "Проверить обновления". Ничего не скачивает и не ставит: открывает страницу программы.
using System;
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
        readonly Border updRow = new Border { IsVisible = false, Padding = new Thickness(8, 3) };
        readonly TextBlock updText = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxLines = 2, VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand) };
        readonly Button updGet = new Button { Content = "Скачать", Background = Brushes.Transparent };
        string updShown = ""; bool updBusy;

        void BuildUpdate()
        {
            Updates.Override = set.UpdateUrl;
            var shut = new Button { Content = "✕", Padding = new Thickness(6, 0), Background = Brushes.Transparent }; Avalonia.Automation.AutomationProperties.SetName(shut, Lang.T("Закрыть"));
            shut.Click += delegate { Updates.Info i = Updates.Latest; if (i != null) { set.UpdateSkip = i.Version; Keep(); } updRow.IsVisible = false; };
            updGet.Click += delegate { OpenUpdate(); };
            updText.PointerReleased += (s, e) => { if (e.InitialPressMouseButton == MouseButton.Left) Dispatcher.UIThread.Post(OpenUpdate); };
            var side = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { updGet, shut } };
            DockPanel.SetDock(side, Dock.Right); updRow.Child = new DockPanel { Children = { side, updText } };
        }

        async void OpenUpdate() { Updates.Info i = Updates.Latest; if (i != null && !await Tool.Open(i.Page)) Say("Браузер не открылся. Адрес страницы:\n" + i.Page); }

        /// <summary>Есть версия новее и человек не закрывал извещение о ней: показать строку.</summary>
        void ShowUpdate()
        {
            Updates.Info i = Updates.Latest;
            bool show = Updates.Newer(i) && i.Version != set.UpdateSkip;
            if (show && updShown != i.Version + "|" + Lang.Code) { updText.Text = Updates.Text(i); ToolTip.SetTip(updText, updText.Text); updShown = i.Version + "|" + Lang.Code; }
            updRow.IsVisible = show;
            if (show)
            {
                Color bg = Look.Mix(Look.Back, Look.Play, 0.22); updRow.Background = new SolidColorBrush(bg);
                updText.Foreground = new SolidColorBrush(Look.Text); updGet.Foreground = new SolidColorBrush(Look.Link(bg));
            }
        }

        /// <summary>По нажатию: даже когда общая база выключена. Только этот один запрос.</summary>
        async void CheckUpdates()
        {
            if (updBusy) return; updBusy = true; state.Text = Lang.T("Проверяю обновления...");
            string err = null; Updates.Info i = null;
            try { i = await Task.Run(() => Updates.Check()); }
            catch (System.Net.WebException ex) { err = ex.Message; ex.Response?.Close(); }
            catch (OperationCanceledException) { err = Lang.T("Настройки сейчас заняты другой программой. Повторите через минуту."); }
            catch (Exception ex) { err = ex.Message; }
            updBusy = false;
            if (err != null) { state.Text = Lang.T("Не удалось проверить обновления:") + " " + err; return; }
            if (Updates.Newer(i)) { set.UpdateSkip = ""; ShowUpdate(); state.Text = Lang.F("Вышла версия {0}.", i.Version); }
            else state.Text = Lang.F("У вас последняя версия: {0}.", App.Version);
        }
    }
}
