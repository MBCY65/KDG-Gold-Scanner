// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Флаг Кипра рядом со ссылкой на сайт. Тот же рисунок, что в заголовке окна Windows (Flag.cs); заголовок в Linux рисует сама система.
using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace KdgNetScanner
{
    /// <summary>Кнопка, а не картинка: доступна с клавиатуры, как соседняя ссылка.</summary>
    class FlagButton : Button
    {
        public const string Tip = "О компании KDG Gold"; public const double Room = 43;      // место в строке меню вместе с полями
        protected override Type StyleKeyOverride { get { return typeof(Button); } }

        public FlagButton()
        {
            Content = new Picture { Width = 27, Height = 18 }; Padding = new Thickness(4, 2); Margin = new Thickness(0, 0, 6, 0);
            Background = Brushes.Transparent; VerticalAlignment = VerticalAlignment.Center; Cursor = new Cursor(StandardCursorType.Hand); FlowDirection = FlowDirection.LeftToRight;
            ToolTip.SetTip(this, Lang.T(Tip)); AutomationProperties.SetName(this, Lang.T(Tip));
        }

        class Picture : Control
        {
            public override void Render(DrawingContext g)
            {
                double w = Bounds.Width, h = Bounds.Height, cos = Math.Cos(35.1 * Math.PI / 180), s = w * 0.56 / ((34.59 - 32.27) * cos); double[] c = Flag.Coast;
                g.FillRectangle(Brushes.White, new Rect(0, 0, w, h));
                var land = new StreamGeometry();
                using (StreamGeometryContext to = land.Open())
                {
                    for (int i = 0; i < c.Length; i += 2)
                    {
                        var p = new Point(w * 0.22 + (c[i] - 32.27) * cos * s, h * 0.13 + (35.69 - c[i + 1]) * s);
                        if (i == 0) to.BeginFigure(p, true); else to.LineTo(p);
                    }
                    to.EndFigure(true);
                }
                g.DrawGeometry(new SolidColorBrush(Color.FromRgb(213, 120, 0)), null, land);
                var olive = new Pen(new SolidColorBrush(Color.FromRgb(78, 91, 49)), 1);
                foreach (int side in new[] { -1, 1 })
                {
                    var stem = new StreamGeometry();
                    using (StreamGeometryContext to = stem.Open())
                    {
                        for (int i = 0; i <= 8; i++)
                        {
                            double t = i / 8.0; var p = new Point(w * (0.5 + side * (-0.04 + 0.32 * t)), h * (0.80 - 0.17 * t * t));
                            if (i == 0) to.BeginFigure(p, false); else to.LineTo(p);
                        }
                        to.EndFigure(false);
                    }
                    g.DrawGeometry(null, olive, stem);
                }
                g.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(160, 160, 160)), 1), new Rect(0.5, 0.5, w - 1, h - 1));
            }
        }
    }
}
