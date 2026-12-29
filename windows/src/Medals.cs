// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Медали за новые устройства в общей базе: сколько нужно для каждой и как они нарисованы.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace KdgNetScanner
{
    public static class Medals
    {
        public static readonly string[] Names = { "Бронзовая", "Серебряная", "Золотая" };
        public static readonly int[] Need = { 1, 10, 50 };
        static readonly Color[] metal = { Color.FromArgb(205, 127, 50), Color.FromArgb(172, 180, 188), Color.FromArgb(232, 180, 30) };

        public static string Text(int i) { return Need[i] + (Need[i] == 1 ? " новое устройство" : " новых устройств"); }

        /// <summary>Медаль на ленте, вписанная в прямоугольник.</summary>
        public static void Draw(Graphics g, Rectangle r, int i)
        {
            SmoothingMode was = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            float d = r.Width * 0.8f, x = r.X + (r.Width - d) / 2, y = r.Bottom - d - 1, mid = r.X + r.Width / 2f, w = r.Width * 0.24f;
            Color c = metal[i], dark = Theme.Mix(c, Color.Black, 0.38), light = Theme.Mix(c, Color.White, 0.45);
            using (var blue = new SolidBrush(Color.FromArgb(54, 96, 146))) g.FillPolygon(blue, new[] { new PointF(mid - w * 1.7f, r.Y), new PointF(mid - w * 0.5f, r.Y), new PointF(mid + w * 0.6f, y + d * 0.3f), new PointF(mid - w * 0.6f, y + d * 0.3f) });
            using (var blue = new SolidBrush(Color.FromArgb(86, 132, 186))) g.FillPolygon(blue, new[] { new PointF(mid + w * 1.7f, r.Y), new PointF(mid + w * 0.5f, r.Y), new PointF(mid - w * 0.6f, y + d * 0.3f), new PointF(mid + w * 0.6f, y + d * 0.3f) });
            using (var b = new SolidBrush(dark)) g.FillEllipse(b, x, y, d, d);
            float e = d * 0.07f; var face = new RectangleF(x + e, y + e, d - 2 * e, d - 2 * e);
            using (var b = new LinearGradientBrush(RectangleF.Inflate(face, 1, 1), light, c, 55f)) g.FillEllipse(b, face);
            float cx = x + d / 2, cy = y + d / 2;
            PointF[] star = Enumerable.Range(0, 10).Select(n => { double a = -Math.PI / 2 + n * Math.PI / 5, q = d * (n % 2 == 0 ? 0.33 : 0.14); return new PointF(cx + (float)(q * Math.Cos(a)), cy + (float)(q * Math.Sin(a))); }).ToArray();
            using (var b = new SolidBrush(dark)) g.FillPolygon(b, star);
            g.SmoothingMode = was;
        }
    }

    /// <summary>Три медали в ряд: за что даётся каждая.</summary>
    class MedalRow : Control
    {
        public MedalRow()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); TabStop = false;
            AccessibleRole = AccessibleRole.StaticText; AccessibleName = Lang.T("Медали:") + " " + string.Join(", ", Enumerable.Range(0, 3).Select(i => Lang.T(Medals.Names[i]) + " - " + Lang.T(Medals.Text(i))).ToArray());
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Theme.Panel); int one = Width / 3, side = Height - 4;
            using (var bold = new Font(Font, FontStyle.Bold))
                for (int i = 0; i < 3; i++)
                {
                    int w = side * 4 / 5, x = i * one, line = Font.Height + 1, y = (Height - 2 * line) / 2 + 2; Medals.Draw(g, new Rectangle(x, 2, w, side), i);
                    TextRenderer.DrawText(g, Lang.T(Medals.Names[i]), bold, new Point(x + w + 4, y), Theme.Text, TextFormatFlags.NoPrefix | Theme.Dir(Lang.T(Medals.Names[i])));
                    TextRenderer.DrawText(g, Lang.T(Medals.Text(i)), Font, new Point(x + w + 4, y + line), Theme.Text, TextFormatFlags.NoPrefix | Theme.Dir(Lang.T(Medals.Text(i))));
                }
        }
    }
}
