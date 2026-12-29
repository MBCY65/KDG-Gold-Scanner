// SPDX-License-Identifier: Apache-2.0
using System;
using System.Drawing;
using System.Windows.Forms;

namespace KdgNetScanner
{
    sealed class IpPlanForm : Form
    {
        readonly IpPlan plan;
        readonly ListView table = new ListView { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, ShowItemToolTips = true,
            MultiSelect = false, HideSelection = false, GridLines = true, AccessibleName = IpPlan.Title };
        readonly NumericUpDown page = new NumericUpDown { Minimum = 1 };
        readonly TextBox purpose = new TextBox { MaxLength = 128, AccessibleName = IpPlan.Purpose };
        readonly TextBox note = new TextBox { MaxLength = 512, AccessibleName = "Комментарий" };
        readonly Label address = Word("");
        readonly Button save = new Button { AutoSize = true, Text = IpPlan.Add };
        readonly Button remove = new Button { AutoSize = true, Text = IpPlan.Delete };
        AddressRow selected;

        static Label Word(string text) { return new Label { Text = text, AutoSize = true, UseMnemonic = false, Margin = new Padding(6, 7, 3, 3) }; }

        public IpPlanForm(Font font, Icon icon, float scale, IpPlan plan)
        {
            this.plan = plan;
            Text = IpPlan.Title;
            Font = font; Icon = icon; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            Func<int, int> z = n => (int)(n * scale);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(z(1130), area.Width - z(60)), Math.Min(z(600), area.Height - z(80)));
            MinimumSize = new Size(z(480), z(350));
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(z(5)) };
            var info = Word(plan.Info);
            top.Controls.Add(info);
            top.SizeChanged += delegate { info.MaximumSize = new Size(Math.Max(z(200), top.Width - z(30)), 0); };
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(z(5)) };
            var suggest = new Button { Text = IpPlan.SuggestText, AutoSize = true };
            page.Width = z(95); page.Maximum = plan.Pages; page.Value = plan.Home + 1;
            if (plan.Pages > 1) bottom.Controls.AddRange(new Control[] { page, Word("/ " + plan.Pages) });
            purpose.Width = z(155); note.Width = z(215);
            bottom.Controls.AddRange(new Control[] { suggest, address, Word(IpPlan.Purpose), purpose, Word("Комментарий"), note, save, remove });
            int[] widths = { 125, 210, 170, 170, 165, 65, 130, 170 };
            for (int i = 0; i < widths.Length; i++) table.Columns.Add(Lang.T(IpPlan.Heads[i]), z(widths[i]));
            Controls.Add(table); Controls.Add(top); Controls.Add(bottom);
            Theme.Apply(this);
            table.SelectedIndexChanged += delegate { Pick(table.SelectedItems.Count == 0 ? null : (AddressRow)table.SelectedItems[0].Tag); };
            purpose.TextChanged += delegate { save.Enabled = selected != null && !selected.Boundary && purpose.Text.Trim() != ""; };
            page.ValueChanged += delegate { Fill(0); };
            suggest.Click += delegate
            {
                uint? ip = plan.Suggest(DateTime.Now);
                if (ip.HasValue) { page.Value = plan.PageOf(ip.Value) + 1; Fill((int)(ip.Value % 256)); }
                Theme.Say(this, !ip.HasValue ? plan.NoSuggestion : Net.ToText(ip.Value) + "\n" + Lang.T(IpPlan.Caution),
                    IpPlan.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            save.Click += delegate { Change(false); };
            remove.Click += delegate { Change(true); };
            Shown += delegate { Fill(0); };
        }

        void Fill(int index)
        {
            table.BeginUpdate();
            table.Items.Clear();
            foreach (AddressRow row in plan.Page((int)page.Value - 1))
            {
                string[] cells = row.Cells();
                table.Items.Add(new ListViewItem(cells) { Tag = row, ForeColor = row.Conflict ? Theme.Warm : Theme.Text,
                    ToolTipText = Theme.Fold(string.Join("  ", cells)) });
            }
            table.EndUpdate();
            table.Items[index].Selected = table.Items[index].Focused = true;
            table.Items[index].EnsureVisible();
        }

        void Pick(AddressRow row)
        {
            selected = row;
            address.Text = row == null ? "" : Net.ToText(row.Ip);
            Reservation r = row == null ? null : row.Reserve;
            purpose.Enabled = note.Enabled = row != null && !row.Boundary;
            purpose.Text = r == null ? "" : r.Purpose;
            note.Text = r == null ? "" : r.Comment;
            save.Enabled = remove.Enabled = r != null;
        }

        void Change(bool delete)
        {
            AddressRow row = selected;
            if (row == null) return;
            if (delete && Theme.Say(this, Lang.T(IpPlan.Delete) + "?\n" + Net.ToText(row.Ip), IpPlan.Title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, null, null, true) != DialogResult.Yes) return;
            try { plan.Change(row.Ip, delete ? null : purpose.Text, note.Text); Fill(table.SelectedIndices[0]); }
            catch (Exception ex) { Theme.Say(this, ex.Message, IpPlan.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        protected override bool ProcessCmdKey(ref Message m, Keys key)
        {
            if (key == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref m, key);
        }
    }
}
