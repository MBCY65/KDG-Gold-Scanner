// SPDX-License-Identifier: Apache-2.0
using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace KdgNetScanner
{
    sealed class SecurityForm : Form
    {
        readonly SecurityView view;
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly RichTextBox box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false };
        readonly Button again = new Button { AutoSize = true, Text = "Проверить снова" };
        readonly Button copy = new Button { AutoSize = true, Text = Why.Copy };
        readonly Label state = new Label { AutoSize = true };

        public SecurityForm(Font font, Icon icon, float scale, SecurityView view)
        {
            this.view = view;
            Text = box.AccessibleName = view.Title;
            Font = font; Icon = icon; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            Func<int, int> z = n => (int)(n * scale);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(z(760), area.Width - z(60)), Math.Min(z(560), area.Height - z(80)));
            MinimumSize = new Size(z(420), z(300));
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(z(8)), BackColor = SystemColors.MenuBar };
            state.Margin = new Padding(z(8), z(8), 0, 0);
            row.Controls.AddRange(new Control[] { again, copy, state });
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(z(16), z(14), z(4), z(4)) };
            pad.Controls.Add(box); Controls.Add(pad); Controls.Add(row);
            if (Lang.Face != "Segoe UI") box.LanguageOption = 0;
            Theme.Apply(this); pad.BackColor = box.BackColor = Theme.Back; box.ForeColor = Theme.Text;
            again.Click += delegate { Check(); };
            copy.Click += delegate
            {
                try { Clipboard.SetText(box.Text.Replace("\n", "\r\n")); state.Text = "Скопировано"; }
                catch (System.Runtime.InteropServices.ExternalException) { state.Text = "Буфер обмена занят другой программой"; }
            };
            Shown += delegate { Check(); };
            FormClosed += delegate { stop.Cancel(); };
        }

        async void Check()
        {
            again.Enabled = copy.Enabled = false;
            state.Text = "";
            box.Text = Lang.T("Проверяю...");
            var token = stop.Token;
            string text;
            try { text = await view.Read(token); }
            catch (OperationCanceledException) { return; }
            if (token.IsCancellationRequested) return;
            box.Text = text;
            using (var bold = new Font(Font, FontStyle.Bold))
            {
                int start = 0;
                foreach (string line in text.Split('\n'))
                {
                    if (line.StartsWith("[!]") || line.StartsWith("[i]") || line.Contains("  ->  ") && !line.StartsWith(" "))
                    {
                        box.Select(start, line.Length);
                        box.SelectionFont = bold;
                        box.SelectionColor = line.StartsWith("[!]") ? Theme.Warm : Theme.Text;
                    }
                    start += line.Length + 1;
                }
            }
            box.Select(0, 0); box.ScrollToCaret();
            again.Enabled = copy.Enabled = true;
        }

        protected override bool ProcessCmdKey(ref Message m, Keys key)
        {
            if (key == Keys.Escape) { Close(); return true; }
            if (key == Keys.F5 && again.Enabled) { Check(); return true; }
            return base.ProcessCmdKey(ref m, key);
        }
    }
}
