// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Малая часть рисования Windows (System.Drawing) поверх Avalonia: ровно то, чем пользуется карта сети.
// Благодаря этому Map.cs общий, и карта на Linux рисуется той же процедурой, что на Windows.
using System.Drawing.Drawing2D;
using System.Globalization;
using A = Avalonia;
using M = Avalonia.Media;

namespace System.Drawing
{
    public enum FontStyle { Regular, Bold }
    public enum GraphicsUnit { World }
    public enum StringTrimming { EllipsisCharacter }
    [Flags] public enum StringFormatFlags { None = 0, NoWrap = 1, DirectionRightToLeft = 2 }
    public enum StringAlignment { Near, Center, Far }
    public class Font
    {
        public readonly double Size; internal readonly M.Typeface Face;
        public Font(string name, float size, FontStyle style, GraphicsUnit unit) { Size = size; Face = new M.Typeface(M.FontFamily.Default, M.FontStyle.Normal, style == FontStyle.Bold ? M.FontWeight.Bold : M.FontWeight.Normal); }
    }
    public class StringFormat : IDisposable
    {
        public static readonly StringFormat GenericTypographic = new StringFormat(); public StringTrimming Trimming; public StringFormatFlags FormatFlags; public StringAlignment Alignment, LineAlignment;
        public StringFormat() { } public void Dispose() { }
        public StringFormat(StringFormat o) { Trimming = o.Trimming; FormatFlags = o.FormatFlags; Alignment = o.Alignment; LineAlignment = o.LineAlignment; }
    }
    public class SolidBrush : IDisposable { internal readonly M.IBrush B; public SolidBrush(Color c) { B = new M.SolidColorBrush(Graphics.C(c)); } public void Dispose() { } }
    public class Pen : IDisposable
    {
        readonly Color c; readonly float w; public float[] DashPattern; public LineJoin LineJoin; public LineCap StartCap, EndCap; public Pen(Color color, float width) { c = color; w = width; }
        internal M.Pen P { get { return new M.Pen(new M.SolidColorBrush(Graphics.C(c)), w, DashPattern == null ? null : new M.DashStyle(Array.ConvertAll(DashPattern, x => (double)x), 0), StartCap == LineCap.Round ? M.PenLineCap.Round : M.PenLineCap.Flat, LineJoin == LineJoin.Round ? M.PenLineJoin.Round : M.PenLineJoin.Miter); } }
        public void Dispose() { }
    }
    public class Bitmap : IDisposable { public Bitmap(int w, int h) { } public void Dispose() { } }
    /// <summary>Картинка (план помещения под картой).</summary>
    public class Image : IDisposable
    {
        internal readonly M.Imaging.Bitmap B; public int Width { get { return B.PixelSize.Width; } } public int Height { get { return B.PixelSize.Height; } }
        Image(M.Imaging.Bitmap b) { B = b; } public void Dispose() { B.Dispose(); }
        /// <summary>null - это не картинка.</summary>
        public static Image FromBytes(byte[] data) { try { using (var s = new IO.MemoryStream(data)) return new Image(new M.Imaging.Bitmap(s)); } catch (Exception) { return null; } }
    }

    public class Graphics : IDisposable
    {
        readonly M.DrawingContext g; public SmoothingMode SmoothingMode; public Text.TextRenderingHint TextRenderingHint;
        public Graphics(M.DrawingContext context) { g = context; }
        /// <summary>Только для измерения текста.</summary>
        public static Graphics FromImage(Bitmap b) { return new Graphics(null); }
        internal static M.Color C(Color c) { return M.Color.FromArgb(c.A, c.R, c.G, c.B); }
        static A.Rect R(RectangleF r) { return new A.Rect(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height)); }
        static M.FormattedText Say(string s, Font f, M.IBrush b, double wide, bool line, bool right = false)
        {
            var t = new M.FormattedText(right ? KdgNetScanner.Words.Turned(s) : s, CultureInfo.CurrentCulture, M.FlowDirection.LeftToRight, f.Face, f.Size, b) { MaxTextWidth = Math.Max(1, wide) }; if (right) t.TextAlignment = M.TextAlignment.Right; if (line) { t.MaxLineCount = 1; t.Trimming = M.TextTrimming.CharacterEllipsis; } return t;
        }
        public SizeF MeasureString(string s, Font f, int wide, StringFormat how = null) { M.FormattedText t = Say(s, f, null, wide, false); return new SizeF((float)t.Width, (float)t.Height); }
        public void DrawString(string s, Font f, SolidBrush b, RectangleF r, StringFormat how = null)
        {
            how = how ?? new StringFormat(); bool right = (how.FormatFlags & StringFormatFlags.DirectionRightToLeft) != 0;
            M.FormattedText t = Say(s, f, b.B, r.Width, (how.FormatFlags & StringFormatFlags.NoWrap) != 0, right); double x = r.X, y = r.Y;
            // Как в Windows: при письме справа налево ближний край - правый. Выравнивание по правому краю делает сам текст в пределах ширины, сдвигаем строку на место
            double free = Math.Max(0, r.Width - t.Width); if (how.Alignment == StringAlignment.Center) x += right ? -free / 2 : free / 2; else if (how.Alignment == StringAlignment.Far) x += right ? -free : free;
            if (how.LineAlignment == StringAlignment.Center) y += (r.Height - t.Height) / 2;
            g.DrawText(t, new A.Point(x, y));
        }
        public void DrawLine(Pen p, float x, float y, float x2, float y2) { g.DrawLine(p.P, new A.Point(x, y), new A.Point(x2, y2)); }
        public void DrawImage(Image i, RectangleF r) { g.DrawImage(i.B, R(r)); }
        public void FillRectangle(SolidBrush b, float x, float y, float w, float h) { g.FillRectangle(b.B, new A.Rect(x, y, Math.Max(0, w), Math.Max(0, h))); }
        public void DrawRectangle(Pen p, float x, float y, float w, float h) { g.DrawRectangle(null, p.P, new A.Rect(x, y, w, h)); }
        public void FillEllipse(SolidBrush b, float x, float y, float w, float h) { g.DrawEllipse(b.B, null, new A.Rect(x, y, w, h)); }
        public void DrawEllipse(Pen p, float x, float y, float w, float h) { g.DrawEllipse(null, p.P, new A.Rect(x, y, w, h)); }
        public void DrawPolygon(Pen p, PointF[] l) { var s = new GraphicsPath(); foreach (PointF q in l) s.To(q.X, q.Y); s.CloseFigure(); DrawPath(p, s); }
        public void DrawArc(Pen p, float x, float y, float w, float h, float from, float sweep) { var s = new GraphicsPath(); s.AddArc(x, y, w, h, from, sweep); DrawPath(p, s); }
        public void FillPath(SolidBrush b, GraphicsPath p) { g.DrawGeometry(b.B, null, p.Shape()); }
        public void DrawPath(Pen n, GraphicsPath p) { g.DrawGeometry(null, n.P, p.Shape()); }
        public void Dispose() { }
    }
}

namespace System.Drawing.Text { public enum TextRenderingHint { AntiAliasGridFit } }

namespace System.Drawing.Drawing2D
{
    public enum SmoothingMode { AntiAlias }
    public enum LineJoin { Miter, Round }
    public enum LineCap { Flat, Round }
    public class GraphicsPath : IDisposable
    {
        readonly Collections.Generic.List<Action<M.StreamGeometryContext>> l = new Collections.Generic.List<Action<M.StreamGeometryContext>>(); bool closed;
        internal void To(double x, double y) { var p = new A.Point(x, y); if (l.Count == 0) l.Add(c => c.BeginFigure(p, true)); else l.Add(c => c.LineTo(p)); }
        public void AddArc(float x, float y, float w, float h, float from, float sweep)
        {
            Func<double, A.Point> at = d => new A.Point(x + w / 2 + w / 2 * Math.Cos(d * Math.PI / 180), y + h / 2 + h / 2 * Math.Sin(d * Math.PI / 180)); A.Point a = at(from), b = at(from + sweep); To(a.X, a.Y);
            l.Add(c => c.ArcTo(b, new A.Size(w / 2, h / 2), 0, sweep > 180, M.SweepDirection.Clockwise));
        }
        public void CloseFigure() { closed = true; }
        internal M.Geometry Shape() { var s = new M.StreamGeometry(); using (M.StreamGeometryContext c = s.Open()) { foreach (var a in l) a(c); c.EndFigure(closed); } return s; }
        public void Dispose() { }
    }
}

namespace KdgNetScanner
{
    /// <summary>Цвета окна для общего кода карты.</summary>
    static class Theme
    {
        static System.Drawing.Color C(M.Color c) { return System.Drawing.Color.FromArgb(c.R, c.G, c.B); }
        static M.Color C(System.Drawing.Color c) { return M.Color.FromRgb(c.R, c.G, c.B); }
        public static bool Dark { get { return Look.Dark; } }
        public static System.Drawing.Color Back { get { return C(Look.Back); } }
        public static System.Drawing.Color Text { get { return C(Look.Text); } }
        public static System.Drawing.Color Muted { get { return C(Look.Muted); } }
        public static System.Drawing.Color Caption { get { return C(Look.Caption); } }
        public static System.Drawing.Color Mix(System.Drawing.Color a, System.Drawing.Color b, double t) { return C(Look.Mix(C(a), C(b), t)); }
        public static double Contrast(System.Drawing.Color a, System.Drawing.Color b) { return Look.Contrast(C(a), C(b)); }
    }
}
