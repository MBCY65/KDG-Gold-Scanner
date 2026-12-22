// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace KdgNetScanner
{
    partial class MainWindow
    {
        async void ChooseSubnets()
        {
            var a = nets.SelectedItem as Adapter;
            if (scanner != null || a == null) { Say(a == null ? "Сеть не найдена: подключите кабель или Wi-Fi, адреса подставятся сами" : "Сканирование ещё идёт, карта пополняется."); return; }
            int at = turn;
            var routes = new Routes(a, Net.Adapters(), set.Subnets);
            int result = await new SubnetsWindow(this, routes, set).ShowDialog<int>(this);
            if (result == 0) return;
            try { set.Save(); } catch (Exception ex) { Say("Настройки не сохранены:\n" + ex.Message); }
            if (result != 2 || scanner != null || at != turn || a != nets.SelectedItem) return;
            uint first, last;
            if (!Routes.HomeRange(a, from.Text, to.Text, out first, out last))
            { Say("Слишком большой диапазон: не больше 4096 адресов за раз"); return; }
            tabs.Go(0); table.SortCol = 14; table.SortDown = false;
            ScanRange(first, last, false, routes.Rows);
        }
    }

    sealed class SubnetsWindow : Sub
    {
        readonly StackPanel rows = new StackPanel { Spacing = 5 };
        readonly TextBlock state = Label("Проверяю...");
        readonly Routes routes;
        volatile bool closed;
        static TextBlock Label(string s) { return new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center }; }
        static Grid Line(params Control[] fields)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("38,175,180,160,*,105"), MinWidth = 845 };
            for (int i = 0; i < fields.Length; i++)
            {
                Grid.SetColumn(fields[i], i); fields[i].Margin = new Thickness(3, 0); g.Children.Add(fields[i]);
            }
            return g;
        }
        public SubnetsWindow(Window owner, Routes data, Settings set) : base(owner, Routes.Title, 945, 490)
        {
            routes = data;
            var cidr = new TextBox { Width = 170, PlaceholderText = "10.1.2.0/24" };
            var threads = new TextBox { Width = 65, Text = set.VpnThreads.ToString() };
            var timeout = new TextBox { Width = 85, Text = set.VpnTimeout.ToString() };
            rows.Children.Add(Line(Label(""), Label("Подсеть"), Label("Моё название"), Label(Routes.Source), Label(Routes.Gateway)));
            var scroll = new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            var add = Act(Routes.AddText, () => {
                var r = routes.AddManual(cidr.Text);
                if (r == null) { state.Text = Lang.T(Routes.Invalid); return; }
                r.Selected = !r.Large; Append(r); cidr.Text = ""; state.Text = Lang.T(Routes.Limit);
                Avalonia.Threading.Dispatcher.UIThread.Post(scroll.ScrollToEnd);
            });
            Action<int> finish = n => {
                if (!routes.Save(set, threads.Text, timeout.Text)) { state.Text = Lang.T(Routes.Bounds); return; }
                Close(n);
            };
            var go = Act(Routes.Scan, () => finish(2)); var save = Act("Сохранить", () => finish(1));
            var tools = new WrapPanel { Children = { Label("CIDR"), cidr, add, Label(Routes.Threads), threads, Label(Routes.Timeout), timeout } };
            foreach (Control c in tools.Children) c.Margin = new Thickness(4);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { save, go, Act("Отмена", Close) } };
            foreach (Control c in actions.Children) c.Margin = new Thickness(4);
            var body = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto,Auto"), Margin = new Thickness(14) };
            foreach (var c in new Control[] { scroll, state, tools, actions }) { Grid.SetRow(c, body.Children.Count); body.Children.Add(c); }
            Content = body;
            go.IsEnabled = save.IsEnabled = add.IsEnabled = false;
            Closed += delegate { closed = true; };
            Opened += async delegate {
                try { await Task.Run(() => data.Discover(set.Switches, () => closed)); }
                catch (Exception) { if (!closed) state.Text = Lang.T("Ошибка"); return; }
                if (closed) return;
                foreach (var r in data.Rows) Append(r);
                state.Text = Lang.T(Routes.Limit); go.IsEnabled = save.IsEnabled = add.IsEnabled = true;
            };
        }

        void Append(Subnet r)
        {
            var check = new CheckBox { IsChecked = r.Selected, IsEnabled = !r.Large };
            var name = new TextBox { MaxLength = 64, Text = r.Name };
            name.TextChanged += delegate { r.Name = Names.Tidy(name.Text, 64); };
            check.IsCheckedChanged += delegate { r.Selected = check.IsChecked == true; };
            var via = new TextBlock { Classes = { Words.Raw }, Text = r.Via, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            Grid row = null;
            var drop = Act("Удалить", () => { routes.Rows.Remove(r); rows.Children.Remove(row); });
            drop.IsVisible = r.Manual;
            row = Line(check, Label(r.Cidr + (r.Large ? " >4096" : "")), name, Label(r.Source), via, drop);
            rows.Children.Add(row);
        }
    }
}
