// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
#if LINUX
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Runtime.InteropServices;
#else
using System.Drawing;
using System.Drawing.Text;
#endif

namespace KdgNetScanner
{
    // Только данные видимых столбцов, в порядке строк таблицы.
    internal sealed class NetworkReport
    {
        internal const string Title = "Отчёт PDF", Risk = "Предупреждения безопасности";
        internal readonly string[] Summary, Headers;
        internal readonly int[] Widths;
        internal readonly List<string[]> Rows = new List<string[]>();

        internal NetworkReport(Adapter net, bool compact, int[] columns, List<Device> devices,
            Func<Device, int, string> cell, IEnumerable<Switch> recent, List<Mapping> rules, Shot completed)
        {
            Headers = columns.Select(c => Lang.T(ViewLayout.Names[c])).ToArray();
            Widths = columns.Select(c => c == 0 ? 99 : c == 3 ? 113 : c == 16 || c == 1 || c == 8 ? 140 : c == 5 ? 66 : 96).ToArray();
            foreach (Device d in devices) Rows.Add(columns.Select(c => cell(d, c)).ToArray());
            int issues = Security.All(devices, recent.Where(s => devices.Any(d => d.Ip == s.Ip))).Count(x => x.Important)
                + rules.Count(r => devices.Any(d => d.Ip == r.Ip || net != null && net.HasGateway && net.Gateway == d.Ip));
            Summary = new[] {
                App.Title + "   /   " + Lang.T(Title) + "   -   " + Lang.T(compact ? "Компактный" : "Подробный") + "     " + Dates.Full(DateTime.Now),
                Lang.T("Сеть") + " - " + (net == null ? "?" : NetworkData.Label(net)),
                Lang.T("Устройств") + " " + devices.Count + "      " + Lang.T("Новых") + " " + devices.Count(d => d.IsNew)
                    + "      " + Lang.T("Не в сети") + " " + devices.Count(d => d.Checked && !d.Online) + "      " + Lang.T(Risk) + " " + issues,
                Lang.T(Baseline.Title) + " - " + Reference(net, completed)
            };
        }

        static string Reference(Adapter net, Shot completed)
        {
            if (net == null) return "?";
            try
            {
                Shot shot = Baseline.Load(net);
                if (shot == null) return Lang.T("Нет");
                return Dates.Full(shot.When) + "  " + Baseline.Warning(net, completed);
            }
            catch (Exception e)
            {
                if (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) return Lang.T(Baseline.Broken);
                throw;
            }
        }

        internal void Save(string path)
        {
            var pdf = new ReportPdf();
            pdf.Layout(this);
            pdf.Write(path);
        }
    }

    // PDF 1.4. Type 3 с масками системных глифов. Один знак записываем один раз,
    // текст в потоке состоит только из шестнадцатеричных кодов. ToUnicode нужен для поиска.
    internal sealed partial class ReportPdf
    {
        const int Em = 64, Side = 96, Group = 100;
        sealed class Glyph
        {
            internal string Text, Code;
            internal int Font, Width, Object;
        }
        readonly Dictionary<string, Glyph> chars = new Dictionary<string, Glyph>();
        readonly List<string> objects = new List<string> { "", "" };
        readonly List<int> pages = new List<int>();
        readonly StringBuilder page = new StringBuilder();
        int width, height, y;

        static string Ref(int n) { return n + " 0 R"; }
        int Add(string data) { objects.Add(data); return objects.Count; }
        int Stream(string data)
        {
            return Add("<< /Length " + data.Length + " >>\nstream\n" + data + "\nendstream");
        }

        static int Raster(string text, byte[] mask)
        {
            double advance;
            var pixels = new byte[Side * Side * 4];
#if LINUX
            var value = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Typeface.Default, Em, Brushes.Black);
            advance = value.WidthIncludingTrailingWhitespace;
            using (var bitmap = new RenderTargetBitmap(new PixelSize(Side, Side), new Vector(96, 96)))
            {
                using (var dc = bitmap.CreateDrawingContext())
                {
                    dc.FillRectangle(Brushes.White, new Rect(0, 0, Side, Side));
                    dc.DrawText(value, new Point(6, 70 - value.Baseline));
                }
                var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                try { bitmap.CopyPixels(new PixelRect(0, 0, Side, Side), pin.AddrOfPinnedObject(), pixels.Length, Side * 4); }
                finally { pin.Free(); }
            }
#else
            string face = text[0] >= 0x2e80 && text[0] <= 0x9fff ? (Lang.Code == "tw" ? "Microsoft JhengHei UI" : "Microsoft YaHei UI")
                : text[0] >= 0x2200 && text[0] <= 0x2bff ? "Segoe UI Symbol" : "Segoe UI";
            using (var bitmap = new Bitmap(Side, Side))
            using (var g = Graphics.FromImage(bitmap))
            using (var font = new Font(face, Em, GraphicsUnit.Pixel))
            using (var family = font.FontFamily)
            using (var format = StringFormat.GenericTypographic)
            {
                g.Clear(Color.White);
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                advance = g.MeasureString(text, font, 1000, format).Width;
                int ascent = Em * family.GetCellAscent(font.Style) / family.GetEmHeight(font.Style);
                g.DrawString(text, font, Brushes.Black, 6, 70 - ascent, format);
                var bits = bitmap.LockBits(new Rectangle(0, 0, Side, Side), System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try { System.Runtime.InteropServices.Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length); }
                finally { bitmap.UnlockBits(bits); }
            }
#endif
            for (int i = 0; i < pixels.Length / 4; i++)
                if (pixels[i * 4] < 144) mask[i / 8] |= (byte)(128 >> (i % 8));
            return Math.Max(1, (int)Math.Round(advance));
        }

        Glyph Get(string value)
        {
            Glyph g;
            if (chars.TryGetValue(value, out g)) return g;
            var mask = new byte[Side * Side / 8];
            g = new Glyph { Text = value, Font = chars.Count / Group, Code = (chars.Count % Group + 1).ToString("X2"),
                Width = Raster(value, mask) };
            g.Object = Stream(g.Width + " 0 d0\nq 96 0 0 96 -6 -26 cm\nBI /W 96 /H 96 /IM true /BPC 1 /D [1 0] /F /AHx ID\n"
                + BitConverter.ToString(mask).Replace("-", "") + ">\nEI\nQ");
            chars.Add(value, g);
            return g;
        }

        int Font(List<Glyph> group)
        {
            var cmap = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n"
                + "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /KDG def\n/CMapType 2 def\n"
                + "1 begincodespacerange\n<00> <FF>\nendcodespacerange\n" + group.Count + " beginbfchar\n");
            foreach (var g in group)
                cmap.Append("<" + g.Code + "> <" + BitConverter.ToString(Encoding.BigEndianUnicode.GetBytes(g.Text)).Replace("-", "") + ">\n");
            cmap.Append("endbfchar\nendcmap\nCMapName currentdict /CMap defineresource pop\nend\nend");
            return Add("<< /Type /Font /Subtype /Type3 /FontBBox [-6 -26 90 70] /FontMatrix [0.015625 0 0 0.015625 0 0]"
                + " /CharProcs << " + string.Join(" ", group.Select(g => "/g" + g.Code + " " + Ref(g.Object))) + " >>"
                + " /Encoding << /Type /Encoding /Differences [1 " + string.Join(" ", group.Select(g => "/g" + g.Code)) + "] >>"
                + " /FirstChar 1 /LastChar " + group.Count + " /Widths [" + string.Join(" ", group.Select(g => g.Width)) + "]"
                + " /Resources << >> /ToUnicode " + Ref(Stream(cmap.ToString())) + " >>");
        }

        // Разворот слов на иврите оставляет порядок цифр, IP и латинских имён.
        static void Visual(List<Glyph> line)
        {
            int start = -1, last = -1;
            for (int i = 0; i <= line.Count; i++)
            {
                char c = i == line.Count ? '\0' : line[i].Text[0];
                if (c >= 0x590 && c <= 0x5ff)
                {
                    if (start < 0) start = i;
                    last = i;
                }
                else if (start >= 0 && c != ' ')
                {
                    line.Reverse(start, last - start + 1);
                    start = -1;
                }
            }
        }

        List<List<Glyph>> Wrap(string text, int space, int size, Action<List<Glyph>> order = null)
        {
            var lines = new List<List<Glyph>>();
            var line = new List<Glyph>();
            int used = 0;
            var items = StringInfo.GetTextElementEnumerator(Regex.Replace(Regex.Replace(text ?? "", @"[\u200E\u200F\u202A-\u202E\u2066-\u2069]", ""), @"[\p{Cc}\p{Cf}]", " "));
            while (items.MoveNext())
            {
                var g = Get(items.GetTextElement());
                if (line.Count > 0 && (used + g.Width) * size > space * Em)
                {
                    int split = line.FindLastIndex(x => x.Text == " ") + 1;
                    if (split == 0) split = line.Count;
                    lines.Add(line.GetRange(0, split)); line.RemoveRange(0, split);
                    used = line.Sum(x => x.Width);
                }
                line.Add(g); used += g.Width;
            }
            lines.Add(line);
            foreach (var row in lines) (order ?? Visual)(row);
            return lines;
        }

        void Text(int x, int baseline, int size, List<Glyph> line)
        {
            if (line.Count == 0) return;
            page.Append("BT " + x + " " + baseline + " Td");
            int font = -1;
            foreach (var g in line)
            {
                if (font != g.Font)
                {
                    if (font >= 0) page.Append("> Tj");
                    page.Append(" /F" + g.Font + " " + size + " Tf <");
                    font = g.Font;
                }
                page.Append(g.Code);
            }
            page.Append("> Tj ET\n");
        }

        void Start(NetworkReport report)
        {
            y = height - 33;
            page.Append("0.07 0.19 0.29 rg\n");
            Text(width - 62, y, 10, Wrap("# " + (pages.Count + 1), 60, 10)[0]);
            for (int i = 0; i < report.Summary.Length; i++)
            {
                int size = i == 0 ? 15 : 11;
                foreach (var line in Wrap(report.Summary[i], width - 110, size))
                {
                    Text(24, y, size, line);
                    y -= size + 6;
                }
            }
            var heads = report.Headers.Select((h, i) => Wrap(h, report.Widths[i] - 10, 10)).ToArray();
            Band(report, heads, 0, heads.Max(a => a.Count), true, false);
        }

        void Band(NetworkReport report, List<List<Glyph>>[] cells, int offset, int count, bool header, bool shade)
        {
            int h = count * 14 + 8;
            page.Append((header ? "0.09 0.27 0.39" : shade ? "0.93 0.96 0.98" : "1 1 1")
                + " rg 24 " + (y - h) + " " + (width - 48) + " " + h + " re f\n");
            page.Append(header ? "1 1 1 rg\n" : "0.07 0.13 0.19 rg\n");
            int x = 29;
            for (int c = 0; c < cells.Length; c++)
            {
                for (int j = 0; j < count && offset + j < cells[c].Count; j++)
                    Text(x, y - 15 - j * 14, 10, cells[c][offset + j]);
                x += report.Widths[c];
            }
            y -= h;
        }

        void Finish()
        {
            int contents = Stream(page.ToString());
            pages.Add(Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + width + " " + height + "] /Contents " + Ref(contents) + " >>"));
            page.Clear();
        }

        internal void Layout(NetworkReport report)
        {
            int extra = Math.Max(0, 794 - report.Widths.Sum());
            for (int i = 0; i < report.Widths.Length; i++)
                report.Widths[i] += extra / report.Widths.Length + (i < extra % report.Widths.Length ? 1 : 0);
            width = report.Widths.Sum() + 48;
            height = (int)(width * 0.707);
            Start(report);
            int capacity = (y - 32) / 14;
            for (int i = 0; i < report.Rows.Count; i++)
            {
                var row = report.Rows[i].Select((s, j) => Wrap(s, report.Widths[j] - 10, 10)).ToArray();
                int n = row.Max(c => c.Count);
                for (int first = 0; first < n;)
                {
                    int fit = (y - 32) / 14;
                    if (fit < Math.Min(n - first, capacity))
                    {
                        Finish(); Start(report);
                        fit = (y - 32) / 14;
                    }
                    if (fit < 1) throw new InvalidDataException(Lang.T("Ошибка"));
                    int take = Math.Min(fit, n - first);
                    Band(report, row, first, take, false, i % 2 == 0);
                    first += take;
                }
            }
            Finish();
        }

        internal void Write(string path)
        {
            var fonts = new List<string>();
            foreach (var group in chars.Values.GroupBy(g => g.Font))
                fonts.Add("/F" + group.Key + " " + Ref(Font(group.OrderBy(g => g.Code, StringComparer.Ordinal).ToList())));
            objects[0] = "<< /Type /Catalog /Pages 2 0 R >>";
            objects[1] = "<< /Type /Pages /Kids [" + string.Join(" ", pages.Select(Ref)) + "] /Count " + pages.Count
                + " /Resources << /Font << " + string.Join(" ", fonts) + " >> >> >>";
            WriteFile(path, file =>
            {
                Action<string> put = s => { byte[] bytes = Encoding.ASCII.GetBytes(s); file.Write(bytes, 0, bytes.Length); };
                put("%PDF-1.4\n");
                var offsets = new List<long>();
                foreach (string obj in objects)
                {
                    offsets.Add(file.Position);
                    put(offsets.Count + " 0 obj\n" + obj + "\nendobj\n");
                }
                long xref = file.Position;
                put("xref\n0 " + (objects.Count + 1) + "\n0000000000 65535 f \n");
                foreach (long offset in offsets) put(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
                put("trailer\n<< /Size " + (objects.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            });
        }

        internal static void WriteFile(string path, Action<Stream> write)
        {
            path = Path.GetFullPath(path);
            string part = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
#if LINUX
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            var file = new FileStream(part, options);
#else
            var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
#endif
            try
            {
                using (file) { write(file); file.Flush(true); }
                Place.Swap(part, path);
            }
            catch
            {
                try { File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }
    }
}
