// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KdgNetScanner
{
    // Одинаковое свечение в строках и на панели.
    class Blinker : Control
    {
        public static readonly Color[] Hues = { Color.FromRgb(225, 228, 232), Color.FromRgb(255, 70, 50), Color.FromRgb(255, 185, 30), Color.FromRgb(90, 255, 130),
            Color.FromRgb(60, 225, 255), Color.FromRgb(70, 120, 255), Color.FromRgb(205, 90, 255) };      // неизвестна, меньше 100 Мбит, от 100 Мбит, от гигабита, 2,5, 5 и 10 Гбит
        readonly bool[] on = new bool[Pulse.Lanes];
        readonly int[] last = new int[Pulse.Lanes], colors = new int[Pulse.Lanes];
        int[][] bars;
        public int Glow;
        public bool Busy, Tinted;
        public int Step(Device d) => Pace.Step(d);

        public void Update(List<Device> devices)
        {
            bars = null;
            if (Tinted)
            {
                Array.Fill(colors, 0);
                var speeds = new List<int>();
                foreach (Device d in devices.Where(x => x.Online))
                {
                    int i = Pulse.Of(d.Ip), s = Step(d);
                    if (i >= 0) colors[i] = s + 1;
                    if (s >= 0) speeds.Add(s);
                }
                speeds.Sort();
                bars = new[] { speeds.Where(s => s < 2).ToArray(), speeds.Where(s => s >= 2).ToArray() };
            }
            Blink();
            InvalidateVisual();
        }

        public void Blink()
        {
            bool changed = false;
            for (int i = 0; i < on.Length; i++)
            {
                int n = Pulse.Count(i);
                bool steady = !Busy || i == 8 && Tinted || !Pulse.Busy(i);
                bool flash = n == last[i] ? ((Environment.TickCount / 350 + i) & 1) == 0 :
                    n - last[i] > 1 && unchecked((uint)n * 2654435761u) >> 30 != 0;
                last[i] = n;
                bool lit = i < Pulse.Lit && (!Busy || !Pulse.Dark(i)) && (steady || flash);
                if (lit != on[i]) { on[i] = lit; changed = true; }
            }
            if (changed) InvalidateVisual();
        }

        public bool RowLight(DrawingContext g, Device d, double x, double y, bool speed)
        {
            if (Glow == 3 || speed && (!Tinted || SpeedWhy.ReplyOnly(d))) return false;
            if (!d.Online)
            {
                if (speed || !d.Checked) return false;
                Lamp(g, x, y, 5, 5, 0, false);
                return true;
            }
            int lane = Pulse.Of(d.Ip);
            if (lane < 0) return false;
            bool lit = lane < 8 ? on[lane] : !Busy || !Pulse.Later(d.Ip) &&
                (!Pulse.Waits(d.Ip) || ((Environment.TickCount / (Tinted ? 100 : 350) + d.Ip) & 1) == 0);
            Lamp(g, x, y, lane < 8 ? 5 : BarWide, lane < 8 ? 5 : BarHigh, Tinted ? Step(d) + 1 : 3, lit);
            return true;
        }

        const double BarWide = 3, BarHigh = 10;      // полоска одна и та же в строке и на значке коммутатора (Тим 29.12.2026)
        static SolidColorBrush Paint(Color c) => new SolidColorBrush(c);
        Color Shine(Color c) => Look.Mix(c, Color.FromRgb(16, 24, 18), Glow == 2 ? .4 : Glow == 0 && Look.Dark ? .12 : 0);
        void Lamp(DrawingContext g, double x, double y, double w, double h, int color, bool lit)
        {
            Color c = Shine(Hues[color]);
            Rect r = new Rect(x - w / 2, y - h / 2, w, h);
            double radius = w == h ? w / 2 : 1;
            g.DrawRectangle(Brushes.Black, new Pen(Brushes.Gray), r.Inflate(1), radius + 1, radius + 1);
            if (!lit) return;
            for (int j = 3; j > 0; j--)
                g.DrawRectangle(Paint(Color.FromArgb((byte)(Glow == 2 ? 10 : 42), c.R, c.G, c.B)), null, r.Inflate(j), radius + j, radius + j);
            g.DrawRectangle(Paint(c), null, r, radius, radius);
            g.DrawRectangle(Paint(Look.Mix(c, Colors.White, Glow == 2 ? .2 : .65)), null, r.Deflate(.9), radius, radius);
        }

        public override void Render(DrawingContext g)
        {
            double w = Bounds.Width, step = (w - 22) / 8;
            g.DrawRectangle(Paint(Color.FromRgb(46, 50, 54)), new Pen(Brushes.Gray), new Rect(1, 1, w - 2, 20), 2, 2);
            g.FillRectangle(Brushes.DimGray, new Rect(3, 2, w - 6, 1));
            g.FillRectangle(Brushes.Black, new Rect(3, 20, w - 6, 1));
            for (int i = 0; i < 8; i++)
            {
                double x = Math.Round(8 + step * i);
                g.DrawRectangle(Brushes.Black, new Pen(Brushes.Gray), new Rect(x - 4.5, 10.5, 9, 7));
                g.FillRectangle(Brushes.DarkGoldenrod, new Rect(x - 3, 11, 6, 1));
                g.FillRectangle(Brushes.Black, new Rect(x - 2, 16, 4, 3));
                Lamp(g, x, 6, 4, 4, Tinted ? colors[i] : 3, on[i]);
            }
            if (bars == null) Lamp(g, w - 10, 11, BarWide, BarHigh, 3, on[8]);
            else for (int i = 0; i < 2; i++)
            {
                double x = w - 13 + 6 * i;
                Lamp(g, x, 11, BarWide, BarHigh, 0, on[8]);
                if (!on[8]) continue;
                int[] speeds = bars[i];
                for (int j = 0; j < speeds.Length;)
                {
                    int start = j, s = speeds[j++];
                    while (j < speeds.Length && speeds[j] == s) j++;
                    g.FillRectangle(Paint(Shine(Hues[s + 1])), new Rect(x - BarWide / 2, 11 - BarHigh / 2 + BarHigh * start / speeds.Length, BarWide, BarHigh * (j - start) / speeds.Length));
                }
            }
        }
    }

    partial class MainWindow
    {
        readonly Blinker lights = new Blinker { Height = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
        readonly DispatcherTimer blink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
        readonly Button homeLink = new Button { Content = "kdggold.com", Padding = new Thickness(6, 1), Background = Brushes.Transparent };
        readonly FlagButton flagLink = new FlagButton();
        async void AboutUs() { string page = App.AboutUs; if (!await Tool.Open(page)) Say("Браузер не открылся. Адрес страницы:\n" + page); }
        readonly StackPanel menuEnd = new StackPanel { Orientation = Orientation.Horizontal };
        int rowPhase; DockPanel menuRow; bool fitOnce;
        void SaveSettings()
        {
            try { set.Save(); } catch (Exception ex) { Say("Настройки не сохранены:\n" + ex.Message); }
        }
        Control MenuBar()
        {
            table.Lights = lights;
            if (Lang.Rtl) menu.FlowDirection = FlowDirection.RightToLeft;
            homeLink.Click += async delegate { if (!await Tool.Open(App.Home)) Say("Браузер не открылся. Адрес страницы:\n" + App.Home); };
            flagLink.Click += delegate { AboutUs(); };
            ToolTip.SetTip(homeLink, Lang.T("KDG Gold, Кипр. Открыть сайт"));
            menuEnd.Children.Add(homeLink); menuEnd.Children.Add(flagLink); BaseButton();
            var row = menuRow = new DockPanel();
            DockPanel.SetDock(menuEnd, Dock.Right);
            row.Children.Add(menuEnd); row.Children.Add(lights); row.Children.Add(menu);
            row.SizeChanged += delegate { FitLights(); }; row.LayoutUpdated += delegate { if (!fitOnce && row.Bounds.Width > 0) { fitOnce = true; Dispatcher.UIThread.Post(FitLights); } };
            menu.SizeChanged += delegate { FitLights(); };
            lights.PointerPressed += (s, e) =>
            {
                var popup = new ContextMenu();
                GlowItems(popup);
                popup.Open(lights); e.Handled = true;
            };
            blink.Tick += delegate
            {
                lights.Blink();
                int phase = Environment.TickCount / (pacing ? 100 : 350);
                if (phase != rowPhase) { rowPhase = phase; table.InvalidateVisual(); }
            };
            return row;
        }

        void FitLights()
        {
            lights.Glow = set.Glow;
            lights.Width = Math.Clamp(table.Widths[0] - 14, 108, 148);
            double free = (menuRow != null && menuRow.Bounds.Width > 0 ? menuRow.Bounds.Width : top.Bounds.Width) - menu.Items.OfType<MenuItem>().Sum(x => x.Bounds.Width) - 24;
            foreach (Control child in menuEnd.Children)
                if (child != homeLink && child != flagLink && child.IsVisible) free -= child.Bounds.Width;
            lights.IsVisible = set.Glow != 3 && free >= lights.Width + 14;
            homeLink.IsVisible = !narrowToolbar && free >= (lights.IsVisible ? lights.Width + 14 : 0) + 120 + FlagButton.Room;
            flagLink.IsVisible = homeLink.IsVisible;      // вместе со ссылкой; в узком окне остаётся пункт в "Справке"
            lights.InvalidateVisual();
        }

        void GlowItems(ItemsControl list)
        {
            string[] names = { "По оформлению", "Ярко", "Тускло", "Без огоньков" };
            for (int i = 0; i < names.Length; i++)
            {
                int v = i;
                var m = Item(names[i], () => { set.Glow = v; SaveSettings(); FitLights(); Lamp(); Relight(); table.InvalidateVisual(); });
                m.ToggleType = MenuItemToggleType.CheckBox; m.IsChecked = v == set.Glow;
                list.Items.Add(m);
            }
            if (list is MenuItem parent) parent.SubmenuOpened += delegate
            {
                int i = 0;
                foreach (MenuItem item in parent.Items) item.IsChecked = i++ == set.Glow;
            };
        }

        void Relight()
        {
            if (scanner == null) Pulse.Order(devices.Where(d => d.Online).Select(d => d.Ip));
            lights.Busy = scanner != null || pacing;
            if (lights.Busy && set.Glow != 3) blink.Start(); else blink.Stop();
            lights.Update(devices);
            string tip = (lights.Tinted ? SpeedTip() : Lang.T(LightsTip)) + "\n" + Lang.T("Найдено устройств: " + (scanner == null ? devices.Count(d => d.Online) : seen.Count));
            if (ToolTip.GetTip(lights) as string != tip) ToolTip.SetTip(lights, tip);
        }

        int StepOf(Device d) => lights.Step(d);
        const string LightsTip = "Огоньки - найденные устройства. Каждый мигает, пока сканер опрашивает своё. Зелёная полоска - устройств больше восьми.",
            PaceTip = "Цвет огонька - скорость до устройства:",
            BarsTip = "Две полоски, когда устройств больше восьми: слева доли медленных, справа доли быстрых, от 1 Гбит/с; серая - таких нет.";
        /// <summary>Подсказка огоньков после замера: цвета по строкам, у каждого число устройств, ниже - о двух полосках.</summary>
        string SpeedTip()
        {
            string[] hue = { "красный", "жёлтый", "зелёный", "голубой", "синий", "фиолетовый" }, name = { "меньше 100 Мбит/с", "от 100 Мбит/с", "от 1 Гбит/с", "от 2,5 Гбит/с", "от 5 Гбит/с", "от 10 Гбит/с" };
            int[] steps = devices.Where(d => d.Online).Select(StepOf).ToArray(); Func<string, string, int, string> line = (c, v, n) => Kind.Up(Lang.T(c)) + " - " + Lang.T(v) + (n > 0 ? ": " + n : "");
            var l = new List<string> { Lang.T(PaceTip) }; for (int i = hue.Length - 1; i >= 0; i--) l.Add(line(hue[i], name[i], steps.Count(s => s == i)));
            l.Add(line("белый", "неизвестна", steps.Count(s => s < 0))); l.Add(""); l.Add(Lang.T(BarsTip)); return string.Join("\n", l.ToArray());
        }
    }
}
