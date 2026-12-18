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
        /// <summary>Рисунок в начале ячейки; возвращает отступ для текста.</summary>
        protected virtual double Lead(DrawingContext g, double x, double y, T d, int c) { return 6; }
        public double[] Widths; public bool CanSort = true;
        public readonly HashSet<int> Hidden = new HashSet<int>();

        public List<T> Rows = new List<T>();
        public readonly HashSet<T> Picked = new HashSet<T>();
        public T Current;
        public int SortCol; public bool SortDown;
        public event Action Sorted, Activated, Resized; public event Action<T> Clicked;
        // Кнопка действия в заголовке столбца (замер скорости): выпуклая, со спидометром. Нажатие не сортирует
        public int ActCol = -1; public Func<bool> ActBusy, ActCan; public Action ActPress; public string ActHint; bool actOver; static readonly Cursor Hand = new Cursor(StandardCursorType.Hand), SizeWE = new Cursor(StandardCursorType.SizeWestEast), Arrow = new Cursor(StandardCursorType.Arrow);
        public const double ActSize = 23, ActGap = 6, ActRoom = ActSize + ActGap + 16;
        public readonly ScrollBar Down = new ScrollBar { Orientation = Avalonia.Layout.Orientation.Vertical, AllowAutoHide = false }, Side = new ScrollBar { Orientation = Avalonia.Layout.Orientation.Horizontal, AllowAutoHide = false };

        const double Row = 22, Head = 28, FontSize = 13;
        static readonly Typeface Face = new Typeface(FontFamily.Default), Bold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        int sizing = -1; double sizeFrom, sizeWas;

        protected Sheet()
        {
            Focusable = true; ClipToBounds = true;
            Down.Scroll += delegate { InvalidateVisual(); }; Side.Scroll += delegate { InvalidateVisual(); };
        }

        public IEnumerable<int> Shown { get { return Order.Where(c => !Hidden.Contains(c)); } }

        public void Show(List<T> rows) { Rows = rows; Picked.RemoveWhere(d => !rows.Contains(d)); if (Current != null && !rows.Contains(Current)) Current = null; Bars(Bounds.Size); InvalidateVisual(); }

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
                            string s = Text(d, c); if (!string.IsNullOrEmpty(s)) { bool link = c == 0 && Links && IsLink(d); FormattedText t = Say(s, false, on ? text : link ? Look.Link(fill ?? Look.Back) : CellInk(d, c, text), cw - pad - 4); if (link && d == hot) t.SetTextDecorations(TextDecorations.Underline); using (g.PushClip(new Rect(x, y, cw - 1, Row))) g.DrawText(t, new Point(x + pad, y + (Row - t.Height) / 2)); }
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
                FormattedText t = Say(s, true, Look.HeadText, cw - 8); Rect b = c == ActCol ? ActBox(hx, cw, t.Width) : new Rect();
                g.DrawText(t, new Point(b.Width > 0 ? b.X - ActGap - t.Width : hx + Math.Max(4, (cw - t.Width) / 2), (Head - t.Height) / 2));      // у столбца с кнопкой название и кнопка - одна группа по центру
                if (b.Width > 0) Gauge(g, b);
                hx += cw;
                g.DrawLine(edge, new Point(Math.Round(hx) - 0.5, 0), new Point(Math.Round(hx) - 0.5, Head));
            }
            g.DrawLine(edge, new Point(0, Head - 0.5), new Point(w, Head - 0.5));
        }

        /// <summary>Ширина столбца, при которой видны название, знак сортировки и кнопка.</summary>
        public double ActNeed() { return ActCol < 0 ? 0 : Math.Ceiling(Width(Lang.T(Heads[ActCol]) + "  ▼", true)) + ActRoom; }
        Rect ActBox(double x, double cw, double text) { double all = text + ActGap + ActSize; return cw < all + 12 ? new Rect() : new Rect(Math.Round(x + (cw - all) / 2 + text + ActGap), Math.Round((Head - ActSize) / 2), ActSize, ActSize); }
        Rect ActAt() { double x = -Side.Value; foreach (int c in Shown) { if (c == ActCol) return ActBox(x, Widths[c], Width(Lang.T(Heads[c]) + (CanSort && c == SortCol ? SortDown ? "  ▼" : "  ▲" : ""), true)); x += Widths[c]; } return new Rect(); }
        /// <summary>Выпуклая кнопка со спидометром, как в Windows: светлая с тёмным значком в любой схеме, во время замера синяя с белым.</summary>
        // Во время замера в правом верхнем углу кнопки мигает красная точка, как лампочка тревоги (идея Тима)
        Avalonia.Threading.DispatcherTimer blink; bool lit;
        void Blink(bool on)
        {
            if (!on) { if (blink != null) blink.Stop(); lit = false; return; }
            if (blink == null) { blink = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; blink.Tick += delegate { if (!ActBusy()) { blink.Stop(); lit = false; } else lit = !lit; InvalidateVisual(); }; }
            if (!blink.IsEnabled) { lit = true; blink.Start(); }
        }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Blink(false); }
        void Gauge(DrawingContext g, Rect p)
        {
            bool on = ActBusy(), off = !on && !ActCan();
            Color face = on ? Color.FromRgb(0, 102, 204) : Look.Dark ? Color.FromRgb(232, 236, 242) : Colors.White, ink = on ? Colors.White : Color.FromRgb(20, 45, 80);
            if (off) ink = Look.Mix(face, ink, 0.4);
            Color edge = on ? Color.FromRgb(0, 60, 130) : Color.FromRgb(70, 95, 130), hi = on ? Color.FromRgb(0, 60, 130) : Colors.White, lo = on ? Color.FromRgb(90, 160, 230) : Color.FromRgb(150, 165, 185);
            g.FillRectangle(new SolidColorBrush(face), p);
            Rect q = p.Deflate(1.5); var a = new Pen(new SolidColorBrush(hi)); var z = new Pen(new SolidColorBrush(lo));
            g.DrawLine(a, q.TopLeft, q.TopRight); g.DrawLine(a, q.TopLeft, q.BottomLeft); g.DrawLine(z, q.BottomLeft, q.BottomRight); g.DrawLine(z, q.TopRight, q.BottomRight);
            g.DrawRectangle(null, new Pen(new SolidColorBrush(edge)), p.Deflate(0.5));
            var brush = new SolidColorBrush(ink); double s = Math.Max(2, Math.Round(p.Width / 12)), cx = p.X + Math.Round(p.Width / 2), cy = p.Y + Math.Round(p.Height * 0.66), r = Math.Round(p.Width * 0.36);
            var arc = new StreamGeometry(); using (var c = arc.Open()) { c.BeginFigure(new Point(cx - r, cy), false); c.ArcTo(new Point(cx + r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise); c.EndFigure(false); }
            g.DrawGeometry(null, new Pen(brush, s, lineCap: PenLineCap.Round), arc);
            foreach (double d in new[] { 225.0, 270, 315 }) { double k = d * Math.PI / 180; g.DrawLine(new Pen(brush, Math.Max(1.5, s * 0.75)), new Point(cx + Math.Cos(k) * (r - s - 3), cy + Math.Sin(k) * (r - s - 3)), new Point(cx + Math.Cos(k) * (r - s), cy + Math.Sin(k) * (r - s))); }
            double n = 305 * Math.PI / 180; g.DrawLine(new Pen(brush, s, lineCap: PenLineCap.Round), new Point(cx, cy), new Point(cx + Math.Cos(n) * (r - s - 1), cy + Math.Sin(n) * (r - s - 1)));
            g.DrawEllipse(brush, null, new Point(cx, cy), s, s);
            if (on && lit) { double d = Math.Max(5, p.Width / 4.5); var o = new Point(p.Right - 2 - d / 2, p.Top + 2 + d / 2); g.DrawEllipse(new SolidColorBrush(face), null, o, d / 2 + 1.5, d / 2 + 1.5); g.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 40, 40)), new Pen(new SolidColorBrush(Color.FromRgb(150, 0, 0))), o, d / 2, d / 2); }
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
                if (ActCol >= 0 && ActAt().Contains(p)) { if (ActBusy() || ActCan()) ActPress(); InvalidateVisual(); return; }
                int c = Edge(p.X); if (c >= 0) { sizing = c; sizeFrom = p.X; sizeWas = Widths[c]; e.Pointer.Capture(this); return; }
                c = ColumnAt(p.X); if (c < 0 || !CanSort) return; if (SortCol == c) SortDown = !SortDown; else { SortCol = c; SortDown = false; }
                if (Sorted != null) Sorted(); return;
            }
            T d = RowAt(p); bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
            if (!left && d != null && Picked.Contains(d)) return;
            if (d != null && shift && Current != null) { int a = Rows.IndexOf(Current), b = Rows.IndexOf(d); if (!ctrl) Picked.Clear(); for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) Picked.Add(Rows[i]); }
            else if (d != null && ctrl) { if (!Picked.Remove(d)) Picked.Add(d); Current = d; }
            else { Picked.Clear(); if (d != null) Picked.Add(d); Current = d; }
            InvalidateVisual(); if (left && d != null && Clicked != null) Clicked(d); if (left && d != null && !ctrl && !shift && e.ClickCount == 1 && Linked != null) Linked(d, LinkAt(p) != null); if (left && d != null && e.ClickCount == 2 && Activated != null) Activated();
        }
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e); Point p = e.GetPosition(this);
            if (sizing >= 0) { Widths[sizing] = Math.Max(30, sizeWas + p.X - sizeFrom); Bars(Bounds.Size); InvalidateVisual(); return; }
            bool act = ActCol >= 0 && p.Y < Head && ActAt().Contains(p);
            if (act != actOver) { actOver = act; ToolTip.SetTip(this, act ? Lang.T(ActHint) : null); ToolTip.SetIsOpen(this, act); }
            T link = act ? null : LinkAt(p); if (link != hot) { hot = link; InvalidateVisual(); }
            Cursor = act || link != null ? Hand : p.Y < Head && Edge(p.X) >= 0 ? SizeWE : Arrow;
        }
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); if (hot != null) { hot = null; InvalidateVisual(); } }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (sizing < 0) return; sizing = -1; e.Pointer.Capture(null); if (Resized != null) Resized(); }
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e); bool side = (e.KeyModifiers & KeyModifiers.Shift) != 0 || Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y); ScrollBar b = side ? Side : Down; double by = side && e.Delta.X != 0 ? e.Delta.X : e.Delta.Y;
            b.Value = Math.Max(0, Math.Min(b.Maximum, b.Value - by * Row * 3)); InvalidateVisual(); e.Handled = true;
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); if (Rows.Count == 0) return; int i = Current == null ? -1 : Rows.IndexOf(Current), page = Math.Max(1, (int)((Bounds.Height - Head) / Row) - 1);
            switch (e.Key)
            {
                case Key.Down: i++; break; case Key.Up: i--; break; case Key.PageDown: i += page; break; case Key.PageUp: i -= page; break; case Key.Home: i = 0; break; case Key.End: i = Rows.Count - 1; break;
                case Key.A: if (e.KeyModifiers != KeyModifiers.Control) return; foreach (T d in Rows) Picked.Add(d); InvalidateVisual(); e.Handled = true; return;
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
            if (y < Down.Value) Down.Value = y; else if (y + Row > Down.Value + room) Down.Value = y + Row - room; InvalidateVisual();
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
        public static readonly string[] Names = { "IP", "Моё название", "Имя в сети", "MAC", "Производитель", "Отклик", "Порты", "Общие папки", "Комментарий", "Был в сети", "Что это", "Впервые замечено", "Место", "Скорость" };
        static readonly int[] OnScreen = { 0, 3, 1, 10, 12, 2, 4, 5, 13, 6, 7, 8, 9, 11 };      // порядок на экране
        public Table() { Widths = new double[] { 150, 145, 130, 145, 170, 70, 130, 145, 110, 140, 180, 140, 100, 95 }; Widen(); }
        protected override string[] Heads { get { return Names; } }
        protected override int[] Order { get { return OnScreen; } }
        protected override string Text(Device d, int c) { return Cell(d, c); }
        protected override bool IsLink(Device d) { return Links && !(d is Folder); }
        protected override double LinkPad { get { return 32; } }
        protected override Color? Fill(Device d) { return d.IsNew ? Look.NewRow : (Color?)null; }
        protected override Color Ink(Device d) { var f = d as Folder; if (f != null) return f.Closed ? Look.Muted : Look.Text; return d.IsNew ? Look.NewText : !d.Online && d.Checked ? Look.Muted : Look.Text; }
        protected override double Lead(DrawingContext g, double x, double y, Device d, int c) 
        {
            if (c != 0) return 6; var f = d as Folder; if (f == null) { Screen(g, x + 8, y + 4, d); return 32; }
            var b = new SolidColorBrush(f.Closed ? Color.FromRgb(150, 150, 150) : Color.FromRgb(235, 190, 80)); g.FillRectangle(b, new Rect(x + 28, y + 5, 7, 3)); g.FillRectangle(b, new Rect(x + 28, y + 7, 16, 10)); return 50;
        }

        public static string Cell(Device d, int c)
        {
            var f = d as Folder; if (f != null) return c == 0 ? f.Of.ShareName(f.Share) : c == 2 ? "smb://" + f.Of.IpText + "/" + f.Share : "";
            switch (c)
            {
                case 0: return d.IpText; case 1: return d.CustomName; case 2: return d.HostName; case 3: return Macs.Show(d.Mac); case 4: return Lang.T(d.Vendor); case 5: return Lang.T(d.PingText); case 6: return Lang.T(d.PortsText);
                case 7: return Lang.T(d.SharesText); case 8: return d.Comment; case 10: return d.Doubt ? Kind.Mark(d) : Lang.T(Kind.Up(d.Guess)); case 11: return Lang.T(d.FirstText); case 12: return d.Place; case 13: return Lang.T(d.Speed); default: return Lang.T(d.SeenText);
            }
        }

        /// <summary>Экранчик: синий - в сети, серый - не проверено, пустой - не в сети.</summary>
        static void Screen(DrawingContext g, double x, double y, Device d)
        {
            Color c = d.Online ? Color.FromRgb(70, 165, 245) : d.Checked ? Look.Back : Color.FromRgb(160, 160, 160); var rim = new SolidColorBrush(d.Online ? Color.FromRgb(195, 215, 235) : Look.Muted);
            g.DrawRectangle(new SolidColorBrush(c), new Pen(rim), new Rect(x + 0.5, y + 0.5, 16, 10)); g.FillRectangle(rim, new Rect(x + 6, y + 11, 5, 2)); g.FillRectangle(rim, new Rect(x + 3, y + 13, 11, 1));
        }
    }
}
