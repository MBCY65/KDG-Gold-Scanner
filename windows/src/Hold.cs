// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Подсказки держатся, пока мышь на месте. Windows сама гасит их через 5 секунд, медленно читающий человек не успевает (Тим 29.12.2026).</summary>
    static class Hold
    {
        public const int Long = 32000;      // у обычных подсказок Windows больше 32 секунд не даёт
        static readonly ConditionalWeakTable<ToolStrip, Keeper> strips = new ConditionalWeakTable<ToolStrip, Keeper>();
        /// <summary>Меню, панели и строка состояния окна, со всеми вложенными меню.</summary>
        public static void Keep(Control c)
        {
            var s = c as ToolStrip; Keeper k; if (s != null && !strips.TryGetValue(s, out k)) strips.Add(s, new Keeper(s));
            if (c.ContextMenuStrip != null) Keep(c.ContextMenuStrip); foreach (Control x in c.Controls) Keep(x);
        }
        /// <summary>Подсказки строк таблицы показывает сама Windows.</summary>
        public static void Keep(IntPtr table) { IntPtr h = SendMessage(table, 0x104E, IntPtr.Zero, IntPtr.Zero); if (h != IntPtr.Zero) SendMessage(h, 0x403, (IntPtr)2, (IntPtr)Long); }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);

        /// <summary>Своя подсказка вместо встроенной: без срока, а если текст сменился под мышью, меняется и она.</summary>
        sealed class Keeper
        {
            readonly ToolStrip strip; readonly ToolTip tip = new ToolTip(); readonly Timer clock = new Timer { Interval = 100 };
            ToolStripItem at; string said = ""; Point where; int waited; bool quiet; Point pressed;      // quiet - по пункту щёлкнули, подсказка ждёт следующего
            public Keeper(ToolStrip s)
            {
                strip = s; s.ShowItemToolTips = false; clock.Tick += delegate { Look(); };
                s.MouseEnter += Enter;
                foreach (ToolStripItem i in s.Items) Add(i); s.ItemAdded += (o, e) => Add(e.Item); s.ItemRemoved += (o, e) => Drop(e.Item);      // кнопки переходят между панелями при смене ширины окна
                s.Disposed += delegate { clock.Dispose(); tip.Dispose(); };
            }
            void Add(ToolStripItem i)
            {
                Drop(i); i.MouseEnter += Enter; i.MouseDown += Press;      // о движении и нажатии над пунктом сама панель не сообщает
                var d = i as ToolStripDropDownItem; if (d != null) Keep(d.DropDown);
            }
            void Drop(ToolStripItem i) { i.MouseEnter -= Enter; i.MouseDown -= Press; }
            void Enter(object s, EventArgs e)
            {
                if (strip.IsDisposed) return;
                if (quiet && Control.MousePosition != pressed) { quiet = false; waited = 0; }      // мышь уходила и вернулась; если стоит, где щёлкнула, это лишь закрылось окно
                clock.Start();
            }
            void Back(object s, EventArgs e) { ((Form)s).Activated -= Back; if (!strip.IsDisposed) clock.Start(); }      // вернулись в окно, мышь осталась на пункте: MouseEnter тогда не приходит
            void Press(object s, MouseEventArgs e) { at = s as ToolStripItem; quiet = true; pressed = Control.MousePosition; Hide(); }
            void Hide() { if (said == "") return; said = ""; if (!strip.IsDisposed) tip.Hide(strip); }
            void Look()
            {
                if (strip.IsDisposed) { clock.Stop(); return; }
                Form f = strip.FindForm(); Point p = strip.IsHandleCreated ? strip.PointToClient(Control.MousePosition) : Point.Empty;
                bool here = strip.Visible && strip.ClientRectangle.Contains(p);
                if (here && f != null && f != Form.ActiveForm) { Hide(); waited = 0; clock.Stop(); f.Activated -= Back; f.Activated += Back; return; }
                var menu = here ? Control.FromHandle(WindowFromPoint(Control.MousePosition)) as ToolStripDropDown : null;      // поверх панели раскрыто меню
                ToolStripItem i = here && (menu == null || menu == strip) ? strip.GetItemAt(p) : null;
                if (i != at) { waited = said == "" ? 0 : 3; Hide(); at = i; quiet = false; }
                if (i == null) { if (!here) clock.Stop(); return; }
                if (quiet) return; var d = i as ToolStripDropDownItem; if (d != null && d.HasDropDownItems && d.DropDown.Visible) { Hide(); return; }
                string t = i.ToolTipText ?? ""; if (t == "") { Hide(); return; }
                if (said == "" && ++waited < 5 || t == said) return;
                if (said == "") where = new Point(p.X, p.Y + 20);
                Hide(); said = t; tip.Show(t, strip, where);
            }
        }
    }
}
