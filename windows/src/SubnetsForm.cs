// SPDX-License-Identifier: Apache-2.0
using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KdgNetScanner
{
    public partial class MainForm
    {
        void ChooseSubnets()
        {
            var a = cbNet.SelectedItem as Adapter;
            if (scanner != null || a == null) { Warn(a == null ? "Сеть не найдена: подключите кабель или Wi-Fi, адреса подставятся сами" : "Сканирование ещё идёт, карта пополняется."); return; }
            int at = turn;
            var routes = new Routes(a, Net.Adapters(), set.Subnets);
            using (var f = new SubnetsForm(Font, Icon, k, routes, set))
            {
                var result = f.ShowDialog(this);
                if (result != DialogResult.Yes && result != DialogResult.OK) return;
                SaveSettings();
                if (result != DialogResult.Yes || scanner != null || turn != at || cbNet.SelectedItem != a) return;
                uint first, last;
                if (!Routes.HomeRange(a, tbFrom.Text, tbTo.Text, out first, out last))
                { Warn("Слишком большой диапазон: не больше 4096 адресов за раз"); return; }
                tabs.Current = 0; sortCol = 14; sortDesc = false;
                ScanRange(first, last, false, routes.Rows);
            }
        }
    }

    sealed class SubnetsForm : Form
    {
        readonly DataGridView grid = new DataGridView { Dock = DockStyle.Fill, RowHeadersVisible = false,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
        readonly TextBox cidr = new TextBox(), threads = new TextBox(), timeout = new TextBox();
        readonly Label state = new Label { AutoSize = true, Text = "Проверяю..." };
        volatile bool closed;

        public SubnetsForm(Font font, Icon icon, float k, Routes routes, Settings set)
        {
            Text = Routes.Title; Font = font; Icon = icon; StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false; MinimizeBox = false;
            ClientSize = new Size((int)(825 * k), (int)(465 * k));
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(10) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 1; i < 5; i++) body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 8 });
            foreach (string title in new[] { "Подсеть", "Моё название", Routes.Source, Routes.Gateway })
                grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Lang.T(title), ReadOnly = title != "Моё название",
                    MaxInputLength = 64, SortMode = DataGridViewColumnSortMode.NotSortable, FillWeight = title == Routes.Gateway ? 55 : 38 });
            grid.RowTemplate.Height = Font.Height + 12;
            grid.CellBeginEdit += (s, e) => { if (e.ColumnIndex == 0 && ((Subnet)grid.Rows[e.RowIndex].Tag).Large) e.Cancel = true; };
            body.Controls.Add(grid, 0, 0);
            Func<string, Button> button = s => new Button { AutoSize = true, Text = s };
            var add = button(Routes.AddText); var drop = button("Удалить");
            var save = button("Сохранить"); var go = button(Routes.Scan); var cancel = button("Отмена");
            CancelButton = cancel; cancel.DialogResult = DialogResult.Cancel;
            Func<string, Label> label = s => new Label { Text = s, AutoSize = true, Margin = new Padding(4, 7, 4, 3) };
            cidr.Width = (int)(160 * k); threads.Width = timeout.Width = (int)(65 * k);
            threads.Text = set.VpnThreads.ToString(); timeout.Text = set.VpnTimeout.ToString();
            var edit = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Enabled = false };
            edit.Controls.AddRange(new Control[] { label("CIDR"), cidr, add, drop });
            var vpn = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            vpn.Controls.AddRange(new Control[] { label(Routes.Threads), threads, label(Routes.Timeout), timeout });
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
            actions.Controls.AddRange(new Control[] { cancel, go, save });
            body.Controls.Add(state, 0, 1); body.Controls.Add(edit, 0, 2); body.Controls.Add(vpn, 0, 3); body.Controls.Add(actions, 0, 4);
            Controls.Add(body); Theme.Apply(this);
            grid.DefaultCellStyle.ForeColor = Theme.Text; grid.DefaultCellStyle.BackColor = Theme.Back;
            go.Enabled = save.Enabled = false;
            grid.SelectionChanged += delegate { drop.Enabled = grid.CurrentRow != null && grid.CurrentRow.Tag is Subnet && ((Subnet)grid.CurrentRow.Tag).Manual; };
            add.Click += delegate {
                var r = routes.AddManual(cidr.Text);
                if (r == null) { state.Text = Lang.T(Routes.Invalid); return; }
                r.Selected = !r.Large; Append(r); cidr.Clear(); state.Text = Lang.T(Routes.Limit);
                grid.CurrentCell = grid.Rows[grid.Rows.Count - 1].Cells[2]; grid.BeginEdit(true);
            };
            drop.Click += delegate {
                if (grid.CurrentRow == null) return;
                var r = (Subnet)grid.CurrentRow.Tag;
                if (r.Manual) { routes.Rows.Remove(r); grid.Rows.Remove(grid.CurrentRow); }
            };
            Action<DialogResult> finish = result => {
                grid.EndEdit();
                foreach (DataGridViewRow row in grid.Rows)
                {
                    var r = (Subnet)row.Tag;
                    r.Selected = !r.Large && true.Equals(row.Cells[0].Value);
                    r.Name = Names.Tidy(Convert.ToString(row.Cells[2].Value), 64);
                }
                if (!routes.Save(set, threads.Text, timeout.Text)) { state.Text = Lang.T(Routes.Bounds); return; }
                DialogResult = result;
            };
            go.Click += delegate { finish(DialogResult.Yes); };
            save.Click += delegate { finish(DialogResult.OK); };
            FormClosed += delegate { closed = true; };
            Shown += async delegate {
                try { await Task.Run(() => routes.Discover(set.Switches, () => closed)); }
                catch (Exception) { if (!closed) state.Text = Lang.T("Ошибка"); return; }
                if (closed) return;
                foreach (var r in routes.Rows) Append(r);
                state.Text = Lang.T(Routes.Limit); edit.Enabled = go.Enabled = save.Enabled = true;
                drop.Enabled = grid.CurrentRow != null && ((Subnet)grid.CurrentRow.Tag).Manual;
            };
        }

        void Append(Subnet r)
        {
            var row = grid.Rows[grid.Rows.Add(r.Selected, r.Cidr, r.Name, Lang.T(r.Source), r.Via)];
            row.Tag = r;
            if (r.Large) { row.Cells[0].ReadOnly = true; row.Cells[0].ToolTipText = Lang.T(Routes.Limit); row.Cells[1].Value = r.Cidr + " >4096"; }
        }
    }
}
