// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Флаг Кипра: рисуем сами, потому что эмодзи-флагов в Windows нет. Остров медного цвета и две оливковые ветви на белом, 3:2.
using System;
using System.Linq;
#if !LINUX
using System.Drawing;
using System.Drawing.Drawing2D;
#endif

namespace KdgNetScanner
{
#if !LINUX
    /// <summary>Значок программы во всех размерах: Windows сама берёт нужный, ничего не растягивая.</summary>
    static class Mark
    {
        public static Icon Icon { get { using (System.IO.Stream s = typeof(Mark).Assembly.GetManifestResourceStream("app.ico")) return new Icon(s); } }
    }

#endif
    static class Flag
    {
        // Береговая линия по часовой стрелке от мыса Арнаути: долгота, широта
        internal static readonly double[] Coast = { 32.27, 35.10, 32.42, 35.04, 32.55, 35.17, 32.68, 35.19, 32.85, 35.15, 32.94, 35.22, 32.92, 35.40, 33.10, 35.35, 33.32, 35.34, 33.65, 35.36, 33.95, 35.45, 34.25, 35.55, 34.59, 35.69,
            34.45, 35.57, 34.20, 35.42, 34.00, 35.32, 33.91, 35.25, 33.93, 35.12, 34.00, 35.05, 34.08, 34.96, 33.95, 34.98, 33.75, 34.98, 33.64, 34.92, 33.60, 34.81, 33.33, 34.73, 33.05, 34.67, 33.03, 34.56, 32.93, 34.57, 32.93, 34.64, 32.77, 34.65, 32.63, 34.66, 32.41, 34.75, 32.32, 34.87, 32.27, 35.00 };

#if !LINUX
        public static Bitmap Cyprus(int height)
        {
            int w = height * 3 / 2, h = height;
            var b = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.White);
                bool small = h < 30; double land = small ? 0.56 : 0.60;      // на мелком значке рисунок сжат к середине, чтобы ветви не сливались с рамкой
                double cos = Math.Cos(35.1 * Math.PI / 180), s = w * land / ((34.59 - 32.27) * cos);
                PointF[] p = Enumerable.Range(0, Coast.Length / 2).Select(i => new PointF((float)(w * (1 - land) / 2 + (Coast[i * 2] - 32.27) * cos * s), (float)(h * (small ? 0.13 : 0.06) + (35.69 - Coast[i * 2 + 1]) * s))).ToArray();
                using (var copper = new SolidBrush(Color.FromArgb(213, 120, 0))) g.FillPolygon(copper, p);
                Color olive = Color.FromArgb(78, 91, 49);
                using (var stem = new Pen(olive, Math.Max(1f, h * 0.025f)))
                using (var leaf = new SolidBrush(olive))
                    foreach (int side in new[] { -1, 1 })
                    {
                        // Ветвь идёт дугой от середины внизу к краю
                        Func<double, PointF> at = t => new PointF((float)(w * (0.5 + side * (-0.04 + 0.32 * t))), (float)(h * (small ? 0.80 - 0.17 * t * t : 0.86 - 0.20 * t * t)));
                        g.DrawCurve(stem, new[] { at(0), at(0.35), at(0.7), at(1) });
                        if (small) continue;      // на мелком значке листья сливаются в пятно
                        for (int i = 1; i <= 6; i++)
                            foreach (int up in new[] { -1, 1 })
                            {
                                PointF c = at(i / 6.0);
                                GraphicsState st = g.Save();
                                g.TranslateTransform(c.X, c.Y); g.RotateTransform(side * (up * 42 - 22));
                                float l = h * 0.11f, t = h * 0.04f;
                                g.FillEllipse(leaf, side > 0 ? 0 : -l, -t / 2, l, t);
                                g.Restore(st);
                            }
                    }
                g.SmoothingMode = SmoothingMode.None;
                using (var edge = new Pen(Color.FromArgb(160, 160, 160))) g.DrawRectangle(edge, 0, 0, w - 1, h - 1);
            }
            return b;
        }
#endif
    }
}
