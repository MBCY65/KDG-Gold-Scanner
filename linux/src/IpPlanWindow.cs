// SPDX-License-Identifier: Apache-2.0
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KdgNetScanner
{
    sealed class AddressSheet : Sheet<AddressRow>
    {
        public AddressSheet()
        {
            Widths = new double[] { 125, 210, 170, 170, 165, 65, 130, 170 };
            CanSort = false;
            Widen();
        }
        protected override string[] Heads { get { return IpPlan.Heads; } }
        AddressRow last;
        string[] cells;
        protected override string Text(AddressRow row, int c)
        {
            if (row != last || c == 0) { cells = row.Cells(); last = row; }
            return cells[c];
        }
        protected override string Tip(AddressRow row, int c) { return row.Cells()[c]; }
        protected override Color Ink(AddressRow row) { return row.Conflict ? Look.Warm : Look.Text; }
    }

    sealed class IpPlanWindow : Sub
    {
        readonly IpPlan plan;
        readonly AddressSheet table = new AddressSheet();
        readonly NumericUpDown page = new NumericUpDown { Minimum = 1, Width = 135, FormatString = "0" };
        readonly TextBlock address = new TextBlock();
        readonly TextBox purpose = new TextBox { Width = 155, MaxLength = 128 };
        readonly TextBox note = new TextBox { Width = 215, MaxLength = 512 };
        readonly Button save, remove;
        AddressRow selected;

        public IpPlanWindow(Window on, IpPlan plan) : base(on, IpPlan.Title, 1130, 600)
        {
            this.plan = plan;
            var top = new TextBlock { Text = plan.Info, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8) };
            var foot = new WrapPanel { Margin = new Thickness(8, 5) };
            save = Act(IpPlan.Add, () => Change(false));
            remove = Act(IpPlan.Delete, () => Change(true));
            page.Maximum = plan.Pages;
            page.Value = plan.Home + 1;
            if (plan.Pages > 1)
            {
                foot.Children.Add(page);
                foot.Children.Add(new TextBlock { Text = "/ " + plan.Pages, VerticalAlignment = VerticalAlignment.Center });
            }
            foreach (Control c in new Control[] { Act(IpPlan.SuggestText, Suggest), address,
                new TextBlock { Text = IpPlan.Purpose }, purpose, new TextBlock { Text = "Комментарий" }, note, save, remove })
            {
                c.Margin = new Thickness(4, 2);
                c.VerticalAlignment = VerticalAlignment.Center;
                foot.Children.Add(c);
            }
            var dock = new DockPanel();
            DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top);
            DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot);
            dock.Children.Add(table.Framed());
            Content = dock;
            page.ValueChanged += delegate { Fill(0); };
            table.Clicked += Pick;
            table.Followed = () => true;
            table.Linked += (row, link) => Pick(row);
            purpose.TextChanged += delegate { save.IsEnabled = selected != null && !selected.Boundary && !string.IsNullOrWhiteSpace(purpose.Text); };
            Opened += delegate { Fill(0); };
        }

        void Fill(int index)
        {
            int number = (int)Math.Clamp(page.Value ?? 1, 1, plan.Pages);
            table.Show(plan.Page(number - 1));
            table.Pick(index);
            Pick(table.Current);
        }

        void Pick(AddressRow row)
        {
            selected = row;
            address.Text = Net.ToText(row.Ip);
            purpose.IsEnabled = note.IsEnabled = !row.Boundary;
            purpose.Text = row.Reserve?.Purpose ?? "";
            note.Text = row.Reserve?.Comment ?? "";
            save.IsEnabled = remove.IsEnabled = row.Reserve != null;
        }

        async void Change(bool delete)
        {
            AddressRow row = selected;
            if (row == null) return;
            if (delete && !await Ask.Sure(this, Lang.T(IpPlan.Delete) + "?\n" + Net.ToText(row.Ip))) return;
            try
            {
                plan.Change(row.Ip, delete ? null : purpose.Text, note.Text);
                Fill(table.Rows.IndexOf(row));
            }
            catch (Exception ex) { await Ask.Say(this, ex.Message); }
        }

        async void Suggest()
        {
            uint? ip = plan.Suggest(DateTime.Now);
            if (ip.HasValue)
            {
                page.Value = plan.PageOf(ip.Value) + 1;
                Fill((int)(ip.Value % 256));
            }
            await Ask.Say(this, !ip.HasValue ? plan.NoSuggestion : Net.ToText(ip.Value) + "\n" + Lang.T(IpPlan.Caution));
        }
    }
}
