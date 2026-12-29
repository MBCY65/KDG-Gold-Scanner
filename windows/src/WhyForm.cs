// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Путь до интернета рисунком: устройства по порядку, обрыв красным, за ним - неизвестно.</summary>
    sealed class RoadStrip : Control
    {
        List<Why.Hop> road = new List<Why.Hop>(); readonly float k; readonly Font small, bold, tight;
        public RoadStrip(Font font, float scale)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            k = scale; Font = font; small = new Font(font.FontFamily, font.Size * 0.9f); bold = new Font(font, FontStyle.Bold); tight = new Font(small, FontStyle.Bold); TabStop = false; AccessibleRole = AccessibleRole.Diagram;
            Height = (int)(70 * k) + small.Height; Visible = false;
        }
        public void Put(Why why)
        {
            road = why == null || why.Slow ? new List<Why.Hop>() : why.Chain(); AccessibleName = road.Count == 0 ? "" : Lang.T(Why.Road) + ": " + why.ChainText(true);
            Visible = road.Count > 0; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Theme.Back); if (road.Count == 0) return;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool near = Width < 110 * k * road.Count; float gap = (near ? 14 : 26) * k, side = (near ? 8 : 16) * k, wide = (Width - 2 * side - gap * (road.Count - 1)) / road.Count, high = 44 * k, y = 12 * k; if (wide < 10) return;
            bool less = false; foreach (Why.Hop h in road) foreach (string word in Lang.T(h.Name).Split(' ')) if (TextRenderer.MeasureText(g, word, bold, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width > wide - 10) less = true;      // длинное слово в узком окне - мельче, а не с многоточием
            for (int i = 0; i < road.Count; i++)
            {
                Why.Hop h = road[i]; int at = Lang.Rtl ? road.Count - 1 - i : i; float x = side + at * (wide + gap);
                Color c = h.State == Why.At.Good ? Theme.Play : h.State == Why.At.Broken ? Theme.Stop : Theme.Muted;
                using (var pen = new Pen(c, h.State == Why.At.Broken ? 2.5f * k : 1.5f * k))
                using (var fill = new SolidBrush(Theme.Mix(Theme.Back, c, h.State == Why.At.Unknown ? 0.04 : 0.14)))
                {
                    if (h.State == Why.At.Unknown) pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    var box = new RectangleF(x, y, wide, high); g.FillRectangle(fill, box); g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
                    if (i > 0)
                    {
                        float from = Lang.Rtl ? x + wide : x - gap, mid = y + high / 2; g.DrawLine(pen, from + 2 * k, mid, from + gap - 2 * k, mid);
                        if (h.State == Why.At.Broken) { float cx = from + gap / 2, d = 6 * k; using (var cross = new Pen(c, 3 * k)) { g.DrawLine(cross, cx - d, mid - d, cx + d, mid + d); g.DrawLine(cross, cx - d, mid + d, cx + d, mid - d); } }
                    }
                }
                string name = Lang.T(h.Name); var center = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
                var r = Rectangle.Round(new RectangleF(x + 2, y + 2, wide - 4, high - 4)); Font f = h.State == Why.At.Broken ? less ? tight : bold : less ? small : Font;
                int tall = Math.Min(r.Height, TextRenderer.MeasureText(g, name, f, r.Size, center | TextFormatFlags.WordBreak).Height);
                TextRenderer.DrawText(g, name, f, new Rectangle(r.X, r.Y + (r.Height - tall) / 2, r.Width, tall), Theme.Text, center | TextFormatFlags.WordBreak | Theme.Dir(name));
                if (h.Note != "") TextRenderer.DrawText(g, h.Note, small, new Rectangle((int)(x - gap / 2 + 1), (int)(y + high + 4 * k), (int)(wide + gap - 2), small.Height + 2), Theme.Text, center | TextFormatFlags.SingleLine);
            }
        }
        protected override void Dispose(bool all) { if (all) { small.Dispose(); bold.Dispose(); tight.Dispose(); } base.Dispose(all); }
    }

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
        readonly RoadStrip road;
        internal Func<Around> Near;
        bool expanded, dnsPage, slowMode, busy;

        public WhyForm(Font font, Icon icon, float scale)
        {
            Text = Why.Title; Font = font; Icon = icon; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            Func<int, int> z = n => (int)(n * scale);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(z(740), area.Width - z(60)), Math.Min(z(580), area.Height - z(80)));
            MinimumSize = new Size(z(480), z(380));
            bold = new Font(font, FontStyle.Bold);
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(z(8)), BackColor = SystemColors.MenuBar };
            state.Margin = new Padding(z(8), z(8), 0, 0);
            row.Controls.AddRange(new Control[] { again, copy, more, dns, direct, state });
            var modes = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(z(8)) };
            modes.Controls.AddRange(new Control[] { offline, slow });
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(z(16), z(14), z(4), z(4)) };
            pad.Controls.Add(box); road = new RoadStrip(font, scale) { Dock = DockStyle.Top };
            Controls.Add(pad); Controls.Add(road); Controls.Add(row); Controls.Add(modes);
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
            box.Text = Lang.T("Проверяю..."); if (!query) road.Put(null);
            var progress = new Progress<string>(s => { if (!IsDisposed && busy) box.Text = Lang.T("Проверяю...") + " " + Lang.T(s); });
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
            road.Put(dnsPage ? null : result);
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
