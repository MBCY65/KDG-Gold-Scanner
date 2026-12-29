// SPDX-License-Identifier: Apache-2.0
// Окно "Качество связи": замер до устройства и до роутера одновременно.
using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>График ответов одного адреса.</summary>
    sealed class QualityChart : Control
    {
        double[] cells = new double[0]; int top = 5;
        public QualityChart()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false; AccessibleRole = AccessibleRole.Chart;
        }
        public void Put(double[] now, int scale) { cells = now; top = scale; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Theme.Back);
            string scale = Quality.Scale(top);
            int left = TextRenderer.MeasureText(g, "1000 " + scale, Font).Width;      // место одно и то же при любой шкале: график не прыгает
            var r = new RectangleF(left, 4, Width - left - 6, Height - 9); if (r.Width < 10 || r.Height < 10) return;
            using (var line = new Pen(Theme.Line)) foreach (float y in new[] { r.Top, r.Top + r.Height / 2, r.Bottom }) g.DrawLine(line, r.Left, y, r.Right, y);
            var flags = TextFormatFlags.Right | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | Theme.Dir(scale);
            TextRenderer.DrawText(g, scale, Font, new Rectangle(0, 0, left - 4, Font.Height + 2), Theme.Text, flags);
            TextRenderer.DrawText(g, "0", Font, new Rectangle(0, Height - Font.Height - 4, left - 4, Font.Height + 2), Theme.Text, flags);
            using (var good = new SolidBrush(Theme.Link(Theme.Back))) using (var bad = new SolidBrush(Theme.Stop))
                foreach (Quality.Bar b in Quality.Bars(cells, top))
                {
                    float w = (float)(b.Width * r.Width), h = Math.Max(2, (float)(b.Height * r.Height));
                    g.FillRectangle(b.Lost ? bad : good, r.Left + (float)(b.X * r.Width), r.Bottom - h, Math.Max(1, w - (w >= 3 ? 1 : 0)), h);
                }
        }
    }

    sealed class QualityForm : Form
    {
        readonly RadioButton half = new RadioButton { AutoSize = true, Text = Quality.Half, Checked = true };
        readonly RadioButton minute = new RadioButton { AutoSize = true, Text = Quality.Minute };
        readonly Button go = new Button { AutoSize = true, Text = Quality.Halt };
        readonly Button copy = new Button { AutoSize = true, Text = Why.Copy, Enabled = false };
        readonly Label state = new Label { AutoSize = true, Tag = Theme.Raw };
        readonly Label[] heads = { Line(), Line() }, numbers = { Line(), Line() };
        readonly QualityChart[] charts = { new QualityChart { Dock = DockStyle.Fill }, new QualityChart { Dock = DockStyle.Fill } };
        readonly Label verdict = Line();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 250 };
        readonly Font bold;
        readonly string name; readonly uint ip, gateway; readonly Func<bool> scanning, moved; readonly Func<string[]> road;
        CancellationTokenSource stop; QualityRun run; bool busy;

        // Надпись на всю ширину с переносом. Имя устройства вписал человек: перевод делаем сами, до подстановки
        static Label Line() { return new Label { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, UseMnemonic = false, Tag = Theme.Raw }; }

        public QualityForm(Font font, Icon icon, float scale, string device, uint address, uint router, Func<bool> scan, Func<bool> other, Func<string[]> path)
        {
            name = device; ip = address; gateway = router == address ? 0 : router; scanning = scan; moved = other; road = path;
            Text = Quality.Title; Font = font; Icon = icon; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            Func<int, int> z = n => (int)(n * scale); bool two = gateway != 0;
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(z(700), area.Width - z(60)), Math.Min(z(two ? 600 : 440), area.Height - z(80)));
            MinimumSize = new Size(Math.Min(z(580), Width), Math.Min(z(two ? 600 : 440), Height));      // меньше - графиков уже не видно
            bold = new Font(font, FontStyle.Bold);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(z(14), z(8), z(14), z(6)) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Action<Control, bool> add = (c, tall) => { body.RowStyles.Add(tall ? new RowStyle(SizeType.Percent, 50) : new RowStyle(SizeType.AutoSize)); body.Controls.Add(c, 0, body.RowCount++); };
            body.RowCount = 0;
            for (int i = 0; i < (two ? 2 : 1); i++)
            {
                heads[i].Font = bold; heads[i].Margin = new Padding(0, z(8), 0, z(2)); numbers[i].Margin = new Padding(0, 0, 0, z(4)); charts[i].Margin = new Padding(0);
                heads[i].Text = Lang.T(Quality.Heads[i]) + ": " + (i == 0 ? (name == "" ? "" : name + "  ") + Net.ToText(ip) : Net.ToText(gateway));
                charts[i].AccessibleName = Quality.Heads[i];
                add(heads[i], false); add(numbers[i], false); add(charts[i], true);
            }
            verdict.Font = bold; verdict.Margin = new Padding(0, z(10), 0, z(8)); add(verdict, false);
            Label legend = Line(), about = Line(); legend.Text = Lang.T(Quality.Legend); about.Text = Lang.T(Quality.About);
            legend.Margin = about.Margin = new Padding(0, 0, 0, z(6)); add(legend, false); add(about, false);

            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(z(8)), BackColor = SystemColors.MenuBar };
            half.Margin = minute.Margin = new Padding(z(8), z(7), 0, 0); state.Margin = new Padding(z(10), z(8), 0, 0);
            row.Controls.AddRange(new Control[] { go, copy, half, minute, state });
            Controls.Add(body); Controls.Add(row); Theme.Apply(this);

            go.Click += delegate { if (stop != null) stop.Cancel(); else if (!busy) Begin(); };
            copy.Click += delegate
            {
                try { Clipboard.SetText(Quality.Text(name, run)); state.Text = Lang.T("Скопировано"); }
                catch (System.Runtime.InteropServices.ExternalException) { state.Text = Lang.T("Буфер обмена занят другой программой"); }
            };
            timer.Tick += delegate { Show(false); };
            Shown += delegate { Begin(); };
            FormClosed += delegate { timer.Stop(); if (stop != null) stop.Cancel(); };
        }

        async void Begin()
        {
            if (moved()) { half.Enabled = minute.Enabled = go.Enabled = false; state.Text = Lang.T(Quality.Changed); return; }      // прежний результат остаётся и на экране, и в копии
            busy = true; half.Enabled = minute.Enabled = copy.Enabled = false; go.Text = Lang.T(Quality.Halt); verdict.Text = "";
            var mine = stop = new CancellationTokenSource(); run = new QualityRun(ip, gateway, minute.Checked ? 60 : 30) { Elsewhere = moved, Road = road };
            QualityRun now = run; Show(false); timer.Start();
            try { await Task.Run(() => now.Go(mine.Token)); }
            finally { stop = null; mine.Dispose(); }      // здесь потоки замера уже закончились
            if (IsDisposed || Disposing) return;
            timer.Stop(); Show(true); busy = false;
            copy.Enabled = true; half.Enabled = minute.Enabled = go.Enabled = !moved(); go.Text = Lang.T(Quality.Again); state.Text = "";
        }

        void Show(bool done)
        {
            if (scanning()) run.Mixed = true;
            // В другой сети под этим адресом чужое устройство: ни продолжать, ни повторять нельзя
            if (busy && moved()) { run.Spoiled = Quality.Moved; if (stop != null) stop.Cancel(); }
            var all = new[] { run.Device, run.Router }.Where(s => s != null).ToArray();
            var cells = all.Select(s => s.Copy()).ToArray(); var count = cells.Select(c => new QualityNumbers(c)).ToArray(); int top = Quality.Top(count.Select(c => c.Worst).ToArray());
            for (int i = 0; i < all.Length; i++) { bool bad = done && run.Spoiled != null; numbers[i].Text = bad ? "" : Quality.Line(count[i]); charts[i].Put(bad ? new double[0] : cells[i], top); }
            if (done) verdict.Text = string.Join(" ", run.Verdict().Select(Lang.T).ToArray()); else state.Text = Quality.Progress(run);
        }

        protected override bool ProcessCmdKey(ref Message m, Keys key)
        {
            if (key == Keys.Escape) { Close(); return true; }
            if (key == Keys.F5 && !busy) { Begin(); return true; }
            return base.ProcessCmdKey(ref m, key);
        }

        protected override void Dispose(bool all)
        {
            if (all) { if (stop != null) stop.Cancel(); timer.Dispose(); bold.Dispose(); }
            base.Dispose(all);
        }
    }
}
