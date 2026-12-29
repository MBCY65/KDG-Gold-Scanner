// SPDX-License-Identifier: Apache-2.0
using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KdgNetScanner
{
    sealed class WhyWindow : Sub
    {
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly StackPanel box = new StackPanel { Margin = new Thickness(16, 12), Spacing = 4 };
        readonly ScrollViewer scroll;
        readonly Button again, copy, more, offline, slow, dns, direct;
        readonly TextBlock state = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        Why result;
        internal Func<System.Collections.Generic.List<Switch>> Recent;
        bool expanded, dnsPage, slowMode;

        public WhyWindow(Window on) : base(on, Why.Title, 760, 600)
        {
            offline = Act(Why.Offline, () => Start(false));
            slow = Act(Why.SlowMode, () => Start(true));
            var modes = new WrapPanel { Margin = new Thickness(8, 5) };
            foreach (Button b in new[] { offline, slow }) { b.Margin = new Thickness(4); modes.Children.Add(b); }
            again = Act("Проверить снова", () => Check(false));
            dns = Act(Why.DnsPage, () => { dnsPage = !dnsPage; Render(); });
            direct = Act(Why.Direct, () => Check(true));
            copy = Act(Why.Copy, async () =>
            {
                try
                {
                    if (Clipboard == null) throw new InvalidOperationException();
                    await Clipboard.SetTextAsync(result.Text(true, false));
                    state.Text = "Скопировано";
                }
                catch (Exception) { state.Text = "Буфер обмена занят другой программой"; }
            });
            more = Act(Why.More, () => { expanded = !expanded; Render(); });
            again.IsVisible = copy.IsVisible = more.IsVisible = dns.IsVisible = direct.IsVisible = false;
            box.Children.Add(new TextBlock { Text = Lang.T(Why.Notice), TextWrapping = TextWrapping.Wrap });
            var row = new WrapPanel { Margin = new Thickness(8, 5) };
            foreach (Control c in new Control[] { again, copy, more, dns, direct, state }) { c.Margin = new Thickness(4, 2, 6, 2); row.Children.Add(c); }
            var foot = new Border { Background = new SolidColorBrush(Look.Panel), Child = row };
            scroll = new ScrollViewer { Content = box };
            var dock = new DockPanel(); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot);
            DockPanel.SetDock(modes, Dock.Top); dock.Children.Add(modes); dock.Children.Add(scroll); Content = dock;
            Closed += delegate { stop.Cancel(); };
            KeyDown += (s, e) => { if (e.Key == Key.F5 && again.IsEnabled && result != null) Check(false); };
        }

        void Start(bool mode)
        {
            slowMode = mode;
            expanded = dnsPage = false;
            Check(false);
        }

        async void Check(bool query)
        {
            offline.IsEnabled = slow.IsEnabled = dns.IsEnabled = direct.IsEnabled = again.IsEnabled = copy.IsEnabled = more.IsEnabled = false;
            state.Text = "";
            var busy = new TextBlock { Text = Lang.T("Проверяю...") };
            box.Children.Clear(); box.Children.Add(busy);
            var progress = new Progress<string>(s => busy.Text = Lang.T("Проверяю...") + " " + Lang.T(s));
            var token = stop.Token;
            try
            {
                if (query) result.Replies = await Task.Run(() => new WhyProbe().DirectQueries(result, token));
                else
                {
                    result = await Task.Run(() => new WhyProbe().Run(token, progress, slowMode));
                    if (Recent != null) result.Switches = Recent();
                }
            }
            catch (OperationCanceledException) { return; }
            if (token.IsCancellationRequested) return;
            offline.IsEnabled = slow.IsEnabled = dns.IsEnabled = direct.IsEnabled = again.IsEnabled = copy.IsEnabled = more.IsEnabled = true;
            Render();
        }

        void Render()
        {
            again.IsVisible = copy.IsVisible = dns.IsVisible = true;
            more.IsVisible = !dnsPage;
            direct.IsVisible = dnsPage && result.CanQuery;
            dns.Content = Lang.T(dnsPage ? Why.Back : Why.DnsPage);
            more.Content = Lang.T(expanded ? "Скрыть подробности" : Why.More);
            box.Children.Clear();
            string text = dnsPage ? result.DnsText(true) : result.Text(expanded, true);
            foreach (string line in text.Split(Environment.NewLine))
            {
                var t = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
                t.Classes.Add(Words.Raw); t.Text = line;
                if (line == Lang.T(Why.Happened) || line == Lang.T(Why.Do) || line == Lang.T(Why.More) || line == Lang.T(Why.DnsPage)) t.FontWeight = FontWeight.Bold;
                t.Foreground = new SolidColorBrush(line.StartsWith("[!]") ? Look.Warm : line.StartsWith("[OK]") ? Look.Play : Look.Text);
                box.Children.Add(t);
            }
            Dispatcher.UIThread.Post(() => { if (expanded && !dnsPage) scroll.ScrollToEnd(); else scroll.ScrollToHome(); }, DispatcherPriority.Loaded);
        }
    }
}
