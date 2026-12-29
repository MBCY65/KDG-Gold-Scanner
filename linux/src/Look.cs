// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Цвета те же, что в версии для Windows (Theme.cs), на рисовании Avalonia.
using System;
using Avalonia.Media;

namespace KdgNetScanner
{
    static class Look
    {
        public static bool Dark;
        public static Color Back, Panel, Text, Muted, Line, Hover, Select, SelectText, NewRow, NewText, Play, Stop, HeadBack, HeadText, HeadLine, Caption, Warm;
        static Color Rgb(int r, int g, int b) { return Color.FromRgb((byte)r, (byte)g, (byte)b); }

        public static void Set(bool dark, Color c)
        {
            Dark = dark; Caption = Rgb(58, 110, 165); for (double t = 0.15; dark && t < 1 && Contrast(Caption, c) < 1.7; t += 0.15) Caption = Mix(Rgb(58, 110, 165), Best(c), t);
            if (!dark)
            {
                Back = Colors.White; Panel = Rgb(240, 240, 240); Text = Colors.Black; Muted = Rgb(109, 109, 109); Line = Rgb(185, 185, 185); Hover = Rgb(205, 225, 245);
                Select = Rgb(0, 120, 215); SelectText = Colors.White; NewRow = Colors.LightYellow; NewText = Colors.Black; Play = Colors.Green; Stop = Colors.Firebrick; Warm = Rgb(170, 90, 0);
                HeadBack = Rgb(222, 232, 243); HeadText = Rgb(20, 45, 80); HeadLine = Rgb(120, 155, 195);
                return;
            }
            Back = c; Text = Best(c); bool white = Text.R > 128;
            Panel = Light(c) < 0.05 ? Mix(c, Colors.White, 0.08) : Mix(c, white ? Colors.Black : Colors.White, 0.12);
            Muted = Read(Mix(Text, c, 0.35), Contrast(Text, Panel) < Contrast(Text, c) ? Panel : c, 4.2); Line = Mix(c, Text, 0.22); Hover = Mix(Panel, Text, 0.2);
            Select = Mix(c, white ? Rgb(0, 110, 215) : Rgb(120, 190, 255), 0.65); SelectText = Best(Select);
            NewRow = Mix(c, Rgb(255, 205, 40), 0.22); NewText = Best(NewRow);
            Play = Read(Rgb(60, 190, 80), Panel, 3); Stop = Read(Rgb(230, 75, 70), Panel, 3); Warm = Read(Rgb(235, 150, 60), c, 4);
            HeadBack = Mix(Panel, Text, 0.12); HeadText = Best(HeadBack); HeadLine = Mix(Panel, Text, 0.45);
        }

        public static Color Parse(string s) { Color c; return s != null && s.Length == 7 && Color.TryParse(s, out c) ? c : Rgb(30, 30, 30); }
        public static Color Mix(Color a, Color b, double t) { return Rgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
        static double Lin(int v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        static double Light(Color c) { return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B); }
        public static double Contrast(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
        public static Color Best(Color c)
        {
            Color soft = Rgb(230, 230, 230), dark = Rgb(20, 20, 20), best = Contrast(soft, c) >= Contrast(dark, c) ? soft : dark;
            return Contrast(best, c) >= 7 ? best : Contrast(Colors.White, c) >= Contrast(Colors.Black, c) ? Colors.White : Colors.Black;
        }
        /// <summary>Синий цвет ссылки, читаемый на этом фоне.</summary>
        public static Color Link(Color on) { return Read(Best(on).R > 128 ? Rgb(110, 180, 255) : Rgb(0, 90, 200), on, 4.5); }
        static Color Read(Color c, Color on, double need)
        {
            Color to = Contrast(Colors.White, on) >= Contrast(Colors.Black, on) ? Colors.White : Colors.Black;
            for (double t = 0; t < 1; t += 0.1) { Color x = Mix(c, to, t); if (Contrast(x, on) >= need) return x; }
            return to;
        }
    }
}
