// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KdgNetScanner
{
    /// <summary>Путь до интернета рисунком: устройства по порядку, обрыв красным, за ним - неизвестно.</summary>
    sealed class RoadStrip : Control
    {
        List<Why.Hop> road = new List<Why.Hop>();
        public RoadStrip() { Height = 92; IsVisible = false; ClipToBounds = true; this.Left(); }
        public void Put(Why why)
        {
            road = why == null || why.Slow ? new List<Why.Hop>() : why.Chain(); AutomationProperties.SetName(this, road.Count == 0 ? "" : Lang.T(Why.Road) + ": " + why.ChainText(true));
            IsVisible = road.Count > 0; InvalidateVisual();
        }

        static FormattedText Words(string s, double size, bool bold, double wide, int lines)
        {
            return new FormattedText(s, CultureInfo.CurrentCulture, Lang.Right(s) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, new SolidColorBrush(Look.Text))
                { MaxTextWidth = Math.Max(1, wide), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
        }

        public override void Render(DrawingContext g)
        {
            g.FillRectangle(new SolidColorBrush(Look.Back), new Rect(Bounds.Size)); if (road.Count == 0) return;
            bool near = Bounds.Width < 110 * road.Count; double gap = near ? 14 : 26, side = near ? 8 : 16, wide = (Bounds.Width - 2 * side - gap * (road.Count - 1)) / road.Count, size = 13; const double high = 46, y = 12; if (wide < 10) return;
            foreach (Why.Hop h in road) foreach (string word in Lang.T(h.Name).Split(' ')) if (Words(word, 13, true, 1000, 1).WidthIncludingTrailingWhitespace > wide - 8) size = 11.5;      // длинное слово в узком окне - мельче, а не с многоточием
            for (int i = 0; i < road.Count; i++)
            {
                Why.Hop h = road[i]; double x = side + (Lang.Rtl ? road.Count - 1 - i : i) * (wide + gap), mid = y + high / 2;
                Color c = h.State == Why.At.Good ? Look.Play : h.State == Why.At.Broken ? Look.Stop : Look.Muted; var ink = new SolidColorBrush(c);
                var pen = new Pen(ink, h.State == Why.At.Broken ? 2.5 : 1.5, h.State == Why.At.Unknown ? DashStyle.Dash : null);
                g.DrawRectangle(new SolidColorBrush(Look.Mix(Look.Back, c, h.State == Why.At.Unknown ? 0.04 : 0.14)), pen, new Rect(x, y, wide, high));
                if (i > 0)
                {
                    double from = Lang.Rtl ? x + wide : x - gap; g.DrawLine(pen, new Point(from + 2, mid), new Point(from + gap - 2, mid));
                    if (h.State == Why.At.Broken) { var cross = new Pen(ink, 3); double cx = from + gap / 2; g.DrawLine(cross, new Point(cx - 6, mid - 6), new Point(cx + 6, mid + 6)); g.DrawLine(cross, new Point(cx - 6, mid + 6), new Point(cx + 6, mid - 6)); }
                }
                FormattedText name = Words(Lang.T(h.Name), size, h.State == Why.At.Broken, wide - 6, 2); g.DrawText(name, new Point(x + 3, mid - name.Height / 2));
                if (h.Note != "") g.DrawText(Words(h.Note, 11.5, false, wide + gap - 4, 1), new Point(x - gap / 2 + 2, y + high + 5));
            }
        }
    }

    sealed class WhyWindow : Sub
    {
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly StackPanel box = new StackPanel { Margin = new Thickness(16, 12), Spacing = 4 };
        readonly ScrollViewer scroll;
        readonly Button again, copy, more, offline, slow, dns, direct;
        readonly TextBlock state = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        Why result;
        readonly RoadStrip road = new RoadStrip();
        internal Func<Around> Near;
        bool expanded, dnsPage, slowMode;

        public WhyWindow(Window on) : base(on, Why.Title, 760, 600)
        {
            MinWidth = 520; MinHeight = 380;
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
            DockPanel.SetDock(modes, Dock.Top); dock.Children.Add(modes); DockPanel.SetDock(road, Dock.Top); dock.Children.Add(road); dock.Children.Add(scroll); Content = dock;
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
            state.Text = ""; if (!query) road.Put(null);
            var busy = new TextBlock { Text = Lang.T("Проверяю...") };
            box.Children.Clear(); box.Children.Add(busy);
            var progress = new Progress<string>(s => busy.Text = Lang.T("Проверяю...") + " " + Lang.T(s));
            var token = stop.Token;
            try
            {
                if (query) result.Replies = await Task.Run(() => new WhyProbe().DirectQueries(result, token));
                else
                {
                    Around near = Near == null ? new Around() : Near();
                    result = await Task.Run(() => new WhyProbe { Around = near }.Run(token, progress, slowMode));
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
            road.Put(dnsPage ? null : result);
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
