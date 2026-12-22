// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace KdgNetScanner
{
    partial class MainWindow
    {
        Button range, why;
        bool manualWidths, narrowToolbar;
        Action fitToolbar;

        void LoadColumns()
        {
            table.OnScreen = set.ViewOrder;
            table.Compact = set.Compact;
            table.Hidden.Clear();
            foreach (string x in set.ViewHidden.Split(','))
                if (int.TryParse(x, out int c) && c > 0 && c < Table.Names.Length) table.Hidden.Add(c);
            if (!set.Compact) table.Hidden.Add(16);
            else { table.Hidden.Remove(12); table.Hidden.Add(9); }
            table.Defaults();
            manualWidths = set.ViewColumns != "";
            string[] widths = set.ViewColumns.Split(',');
            for (int i = 0; i < widths.Length && i < table.Widths.Length; i++)
                if (ViewLayout.TryWidth(widths[i], 30, out int w)) { table.Pinned[i] = true; table.Widths[i] = w; }
            if (!table.Pinned[13]) table.Widths[13] = Math.Max(table.Widths[13], table.ActNeed());
            table.RememberWidths();
            FitColumns();
        }

        void FitColumns()
        {
            table.FitWidths();
            table.Show(table.Rows);
        }

        void StoreWidths()
        {
            if (manualWidths) set.ViewColumns = string.Join(",", table.Preferred.Select((x, i) => table.Pinned[i] ? x : 0));
        }

        void SelectView(bool compact, bool reset)
        {
            if (!reset && set.Compact == compact) return;
            StoreWidths();
            set.Compact = compact;
            if (reset && !compact) set.PreviousOrder = set.FB1Details = false;
            if (reset) { set.ViewHidden = compact ? ViewLayout.CompactHidden : "11"; set.ViewColumns = ""; }
            LoadColumns(); table.Show(table.Rows); fitToolbar(); SaveSettings(); ScheduleFit();
        }

        Control BuildToolbar()
        {
            StackPanel Row(params Control[] controls)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (Control c in controls)
                {
                    c.VerticalAlignment = VerticalAlignment.Center;
                    c.Margin = new Thickness(3, 2);
                    row.Children.Add(c);
                }
                return row;
            }
            var network = Word("Сеть:");
            var begin = Word("От:");
            var end = Word("До:");
            range = Act("Диапазон ▼", EditRange);
            why = Act(Why.Title, ShowWhy);
            var subnets = Act(Routes.Title, ChooseSubnets);
            var auto = WithTip("Авто", () => FindNet(true), "Определить сеть этого компьютера и подставить её адреса");
            var autoBelow = Act("Авто", () => FindNet(true));
            dirs = Act("Показать папки", Folders);
            var mapButton = WithTip("Карта сети", ShowMap, Lang.T("Карта сети") + " (Ctrl+M) · " + Lang.T("Сохранить картинку..."));
            var pair = Row(scan, why);
            var first = Row(network, nets, range, auto, begin, from, end, to);
            first.Children.Add(pair);
            var label = Word("Фильтр:");
            var right = Row(label, filter, online);
            var second = Row(subnets, autoBelow, dirs, mapButton, tips, compare);
            DockPanel.SetDock(right, Dock.Right);
            var bottom = new DockPanel { Children = { right, second } };
            var box = new StackPanel { Margin = new Thickness(5, 2), Children = { first, bottom } };
            from.Left(); to.Left(); nets.Left();
            void UpdateRange()
            {
                var bounds = ViewLayout.Range(nets.SelectedItem as Adapter);
                bool manual = (from.Text ?? "") != bounds[0] || (to.Text ?? "") != bounds[1];
                range.Content = manual ? "Диапазон: свой ▼" : "Диапазон ▼";
                ToolTip.SetTip(range, from.Text + " - " + to.Text);
            }
            from.TextChanged += delegate { UpdateRange(); };
            to.TextChanged += delegate { UpdateRange(); };
            nets.SelectionChanged += delegate { Dispatcher.UIThread.Post(UpdateRange); };

            // У скрытой кнопки DesiredSize нулевой. Запоминаем замер уже переведённого текста.
            var measured = new System.Collections.Generic.Dictionary<Control, double>();
            double W(Control c)
            {
                if (!c.IsVisible && measured.TryGetValue(c, out double width)) return width;
                c.IsVisible = true;
                c.Measure(Size.Infinity);
                return measured[c] = c.DesiredSize.Width;
            }
            fitToolbar = () =>
            {
                if (box.Bounds.Width <= 0) return;
                bool small = set.Compact;
                range.IsVisible = small;
                begin.IsVisible = end.IsVisible = from.IsVisible = to.IsVisible = !small;
                double group = W(pair);
                var fit = new ToolbarFit(small, box.Bounds.Width - 6,
                    W(network) + group + (small ? W(range) : W(begin) + W(end) + W(from) + W(to)),
                    W(tips) + W(label) + W(online), W(dirs), W(auto), W(subnets), W(compare), W(mapButton), group);
                narrowToolbar = fit.Narrow;
                FitLights();
                dirs.IsVisible = fit.Folders; subnets.IsVisible = fit.Subnets;
                auto.IsVisible = fit.AutoTop; autoBelow.IsVisible = fit.AutoBelow;
                compare.IsVisible = fit.Compare; mapButton.IsVisible = fit.Map;
                nets.Width = fit.Network; filter.Width = fit.Filter;
                if (fit.Wrap && pair.Parent == first) { first.Children.Remove(pair); box.Children.Insert(1, pair); }
                if (!fit.Wrap && pair.Parent == box) { box.Children.Remove(pair); first.Children.Add(pair); }
            };
            box.SizeChanged += delegate { Dispatcher.UIThread.Post(fitToolbar); };
            foreach (Button b in new[] { scan, why, dirs, compare, tips, range })
                b.PropertyChanged += (_, e) => {
                    if (e.Property != Button.ContentProperty) return;
                    measured.Remove(b);
                    Dispatcher.UIThread.Post(fitToolbar);
                };
            return box;
        }

        async void EditRange()
        {
            var w = new Window { Title = "Диапазон адресов...", CanResize = false, SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground,
                RequestedThemeVariant = RequestedThemeVariant, ShowInTaskbar = false, Icon = Icon };
            var a = new TextBox { Text = from.Text, Width = 165 }.Left();
            var b = new TextBox { Text = to.Text, Width = 165 }.Left();
            var auto = Act("Авто", () => {
                var bounds = ViewLayout.Range(nets.SelectedItem as Adapter);
                a.Text = bounds[0]; b.Text = bounds[1];
            });
            var apply = Act("Применить", () => {
                string error = ViewLayout.Validate(a.Text ?? "", b.Text ?? "", out uint x, out uint y);
                if (error != "") { _ = Ask.Say(w, error); return; }
                from.Text = Net.ToText(x); to.Text = Net.ToText(y); w.Close(false);
            });
            apply.IsDefault = true;
            w.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) w.Close(false); };
            w.Content = new StackPanel { Margin = new Thickness(14), Spacing = 6, Children = {
                Word("От:"), a, Word("До:"), b,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { auto, apply } },
                new Separator(), Act(Routes.Title, () => w.Close(true)) } };
            if (range.IsVisible)
            {
                var p = range.PointToScreen(new Point(0, range.Bounds.Height));
                var screen = Screens.ScreenFromPoint(p);
                if (screen != null)
                {
                    w.WindowStartupLocation = WindowStartupLocation.Manual;
                    w.Position = new PixelPoint(Math.Max(screen.WorkingArea.X, Math.Min(p.X, screen.WorkingArea.Right - (int)(300 * screen.Scaling))),
                        Math.Max(screen.WorkingArea.Y, Math.Min(p.Y, screen.WorkingArea.Bottom - (int)(300 * screen.Scaling))));
                }
            }
            if (await w.ShowDialog<bool>(this)) ChooseSubnets();
        }
    }
}
