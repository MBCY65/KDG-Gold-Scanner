// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Окно "Советы по сети" для Linux. Сами советы - в общем Advice.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KdgNetScanner
{
    /// <summary>Общий вид дополнительных окон.</summary>
    class Sub : Window
    {
        protected Sub(Window on, string title, double w, double h)
        {
            Title = title; Width = w; Height = h; MinWidth = 420; MinHeight = 300; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Icon = on.Icon; RequestedThemeVariant = on.RequestedThemeVariant;
            Background = new SolidColorBrush(Look.Back); Foreground = new SolidColorBrush(Look.Text); KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); }; Focusable = true; Opened += delegate { Activate(); }; Activated += delegate { Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (IsActive && !(FocusManager.GetFocusedElement() is TextBox)) { FocusManager.Focus(null); Focus(); } }); };      // без фокуса клавиши до окна не доходят
        }
        protected static Button Act(string s, Action a) { var b = new Button { Content = s, VerticalAlignment = VerticalAlignment.Center }; b.Click += delegate { a(); }; return b; }
        public static Color LinkColor { get { return Look.Dark ? Look.Mix(Look.Back, Color.FromRgb(120, 190, 255), Look.Text.R > 128 ? 1 : 0.2) : Color.FromRgb(0, 90, 190); } }
        public static TextBlock Link(string s, Action a)
        {
            var t = new TextBlock { Text = s, TextDecorations = TextDecorations.Underline, Foreground = new SolidColorBrush(LinkColor), Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap };
            t.PointerReleased += (o, e) => { if (e.InitialPressMouseButton == MouseButton.Left && new Rect(t.Bounds.Size).Contains(e.GetPosition(t))) Avalonia.Threading.Dispatcher.UIThread.Post(a); };      // окно открываем, когда кнопка уже отпущена
            return t;
        }
    }

    /// <summary>Объяснение внутри программы. Ссылки открываются только по щелчку.</summary>
    class LearnWindow : Sub
    {
        public LearnWindow(Window on, string name, string topic) : base(on, Learn.Heading(topic), 620, 100)
        {
            Height = double.NaN; SizeToContent = SizeToContent.Height; MaxHeight = on.Screens.ScreenFromWindow(on) is { } z ? z.WorkingArea.Height / z.Scaling - 50 : 700; var t = new StackPanel { Margin = new Thickness(18, 14), Spacing = 4 };
            foreach (string[] p in Learn.Parts(topic)) { t.Children.Add(new TextBlock { Text = p[0], FontWeight = FontWeight.Bold }); t.Children.Add(new SelectableTextBlock { Text = p[1], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) }); }
            foreach (string[] a in Learn.Links(name, topic)) { string url = a[1]; TextBlock l = Link(a[0], async () => { if (!await Tool.Open(url)) await Ask.Say(this, "Браузер не открылся. Адрес страницы:\n" + url); }); ToolTip.SetTip(l, url); t.Children.Add(l); }
            Button ok = Act("Закрыть", Close); ok.HorizontalAlignment = HorizontalAlignment.Right; ok.IsDefault = true; t.Children.Add(ok); Content = new ScrollViewer { Content = t }; Opened += delegate { ok.Focus(); };
        }
    }

    class TipsWindow : Sub
    {
        readonly Func<Facts> start; readonly Func<Window, System.Threading.Tasks.Task<bool>> connect; readonly Hints hints; readonly Action<List<Tip>> done; readonly StackPanel box = new StackPanel { Margin = new Thickness(16, 12), Spacing = 3 }; volatile bool gone;
        readonly Button again, copy; readonly CheckBox quiet = new CheckBox { Content = Hints.All }; readonly TextBlock state = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        readonly Dictionary<string, bool> was = new Dictionary<string, bool>(); readonly bool silent; string plain = "";

        public TipsWindow(Window on, Func<Facts> facts, Hints chosen, Action<List<Tip>> ready, Func<Window, System.Threading.Tasks.Task<bool>> plug) : base(on, "Советы по сети", 780, 620)
        {
            start = facts; hints = chosen; connect = plug; done = ready; silent = hints.Quiet; quiet.IsChecked = silent; again = Act("Проверить снова", Check); copy = Act("Скопировать", async () => { if (Clipboard != null) { await Clipboard.SetTextAsync(Words.Each(plain)); state.Text = "Скопировано"; } });
            quiet.IsCheckedChanged += delegate { hints.Quiet = quiet.IsChecked == true; state.Text = hints.Quiet ? Hints.Back : ""; };
            var row = new WrapPanel { Margin = new Thickness(8, 5) }; foreach (Control c in new Control[] { again, copy, quiet, state }) { c.Margin = new Thickness(4, 2, 6, 2); row.Children.Add(c); }
            var foot = new Border { Background = new SolidColorBrush(Look.Panel), Child = row }; var dock = new DockPanel(); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot); dock.Children.Add(new ScrollViewer { Content = box }); Content = dock;
            Opened += delegate { copy.Focus(); Check(); }; Closed += delegate { gone = true; }; KeyDown += (s, e) => { if (e.Key == Key.F5 && again.IsEnabled) Check(); };
        }
        /// <summary>Что отключено раньше, не показываем; отключённое сейчас остаётся до закрытия окна, чтобы можно было передумать. Настоящие ошибки видны всегда.</summary>
        bool Hide(Tip t) { bool m; if (!was.TryGetValue(t.Key, out m)) was[t.Key] = m = silent || hints.Muted(t.Key); return m && t.Weight >= Weight.Note; }
        void Ui(Action a) { Dispatcher.UIThread.Post(() => { if (!gone) a(); }); }

        void Check()
        {
            again.IsEnabled = false; state.Text = "Проверяю сетевую карту и связь с роутером..."; Facts f = start(); if (box.Children.Count == 0) Show(f, false);
            new Thread(() =>
            {
                string err = "";
                try
                {
                    if (f.Reread != null) f.Switches = f.Reread(() => gone);
                    f.AskGear(() => gone); f.Cards = Advice.Cards(); Nic c = f.Cards.FirstOrDefault(x => x.Gateway != 0); if (f.Router == 0 && c != null) f.Router = c.Gateway;
                    if (f.Router != 0) f.Ping = Advice.Ask(f.Router, 40, () => gone, out f.Sent);
                    f.Wifi = Air.Linked(); string on; f.Air = Air.Listen(out on, out f.AirWhy); if (f.AirWhy != "") f.Air = null;
                    if (f.Air != null) f.Own = Air.Own(f.Air, on, f.Devices.Where(d => d.Online).Select(d => Net.ParseMac(d.Mac)).Where(m => m != null).Select(m => m.Aggregate(0UL, (a, x) => a << 8 | x)));
                }
                catch (Exception ex) { Debug.WriteLine(ex); err = ex.Message; }
                Ui(() => { again.IsEnabled = true; if (!f.Same()) { state.Text = "Сеть сменилась, проверьте ещё раз"; return; } Show(f, true); state.Text = err == "" ? "Проверено в " + Dates.Time(DateTime.Now) : "Проверка не закончена: " + err; done(Advice.Of(f)); });
            }) { IsBackground = true, Name = "advice" }.Start();
        }

        TextBlock Say(string head, string s, Color c, double size = 0)
        {
            var t = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(c) }; if (size > 0) t.FontSize = size;
            if (head != "") t.Inlines.Add(new Run(head) { FontWeight = FontWeight.Bold }); t.Inlines.Add(new Run(s)); box.Children.Add(t); plain += head + s + "\n"; return t;
        }
        void Show(Facts f, bool full)
        {
            List<Tip> l = Advice.Of(f).Where(t => !Hide(t)).ToList(); box.Children.Clear(); plain = "";
            if (l.Count == 0) Say(full ? "Явных ошибок и узких мест не найдено." : "Проверяю...", "", Look.Text, 16);
            foreach (Tip x in l)
            {
                Tip t = x; Say(Tip.Words[(int)t.Weight], "", t.Weight == Weight.Bad ? Look.Stop : t.Weight == Weight.Better ? Look.Warm : t.Weight == Weight.New ? Look.Play : Look.Muted).Margin = new Thickness(0, box.Children.Count == 1 ? 0 : 14, 0, 0); Say(t.Title, "", Look.Text, 16);
                Say("Что видно: ", Kind.Up(Lang.T(t.See)) + (t.When == DateTime.MinValue ? "" : " " + Lang.T("Замечено в " + Dates.Time(t.When) + ".")), Look.Text);
                if (t.Why != "") Say("Вероятная причина: ", t.Why, Look.Text); if (t.Do != "") Say("Что сделать: ", t.Do, Look.Text); plain += "\n";
                if (t.Learn != "") box.Children.Add(Link(t.Learn == "cable" ? "Как проверить кабель" : "Как это работает и как включить", () => new LearnWindow(this, t.Who, t.Learn).ShowDialog(this))); if (t.Learn == "ports") box.Children.Add(Link("Подключить свич к сканеру...", async () => { if (await connect(this) && again.IsEnabled) Check(); }));
                var off = new CheckBox { Content = Hints.This, IsChecked = hints.Muted(t.Key) }; off.IsCheckedChanged += delegate { bool b = off.IsChecked == true; hints.Mute(t.Key, b); state.Text = b ? Hints.Back : ""; }; box.Children.Add(off);
            }
            if (full) { Say("Что проверено", "", Look.Muted).Margin = new Thickness(0, 14, 0, 0); Say("", Advice.Scope(f).TrimEnd(), Look.Muted); }
        }
    }
}
