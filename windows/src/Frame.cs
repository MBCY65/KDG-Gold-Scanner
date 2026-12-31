// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Свой заголовок окна и тонкая рамка. Windows 10 красит заголовок только сразу у всех программ, поэтому рисуем сами.
// Перетаскивание, растягивание, прижатие к краям и системное меню остаются обычными, их делает Windows.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KdgNetScanner
{
    class Frame : NativeWindow
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);

        static readonly ConditionalWeakTable<Form, Frame> all = new ConditionalWeakTable<Form, Frame>();
        readonly Form f;
        readonly TitleBar bar;
        readonly int edge, caption;
        public bool Active = true;

        /// <summary>Вызывать, когда всё содержимое окна уже на месте.</summary>
        public static void Attach(Form f) { Frame x; if (!all.TryGetValue(f, out x)) all.Add(f, new Frame(f)); }

        Frame(Form form)
        {
            f = form;
            edge = GetSystemMetrics(33) + GetSystemMetrics(92);      // край, за который тянут окно
            caption = GetSystemMetrics(4) + edge;
            f.SuspendLayout();
            var body = new Panel { Dock = DockStyle.Fill };
            if (f.AutoSize) { f.ResumeLayout(true); Size need = f.ClientSize; f.AutoSize = false; f.ClientSize = need; f.SuspendLayout(); }
            body.Size = f.ClientSize;
            Control[] inside = f.Controls.Cast<Control>().ToArray();
            body.SuspendLayout(); body.Controls.AddRange(inside); body.ResumeLayout(false);
            bar = new TitleBar(this, f) { Dock = DockStyle.Top, Height = caption };
            f.Padding = new Padding(1, 0, 1, 1);
            f.Controls.Add(body); f.Controls.Add(bar);
            f.ResumeLayout(true);
            f.Paint += (s, e) => { using (var p = new Pen(Theme.Edge)) e.Graphics.DrawRectangle(p, 0, 0, f.ClientSize.Width - 1, f.ClientSize.Height - 1); };
            f.Resize += delegate { bar.Height = f.WindowState == FormWindowState.Maximized ? caption - edge : caption; f.Invalidate(); bar.Invalidate(); };
            f.TextChanged += delegate { bar.Invalidate(); };
            f.HandleCreated += delegate { Take(); };
            f.HandleDestroyed += delegate { ReleaseHandle(); };
            if (f.IsHandleCreated) Take();
        }

        void Take() { ReleaseHandle(); AssignHandle(f.Handle); SetWindowPos(f.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x37); }     // пересчитать рамку

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x83 && m.WParam != IntPtr.Zero)       // WM_NCCALCSIZE: верх отдаём окну, по бокам и снизу рамка Windows
            {
                int top = Marshal.ReadInt32(m.LParam, 4);
                base.WndProc(ref m);
                Marshal.WriteInt32(m.LParam, 4, top + (f.WindowState == FormWindowState.Maximized || IsZoomed(Handle) ? edge : 0));
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == 0x47)          // WM_WINDOWPOSCHANGED: при возврате в обычный размер WinForms прибавляет высоту старого заголовка, убираем
            {
                bool normal = !IsZoomed(Handle) && !IsIconic(Handle), back = normal && !wasNormal;
                wasNormal = normal;
                R want, now; GetWindowRect(Handle, out want);
                base.WndProc(ref m);
                if (back && GetWindowRect(Handle, out now) && !now.Equals(want)) SetWindowPos(Handle, IntPtr.Zero, want.L, want.T, want.Rt - want.L, want.B - want.T, 0x14);
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == 0x84)          // WM_NCHITTEST
            {
                long v = m.LParam.ToInt64();
                Point p = f.PointToClient(new Point((short)(v & 0xFFFF), (short)(v >> 16 & 0xFFFF)));
                if (p.X < 0 || p.X >= f.ClientSize.Width || p.Y < 0 || p.Y >= bar.Height) return;
                bool grow = f.WindowState == FormWindowState.Normal && (f.FormBorderStyle == FormBorderStyle.Sizable || f.FormBorderStyle == FormBorderStyle.SizableToolWindow);
                if (grow && p.Y < edge) m.Result = (IntPtr)(p.X < edge ? 13 : p.X >= f.ClientSize.Width - edge ? 14 : 12);
                else m.Result = (IntPtr)(f.ShowIcon && p.X < bar.Height ? 3 : 2);
            }
            else if (m.Msg == 0x86) { Active = m.WParam != IntPtr.Zero; bar.Invalidate(); f.Invalidate(); }       // WM_NCACTIVATE
        }
        bool wasNormal = true;
        [StructLayout(LayoutKind.Sequential)] struct R { public int L, T, Rt, B; }
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
    }

    class TitleBar : Control
    {
        readonly Frame owner; readonly Form f;
        int hot = -1, down = -1;
        internal const string FlagTip = "О компании KDG Gold"; const int FlagAt = 3;
        Bitmap flag; Rectangle flagBox; ToolTip tip;      // flagBox - где флажок нарисован в главном окне; в окнах установки и удаления он просто картинка: они работают с правами администратора
        protected override void Dispose(bool all) { if (all && flag != null) flag.Dispose(); if (all && tip != null) tip.Dispose(); base.Dispose(all); }

        public TitleBar(Frame o, Form form) { owner = o; f = form; TabStop = false; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); SetStyle(ControlStyles.Selectable, false); }

        // Кнопки справа налево: 0 закрыть, 1 развернуть, 2 свернуть
        int Count { get { return f.MaximizeBox || f.MinimizeBox ? 3 : 1; } }
        bool On(int i) { return i == 0 || (i == 1 ? f.MaximizeBox : f.MinimizeBox); }
        Rectangle Btn(int i) { int w = SystemInformation.CaptionHeight * 2; return new Rectangle(Width - w * (i + 1), 1, w, Height - 1); }
        int At(Point p)
        {
            if (p.Y < (f.WindowState == FormWindowState.Normal && Count == 3 ? 5 : 0)) return -1;      // верхняя кромка нужна для растягивания
            for (int i = 0; i < Count; i++) if (Btn(i).Contains(p)) return On(i) ? i : -1;
            return flagBox.Contains(p) ? FlagAt : -1;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84)
            {
                long v = m.LParam.ToInt64();
                if (At(PointToClient(new Point((short)(v & 0xFFFF), (short)(v >> 16 & 0xFFFF)))) < 0 && down < 0) { m.Result = (IntPtr)(-1); return; }   // решает окно
            }
            base.WndProc(ref m);
        }
        protected override void OnMouseMove(MouseEventArgs e) { Hot(At(e.Location)); base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { Hot(-1); Invalidate(); base.OnMouseLeave(e); }
        void Hot(int i)
        {
            if (i == hot) return;
            bool was = hot == FlagAt, now = i == FlagAt; hot = i; Invalidate();
            if (was == now) return;
            Cursor = now ? Cursors.Hand : Cursors.Default;
            if (tip == null) tip = new ToolTip { ShowAlways = true };
            tip.SetToolTip(this, now ? Lang.T(FlagTip) : "");
        }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = At(e.Location); Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int d = down; down = -1; Invalidate(); base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || d < 0 || At(e.Location) != d) return;
            if (d == FlagAt) { var main = f as MainForm; if (main != null) main.AboutUs(); return; }
            Hot(-1);
            if (d == 0) f.Close();
            else if (d == 1) f.WindowState = f.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            else f.WindowState = FormWindowState.Minimized;
        }

        // Середина заглавных букв от верха строки. Windows ставит по середине всю строку вместе с хвостиками букв, и надпись
        // оказывается ниже значка и флажка. Меряем по нарисованной букве: так учтено и сглаживание, и масштаб экрана
        static string measured; static double middle;
        static double Middle(Font font)
        {
            string key = font.Name + font.SizeInPoints + font.Style + font.Height; if (key == measured) return middle;
            using (var b = new Bitmap(font.Height * 2, font.Height * 2))
            {
                using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.White); TextRenderer.DrawText(g, "H", font, new Rectangle(0, 0, b.Width, b.Height), Color.Black, Color.White, TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix); }
                int top = -1, bottom = 0;
                for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (b.GetPixel(x, y).GetBrightness() < 0.6f) { if (top < 0) top = y; bottom = y; break; }
                measured = key; return middle = top < 0 ? font.Height / 2.0 : (top + bottom + 1) / 2.0;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; float k = g.DpiX / 96f;
            Color bg = owner.Active ? Theme.Caption : Theme.CaptionOff, ink = Theme.On(bg);
            g.Clear(bg);
            int x = (int)(9 * k);
            if (f.ShowIcon && f.FormBorderStyle != FormBorderStyle.FixedDialog && f.Icon != null)
            {
                int s = SystemInformation.SmallIconSize.Width;
                using (var ic = new Icon(f.Icon, s, s)) g.DrawIcon(ic, new Rectangle(x, (Height - s) / 2, s, s));
                x += s + (int)(6 * k);
            }
            // У главного окна сразу после названия флаг: программа кипрская
            if ((f is MainForm || f is SetupForm || f is ByeForm) && flag == null)
            {
                // У букв нечётная высота - и у флажка тоже, иначе их середины разойдутся на полточки
                int h = (int)(18 * k); using (Font font = SystemFonts.CaptionFont) if ((h & 1) != ((int)(Middle(font) * 2) & 1)) h++;
                flag = Flag.Cyprus(h);
            }
            int room = Math.Max(0, Btn(Count - 1).Left - x - (flag == null ? 0 : flag.Width + (int)(14 * k)));
            using (Font font = SystemFonts.CaptionFont)
            {
                TextFormatFlags how = TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | Theme.Dir(f.Text);
                int up = (int)Math.Round(Height / 2.0 - Middle(font)); double axis = up + Middle(font);      // по этой оси стоят и буквы, и флажок
                int wide = Math.Min(room, TextRenderer.MeasureText(g, f.Text, font, new Size(int.MaxValue, Height), how).Width);
                TextRenderer.DrawText(g, f.Text, font, new Rectangle(x, up, wide, Height), ink, how);
                flagBox = Rectangle.Empty;
                if (flag != null && room > 0)
                {
                    var at = new Rectangle(x + wide + (int)(4 * k), (int)Math.Floor(axis - flag.Height / 2.0), flag.Width, flag.Height);
                    g.DrawImage(flag, at); if (f is MainForm) flagBox = at;
                    if (hot == FlagAt) using (var p = new Pen(ink)) g.DrawRectangle(p, at.X - 1, at.Y - 1, at.Width + 1, at.Height + 1);
                }
            }
            for (int i = 0; i < Count; i++)
            {
                Rectangle r = Btn(i); Color c = ink;
                if (!On(i)) c = Theme.Mix(bg, ink, 0.35);
                else if (i == hot || i == down)
                {
                    Color h = i == 0 ? Color.FromArgb(200, 35, 45) : Theme.Mix(bg, ink, i == down ? 0.35 : 0.2);
                    using (var b = new SolidBrush(h)) g.FillRectangle(b, r);
                    if (i == 0) c = Color.White;
                }
                float n = 5 * k, cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                using (var p = new Pen(c, Math.Max(1, (int)k)))
                {
                    if (i == 0) { g.SmoothingMode = SmoothingMode.AntiAlias; g.DrawLine(p, cx - n, cy - n, cx + n, cy + n); g.DrawLine(p, cx - n, cy + n, cx + n, cy - n); g.SmoothingMode = SmoothingMode.None; }
                    else if (i == 2) g.DrawLine(p, cx - n, cy, cx + n, cy);
                    else if (f.WindowState == FormWindowState.Maximized)
                    {
                        g.DrawRectangle(p, cx - n, cy - n + 2 * k, 2 * n - 2 * k, 2 * n - 2 * k);
                        g.DrawLines(p, new[] { new PointF(cx - n + 2 * k, cy - n + 2 * k), new PointF(cx - n + 2 * k, cy - n), new PointF(cx + n, cy - n), new PointF(cx + n, cy + n - 2 * k), new PointF(cx + n - 2 * k, cy + n - 2 * k) });
                    }
                    else g.DrawRectangle(p, cx - n, cy - n, 2 * n, 2 * n);
                }
            }
            using (var p = new Pen(Theme.Edge)) g.DrawLine(p, 0, 0, Width, 0);
        }
    }
}
