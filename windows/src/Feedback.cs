// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Обратная связь: ошибка или пожелание. Человек видит всё, что уйдёт, и отправляет сам, кнопкой. Приёмник на сайте: site\feedback.php.
// Без нажатия кнопки программа ничего не отправляет. При сбое открывается то же окно с описанием сбоя.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;
#if !LINUX
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using Microsoft.Win32;
#endif

namespace KdgNetScanner
{
    public static partial class Feedback
    {
#if !LINUX      // для Linux - в его проекте
        /// <summary>Сведения о программе и Windows. Ничего о сети, устройствах и человеке.</summary>
        public static string About(float k)
        {
            string os = "Windows " + Environment.OSVersion.Version;
            try
            {
                using (RegistryKey r = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    if (r != null) { int b; int.TryParse("" + r.GetValue("CurrentBuildNumber"), out b); if (b > 0 && b < 10240) { string cv = "" + r.GetValue("CurrentVersion"); os = "Windows " + (cv == "6.1" ? "7" : cv == "6.2" ? "8" : cv == "6.3" ? "8.1" : cv) + " " + r.GetValue("CSDVersion") + ", сборка " + b; } else os = (b >= 22000 ? "Windows 11 " : "Windows 10 ") + r.GetValue("DisplayVersion") + ", сборка " + b + "." + r.GetValue("UBR"); }
            }
            catch (System.Security.SecurityException) { } catch (UnauthorizedAccessException) { }
            return App.Title + " " + App.Version + (Setup.Here ? ", установлена" : ", без установки") + "\r\n" + os + (Environment.Is64BitOperatingSystem ? ", 64 бита" : ", 32 бита") + ", язык " + System.Globalization.CultureInfo.InstalledUICulture.Name +
                "\r\nМасштаб экрана " + (int)Math.Round(k * 100) + "%, шрифт " + SystemFonts.MessageBoxFont.Name + " " + SystemFonts.MessageBoxFont.SizeInPoints.ToString("0.#") + (SystemFonts.MessageBoxFont.Bold ? ", жирный" : "") + Machine();
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetPhysicallyInstalledSystemMemory(out ulong kb);
        /// <summary>Железо: процессор, плата, память, видеокарта. Только названия моделей, без серийных номеров и имени компьютера.</summary>
        static string Machine()
        {
            var t = new List<string>();
            Func<string, string, string> get = (key, name) => { try { using (RegistryKey r = Registry.LocalMachine.OpenSubKey(key)) return r == null ? "" : ("" + r.GetValue(name)).Trim(); } catch (Exception) { return ""; } };
            string cpu = get(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString");
            if (cpu != "") t.Add("Процессор " + Regex.Replace(cpu, @"\s+", " ") + ", потоков " + Environment.ProcessorCount);
            const string bios = @"HARDWARE\DESCRIPTION\System\BIOS";
            string board = (get(bios, "BaseBoardManufacturer") + " " + get(bios, "BaseBoardProduct")).Trim(), pc = (get(bios, "SystemManufacturer") + " " + get(bios, "SystemProductName")).Trim();
            if (board != "") t.Add("Плата " + board); if (pc != "" && pc != board) t.Add("Компьютер " + pc);
            string fw = get(bios, "BIOSVersion"); if (fw != "") t.Add("BIOS " + fw + " " + get(bios, "BIOSReleaseDate"));
            try { ulong kb; if (GetPhysicallyInstalledSystemMemory(out kb)) t.Add("Память " + Math.Round(kb / 1048576.0, 1) + " ГБ"); } catch (Exception) { }
            try
            {
                var cards = new List<string>();
                using (RegistryKey c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    if (c != null) foreach (string n in c.GetSubKeyNames())
                        {
                            if (n.Length != 4) continue;
                            try { using (RegistryKey r = c.OpenSubKey(n)) { string d = r == null ? "" : ("" + r.GetValue("DriverDesc")).Trim(); if (d != "" && !cards.Contains(d)) cards.Add(d); } } catch (Exception) { }
                        }
                if (cards.Count > 0) t.Add("Видеокарта " + string.Join(", ", cards.Take(3).ToArray()));
            }
            catch (Exception) { }
            return t.Count == 0 ? "" : "\r\n" + string.Join("\r\n", t.ToArray());
        }

#endif
        /// <summary>Имена и названия, которые программа знает: устройства, свои названия, комментарии, сети Wi-Fi, папки. null - прочитать не удалось.</summary>
        public static Func<List<string>> Known;

        const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static string Swap(string s, string what, string to) { return Regex.Replace(s, what, to, Any); }

        /// <summary>Сообщение о сбое без личного. Лучше убрать лишнее, чем пропустить: место сбоя видно и без этого.</summary>
        public static string Clean(string s, IEnumerable<string> known)
        {
            s = Plain(s);
            s = Swap(s, @"\b[a-z][a-z0-9+.-]*://[^\r\n]*", "(ссылка)");
            // Путь в кавычках - до последней такой же кавычки в строке: в именах папок бывают пробелы и апострофы. Без кавычек - до конца строки
            s = Swap(s, @"(['""])(?:[a-z]:[\\/]|\\\\|//)[^\r\n]*\1", "(путь)"); s = Swap(s, @"«(?:[a-z]:[\\/]|\\\\|//)[^\r\n]*»", "(путь)");
            s = Swap(s, @"(?:(?<![a-z])[a-z]:[\\/]|\\\\|//)[^\r\n]*", "(путь)");
            s = Swap(s, @"[\\/]?(?<![\p{L}\p{N}])(?:Users|Documents and Settings|Пользователи)[\\/][^\r\n]*", "(путь)");
            s = Swap(s, @"(?<![\p{L}\p{N}/])/(?:home|root|media|mnt|run|tmp|var|usr|opt|srv|etc)/[^\r\n]*", "(путь)");
            s = Swap(s, @"[^\s""'<>(),;:]+@[^\s""'<>(),;:]+", "(почта)");
            foreach (string w in known.Concat(Self()).Where(w => w != null).Select(w => Plain(w).Trim()).Where(w => w.Length > 1).Distinct().OrderByDescending(w => w.Length).ToList())
                s = Swap(s, @"(?<![\p{L}\p{N}])" + Regex.Escape(w) + @"(?![\p{L}\p{N}])", "(имя)");
            s = Swap(s, @"(?<![0-9a-z:])(?:[0-9a-f]{1,2}([-: .]))(?:[0-9a-f]{1,2}\1){4}[0-9a-f]{1,2}(?![0-9a-z:])", "(MAC)");
            s = Swap(s, @"(?<![0-9a-z:])(?:[0-9a-f]{0,4}:){2,7}(?:\d{1,3}(?:\.\d{1,3}){3}|[0-9a-f]{0,4})(?:%\w+)?(?![0-9a-z:])", "(адрес)");
            s = Swap(s, @"(?<![0-9a-z])(?:[0-9a-f]{4}[-:.][0-9a-f]{4}[-:.][0-9a-f]{4}|[0-9a-f]{6}[-:][0-9a-f]{6}|[0-9a-f]{12})(?![0-9a-z])", "(MAC)");
            s = Swap(s, @"(?<![0-9])\d{1,3}(?:\.\d{1,3}){3}(?![0-9])", "(адрес)");
            // Имена вида nas.firma.local. Названия частей самой программы и .NET не трогаем
            return Regex.Replace(s, @"(?<![\p{L}\p{N}_-])[\p{L}\p{N}_-]+(?:\.[\p{L}\p{N}_-]+)+", m => Regex.IsMatch(m.Value, @"^((System|Microsoft|KdgNetScanner)\.|[\d.]+$)") ? m.Value : "(имя)");
        }
        /// <summary>Одинаковый вид для сравнения: особые пробелы - обычными, буквы вроде "й" - одним знаком.</summary>
        static string Plain(string s)
        {
            s = Regex.Replace(s, @"\p{Zs}", " ");
            try { return s.Normalize(); } catch (ArgumentException) { return s; }
        }
        static IEnumerable<string> Self()
        {
            var l = new List<string> { Environment.MachineName, Environment.UserName, Environment.UserDomainName };
            try { l.Add(System.Net.Dns.GetHostName()); l.Add(System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName); } catch (System.Net.Sockets.SocketException) { } catch (System.Net.NetworkInformation.NetworkInformationException) { }
            return l;
        }

        /// <summary>Что случилось и в каком месте программы. Список вызовов состоит из названий функций, личного в нём нет, поэтому его не меняем.</summary>
        public static string Describe(Exception ex)
        {
            List<string> known = null;
            try { known = Known == null ? new List<string>() : Known(); } catch (Exception) { }      // список как раз менялся в другом потоке
            var t = new List<string>(); int n = 0;
            for (Exception e = ex; e != null && n < 8; e = e.InnerException, n++)
            {
                // Названия устройств прочитать не удалось - значит, и убрать их нельзя: сообщение не берём совсем
                t.Add((n == 0 ? "" : "Причина: ") + e.GetType().FullName + ": " + (known == null ? "(текст убран)" : Clean(e.Message, known)));
                if (e.StackTrace != null) t.Add(Regex.Replace(e.StackTrace, @"\s(in|в|у|в файле) ([A-Za-z]:|\\\\|/)[^\r\n]*", ""));
            }
            return string.Join("\n", t.ToArray());
        }

        public static string Body(string kind, string text, string mail, string info, IEnumerable<KeyValuePair<string, byte[]>> pics)
        {
            return new XElement("feedback", new XAttribute("version", 1), new XAttribute("app", App.Version), new XAttribute("kind", kind),
                new XElement("text", Store.Clean(text.Trim())), new XElement("mail", Store.Clean(mail.Trim())), new XElement("info", Store.Clean(info)),
                pics.Select(p => new XElement("image", new XAttribute("type", p.Key), Convert.ToBase64String(p.Value)))).ToString(SaveOptions.DisableFormatting);
        }

        /// <summary>Пусто - принято. Вызывать не из потока окна.</summary>
        public static string Send(string url, string body)
        {
            if (!Share.Allowed(url)) return "Адрес для сообщений неверный.";
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var q = (HttpWebRequest)WebRequest.Create(url); q.Proxy = WebRequest.GetSystemWebProxy();
                q.Method = "POST"; q.ContentType = "application/xml; charset=utf-8"; q.UserAgent = "KDG"; q.Timeout = 60000; q.ReadWriteTimeout = 120000; q.AllowAutoRedirect = false;
                byte[] b = Encoding.UTF8.GetBytes(body); q.ContentLength = b.Length;
                using (Stream s = q.GetRequestStream()) s.Write(b, 0, b.Length);
                using (var a = (HttpWebResponse)q.GetResponse()) return a.StatusCode == HttpStatusCode.OK && a.Headers["X-KDG"] == "saved" ? "" : "Сайт не подтвердил, что сообщение получено.";
            }
            catch (WebException ex)
            {
                var a = ex.Response as HttpWebResponse; if (a == null) return "Нет связи с сайтом.";
                using (a) return (int)a.StatusCode == 429 ? "Сегодня сайт принял уже слишком много сообщений. Попробуйте завтра." : (int)a.StatusCode == 413 ? "Сообщение слишком большое. Уберите одну из картинок." : "Сайт не принял сообщение (" + (int)a.StatusCode + ").";
            }
            catch (IOException) { return "Связь с сайтом прервалась."; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); return "Нет связи с сайтом."; }      // отправка не должна сама становиться сбоем
        }

#if !LINUX
        static int open; static readonly HashSet<string> told = new HashSet<string>();
        /// <summary>Человек согласился, чтобы отчёты о сбоях уходили сами, без окна. AutoSet - запомнить его выбор.</summary>
        public static bool Auto; public static Action<bool> AutoSet;

        /// <summary>Сбой в программе: предлагаем сообщить. Об одном и том же сбое - один раз за запуск.</summary>
        public static void Crash(Exception ex) { Crash(ex == null ? "Неизвестный сбой" : Describe(ex), false); }
        static void Crash(string s, bool dying)
        {
            lock (told) if (!told.Add(s)) return;
            if (Interlocked.Exchange(ref open, 1) == 1) return;
            // Описание сбоя сначала на диск: если окно сообщения не успеет открыться, его предложим при следующем запуске
            Keep(s);
            if (Auto && App.Feedback != "")
            {
                // Без окна: уходит то же, что человек видел бы в окне сбоя. Не дошло - попробуем при следующем запуске
                var t = new Thread(() =>
                {
                    try { float k; using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f; if (Send(App.Feedback, Body("crash", "", "", About(k) + "\r\n\r\n" + s.Replace("\r\n", "\n").Replace("\n", "\r\n"), new KeyValuePair<string, byte[]>[0])) == "") Keep(null); }
                    catch (Exception) { }
                    finally { Interlocked.Exchange(ref open, 0); }
                }) { IsBackground = true, Name = "crash report" };
                t.Start(); if (dying) t.Join(10000);      // программа сейчас закроется: даём отчёту уйти, но недолго. Не успел - уйдёт при следующем запуске
                return;
            }
            try
            {
                float k; using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
                using (var f = new FeedbackForm(Theme.Base, null, k, s)) f.ShowDialog();
                Keep(null);      // человек окно видел: отправил или решил не отправлять
            }
            finally { Interlocked.Exchange(ref open, 0); }
        }

        /// <summary>Сбой, который человек ещё не видел. Лежит рядом с настройками, в нём только описание сбоя без личного.</summary>
        static string Left { get { return Path.Combine(Place.Dir, "crash.txt"); } }
        static void Keep(string s)
        {
            try { if (s == null) File.Delete(Left); else { Directory.CreateDirectory(Path.GetDirectoryName(Left)); File.WriteAllText(Left, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "\n" + s, Encoding.UTF8); } }
            catch (Exception) { }      // сообщение о сбое не должно само становиться сбоем
        }

        /// <summary>Самое первое в Main: сбой до окна программы тоже оставляет описание.</summary>
        public static void Early()
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { if (Interlocked.CompareExchange(ref watching, 0, 0) == 0) { var x = e.ExceptionObject as Exception; Keep(x == null ? "Неизвестный сбой" : Describe(x)); } };
        }
        static int watching;

        public static void Watch()
        {
            // Режим меняется, только пока у программы нет ни одного окна. Иначе отказ не должен закрывать программу: ловим сбои как получится
            try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); } catch (InvalidOperationException) { }
            Application.ThreadException += (s, e) => Crash(e.Exception);
            // Сбой вне окна: Windows всё равно закроет программу, но сначала человек успевает сообщить
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { var x = e.ExceptionObject as Exception; var t = new Thread(() => Crash(x == null ? "Неизвестный сбой" : Describe(x), true)); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); };
            Interlocked.Exchange(ref watching, 1);
        }

        /// <summary>Прошлый запуск закончился сбоем, о котором человек не узнал: предлагаем сообщить сейчас. Вызывать, когда окно уже на экране.</summary>
        public static void Earlier()
        {
            string s = null;
            try { if (File.Exists(Left)) { s = File.ReadAllText(Left, Encoding.UTF8); File.Delete(Left); } } catch (Exception) { }
            if (string.IsNullOrWhiteSpace(s)) return;
            // Файл мог пролежать в переносной папке и попасть в чужие руки: личное убираем ещё раз, по нынешнему списку названий
            List<string> known = null; try { known = Known == null ? new List<string>() : Known(); } catch (Exception) { }
            int cut = s.IndexOf('\n'); string head = cut > 0 ? s.Substring(0, cut + 1) : "", rest = cut > 0 ? s.Substring(cut + 1) : s;      // первая строка - время сбоя, её не трогаем
            s = head + (known == null ? "(описание убрано: список названий сейчас не прочитать)" : Clean(rest, known));
            int n = s.IndexOf('\n'); string when = n > 0 ? s.Substring(0, n) : ""; DateTime d;
            if (DateTime.TryParseExact(when, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) when = Dates.Full(d); else when = "";      // чужой текст вместо времени не показываем
            Crash("Прошлый запуск программы" + (when == "" ? "" : " (" + when + ")") + " закончился сбоем.\n" + (n > 0 ? s.Substring(n + 1) : s), false);
        }
#endif
    }

#if !LINUX
    /// <summary>Картинка к сообщению. Перерисована заново: скрытых сведений из файла (место съёмки, автор) и посторонних данных в ней не остаётся.</summary>
    public class Pic : IDisposable
    {
        public const int Most = 5, Side = 2560, Heavy = 900 * 1024;
        public Bitmap Image; public byte[] Data; public string Type;

        public Pic(Image from)
        {
            float r = Math.Min(1f, Side / (float)Math.Max(from.Width, from.Height));
            Image = new Bitmap(Math.Max(1, (int)(from.Width * r)), Math.Max(1, (int)(from.Height * r)), PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(Image)) { g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(from, 0, 0, Image.Width, Image.Height); }
            Pack();
        }
        public void Pack()
        {
            using (var m = new MemoryStream()) { Image.Save(m, ImageFormat.Png); Data = m.ToArray(); Type = "png"; }
            if (Data.Length <= Heavy) return;
            ImageCodecInfo jpg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            foreach (long q in new[] { 85L, 70L, 50L, 30L })
                using (var p = new EncoderParameters(1)) using (var m = new MemoryStream())
                {
                    p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q); Image.Save(m, jpg, p); Data = m.ToArray(); Type = "jpg";
                    if (Data.Length <= Heavy) return;
                }
        }
        /// <summary>null, если это не картинка или она слишком большая.</summary>
        public static Pic Load(string file)
        {
            try
            {
                if (new FileInfo(file).Length > 40 * 1024 * 1024) return null;
                using (var m = new MemoryStream(File.ReadAllBytes(file)))
                using (Image i = System.Drawing.Image.FromStream(m, false, false)) return (long)i.Width * i.Height > 80000000 ? null : new Pic(i);
            }
            catch (ArgumentException) { } catch (OutOfMemoryException) { } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (System.Runtime.InteropServices.ExternalException) { }
            return null;
        }
        public void Dispose() { Image.Dispose(); }
    }

    /// <summary>Картинка крупно. Лишнее (имена, адреса) закрашивается мышью.</summary>
    class PicForm : Form
    {
        readonly Pic pic; readonly Bitmap was; Point a, b; bool drag; readonly Panel area = new View { Name = "view", Dock = DockStyle.Fill, Cursor = Cursors.Cross };
        public bool Removed;
        class View : Panel { public View() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); } }

        public PicForm(Font font, float k, Pic p)
        {
            pic = p; was = (Bitmap)p.Image.Clone(); Func<int, int> z = v => (int)(v * k); Rectangle scr = Screen.FromPoint(Cursor.Position).WorkingArea;
            Text = "Картинка к сообщению"; Font = font; ShowIcon = false; ShowInTaskbar = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; MinimumSize = new Size(z(460), z(300));
            ClientSize = new Size(Math.Min(scr.Width * 8 / 10, Math.Max(z(460), p.Image.Width)), Math.Min(scr.Height * 8 / 10, Math.Max(z(260), p.Image.Height + z(84))));
            var top = new Label { Dock = DockStyle.Top, Height = z(40), Padding = new Padding(z(8)), Text = "Чтобы скрыть имена или адреса, выделите их мышью: нажмите в одном углу и протяните до противоположного. Прямоугольник закрасится чёрным." };
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = z(42), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(z(4), z(6), z(4), 0) };
            var ok = new Button { Name = "ok", Text = "Готово", AutoSize = true, DialogResult = DialogResult.OK }; var undo = new Button { Name = "undo", Text = "Убрать закраску", AutoSize = true }; var del = new Button { Name = "del", Text = "Не прикладывать", AutoSize = true };
            undo.Click += delegate { using (Graphics g = Graphics.FromImage(pic.Image)) g.DrawImage(was, 0, 0, was.Width, was.Height); area.Invalidate(); }; del.Click += delegate { Removed = true; DialogResult = DialogResult.Cancel; };
            row.Controls.AddRange(new Control[] { ok, undo, del }); Controls.Add(area); Controls.Add(top); Controls.Add(row); AcceptButton = CancelButton = ok;
            area.Paint += (s, e) => { e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic; e.Graphics.DrawImage(pic.Image, Fit()); if (drag) using (var q = new SolidBrush(Color.FromArgb(150, Color.Black))) e.Graphics.FillRectangle(q, Box(a, b)); };
            area.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { a = b = e.Location; drag = true; } };
            area.MouseMove += (s, e) => { if (drag) { b = e.Location; area.Invalidate(); } };
            area.MouseUp += (s, e) => { if (!drag) return; drag = false; Hide(Box(a, e.Location)); };
            FormClosed += delegate { if (!Removed) pic.Pack(); was.Dispose(); };
            Theme.Apply(this);
        }
        static Rectangle Box(Point p, Point q) { return Rectangle.FromLTRB(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), Math.Max(p.X, q.X), Math.Max(p.Y, q.Y)); }
        RectangleF Fit()
        {
            float r = Math.Min(1f, Math.Min(area.Width / (float)pic.Image.Width, area.Height / (float)pic.Image.Height)), w = pic.Image.Width * r, h = pic.Image.Height * r;
            return new RectangleF((area.Width - w) / 2, (area.Height - h) / 2, w, h);
        }
        void Hide(Rectangle box)
        {
            RectangleF f = Fit(); float r = f.Width / pic.Image.Width; if (box.Width < 3 || box.Height < 3) { area.Invalidate(); return; }
            using (Graphics g = Graphics.FromImage(pic.Image)) g.FillRectangle(Brushes.Black, (box.X - f.X) / r, (box.Y - f.Y) / r, box.Width / r, box.Height / r);
            area.Invalidate();
        }
    }

    public class FeedbackForm : Form
    {
        readonly RadioButton bug = new RadioButton { Name = "bug", Text = "Сообщить об ошибке", AutoSize = true, Checked = true }, wish = new RadioButton { Name = "wish", Text = "Высказать пожелание", AutoSize = true };
        readonly TextBox text = new TextBox { Name = "text", Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, AccessibleName = "Ваше сообщение", MaxLength = 20000 };
        readonly TextBox info = new TextBox { Name = "info", Multiline = true, AcceptsReturn = true, MaxLength = 100000, ScrollBars = ScrollBars.Vertical, AccessibleName = "Сведения о программе" };
        readonly TextBox mail = new TextBox { Name = "mail", MaxLength = 200, AccessibleName = "Ваша почта, если нужен ответ" };
        readonly CheckBox add = new CheckBox { Name = "add", Text = "Приложить сведения о программе. Лишнее здесь можно стереть:", AutoSize = true, Checked = true };
        readonly CheckBox always = new CheckBox { Name = "always", Text = "Дальше отправлять отчёты о сбоях автоматически, без этого окна", AutoSize = true };
        readonly Label ask = new Label { Name = "ask", UseMnemonic = false }, state = new Label { Name = "state", UseMnemonic = false };
        readonly Button send = new Button { Name = "send", Text = "Отправить" }, copy = new Button { Name = "copy", Text = "Скопировать" }, close = new Button { Name = "close", Text = "Закрыть", DialogResult = DialogResult.Cancel };
        readonly Button file = new Button { Name = "file", Text = "Добавить картинку..." }, snap = new Button { Name = "snap", Text = "Снять окно сканера" };
        readonly FlowLayoutPanel row = new FlowLayoutPanel { Name = "pics", WrapContents = false };
        readonly List<Pic> pics = new List<Pic>(); readonly ToolTip tip = new ToolTip { AutoPopDelay = Hold.Long }; readonly string crash; readonly float k; bool busy, sent;

        public FeedbackForm(Font font, Icon icon, float scale, string crashed)
        {
            k = scale; crash = crashed ?? ""; Func<int, int> z = v => (int)(v * k); bool net = App.Feedback != "";
            Font = font; if (icon != null) Icon = icon; else ShowIcon = false;
            Text = crash == "" ? "Обратная связь" : App.Title + ": произошла ошибка";
            FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = crash == "" ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen; MinimizeBox = MaximizeBox = false; ShowInTaskbar = crash != "";
            bug.Location = new Point(z(12), z(10)); wish.Location = new Point(z(220), z(10)); bug.Visible = wish.Visible = crash == "";
            ask.SetBounds(z(12), crash == "" ? z(36) : z(10), z(556), crash == "" ? z(34) : z(60)); text.SetBounds(z(12), z(72), z(556), z(110)); int y = z(190);
            if (net)
            {
                file.SetBounds(z(12), y, z(150), z(27)); snap.SetBounds(z(168), y, z(150), z(27)); snap.Visible = crash == "";
                Controls.Add(new Label { Left = z(crash == "" ? 326 : 170), Top = y + z(6), Width = z(240), Height = z(20), Text = "или вставьте снимок: Ctrl+V" });
                row.SetBounds(z(9), y + z(32), z(562), z(62)); y += z(100); Controls.AddRange(new Control[] { file, snap, row });
            }
            add.Location = new Point(z(12), y); info.SetBounds(z(12), y + z(24), z(556), z(66)); y += z(98);
            if (net) { Controls.Add(new Label { Left = z(12), Top = y + z(4), Width = z(200), Height = z(20), Text = "Ваша почта, если нужен ответ:" }); mail.SetBounds(z(214), y, z(354), z(24)); Controls.Add(mail); y += z(32); }
            // Человек должен понимать, что уходит: построчно на языке программы
            info.Text = string.Join("\r\n", Feedback.About(k).Replace("\r\n", "\n").Split('\n').Select(s => Lang.T(s)).ToArray()) + (crash == "" ? "" : "\r\n\r\n" + crash.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            if (net && crash != "")
            {
                always.Location = new Point(z(12), y); always.Checked = Feedback.Auto; Controls.Add(always); y += z(26);
                tip.SetToolTip(always, Theme.Fold(Lang.T("Будут уходить описание сбоя и сведения о программе и компьютере, без вашего текста и картинок. Включится, когда вы отправите это сообщение. Выключается в меню Справка")));
                FormClosed += delegate { if (always.Checked != Feedback.Auto && (sent || !always.Checked)) { Feedback.Auto = always.Checked; if (Feedback.AutoSet != null) try { Feedback.AutoSet(always.Checked); } catch (Exception) { } } };
            }
            state.SetBounds(z(12), y, z(556), z(38)); y += z(44); int x = z(568);
            foreach (Button b in new[] { close, copy, send }) { int w = z(106); x -= w; b.SetBounds(x, y, w, z(27)); x -= z(6); }
            ClientSize = new Size(z(580), y + z(38)); send.Visible = net;
            Controls.AddRange(new Control[] { bug, wish, ask, text, add, info, state, send, copy, close }); CancelButton = close;
            bug.CheckedChanged += delegate { Prompt(); }; text.TextChanged += delegate { Ready(); }; add.CheckedChanged += delegate { info.Enabled = add.Checked; Ready(); };
            send.Click += delegate { Send(); }; copy.Click += delegate { Copy(); }; file.Click += delegate { Pick(); }; snap.Click += delegate { Snap(); };
            FormClosing += (s, e) => { if (busy) e.Cancel = true; }; Disposed += delegate { tip.Dispose(); foreach (Pic p in pics) p.Dispose(); };
            Prompt(); Ready(); Theme.Apply(this);
            Shown += delegate { text.Focus(); };
        }

        void Prompt()
        {
            ask.Text = crash != "" ? "В программе произошла ошибка, это наша вина. Помогите её исправить: напишите, что вы делали перед этим. Если программа ведёт себя странно, закройте её и откройте снова."
                : bug.Checked ? "Что вы делали, что случилось и что должно было быть?" : "Чего не хватает или что сделать удобнее?";
            state.Text = App.Feedback == "" ? "Программа сама ничего не отправляет." : "Уйдёт только то, что видно в этом окне, и номер версии программы. Только когда вы нажмёте \"Отправить\".";
        }
        void Ready() { copy.Enabled = !busy && (text.Text.Trim() != "" || crash != "" && add.Checked); send.Enabled = !busy && (copy.Enabled || pics.Count > 0); file.Enabled = snap.Enabled = !busy && pics.Count < Pic.Most; }

        void Copy()
        {
            try { Clipboard.SetText(App.Title + " " + App.Version + "\r\n\r\n" + (text.Text.Trim() + (add.Checked ? "\r\n\r\n---\r\n" + info.Text : "")).Trim()); state.Text = "Скопировано."; }
            catch (System.Runtime.InteropServices.ExternalException) { state.Text = "Не скопировалось: буфер обмена занят другой программой. Попробуйте ещё раз."; }
        }

        protected override bool ProcessCmdKey(ref Message m, Keys key)
        {
            if (key == (Keys.Control | Keys.V) && App.Feedback != "" && !busy && Paste()) return true;
            return base.ProcessCmdKey(ref m, key);
        }
        bool Paste()
        {
            try
            {
                if (Clipboard.ContainsText()) return false;
                if (Clipboard.ContainsFileDropList()) { Files(Clipboard.GetFileDropList().Cast<string>()); return true; }
                using (Image i = Clipboard.GetImage()) { if (i == null) return false; Add(new Pic(i)); return true; }
            }
            catch (System.Runtime.InteropServices.ExternalException) { return false; }
        }
        void Pick()
        {
            using (var d = new OpenFileDialog { Filter = Lang.T("Картинки|*.png;*.jpg;*.jpeg;*.bmp;*.gif"), Multiselect = true, Title = Lang.T("Картинки к сообщению") }) if (d.ShowDialog(this) == DialogResult.OK) Files(d.FileNames);
        }
        void Files(IEnumerable<string> names)
        {
            string bad = ""; foreach (string f in names) { if (pics.Count >= Pic.Most) break; Pic p = Pic.Load(f); if (p == null) bad = Path.GetFileName(f); else Add(p); }
            if (bad != "") state.Text = "Это не картинка, или она слишком большая: " + bad;
        }
        /// <summary>Снимок главного окна. Рисует само окно, поэтому чужие окна поверх в него не попадают.</summary>
        void Snap()
        {
            Form f = Owner; if (f == null || f.Width < 1) return;
            using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); Add(new Pic(b)); }
            state.Text = "На снимке видны названия и адреса ваших устройств. Щёлкните по картинке, чтобы закрасить лишнее.";
        }
        void Add(Pic p)
        {
            if (pics.Count >= Pic.Most) { p.Dispose(); state.Text = "Можно приложить не больше пяти картинок."; return; }
            pics.Add(p); var b = new PictureBox { Size = new Size((int)(92 * k), (int)(56 * k)), SizeMode = PictureBoxSizeMode.Zoom, Image = p.Image, BorderStyle = BorderStyle.FixedSingle, Cursor = Cursors.Hand, AccessibleName = "Приложенная картинка" };
            tip.SetToolTip(b, Theme.Fold(Lang.T("Щёлкните, чтобы посмотреть крупно, закрасить лишнее или убрать"))); row.Controls.Add(b); Ready();
            b.Click += delegate
            {
                if (busy) return; bool gone; using (var w = new PicForm(Font, k, p)) { w.ShowDialog(this); gone = w.Removed; }
                if (gone) { pics.Remove(p); row.Controls.Remove(b); b.Dispose(); p.Dispose(); Ready(); } else b.Invalidate();
            };
        }

        /// <summary>Всё, что уйдёт. Ничего, кроме видимого в окне.</summary>
        string Body() { return Feedback.Body(crash != "" ? "crash" : bug.Checked ? "bug" : "wish", text.Text, mail.Text, add.Checked ? info.Text : "", pics.Select(p => new KeyValuePair<string, byte[]>(p.Type, p.Data))); }
        void Send()
        {
            string body = Body(); busy = true; Ready(); close.Enabled = false; state.Text = "Отправляю...";
            new Thread(() =>
            {
                string err = Feedback.Send(App.Feedback, body);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        busy = false; close.Enabled = true; Ready();
                        if (err != "") { state.Text = err + " Текст остался в окне, можно отправить ещё раз."; return; }
                        sent = true; text.Enabled = info.Enabled = mail.Enabled = add.Enabled = file.Enabled = snap.Enabled = bug.Enabled = wish.Enabled = send.Enabled = false; busy = false;
                        state.Text = "Спасибо! Сообщение получено." + (mail.Text.Trim() == "" ? "" : " Если понадобится, мы ответим вам на почту."); close.Focus();
                    }));
                }
                catch (InvalidOperationException) { }
            }) { IsBackground = true, Name = "feedback" }.Start();
        }
    }
#endif
}
