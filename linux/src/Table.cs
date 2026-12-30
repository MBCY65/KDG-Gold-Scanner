// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Таблица, которая рисуется сама, чтобы выглядеть так же, как в версии для Windows. Sheet - любая таблица, Table - устройства.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace KdgNetScanner
{
    /// <summary>Общая часть: шапка, ширина столбцов, прокрутка, выбор строк.</summary>
    abstract class Sheet<T> : Control where T : class
    {
        protected abstract string[] Heads { get; }
        protected virtual int[] Order { get { return Enumerable.Range(0, Heads.Length).ToArray(); } }
        protected abstract string Text(T d, int c);
        /// <summary>Фон строки; null - обычный.</summary>
        protected virtual Color? Fill(T d) { return null; }
        protected virtual Color Ink(T d) { Color? f = Fill(d); return f == null ? Look.Text : Look.Best(f.Value); }
        protected virtual Color CellInk(T d, int c, Color usual) { return usual; }
        // Первый столбец как ссылка: синий, под мышью подчёркнут. Щелчок по строке открывает карточку; второе слово - щёлкнули ли по самой ссылке
        public bool Links; public event Action<T, bool> Linked; T hot;
        protected virtual bool IsLink(T d) { return Links; }
        T LinkAt(Point p)
        {
            T d = Links ? RowAt(p) : null; if (d == null || !IsLink(d)) return null; double at = -Side.Value; foreach (int c in Shown) { if (c == 0) break; at += Widths[c]; }
            double from = at + LinkPad; return p.X >= from && p.X <= Math.Min(at + Widths[0], from + Width(Text(d, 0), false)) ? d : null;
        }
        protected virtual double LinkPad { get { return 6; } }
        protected virtual string Tip(T d, int c) { return null; }      // подсказка к ячейке, null - нет
        string tipNow; T tipRow; int tipCol = -1; DispatcherTimer tipWait;      // подсказка ячейки: своя на каждую ячейку, с обычной задержкой
        void TipAt(T r, int col)
        {
            if (r == tipRow && col == tipCol) return; TipOff(); tipRow = r; tipCol = col; string tip = r == null || col < 0 ? null : Tip(r, col); if (tip == null) return;
            if (tipWait == null) { tipWait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) }; tipWait.Tick += delegate { tipWait.Stop(); if (tipNow == null) return; ToolTip.SetTip(this, new TextBlock { Classes = { Words.Raw }, Text = tipNow, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 }); ToolTip.SetIsOpen(this, true); }; }
            tipNow = tip; tipWait.Stop(); tipWait.Start();
        }
        /// <summary>Рисунок в начале ячейки; возвращает отступ для текста.</summary>
        protected virtual double Lead(DrawingContext g, double x, double y, T d, int c) { return 6; }
        public double[] Widths; public bool CanSort = true;
        public readonly HashSet<int> Hidden = new HashSet<int>();

        public List<T> Rows = new List<T>();
        public readonly HashSet<T> Picked = new HashSet<T>();
        public T Current;
        public int SortCol; public bool SortDown;
        public event Action Sorted, Activated, Resized, Marked; public event Action<T> Clicked;
        // Кнопка действия в заголовке столбца (замер скорости): выпуклая, со спидометром. Нажатие не сортирует
        public int ActCol = -1; public Func<bool> ActBusy, ActCan, ActDone; public Action MacPress; public Action ActPress; public string ActHint; int over = -1; static readonly Cursor Hand = new Cursor(StandardCursorType.Hand), SizeWE = new Cursor(StandardCursorType.SizeWestEast), Arrow = new Cursor(StandardCursorType.Arrow);
        public const double ActSize = 23, ActGap = 6, ActRoom = ActSize + ActGap + 16;
        public readonly ScrollBar Down = new ScrollBar { Orientation = Avalonia.Layout.Orientation.Vertical, AllowAutoHide = false }, Side = new ScrollBar { Orientation = Avalonia.Layout.Orientation.Horizontal, AllowAutoHide = false };

        const double Row = 22, Head = 28, FontSize = 13;
        static readonly Typeface Face = new Typeface(FontFamily.Default), Bold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        protected virtual bool SpeedLink(T d, int c) { return false; }
        protected virtual void ResizeColumn(int index, double size) { Widths[index] = size; }
        int sizing = -1; double sizeFrom, sizeWas;

        protected Sheet()
        {
            Focusable = true; ClipToBounds = true;
            Down.Scroll += delegate { InvalidateVisual(); }; Side.Scroll += delegate { InvalidateVisual(); };
        }

        protected virtual bool VisibleColumn(int c) { return true; }
        public IEnumerable<int> Shown { get { return Order.Where(c => VisibleColumn(c) && !Hidden.Contains(c) && (c != SubCol || SubShown)); } }
        public const int SubCol = 14; public bool SubShown;      // столбец "Подсеть" нужен, только когда в таблице есть устройства за роутером

        public void Show(List<T> rows) { TipOff(); Rows = rows; Picked.RemoveWhere(d => !rows.Contains(d)); if (Current != null && !rows.Contains(Current)) Current = null; Bars(Bounds.Size); InvalidateVisual(); }

        void Bars(Size s)
        {
            double room = Math.Max(0, s.Height - Head), all = Rows.Count * Row, wide = Shown.Sum(c => Widths[c]);
            Down.Maximum = Math.Max(0, all - room); Down.ViewportSize = room; Down.SmallChange = Row; Down.LargeChange = room; Down.IsVisible = all > room; if (Down.Value > Down.Maximum) Down.Value = Down.Maximum;
            Side.Maximum = Math.Max(0, wide - s.Width); Side.ViewportSize = s.Width; Side.SmallChange = 40; Side.LargeChange = s.Width; Side.IsVisible = wide > s.Width; if (Side.Value > Side.Maximum) Side.Value = Side.Maximum;
        }
        protected override Size ArrangeOverride(Size s) { Bars(s); return base.ArrangeOverride(s); }

        /// <summary>Столбец не уже своего заголовка: в переводах слова длиннее. Ширина, которую потом выберет человек, важнее.</summary>
        protected void Widen() { for (int c = 0; c < Widths.Length; c++) Widths[c] = Math.Max(Widths[c], Math.Ceiling(Width(Lang.T(Heads[c]), true)) + 18); }
        protected static double Width(string s, bool bold) { return Say(s, bold, Look.Text, 4000).Width; }
        static FormattedText Say(string s, bool bold, Color c, double wide)
        {
            return new FormattedText(Words.Turned(s.Replace('\n', ' ')), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, bold ? Bold : Face, FontSize, new SolidColorBrush(c)) { MaxTextWidth = Math.Max(1, wide), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        }


        public override void Render(DrawingContext g)
        {
            double w = Bounds.Width, h = Bounds.Height; var line = new Pen(new SolidColorBrush(Look.Dark ? Look.Line : Color.FromRgb(224, 224, 224))); int[] cols = Shown.ToArray();
            g.FillRectangle(new SolidColorBrush(Look.Back), new Rect(0, 0, w, h));
            using (g.PushClip(new Rect(0, Head, w, Math.Max(0, h - Head))))
            {
                for (int i = (int)(Down.Value / Row); i < Rows.Count; i++)
                {
                    double y = Head + i * Row - Down.Value; if (y > h) break;
                    T d = Rows[i]; bool on = Picked.Contains(d); Color? fill = on ? Look.Select : Fill(d); Color text = on ? Look.SelectText : Ink(d);
                    if (fill != null) g.FillRectangle(new SolidColorBrush(fill.Value), new Rect(0, y, w, Row));
                    double x = -Side.Value;
                    foreach (int c in cols)
                    {
                        double cw = Widths[c];
                        if (x + cw > 0 && x < w)
                        {
                            double pad = Lead(g, x, y, d, c);
                            string s = Text(d, c);
                            if (!string.IsNullOrEmpty(s))
                            {
                                bool speed = SpeedLink(d, c);
                                bool link = speed || c == 0 && Links && IsLink(d);
                                Color ink = on ? text : CellInk(d, c, link ? Look.Link(fill ?? Look.Back) : text);
                                FormattedText t = Say(s, false, ink, cw - pad - 4);
                                if (speed || link && d == hot) t.SetTextDecorations(TextDecorations.Underline);
                                using (g.PushClip(new Rect(x, y, cw - 1, Row)))
                                    g.DrawText(t, new Point(x + pad, y + (Row - t.Height) / 2));
                            }
                            g.DrawLine(line, new Point(Math.Round(x + cw) - 0.5, y), new Point(Math.Round(x + cw) - 0.5, y + Row));
                        }
                        x += cw;
                    }
                    g.DrawLine(line, new Point(0, Math.Round(y + Row) - 0.5), new Point(w, Math.Round(y + Row) - 0.5));
                }
                // Ниже последней строки сетка продолжается, как в Windows
                double below = Math.Max(Head, Head + Rows.Count * Row - Down.Value), at = -Side.Value;
                for (double y = below + Row; y < h; y += Row) g.DrawLine(line, new Point(0, Math.Round(y) - 0.5), new Point(w, Math.Round(y) - 0.5));
                if (below < h) foreach (int c in cols) { at += Widths[c]; if (at > 0 && at < w) g.DrawLine(line, new Point(Math.Round(at) - 0.5, below), new Point(Math.Round(at) - 0.5, h)); }
            }
            if (ActCol >= 0) Blink(ActBusy());
            g.FillRectangle(new SolidColorBrush(Look.HeadBack), new Rect(0, 0, w, Head));
            var edge = new Pen(new SolidColorBrush(Look.HeadLine)); double hx = -Side.Value;
            foreach (int c in cols)
            {
                double cw = Widths[c]; string s = Lang.T(Heads[c]) + (CanSort && c == SortCol ? SortDown ? "  ▼" : "  ▲" : "");
                if (cw > 1)
                using (g.PushClip(new Rect(hx, 0, cw - 1, Head)))
                {
                    FormattedText t = Say(s, true, Look.HeadText, Math.Max(1, cw - 8));
                    Rect b = HasButton(c) ? ActBox(hx, cw, t.Width) : new Rect();
                    g.DrawText(t, new Point(b.Width > 0 ? b.X - ActGap - t.Width : hx + Math.Max(4, (cw - t.Width) / 2), (Head - t.Height) / 2));
                    if (b.Width > 0) { if (c == ActCol) Gauge(g, b); else MacSwitch(g, b); }
                }
                hx += cw;
                g.DrawLine(edge, new Point(Math.Round(hx) - 0.5, 0), new Point(Math.Round(hx) - 0.5, Head));
            }
            g.DrawLine(edge, new Point(0, Head - 0.5), new Point(w, Head - 0.5));
        }

        /// <summary>Ширина столбца, при которой видны название, знак сортировки и кнопка.</summary>
        public double ActNeed() { return ActCol < 0 ? 0 : Math.Ceiling(Width(Lang.T(Heads[ActCol]) + "  ▼", true)) + ActRoom; }
        Rect ActBox(double x, double cw, double text) { double all = text + ActGap + ActSize; return cw < all + 12 ? new Rect() : new Rect(Math.Round(x + (cw - all) / 2 + text + ActGap), Math.Round((Head - ActSize) / 2), ActSize, ActSize); }
        bool HasButton(int c) => c == ActCol || c == 3 && MacPress != null;
        const string MacTip = "Вид MAC: через тире или через двоеточие. Так он показывается и копируется";
        static void MacSwitch(DrawingContext g, Rect b)
        {
            var c = new SolidColorBrush(Macs.Colon ? Color.FromRgb(0, 102, 204) : Colors.SlateGray);
            g.DrawRectangle(c, null, new Rect(b.X, b.Y + 4, 23, 15), 7, 7);
            double x = b.X + (Macs.Colon ? 16 : 7);
            g.DrawEllipse(Brushes.White, null, new Point(x, b.Y + 11.5), 6, 6);
            if (Macs.Colon)
                foreach (double y in new[] { 9.5, 13.5 }) g.DrawEllipse(c, null, new Point(x, b.Y + y), 1.2, 1.2);
            else g.FillRectangle(c, new Rect(x - 3, b.Y + 10.5, 6, 2));
        }
        Rect ActAt(int column) { double x = -Side.Value; foreach (int c in Shown) { if (c == column) return ActBox(x, Widths[c], Width(Lang.T(Heads[c]) + (CanSort && c == SortCol ? SortDown ? "  ▼" : "  ▲" : ""), true)); x += Widths[c]; } return new Rect(); }
        Avalonia.Threading.DispatcherTimer blink; bool lit; int ticks;
        void Blink(bool on)
        {
            if (!on) { if (blink != null) blink.Stop(); lit = false; return; }
            if (blink == null) { blink = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) }; blink.Tick += delegate { if (!ActBusy()) { blink.Stop(); lit = false; } else lit = ++ticks / 5 % 2 == 0; InvalidateVisual(); }; }
            if (!blink.IsEnabled) { ticks = 0; lit = true; blink.Start(); }
        }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Blink(false); TipOff(); }
        static IBrush Slope(Color one, Color two) => new LinearGradientBrush { StartPoint = new RelativePoint(.25, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(.75, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(one, 0), new GradientStop(two, 1) } };
        static IBrush Glass(Color mid, Color rim, double x, double y) => new RadialGradientBrush { Center = RelativePoint.Center, GradientOrigin = new RelativePoint(x, y, RelativeUnit.Relative), GradientStops = { new GradientStop(mid, 0), new GradientStop(rim, 1) } };
        /// <summary>Спидометр, как в Windows (Speedo.cs): до замера светлый, во время замера мигает синим и красным светодиодом, стрелка ходит, когда скорость измерена, горит синим ровно (Тим 20 и 29.12.2026).</summary>
        void Gauge(DrawingContext g, Rect p)
        {
            bool run = ActBusy(), on = run ? lit : ActDone(), off = !run && !ActCan(); double u = p.Width / 44; Func<double, double, Point> at = (x, y) => new Point(p.X + x * u, p.Y + y * u);
            Action<double, IBrush> disk = (r, b) => g.DrawEllipse(b, null, at(22, 22), r * u, r * u); Color black = Colors.Black;
            using (g.PushOpacity(off ? .5 : 1))
            {
                disk(21, Slope(Color.FromRgb(252, 252, 252), Color.FromRgb(92, 92, 98))); disk(18.4, Slope(Color.FromRgb(58, 60, 64), Color.FromRgb(190, 192, 196)));      // оправа и фаска
                disk(17.2, Glass(on ? Color.FromRgb(40, 150, 255) : Colors.White, on ? Color.FromRgb(0, 40, 110) : Color.FromRgb(196, 204, 214), .5, .41));
                Color[] hue = { Color.FromRgb(235, 45, 40), Color.FromRgb(255, 170, 20), Color.FromRgb(40, 190, 80) };      // медленно, средне, быстро - как огоньки скорости
                Func<double, double, Point> way = (angle, r) => { double k = angle * Math.PI / 180; return at(22 + Math.Cos(k) * r, 22 + Math.Sin(k) * r); };
                for (int i = 0; i < 3; i++)
                {
                    var arc = new StreamGeometry(); using (var c = arc.Open()) { c.BeginFigure(way(150 + 80 * i + (i > 0 ? 3 : 0), 13.6), false); c.ArcTo(way(230 + 80 * i, 13.6), new Size(13.6 * u, 13.6 * u), 0, false, SweepDirection.Clockwise); c.EndFigure(false); }
                    g.DrawGeometry(null, new Pen(new SolidColorBrush(hue[i]), 4.4 * u), arc);
                }
                double needle = run ? .27 + .24 * Math.Sin(Environment.TickCount % 1200 / 1200.0 * 2 * Math.PI) : .72, turn = 150 + 240 * needle; Color arm = on ? Colors.White : Color.FromRgb(24, 34, 50); var ink = new SolidColorBrush(arm);
                var hand = new StreamGeometry(); using (var c = hand.Open()) { c.BeginFigure(way(turn, 13.5), true); c.LineTo(way(turn + 140, 3.9)); c.LineTo(way(turn - 140, 3.9)); c.EndFigure(true); }
                g.DrawGeometry(ink, new Pen(ink, 1.2 * u, lineJoin: PenLineJoin.Round), hand);
                disk(4.2, Slope(Look.Mix(arm, Colors.White, .45), Look.Mix(arm, black, .25)));      // ось
                g.DrawEllipse(new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.FromArgb((byte)(on ? 70 : 110), 255, 255, 255), 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) } }, null, at(22, 13), 13 * u, 7.5 * u);      // блик стекла
            }
            if (!run) return;
            Color red = Color.FromRgb(245, 30, 30); if (!lit) red = Look.Mix(red, Color.FromRgb(30, 34, 32), .72);      // погасший не исчезает: стекло темнеет
            Action<double, IBrush> led = (r, b) => g.DrawEllipse(b, null, at(33, 11), r * u, r * u);
            led(10.8, Slope(Color.FromRgb(250, 250, 250), Color.FromRgb(95, 95, 100))); led(8.6, Slope(Color.FromRgb(60, 60, 62), Color.FromRgb(150, 150, 155)));
            led(7.8, Glass(Look.Mix(red, Color.FromRgb(255, 150, 130), lit ? .55 : .12), Look.Mix(red, black, .18), .43, .43));
            g.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(lit ? 235 : 90), 255, 255, 255)), null, at(30.6, 7.8), 2.4 * u, 1.95 * u);
        }

        int Edge(double x) { double at = -Side.Value; foreach (int c in Shown) { at += Widths[c]; if (Math.Abs(x - at) < 5) return c; } return -1; }
        public int ColumnAt(double x) { double at = -Side.Value; foreach (int c in Shown) { at += Widths[c]; if (x < at) return c; } return -1; }
        public T RowAt(Point p) { int i = (int)((p.Y - Head + Down.Value) / Row); return p.Y < Head || i < 0 || i >= Rows.Count ? null : Rows[i]; }
        public static bool InHead(Point p) { return p.Y < Head; }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e); Focus(); Point p = e.GetPosition(this); bool left = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
            if (p.Y < Head)
            {
                if (!left) return;
                if (MacPress != null && ActAt(3).Contains(p)) { MacPress(); return; }
                if (ActCol >= 0 && ActAt(ActCol).Contains(p)) { if (ActBusy() || ActCan()) ActPress(); InvalidateVisual(); return; }
                int c = Edge(p.X); if (c >= 0) { sizing = c; sizeFrom = p.X; sizeWas = Widths[c]; e.Pointer.Capture(this); return; }
                c = ColumnAt(p.X); if (c < 0 || !CanSort) return; if (SortCol == c) SortDown = !SortDown; else { SortCol = c; SortDown = false; }
                if (Sorted != null) Sorted(); return;
            }
            T d = RowAt(p);
            if (left && d != null && e.KeyModifiers == KeyModifiers.None && CellAction(d, p, e.ClickCount == 1)) return;
            bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
            if (!left && d != null && Picked.Contains(d)) return;
            if (d != null && shift && Current != null) { int a = Rows.IndexOf(Current), b = Rows.IndexOf(d); if (!ctrl) Picked.Clear(); for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) Picked.Add(Rows[i]); }
            else if (d != null && ctrl) { if (!Picked.Remove(d)) Picked.Add(d); Current = d; }
            else { Picked.Clear(); if (d != null) Picked.Add(d); Current = d; }
            InvalidateVisual(); Marked?.Invoke(); if (left && d != null && Clicked != null) Clicked(d); if (left && d != null && !ctrl && !shift && e.ClickCount == 1 && Linked != null) Linked(d, LinkAt(p) != null); if (left && d != null && e.ClickCount == 2 && Activated != null) Activated();
        }
        protected virtual bool CellAction(T d, Point p, bool click) => false;
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e); Point p = e.GetPosition(this);
            if (sizing >= 0)
            {
                double min = sizing == ActCol ? ActNeed() : sizing == 3 && MacPress != null ? Width("MAC  ▼", true) + ActRoom : 30;
                ResizeColumn(sizing, Math.Max(min, sizeWas + p.X - sizeFrom)); Bars(Bounds.Size); InvalidateVisual(); return;
            }
            int col = p.Y < Head ? ColumnAt(p.X) : -1;
            bool act = col >= 0 && HasButton(col) && ActAt(col).Contains(p);
            int next = act ? col : -1;
            if (next != over)
            {
                TipOff(); over = next;
                if (act) { tipNow = Lang.T(col == 3 ? MacTip : ActHint); ToolTip.SetTip(this, tipNow); ToolTip.SetIsOpen(this, true); }
            }
            if (!act && sizing < 0) { T r = RowAt(p); TipAt(r, r == null ? -1 : ColumnAt(p.X)); }
            T link = act ? null : LinkAt(p); if (link != hot) { hot = link; InvalidateVisual(); }
            T hit = RowAt(p);
            Cursor = act || link != null || hit != null && CellAction(hit, p, false) ? Hand : p.Y < Head && Edge(p.X) >= 0 ? SizeWE : Arrow;
        }
        void TipOff() { over = -1; if (tipWait != null) tipWait.Stop(); tipRow = null; tipCol = -1; if (tipNow == null) return; tipNow = null; ToolTip.SetIsOpen(this, false); ToolTip.SetTip(this, null); }      // строки под мышью сменились - старая подсказка неверна
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); TipOff(); if (hot != null) { hot = null; InvalidateVisual(); } }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (sizing < 0) return; sizing = -1; e.Pointer.Capture(null); if (Resized != null) Resized(); }
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e); bool side = (e.KeyModifiers & KeyModifiers.Shift) != 0 || Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y); ScrollBar b = side ? Side : Down; double by = side && e.Delta.X != 0 ? e.Delta.X : e.Delta.Y;
            b.Value = Math.Max(0, Math.Min(b.Maximum, b.Value - by * Row * 3)); TipOff(); InvalidateVisual(); e.Handled = true;
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); if (Rows.Count == 0) return; int i = Current == null ? -1 : Rows.IndexOf(Current), page = Math.Max(1, (int)((Bounds.Height - Head) / Row) - 1);
            switch (e.Key)
            {
                case Key.Down: i++; break; case Key.Up: i--; break; case Key.PageDown: i += page; break; case Key.PageUp: i -= page; break; case Key.Home: i = 0; break; case Key.End: i = Rows.Count - 1; break;
                case Key.A: if (e.KeyModifiers != KeyModifiers.Control) return; foreach (T d in Rows) Picked.Add(d); InvalidateVisual(); Marked?.Invoke(); e.Handled = true; return;
                case Key.Space: if (Current != null && Clicked != null) Clicked(Current); e.Handled = true; return;
                case Key.Enter: if (Current != null && Activated != null) Activated(); e.Handled = true; return;
                default: return;
            }
            Pick(Math.Max(0, Math.Min(Rows.Count - 1, i))); if (Linked != null && Followed != null && Followed()) Linked(Current, true); e.Handled = true;
        }
        /// <summary>Карточка открыта: идёт за стрелками.</summary>
        public Func<bool> Followed;
        /// <summary>Выделить одну строку и показать её.</summary>
        public void Pick(int i)
        {
            Current = Rows[i]; Picked.Clear(); Picked.Add(Current); double y = i * Row, room = Bounds.Height - Head;
            if (y < Down.Value) Down.Value = y; else if (y + Row > Down.Value + room) Down.Value = y + Row - room; InvalidateVisual(); Marked?.Invoke();
        }

        /// <summary>Таблица вместе с полосами прокрутки.</summary>
        public Grid Framed()
        {
            var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), ColumnDefinitions = new ColumnDefinitions("*,Auto") }.Left(); Grid.SetColumn(Down, 1); Grid.SetRow(Side, 1);
            grid.Children.Add(this); grid.Children.Add(Down); grid.Children.Add(Side); return grid;
        }
    }

    class Table : Sheet<Device>
    {
        public static readonly string[] Names = ViewLayout.Names;
        public int[] OnScreen = ViewLayout.Order;
        public bool Compact, PlaceShown;
        protected override bool VisibleColumn(int c) { return !Compact || c != 12 || PlaceShown; }
        public Table() { Defaults(); }
        public void Defaults()
        {
            Widths = new double[] { 160, 145, 130, 145, 170, 70, 130, 145, 110, 140, 180, 140, 100, 95, 145, 138, 180 };
            Array.Clear(Pinned);
            if (Compact)
            {
                int[] sizes = ViewLayout.CompactDefaults(true, true);
                for (int i = 0; i < sizes.Length; i++) if (sizes[i] > 0) Widths[i] = sizes[i];
            }
            Widen();
            Widths[3] = Math.Max(Widths[3], Width("DD-DD-DD-DD-DD-DD", false) + 12);
            RememberWidths();
        }
        public readonly bool[] Pinned = new bool[ViewLayout.Names.Length];
        public int[] Preferred;
        public void RememberWidths()
        {
            Preferred = Widths.Select(x => (int)Math.Ceiling(x)).ToArray();
        }
        protected override void ResizeColumn(int index, double size)
        {
            Pinned[index] = true;
            Preferred[index] = (int)Math.Round(size);
            FitWidths();
        }
        public void FitWidths()
        {
            // Отдельная колонка Grid с Down уже исключена из Bounds.
            if (Preferred == null) return;
            int[] sizes = new int[Preferred.Length];
            foreach (int i in Shown) sizes[i] = Preferred[i];
            int[] fit = ViewLayout.Fit(sizes, (int)Bounds.Width, Pinned, 1);
            foreach (int i in Shown) Widths[i] = fit[i];
            double remainder = Bounds.Width - fit.Sum();
            int last = Shown.LastOrDefault(i => !Pinned[i]);
            if (remainder > 0 && fit[last] > 0 && !Pinned[last]) Widths[last] += remainder;
        }
        protected override string[] Heads { get { return Names; } }
        protected override int[] Order { get { return OnScreen; } }
        protected override string Text(Device d, int c)
        {
            return ScreenText(d, c);
        }
        internal string ScreenText(Device d, int c)
        {
            string value = Cell(d, c);
            if (d.Important && c == (Hidden.Contains(16) ? 1 : 16))
                return "★ " + (c == 16 ? Inventory.Compact(d, value) : value);
            return c == 16 && d is not Folder ? Inventory.Compact(d, value) : value;
        }
        protected override bool IsLink(Device d) { return Links && !(d is Folder); }
        protected override double LinkPad { get { return Lights == null || Lights.Glow == 3 ? 38 : 49; } }
        public Blinker Lights;
        public bool Paced;
        public Action<Device> Question, FolderClick, ExplainSpeed;
        protected override bool SpeedLink(Device d, int c) { return c == 13 && !(d is Folder) && SpeedWhy.Clickable(d); }
        protected override bool CellAction(Device d, Point p, bool click)
        {
            if (d is Folder) return false;
            double x = p.X + Side.Value;
            foreach (int c in Shown)
            {
                if (x >= Widths[c]) { x -= Widths[c]; continue; }
                if (c == 0 && x < 15 && (d.CanRead || d.Shares.Count > 0))
                {
                    if (click) FolderClick?.Invoke(d);
                    return true;
                }
                if (SpeedLink(d, c))
                {
                    if (click) ExplainSpeed?.Invoke(d);
                    return true;
                }
                if (c != 10 || !d.Doubt) return false;
                string t = Cell(d, c); int at = t.IndexOf('?');
                if (at < 0) return false;
                double right = 6 + Width(t.Substring(0, at + 1), false);
                if (right > Widths[c] - 3 || x < right - Width("?", false) - 4 || x > right + 4) return false;
                if (click) Question?.Invoke(d);
                return true;
            }
            return false;
        }

        public Func<bool> Pacing = () => false;
        protected override string Tip(Device d, int c)
        {
            string value = Text(d, c);
            double pad = c == 0 ? (d is Folder ? 54 : LinkPad + 4) : c == 13 ? 21 : 10;
            string cut = value != "" && Width(value, false) > Widths[c] - pad ? Lang.T(Names[c]) + ": " + value : "";
            if (d is Folder f) return f.Closed ? Lang.T("Для открытия папки нужны имя и пароль.") : cut == "" ? null : cut;
            if (c == 13 && d.Checked && (d.Asleep == "" || d.Speed != "" || Pacing())) return Pace.Tip(d, Pacing(), Paced);
            if ((c == 5 && d.Ping < 0 || c == 13 && d.Speed == "" && !Pacing()) && d.Asleep != "") return Lang.T(d.Asleep);      // спящий телефон: не пугать (Тим 20.12.2026)
            if (c == 16) return (cut == "" ? "" : cut + "\n") + Lang.T("Метка") + " - " + Inventory.Mark(d);
            if (c == 6 && d.Ports.Count > 0) return (cut == "" ? "" : cut + "\n\n") + PortHistory.Tip(d) + "\n" + Lang.T("Открытые порты - это входы, через которые к устройству можно обратиться по сети. Например, 80 и 443 - его веб-страница, 445 - общие папки, 3389 - удалённый рабочий стол.");
            if (c == 0 && d.CanRead) return Lang.T("Прочитать и показать общие папки только этого устройства");
            if (c == 0 && d.Shares.Count > 0) return Lang.T(d.Expanded ? "Свернуть папки" : "Показать папки");
            if (c == 0) return Lang.T("Щёлкните, чтобы увидеть всё об этом устройстве");
            string hint = Kind.Hint(d);
            if (d.NeedLogin) hint += (hint == "" ? "" : "\n") + "Общие папки закрыты: чтобы увидеть даже их список, нужны имя и пароль от этого устройства.";
            return string.Join("\n", new[] { cut, Lang.T(d.IpText + ": " + d.StateText), Lang.T(hint) }.Where(s => s != ""));
        }
        protected override Color? Fill(Device d) { return d.Online && d.IsNew ? Look.NewRow : (Color?)null; }
        protected override Color CellInk(Device d, int c, Color usual)
        {
            if (!(d is Folder) && !d.Online && d.Checked) return Look.Muted;
            if (c == 13 && SpeedWhy.ReplyOnly(d)) return Look.Muted;
            if (c == 6 && PortHistory.Old(d, DateTime.Now)) return Look.Muted;
            return c == 15 && d.Online ? (d.IsNew ? Look.Warm : Look.Play) : usual;
        }
        protected override Color Ink(Device d) { var f = d as Folder; if (f != null) return f.Closed ? Look.Muted : Look.Text; return !d.Online && d.Checked ? Look.Muted : d.IsNew ? Look.NewText : Look.Text; }
        protected override double Lead(DrawingContext g, double x, double y, Device d, int c) 
        {
            if (c == 13 && !(d is Folder) && Lights != null && Lights.RowLight(g, d, x + 9, y + 11, true)) return 17;
            if (c != 0) return 6;
            var f = d as Folder;
            if (f == null)
            {
                if (d.CanRead || d.Shares.Count > 0)
                {
                    var pen = new Pen(new SolidColorBrush(Look.Muted));
                    g.DrawRectangle(new SolidColorBrush(Look.Back), pen, new Rect(x + 2.5, y + 5.5, 10, 10));
                    g.DrawLine(pen, new Point(x + 4, y + 10.5), new Point(x + 11, y + 10.5));
                    if (!d.Expanded) g.DrawLine(pen, new Point(x + 7.5, y + 7), new Point(x + 7.5, y + 14));
                }
                DrawDevice(g, x + 16, y + 3, d);
                Lights?.RowLight(g, d, x + 40, y + 11, false);
                return LinkPad;
            }
            var b = new SolidColorBrush(f.Closed ? Color.FromRgb(150, 150, 150) : Color.FromRgb(235, 190, 80)); g.FillRectangle(b, new Rect(x + 28, y + 5, 7, 3)); g.FillRectangle(b, new Rect(x + 28, y + 7, 16, 10)); return 50;
        }

        public static string Cell(Device d, int c)
        {
            var f = d as Folder; if (f != null) return c == 0 ? f.Of.ShareName(f.Share) : c == 2 ? "smb://" + f.Of.IpText + "/" + f.Share : "";
            switch (c)
            {
                case 0: return d.IpText; case 1: return LocalUI.Value(d, Local.Field.CustomName, d.CustomName); case 2: return d.HostName; case 3: return Macs.Show(d.Mac); case 4: return Lang.T(d.Vendor); case 5: return Lang.T(d.PingText); case 6: return Lang.T(d.PortsText);
                case 7: return d.Shares.Count > 0 ? string.Join(", ", d.Shares.Select(d.ShareName)) : Lang.T(d.SharesText); case 8: return LocalUI.Value(d, Local.Field.Comment, d.Comment); case 10: return d.Doubt ? Kind.Mark(d) : Lang.T(Kind.Up(d.Guess)); case 11: return Lang.T(d.FirstText); case 12: return LocalUI.Value(d, Local.Field.Place, d.Place); case 15: return Story.TableState(d);
                case 16: return Story.Name(d);
                case 14: return d.Subnet; case 13: return Lang.T(d.Speed); default: return ViewLayout.Seen(d);
            }
        }

        static void DrawDevice(DrawingContext g, double x, double y, Device d)
        {
            var edge = new SolidColorBrush(!d.Online ? Look.Muted : Look.Dark ? Color.FromRgb(175, 206, 232) : Color.FromRgb(50, 86, 125));
            var face = new SolidColorBrush(d.Online ? Color.FromRgb(55, 162, 241) : d.Checked ? Look.Back : Color.FromRgb(160, 160, 160));
            var light = d.Online ? new SolidColorBrush(Color.FromRgb(184, 231, 255)) : face;
            var shade = d.Online ? new SolidColorBrush(Color.FromRgb(23, 58, 97)) : edge;
            DeviceArt.Draw(DeviceArt.Shape(d), (paint, left, top, width, height) =>
                g.FillRectangle(paint == 0 ? edge : paint == 1 ? face : paint == 2 ? light : shade,
                    new Rect(x + left, y + top, width, height)));
        }
    }
}
