// SPDX-License-Identifier: Apache-2.0
using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KdgNetScanner
{
    sealed class WhyForm : Form
    {
        readonly RichTextBox box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false, AccessibleName = Why.Title };
        readonly Button again = new Button { AutoSize = true, Text = "Проверить снова" };
        readonly Button copy = new Button { AutoSize = true, Text = Why.Copy };
        readonly Button more = new Button { AutoSize = true, Text = Why.More };
        readonly Button offline = new Button { AutoSize = true, Text = Why.Offline };
        readonly Button slow = new Button { AutoSize = true, Text = Why.SlowMode };
        readonly Button dns = new Button { AutoSize = true, Text = Why.DnsPage };
        readonly Button direct = new Button { AutoSize = true, Text = Why.Direct };
        readonly Label state = new Label { AutoSize = true };
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly Font bold;
        Why result;
        internal Func<System.Collections.Generic.List<Switch>> Recent;
        bool expanded, dnsPage, slowMode, busy;

        public WhyForm(Font font, Icon icon, float scale)
        {
            Text = Why.Title; Font = font; Icon = icon; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            Func<int, int> z = n => (int)(n * scale);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(z(740), area.Width - z(60)), Math.Min(z(580), area.Height - z(80)));
            MinimumSize = new Size(z(420), z(300));
            bold = new Font(font, FontStyle.Bold);
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(z(8)), BackColor = SystemColors.MenuBar };
            state.Margin = new Padding(z(8), z(8), 0, 0);
            row.Controls.AddRange(new Control[] { again, copy, more, dns, direct, state });
            var modes = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(z(8)) };
            modes.Controls.AddRange(new Control[] { offline, slow });
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(z(16), z(14), z(4), z(4)) };
            pad.Controls.Add(box); Controls.Add(pad); Controls.Add(row); Controls.Add(modes);
            if (Lang.Face != "Segoe UI") box.LanguageOption = 0;
            Theme.Apply(this); pad.BackColor = box.BackColor = Theme.Back; box.ForeColor = Theme.Text;
            box.Text = Lang.T(Why.Notice);
            again.Visible = copy.Visible = more.Visible = dns.Visible = direct.Visible = false;
            offline.Click += delegate { Start(false); };
            slow.Click += delegate { Start(true); };
            again.Click += delegate { Check(false); };
            dns.Click += delegate { dnsPage = !dnsPage; Render(); };
            direct.Click += delegate { Check(true); };
            copy.Click += delegate
            {
                try { Clipboard.SetText(result.Text(true, false)); state.Text = "Скопировано"; }
                catch (System.Runtime.InteropServices.ExternalException) { state.Text = "Буфер обмена занят другой программой"; }
            };
            more.Click += delegate { expanded = !expanded; Render(); };
            FormClosed += delegate { stop.Cancel(); };
        }

        void Start(bool mode)
        {
            slowMode = mode;
            expanded = dnsPage = false;
            Check(false);
        }

        async void Check(bool query)
        {
            busy = true;
            offline.Enabled = slow.Enabled = again.Enabled = dns.Enabled = direct.Enabled = more.Enabled = copy.Enabled = false;
            state.Text = "";
            box.Text = Lang.T("Проверяю...");
            var progress = new Progress<string>(s => { if (!IsDisposed && busy) box.Text = Lang.T("Проверяю...") + " " + Lang.T(s); });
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
            busy = false;
            offline.Enabled = slow.Enabled = again.Enabled = dns.Enabled = direct.Enabled = more.Enabled = copy.Enabled = true;
            Render();
        }

        void Render()
        {
            again.Visible = copy.Visible = dns.Visible = true;
            more.Visible = !dnsPage;
            direct.Visible = dnsPage && result.CanQuery;
            dns.Text = Lang.T(dnsPage ? Why.Back : Why.DnsPage);
            more.Text = Lang.T(expanded ? "Скрыть подробности" : Why.More);
            box.Clear();
            string text = dnsPage ? result.DnsText(true) : result.Text(expanded, true);
            foreach (string line in text.Split(new[] { Environment.NewLine }, StringSplitOptions.None))
            {
                box.SelectionStart = box.TextLength;
                box.SelectionFont = line == Lang.T(Why.Happened) || line == Lang.T(Why.Do) || line == Lang.T(Why.More) || line == Lang.T(Why.DnsPage) ? bold : Font;
                box.SelectionColor = line.StartsWith("[!]") ? Theme.Warm : line.StartsWith("[OK]") ? Theme.Play : Theme.Text;
                box.AppendText(line + "\n");
            }
            box.SelectionStart = expanded && !dnsPage ? box.TextLength : 0; box.ScrollToCaret();
        }

        protected override bool ProcessCmdKey(ref Message m, Keys key)
        {
            if (key == Keys.Escape) { Close(); return true; }
            if (key == Keys.F5 && !busy && result != null) { Check(false); return true; }
            return base.ProcessCmdKey(ref m, key);
        }

        protected override void Dispose(bool all)
        {
            if (all) { stop.Cancel(); bold.Dispose(); }
            base.Dispose(all);
        }
    }
}
