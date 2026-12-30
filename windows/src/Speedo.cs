// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Разница во времени ответов на маленький и большой ping зависит в том числе от обработки ICMP.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KdgNetScanner
{
    /// <summary>Спидометр на кнопке замера: прибор в металлической оправе, шкала цветов скорости, стрелка и красный светодиод, как у базы (Тим 29.12.2026).</summary>
    static class Speedo
    {
        /// <summary>ready - замер возможен, run - идёт, lit - светлая половина мигания, done - измерено. needle - 0..1, слева направо. Рисуем в 8 раз крупнее и уменьшаем, чтобы края были гладкими.</summary>
        public static void Draw(Graphics g, Rectangle p, bool ready, bool run, bool lit, bool done, float needle, Color back)
        {
            if (p.Width < 4) return; int z = p.Width * 8; bool on = run ? lit : done;
            using (var big = new Bitmap(z, z))
            {
                using (Graphics q = Graphics.FromImage(big))
                {
                    q.SmoothingMode = SmoothingMode.AntiAlias; q.ScaleTransform(z / 44f, z / 44f); const float o = 22;      // поле 44 на 44, середина в точке 22, 22
                    Action<float, Color, Color> disk = (r, one, two) => { var b = new RectangleF(o - r, o - r, 2 * r, 2 * r); using (var f = new LinearGradientBrush(RectangleF.Inflate(b, 0.5f, 0.5f), one, two, 60f)) q.FillEllipse(f, b); };
                    disk(21, Color.FromArgb(252, 252, 252), Color.FromArgb(92, 92, 98)); disk(18.4f, Color.FromArgb(58, 60, 64), Color.FromArgb(190, 192, 196));      // оправа и фаска, как у светодиода базы
                    using (var way = new GraphicsPath())
                    {
                        way.AddEllipse(o - 17.2f, o - 17.2f, 34.4f, 34.4f);
                        using (var f = new PathGradientBrush(way) { CenterPoint = new PointF(o, o - 3), CenterColor = on ? Color.FromArgb(40, 150, 255) : Color.White, SurroundColors = new[] { on ? Color.FromArgb(0, 40, 110) : Color.FromArgb(196, 204, 214) } }) q.FillPath(f, way);
                    }
                    Color[] hue = { Color.FromArgb(235, 45, 40), Color.FromArgb(255, 170, 20), Color.FromArgb(40, 190, 80) };      // медленно, средне, быстро - как огоньки скорости
                    for (int i = 0; i < 3; i++) using (var pen = new Pen(hue[i], 4.4f)) q.DrawArc(pen, o - 13.6f, o - 13.6f, 27.2f, 27.2f, 150 + 80 * i + (i > 0 ? 3 : 0), i > 0 ? 77 : 80);
                    double at = (150 + 240 * Math.Max(0, Math.Min(1, needle))) * Math.PI / 180; float x = (float)Math.Cos(at), y = (float)Math.Sin(at); Color arm = on ? Color.White : Color.FromArgb(24, 34, 50);
                    using (var way = new GraphicsPath())
                    {
                        way.AddPolygon(new[] { new PointF(o + x * 13.5f, o + y * 13.5f), new PointF(o - y * 2.5f - x * 3, o + x * 2.5f - y * 3), new PointF(o + y * 2.5f - x * 3, o - x * 2.5f - y * 3) });
                        using (var f = new SolidBrush(arm)) q.FillPath(f, way); using (var pen = new Pen(arm, 1.2f) { LineJoin = LineJoin.Round }) q.DrawPath(pen, way);
                    }
                    disk(4.2f, Theme.Mix(arm, Color.White, 0.45), Theme.Mix(arm, Color.Black, 0.25));      // ось
                    using (var f = new LinearGradientBrush(new RectangleF(o - 13, o - 17, 26, 16.5f), Color.FromArgb(on ? 70 : 110, Color.White), Color.FromArgb(0, Color.White), 90f)) q.FillEllipse(f, o - 13, o - 16.5f, 26, 15);      // блик стекла
                    if (run) Led(q, 33, 11, 10.8f, lit);
                    if (!ready && !run) using (var f = new SolidBrush(Color.FromArgb(120, back))) q.FillEllipse(f, 0, 0, 44, 44);
                }
                GraphicsState was = g.Save(); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(big, p); g.Restore(was);
            }
        }
        /// <summary>Тот же светодиод, что у базы (MainForm.Led), для десяти точек: оправа, красное стекло и один блик. Мелкие детали большого на таком размере сливаются в "!". Погасший не исчезает: стекло темнеет.</summary>
        static void Led(Graphics q, float x, float y, float r, bool on)
        {
            Color c = Color.FromArgb(245, 30, 30); if (Theme.Glow == 2) c = Theme.Mix(c, Color.FromArgb(40, 40, 40), 0.42); if (!on) c = Theme.Mix(c, Color.FromArgb(30, 34, 32), 0.72);
            Action<float, Color, Color> disk = (d, one, two) => { var b = new RectangleF(x - d, y - d, 2 * d, 2 * d); using (var f = new LinearGradientBrush(RectangleF.Inflate(b, 0.5f, 0.5f), one, two, 60f)) q.FillEllipse(f, b); };
            disk(r, Color.FromArgb(250, 250, 250), Color.FromArgb(95, 95, 100)); disk(r * 0.8f, Color.FromArgb(60, 60, 62), Color.FromArgb(150, 150, 155)); float g = r * 0.72f;
            using (var way = new GraphicsPath())
            {
                way.AddEllipse(x - g, y - g, 2 * g, 2 * g);
                using (var f = new PathGradientBrush(way) { CenterPoint = new PointF(x - g * 0.15f, y - g * 0.15f), CenterColor = Theme.Mix(c, Color.FromArgb(255, 150, 130), on ? 0.55 : 0.12), SurroundColors = new[] { Theme.Mix(c, Color.Black, 0.18) } }) q.FillPath(f, way);
            }
            using (var f = new SolidBrush(Color.FromArgb(on ? 235 : 90, Color.White))) q.FillEllipse(f, x - g * 0.62f, y - g * 0.66f, g * 0.62f, g * 0.5f);
        }
    }
}
