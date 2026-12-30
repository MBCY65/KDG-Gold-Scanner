// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Вкладки над таблицей, как ярлычки в картотеке: вид один и тот же, показывается своя часть найденного.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Цвета ярлычков: свои у каждого вида связи и одинаковые в таблице и на карте. Человек может поставить любые.</summary>
    public static class TabColor
    {
        // Все, Кабель, Wi-Fi, Bluetooth, USB-приёмники, По портам свича, Снимки
        static readonly string[] usual = { "#8FA3B5", "#D9AE62", "#74B583", "#6FA3DB", "#B08CCB", "#D98F7A", "#5FB5B5" };
        public static readonly string[,] Ready = { { "Серый", "#8FA3B5" }, { "Жёлтый", "#D9AE62" }, { "Зелёный", "#74B583" }, { "Синий", "#6FA3DB" }, { "Фиолетовый", "#B08CCB" }, { "Красный", "#D98F7A" }, { "Бирюзовый", "#5FB5B5" }, { "Розовый", "#D98CAE" }, { "Коричневый", "#A98B70" } };
        static string[] own = new string[usual.Length];
        public static event Action Changed;
        public static Action Keep;      // записать в настройки
        public static void Save() { if (Keep != null) Keep(); }
        public static Color Get(int i) { return Theme.Parse(own[i] ?? usual[i]); }
        public static Color Usual(int i) { return Theme.Parse(usual[i]); }
        public static bool Mine(int i) { return own[i] != null; }
        /// <summary>null - вернуть обычный.</summary>
        public static void Set(int i, Color? c) { own[i] = c == null || Theme.ToText(c.Value) == usual[i] ? null : Theme.ToText(c.Value); Tell(); }
        static void Tell() { if (Changed != null) Changed(); }
        /// <summary>Для файла настроек: места через точку с запятой, пустое - обычный цвет.</summary>
        public static string Text
        {
            get { return own.All(x => x == null) ? "" : string.Join(";", own.Select(x => x ?? "").ToArray()); }
            set { string[] p = (value ?? "").Split(';'); for (int i = 0; i < own.Length; i++) own[i] = i < p.Length && System.Text.RegularExpressions.Regex.IsMatch(p[i], "^#[0-9A-Fa-f]{6}$") ? p[i].ToUpperInvariant() : null; Tell(); }
        }
    }

    public class TabBar : Control
    {
        int[] tint; ToolTip tip;
        /// <summary>Какой вкладке какой цвет; правой кнопкой человек меняет его сам.</summary>
        public void Paints(params int[] which)
        {
            tint = which; tip = new ToolTip { InitialDelay = 900, AutoPopDelay = Hold.Long }; tip.SetToolTip(this, Theme.Fold(Lang.T("Правая кнопка на ярлычке: выбрать его цвет")));
            TabColor.Changed += Invalidate; Invalidate();
        }
        Color Tint(int i) { return tint == null ? Theme.Caption : TabColor.Get(tint[i]); }

        ContextMenuStrip ColorMenu(int i)
        {
            int t = tint[i]; var m = new ContextMenuStrip { Name = "tabcolor" }; Color now = TabColor.Get(t);
            m.Items.Add(new ToolStripMenuItem("Цвет ярлычка \"" + names[i] + "\"") { Enabled = false }); m.Items.Add("-");
            for (int j = 0; j < TabColor.Ready.GetLength(0); j++)
            {
                Color c = Theme.Parse(TabColor.Ready[j, 1]); var pic = new Bitmap(16, 16);
                using (Graphics g = Graphics.FromImage(pic)) { g.Clear(c); if (c == now) using (var p = new Pen(Theme.On(c), 2)) g.DrawLines(p, new[] { new Point(3, 8), new Point(7, 12), new Point(13, 4) }); }
                m.Items.Add(new ToolStripMenuItem(TabColor.Ready[j, 0] + (c == TabColor.Usual(t) ? " (обычный)" : ""), pic, delegate { TabColor.Set(t, c); TabColor.Save(); }));
            }
            m.Items.Add("-");
            m.Items.Add(new ToolStripMenuItem("Другой цвет...", null, delegate { Pick(t, names[i]); }));
            m.Items.Add(new ToolStripMenuItem("Вернуть обычный", null, delegate { TabColor.Set(t, null); TabColor.Save(); }) { Enabled = TabColor.Mine(t) });
            m.Items.Add(new ToolStripMenuItem("Вернуть обычные у всех", null, delegate { TabColor.Text = ""; TabColor.Save(); }) { Enabled = TabColor.Text != "" });
            m.Closed += delegate { if (IsHandleCreated) BeginInvoke(new Action(m.Dispose)); };
            Theme.Apply(m); return m;
        }
        void Pick(int t, string name)
        {
            string was = TabColor.Text; float k; using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;
            using (var w = new ColorForm(TabColor.Get(t), k, FindForm().Font, c => TabColor.Set(t, c), "Цвет ярлычка \"" + name + "\"", "Ведите мышью: ярлычок меняется сразу", TabColor.Ready))
            {
                Theme.Apply(w);
                if (w.ShowDialog(FindForm()) == DialogResult.OK) TabColor.Save(); else TabColor.Text = was;
            }
        }

        readonly string[] names;
        readonly int[] counts;
        int cur, hot = -1;
        public event Action Changed;

        public TabBar(params string[] n)
        {
            names = n; counts = new int[n.Length];
            for (int i = 0; i < n.Length; i++) counts[i] = -1;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true; AccessibleRole = AccessibleRole.PageTabList; Say();
        }

        public int Current
        {
            get { return cur; }
            set { if (value == cur || value < 0 || value >= names.Length) return; cur = value; Say(); Invalidate(); if (Changed != null) Changed(); }
        }
        /// <summary>Число в скобках после названия, -1 - без числа.</summary>
        public void Count(int i, int n) { if (counts[i] == n) return; counts[i] = n; Say(); Invalidate(); }
        string Caption(int i) { return counts[i] < 0 ? Lang.T(names[i]) : Lang.T(names[i]) + " (" + counts[i] + ")"; }
        void Say() { AccessibleName = Lang.T("Вкладка") + " " + Caption(cur); }

        Rectangle Box(int i)
        {
            int x = Height / 2;
            for (int j = 0; ; j++)
            {
                int wide = Math.Max(Height * 3, TextRenderer.MeasureText(Caption(j), Bold).Width + Height);
                if (j == i) return new Rectangle(Lang.Rtl ? Width - x - wide : x, 3, wide, Height - 3);
                x += wide + Foot;
            }
        }
        int At(Point p) { for (int i = 0; i < names.Length; i++) if (Box(i).Contains(p)) return i; return -1; }

        Font bold, plain;
        /// <summary>Выбранный ярлычок подписан жирным; ширина у всех сразу под жирный, чтобы они не прыгали.</summary>
        Font Bold { get { if (bold == null || plain != Font) { if (bold != null) bold.Dispose(); plain = Font; bold = new Font(plain, FontStyle.Bold); } return bold; } }
        protected override void Dispose(bool all) { if (all) { TabColor.Changed -= Invalidate; if (bold != null) bold.Dispose(); if (tip != null) tip.Dispose(); } base.Dispose(all); }
        int Foot { get { return Math.Max(4, Height / 5); } }

        /// <summary>Ярлычок картотеки: верхние углы закруглены, внизу края плавно расходятся на карточку.</summary>
        GraphicsPath Shape(Rectangle r, int bottom)
        {
            float q = Foot, c = Height * 0.36f, x = r.X, w = r.Width, y = r.Y + 0.5f; var p = new GraphicsPath();
            p.AddArc(x - 2 * q, bottom - 2 * q, 2 * q, 2 * q, 90, -90);
            p.AddArc(x, y, 2 * c, 2 * c, 180, 90); p.AddArc(x + w - 2 * c, y, 2 * c, 2 * c, 270, 90);
            p.AddArc(x + w, bottom - 2 * q, 2 * q, 2 * q, 180, -90);
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Panel);
            for (int i = names.Length - 1; i >= 0; i--) if (i != cur) One(g, i);
            using (var line = new SolidBrush(Fill(cur))) g.FillRectangle(line, 0, Height - 2, Width, 2);      // верх карточки - цветом её ярлычка
            One(g, cur);      // выбранный стоит впереди и сливается с таблицей
        }
        Color Fill(int i) { return i == cur ? Theme.Mix(Theme.Panel, Tint(i), 0.75) : Theme.Mix(Theme.Panel, Tint(i), i == hot ? 0.50 : 0.34); }
        void One(Graphics g, int i)
        {
            Rectangle r = Box(i); bool on = i == cur; if (on) { r.Y -= 2; r.Height += 2; }
            Color bg = Fill(i), edge = Theme.Mix(Tint(i), Theme.Text, 0.25);
            using (GraphicsPath p = Shape(r, Height - (on ? 0 : 2)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(bg)) g.FillPath(b, p);
                using (var line = new Pen(edge)) g.DrawPath(line, p);
                g.SmoothingMode = SmoothingMode.Default;
            }
            TextRenderer.DrawText(g, Caption(i), on ? Bold : Font, new Rectangle(r.X, r.Y + 2, r.Width, r.Height - 2), Theme.On(bg), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | Theme.Dir(Caption(i)));
            if (on && Focused) { Rectangle f = r; f.Inflate(-Height / 3, -6); f.Y += 1; ControlPaint.DrawFocusRectangle(g, f, Theme.On(bg), bg); }
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); int i = At(e.Location); if (i >= 0 && e.Button == MouseButtons.Left) Current = i; if (i >= 0 && e.Button == MouseButtons.Right && tint != null) ColorMenu(i).Show(this, e.Location); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = At(e.Location); if (i != hot) { hot = i; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); int step = Lang.Rtl ? -1 : 1; if (e.KeyCode == Keys.Left) Current = cur - step; if (e.KeyCode == Keys.Right) Current = cur + step; }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }
}
