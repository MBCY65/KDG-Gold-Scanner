// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Текст с фотографии читает сама Windows (10 и новее), без интернета. Снимок живёт только в памяти: ни копий, ни временных файлов
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace KdgNetScanner
{
    public class PhotoLine { public string Text = ""; public RectangleF Box; }
    /// <summary>Прочитанный снимок: как повернуть, чтобы текст стоял прямо, и что нашлось.</summary>
    public class PhotoText { public int Turn; public List<PhotoLine> Lines = new List<PhotoLine>(); public PhotoFound Found = new PhotoFound(); }

    public static class PhotoRead
    {
        const int Side = 2600;
        static readonly RotateFlipType[] Exif = { RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX, RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
        /// <summary>Снимок в памяти, повёрнутый как в телефоне. null - не картинка, слишком большая или файл занят.</summary>
        public static Bitmap Open(string file)
        {
            try
            {
                if (new FileInfo(file).Length > 60 * 1024 * 1024) return null;
                byte[] raw = File.ReadAllBytes(file);
                try
                {
                    using (var m = new MemoryStream(raw)) using (Image i = Image.FromStream(m, false, false))
                    {
                        if ((long)i.Width * i.Height > 120000000) return null;
                        int o = i.PropertyIdList.Contains(0x112) ? i.GetPropertyItem(0x112).Value[0] : 1;
                        Bitmap b = Copy(i, new Rectangle(0, 0, i.Width, i.Height)); try { if (o > 1 && o < 9) b.RotateFlip(Exif[o]); } catch (Exception) { b.Dispose(); throw; } return b;
                    }
                }
                catch (ArgumentException) { return Heic(raw); }      // снимок iPhone (HEIC): открывает Windows, если в ней есть нужный кодек
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (OutOfMemoryException) { } catch (System.Runtime.InteropServices.ExternalException) { }
            return null;
        }
        /// <summary>Часть снимка, не больше side точек по длинной стороне.</summary>
        public static Bitmap Copy(Image from, Rectangle part, int side = Side)
        {
            float r = Math.Min(1f, side / (float)Math.Max(part.Width, part.Height));
            var b = new Bitmap(Math.Max(1, (int)(part.Width * r)), Math.Max(1, (int)(part.Height * r)), PixelFormat.Format32bppRgb);
            try { using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(from, new Rectangle(0, 0, b.Width, b.Height), part, GraphicsUnit.Pixel); } }
            catch (Exception) { b.Dispose(); throw; }
            return b;
        }
        public static Bitmap Turned(Bitmap b, int turn)
        {
            var c = (Bitmap)b.Clone();
            try { c.RotateFlip(turn == 90 ? RotateFlipType.Rotate90FlipNone : turn == 180 ? RotateFlipType.Rotate180FlipNone : turn == 270 ? RotateFlipType.Rotate270FlipNone : RotateFlipType.RotateNoneFlipNone); } catch (Exception) { c.Dispose(); throw; }
            return c;
        }
        /// <summary>Снимок в памяти сжатым, чтобы двадцать снимков не заняли сотни мегабайт. На диск не пишется.</summary>
        public static byte[] Pack(Bitmap b)
        {
            ImageCodecInfo jpg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using (var p = new EncoderParameters(1)) using (var m = new MemoryStream()) { p.Param[0] = new EncoderParameter(Encoder.Quality, 92L); b.Save(m, jpg, p); return m.ToArray(); }
        }
        public static Bitmap Unpack(byte[] d) { using (var m = new MemoryStream(d)) using (Image i = Image.FromStream(m)) return Copy(i, new Rectangle(0, 0, i.Width, i.Height)); }

        static bool Known10 { get { return File.Exists(Path.Combine(Environment.SystemDirectory, "Windows.Media.Ocr.dll")); } }
        static int can = -1;
        /// <summary>Умеет ли эта Windows читать текст с картинки. На Windows 7 - нет: классы ниже там не загружаются вовсе.</summary>
        public static bool Can
        {
            get { if (can < 0) { can = 0; if (Known10) try { can = Engine() ? 1 : 0; } catch (Exception ex) { if (Fatal(ex)) throw; } } return can == 1; }
        }
        static bool Fatal(Exception ex) { return ex is OutOfMemoryException || ex is ThreadAbortException; }

        /// <summary>Прочитать снимок, пробуя четыре поворота. Вызывать не из окна: до нескольких секунд. Снимок не меняет.</summary>
        public static PhotoText Read(Bitmap b, string brand, List<string[]> known, Func<bool> stop)
        {
            var best = new PhotoText(); int most = -1; if (!Can) return best;
            foreach (float size in new[] { 1f, 0.5f })      // мелкий и смазанный текст Windows иногда читает только на уменьшенном снимке
            foreach (int turn in new[] { 0, 90, 270, 180 })
            {
                if (stop() || size < 1 && (best.Found.Score > 0 || Math.Max(b.Width, b.Height) < 900)) return best;
                List<PhotoLine> l; using (Bitmap c = size < 1 ? new Bitmap(b, (int)(b.Width * size), (int)(b.Height * size)) : (Bitmap)b.Clone()) using (Bitmap t = Turned(c, turn)) try { l = Lines(t); } catch (Exception ex) { if (Fatal(ex)) throw; continue; }
                PhotoFound f = Photo.Pick(l.Select(x => x.Text).ToList(), brand, known);
                int letters = l.Sum(x => x.Text.Count(char.IsLetterOrDigit)), mark = f.Score * 10000 + (f.Brand != "" ? 2000 : 0) + Math.Min(letters, 1900);
                if (mark > most) { most = mark; foreach (PhotoLine q in l) q.Box = new RectangleF(q.Box.X / size, q.Box.Y / size, q.Box.Width / size, q.Box.Height / size); best = new PhotoText { Turn = turn, Lines = l, Found = f }; }
                if (f.Score == 3) break;
            }
            return best;
        }

        // ---------- только Windows 10 и новее ----------
        static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            for (int i = 0; op.Status == Windows.Foundation.AsyncStatus.Started; i++) { if (i > 3000) { op.Cancel(); throw new TimeoutException(); } Thread.Sleep(10); }
            return op.GetResults();
        }
        static Windows.Media.Ocr.OcrEngine Make()
        {
            var l = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages; Windows.Globalization.Language en = null;
            for (int i = 0; i < l.Count; i++) if (l[i].LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase)) { en = l[i]; break; }      // на наклейках латиница
            return en != null ? Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(en) : Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        }
        [MethodImpl(MethodImplOptions.NoInlining)] static bool Engine() { return Make() != null; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<PhotoLine> Lines(Bitmap b)
        {
            var a = new byte[b.Width * b.Height * 4]; BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try { for (int y = 0; y < b.Height; y++) System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(d.Scan0, y * d.Stride), a, y * b.Width * 4, b.Width * 4); } finally { b.UnlockBits(d); }
            for (int i = 3; i < a.Length; i += 4) a[i] = 255;
            var res = new List<PhotoLine>();
            using (var w = new Windows.Storage.Streams.DataWriter())
            {
                w.WriteBytes(a);
                using (var s = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(w.DetachBuffer(), Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, b.Width, b.Height, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied))
                {
                    Windows.Media.Ocr.OcrResult r = Wait(Make().RecognizeAsync(s)); double turn = (r.TextAngle ?? 0) * Math.PI / 180; float cx = b.Width / 2f, cy = b.Height / 2f;
                    foreach (Windows.Media.Ocr.OcrLine l in r.Lines)
                    {
                        RectangleF box = RectangleF.Empty;
                        foreach (Windows.Media.Ocr.OcrWord x in l.Words) { var q = new RectangleF((float)x.BoundingRect.X, (float)x.BoundingRect.Y, (float)x.BoundingRect.Width, (float)x.BoundingRect.Height); box = box.IsEmpty ? q : RectangleF.Union(box, q); }
                        // рамки слов даны в выпрямленном снимке: возвращаем углы на место
                        var p = new[] { new PointF(box.Left, box.Top), new PointF(box.Right, box.Top), new PointF(box.Left, box.Bottom), new PointF(box.Right, box.Bottom) }
                            .Select(z => new PointF((float)(cx + (z.X - cx) * Math.Cos(turn) - (z.Y - cy) * Math.Sin(turn)), (float)(cy + (z.X - cx) * Math.Sin(turn) + (z.Y - cy) * Math.Cos(turn)))).ToArray();
                        res.Add(new PhotoLine { Text = l.Text, Box = RectangleF.FromLTRB(p.Min(z => z.X), p.Min(z => z.Y), p.Max(z => z.X), p.Max(z => z.Y)) });
                    }
                }
            }
            return res;
        }

        static Bitmap Heic(byte[] raw)
        {
            if (!Known10) return null;
            try { return Decode(raw); } catch (Exception ex) { if (Fatal(ex)) throw; return null; }
        }
        /// <summary>Уменьшаем при самом открытии: снимок в 48 мегапикселей целиком занял бы сотни мегабайт.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        static Windows.Graphics.Imaging.BitmapTransform Smaller(uint w, uint h)
        {
            var t = new Windows.Graphics.Imaging.BitmapTransform(); double r = Math.Min(1.0, Side / (double)Math.Max(w, h)); if (r < 1) { t.ScaledWidth = (uint)(w * r); t.ScaledHeight = (uint)(h * r); t.InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant; } return t;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static Bitmap Decode(byte[] raw)
        {
            using (var m = new Windows.Storage.Streams.InMemoryRandomAccessStream()) using (var w = new Windows.Storage.Streams.DataWriter(m))
            {
                w.WriteBytes(raw); var st = w.StoreAsync(); for (int i = 0; st.Status == Windows.Foundation.AsyncStatus.Started; i++) { if (i > 3000) { st.Cancel(); return null; } Thread.Sleep(10); } st.GetResults(); m.Seek(0);
                var dec = Wait(Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(m)); if ((long)dec.PixelWidth * dec.PixelHeight > 120000000) return null;
                using (var s = Wait(dec.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, Smaller(dec.PixelWidth, dec.PixelHeight), Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation, Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage)))
                {
                    var buf = new Windows.Storage.Streams.Buffer((uint)(s.PixelWidth * s.PixelHeight * 4)); s.CopyToBuffer(buf); var a = new byte[buf.Length]; using (var from = Windows.Storage.Streams.DataReader.FromBuffer(buf)) from.ReadBytes(a);
                    using (var b = new Bitmap(s.PixelWidth, s.PixelHeight, PixelFormat.Format32bppRgb))
                    {
                        BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                        try { for (int y = 0; y < b.Height; y++) System.Runtime.InteropServices.Marshal.Copy(a, y * b.Width * 4, IntPtr.Add(d.Scan0, y * d.Stride), b.Width * 4); } finally { b.UnlockBits(d); }
                        return Copy(b, new Rectangle(0, 0, b.Width, b.Height));
                    }
                }
            }
        }
    }
}
