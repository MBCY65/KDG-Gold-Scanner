// SPDX-License-Identifier: Apache-2.0
// Окно "Качество связи": замер до устройства и до роутера одновременно.
using System;
using System.Globalization;
using System.Linq;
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
    /// <summary>График ответов одного адреса.</summary>
    sealed class QualityChart : Control
    {
        double[] cells = Array.Empty<double>(); int top = 5;
        public QualityChart() { MinHeight = 60; ClipToBounds = true; this.Left(); }
        public void Put(double[] now, int scale) { cells = now; top = scale; InvalidateVisual(); }

        static FormattedText Mark(string s) { return new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, new SolidColorBrush(Look.Text)); }
        public override void Render(DrawingContext g)
        {
            g.FillRectangle(new SolidColorBrush(Look.Back), new Rect(Bounds.Size));
            FormattedText high = Mark(Quality.Scale(top)), zero = Mark("0");
            double left = Mark("1000 " + Quality.Scale(top)).Width;      // место одно и то же при любой шкале: график не прыгает
            var r = new Rect(left, 5, Math.Max(0, Bounds.Width - left - 6), Math.Max(0, Bounds.Height - 10)); if (r.Width < 10 || r.Height < 10) return;
            var line = new Pen(new SolidColorBrush(Look.Line));
            foreach (double y in new[] { r.Top, r.Top + r.Height / 2, r.Bottom }) g.DrawLine(line, new Point(r.Left, y), new Point(r.Right, y));
            g.DrawText(high, new Point(left - high.Width - 6, 0)); g.DrawText(zero, new Point(left - zero.Width - 6, Bounds.Height - zero.Height));
            IBrush good = new SolidColorBrush(Look.Link(Look.Back)), bad = new SolidColorBrush(Look.Stop);
            foreach (Quality.Bar b in Quality.Bars(cells, top))
            {
                double w = b.Width * r.Width, h = Math.Max(2, b.Height * r.Height);
                g.FillRectangle(b.Lost ? bad : good, new Rect(r.Left + b.X * r.Width, r.Bottom - h, Math.Max(1, w - (w >= 3 ? 1 : 0)), h));
            }
        }
    }

    sealed class QualityWindow : Sub
    {
        readonly RadioButton half = new RadioButton { Content = Quality.Half, IsChecked = true, GroupName = "time" }, minute = new RadioButton { Content = Quality.Minute, GroupName = "time" };
        readonly Button go, copy;
        readonly TextBlock state = Line(false), verdict = Line(true);
        readonly TextBlock[] numbers = { Line(false), Line(false) };
        readonly QualityChart[] charts = { new QualityChart(), new QualityChart() };
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        readonly string name; readonly uint ip, gateway; readonly Func<bool> scanning, moved; readonly Func<string[]> road;
        CancellationTokenSource stop; QualityRun run; bool busy, shut;

        // Имя устройства вписал человек: перевод делаем сами, до подстановки
        static TextBlock Line(bool bold)
        {
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal }; t.Classes.Add(Words.Raw); return t;
        }

        public QualityWindow(Window on, string device, uint address, uint router, Func<bool> scan, Func<bool> other, Func<string[]> path) : base(on, Quality.Title, 720, router != 0 && router != address ? 620 : 460)
        {
            MinWidth = 540; MinHeight = router != 0 && router != address ? 580 : 440;
            name = device; ip = address; gateway = router == address ? 0 : router; scanning = scan; moved = other; road = path;
            var body = new Grid { Margin = new Thickness(16, 8) };
            Action<Control, bool> add = (c, tall) => { body.RowDefinitions.Add(new RowDefinition(tall ? new GridLength(1, GridUnitType.Star) : GridLength.Auto)); Grid.SetRow(c, body.RowDefinitions.Count - 1); body.Children.Add(c); };
            for (int i = 0; i < (gateway != 0 ? 2 : 1); i++)
            {
                TextBlock head = Line(true); head.Margin = new Thickness(0, 8, 0, 2); numbers[i].Margin = new Thickness(0, 0, 0, 4);
                head.Text = Lang.T(Quality.Heads[i]) + ": " + (i == 0 ? (name == "" ? "" : name + "  ") + Net.ToText(ip) : Net.ToText(gateway));
                AutomationProperties.SetName(charts[i], Lang.T(Quality.Heads[i]));
                add(head, false); add(numbers[i], false); add(charts[i], true);
            }
            verdict.Margin = new Thickness(0, 10, 0, 8); add(verdict, false);
            TextBlock legend = Line(false), about = Line(false); legend.Text = Lang.T(Quality.Legend); about.Text = Lang.T(Quality.About);
            legend.Margin = about.Margin = new Thickness(0, 0, 0, 6); add(legend, false); add(about, false);

            go = Act(Quality.Halt, () => { if (stop != null) stop.Cancel(); else if (!busy) Begin(); });
            copy = Act(Why.Copy, async () =>
            {
                try
                {
                    if (Clipboard == null) throw new InvalidOperationException();
                    await Clipboard.SetTextAsync(Quality.Text(name, run)); state.Text = Lang.T("Скопировано");
                }
                catch (Exception) { state.Text = Lang.T("Буфер обмена занят другой программой"); }
            });
            state.VerticalAlignment = VerticalAlignment.Center;
            var row = new WrapPanel { Margin = new Thickness(8, 5) };
            foreach (Control c in new Control[] { go, copy, half, minute, state }) { c.Margin = new Thickness(4, 2, 8, 2); row.Children.Add(c); }
            var foot = new Border { Background = new SolidColorBrush(Look.Panel), Child = row };
            var dock = new DockPanel(); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot); dock.Children.Add(body); Content = dock;
            timer.Tick += delegate { Show(false); };
            Opened += delegate { Begin(); };
            Closed += delegate { shut = true; timer.Stop(); stop?.Cancel(); };
            KeyDown += (s, e) => { if (e.Key == Key.F5 && !busy) Begin(); };
        }

        async void Begin()
        {
            if (moved()) { half.IsEnabled = minute.IsEnabled = go.IsEnabled = false; state.Text = Lang.T(Quality.Changed); return; }      // прежний результат остаётся и на экране, и в копии
            busy = true; half.IsEnabled = minute.IsEnabled = copy.IsEnabled = false; go.Content = Quality.Halt; verdict.Text = "";
            var mine = stop = new CancellationTokenSource(); run = new QualityRun(ip, gateway, minute.IsChecked == true ? 60 : 30) { Elsewhere = moved, Road = road };
            QualityRun now = run; Show(false); timer.Start();
            try { await Task.Run(() => now.Go(mine.Token)); }
            finally { stop = null; mine.Dispose(); }      // здесь потоки замера уже закончились
            if (shut) return;
            timer.Stop(); Show(true); busy = false;
            copy.IsEnabled = true; half.IsEnabled = minute.IsEnabled = go.IsEnabled = !moved(); go.Content = Quality.Again; state.Text = "";
        }

        void Show(bool done)
        {
            if (scanning()) run.Mixed = true;
            // В другой сети под этим адресом чужое устройство: ни продолжать, ни повторять нельзя
            if (busy && moved()) { run.Spoiled = Quality.Moved; if (stop != null) stop.Cancel(); }
            var all = new[] { run.Device, run.Router }.Where(s => s != null).ToArray();
            var cells = all.Select(s => s.Copy()).ToArray(); var count = cells.Select(c => new QualityNumbers(c)).ToArray(); int top = Quality.Top(count.Select(c => c.Worst).ToArray());
            for (int i = 0; i < all.Length; i++) { bool bad = done && run.Spoiled != null; numbers[i].Text = bad ? "" : Quality.Line(count[i]); charts[i].Put(bad ? new double[0] : cells[i], top); }
            if (done) verdict.Text = string.Join(" ", run.Verdict().Select(Lang.T)); else state.Text = Quality.Progress(run);
        }
    }
}
