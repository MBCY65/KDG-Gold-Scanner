// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Окно карты сети, печать, сохранение в PDF и PNG. Сама карта рисуется в Map.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Карта на листе: печать, PDF, PNG. Размеры листа в сотых долях дюйма.</summary>
    public static class MapPaper
    {
        const int Margin = 40;
        static bool Big(Size s) { return s.Width + s.Height > 2100; }

        static double Fit(NetMap m, double w, double h) { m.Arrange(w / h); return Math.Min(1.15, Math.Min(w / m.Size.Width, h / m.Size.Height)); }

        /// <summary>Лист, на котором карта выходит крупнее: A4 вдоль или поперёк, а если на A4 мелко и можно - A3.</summary>
        public static Size Choose(NetMap m, bool a3)
        {
            Size best = new Size(); double top = 0;
            foreach (var s in new[] { new Size(1169, 827), new Size(827, 1169), new Size(1654, 1169), new Size(1169, 1654) })
            {
                if (Big(s) && (!a3 || !Big(best) && top * 12.5 * 0.72 >= Least)) break;      // названия на A4 не мельче 6 пунктов
                double z = Fit(m, s.Width - Margin * 2, s.Height - Margin * 2);
                if (z > top * 1.05) { top = z; best = s; }
            }
            return best;
        }

        /// <summary>Высота названия устройства на листе, пунктов.</summary>
        public static double Points(NetMap m, Size s) { return Fit(m, s.Width, s.Height) * 12.5 * 0.72; }
        const double Least = 6;
        static Size Inner(Size paper) { return new Size(paper.Width - 2 * Margin, paper.Height - 2 * Margin); }
        public static List<NetMap> Sheets(NetMap m, Size inner) { return m.Sheets(x => Points(x, inner) >= Least); }

        static void Draw(NetMap m, Graphics g, RectangleF r)
        {
            float z = (float)Fit(m, r.Width, r.Height);      // у каждого листа своя раскладка
            g.TranslateTransform(r.X + (r.Width - m.Size.Width * z) / 2, r.Y); g.ScaleTransform(z, z);
            m.Draw(g, new MapLook(), null);
        }

        static Bitmap Picture(NetMap m, Size paper, int dpi)
        {
            var b = new Bitmap(paper.Width * dpi / 100, paper.Height * dpi / 100, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.White); g.ScaleTransform(dpi / 100f, dpi / 100f); Draw(m, g, new RectangleF(new PointF(Margin, Margin), Inner(paper))); }
            return b;
        }

        public static PrintDocument Document(NetMap m, PrinterSettings to, bool a3)
        {
            var d = new PrintDocument { DocumentName = App.Title + ", карта сети " + NetMap.Titles[(int)m.View], PrintController = new StandardPrintController() };
            if (to != null) d.PrinterSettings = to;
            Size s = Choose(m, a3);
            if (d.PrinterSettings.IsValid) foreach (PaperSize p in d.PrinterSettings.PaperSizes) if (p.Kind == (Big(s) ? PaperKind.A3 : PaperKind.A4)) { d.DefaultPageSettings.PaperSize = p; break; }
            d.DefaultPageSettings.Landscape = s.Width > s.Height; d.DefaultPageSettings.Margins = new Margins(Margin, Margin, Margin, Margin);
            List<NetMap> sheets = null; int at = 0;
            d.BeginPrint += delegate { sheets = null; at = 0; };
            d.PrintPage += (o, e) =>
            {
                if (sheets == null) sheets = Sheets(m, e.MarginBounds.Size);      // лист человек мог выбрать в окне печати другой
                RectangleF r = e.MarginBounds; r.Offset(-e.PageSettings.HardMarginX, -e.PageSettings.HardMarginY);      // у принтера начало отсчёта не край листа, а край области печати
                Draw(sheets[at], e.Graphics, r); e.HasMorePages = ++at < sheets.Count;
            };
            return d;
        }

        public static void Save(NetMap m, string path)
        {
            if (Path.GetExtension(path).ToLowerInvariant() == ".png")
            {   // картинка одна, сколько бы ни было устройств: чем мельче на листе, тем больше точек
                Size s = Choose(m, true); int dpi = (int)Math.Min(400, 200 * Math.Max(1, Least / Points(m, Inner(s))));
                using (Bitmap b = Picture(m, s, dpi)) b.Save(path, ImageFormat.Png); return;
            }
            // PDF через принтер Windows: текст в нём можно искать и увеличивать. Если такого нет или он не справился - своим способом, картинкой
            string tmp = Path.Combine(Path.GetTempPath(), "KDG_map_" + Guid.NewGuid().ToString("N") + ".pdf"); bool ok = false;
            try { ok = ByPrinter(m, tmp); if (ok) File.Copy(tmp, path, true); }
            catch (InvalidPrinterException) { } catch (System.ComponentModel.Win32Exception) { }
            finally { try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            if (!ok) Plain(m, path);
        }
        public static void Plain(NetMap m, string path) { Size s = Choose(m, true); File.WriteAllBytes(path, PdfOf(Sheets(m, Inner(s)), s)); }

        static bool ByPrinter(NetMap m, string tmp)
        {
            string name = PrinterSettings.InstalledPrinters.Cast<string>().FirstOrDefault(x => x.StartsWith("Microsoft Print to PDF", StringComparison.OrdinalIgnoreCase));
            if (name == null) return false;
            using (PrintDocument d = Document(m, new PrinterSettings { PrinterName = name, PrintToFile = true, PrintFileName = tmp }, true)) d.Print();
            // Файл дописывает служба печати, уже после Print()
            for (int i = 0; i < 80; i++)
            {
                try
                {
                    using (var f = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.None))
                        if (f.Length > 100) { var e = new byte[40]; f.Seek(-40, SeekOrigin.End); f.Read(e, 0, 40); if (Encoding.ASCII.GetString(e).Contains("%%EOF")) return true; }
                }
                catch (IOException) { }
                Thread.Sleep(250);
            }
            return false;
        }

        /// <summary>Простейший PDF: на каждой странице одна картинка без потерь.</summary>
        static byte[] PdfOf(List<NetMap> sheets, Size paper)
        {
            string w = (paper.Width * 72 / 100).ToString(), h = (paper.Height * 72 / 100).ToString(), put = "q " + w + " 0 0 " + h + " 0 0 cm /I Do Q";
            var o = new MemoryStream(); var at = new List<long>();
            Action<string> say = s => { byte[] t = Encoding.ASCII.GetBytes(s); o.Write(t, 0, t.Length); };
            Action<string> obj = s => { at.Add(o.Length); say(at.Count + " 0 obj\n" + s); };
            // 1 - каталог, 2 - список страниц, 3 - что рисовать; дальше по два на страницу: страница и картинка
            say("%PDF-1.4\n"); obj("<</Type/Catalog/Pages 2 0 R>>\nendobj\n");
            obj("<</Type/Pages/Kids[" + string.Join(" ", sheets.Select((x, i) => (4 + i * 2) + " 0 R").ToArray()) + "]/Count " + sheets.Count + ">>\nendobj\n");
            obj("<</Length " + put.Length + ">>stream\n" + put + "\nendstream\nendobj\n");
            foreach (NetMap m in sheets)
                using (Bitmap b = Picture(m, paper, 200))
                {
                    byte[] pic = Pack(b);
                    obj("<</Type/Page/Parent 2 0 R/MediaBox[0 0 " + w + " " + h + "]/Resources<</XObject<</I " + (at.Count + 2) + " 0 R>>>>/Contents 3 0 R>>\nendobj\n");
                    obj("<</Type/XObject/Subtype/Image/Width " + b.Width + "/Height " + b.Height + "/ColorSpace/DeviceRGB/BitsPerComponent 8/Filter/FlateDecode/Length " + pic.Length + ">>stream\n"); o.Write(pic, 0, pic.Length); say("\nendstream\nendobj\n");
                }
            long xref = o.Length; say("xref\n0 " + (at.Count + 1) + "\n0000000000 65535 f \n"); foreach (long p in at) say(p.ToString("D10") + " 00000 n \n");
            say("trailer\n<</Size " + (at.Count + 1) + "/Root 1 0 R>>\nstartxref\n" + xref + "\n%%EOF\n");
            return o.ToArray();
        }

        /// <summary>Точки картинки, сжатые как в PDF и PNG (zlib).</summary>
        static byte[] Pack(Bitmap b)
        {
            BitmapData z = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var raw = new byte[b.Width * b.Height * 3]; var row = new byte[z.Stride];
            try
            {
                for (int y = 0, n = 0; y < b.Height; y++)
                {
                    Marshal.Copy(new IntPtr(z.Scan0.ToInt64() + (long)y * z.Stride), row, 0, row.Length);
                    for (int x = 0; x < b.Width * 3; x += 3) { raw[n++] = row[x + 2]; raw[n++] = row[x + 1]; raw[n++] = row[x]; }
                }
            }
            finally { b.UnlockBits(z); }
            var pic = new MemoryStream(); pic.WriteByte(0x78); pic.WriteByte(0x9C);
            using (var q = new DeflateStream(pic, CompressionLevel.Optimal, true)) q.Write(raw, 0, raw.Length);
            uint a1 = 1, a2 = 0; foreach (byte v in raw) { a1 = (a1 + v) % 65521; a2 = (a2 + a1) % 65521; }
            foreach (uint v in new[] { a2 >> 8, a2 & 255, a1 >> 8, a1 & 255 }) pic.WriteByte((byte)v);
            return pic.ToArray();
        }
    }

    /// <summary>Полотно с картой: колесо - прокрутка, Ctrl и колесо - масштаб, пустое место можно тащить мышью. Карточки, рамки (за заголовок) и роутер тоже тащатся: место запоминается.</summary>
    class MapBoard : Panel
    {
        public NetMap Map; public Device Picked; public event Action Edit; public event Action Zoomed; public event Action Placed;
        MapGrip held; Point heldAt; bool moving;      // взятое мышью на карте; moving - уже тянут, а не просто щёлкнули
        public bool Holding { get { return held != null; } }
        float zoom; readonly float k; Point grab, start; bool drag, laying; readonly ToolTip tip = new ToolTip { AutoPopDelay = Hold.Long }; Device over; MapLook look = new MapLook();
        public MapBoard(float scale)
        {
            k = scale; AutoScroll = true; TabStop = true; AccessibleName = "Карта сети";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        /// <summary>0 - по размеру окна.</summary>
        public float Zoom { get { return zoom; } set { zoom = value == 0 ? 0 : Math.Max(0.4f, Math.Min(3, value)); Lay(); } }
        const float Least = 0.85f;
        /// <summary>Мельче 85% читать трудно, тогда лучше прокрутка.</summary>
        public float Now { get { return Map == null || Map.Size.Width < 1 ? 1 : zoom > 0 ? zoom : Math.Max(Least, Math.Min(1.4f, Math.Min((Width - 4) / k / Map.Size.Width, (Height - 4) / k / Map.Size.Height))); } }

        public void Show(NetMap m) { if (held != null) { held = null; moving = false; Capture = false; Cursor = Cursors.Default; } Map = m;      // карту сменили посреди переноса (Ctrl+2): тянутое к новой карте не относится
            look = MapLook.Screen(); BackColor = look.Back; Lay(); }
        void Lay()
        {
            if (Map == null || laying || Width < 50 || Height < 50) return;
            laying = true;
            Map.Arrange(Math.Max(0.6, Width / (double)Height)); if (zoom == 0 && Map.Size.Width * Now * k > Width - 4) Map.Arrange(1, (Width - SystemInformation.VerticalScrollBarWidth - 4) / k / Least); float z = Now * k; AutoScrollMinSize = new Size((int)(Map.Size.Width * z), (int)(Map.Size.Height * z));
            laying = false; Invalidate(); if (Zoomed != null) Zoomed();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Lay(); }

        PointF Origin { get { float z = Now * k; return new PointF(AutoScrollPosition.X + Math.Max(0, (ClientSize.Width - Map.Size.Width * z) / 2), AutoScrollPosition.Y); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor); if (Map == null) return;
            PointF o = Origin; e.Graphics.TranslateTransform(o.X, o.Y); e.Graphics.ScaleTransform(Now * k, Now * k); Map.Draw(e.Graphics, look, Picked);
        }

        PointF On(Point p) { PointF o = Origin; float z = Now * k; return new PointF((p.X - o.X) / z, (p.Y - o.Y) / z); }
        MapItem At(Point p) { return Map == null ? null : Map.Hit(On(p)); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus(); MapItem i = At(e.Location); Picked = i == null ? null : i.D; Invalidate();
            if (e.Button != MouseButtons.Left || Map == null) return;
            held = Map.Grip(On(e.Location)); heldAt = e.Location; moving = false;
            if (held == null) { drag = true; grab = e.Location; start = AutoScrollPosition; Cursor = Cursors.SizeAll; } else Capture = true;
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); drag = false; Cursor = Cursors.Default;
            if (held != null) { MapGrip m = held; bool was = moving; held = null; moving = false; Capture = false; if (was && Map != null) { Map.Keep(m); Lay(); if (Placed != null) Placed(); } return; }
            if (e.Button == MouseButtons.Right && At(e.Location) != null && Edit != null) Edit();
        }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (held != null && !Capture) { held = null; moving = false; Lay(); } }      // мышь увели (Alt+Tab): тянутое возвращается на место
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); drag = false; Cursor = Cursors.Default; if (e.Button == MouseButtons.Left && At(e.Location) != null && Edit != null) Edit(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag) { AutoScrollPosition = new Point(-start.X - e.X + grab.X, -start.Y - e.Y + grab.Y); Invalidate(); return; }
            if (held != null)
            {
                int far = (int)(4 * k); if (!moving && Math.Abs(e.X - heldAt.X) <= far && Math.Abs(e.Y - heldAt.Y) <= far) return;      // дрогнула рука при щелчке - это ещё не перенос
                moving = true; Cursor = Cursors.SizeAll; tip.SetToolTip(this, ""); float z = Now * k; Map.Move(held, (e.X - heldAt.X) / z, (e.Y - heldAt.Y) / z); heldAt = e.Location; Invalidate(); return;
            }
            MapGrip g = Map == null ? null : Map.Grip(On(e.Location)); Cursor = g != null && g.Item == null ? Cursors.SizeAll : Cursors.Default;      // рамку за заголовок и роутер видно, что можно тащить
            MapItem i = At(e.Location); Device d = i == null ? null : i.D; if (d == over) return; over = d;
            tip.SetToolTip(this, d == null ? "" : Theme.Fold(string.Join("\n", new[] { i.Own ? i.Name : Lang.T(i.Name), Lang.T(Kind.Up(d.Firm)), string.Join("\n", i.All.Select(y => y.IpText + "  " + Macs.Show(y.Mac)).ToArray()), d.HostName, Lang.T(d.Vendor), i.Place == "" ? "" : Lang.F("Место: {0}", i.Place), d.Comment }.Where(x => x != "").Distinct().ToArray())));
        }
        protected override void OnMouseWheel(MouseEventArgs e) { if (held != null) return; if ((ModifierKeys & Keys.Control) != 0) Zoom = Now * (e.Delta > 0 ? 1.15f : 1 / 1.15f); else { base.OnMouseWheel(e); Invalidate(); } }
        protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
        protected override void Dispose(bool all) { if (all) tip.Dispose(); base.Dispose(all); }
    }

    /// <summary>Окно "Карта сети".</summary>
    class MapForm : Form
    {
        readonly Func<List<Device>> devices; readonly Func<Adapter> net; readonly Func<string> busy; readonly Action<Form, Device> edit; readonly Func<List<Switch>> switches; readonly Func<List<Device>> known; readonly Func<Form, bool> ask; readonly MapBoard board;
        readonly TabBar tabs = new TabBar("Общая", "Проводная", "Wi-Fi", "По портам свича") { Dock = DockStyle.Top, Name = "views" };
        readonly ComboBox how = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Name = "how", AccessibleName = "Собрать устройства" };
        readonly ComboBox which = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Name = "which", AccessibleName = "Свич", Visible = false }; int was;
        readonly CheckBox off = new CheckBox { Text = "И те, что не в сети", AutoSize = true, Name = "off" };
        readonly Button plan = new Button { Text = "План помещения...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Name = "plan" };
        readonly Button reset = new Button { Text = "Вернуть раскладку программы", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Name = "reset" }; readonly ToolTip tip = new ToolTip { AutoPopDelay = Hold.Long };      // кнопка всегда доступна: на выключенной подсказка не видна, а из неё человек узнаёт, что значки можно тащить
        readonly Label zoomed = new Label { AutoSize = true }; readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 1500 }; string last = "";

        public MapForm(Font font, Icon icon, float k, Func<List<Device>> all, Func<Adapter> adapter, Func<string> scanning, Action<Form, Device> change, Func<List<Switch>> read = null, Func<List<Device>> memory = null, Func<Form, bool> connect = null)
        {
            devices = all; net = adapter; busy = scanning; edit = change; switches = read ?? (() => new List<Switch>()); known = memory ?? all; ask = connect; board = new MapBoard(k) { Dock = DockStyle.Fill, Name = "board" };
            Func<int, int> z = v => (int)(v * k);
            Text = "Карта сети"; Font = font; Icon = icon; StartPosition = FormStartPosition.CenterParent; MinimizeBox = false; ShowInTaskbar = false; KeyPreview = true;
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea; ClientSize = new Size(Math.Min(z(1180), wa.Width - z(60)), Math.Min(z(760), wa.Height - z(80))); MinimumSize = new Size(Math.Min(z(640), wa.Width), Math.Min(z(400), wa.Height));
            tabs.Height = z(28); tabs.Paints(0, 1, 2, 5);
            var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(z(6), z(5), z(6), z(3)), BackColor = SystemColors.MenuBar };
            how.Items.AddRange(new object[] { "По видам устройств", "По местам" }); how.SelectedIndex = 0; how.Width = which.Width = z(160);
            Func<string, EventHandler, Button> b = (t, h) => { var x = new Button { Text = t, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink }; x.Click += h; return x; };
            Func<Control, int, Control> down = (c, v) => { c.Margin = new Padding(z(6), z(v), z(6), 0); return c; };
            Button less = b("-", delegate { board.Zoom = board.Now / 1.2f; }), more = b("+", delegate { board.Zoom = board.Now * 1.2f; }); less.AccessibleName = "Мельче"; more.AccessibleName = "Крупнее";
            row.Controls.AddRange(new Control[] { down(how, 4), down(which, 4), down(off, 6), b("Название и место...", delegate { Change(); }), b("Свич...", delegate { if (ask != null) { ask(this); Fresh(); } }), b("Сохранить в PDF...", delegate { SaveMap(); }), b("Печать...", delegate { PrintMap(); }), less, more, b("По окну", delegate { board.Zoom = 0; }), plan, reset, down(zoomed, 8) });
            Controls.Add(board); Controls.Add(row); Controls.Add(tabs);
            int placed = all().Count(d => d.Online && d.Place != ""); if (placed * 2 > all().Count(d => d.Online)) how.SelectedIndex = 1;
            tabs.Changed += delegate { Turn(); }; which.SelectedIndexChanged += delegate { Fresh(); }; how.SelectedIndexChanged += delegate { Fresh(); }; off.CheckedChanged += delegate { Fresh(); };
            board.Edit += Change; board.Zoomed += delegate { zoomed.Text = (int)Math.Round(board.Now * 100) + "%"; };
            var pm = new ContextMenuStrip(); ToolStripItem pick = pm.Items.Add("Выбрать картинку...", null, delegate { Pick(); }), big = pm.Items.Add("Крупнее", null, delegate { Grow(1.2f); }), small = pm.Items.Add("Мельче", null, delegate { Grow(1 / 1.2f); }), drop = pm.Items.Add("Убрать план", null, delegate { if (board.Map != null) board.Map.SetPlan(""); Fresh(); });
            pm.Opening += delegate { bool on = board.Map != null && board.Map.HasPlan; big.Enabled = small.Enabled = drop.Enabled = on; pick.Enabled = board.Map != null; Theme.Apply(pm); };
            plan.Click += delegate { pm.Show(plan, new Point(0, plan.Height)); };
            tip.SetToolTip(plan, Lang.T("Положить под карту план помещения (картинку или скан) и расставить значки по нему мышью. План свой у каждого вида карты."));
            reset.Click += delegate { if (board.Map != null) board.Map.Forget(); Fresh(); }; tip.SetToolTip(reset, Lang.T("Значки, рамки (за заголовок) и роутер можно перетаскивать мышью, место запоминается для каждого вида карты. Эта кнопка возвращает раскладку программы."));
            Theme.Apply(this);
            Fresh();
            tick.Tick += delegate { if (Sign() != last && !board.Holding) Fresh(); }; tick.Start();      // сканирование идёт - карта пополняется сама
        }

        /// <summary>Открыть сразу на вкладке "По портам свича" (меню "Сканирование").</summary>
        public bool OpenPorts;
        protected override void OnShown(EventArgs e) { base.OnShown(e); if (OpenPorts) tabs.Current = (int)MapView.Ports; }

        /// <summary>Порты известны только после чтения свича: без этого сразу предлагаем подключиться.</summary>
        void Turn()
        {
            if (tabs.Current == (int)MapView.Ports && switches().Count == 0 && !(ask != null && ask(this))) { tabs.Current = was; return; }
            was = tabs.Current; Fresh();
        }

        NetMap Make(MapView v) { if (v == MapView.Ports) { List<Switch> l = switches(); NetMap q = NetMap.Build(devices(), known(), l[Math.Max(0, Math.Min(l.Count - 1, which.SelectedIndex))]); q.Busy = busy(); return q; } NetMap m = NetMap.Build(devices(), v, how.SelectedIndex == 1, off.Checked, net()); m.Busy = busy(); return m; }
        string Sign() { return busy() + string.Join("|", devices().Where(d => d.Online || d.Checked).Select(d => d.IpText + d.Online + d.Guess + d.Firm + d.CustomName + d.Place + d.HostName).ToArray()) + string.Join("|", switches().Select(s => s.Ip + s.When.ToString("s")).ToArray()); }
        void Fresh()
        {
            last = Sign(); NetMap m = null; List<Switch> sw = switches(); bool ports = tabs.Current == (int)MapView.Ports;
            if (sw.Count == 0 && ports) { tabs.Current = 0; return; }
            if (which.Items.Count != sw.Count) { which.Items.Clear(); foreach (Switch s in sw) which.Items.Add(SwitchPorts.Title(s)); if (sw.Count > 0) { which.SelectedIndex = 0; } }
            how.Visible = off.Visible = !ports; which.Visible = ports && sw.Count > 1;
            for (int i = 0; i < 4; i++) { if (i == (int)MapView.Ports && sw.Count == 0) { tabs.Count(i, -1); continue; } NetMap x = Make((MapView)i); tabs.Count(i, x.Total); if (i == tabs.Current) m = x; }
            board.Show(m);
        }
        void Pick()
        {
            if (board.Map == null) return;
            using (var d = new OpenFileDialog { Title = Lang.T("План помещения"), Filter = Lang.T("Картинки") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif", RestoreDirectory = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return; string name, err = MapPlaces.Take(d.FileName, out name);
                if (err != "") { Theme.Say(this, Lang.T("Картинка не подошла:") + "\n" + Lang.T(err), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                board.Map.SetPlan(name); Fresh();
            }
        }
        void Grow(float by) { if (board.Map == null) return; board.Map.Scale(by); Fresh(); }
        void Change()
        {
            if (board.Picked == null) { Theme.Say(this, "Сначала щёлкните на карте по устройству.\n\nМожно подписать, где оно стоит: \"2-й этаж\", \"гостиная\", \"бойлерная\".", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            edit(this, board.Picked); Fresh();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            switch (key)
            {
                case Keys.Escape: Close(); return true;
                case Keys.F2: Change(); return true;
                case Keys.Control | Keys.P: PrintMap(); return true;
                case Keys.Control | Keys.S: SaveMap(); return true;
                case Keys.Control | Keys.D1: case Keys.Control | Keys.D2: case Keys.Control | Keys.D3: case Keys.Control | Keys.D4: tabs.Current = (key & Keys.KeyCode) - Keys.D1; return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        void SaveMap()
        {
            var v = (MapView)tabs.Current;
            using (var dlg = new SaveFileDialog { Filter = Lang.T("Документ PDF (*.pdf)|*.pdf|Картинка PNG (*.png)|*.png"), DefaultExt = "pdf", FileName = Lang.T("Карта сети " + NetMap.Titles[(int)v] + " " + Dates.File(DateTime.Now) + ".pdf") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string path = dlg.FileName; Cursor.Current = Cursors.WaitCursor;
                try { MapPaper.Save(Make(v), path); }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ExternalException)) throw;
                    Theme.Say(this, "Не сохранилось:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return;
                }
                if (Theme.Say(this, "Сохранено:\n" + path + "\n\nОткрыть?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
                try { using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { } }
                catch (System.ComponentModel.Win32Exception ex) { Theme.Say(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        void PrintMap()
        {
            try
            {
                using (PrintDocument d = MapPaper.Document(Make((MapView)tabs.Current), null, false))
                using (var dlg = new PrintDialog { Document = d, UseEXDialog = true })
                    if (dlg.ShowDialog(this) == DialogResult.OK) d.Print();
            }
            catch (InvalidPrinterException ex) { Theme.Say(this, "Принтер не найден или не отвечает.\n" + ex.Message + "\n\nКарту можно сохранить в PDF.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            catch (System.ComponentModel.Win32Exception ex) { Theme.Say(this, "Не напечаталось:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        protected override void OnFormClosed(FormClosedEventArgs e) { tick.Dispose(); tip.Dispose(); base.OnFormClosed(e); }
    }
}
