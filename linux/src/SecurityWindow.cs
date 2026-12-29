// SPDX-License-Identifier: Apache-2.0
using System;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace KdgNetScanner
{
    sealed class SecurityWindow : Sub
    {
        readonly SecurityView view;
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly StackPanel box = new StackPanel { Margin = new Thickness(16, 12), Spacing = 12 };
        readonly ScrollViewer scroll;
        readonly Button again, copy;
        readonly TextBlock state = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        string report;

        public SecurityWindow(Window on, SecurityView view) : base(on, view.Title, 760, 560)
        {
            this.view = view;
            again = Act("Проверить снова", Check);
            copy = Act(Why.Copy, async () =>
            {
                try
                {
                    if (Clipboard == null) throw new InvalidOperationException();
                    await Clipboard.SetTextAsync(report);
                    state.Text = "Скопировано";
                }
                catch (Exception) { state.Text = "Буфер обмена занят другой программой"; }
            });
            var row = new WrapPanel { Margin = new Thickness(8, 5) };
            foreach (Control c in new Control[] { again, copy, state }) { c.Margin = new Thickness(4, 2, 6, 2); row.Children.Add(c); }
            var foot = new Border { Background = new SolidColorBrush(Look.Panel), Child = row };
            scroll = new ScrollViewer { Content = box };
            var dock = new DockPanel(); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot); dock.Children.Add(scroll); Content = dock;
            Opened += delegate { Check(); };
            Closed += delegate { stop.Cancel(); };
            KeyDown += (s, e) => { if (e.Key == Key.F5 && again.IsEnabled) Check(); };
        }

        async void Check()
        {
            again.IsEnabled = copy.IsEnabled = false;
            state.Text = "";
            box.Children.Clear();
            box.Children.Add(new TextBlock { Text = Lang.T("Проверяю...") });
            var token = stop.Token;
            try { report = await view.Read(token); }
            catch (OperationCanceledException) { return; }
            if (token.IsCancellationRequested) return;
            box.Children.Clear();
            foreach (string block in report.Split("\n\n"))
            {
                var panel = new StackPanel { Spacing = 3 };
                foreach (string line in block.Split('\n'))
                {
                    var t = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
                    t.Classes.Add(Words.Raw); t.Text = line;
                    if (panel.Children.Count == 0) t.FontWeight = FontWeight.Bold;
                    t.Foreground = new SolidColorBrush(line.StartsWith("[!]") ? Look.Warm : Look.Text);
                    panel.Children.Add(t);
                }
                box.Children.Add(panel);
            }
            scroll.ScrollToHome();
            again.IsEnabled = copy.IsEnabled = true;
        }
    }
}
