// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Главное окно: обычное окно Windows (не поверх всех), таблица устройств, меню.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]      // библиотеки Windows берём только из её папки
[assembly: AssemblyTitle("KDG Gold Scanner")]
[assembly: AssemblyProduct("KDG Gold Scanner")]
[assembly: AssemblyCompany("KDG")]
[assembly: AssemblyVersion(KdgNetScanner.App.Version + ".0")]
[assembly: AssemblyFileVersion(KdgNetScanner.App.Version + ".0")]

namespace KdgNetScanner
{
    class DeviceList : ListView
    {
        public DeviceList()
        {
            DoubleBuffered = true; View = View.Details; FullRowSelect = true; VirtualMode = true;
            HideSelection = false; GridLines = true; AllowColumnReorder = false;
        }
        // Огонёк в столбце: в тёмной схеме его рисует DarkList, в светлой строки рисует Windows, и она зовёт нас после каждой ячейки
        public int Spot = -1; public Action<Graphics, int, Rectangle> Draw;
        [StructLayout(LayoutKind.Sequential)]
        struct From { public IntPtr Hwnd, Id; public int Code; }      // отдельно: в 64-битной Windows после неё есть пустое место
        [StructLayout(LayoutKind.Sequential)]
        struct Custom { public From Head; public int Stage; public IntPtr Dc; public int L, T, R, B; public IntPtr Row; public int State; public IntPtr Param; public int Text, Back, Column; }
        Rectangle CellAt(int row) { Rectangle r = GetItemRect(row); int x = r.Left; foreach (ColumnHeader c in Columns) if (c.DisplayIndex < Columns[Spot].DisplayIndex) x += c.Width; return new Rectangle(x, r.Top, Columns[Spot].Width, r.Height); }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x204E || Draw == null || OwnerDraw || Spot < 0 || Spot >= Columns.Count || Marshal.ReadInt32(m.LParam, 2 * IntPtr.Size) != -12) return;      // отражённый WM_NOTIFY, NM_CUSTOMDRAW
            var c = (Custom)Marshal.PtrToStructure(m.LParam, typeof(Custom)); int more = 0;
            if (c.Stage == 0x10001) more = 0x20; else if (c.Stage == 0x30001 && c.Column == Spot) more = 0x10;      // звать на ячейки; звать, когда ячейка готова
            else if (c.Stage == 0x30002 && c.Column == Spot) using (Graphics g = Graphics.FromHdc(c.Dc)) Draw(g, (int)c.Row, CellAt((int)c.Row));
            if (more != 0) m.Result = (IntPtr)(m.Result.ToInt64() | (uint)more);
        }
    }

    /// <summary>Тонкая красная полоска хода, как столбик спиртового термометра.</summary>
    class ThinBar : Control
    {
        int val;
        public int Maximum = 1000;
        public ThinBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.ProgressBar;
        }
        public int Value { get { return val; } set { val = Math.Max(0, Math.Min(Maximum, value)); Invalidate(); } }

        static GraphicsPath Pill(RectangleF r)
        {
            var p = new GraphicsPath(); float d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 90, 180); p.AddArc(r.Right - d, r.Y, d, d, 270, 180); p.CloseFigure();
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; float s = g.DpiX / 96f, h = 5 * s;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var tube = new RectangleF(1, (Height - h) / 2, Width - 3, h);
            if (tube.Width < h) return;
            using (GraphicsPath p = Pill(tube)) using (var inside = new SolidBrush(Theme.Dark ? Theme.Back : Color.White)) { g.FillPath(inside, p); using (var pen = new Pen(Theme.Line)) g.DrawPath(pen, p); }
            float w = tube.Width * val / Maximum;
            if (val == 0) return;
            float c = 3 * s;   // сам столбик тоньше стекла
            using (GraphicsPath p = Pill(new RectangleF(tube.X + s, (Height - c) / 2, Math.Max(c, w - 2 * s), c)))
            using (var red = new SolidBrush(Color.FromArgb(220, 20, 30))) g.FillPath(red, p);
        }
    }

    /// <summary>Восемь утопленных огоньков и полоска. Найдено устройство - загорается следующий и мигает от запросов к нему (Pulse), потом горит ровно. Полоска - устройств больше восьми.</summary>
    class Blinker : ToolStripItem
    {
        readonly int[] was = new int[Pulse.Lanes]; readonly bool[] on = new bool[Pulse.Lanes]; readonly float k;
        static readonly Color[] Hues = { Color.FromArgb(225, 228, 232), Color.FromArgb(255, 70, 50), Color.FromArgb(255, 185, 30), Color.FromArgb(90, 255, 130),
            Color.FromArgb(60, 225, 255), Color.FromArgb(70, 120, 255), Color.FromArgb(205, 90, 255) };      // неизвестна, меньше 100 Мбит, от 100 Мбит, от гигабита, 2,5, 5 и 10 Гбит
        int[] tint, mix = { };
        /// <summary>Цвета по скорости (Pace.Step) для каждого огонька; null - просто найденные, все зелёные.</summary>
        public void Show(int[] speeds, int[] all = null) { tint = speeds; mix = all ?? new int[0]; Invalidate(); }
        public Blinker(float k) { this.k = k; AutoSize = false; Size = new Size((int)(96 * k), (int)(20 * k)); Margin = new Padding((int)(6 * k), 0, (int)(6 * k), 0); Enabled = true; }
        /// <summary>Был обмен с прошлого взгляда - огонёк гаснет на мгновение, при плотном обмене мерцает смотря по счёту запросов. Опознано до конца - горит ровно, ждёт своей очереди или ответа - мигает медленно.</summary>
        public void Look(bool scanning)
        {
            bool changed = false; int lit = Pulse.Lit;
            for (int i = 0; i < on.Length; i++)
            {
                int n = Pulse.Count(i); bool b = i < lit && (!scanning || !Pulse.Dark(i)) && (!scanning || i == 8 && tint != null || !Pulse.Busy(i) || n == was[i] && (Environment.TickCount / 350 + i & 1) == 0 || n - was[i] > 1 && unchecked((uint)n * 2654435761u) >> 30 != 0); was[i] = n;
                if (b != on[i]) { on[i] = b; changed = true; }
            }
            if (changed) Invalidate();      // полоски скоростей не мигают: они об уже измеренных, а мигает само устройство в таблице
        }
        /// <summary>Один утопленный огонёк: точка или полоска.</summary>
        static void Lamp(Graphics g, RectangleF o, bool line, float k, Color c0, bool lit, double dim = 0.5)
        {
            Action<Color, float, float> spot = (c, more, down) => { using (var b = new SolidBrush(c)) { var q = new RectangleF(o.X - more, o.Y - more + down, o.Width + 2 * more, o.Height + 2 * more); if (line) g.FillRectangle(b, q); else g.FillEllipse(b, q); } };
            float rim = 1.1f * k; spot(Color.FromArgb(120, 124, 128), rim, 0.7f * k);      // освещённый нижний край дырочки: огонёк утоплен
            spot(Color.FromArgb(6, 8, 8), rim, 0);
            if (lit && !Theme.Dim) spot(Color.FromArgb(80, c0), (line ? 1.3f : 1.8f) * k, 0);
            spot(lit ? Theme.Dim ? Theme.Mix(c0, Color.FromArgb(16, 24, 18), dim) : c0 : Theme.Mix(c0, Color.FromArgb(4, 10, 6), 0.84), 0, 0);      // приглушённые - без ореола: ночью не слепят
        }
        /// <summary>Разделить h точек по долям. Самой малой доле - хотя бы две точки, а в тесноте одна: единственное медленное устройство тоже видно.</summary>
        public static int[] Share(int[] counts, int h)
        {
            int n = counts.Length; if (n == 0) return counts; int least = h >= 2 * n ? 2 : 1; double all = counts.Sum();
            int[] size = counts.Select(c => Math.Max(least, (int)Math.Round(h * c / all))).ToArray();
            for (int left = h - size.Sum(); left != 0; left += left > 0 ? -1 : 1)      // округление и малые доли: добираем у тех, кто дальше всего от своей доли
            {
                int best = -1; double far = double.MinValue;
                for (int i = 0; i < n; i++) { double d = (h * counts[i] / all - size[i]) * Math.Sign(left); if ((left > 0 || size[i] > least) && d > far) { far = d; best = i; } }
                if (best < 0) break; size[best] += Math.Sign(left);
            }
            return size;
        }
        /// <summary>Одна из двух полосок после восьми точек (медленные и быстрые): отрезки по доле устройств на каждой скорости, быстрые сверху (Тим 20.12.2026). speeds - скорости всех устройств.</summary>
        static void Bar(Graphics g, RectangleF o, float k, int[] speeds, bool lit)
        {
            Lamp(g, o, true, k, Hues[0], false); SmoothingMode was = g.SmoothingMode; g.SmoothingMode = SmoothingMode.None;
            int x = (int)Math.Round(o.X), y = (int)Math.Round(o.Y), w = (int)Math.Round(o.Width), h = (int)Math.Round(o.Height);
            if (speeds.Length == 0) { using (var b = new SolidBrush(Theme.Dim ? Color.FromArgb(62, 66, 70) : Color.FromArgb(98, 102, 108))) g.FillRectangle(b, x, y, w, h); g.SmoothingMode = was; return; }      // таких устройств нет - серая
            var parts = speeds.GroupBy(s => s).OrderByDescending(p => p.Key).ToList(); int[] size = Share(parts.Select(p => p.Count()).ToArray(), h);
            for (int i = 0; i < size.Length; i++)
            {
                Color c = Hues[parts[i].Key + 1];
                using (var b = new SolidBrush(!lit ? Theme.Mix(c, Color.FromArgb(4, 10, 6), 0.84) : Theme.Dim ? Theme.Mix(c, Color.FromArgb(16, 24, 18), 0.4) : c)) g.FillRectangle(b, x, y, w, size[i]);
                y += size[i];
            }
            g.SmoothingMode = was;
        }
        /// <summary>Тот же огонёк в строке таблицы, перед IP. look: 0 - не горит, дальше цвета по порядку Hues.</summary>
        public const int Looks = 8;
        public static void InRow(Graphics g, float x, float mid, bool line, float k, int look)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; float w = (line ? 2.6f : 5f) * k, h = (line ? 9.5f : 5f) * k;
            Lamp(g, new RectangleF(x - w / 2, mid - h / 2, w, h), line, k, Hues[look == 0 ? 0 : look - 1], look > 0, 0.2);      // рядом светлый текст: вполсилы цвета не различить
        }
        public override Size GetPreferredSize(Size s) { return Size; }
        public override bool CanSelect { get { return false; } }      // Alt и стрелки сразу ведут в "Файл"; щелчок мышью работает
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; GraphicsState keep = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = 11 * k, y = (Height - h) / 2, step = 9.5f * k, d = 3.4f * k;      // линза светодиода "База" втрое больше
            var r = new RectangleF(k, y, Width - 2 * k, h);
            using (var p = new GraphicsPath())
            {
                float c = 5 * k; p.AddArc(r.X, r.Y, c, c, 180, 90); p.AddArc(r.Right - c, r.Y, c, c, 270, 90); p.AddArc(r.Right - c, r.Bottom - c, c, c, 0, 90); p.AddArc(r.X, r.Bottom - c, c, c, 90, 90); p.CloseFigure();
                using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(24, 26, 28), Color.FromArgb(62, 66, 70), 90f)) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(110, 114, 118))) g.DrawPath(pen, p);
            }
            float left = r.X + (r.Width - step * 8 - d - 4 * k) / 2;
            for (int i = 0; i < on.Length; i++)
            {
                bool line = i == 8; float tall = line ? 7.6f * k : d, wide = line ? 2.2f * k : d; var o = new RectangleF(left + i * step + (d - wide) / 2, (Height - tall) / 2, wide, tall); Color c0 = Hues[tint == null ? 3 : tint[i] + 1];
                if (!line || tint == null) { Lamp(g, o, line, k, c0, on[i]); continue; }
                float bar = 3 * k, at = left + i * step - 1.2f * k;      // левая - медленные, меньше гигабита; правая - быстрые
                for (int p = 0; p < 2; p++) Bar(g, new RectangleF(at + p * 5.4f * k, (Height - 9 * k) / 2, bar, 9 * k), k, mix.Where(s => s >= 2 == (p == 1)).ToArray(), on[i]);
            }
            g.Restore(keep);
        }
    }

    class Row { public Device D; public string Share; }

    public partial class MainForm : Form
    {
        static readonly string[] ColNames = { "IP", "Моё название", "Имя в сети", "MAC", "Производитель", "Отклик", "Порты", "Общие папки", "Комментарий", "Был в сети", "Что это", "Впервые замечено", "Место", "Скорость" };   // порядок на экране другой, см. BuildList: MAC сразу после IP
        static readonly int[] ColWidths = { 133, 145, 115, 122, 140, 60, 130, 145, 90, 110, 160, 130, 100, 85 };

        readonly Settings set = Settings.Load();
        static MainForm() { Settings.UsualDark = !SystemInformation.HighContrast; }      // высокую контрастность Windows своими цветами не перебиваем
        readonly List<Device> devices = new List<Device>();   // таблица: только то, что нашло сканирование
        // Память программы: имена и комментарии по MAC. На экран сама не выводится: в другой сети или у другого человека
        // домашний список ни к чему. Имя появляется, когда устройство найдено. Все строки таблицы есть и здесь.
        readonly List<Device> memory = new List<Device>();
        readonly List<Row> rows = new List<Row>();
        readonly HashSet<uint> seen = new HashSet<uint>();
        uint scanFrom, scanTo;
        bool rangeScan;
        Scanner scanner;
        int sortCol; bool sortDesc;
        bool dirty;

        readonly DeviceList list = new DeviceList { Dock = DockStyle.Fill };
        readonly ToolStripTextBox tbFrom = new ToolStripTextBox { AutoSize = false, Width = 105 };
        readonly ToolStripTextBox tbTo = new ToolStripTextBox { AutoSize = false, Width = 105 };
        readonly ToolStripComboBox cbNet = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 230 };
        readonly ToolStripButton btScan = new ToolStripButton("Сканировать") { DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, ToolTipText = Lang.T("Начать или остановить (F5 / Esc)") };
        readonly ToolStripButton btAuto = new ToolStripButton("Авто") { Name = "auto", DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = Lang.T("Определить сеть этого компьютера и подставить её адреса") };
        string autoRange = "";       // какой диапазон подставила программа: отличается - значит, правил человек
        System.Windows.Forms.Timer netTimer, wifiTimer;
        readonly ToolStripButton btDiff = new ToolStripButton("Сравнить") { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = Lang.T(DiffTip) };
        const string DiffTip = "Что изменилось в сети: каждое полное сканирование сохраняется само, с датой и временем. Открывается вкладка \"Снимки\", там можно сравнить любые два";
        readonly ToolStripButton btMap = new ToolStripButton("Карта сети") { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = Lang.T("Роутер в середине, устройства по видам или по местам. Можно подписать, напечатать и сохранить в PDF (Ctrl+M)") };
        readonly ToolStripMenuItem btPace = new ToolStripMenuItem(Pace.Go) { Name = "pace", ToolTipText = Lang.T(Pace.About), Enabled = false };      // замер: кнопка-спидометр в заголовке "Скорость" и пункт меню
        readonly ToolStripButton btShares = new ToolStripButton("Показать папки") { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = Lang.T("Узнать и раскрыть общие папки всех устройств в сети, у которых они могут быть (порт 445). Windows войдёт на них с вашей учёткой") };
        readonly ToolStripTextBox tbFilter = new ToolStripTextBox { AutoSize = false, Width = 130, ToolTipText = Lang.T("Показать только строки с этим текстом") };
        readonly CheckBox btOnline = new CheckBox { Text = "Только в сети", AutoSize = true, BackColor = Color.Transparent };
        // Вкладки: 0 - вся сеть, 1 - кабель, 2 - Wi-Fi, 3 - Bluetooth, 4 - USB. Первые три - один и тот же список, показанный частями
        const int TabWire = 1, TabAir = 2, TabBlue = 3, TabPlug = 4, TabShots = 5;
        readonly TabBar tabs = new TabBar("Все", "Кабель", "Wi-Fi", "Bluetooth", "USB", "Снимки") { Dock = DockStyle.Top };
        readonly Label tabNote = new Label { Dock = DockStyle.Top, AutoSize = false, Visible = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        readonly Panel bluePanel = new Panel { Dock = DockStyle.Fill, Visible = false };
        // Совет по каналам над списком на вкладке Wi-Fi
        readonly Panel airPanel = new Panel { Dock = DockStyle.Top, Visible = false };
        readonly Panel airTop = new Panel { Dock = DockStyle.Top };
        readonly TextBox airText = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window, AccessibleName = "Совет по каналам Wi-Fi" };
        readonly Button airGo = new Button { Text = "Проверить каналы" };
        readonly Label airAsk = new Label { Text = "Ваша сеть:", AutoSize = true, Visible = false };
        readonly ComboBox airNet = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Ваша сеть Wi-Fi", Visible = false, Tag = Theme.Raw };      // имена сетей - данные, не переводятся
        // Все услышанные сети таблицей: между советом и списком устройств
        readonly Panel netPanel = new Panel { Dock = DockStyle.Top, Visible = false };
        readonly Label netHead = new Label { Dock = DockStyle.Top, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
        readonly ListView netList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false, AccessibleName = "Сети Wi-Fi вокруг" };
        readonly Splitter netSplit = new Splitter { Dock = DockStyle.Top, Visible = false };
        int netCol = -1; bool netDown, netMoved;
        List<Bss> air; DateTime airTime; bool airBusy, airFill; string airChosen = "";
        readonly Label blueHead = new Label { Dock = DockStyle.Top, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
        readonly ListView blue = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false, AccessibleName = "Устройства Bluetooth" };
        ComparePane shotPane;
        readonly Panel plugPanel = new Panel { Dock = DockStyle.Fill, Visible = false };
        readonly Label plugHead = new Label { Dock = DockStyle.Top, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
        readonly ListView plugs = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false, AccessibleName = "Устройства USB" };
        // Карточка внизу: всё об устройстве, по строке которого щёлкнули
        CardPane card; Splitter cardSplit; Links deviceLinks, netLinks, blueLinks, plugLinks; int cardTab; bool cardShut;
        bool blueBusy, blueDone; string blueOwn = "";
        readonly ToolStripStatusLabel lbCount = new ToolStripStatusLabel { BorderSides = ToolStripStatusLabelBorderSides.Right, TextAlign = ContentAlignment.MiddleLeft };   // счётчик виден всегда, сообщения его не затирают
        readonly ToolStripStatusLabel lbDhcp = new ToolStripStatusLabel { Name = "dhcp", BorderSides = ToolStripStatusLabelBorderSides.Left, TextAlign = ContentAlignment.MiddleLeft };      // кто в сети раздаёт адреса
        readonly ToolStripStatusLabel lbStatus = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        // Ход сканирования: полоса во всю ширину окна над строкой состояния, справа проценты и сколько осталось
        readonly Panel barRow = new Panel { Dock = DockStyle.Bottom, Visible = false };
        readonly ThinBar bar = new ThinBar { Dock = DockStyle.Fill, AccessibleName = "Ход сканирования" };
        readonly Label lbLeft = new Label { Dock = DockStyle.Right, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
        readonly System.Diagnostics.Stopwatch scanTime = new System.Diagnostics.Stopwatch();
        double etaEnd;   // ожидаемая длительность всего сканирования, секунды (сглаженная)
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 300 };
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly ToolStripMenuItem deviceMenu = new ToolStripMenuItem("&Устройство");
        Bitmap icoPlay, icoStop;
        float k = 1f;

        public MainForm()
        {
            Text = App.Title;
            Font = Theme.Base;
            AutoScaleMode = AutoScaleMode.Dpi;
            using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;
            Icon = Mark.Icon;
            MinimumSize = new Size((int)(640 * k), (int)(300 * k));
            Size room = Screen.PrimaryScreen.WorkingArea.Size;      // первый запуск на небольшом экране: окно целиком
            Size = new Size(Math.Min((int)(1360 * k), room.Width * 94 / 100), Math.Min((int)(620 * k), room.Height * 94 / 100));      // с полями: края окна не упираются в край экрана
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            BuildBars();
            BuildList();
            SetupWatch();

            timer.Tick += delegate { Tick(); };
            blink.Tick += delegate { bool work = scanner != null || pacing; lights.Look(work); int p = Environment.TickCount / (pacing ? 100 : 350); if (p != rowPhase || !work) { rowPhase = p; list.Invalidate(); } if (!work) blink.Stop(); };      // после сканирования найденные горят ровно
            Load += delegate { OnStart(); };
            FormClosing += delegate { OnStop(); };
        }

        // ---------- построение окна ----------
        /// <summary>Язык программы. Названия языков пишем на самих языках, чтобы человек нашёл свой, даже не понимая нынешнего.</summary>
        ToolStripMenuItem LangMenu()
        {
            var m = new ToolStripMenuItem("Язык (Language)") { Name = "lang" };
            foreach (string[] l in Lang.All.Where(x => Lang.Have(x[0])))
            {
                string code = l[0]; var it = new ToolStripMenuItem(l[1]) { Name = "lang_" + code, Tag = "fixed" };
                it.Click += delegate
                {
                    if (code == Lang.Code) return; set.Lang = code; SaveSettings();
                    Theme.Say(this, Lang.T("Язык сменится, когда вы закроете и снова откроете программу.") + (code == "ru" ? "" : "\n\n" + Lang.Load(code).Exact.Where(x => x.Key == "Язык сменится, когда вы закроете и снова откроете программу.").Select(x => x.Value).FirstOrDefault()), App.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                };
                m.DropDownItems.Add(it);
            }
            m.DropDownOpening += delegate { foreach (ToolStripMenuItem it in m.DropDownItems) it.Checked = it.Name == "lang_" + Lang.Code; };
            return m;
        }

        ToolStripMenuItem Item(string text, EventHandler click, string shortcut = null)
        {
            return new ToolStripMenuItem(text, null, click) { ShortcutKeyDisplayString = shortcut };
        }

        void BuildBars()
        {
            foreach (ToolStripControlHost c in new ToolStripControlHost[] { tbFrom, tbTo, cbNet, tbFilter }) c.Width = (int)(c.Width * k);
            DrawGlyphs(); Lamp(); Relight();

            var ms = new MenuStrip { RenderMode = ToolStripRenderMode.System };
            var file = new ToolStripMenuItem("&Файл");
            file.DropDownItems.Add(Item("Экспорт в CSV или HTML...", delegate { DoExport(); }, "Ctrl+S"));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("Загрузить имена из файла...", delegate { ImportNames(); }));
            file.DropDownItems.Add(Item("Сохранить список с именами в файл...", delegate { SaveCopy(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("Выход", delegate { Close(); }));
            var scan = new ToolStripMenuItem("&Сканирование");
            scan.DropDownItems.Add(Item("Сканировать диапазон", delegate { if (scanner == null) StartScan(); }, "F5"));
            scan.DropDownItems.Add(Item("Остановить", delegate { StopScan(); }, "Esc"));
            scan.DropDownItems.Add(new ToolStripSeparator());
            scan.DropDownItems.Add(Item("Карта сети...", delegate { ShowMap(); }, "Ctrl+M"));
            scan.DropDownItems.Add(Item("Порты свича...", delegate { ShowMap(true); }));
            scan.DropDownItems.Add(Item("Советы по сети...", delegate { ShowTips(); }, "Ctrl+T"));
            scan.DropDownItems.Add(Item("Сравнить снимки сети", delegate { CompareScans(); }, "Ctrl+D"));
            scan.DropDownItems.Add(btPace);
            scan.DropDownItems.Add(Item("Показать запомненные устройства, которых нет в таблице", delegate { ShowMemory(); }));
            scan.DropDownItems.Add(Item("Разбудить по MAC...", delegate { WakeByMac(); }));
            scan.DropDownItems.Add(new ToolStripSeparator());
            listenItem.Click += delegate { set.Listen = !set.Listen; Listen(); };
            var pace = new ToolStripMenuItem(Pace.After) { Name = "paceAfter", ToolTipText = Lang.T(Pace.AfterAbout) }; pace.Click += delegate { set.PaceAfter = !set.PaceAfter; SaveSettings(); }; scan.DropDownOpening += delegate { pace.Checked = set.PaceAfter; };
            var chime = new ToolStripMenuItem("Звук, когда сканирование закончено") { Name = "chime" }; chime.Click += delegate { set.Chime = !set.Chime; SaveSettings(); if (set.Chime) Chime(); }; scan.DropDownOpening += delegate { chime.Checked = set.Chime; };
            scan.DropDownItems.Add(chime); scan.DropDownItems.Add(pace); scan.DropDownItems.Add(watchItem); scan.DropDownItems.Add(listenItem);
            scan.DropDownItems.Add(Item("Настройки...", delegate { EditSettings(); }));
            deviceMenu.DropDownOpening += delegate { FillDeviceMenu(deviceMenu.DropDownItems); };
            deviceMenu.DropDownItems.Add("-");
            var look = new ToolStripMenuItem("&Вид"); Theme.Glow = set.Glow;
            var glow = new ToolStripMenuItem("Яркость огоньков"); GlowItems(glow.DropDownItems); glow.DropDownOpening += delegate { for (int i = 0; i < GlowNames.Length; i++) ((ToolStripMenuItem)glow.DropDownItems[i]).Checked = set.Glow == i; };
            var cols = new ToolStripMenuItem("Столбцы"); cols.DropDownItems.Add("-"); cols.DropDownOpening += delegate { FillColumns(cols.DropDownItems); };
            ToolStripMenuItem light = Item("Светлая схема", delegate { SetTheme(false, Theme.Parse(set.DarkColor)); SaveSettings(); }), dark = Item("Тёмная схема", delegate { SetTheme(true, Theme.Parse(set.DarkColor)); SaveSettings(); });
            look.DropDownOpening += delegate { light.Checked = !set.Dark; dark.Checked = set.Dark; };
            look.DropDownItems.AddRange(new ToolStripItem[] { light, dark, new ToolStripSeparator(), Item("Цвет фона...", delegate { PickColor(); }), glow, new ToolStripSeparator(), cols, new ToolStripSeparator(), LangMenu() });
            var help = new ToolStripMenuItem("С&правка");
            var know = new ToolStripMenuItem("Полезно знать");
            know.DropDownItems.Add(Item("Что включено в каждый порт свича...", delegate { Teach("ports"); })); know.DropDownItems.Add(Item("Как проверить кабель, не доставая его из стены...", delegate { Teach("cable"); }));
            help.DropDownItems.Add(know);
            var hintItem = new ToolStripMenuItem("Показывать подсказки") { ToolTipText = Lang.T("Снята - программа сама ничего не показывает, или часть подсказок отключена. Щелчок возвращает все") };
            hintItem.Click += delegate { if (Tips.Full) { Tips.Quiet = true; lbStatus.Text = "Подсказки отключены"; } else { Tips.Restore(); lbStatus.Text = "Все подсказки снова включены"; } HintsChanged(); };
            help.DropDownOpening += delegate { hintItem.Checked = Tips.Full; }; help.DropDownItems.Add(hintItem);
            help.DropDownItems.Add(Item("Определить устройство по MAC...", delegate { LookupMac(""); }));
            help.DropDownItems.Add(Item("Обновить базу производителей (MAC)", delegate { UpdateOui(); }));
            var getBase = Item("Обновить общую базу устройств", delegate { AskBase(); }); help.DropDownItems.Add(getBase);
            var helpBase = new ToolStripMenuItem("Помогать общей базе устройств") { Name = "vote", ToolTipText = Lang.T("Ваши \"да\" и \"нет\" о моделях из общей базы уходят сразу, без окна, а свежая база скачивается раз в день") + ". " + Lang.T("Достаточно одного ответа, дальше свежая база приходит каждый день сама, пока вы помогаете.") };
            helpBase.Click += delegate { if (Helps) { set.Vote = "no"; SaveSettings(); Fresh(true); } else AskVote(); }; help.DropDownOpening += delegate { helpBase.Checked = Helps; helpBase.Visible = getBase.Visible = BaseOn; }; help.DropDownItems.Add(helpBase);
            help.DropDownItems.Add(Item("Сайт KDG Gold (kdggold.com)", delegate { Start(App.Site, ""); }));
            if (!Setup.Here) help.DropDownItems.Add(Item("Установить на этот компьютер...", delegate { InstallHere(); }));
            if (App.Feedback != "") help.DropDownItems.Add(Item("Сообщить об ошибке или пожелании...", delegate { using (var w = new FeedbackForm(Font, Icon, k, null)) w.ShowDialog(this); }));
            if (App.Feedback != "")
            {
                var auto = new ToolStripMenuItem("Отправлять отчёты о сбоях автоматически") { Name = "crashAuto", ToolTipText = Lang.T("При сбое программа сама отправит описание ошибки и сведения о компьютере, без окна. Без имён устройств, адресов и вашего текста") };
                auto.Click += delegate { set.CrashAuto = Feedback.Auto = !set.CrashAuto; SaveSettings(); }; help.DropDownOpening += delegate { auto.Checked = set.CrashAuto; };
                help.DropDownItems.Add(auto);
            }
            help.DropDownItems.Add(Item("О программе", delegate { About(); }));
            // Справа ссылка на страницу программы; флаг - в заголовке окна (Frame.cs)
            var home = new ToolStripMenuItem("kdggold.com") { Name = "home", Alignment = ToolStripItemAlignment.Right, AutoToolTip = false,
                ToolTipText = Lang.T("KDG Gold, Кипр. Открыть страницу программы"), AccessibleName = "Сайт KDG Gold, Кипр" };
            home.Font = new Font(ms.Font, FontStyle.Underline);
            home.Click += delegate { Start(App.Site, ""); };
            lamp = new ToolStripMenuItem("База") { Name = "lamp", Alignment = ToolStripItemAlignment.Right, AutoToolTip = false, ImageScaling = ToolStripItemImageScaling.None, AccessibleName = "Общая база устройств" };
            lamp.Click += delegate { AskBase(); };
            lights = new Blinker(k) { Name = "lights", AutoToolTip = false, ToolTipText = Lang.T(LightsTip), AccessibleRole = AccessibleRole.Graphic, AccessibleName = "Работа сканера" };
            ms.Layout += delegate { FitLights(ms); };
            lights.MouseDown += delegate { var m = new ContextMenuStrip(); GlowItems(m.Items); m.Closed += delegate { BeginInvoke((Action)m.Dispose); }; Theme.Apply(m); m.Show(ms, new Point(lights.Bounds.Left, ms.Height)); };
            ms.ShowItemToolTips = true;
            ms.Items.AddRange(new ToolStripItem[] { lights, file, scan, deviceMenu, look, help, lamp, home });      // огоньки над столбцом IP: при сканировании смотрят туда; у прижатых вправо первый стоит правее

            var ts = new ToolStrip { RenderMode = ToolStripRenderMode.System, GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4, 2, 4, 2) };
            ts.Items.AddRange(new ToolStripItem[] {
                new ToolStripLabel("Сеть:"), cbNet, btAuto, new ToolStripSeparator(),
                new ToolStripLabel("От:"), tbFrom, new ToolStripLabel("До:"), tbTo, btScan, new ToolStripSeparator(), btShares, btMap, btTips, btDiff,
                // Фильтр прижат к правому краю: справа налево идут в порядке списка
                new ToolStripControlHost(btOnline) { Margin = new Padding(8, 0, 2, 0), Alignment = ToolStripItemAlignment.Right }, tbFilter, new ToolStripLabel("Фильтр:") { Alignment = ToolStripItemAlignment.Right } });
            tbFilter.Alignment = ToolStripItemAlignment.Right;
            btScan.Overflow = ToolStripItemOverflow.Never;      // главная кнопка видна и в узком окне
            btScan.Click += delegate { if (scanner == null) StartScan(); else StopScan(); };
            btAuto.Click += delegate { FindNet(true); };
            // Окно уже, чем верхний ряд: сужаем поля фильтра и сети, чтобы ничего не спряталось под стрелку
            EventHandler fit = delegate
            {
                ToolStrip strip = btMap.Owner; if (strip == null || !strip.Created) return;
                int need = strip.Items.Cast<ToolStripItem>().Where(i => i.Available && i != tbFilter && i != cbNet).Sum(i => i.GetPreferredSize(Size.Empty).Width + i.Margin.Horizontal) + tbFilter.Margin.Horizontal + cbNet.Margin.Horizontal;
                int free = strip.DisplayRectangle.Width - need - (int)(52 * k), f = Math.Max((int)(70 * k), Math.Min((int)(130 * k), free - (int)(230 * k))), n = Math.Max((int)(130 * k), Math.Min((int)(230 * k), free - f));
                if (tbFilter.Width != f) tbFilter.Width = f; if (cbNet.Width != n) cbNet.Width = n;
            };
            Resize += fit; Shown += fit; btDiff.TextChanged += fit; btTips.TextChanged += fit; btShares.TextChanged += fit; btPace.TextChanged += fit;
            btPace.Click += delegate { if (pacing) { paceRun++; Pacing(false); lbStatus.Text = "Замер скорости остановлен"; } else MeasureSpeed(); };
            btMap.Click += delegate { ShowMap(); }; btTips.Click += delegate { ShowTips(); }; btDiff.Click += delegate { CompareScans(); };
            btShares.Click += delegate { if (AnyOpen) CollapseShares(); else ReadShares(rows.Select(r => r.D).Distinct().ToList()); };
            cbNet.SelectedIndexChanged += delegate { UseAdapter(cbNet.SelectedItem as Adapter); LeaveSwitches(cbNet.SelectedItem as Adapter); ShowDhcp(); cbNet.ToolTipText = cbNet.SelectedItem == null ? "" : cbNet.SelectedItem.ToString(); };      // в узком поле адрес обрезан, подсказка показывает целиком
            tbFilter.TextChanged += delegate { Rebuild(); };
            btOnline.CheckedChanged += delegate { set.OnlyOnline = btOnline.Checked; Rebuild(); };

            var ss = new StatusStrip();
            lbCount.Font = new Font(Font, FontStyle.Bold);
            ss.ShowItemToolTips = true; ss.Items.Add(lbCount); ss.Items.Add(lbStatus); ss.Items.Add(lbDhcp); ShowDhcp();
            lbDhcp.Click += delegate { if (!lbDhcp.IsLink) return; if (dhcpNow == Wall.NoSetup && !Setup.Here) InstallHere(); else Theme.Say(this, Wall.Explain(dhcpNow), App.Title, MessageBoxButtons.OK, MessageBoxIcon.Information); };
            barRow.Height = (int)(22 * k); barRow.Padding = new Padding((int)(4 * k), (int)(2 * k), (int)(4 * k), (int)(2 * k));
            lbLeft.Width = (int)(230 * k); lbLeft.Padding = new Padding((int)(8 * k), 0, 0, 0);
            barRow.BackColor = SystemColors.MenuBar;   // как у меню: цвет Control в теме Windows бывает изменён
            barRow.Controls.Add(bar); barRow.Controls.Add(lbLeft);
            MainMenuStrip = ms;
            tabs.Height = (int)(28 * k); tabNote.Height = (int)(22 * k); tabNote.Padding = new Padding((int)(4 * k), 0, 0, 0); tabNote.BackColor = SystemColors.MenuBar;
            airPanel.Height = (int)(150 * k); airTop.Height = (int)(32 * k); airTop.BackColor = airPanel.BackColor = SystemColors.MenuBar;
            // В переводе кнопка и подпись бывают длиннее, поэтому ставит их раскладка, а не числа
            airGo.Size = new Size((int)(140 * k), (int)(26 * k)); airGo.AutoSizeMode = AutoSizeMode.GrowOnly; airGo.AutoSize = true; airNet.Size = new Size((int)(260 * k), (int)(24 * k));
            airGo.Margin = new Padding((int)(6 * k), (int)(3 * k), (int)(6 * k), 0); airAsk.Margin = new Padding((int)(6 * k), (int)(9 * k), (int)(6 * k), 0); airNet.Margin = new Padding(0, (int)(5 * k), 0, 0);
            var airLine = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false }; airLine.Controls.Add(airGo); airLine.Controls.Add(airAsk); airLine.Controls.Add(airNet); airTop.Controls.Add(airLine); airPanel.Controls.Add(airText); airPanel.Controls.Add(airTop);
            airGo.Click += delegate { CheckAir(); };
            airText.TextChanged += delegate { FitAir(); airText.Select(0, 0); }; airText.SizeChanged += delegate { FitAir(); };
            airText.GotFocus += delegate { airText.Select(0, 0); };
            airNet.SelectedIndexChanged += delegate { if (!airFill) { airChosen = airNet.SelectedItem as string ?? ""; ShowAir(); } };
            tabs.Changed += delegate { ShowTab(); };
            netHead.Height = (int)(22 * k); netHead.Padding = new Padding((int)(4 * k), 0, 0, 0); netHead.BackColor = netSplit.BackColor = SystemColors.MenuBar;
            using (var head = new Font(Font, FontStyle.Bold)) for (int i = 0; i < Bss.Heads.Length; i++) netList.Columns.Add(Bss.Heads[i], Math.Max((int)(Bss.Widths[i] * k), TextRenderer.MeasureText(Lang.T(Bss.Heads[i]), head).Width + (int)(24 * k)));
            netPanel.Controls.Add(netList); netPanel.Controls.Add(netHead); netSplit.Height = (int)(5 * k); netSplit.MinExtra = (int)(90 * k); netSplit.MinSize = (int)(80 * k);
            netSplit.SplitterMoved += delegate { if (netSplit.Focused || netSplit.Capture) netMoved = true; };
            netList.ColumnClick += (s, e) => { netDown = netCol == e.Column && !netDown; netCol = e.Column; ShowNets(); };
            blueHead.Height = (int)(22 * k); blueHead.Padding = new Padding((int)(4 * k), 0, 0, 0); blueHead.BackColor = SystemColors.MenuBar;
            string[] bn = { "Имя", "Вероятно, это", "Производитель", "Версия Bluetooth", "Сигнал", "Связь с этим ПК", "В таблице сети", "Адрес" }; int[] bw = { 230, 270, 190, 120, 140, 150, 150, 130 };
            using (var head = new Font(Font, FontStyle.Bold)) for (int i = 0; i < bn.Length; i++) blue.Columns.Add(bn[i], Math.Max((int)(bw[i] * k), TextRenderer.MeasureText(Lang.T(bn[i]), head).Width + (int)(24 * k)));
            bluePanel.Controls.Add(blue); bluePanel.Controls.Add(blueHead);
            plugHead.Height = (int)(22 * k); plugHead.Padding = new Padding((int)(4 * k), 0, 0, 0); plugHead.BackColor = SystemColors.MenuBar;
            string[] pn = { "Название", "Что это", "Производитель", "Версия USB", "Работает сейчас", "Код USB" }; int[] pw = { 260, 300, 190, 110, 260, 100 };
            for (int i = 0; i < pn.Length; i++) plugs.Columns.Add(pn[i], (int)(pw[i] * k));
            plugPanel.Controls.Add(plugs); plugPanel.Controls.Add(plugHead);
            var askIt = new ToolStripMenuItem("Спросить модель у устройства");
            askIt.Click += delegate { AskModel(); };
            blueMenu.Items.Add(askIt); blue.ContextMenuStrip = blueMenu;
            blueMenu.Opening += (s, e) => { BtItem x = BluePick(); askIt.Enabled = x != null && CanAsk(x); e.Cancel = x == null; };
            blue.DoubleClick += delegate { AskModel(); };
            Controls.Add(list); Controls.Add(bluePanel); Controls.Add(plugPanel);
            shotPane = new ComparePane(k, m => { Device d = memory.FirstOrDefault(x => x.Mac == m && x.CustomName != ""); return d == null ? "" : d.CustomName; }, delegate { set.Shots = Shot.Keep; SaveSettings(); }) { Dock = DockStyle.Fill, Visible = false }; Controls.Add(shotPane);
            card = new CardPane(Font, k); cardSplit = new Splitter { Dock = DockStyle.Bottom, Height = (int)(5 * k), MinExtra = (int)(120 * k), MinSize = (int)(80 * k), Visible = false, BackColor = SystemColors.MenuBar };
            card.Closed += delegate { cardShut = true; HideCard(); };
            deviceLinks = new Links(list, (i, link) => { if (i < rows.Count && rows[i].Share == null) OpenCard(rows[i].D, link); }, p => PlusAt(p) != null || MarkAt(p) != null);
            netLinks = new Links(netList, (i, link) => OpenCard(netList.Items[i].Tag, link)); blueLinks = new Links(blue, (i, link) => OpenCard(blue.Items[i].Tag, link)); plugLinks = new Links(plugs, (i, link) => OpenCard(plugs.Items[i].Tag, link));
            foreach (ListView v in new[] { list, netList, blue, plugs }) { ListView q = v; q.SelectedIndexChanged += delegate { FollowCard(q); }; }
            strips = new Control[] { cardSplit, card, tabNote, netSplit, netPanel, airPanel, warnRow, barRow, tabs, ts, ms, ss }; Controls.AddRange(strips);
            Feedback.Auto = set.CrashAuto; Feedback.AutoSet = v => Ui(() => { set.CrashAuto = v; SaveSettings(); });
            foreach (Label l in new[] { tabNote, netHead, blueHead, plugHead }) { Label q = l; int low = q.Height; EventHandler grow = delegate { FitNote(q, low); }; q.TextChanged += grow; q.SizeChanged += grow; q.FontChanged += grow; }
            Frame.Attach(this);
        }

        /// <summary>Пояснение над таблицей: перевод бывает длиннее русского, тогда полоса становится выше, а не режет строку.</summary>
        static void FitNote(Label l, int low)
        {
            if (l.Text == "" || l.ClientSize.Width < 50) return;
            int h = Math.Max(low, TextRenderer.MeasureText(l.Text, l.Font, new Size(l.ClientSize.Width - l.Padding.Horizontal - 4, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 6);
            if (l.Height != h) l.Height = h;
        }

        void BuildList()
        {
            string[] w = set.Columns.Split(','); float wide = 1;
            // Шрифт берём из Windows, он бывает жирным или крупным: под него расширяем столбцы, а IP, MAC и время видны целиком всегда
            using (var usual = new Font(Font, FontStyle.Regular)) wide = Math.Max(1f, TextRenderer.MeasureText(ColNames[10] + ColNames[4], Font).Width / (float)TextRenderer.MeasureText(ColNames[10] + ColNames[4], usual).Width);
            var whole = new Dictionary<int, string> { { 0, "192.168.100.200" }, { 3, "DD-DD-DD-DD-DD-DD" }, { 9, Dates.Full(new DateTime(2026, 12, 28, 22, 48, 58)) }, { 13, Lang.T("от 1 Гбит/с") } };
            for (int i = 0; i < ColNames.Length; i++)
            {
                int x;
                if (w.Length <= i || !int.TryParse(w[i], out x) || x < 10) x = (int)(ColWidths[i] * k * wide); if (i == 0 && x >= 115 * k && x < 133 * k) x = (int)(133 * k);      // прежняя ширина: теперь перед адресом ещё и огонёк
               
                if (whole.ContainsKey(i)) x = Math.Max(x, TextRenderer.MeasureText(whole[i], Font).Width + (int)((i == 0 ? 47 : i == 13 ? 20 : 8) * k));
                using (var b = new Font(Font, FontStyle.Bold)) x = Math.Max(x, TextRenderer.MeasureText(Lang.T(ColNames[i]), b).Width + (int)(8 * k) + (i == 13 ? DarkList.ButtonRoom(Font) : 0));      // заголовок виден целиком, у скорости и кнопка замера
                list.Columns.Add(ColNames[i], x);
            }
            list.Columns[3].DisplayIndex = 1; list.Columns[10].DisplayIndex = 3; list.Columns[12].DisplayIndex = 4; list.Columns[13].DisplayIndex = 8;
            SetupColumns();
            TabColor.Keep = delegate { set.TabColors = TabColor.Text; SaveSettings(); }; tabs.Paints(0, 1, 2, 3, 4, 6);
            DarkList.Switch(list, 3, () => Macs.Colon, FlipMac, "Вид MAC: через тире или через двоеточие. Так он показывается и копируется");
            DarkList.Button(list, 13, () => pacing, () => btPace.Enabled, () => btPace.PerformClick(), "Замер скорости: от этого компьютера до каждого устройства, 20 ping, из них 10 крупных. Нажмите ещё раз, чтобы остановить");
            btPace.EnabledChanged += delegate { DarkList.Redraw(list); };
            list.SmallImageList = BuildImages(); list.Spot = 13; list.Draw = SpeedLamp;
            list.RetrieveVirtualItem += (s, e) => { e.Item = MakeItem(e.ItemIndex); };
            list.ColumnClick += (s, e) =>
            {
                if (sortCol == e.Column) sortDesc = !sortDesc; else { sortCol = e.Column; sortDesc = false; }
                Rebuild();
            };
            list.MouseDown += (s, e) => ToggleByClick(e);
            list.MouseUp += (s, e) => AskByClick(e);
            list.DoubleClick += delegate { if (PlusAt(list.PointToClient(Cursor.Position)) == null) OpenDefault(); };
            list.MouseMove += (s, e) => ShowTip(e.Location);
            tip.Draw += (s, e) =>
            {
                using (var b = new SolidBrush(Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
                using (var p = new Pen(Theme.Muted)) e.Graphics.DrawRectangle(p, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font, Rectangle.Inflate(e.Bounds, -3, -1), Theme.Text, TextFormatFlags.NoPrefix | Theme.Dir(e.ToolTipText) | (Lang.Right(e.ToolTipText) ? TextFormatFlags.Right : 0));
            };
            list.MouseLeave += delegate { tipText = ""; tip.SetToolTip(list, ""); };
            menu.Opening += (s, e) => { if (OverHeader()) FillColumns(menu.Items); else FillDeviceMenu(menu.Items); e.Cancel = menu.Items.Count == 0; };
            menu.Items.Add("-");
            list.ContextMenuStrip = menu;
            list.AccessibleName = "Устройства сети";
        }

        // ---------- оформление ----------
        void DrawGlyphs()
        {
            icoPlay = Glyph(g => { using (var b = new SolidBrush(Theme.Play)) g.FillPolygon(b, new[] { new PointF(4, 2), new PointF(14, 8), new PointF(4, 14) }); });
            icoStop = Glyph(g => { using (var b = new SolidBrush(Theme.Stop)) g.FillRectangle(b, 3, 3, 10, 10); });
            btScan.Image = scanner == null ? icoPlay : icoStop;
        }

        void SetTheme(bool dark, Color c)
        {
            set.Dark = dark; set.DarkColor = Theme.ToText(c);
            Theme.Set(dark, c);
            Theme.Apply(this);
            if (dark) menu.Renderer = new DarkStrip(); else menu.RenderMode = ToolStripRenderMode.ManagerRenderMode;
            if (dark) blueMenu.Renderer = new DarkStrip(); else blueMenu.RenderMode = ToolStripRenderMode.ManagerRenderMode;
            tip.OwnerDraw = dark; tip.BackColor = dark ? Theme.Panel : SystemColors.Info; tip.ForeColor = dark ? Theme.Text : SystemColors.InfoText;
            DrawGlyphs(); Lamp(); Relight();
            Rebuild(); ShowBlueRows(); shotPane.Repaint(); if (air != null) ShowNets(); if (plugs.Items.Count > 0) FillPlugs(lastPlugs, ""); card.Repaint();
        }

        void SaveSettings() { try { set.Save(); Feedback.Auto = set.CrashAuto; } catch (Exception ex) { Warn("Настройки не сохранены:\n" + ex.Message); } }

        void PickColor()
        {
            bool dark = set.Dark; Color was = Theme.Parse(set.DarkColor);
            if (!dark) SetTheme(true, was);
            using (ColorForm w = MakePicker(was))
                if (w.ShowDialog(this) == DialogResult.OK) { SetTheme(true, w.Chosen); SaveSettings(); }
                else SetTheme(dark, was);
        }

        ColorForm MakePicker(Color now)
        {
            ColorForm w = null;
            w = new ColorForm(now, k, Font, c => { SetTheme(true, c); Theme.Apply(w); Update(); });
            Theme.Apply(w);
            return w;
        }

        Bitmap Glyph(Action<Graphics> draw)
        {
            var b = new Bitmap((int)(16 * k), (int)(16 * k));
            using (Graphics g = Graphics.FromImage(b)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.ScaleTransform(k, k); draw(g); }
            return b;
        }

        // Картинка строки: слева место для [+]/[-], справа компьютер в цветах значка сети Windows XP: экран голубой = в сети, тёмный = не ответил, серый = ещё не проверяли (новое устройство выделяет цвет строки)
        int icons1;      // сколько значков без огонька: с огоньком идут следом такими же порциями
        /// <summary>Значок строки с огоньком: первые восемь найденных - точка, остальные - полоска, цвет - скорость именно этого устройства.</summary>
        int WithLamp(int icon, Device d) { int look = LookOf(d); return look < 0 ? icon : icon + icons1 * (1 + (Pulse.Of(d.Ip) >= 8 ? Blinker.Looks : 0) + look); }
        /// <summary>Тот же огонёк в столбце "Скорость", перед числом (Тим 20.12.2026).</summary>
        void SpeedLamp(Graphics g, int row, Rectangle r)
        {
            if (row < 0 || row >= rows.Count || rows[row].Share != null) return; Device d = rows[row].D; int look = LookOf(d); if (look < 0 || !tinted || r.Width < 16 * k) return;      // пока скорость не мерили, здесь сказать нечего
            GraphicsState was = g.Save(); Blinker.InRow(g, r.Left + 9 * k, r.Top + (r.Height - 1) / 2f, Pulse.Of(d.Ip) >= 8, k, look); g.Restore(was);
        }
        string room; Font roomFont;      // место под огонёк перед числом
        string Room { get { if (roomFont != list.Font) { roomFont = list.Font; TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix; int w = Math.Max(1, TextRenderer.MeasureText("0 0", roomFont, Size.Empty, f).Width - TextRenderer.MeasureText("00", roomFont, Size.Empty, f).Width); room = new string(' ', (int)Math.Ceiling(11 * k / w)); } return room; } }
        /// <summary>Вид огонька устройства (Blinker.InRow); -1 - огонька нет.</summary>
        int LookOf(Device d)
        {
            if (!d.Online || Pulse.Of(d.Ip) < 0 || set.Glow == 3) return -1;
            int s = StepOf(d), look = !tinted ? 4 : s >= 0 ? s + 2 : 1;      // 4 - зелёный: просто найдено, как наверху
            if ((scanner != null || pacing) && Pulse.Later(d.Ip)) look = 0;
            else if ((scanner != null || pacing) && Pulse.Waits(d.Ip)) look = (pacing ? Environment.TickCount / 100 & 1 : Environment.TickCount / 350 + d.Ip & 1) == 0 ? Math.Max(1, look) : 0;      // опознаётся или измеряется - мигает, как наверху
            return look;
        }
        ImageList BuildImages()
        {
            var il = new ImageList { ImageSize = new Size((int)(41 * k), (int)(16 * k)), ColorDepth = ColorDepth.Depth32Bit };
            for (int s = 0; s < 4; s++)
                for (int e = 0; e < 3; e++)
                {
                    var b = new Bitmap(il.ImageSize.Width, il.ImageSize.Height);
                    using (Graphics g = Graphics.FromImage(b))
                    using (Brush screen = s == 2 ? (Brush)new SolidBrush(Color.FromArgb(0x37, 0x37, 0x5D))
                        : new LinearGradientBrush(new Rectangle(15, 1, 12, 10), s == 3 ? Color.FromArgb(0xE4, 0xE4, 0xE4) : Color.FromArgb(0x97, 0xE4, 0xFF), s == 3 ? Color.FromArgb(0xA6, 0xA6, 0xA6) : Color.FromArgb(0x1E, 0x9A, 0xF5), LinearGradientMode.Vertical))
                    using (var top = new SolidBrush(Color.FromArgb(0xBA, 0xBA, 0xCB)))
                    using (var side = new SolidBrush(Color.FromArgb(0x78, 0x78, 0xCB)))
                    using (var stand = new SolidBrush(Color.FromArgb(0x5C, 0x5C, 0x9C)))
                    {
                        g.ScaleTransform(k, k);
                        if (e > 0)
                        {
                            g.FillRectangle(Brushes.White, 1, 3, 9, 9); g.DrawRectangle(Pens.Gray, 1, 3, 8, 8);
                            g.DrawLine(Pens.Black, 3, 7, 7, 7);
                            if (e == 1) g.DrawLine(Pens.Black, 5, 5, 5, 9);
                        }
                        g.FillRectangle(side, 14, 1, 15, 11); g.FillRectangle(top, 14, 1, 14, 1); g.FillRectangle(top, 14, 1, 1, 10);
                        g.FillRectangle(screen, 15, 2, 12, 8);
                        g.FillRectangle(stand, 20, 12, 3, 2); g.FillRectangle(stand, 17, 14, 9, 1);
                    }
                    il.Images.Add(b);
                }
            var f = new Bitmap(il.ImageSize.Width, il.ImageSize.Height);
            using (Graphics g = Graphics.FromImage(f))
            {
                g.ScaleTransform(k, k);
                g.FillRectangle(Brushes.Goldenrod, 14, 2, 6, 3); g.FillRectangle(Brushes.Gold, 14, 4, 14, 9); g.DrawRectangle(Pens.Goldenrod, 14, 4, 14, 9);
            }
            il.Images.Add(f);
            // 13 - закрытая папка, 14-17 - компьютер, который без входа не показывает даже список папок
            using (Bitmap key = WindowsLock())
            {
                il.Images.Add(WithLock(f, key));
                for (int s = 0; s < 4; s++) il.Images.Add(WithLock((Bitmap)il.Images[s * 3], key));
            }
            // Те же значки с огоньком скорости справа: сначала все с точкой, потом все с полоской
            Bitmap[] plain = il.Images.Cast<Image>().Select(x => (Bitmap)x).ToArray(); icons1 = plain.Length;
            for (int v = 0; v < 2 * Blinker.Looks; v++)
                foreach (Bitmap p in plain)
                    using (var b = new Bitmap(p))
                    {
                        using (Graphics g = Graphics.FromImage(b)) Blinker.InRow(g, 35.5f * k, 8 * k, v >= Blinker.Looks, k, v % Blinker.Looks);
                        il.Images.Add(b);
                    }
            foreach (Bitmap p in plain) p.Dispose();
            return il;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct StockIcon
        {
            public int Size; public IntPtr Icon; public int SysIndex, Index;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetStockIconInfo(int id, uint flags, ref StockIcon info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[] ids, uint count, uint flags);
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);

        // Замочек самой Windows (стандартный значок SIID_LOCK = 47) без пустых полей; null, если его не удалось взять
        static Bitmap WindowsLock()
        {
            try
            {
                var si = new StockIcon { Size = Marshal.SizeOf(typeof(StockIcon)) };
                var h = new IntPtr[1];
                if (SHGetStockIconInfo(47, 0, ref si) != 0 || PrivateExtractIcons(si.Path, si.Index, 48, 48, h, new uint[1], 1, 0) != 1 || h[0] == IntPtr.Zero) return null;
                try
                {
                    using (Icon ic = Icon.FromHandle(h[0]))
                    using (Bitmap all = ic.ToBitmap())
                    {
                        int x0 = 48, y0 = 48, x1 = -1, y1 = -1;
                        for (int y = 0; y < all.Height; y++)
                            for (int x = 0; x < all.Width; x++)
                                if (all.GetPixel(x, y).A > 40) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
                        return x1 < x0 ? null : all.Clone(Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1), PixelFormat.Format32bppArgb);
                    }
                }
                finally { DestroyIcon(h[0]); }
            }
            catch (Exception) { return null; }
        }

        Bitmap WithLock(Bitmap from, Bitmap key)
        {
            var b = new Bitmap(from);
            if (key != null)
                using (Graphics g = Graphics.FromImage(b))
                {
                    float h = 13 * k, w = h * key.Width / key.Height, x = b.Width - w - k, y = b.Height - h - k;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    // тёмный контур, иначе золотой замочек сливается с жёлтой папкой
                    using (var dark = new ImageAttributes())
                    {
                        dark.SetColorMatrix(new ColorMatrix(new[] { new float[5], new float[5], new float[5], new float[] { 0, 0, 0, 1, 0 }, new float[] { 0.3f, 0.18f, 0, 0, 1 } }));
                        for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                                if (dx == 0 != (dy == 0))
                                    g.DrawImage(key, new[] { new PointF(x + dx * k, y + dy * k), new PointF(x + w + dx * k, y + dy * k), new PointF(x + dx * k, y + h + dy * k) }, new RectangleF(0, 0, key.Width, key.Height), GraphicsUnit.Pixel, dark);
                    }
                    g.DrawImage(key, x, y, w, h);
                    return b;
                }
            using (Graphics g = Graphics.FromImage(b))
            using (var edge = new SolidBrush(Color.FromArgb(0x40, 0x30, 0x00)))
            using (var body = new SolidBrush(Color.FromArgb(0xFF, 0xB0, 0x00)))
            using (var arc = new Pen(Color.FromArgb(0x40, 0x40, 0x40), 1.6f))
            {
                g.ScaleTransform(k, k);
                g.FillRectangle(Brushes.White, 19, 5, 11, 11);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawArc(arc, 22, 6, 5, 6, 180, 180); g.DrawLine(arc, 22, 9, 22, 11); g.DrawLine(arc, 27, 9, 27, 11);
                g.SmoothingMode = SmoothingMode.None;
                g.FillRectangle(edge, 20, 10, 9, 6); g.FillRectangle(body, 21, 11, 7, 4); g.FillRectangle(edge, 24, 12, 1, 2);
            }
            return b;
        }

        // ---------- запуск и выход ----------
        /// <summary>Окно целиком на экране, где оно стоит: край не уходит за экран, слишком широкое сужается.</summary>
        static Rectangle Inside(Rectangle r)
        {
            Rectangle a = Screen.FromRectangle(r).WorkingArea;
            int w = Math.Min(r.Width, a.Width), h = Math.Min(r.Height, a.Height);
            return new Rectangle(Math.Max(a.X, Math.Min(r.X, a.Right - w)), Math.Max(a.Y, Math.Min(r.Y, a.Bottom - h)), w, h);
        }

        void OnStart()
        {
            CenterToScreen();      // CenterScreen не срабатывает: окно создано раньше, чем узнало свой размер
            string[] w = set.Window.Split(',');
            int x, y, cx, cy;
            if (w.Length == 5 && int.TryParse(w[0], out x) && int.TryParse(w[1], out y) && int.TryParse(w[2], out cx) && int.TryParse(w[3], out cy))
            {
                Rectangle all = SystemInformation.VirtualScreen; if (cx > all.Width) { cx = all.Width; x = all.X; } if (cy > all.Height) { cy = all.Height; y = all.Y; }      // экран стал меньше
                var r = new Rectangle(x, y, cx, cy);
                // место берём, только если заголовок окна виден на одном из нынешних экранов
                if (Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(x + 50, y + 5, 100, 20)))) Bounds = Inside(r);
                if (w[4] == "1") WindowState = FormWindowState.Maximized;
            }
            if (set.Dark) SetTheme(true, Theme.Parse(set.DarkColor)); else Theme.Apply(this);
            btOnline.Checked = set.OnlyOnline;
            loaded = true;
            Listen();
            tbFrom.Text = set.LastFrom; tbTo.Text = set.LastTo;
            FindNet(false);
            // Сменили кабель, Wi-Fi или VPN: адреса меняются рывками, ждём, пока успокоится
            netTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            netTimer.Tick += delegate { netTimer.Stop(); FindNet(false); if (set.Listen && ears == null) Listen(); else { dhcpBy.Clear(); dhcpSaid = dhcpWhy = ""; ShowDhcp(); AskDhcp(); } };
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetChanged;
            // Другой Wi-Fi может выдать те же адреса, и Windows о смене не скажет: имя сети сверяем сами
            wifiTimer = new System.Windows.Forms.Timer { Interval = 10000 };
            wifiTimer.Tick += delegate
            {
                Settled(); Fresh();
                if (!cbNet.Items.Cast<Adapter>().Any(q => !q.Wired)) return; string was = Signs(cbNet.Items.Cast<Adapter>()); wifiTimer.Stop();
                System.Threading.ThreadPool.QueueUserWorkItem(delegate { string now = was; try { now = Signs(Net.Adapters()); } catch (Exception) { } Ui(() => { wifiTimer.Start(); if (now != was && was == Signs(cbNet.Items.Cast<Adapter>()) && !netTimer.Enabled) netTimer.Start(); }); });
            };
            wifiTimer.Start();
            try
            {
                string note;
                memory.AddRange(Store.LoadMain(out note));
                if (note != null) Warn(note);
            }
            catch (Exception ex) { Warn("Список устройств не прочитан:\n" + Store.FileName + "\n\n" + ex.Message); }
            SyncBase();
            if (set.Watch) Watch();
            if (Elevated && ByChoice) lbStatus.Text = "Программа запущена от имени администратора. Для работы это не нужно, достаточно обычного запуска";
        }

        void OnStop()
        {
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetChanged; if (netTimer != null) netTimer.Dispose(); if (wifiTimer != null) wifiTimer.Dispose();
            if (ears != null) ears.Stop();
            if (scanner != null) scanner.Stop();
            if (sweeper != null) sweeper.Stop();
            DropTray();
            Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            set.Window = string.Join(",", new[] { r.X, r.Y, r.Width, r.Height, WindowState == FormWindowState.Maximized ? 1 : 0 });
            set.Columns = string.Join(",", widths.Select(x => x.ToString()).ToArray());
            set.LastFrom = tbFrom.Text; set.LastTo = tbTo.Text;
            try { set.Save(); } catch (Exception) { }
            if (dirty) SaveList();
        }

        void SaveList()
        {
            try { Store.SaveMain(memory); dirty = false; }
            catch (Exception ex) { Warn("Список устройств не сохранён:\n" + Store.FileName + "\n\n" + ex.Message); }
            var known = new HashSet<Device>(memory); if (devices.RemoveAll(d => !known.Contains(d)) > 0) { whole = false; dropped = true; Rebuild(); }      // удалены в другой копии программы: иначе правка такой строки никуда бы не записалась
        }

        /// <summary>Сканер работает и без установки. Здесь человек ставит его сам, когда захочет.</summary>
        void InstallHere()
        {
            if (dirty) SaveList(); SaveSettings();
            using (var ask = new SetupForm()) { ask.ShowDialog(this); if (ask.Done) Close(); }
        }

        void Warn(string s) { Theme.Say(this, s, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); }

        void UseAdapter(Adapter a)
        {
            if (a == null) return;
            if (lastNet != "" && lastNet != a.Sign) OtherNet(); lastNet = Net.Chosen = a.Sign;      // неважно, сменилась сеть сама или её выбрал человек
            uint f = a.From, l = a.To;
            if (l - f > 1023) { f = a.Ip & 0xFFFFFF00; l = f + 255; }   // большая сеть: предлагаем только свою часть
            tbFrom.Text = Net.ToText(f); tbTo.Text = Net.ToText(l);
            autoRange = tbFrom.Text + "-" + tbTo.Text;
        }

        static string Signs(IEnumerable<Adapter> l) { return string.Join("\n", l.Select(x => x.Sign).ToArray()); }
        void NetChanged(object s, EventArgs e) { Ui(() => { netTimer.Stop(); netTimer.Start(); }); }

        /// <summary>Находит сети этого ПК и подставляет адреса. Диапазон, который человек сузил сам, остаётся, пока он внутри сети; по кнопке "Авто" берётся вся сеть.</summary>
        void FindNet(bool asked)
        {
            List<Adapter> ad = Net.Adapters(); AirMoved(ad);
            string[] now = ad.Select(x => x.ToString()).ToArray(), was = cbNet.Items.Cast<object>().Select(x => x.ToString()).ToArray();
            // Дома и в офисе адреса бывают одинаковые, поэтому сверяем и роутер
            bool same = ad.Select(x => x.Sign).SequenceEqual(cbNet.Items.Cast<Adapter>().Select(x => x.Sign));
            if (same && !asked && now.Length > 0) return;
            string from = tbFrom.Text, to = tbTo.Text, chosen = cbNet.SelectedItem == null ? "" : cbNet.SelectedItem.ToString();
            uint a, b; var picked = cbNet.SelectedItem as Adapter;
            // До 1.18.4 вся сеть записывалась как .1 - .254: это не выбор человека, берём её по-новому
            if (!asked && Net.TryParse(from, out a) && Net.TryParse(to, out b) && ad.Any(x => x.Contains(a) && a == (x.Last - x.First > 1022 ? (x.Ip & 0xFFFFFF00) + 1 : x.First) && b == (x.Last - x.First > 1022 ? (x.Ip & 0xFFFFFF00) + 254 : x.Last))) autoRange = from + "-" + to;
            Adapter hand = !asked && from + "-" + to != autoRange && Net.TryParse(from, out a) && Net.TryParse(to, out b) ? ad.Where(x => x.Contains(a) && x.Contains(b)).OrderByDescending(x => picked != null && x.Id == picked.Id).FirstOrDefault() : null;      // адреса подходят двум картам - остаёмся на выбранной
            // Чужая сеть за роутером, вписанная руками во время работы: не трогаем, сканирует человек именно её
            bool far = hand == null && !asked && was.Length > 0 && autoRange != "" && from + "-" + to != autoRange && Net.TryParse(from, out a) && Net.TryParse(to, out b) && b >= a;
            cbNet.Items.Clear(); cbNet.Items.AddRange(ad.Cast<object>().ToArray());
            if (ad.Count == 0) { lbStatus.Text = "Сеть не найдена: подключите кабель или Wi-Fi, адреса подставятся сами"; return; }
            // Сеть, выбранную человеком, не меняем, пока она есть; кнопка "Авто" возвращает ту, через которую идёт интернет
            // Той же карте выдали другой адрес - остаёмся на ней, если только она не потеряла выход в интернет
            int i = hand != null ? ad.IndexOf(hand) : asked ? 0 : Array.IndexOf(now, chosen);
            if (i < 0 && picked != null) i = ad.FindIndex(x => x.Id == picked.Id && (x.HasGateway || !picked.HasGateway)); if (i < 0) i = 0;
            cbNet.SelectedIndex = i; UseAdapter(ad[i]);
            string whole = autoRange;
            if (hand != null || far) { tbFrom.Text = from; tbTo.Text = to; }
            bool part = (hand != null || far) && from + "-" + to != whole;
            lbStatus.Text = part ? "Адреса оставлены те, что вы выбрали сами. Вся сеть - кнопка \"Авто\""
                : "Ваша сеть определена: " + ad[i].Name + ", " + tbFrom.Text + " - " + tbTo.Text + (ad[i].Last - ad[i].First > 1022 ? " (сеть большая, взята ваша часть)" : "") + (ad.Count > 1 ? ". Другие сети - в списке \"Сеть\"" : "") + ". Нажмите \"Сканировать\" (F5)";
        }

        string lastNet = "";      // сеть, которая была выбрана в последний раз
        // Компьютер перешёл в другую сеть: с прежней её не сравниваем, слежение начинается с полного сканирования
        void OtherNet()
        {
            era++; turn++; DropAir(); if (pacing) lbStatus.Text = "Замер скорости остановлен"; paceRun++; Pacing(false); btPace.Enabled = false; if (sweeper != null) sweeper.Stop(); if (scanner != null) scanner.Stop(); clash = new Clash(); scannedOnce = false; if (set.Watch) watchNext = DateTime.Now.AddSeconds(3);      // замер шёл по адресам прежней сети
            foreach (Device d in devices.Union(memory)) { d.Online = d.Checked = d.Expanded = false; d.DropShares(); }      // в другой сети под этими адресами чужие устройства
            whole = false; Pulse.Start(true); tinted = false; Tint(); lights.Look(false);      // огоньки были об устройствах прежней сети
            warned.Clear(); tipsNow = new List<Tip>(); warnRow.Visible = false; CountTips(null); Rebuild();      // предупреждения были о прежней сети
        }
        void DropAir() { airTurn++; air = null; airTime = DateTime.MinValue; airChosen = ""; airText.Text = ""; airAsk.Visible = airNet.Visible = netPanel.Visible = netSplit.Visible = false; NetCard(); if (tabs.Current == TabAir) CheckAir(); }
        volatile int airTurn; string lastAir;      // растёт со сменой Wi-Fi, в том числе когда выбрана сеть по кабелю
        void AirMoved(List<Adapter> ad) { string s = Net.AirSign(ad); if (lastAir != null && s != lastAir) { DropAir(); tipsNow = new List<Tip>(); CountTips(null); } lastAir = s; }
        volatile int turn;      // растёт только со сменой сети. Имени сети мало: можно уйти в другую и вернуться
        volatile int era; int scanEra;      // растёт с каждым сканированием и сменой сети: ответ, начатый раньше, уже не годится
        Adapter scanNet;      // через какую сеть оно идёт: в списке за это время могут выбрать другую
        HashSet<uint> scanIps = new HashSet<uint>();      // адреса, которые действительно проверяет полное сканирование

        // ---------- сканирование ----------
        /// <summary>Вся выбранная сеть без окон и смены вкладок: сканирование начинает слежение, а не человек.</summary>
        void ScanQuiet() { uint a, b; if (Net.TryParse(tbFrom.Text, out a) && Net.TryParse(tbTo.Text, out b) && b >= a && b - a <= 4095) ScanRange(a, b, true); }

        void StartScan()
        {
            if (tabs.Current == TabPlug) { ShowPlugs(); return; }
            if (tabs.Current == TabBlue) { ScanBlue(); return; }       // на своей вкладке обновляется только своё
            if (tabs.Current == TabAir) CheckAir();
            uint a, b;
            if (!Net.TryParse(tbFrom.Text, out a)) { Warn("Начало диапазона: нужен адрес вида 192.168.1.0"); tbFrom.Focus(); return; }
            if (!Net.TryParse(tbTo.Text, out b)) { Warn("Конец диапазона: нужен адрес вида 192.168.1.255"); tbTo.Focus(); return; }
            if (b < a) { Warn("Конец диапазона меньше начала"); return; }
            if (b - a > 4095) { Warn("Слишком большой диапазон: не больше 4096 адресов за раз"); return; }
            ScanRange(a, b, false);
        }
        void ScanRange(uint a, uint b, bool quiet)
        {
            if (scanner != null) return;
            var ips = new List<uint>(); List<Adapter> mine = Net.Adapters(); var net = cbNet.SelectedItem as Adapter;
            if (net != null && net.Contains(a) && net.Contains(b)) mine = new List<Adapter> { net }; scanNet = net;      // у другой карты маска может быть иной, и служебные адреса тоже
            for (uint i = 0; i <= b - a; i++) if (!mine.Any(x => x.Service(a + i))) ips.Add(a + i);      // адрес сети и общий адрес: устройств там нет
            if (ips.Count == 0) { if (!quiet) Warn("Это служебный адрес сети, устройств на нём не бывает"); return; }
            if (scanFrom != ips[0] || scanTo != ips[ips.Count - 1]) scannedOnce = false;      // эти адреса целиком ещё не смотрели
            scanIps = new HashSet<uint>(ips); scanFrom = ips[0]; scanTo = ips[ips.Count - 1];      // снимки прежних версий (.1 - .254) остаются сравнимы
            Run(ips, true);
        }

        Control[] strips;      // полосы окна снизу вверх
        /// <summary>Скрытая полоса, когда её показывают, встаёт не на своё место: Windows Forms меняет порядок. Возвращаем.</summary>
        void Stack()
        {
            Control p = tabs.Parent; if (p == null) return; int[] at = strips.Select(c => p.Controls.GetChildIndex(c)).ToArray();
            if (Enumerable.Range(1, at.Length - 1).All(i => at[i] > at[i - 1])) return;
            p.SuspendLayout(); foreach (Control c in strips) p.Controls.SetChildIndex(c, p.Controls.Count - 1); p.ResumeLayout(true);
        }

        void ShowTab()
        {
            int t = tabs.Current;
            list.Visible = t < TabBlue; bluePanel.Visible = t == TabBlue; plugPanel.Visible = t == TabPlug; shotPane.Visible = t == TabShots; airPanel.Visible = t == TabAir; netPanel.Visible = netSplit.Visible = t == TabAir && air != null && air.Count > 0; tabNote.Visible = t == TabAir || t == TabWire; Stack(); ShareLook();
            if (card.Key != null && (card.Key is Device ? t >= TabBlue : t != cardTab)) HideCard();
            Rebuild();
            if (t == TabPlug) ShowPlugs();
            if (t == TabShots) shotPane.Reload(false);
            if (!loaded) return;
            if (t == TabBlue && !blueDone) ScanBlue();
            if (t == TabAir && airTime == DateTime.MinValue) CheckAir();
        }

        // Как подключено устройство: номер вкладки или 0 - понять не удалось
        static int LinkTab(Device d) { string l = Kind.Link(d); return l == "Wi-Fi" ? TabAir : l == "кабель" ? TabWire : 0; }

        void ShowTabs()
        {
            int a = 0, b = 0, all = devices.Count;
            foreach (Device d in devices) { int t = LinkTab(d); if (t == TabAir) a++; else if (t == TabWire) b++; }
            tabs.Count(0, all == 0 ? -1 : all); tabs.Count(TabAir, all == 0 ? -1 : a); tabs.Count(TabWire, all == 0 ? -1 : b);
            tabNote.Text = all == 0 ? "Нажмите \"Сканировать\" (F5), чтобы узнать, кто в сети"
                : "Кабель или Wi-Fi, определено по скорости ответа и типу устройства." + (all == a + b ? "" : " Не удалось понять: " + (all - a - b) + ", они только на вкладке \"Все\".");
        }

        void CheckAir()
        {
            if (airBusy) return;
            airBusy = true; airGo.Enabled = false; AirSay("Слушаю эфир Wi-Fi, от 10 до 20 секунд..."); int at = airTurn;
            new Thread(() =>
            {
                List<Bss> found = null; string on = "", err = "";
                try { found = Air.Listen(out on, out err); } catch (Exception ex) { err = ex.Message; }
                Ui(() => { airBusy = false; airGo.Enabled = true; if (at == airTurn) FillAir(found, on, err); else if (tabs.Current == TabAir) CheckAir(); });      // пока слушали, компьютер перешёл в другую сеть
            }) { IsBackground = true, Name = "wifi" }.Start();
        }

        void FillAir(List<Bss> found, string on, string err)
        {
            bool ok = err == "" && found != null;
            air = ok ? found : null; airTime = DateTime.Now;
            airAsk.Visible = airNet.Visible = ok; netPanel.Visible = netSplit.Visible = ok && found.Count > 0 && tabs.Current == TabAir; Stack();
            if (!ok) { NetCard(); AirSay(err); return; }
            string own = airChosen != "" && found.Any(b => b.Ssid == airChosen) ? airChosen
                : Air.Own(found, on, devices.Where(d => d.Online).Select(d => Net.ParseMac(d.Mac)).Where(m => m != null).Select(m => m.Aggregate(0UL, (a, x) => a << 8 | x)));
            airFill = true;
            airNet.Items.Clear();
            foreach (string s in found.Where(b => b.Ssid != "").OrderByDescending(b => b.Rssi).Select(b => b.Ssid).Distinct()) airNet.Items.Add(s);
            airNet.SelectedIndex = own == "" ? -1 : airNet.Items.IndexOf(own);
            airFill = false;
            ShowAir();
        }

        /// <summary>Поля ввода сами не переводятся: в них бывает текст человека.</summary>
        void AirSay(string s) { airText.Text = Lang.Lines(s); }

        // Высота по тексту, чтобы совет был виден целиком, но таблице осталось место
        void FitAir()
        {
            if (airText.ClientSize.Width < 50) return;
            int need = TextRenderer.MeasureText(airText.Text + "\r\n ", airText.Font, new Size(airText.ClientSize.Width - (int)(8 * k), 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
            airPanel.Height = airTop.Height + Math.Min(need, Math.Max((int)(60 * k), ClientSize.Height / 3));
        }

        // Карточка сети: точка та же, если тот же её адрес; канал мог смениться
        void NetCard()
        {
            Bss old = card.Key as Bss; if (old == null) return; Bss now = air == null ? null : air.Where(b => b.Mac == old.Mac).OrderBy(b => b.Mhz != old.Mhz).FirstOrDefault();
            if (now != null) FillCard(now); else HideCard();
        }

        void ShowNets()
        {
            if (air == null) return; string own = airNet.SelectedItem as string ?? "";
            netLinks.Clear(); netList.BeginUpdate(); netList.Items.Clear();
            foreach (Bss b in Bss.Sorted(air, own, netCol, netDown))
            {
                Bss x = b; var it = new ListViewItem(Enumerable.Range(0, Bss.Heads.Length).Select(i => x.Cell(i)).ToArray()) { Tag = b };
                if (own != "" && b.Ssid == own) { it.BackColor = Theme.Mix(netList.BackColor, TabColor.Get(TabAir), 0.4); it.ForeColor = Theme.On(it.BackColor); }
                netList.Items.Add(netLinks.Mark(it));
            }
            netList.EndUpdate(); NetCard();
            netHead.Text = "Сети Wi-Fi вокруг: " + air.Count + ". " + (own == "" ? "" : "Цветом выделена сеть из списка \"Ваша сеть\". ") + "Пустая ячейка: данных нет.";
            if (!netMoved) netPanel.Height = netHead.Height + Math.Min((int)((28 + 19 * air.Count + 20) * k), Math.Max((int)(110 * k), ClientSize.Height / 3));
        }

        void ShowAir()
        {
            if (air == null) return; ShowNets();
            List<Bss> copy = air.Select(b => b.Copy()).ToList();
            string s = airNet.SelectedIndex < 0 ? "" : Air.Advise(copy, airNet.SelectedItem as string ?? "");
            AirSay(s == "" ? Air.Silent(air, airNet.SelectedItem as string ?? "")
                : s + (s.Contains("переключите") && airNet.Items.Count > 1 ? "\r\n\r\nЕсли в доме несколько своих сетей, меняйте канал у одной, а потом нажмите \"Проверить каналы\" снова: иначе обе могут оказаться на одном канале." : "") + "\r\n\r\nПроверено в " + Dates.Time(airTime) + " с места, где стоит этот компьютер. Обстановка меняется: если рядом появятся новые мощные сети Wi-Fi или соседи сменят канал, проверьте ещё раз. Канал меняют в настройках роутера или точки доступа.");
        }

        bool loaded;

        // ---------- кто подключается: слушаем запросы адреса, пока программа открыта ----------
        readonly ToolStripMenuItem listenItem = new ToolStripMenuItem("Слушать, кто подключается к сети") { ToolTipText = Lang.T("Подключаясь, устройство называет имя и тип системы. Для этого сканер открывает в брандмауэре два нужных ему порта, а при выходе сам их закрывает. Бывает, что роутер забирает такие запросы себе, тогда сканер их не услышит") };
        readonly Dictionary<string, DhcpTip> tips = new Dictionary<string, DhcpTip>();
        Ears ears;

        void Listen()
        {
            if (ears != null) { ears.Stop(); ears = null; }
            listenItem.Checked = set.Listen; listenItem.Text = "Слушать, кто подключается к сети";
            dhcpBy.Clear(); dhcpSaid = ""; dhcpWhy = set.Listen ? "" : "выключено в меню Сканирование: \"Слушать, кто подключается к сети\""; ShowDhcp();
            if (!set.Listen) return;
            var e = new Ears(); ears = e;
            e.Start(t => Ui(() => { if (ears == e) OnTip(t); }), (ok, why) => Ui(() =>
            {
                if (ears != e) return;
                if (ok) AskDhcp();
                else { ears = null; dhcpWhy = why; ShowDhcp(); listenItem.Checked = false; listenItem.Text = "Слушать, кто подключается к сети (не вышло: " + why + ")"; }
            }));
        }

        void OnTip(DhcpTip t)
        {
            if (tips.Count > 2000) tips.Clear();      // поток поддельных запросов не должен съесть память
            DhcpTip was;
            if (tips.TryGetValue(t.Mac, out was) && was.Text == t.Text) return;      // устройство повторяет запрос несколько раз
            tips[t.Mac] = t;
            List<Device> mine = devices.Union(memory).Where(x => x.Mac == t.Mac).ToList();
            foreach (Device d in mine) { ApplyTip(d, t); dirty = true; }
            if (mine.Count > 0) Rebuild();
            if (set.Watch && scannedOnce && mine.Count == 0 && watchNext > DateTime.Now.AddSeconds(5)) watchNext = DateTime.Now.AddSeconds(5);      // новый: смотрим сразу, не дожидаясь пяти минут
            if (scanner != null) return;
            Device about = mine.FirstOrDefault() ?? new Device { Mac = t.Mac, HostName = t.Name, Dhcp = t.Text };
            string who = about.CustomName != "" ? about.CustomName : string.Join(", ", new[] { about.HostName, Kind.Guess(about) }.Where(x => x != "").ToArray());
            lbStatus.Text = Dates.Time(DateTime.Now) + " подключается: " + (who == "" ? Macs.Show(t.Mac) : who) + (mine.Count == 0 ? ". Такого в списке ещё не было, просканируйте сеть (F5)" : "");
        }

        static void ApplyTip(Device d, DhcpTip t)
        {
            if (t.Text != "") d.Dhcp = t.Text;
            if (d.HostName == "") d.HostName = t.Name;
        }

        void ScanBlue()
        {
            if (blueBusy) return;
            blueBusy = blueDone = true;
            blueHead.Text = "Bluetooth: ищу устройства рядом, около 12 секунд...";
            new Thread(() =>
            {
                List<BtItem> found = null; string err = "", own = "";
                try { if (Bt.Available()) { own = Bt.Own(); found = Bt.Scan(); } } catch (Exception ex) { err = ex.Message; }
                Ui(() => { blueOwn = own; blueBusy = false; FillBlue(found, err); });
            }) { IsBackground = true, Name = "bluetooth" }.Start();
        }

        List<BtItem> lastBlue = new List<BtItem>();
        readonly ContextMenuStrip blueMenu = new ContextMenuStrip();
        readonly Dictionary<ulong, string> asked = new Dictionary<ulong, string>();     // ответы за этот запуск

        BtItem BluePick() { return blue.SelectedIndices.Count == 1 ? blue.SelectedItems[0].Tag as BtItem : null; }
        static bool CanAsk(BtItem x) { return x.Le && x.Maker == "Apple" && !x.Guess.StartsWith("наушники") && !x.Guess.StartsWith("метка"); }

        void AskModel()
        {
            BtItem x = BluePick();
            if (x == null || blueBusy) return;
            if (!CanAsk(x)) { blueHead.Text = "Bluetooth: модель можно спросить только у iPhone, iPad, Mac и часов Apple."; return; }
            blueBusy = true; blueHead.Text = "Bluetooth: спрашиваю модель у " + Macs.Show(x.AddressText) + ", до 30 секунд...";
            new Thread(() =>
            {
                string m = "";
                try { m = AppleModel.Ask(x.Address); } catch (Exception) { }      // ушло, спит или не отвечает
                Ui(() =>
                {
                    blueBusy = false;
                    if (m != "") { asked[x.Address] = m; x.Guess = m; } Bt.Tell(x); ShowBlueRows();
                    blueHead.Text = m != "" ? "Bluetooth: " + Macs.Show(x.AddressText) + " ответило, модель: " + m : "Bluetooth: " + Macs.Show(x.AddressText) + " не ответило. Разблокируйте устройство рядом с компьютером, обновите список и спросите ещё раз.";
                });
            }) { IsBackground = true, Name = "bluetooth model" }.Start();
        }

        bool blueOk;      // последний поиск Bluetooth удался: ничего не слышно - это тоже ответ
        bool Twins() { bool n = blueOk && Bt.Twins(lastBlue, devices); ShowBlueRows(); return n; }

        void FillBlue(List<BtItem> found, string err)
        {
            lastBlue = found ?? new List<BtItem>(); blueOk = found != null;
            tabs.Count(TabBlue, found == null ? -1 : found.Count);
            string was; foreach (BtItem b in lastBlue) if (asked.TryGetValue(b.Address, out was)) b.Guess = was;
            if (scanner == null) { if (Twins()) SaveList(); } else ShowBlueRows();
            blueHead.Text = err != "" ? "Bluetooth: ошибка. " + err
                : found == null ? NoBlue(Bt.HasModule(Bt.Modules()))
                : "Bluetooth рядом: " + found.Count + ". " + (blueOwn == "" ? "" : "Модуль этого компьютера: Bluetooth " + blueOwn + ". ") + "Здесь видна и техника соседей и прохожих: если её видно, это не значит, что она подключена к вам. У телефонов, часов и меток адрес меняется для защиты от слежки. Модель iPhone: правая кнопка на строке.";
        }

        static string NoBlue(bool module)
        {
            return module ? "Bluetooth на этом компьютере выключен. Включить можно в Параметрах Windows (Устройства, Bluetooth) или в Диспетчере устройств."
                : "Модуль Bluetooth не обнаружен. Чтобы видеть устройства Bluetooth, нужен компьютер с ним или USB-адаптер Bluetooth.";
        }

        // Всё, что вставлено в USB этого компьютера. Обычно миллисекунды, но неисправный разветвитель может молчать долго, поэтому не в потоке окна
        List<UsbItem> lastPlugs = new List<UsbItem>(); bool plugBusy;
        void ShowPlugs()
        {
            if (plugBusy) return; plugBusy = true;
            new Thread(() =>
            {
                List<UsbItem> l; string err = ""; try { l = Receivers.All(); } catch (Exception ex) { l = new List<UsbItem>(); err = ex.Message; }
                Ui(() => { plugBusy = false; FillPlugs(l, err); });
            }) { IsBackground = true, Name = "usb" }.Start();
        }
        void FillPlugs(List<UsbItem> l, string err)
        {
            lastPlugs = l; plugLinks.Clear(); plugs.BeginUpdate(); plugs.Items.Clear();
            foreach (UsbItem u in l)
            {
                ListViewItem it = plugLinks.Mark(new ListViewItem(new[] { u.NameText, u.WhatText, u.Maker, Lang.T(u.Version), Lang.T(u.RateText), u.Code }) { Tag = u });
                if (u.Slow) it.SubItems[4].ForeColor = Theme.Warm;
                plugs.Items.Add(it);
            }
            plugs.EndUpdate(); UsbItem old = card.Key as UsbItem, now = old == null ? null : l.FirstOrDefault(u => u.Code == old.Code && u.Serial == old.Serial && u.Driver == old.Driver);
            if (now != null) FillCard(now); else if (old != null) HideCard();
            tabs.Count(TabPlug, l.Count);
            plugHead.Text = err != "" ? "Не удалось прочитать список USB. " + err
                : "Подключено к USB этого компьютера: " + l.Count + "." + (l.Any(u => u.Slow) ? " Работают медленнее, чем умеют: " + l.Count(u => u.Slow) + "." : "");
        }

        void ShowBlueRows()
        {
            blueLinks.Clear(); blue.BeginUpdate();
            blue.Items.Clear();
            foreach (BtItem x in lastBlue)
                blue.Items.Add(blueLinks.Mark(new ListViewItem(new[] { x.Name == "" ? Lang.T("(без имени)") : x.Name, Lang.T(Kind.Up(x.Guess)), x.Maker, Lang.T(x.Version), Lang.T(x.SignalText), Lang.T(x.StateText), x.Twin == "" ? "" : Lang.T("вероятно,") + " " + x.Twin, Macs.Show(x.AddressText) }) { Tag = x }));
            blue.EndUpdate(); BtItem old = card.Key as BtItem, now = old == null ? null : lastBlue.FirstOrDefault(x => x.Address == old.Address);
            if (now != null) FillCard(now); else if (old != null) HideCard();
        }

        void Run(List<uint> ips, bool range)
        {
            if (range) ScanBlue();
            if (scanner != null) return;
            if (range) whole = dropped = false;
            scanEra = ++era; if (sweeper != null) sweeper.Stop(); late.Clear();
            paceRun++; Pacing(false); btPace.Enabled = false;      // замер скорости уступает место сканированию
            if (range) { paced = false; foreach (Device d in devices) d.Path = ""; }      // прежние числа к новому сканированию не относятся
            rangeScan = range; seen.Clear(); nets = Net.Adapters();
            Kind.Refresh();
            if (range)
            {
                foreach (Device d in devices.Where(x => !scanIps.Contains(x.Ip))) d.Online = d.Checked = false;      // в памяти остаются, но в сети ли они, уже не знаем
                devices.RemoveAll(d => d.Ip < scanFrom || d.Ip > scanTo);   // другой диапазон: прежняя сеть из таблицы уходит
                foreach (Device d in devices) d.IsNew = false;
                Rebuild();
            }
            var sc = new Scanner(set);
            sc.Found += r => Ui(() => OnFound(sc, r));
            sc.Detailed += r => Ui(() => OnDetailed(sc, r));
            sc.Finished += stopped => Ui(() => OnFinished(sc, stopped));
            scanner = sc;
            btScan.Text = "Остановить"; btScan.Image = icoStop;
            bar.Value = 0; etaEnd = 0; lbLeft.Text = "0%"; barRow.Visible = true; scanTime.Restart(); timer.Start(); blink.Start(); ShowCount(); if (range) tinted = false; Tint();
            sc.Start(ips, range);
            if (range) AskDhcp();
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); }
            catch (InvalidOperationException) { }   // окно закрыли во время сканирования
        }

        void StopScan() { if (scanner != null) { scanner.Stop(); lbStatus.Text = "Останавливаю..."; } }

        List<Adapter> nets = new List<Adapter>();      // сети этого ПК на время сканирования
        /// <summary>Проверяется ли этот адрес сейчас. О непроверенном нельзя сказать, что он молчит.</summary>
        bool Asked(uint ip) { return rangeScan ? scanIps.Contains(ip) : watchRun ? swept.Contains(ip) : rescanned.Contains(ip); }

        void OnFound(Scanner sc, HostResult r)
        {
            if (sc != scanner || scanEra != era) return;      // компьютер уже в другой сети
            seen.Add(r.Ip);
            Device d = devices.FirstOrDefault(x => x.Ip == r.Ip && x.Mac == r.Mac) ?? devices.FirstOrDefault(x => x.Ip == r.Ip && x.Mac == "")
                // MAC не виден за роутером: там под тем же адресом может быть другое устройство. В своей сети это оно же
                ?? (r.Mac == "" && nets.Any(a => a.Contains(r.Ip)) ? devices.FirstOrDefault(x => x.Ip == r.Ip) : null);
            // Этот адрес с этим MAC уже записан: берём его запись, а не переселяем сюда другой адрес той же карты
            if (d == null && r.Mac != "" && !memory.Any(x => x.Ip == r.Ip && x.Mac == r.Mac))
            {
                // То же устройство с новым адресом. Если его прежний адрес тоже отвечает, это второй адрес той же карты.
                // Прежний адрес ещё проверяется - решим в конце сканирования (Moved). Тихий обход к этому времени уже закончен
                Device moved = devices.FirstOrDefault(x => x.Mac == r.Mac && !seen.Contains(x.Ip) && (Asked(x.Ip) ? watchRun : !x.Online));
                if (moved != null) { moved.Ip = r.Ip; moved.DropShares(); d = moved; }
            }
            if (d == null)
            {
                // Из памяти берём только имя и комментарий, остальное сканирование определит заново.
                // По одному IP узнаём лишь там, где MAC не виден: в чужой сети под тем же адресом другое устройство.
                // Прежний адрес ещё проверяется - запись о нём не трогаем, он может ответить позже (Moved)
                d = memory.Where(x => !devices.Contains(x) && (r.Mac != "" ? x.Mac == r.Mac && (x.Ip == r.Ip || !seen.Contains(x.Ip) && (rangeScan && !Asked(x.Ip) || watchRun)) : x.Mac == "" && x.Ip == r.Ip)).OrderByDescending(x => x.Ip == r.Ip).FirstOrDefault();
                if (d != null) { d.Ip = r.Ip; Forget(d, r.Mac != ""); devices.Add(d); }      // в late не идёт: запись уже своя, сливать её с другим адресом той же карты нельзя
            }
            if (d == null)
            {
                Device twin = r.Mac == "" ? null : memory.FirstOrDefault(x => x.Mac == r.Mac);
                d = new Device { Ip = r.Ip, Fresh = twin == null, FirstSeen = twin == null ? DateTime.Now : twin.FirstSeen };
                if (twin != null) { d.CustomName = twin.CustomName; d.Comment = twin.Comment; d.Place = twin.Place; d.What = twin.What; d.Brand = twin.Brand; d.Model = twin.Model; d.Not = twin.Not; }
                devices.Add(d); memory.Add(d); if (twin != null) late.Add(d);
            }
            foreach (Device o in devices) if (o != d && o.Ip == r.Ip) o.Online = false;   // адрес теперь у другого устройства
            if (r.Mac != "") d.Mac = r.Mac;
            DhcpTip tipHeard;
            if (d.Mac != "" && tips.TryGetValue(d.Mac, out tipHeard)) ApplyTip(d, tipHeard);
            See(d); d.Ping = r.Ping; CheckClash(r.Ip, r.Mac);
            if (!memory.Contains(d)) memory.Add(d);
            dirty = true;
            Rebuild();
        }

        readonly HashSet<Device> late = new HashSet<Device>();      // новые адреса уже известных устройств
        // Прежний адрес так и не ответил: это не второй адрес, а переезд. Две строки сливаются в одну
        void Moved()
        {
            foreach (Device n in late)
            {
                Device old = devices.Union(memory).FirstOrDefault(x => x != n && x.Mac == n.Mac && !late.Contains(x) && !seen.Contains(x.Ip) && Asked(x.Ip)); if (old == null) continue;
                Store.Follow(n, old); devices.Remove(old); memory.Remove(old);
            }
            late.Clear();
        }

        void OnDetailed(Scanner sc, HostResult r)
        {
            if (sc != scanner || scanEra != era || !r.Detailed) return;
            Device d = devices.FirstOrDefault(x => x.Ip == r.Ip && x.Online);
            if (d == null) return;
            Apply(d, r);
            Rebuild();
        }

        // Не ответило на этот раз на вопрос "кто ты" - остаётся прежний ответ того же устройства
        static void Apply(Device d, HostResult r)
        {
            d.Probed = DateTime.Now; d.Ping = r.Ping; d.Lag = r.Lag; d.Ports = r.Ports; d.AppleHint = r.AppleHint; d.TvPorts = r.TvPorts;
            if (r.Says != "") { d.Says = r.Says; d.SaysModel = r.SaysModel; }
            if (r.Web != "") d.Web = r.Web;
            if (r.Services.Count > 0) d.Services = r.Services;
            if (r.Ttl > 0) d.Ttl = r.Ttl;
            if (r.Odd != null) d.Odd = r.Odd;
            if (!d.Ports.Contains(445)) d.DropShares();
            else if (d.Shares.Count == 0 && d.ShareNote == "") d.ShareNote = Device.Unread;
            if (!string.IsNullOrEmpty(r.HostName)) d.HostName = r.HostName;
        }

        // Три мягкие ноты вверх. Свой звук, а не системный: звуковая схема Windows бывает пустой
        System.Media.SoundPlayer bell;
        void Chime()
        {
            try
            {
                if (bell == null)
                {
                    const int rate = 22050; int n = (int)(rate * 1.5); var m = new MemoryStream(); var w = new BinaryWriter(m);
                    w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
                    double[] note = { 659.25, 783.99, 1046.5 };
                    for (int i = 0; i < n; i++)
                    {
                        double v = 0; for (int j = 0; j < note.Length; j++) { double t = i / (double)rate - j * 0.17; if (t > 0) v += Math.Min(1, t * 200) * Math.Exp(-t * 4.5) * (Math.Sin(2 * Math.PI * note[j] * t) + 0.25 * Math.Sin(4 * Math.PI * note[j] * t)); }
                        w.Write((short)(v * Math.Min(1, (n - i) / 400.0) * 11000));
                    }
                    w.Flush(); m.Position = 0; bell = new System.Media.SoundPlayer(m);
                }
                bell.Stream.Position = 0; bell.Play();
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }      // нет звуковой карты - просто тихо
        }

        void OnFinished(Scanner sc, bool stopped)
        {
            if (sc != scanner) return;
            bool moved = scanEra != era; if (moved) stopped = true;      // сеть сменилась: результат относится к прежней
            scanner = null; timer.Stop(); if (set.Chime && rangeScan && !stopped) Chime(); if (rangeScan) whole = !stopped && !dropped && scanNet != null && scanFrom <= scanNet.First && scanTo >= scanNet.Last && scanNet.Last - scanNet.First < 4096 && Enumerable.Range(0, (int)(scanNet.Last - scanNet.First) + 1).All(i => scanIps.Contains(scanNet.First + (uint)i));
            btScan.Text = "Сканировать"; btScan.Image = icoPlay; barRow.Visible = false;
            if (!stopped) Moved(); late.Clear();
            if (!stopped)
                foreach (Device d in devices)
                    if (!seen.Contains(d.Ip) && (!rangeScan ? rescanned.Contains(d.Ip) : scanIps.Contains(d.Ip))) { d.Online = false; d.Checked = true; }
            rescanned.Clear();
            // Новое выделяем, только если сеть знакомая. Когда незнакомого больше, чем знакомого, это другая сеть, и выделять всё подряд незачем.
            List<Device> fresh = devices.Where(x => x.Fresh).ToList();
            bool home = devices.Count(x => x.Online && !x.Fresh) >= fresh.Count;
            foreach (Device x in fresh) { x.IsNew = home; x.Fresh = false; }
            Twins(); SaveList(); CheckSwitches(); Rebuild(); AfterScan(fresh, home, stopped); if (moved && set.Watch) watchNext = DateTime.Now.AddSeconds(3);
            string kept = rangeScan && !stopped ? KeepScan(sc.Ports) : "";
            if (rangeScan && !stopped) { int at = era; ReadSwitches(() => { if (at == era) QuickTips(); }); }
            btPace.Enabled = Pace.Where(devices) != null; if (rangeScan && !stopped && set.PaceAfter) MeasureSpeed(true);
            int off = devices.Count(x => !x.Online && x.Checked), un = devices.Count(x => !x.Online && !x.Checked), nw = devices.Count(x => x.IsNew && x.Online);
            lbStatus.Text = (stopped ? "Остановлено. " : "Готово " + Dates.Time(DateTime.Now) + ". ") +
                "Не в сети: " + off + (un > 0 ? ", не проверено: " + un : "") + (nw > 0 ? ", новых: " + nw : "") + kept +
                (Oui.IsOld ? ". База MAC устарела: Справка, Обновить базу производителей" : "");
            if (pacing) paceBefore = lbStatus.Text; Settled();
        }

        /// <summary>Всё, что может назвать человека или его технику: эти слова убираются из описания сбоя. Вызывается из любого потока.</summary>
        internal List<string> Names()
        {
            var l = new List<string> { set.SshUser, set.BaseDir, airChosen }; List<Bss> wifi = air; List<BtItem> blue = lastBlue; List<Switch> sw = switches;
            foreach (Device d in devices.ToArray().Concat(memory.ToArray()))
            {
                l.AddRange(new[] { d.HostName, d.HostName.Split('.')[0], d.CustomName, d.Comment, d.Place, d.BlueName, d.Says, d.Web, d.Dhcp, d.Dhcp.Split(",".ToCharArray())[0] });
                l.AddRange(d.Shares.ToArray());
            }
            if (wifi != null) l.AddRange(wifi.ToArray().Select(b => b.Ssid));
            if (blue != null) l.AddRange(blue.ToArray().Select(b => b.Name));
            foreach (Switch s in sw.ToArray()) { l.Add(s.Name); l.AddRange(s.Ports.ToArray().SelectMany(p => new[] { p.Label, p.Neighbor })); }
            return l;
        }

        /// <summary>Полное сканирование сохраняется само, чтобы потом сравнить его с другим.</summary>
        string KeepScan(List<int> ports)
        {
            Adapter a = scanNet; uint gate = a != null && a.HasGateway ? a.Gateway : 0;
            btDiff.Text = "Сравнить"; btDiff.ToolTipText = Theme.Fold(Lang.T(DiffTip));
            try
            {
                var now = new Shot(devices.Where(d => seen.Contains(d.Ip) && scanIps.Contains(d.Ip)), scanFrom, scanTo, gate, ports); if (now.Items.Count == 0) return "";
                now.Save(); if (tabs.Current == TabShots) shotPane.Reload(true);
                // Сколько изменилось с прошлого раза в этой же сети
                Shot was = Shot.Files().Where(f => f != now.Path).Take(30).Select(f => Shot.Load(f)).FirstOrDefault(s => s != null && s.Same(now));
                if (was != null)
                {
                    int n = Diff.Find(was, now).Count(d => d.Kind != Change.Same); if (n > 0) btDiff.Text = "Сравнить (" + n + ")";
                    btDiff.ToolTipText = Theme.Fold(Lang.T((n == 0 ? "Ничего не изменилось" : "Изменений: " + n) + " с прошлого сканирования (" + Dates.Exact(was.When) + ").\n" + DiffTip));
                }
                return ". Снимок сохранён";
            }
            // Флешка заполнена или вынута: само сканирование от этого не хуже, но человек должен знать, что сравнивать будет не с чем
            catch (UnauthorizedAccessException) { return ". Снимок НЕ сохранён: в папку программы нельзя писать"; } catch (IOException) { return ". Снимок НЕ сохранён: диск заполнен или недоступен"; }
        }
        void CompareScans()
        {
            tabs.Current = TabShots; shotPane.Reload(true);
        }

        // Окно "Определить по MAC": что знает наша база, и две кнопки поиска в интернете (отправляется только начало адреса)
        Form LookupForm(string mac)
        {
            var w = new Form { Text = "Определить устройство по MAC", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, Font = Font, ClientSize = new Size((int)(470 * k), (int)(220 * k)) };
            Func<int, int> z = v => (int)(v * k);
            var tb = new TextBox { Name = "mac", Left = z(110), Top = z(12), Width = z(190) };
            var res = new Label { Name = "res", Left = z(12), Top = z(46), Width = z(446), Height = z(72) };
            var note = new Label { Left = z(12), Top = z(122), Width = z(446), Height = z(50), ForeColor = SystemColors.GrayText, Text = "Поиск откроется в браузере. Отправляется только начало адреса, по которому узнают производителя, а не номер вашего устройства." };
            var b1 = new Button { Name = "site", Text = "Справочник MAC", Left = z(12), Top = z(180), Width = z(135), Height = z(27) };
            var b2 = new Button { Name = "google", Text = "Поиск в Google", Left = z(155), Top = z(180), Width = z(135), Height = z(27) };
            var b3 = new Button { Text = "Закрыть", Left = z(368), Top = z(180), Width = z(90), Height = z(27), DialogResult = DialogResult.Cancel };
            string full = null;
            EventHandler show = delegate
            {
                string t = Kind.AboutMac(tb.Text, out full);
                Device kn = Net.ParseMac(tb.Text) == null ? null : memory.FirstOrDefault(x => x.Mac == BitConverter.ToString(Net.ParseMac(tb.Text)) && x.CustomName != "");
                res.Text = t + (kn == null ? "" : "\nВ вашем списке: " + kn.CustomName + (kn.Comment == "" ? "" : " (" + kn.Comment + ")"));
                b1.Enabled = b2.Enabled = full != null;
            };
            tb.TextChanged += show;
            b1.Click += delegate { Start("https://fccid.io/mac/" + Oui.Prefix(full).Replace(":", ""), ""); };
            b2.Click += delegate { Start("https://www.google.com/search?q=" + Uri.EscapeDataString("\"" + Oui.Prefix(full) + "\" MAC device"), ""); };
            w.Controls.AddRange(new Control[] { new Label { Text = "MAC-адрес:", Left = z(12), Top = z(15), AutoSize = true }, tb, res, note, b1, b2, b3 });
            w.CancelButton = b3;
            tb.Text = mac;
            show(null, EventArgs.Empty);
            Theme.Apply(w);
            return w;
        }

        // Окно "Расследовать": глубокая проверка одного устройства и все признаки рядом, чтобы вывод можно было проверить глазами
        Form CaseForm(Device d, bool probe)
        {
            Func<int, int> z = v => (int)(v * k);
            var w = new Form { Text = "Расследование: " + d.IpText + (d.CustomName == "" ? "" : ", " + d.CustomName), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, ShowInTaskbar = false, Icon = Icon, Font = Font, ClientSize = new Size(z(860), z(440)), MinimumSize = new Size(z(560), z(340)) };
            var head = new Label { Name = "head", Dock = DockStyle.Top, Height = z(54), Padding = new Padding(z(10), z(8), z(10), 0), UseMnemonic = false };
            var lv = new ListView { Name = "clues", Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, ShowItemToolTips = true, AccessibleName = "Признаки" };
            lv.Columns.Add("Признак", z(165)); lv.Columns.Add("Что видно", z(385)); lv.Columns.Add("О чём говорит", z(275));
            var more = new TextBox { Name = "more", Dock = DockStyle.Bottom, Height = z(122), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window };
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = z(40), Padding = new Padding(z(6), z(5), 0, 0) };
            Func<string, string, EventHandler, Button> bt = (name, text, go) => { var b = new Button { Name = name, Text = text, AutoSize = true, Height = z(27) }; b.Click += go; row.Controls.Add(b); return b; };
            Action show = () =>
            {
                var c = new Case(d); string known = Kind.FromBase(d, c.Guess), say = known == "" ? c.Guess : known;
                head.Text = (say == "" ? "Что это, определить не удалось" : Kind.Up(say) + (c.Level == "" ? "" : " - " + c.Level)) + "\n" + (d.Online ? "" : "Сейчас не в сети, показано то, что узнали раньше. ") + "MAC: " + (d.Mac == "" ? "не виден" : d.Mac);
                lv.Items.Clear();
                foreach (Clue x in c.Clues)
                    lv.Items.Add(new ListViewItem(new[] { Lang.T(x.From), Lang.T(x.Text), Lang.T(x.Means == "" ? "" : x.Means + (c.Against.Contains(x) ? " (не сходится)" : "")) }) { ToolTipText = Lang.T(x.Text), ForeColor = c.Against.Contains(x) ? Theme.Bad : Theme.Text });
                more.Text = Lang.Lines(Kind.Hint(d));
            };
            Button again = null;
            Action run = () =>
            {
                again.Enabled = false; string was = head.Text.Split('\n')[0];
                head.Text = was + "\nПроверяю глубже, это займёт до полуминуты...";
                var sc = new Scanner(set); uint ip = d.Ip; string mac = d.Mac; int at = turn;
                w.FormClosed += delegate { sc.Stop(); };
                new Thread(() =>
                {
                    HostResult r = null;
                    try { r = sc.Investigate(ip); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                    Ui(() =>
                    {
                        // Пока проверяли, адрес мог перейти к другому устройству: чужие признаки не приписываем
                        if (at != turn) r = null;      // или компьютер перешёл в другую сеть
                        if (r != null && d.Ip == ip && (r.Mac == mac || r.Mac == "" || mac == "")) { Apply(d, r); See(d); dirty = true; Rebuild(); }
                        if (w.IsDisposed) return;
                        again.Enabled = true; show();
                        if (r == null) head.Text += ". На глубокую проверку не ответило.";
                    });
                }) { IsBackground = true, Name = "case" }.Start();
            };
            again = bt("again", "Проверить ещё раз", delegate { run(); });
            bt("yes", YesText(d), delegate { Answer(d); if (!w.IsDisposed) { show(); w.Controls.Find("yes", true)[0].Text = YesText(d); } });
            bt("mac", "Определить по MAC...", delegate { LookupMac(Macs.Show(d.Mac)); }).Enabled = d.Mac != "";
            bt("copy", "Копировать", delegate { Copy(head.Text.Replace("\n", "\r\n") + "\r\n\r\n" + string.Join("\r\n", new Case(d).Clues.Select(x => x.From + ": " + x.Text + (x.Means == "" ? "" : " -> " + x.Means)).ToArray())); });
            Button close = bt("close", "Закрыть", delegate { w.Close(); });
            w.CancelButton = close;
            w.Controls.Add(lv); w.Controls.Add(head); w.Controls.Add(more); w.Controls.Add(row);
            Theme.Apply(w);
            show();
            if (probe) w.Shown += delegate { run(); };
            return w;
        }

        void Investigate()
        {
            Row r = Current();
            if (r == null || scanner != null) return;
            Kind.Refresh();
            using (Form w = CaseForm(r.D, true)) w.ShowDialog(this);
        }

        void LookupMac(string mac) { using (Form w = LookupForm(mac)) w.ShowDialog(this); }

        bool ouiBusy;

        void UpdateOui()
        {
            if (ouiBusy) return;
            ouiBusy = true;
            new Thread(() =>
            {
                string err = null;
                try { Oui.Update(t => Ui(() => lbStatus.Text = t)); }
                catch (Exception ex) { err = ex.Message; }
                Ui(() =>
                {
                    ouiBusy = false;
                    Rebuild();
                    lbStatus.Text = err == null ? "База производителей обновлена: " + Dates.Day(Oui.Date) + ", записей " + Oui.Count
                        : "База производителей не обновлена, работает прежняя от " + Dates.Day(Oui.Date);
                    if (err != null) Warn("База производителей не обновлена:\n" + err + "\n\nПрежняя база (" + Dates.Day(Oui.Date) + ") цела и работает. Проверьте интернет и не закрыт ли программе выход в файрволе: нужен адрес standards-oui.ieee.org, порт 443.");
                });
            }) { IsBackground = true, Name = "oui" }.Start();
        }

        /// <summary>Общая база сама, молча: помощнику раз в день, остальным обычный выпуск, когда подошёл срок. Не вышло - в другой раз, не чаще раза в час</summary>
        void Fresh(bool now = false)
        {
            Lamp(); if (peopleBusy && now) peopleLater = true; if (peopleBusy || !now && People.Resting || !BaseOn) return;
            bool helper = Gets; if (!People.Due(helper) || !Settings.MayFetch()) return;
            peopleBusy = true;
            new Thread(() =>
            {
                try { People.Update(helper); } catch (System.Net.WebException ex) { if (ex.Response != null) ex.Response.Close(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }      // фоновый поток: сбой в нём закрыл бы программу
                Ui(() => { peopleBusy = false; Rebuild(); Lamp(); if (peopleAsked) UpdatePeople(); else Later(); });
            }) { IsBackground = true, Name = "people daily" }.Start();
        }
        bool BaseOn { get { return set.BaseOn; } }      // ShareUrl="off" в settings.xml: общей базы нет совсем, программа за ней не ходит

        // Огонёк "База" справа вверху
        Blinker lights; readonly System.Windows.Forms.Timer blink = new System.Windows.Forms.Timer { Interval = 70 };
        // В узком окне огоньки уступают место меню
        void FitLights(MenuStrip ms) { int need = lights.Width + lights.Margin.Horizontal + ms.Padding.Horizontal + 8; foreach (ToolStripItem x in ms.Items) if (x != lights && x.Available) need += x.Width + x.Margin.Horizontal; bool fits = set.Glow != 3 && ms.Width >= need; if (lights.Available != fits) lights.Available = fits; }
        static readonly string[] GlowNames = { "По оформлению", "Ярко", "Тускло", "Без огоньков" };
        void GlowItems(ToolStripItemCollection to)
        {
            for (int i = 0; i < GlowNames.Length; i++) { int v = i; var t = new ToolStripMenuItem(GlowNames[i]) { Checked = set.Glow == i }; t.Click += delegate { set.Glow = v; SaveSettings(); ShowGlow(); }; to.Add(t); }
        }
        void ShowGlow() { Theme.Glow = set.Glow; Lamp(); FitLights(MainMenuStrip); lights.Invalidate(); Relight(); }
        void Relight() { ImageList old = list.SmallImageList; if (old == null) return; list.SmallImageList = BuildImages(); old.Dispose(); list.Invalidate(); }
        ToolStripMenuItem lamp; int lampNow = -1; readonly Image[] lampArt = new Image[6];      // вторая тройка - приглушённая
        void Lamp()
        {
            if (People.Off == BaseOn) { People.Off = !BaseOn; if (lamp != null) Rebuild(); }
            if (lamp == null) return; lamp.Visible = BaseOn; if (!BaseOn) return;
            bool helper = Gets; int s = People.State(helper), art = Theme.Dim ? s + 3 : s;
            if (art != lampNow) { lampNow = art; lamp.Image = lampArt[art] ?? (lampArt[art] = Led(new[] { Color.FromArgb(0, 205, 50), Color.FromArgb(255, 200, 0), Color.FromArgb(240, 25, 25) }[s], (int)(18 * k))); }
            string day = s == 2 ? "" : Dates.Day(People.Date), t = s == 0 && helper ? Lang.F("База устройств проверена {0}, новее нет. Нажмите, чтобы проверить сейчас.", Dates.Day(People.Seen)) : s == 0 ? Lang.F("База устройств от {0}, свежая. Нажмите, чтобы узнать больше.", day) : s == 1 && Helps && !helper ? Lang.F("База устройств от {0}. Ответьте \"Да\" или \"Нет\" о модели или назовите устройство, и свежая будет приходить каждый день.", day) : s == 1 ? Lang.F("База устройств от {0}. Тем, кто помогает, свежая приходит каждый день. Нажмите, чтобы узнать больше.", day) : Lang.T("Свежей базы устройств пока нет, сканер попробует получить её ещё раз. Нажмите, чтобы узнать больше.");
            t = Theme.Fold(t); if (lamp.ToolTipText != t) lamp.ToolTipText = lamp.AccessibleDescription = t;
        }
        /// <summary>Щелчок по огоньку и строка меню: помощнику - проверить сейчас, остальным - объяснить и предложить помогать.</summary>
        void AskBase()
        {
            if (!BaseOn) return; if (Helps && !People.HasPass) Theme.Say(this, Lang.T("Вы согласились помогать, спасибо.") + "\n\n" + Lang.T("Достаточно одного ответа, дальше свежая база приходит каждый день сама, пока вы помогаете.") + "\n\n" + Lang.T("Как ответить: правая кнопка мыши на устройстве. Пока ответа нет, приходит обычный выпуск."), App.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (Helps || AskVote(false)) { UpdatePeople(); return; }
            Fresh(true);      // не согласился: подошёл срок - обычный выпуск придёт и так
        }

        /// <summary>Выпуклый светодиод в металлической оправе. Рисуется в 8 раз крупнее и уменьшается, чтобы края были гладкими.</summary>
        static Image Led(Color c, int size)
        {
            bool night = Theme.Dim; Color white = night ? Color.FromArgb(150, 150, 150) : Color.White; if (night) c = Theme.Mix(c, Color.FromArgb(40, 40, 40), 0.42);
            int z = size * 8; float u = z / 18f; var small = new Bitmap(size, size);
            using (var big = new Bitmap(z, z))
            {
                using (Graphics g = Graphics.FromImage(big))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Action<float, float, float, float, float, Color, Color> ball = (x, y, d, cx, cy, mid, rim) =>
                    { using (var p = new GraphicsPath()) { p.AddEllipse(x * u, y * u, d * u, d * u); using (var b = new PathGradientBrush(p) { CenterPoint = new PointF(cx * u, cy * u), CenterColor = mid, SurroundColors = new[] { rim } }) g.FillPath(b, p); } };
                    Action<float, float, float, float, Color, Color, float> disk = (x, y, w, h, one, two, angle) =>
                    { var r = new RectangleF(x * u, y * u, w * u, h * u); using (var b = new LinearGradientBrush(r, one, two, angle)) g.FillEllipse(b, r); };
                    ball(0.6f, 1.4f, 16.8f, 9, 10.2f, Color.FromArgb(150, Color.Black), Color.Transparent);      // тень
                    disk(1.5f, 1.2f, 15, 15, night ? Color.FromArgb(125, 125, 128) : Color.FromArgb(250, 250, 250), night ? Color.FromArgb(62, 62, 66) : Color.FromArgb(95, 95, 100), 60);      // оправа
                    disk(2.9f, 2.6f, 12.2f, 12.2f, night ? Color.FromArgb(34, 34, 36) : Color.FromArgb(60, 60, 62), night ? Color.FromArgb(92, 92, 96) : Color.FromArgb(185, 185, 190), 60);
                    ball(3.6f, 3.3f, 10.8f, 8.2f, 7.2f, Theme.Mix(c, white, night ? 0.25 : 0.5), Theme.Mix(c, Color.Black, 0.2));      // линза
                    ball(5.2f, 8.6f, 7.6f, 9, 12.2f, Color.FromArgb(night ? 50 : 110, white), Color.FromArgb(0, c));
                    disk(5.9f, 4.1f, 5.2f, 3.3f, Color.FromArgb(night ? 130 : 245, white), Color.FromArgb(25, white), 90);      // блик
                }
                using (Graphics g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(big, 0, 0, size, size); }
            }
            return small;
        }
        bool peopleLater;      // пока шла загрузка, человек согласился, передумал или ответил: проверим ещё раз по-новому
        void Later() { if (!peopleLater) return; peopleLater = false; Fresh(true); }
        bool peopleBusy, peopleAsked;      // Asked - человек нажал "Обновить", пока шло ежедневное: повторим при нём, с ответом
        void UpdatePeople()
        {
            if (!BaseOn) return; if (peopleBusy) { peopleAsked = true; return; }
            if (!Settings.MayFetch()) { peopleAsked = false; lbStatus.Text = "Настройки сейчас заняты другой программой. Повторите через минуту."; return; }
            bool helper = Gets; peopleAsked = false; peopleBusy = true; lbStatus.Text = "Скачиваю общую базу устройств...";
            new Thread(() =>
            {
                string err = null;
                try { People.Update(helper); }
                catch (System.Net.WebException ex) { err = ex.Message; if (ex.Response != null) ex.Response.Close(); }
                catch (Exception ex) { err = ex.Message; }      // любая ошибка - только сообщение: поток фоновый, сбой в нём закрыл бы программу
                Ui(() =>
                {
                    peopleBusy = peopleAsked = false; Rebuild(); Lamp();
                    lbStatus.Text = err == null ? "Общая база устройств обновлена: " + Dates.Day(People.Date) + ", устройств " + People.Count : "Общая база устройств не обновлена";
                    if (err != null) Warn("Общая база устройств не обновлена:\n" + err + "\n\nПрежняя база цела и работает. Проверьте интернет и не закрыт ли программе выход в файрволе: нужен адрес feedback.kdggold.eu, порт 443."); Later();
                });
            }) { IsBackground = true, Name = "people" }.Start();
        }

        readonly HashSet<uint> rescanned = new HashSet<uint>();
        void Rescan()
        {
            if (scanner != null) return;
            List<uint> ips = Selected().Select(d => d.Ip).Distinct().ToList();
            if (ips.Count == 0) return;
            rescanned.Clear(); foreach (uint i in ips) rescanned.Add(i);
            Run(ips, false);
        }

        void Tick()
        {
            Scanner s = scanner;
            if (s == null) return;
            // ширина полосы: 3/4 поиск адресов, 1/4 подробности по найденным
            int f = s.FoundCount;
            double part = (double)s.Checked / Math.Max(1, s.Total);
            int v = Math.Min(1000, (int)(part * (750 + (f == 0 ? 0 : 250.0 * s.DetailedCount / f))));
            if (v > bar.Value) bar.Value = v;        // назад полоса не идёт, даже если нашлось новое устройство
            double t = scanTime.Elapsed.TotalSeconds, p = bar.Value / 1000.0;
            string text = (int)(p * 100) + "%";
            if (t > 3 && p > 0.05)
            {
                double end = t / p;
                etaEnd = etaEnd == 0 ? end : etaEnd * 0.9 + end * 0.1;
                text += ", " + LeftText(etaEnd - t);
            }
            lbLeft.Text = text;
            lbStatus.Text = "Сканирование. Подробности получены: " + s.DetailedCount + " из " + f;
        }

        // same - это точно то же устройство (совпал MAC): то, что оно о себе рассказало, помним
        static void Forget(Device d, bool same)
        {
            if (!same) { d.HostName = d.Says = d.Web = d.Dhcp = d.BlueName = d.BlueGuess = ""; d.Services = new HashSet<string>(); d.Ports = new List<int>(); d.TvPorts = new List<int>(); d.Odd = new List<int>(); d.Ttl = 0; }
            d.DropShares(); d.Lag = new double[0]; d.Expanded = d.AppleHint = false; d.Ping = -1;
        }

        // Нужны, чтобы разбудить выключенный ПК или поправить имя: состояние у них "ещё не проверено" (серые)
        void ShowMemory()
        {
            if (scanner != null) return;
            List<Device> add = memory.Where(d => !devices.Contains(d) && d.Ip != 0).ToList();
            Kind.Refresh();
            devices.AddRange(add); Rebuild();
            lbStatus.Text = "Добавлено запомненных устройств: " + add.Count;
        }

        void ShowCount()
        {
            // во время сканирования диапазона считаем найденное сейчас, а не оставшееся с прошлого раза
            int n = scanner != null && rangeScan ? seen.Count : devices.Count(d => d.Online);
            lbCount.Text = scanner == null && devices.Count > 0 && !devices.Any(d => d.Checked) ? "Устройств в списке: " + devices.Count : "Найдено устройств: " + n;
        }

        static string LeftText(double sec)
        {
            if (sec < 5) return "почти готово";
            int n = (int)Math.Ceiling(sec / 5) * 5;
            return "осталось около " + (n < 60 ? n + " с" : n / 60 + " мин" + (n % 60 > 0 ? " " + n % 60 + " с" : ""));
        }

        // ---------- таблица ----------
        static string Cell(Device d, int c)
        {
            switch (c)
            {
                case 0: return d.IpText;
                case 1: return d.CustomName;
                case 2: return d.HostName;
                case 3: return Macs.Show(d.Mac);
                case 4: return d.Vendor;
                case 5: return d.PingText;
                case 6: return d.PortsText;
                case 7: return d.SharesText;
                case 8: return d.Comment;
                case 10: return Kind.Up(d.Guess);
                case 11: return d.FirstText;
                case 12: return d.Place;
                case 13: return d.Speed;
                default: return d.SeenText;
            }
        }

        /// <summary>Ячейка на экране: то, что написала программа, - на языке программы; названия, место и комментарий человека - как есть.</summary>
        static string OnScreen(int c, string v, Device d) { if (c == 7 && d.Shares.Count > 0) return string.Join(", ", d.Shares.Select(d.ShareName).ToArray()); return c == 1 || c == 2 || c == 8 || c == 12 || Lang.Code == "ru" ? v : Lang.T(v); }

        ListViewItem MakeItem(int i)
        {
            if (i >= rows.Count) return new ListViewItem(new string[ColNames.Length]);
            return rows[i].Share != null ? Line(i) : deviceLinks.Mark(Line(i), i);
        }
        ListViewItem Line(int i)
        {
            Row r = rows[i]; Device d = r.D;
            ListViewItem it;
            if (r.Share != null)
            {
                it = new ListViewItem(Enumerable.Repeat("", ColNames.Length).ToArray()) { ImageIndex = d.Locked.Contains(r.Share) ? 13 : 12, Text = r.Share, IndentCount = 1 };
                if (Theme.Dark) it.ForeColor = Theme.Text;
                it.SubItems[2].Text = @"\\" + d.IpText + @"\" + r.Share;
                return it;
            }
            it = new ListViewItem(Enumerable.Range(0, ColNames.Length).Select(c => OnScreen(c, Cell(d, c), d)).ToArray());
            int st = d.Online ? (d.IsNew ? 1 : 0) : d.Checked ? 2 : 3;
            it.ImageIndex = d.NeedLogin ? 14 + st : st * 3 + (d.CanRead ? 1 : d.Shares.Count == 0 ? 0 : d.Expanded ? 2 : 1); it.ImageIndex = WithLamp(it.ImageIndex, d);
            if (Theme.Dark) it.ForeColor = Theme.Text;
            if (!d.Online && d.Checked) it.ForeColor = Theme.Muted;
            if (d.IsNew) { it.BackColor = Theme.NewRow; if (Theme.Dark) it.ForeColor = Theme.NewText; }
            if (it.SubItems[13].Text != "" && tinted && LookOf(d) >= 0) it.SubItems[13].Text = Room + it.SubItems[13].Text;
            if (d.Doubt) it.SubItems[10].Text = Kind.Mark(d);      // догадка: щелчок по знаку - "Да" или "Нет"
            return it;
        }

        int Compare(Device a, Device b)
        {
            int r;
            if (sortCol == 5) r = Rank(a).CompareTo(Rank(b));
            else if (sortCol == 9) r = a.LastSeen.CompareTo(b.LastSeen);
            else if (sortCol == 11) r = a.FirstSeen.CompareTo(b.FirstSeen);
            else if (sortCol == 13) r = Pace.Number(a.Speed).CompareTo(Pace.Number(b.Speed));
            else if (sortCol == 0) r = 0;
            else
            {
                string x = Cell(a, sortCol), y = Cell(b, sortCol);
                if ((x == "") != (y == "")) return x == "" ? 1 : -1;       // пустые всегда внизу
                r = string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
            }
            if (r == 0) r = a.Ip.CompareTo(b.Ip);
            return sortDesc ? -r : r;
        }
        static long Rank(Device d) { return !d.Online ? long.MaxValue : d.Ping < 0 ? long.MaxValue - 1 : d.Ping; }

        void Rebuild()
        {
            Kind.Era++;
            if (scanner == null) { Pulse.Order(devices.Where(d => d.Online).Select(d => d.Ip)); Tint(); if (!pacing) lights.Look(false); }      // удалили, выключили, узнали порт свича - огоньки всегда о тех же устройствах, что и таблица
            var sel = new HashSet<Tuple<Device, string>>();
            foreach (int i in list.SelectedIndices) if (i < rows.Count) sel.Add(Tuple.Create(rows[i].D, rows[i].Share));
            string f = tbFilter.Text.Trim();
            List<Device> view = devices.Where(d => (!btOnline.Checked || d.Online) && (tabs.Current == 0 || tabs.Current >= TabBlue || LinkTab(d) == tabs.Current) &&
                (f == "" || Macs.Like(d.Mac, f) || Enumerable.Range(0, ColNames.Length).Any(c => Cell(d, c).IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0))).ToList();
            view.Sort(Compare);
            rows.Clear();
            foreach (Device d in view)
            {
                rows.Add(new Row { D = d });
                if (d.Expanded) foreach (string s in d.Shares) rows.Add(new Row { D = d, Share = s });
            }
            ShowCount(); ShowTabs();
            btShares.Text = AnyOpen ? "Свернуть папки" : "Показать папки";
            list.BeginUpdate();
            list.SelectedIndices.Clear();
            list.VirtualListSize = rows.Count;
            if (sel.Count > 0)
                for (int i = 0; i < rows.Count; i++)
                    if (sel.Contains(Tuple.Create(rows[i].D, rows[i].Share))) list.SelectedIndices.Add(i);
            list.EndUpdate();
            list.Invalidate();
            Device shown = card.Key as Device; if (shown != null) { if (rows.Any(r => r.D == shown)) FillCard(shown); else HideCard(); }
        }

        // ---------- карточка устройства ----------
        /// <summary>Щёлкнули по строке. Закрытую человеком карточку открывает снова только сама ссылка.</summary>
        void OpenCard(object key, bool link)
        {
            if (key == null || cardShut && !link) return; cardShut = false; cardTab = tabs.Current; FillCard(key);
            if (card.Visible) return; card.Height = Math.Min(card.Height, Math.Max((int)(120 * k), ClientSize.Height / 2));
            card.Visible = cardSplit.Visible = true; Stack();
            if (key is Device && list.FocusedItem != null) list.EnsureVisible(list.FocusedItem.Index);      // карточка могла закрыть нижнюю строку
        }
        // Открыта ли карточка, говорит Key: в трее Visible ложно и у открытой
        void HideCard() { card.Visible = cardSplit.Visible = false; card.Key = null; }
        void FillCard(object key)
        {
            Device d = key as Device; BtItem b = key as BtItem; Bss w = key as Bss; UsbItem u = key as UsbItem;
            if (d != null) card.Put(d, d.CustomName != "" ? d.CustomName + ", " + d.IpText : d.HostName != "" ? d.HostName + ", " + d.IpText : d.IpText, Story.Of(d));
            else if (b != null) card.Put(b, b.Name == "" ? Lang.T("(без имени)") : b.Name, Story.Of(b));
            else if (w != null) card.Put(w, w.Cell(0), Story.Of(w));
            else if (u != null) card.Put(u, u.NameText, Story.Of(u));
        }
        /// <summary>Открытая карточка идёт за выбранной строкой: таблицу листают и стрелками.</summary>
        void FollowCard(ListView v)
        {
            if (!card.Visible || !v.Focused || v.SelectedIndices.Count != 1) return; int i = v.SelectedIndices[0];
            object key = v != list ? v.Items[i].Tag : i < rows.Count && rows[i].Share == null ? rows[i].D : null;
            if (key != null && !ReferenceEquals(key, card.Key)) { cardTab = tabs.Current; FillCard(key); }
        }

        // Подсказка на всей строке: полный текст ячейки, если он не поместился, и догадка, что это за устройство
        readonly ToolTip tip = new ToolTip { InitialDelay = 400, ReshowDelay = 200, AutoPopDelay = 30000, ShowAlways = true };
        string tipText = "";

        void ShowTip(Point at)
        {
            string t = TipAt(at);
            if (t == tipText) return;
            tipText = t; tip.SetToolTip(list, Theme.Fold(t));
        }

        string paceBefore = "";      // итог сканирования: замер после него допишет свой рядом
        volatile int paceRun; bool pacing, paced;      // paced - после последнего сканирования скорость уже измеряли
        int rowPhase; long mineRate;      // mineRate - скорость карты этого компьютера при последнем замере, Мбит/с
        int StepOf(Device d) { return Pace.Step(d.Speed, d.SocketRate, mineRate); }
        bool tinted;      // огоньки показывают скорость: с начала замера и до следующего сканирования сети
        const string LightsTip = "Огоньки - найденные устройства. Каждый мигает, пока сканер опрашивает своё. Зелёная полоска - устройств больше восьми.",
            PaceTip = "Цвет огонька - скорость до устройства:",
            BarsTip = "Две полоски, когда устройств больше восьми: слева доли медленных, справа доли быстрых, от 1 Гбит/с; серая - таких нет.";
        /// <summary>Подсказка огоньков после замера: цвета по строкам, у каждого число устройств, ниже - о двух полосках.</summary>
        string SpeedTip()
        {
            string[] hue = { "красный", "жёлтый", "зелёный", "голубой", "синий", "фиолетовый" }, name = { "меньше 100 Мбит/с", "от 100 Мбит/с", "от 1 Гбит/с", "от 2,5 Гбит/с", "от 5 Гбит/с", "от 10 Гбит/с" };
            int[] steps = devices.Where(d => d.Online).Select(StepOf).ToArray(); Func<string, string, int, string> line = (c, v, n) => Kind.Up(Lang.T(c)) + " - " + Lang.T(v) + (n > 0 ? ": " + n : "");
            var l = new List<string> { Lang.T(PaceTip) }; for (int i = hue.Length - 1; i >= 0; i--) l.Add(line(hue[i], name[i], steps.Count(s => s == i)));
            l.Add(line("белый", "неизвестна", steps.Count(s => s < 0))); l.Add(""); l.Add(Lang.T(BarsTip)); return string.Join("\n", l.ToArray());
        }
        void Tint()
        {
            string tell = Theme.Fold(tinted ? SpeedTip() : Lang.T(LightsTip)); if (lights.ToolTipText != tell) lights.ToolTipText = lights.AccessibleDescription = tell; if (!tinted) { lights.Show(null); list.Invalidate(); return; }
            int[] t = Enumerable.Repeat(-1, Pulse.Lanes).ToArray();
            foreach (Device d in devices.Where(x => x.Online)) { int i = Pulse.Of(d.Ip); if (i >= 0 && i < Pulse.Lanes - 1) t[i] = StepOf(d); }      // выключенное с тем же адресом цвет не портит
            lights.Show(t, devices.Where(d => d.Online).Select(StepOf).Where(s => s >= 0).ToArray()); list.Invalidate();
        }
        void Pacing(bool on) { pacing = on; if (on) { tinted = true; Tint(); blink.Start(); } btPace.Text = on ? Pace.Halt : Pace.Go; DarkList.Redraw(list); }
        /// <summary>Скорость до каждого устройства своей сети, по очереди, чтобы замеры не мешали друг другу. Новое сканирование прерывает.</summary>
        void MeasureSpeed(bool after = false)
        {
            paceBefore = "";
            int run = ++paceRun; Adapter a = Pace.Where(devices); if (a == null) { btPace.Enabled = false; lbStatus.Text = Pace.Nothing; return; }
            List<Device> l = devices.Where(d => d.Online && d.Ip != a.Ip && a.Contains(d.Ip)).OrderBy(d => d.Ip).ToList();
            foreach (Device d in devices) d.Path = ""; FillPorts();
            if (l.Count == 0) return; int done = 0, good = 0; int by = Pulse.Wait(devices.Where(d => d.Online).Select(d => d.Ip)); Pacing(true); lbStatus.Text = "Измеряю скорость: 0 из " + l.Count;
            new Thread(() =>
            {
                try
                {
                    bool air; long mine = mineRate = Pace.Mine(a.Ip, out air); Func<bool> stop = () => IsDisposed || run != paceRun;
                    foreach (Device x in l)
                    {
                        Device d = x; double v; Pulse.Turn(d.Ip, by); try { v = Pace.Measure(d.Ip, stop); } finally { Pulse.Done(d.Ip, by); } if (stop()) return;
                        Ui(() => { if (run != paceRun) return; d.Path = Pace.Tell(v, mine, air || Kind.Link(d) == "Wi-Fi"); if (d.Path != "") good++; FillPorts(); Tint(); lbStatus.Text = ++done < l.Count ? "Измеряю скорость: " + done + " из " + l.Count : paceBefore != "" ? paceBefore + ". " + Lang.T(Pace.Sum(good, done)) : Pace.Sum(good, done); });
                    }
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                finally { Ui(() => { if (run == paceRun) { Pacing(false); paced = true; } }); }
            }) { IsBackground = true, Name = "pace" }.Start();
        }

        /// <summary>Что означает столбец "Скорость" у этого устройства, а если он пуст, почему.</summary>
        string SpeedTip(Device d)
        {
            string port = d.Socket == "" || d.SocketRate == "" ? "" : "\nПорт свича " + d.Socket + ": " + d.SocketRate;
            if (d.Speed != "" && d.Speed != d.Path) return "Скорость: " + d.Speed + ", с такой скоростью этот компьютер подключён к сети." + port;
            if (d.Speed != "") return "Скорость: " + d.Speed + " от этого компьютера до устройства.\nИзмерено по времени ответа, это самое медленное место на пути." + (d.Speed[0] == '~' ? " Число приблизительное." : "") + port;
            return (!d.Online ? "Скорость: неизвестна, устройство не в сети." : pacing ? "Скорость: измеряется, подождите немного." : !paced ? "Скорость ещё не измерена: нажмите кнопку со спидометром в заголовке столбца \"Скорость\"." : "Скорость: измерить не удалось, устройство не отвечает на большие запросы.") + port;
        }

        // Уже на языке программы: текст ячейки (cut) может быть написан человеком, его не переводим
        string TipAt(Point at)
        {
            ListViewItem it = list.GetItemAt(at.X, at.Y);
            if (it == null || it.Index >= rows.Count) return "";
            Row r = rows[it.Index];
            string cut = ""; bool speed = false;
            int x = list.GetItemRect(it.Index).Left;
            foreach (ColumnHeader c in list.Columns.Cast<ColumnHeader>().OrderBy(c => c.DisplayIndex))
            {
                if (at.X >= x && at.X < x + c.Width && c.Index < it.SubItems.Count)
                {
                    string v = it.SubItems[c.Index].Text.TrimStart();
                    int room = c.Width - (int)((c.Index == 0 ? 51 : c.Index == 13 ? 22 : 10) * k);
                    if (v != "" && TextRenderer.MeasureText(v, list.Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width > room) cut = c.Text + ": " + v;
                    speed = c.Text == Lang.T("Скорость");
                    break;
                }
                x += c.Width;
            }
            if (r.Share != null) return !r.D.Locked.Contains(r.Share) ? cut : (cut == "" ? "" : cut + "\n") + Lang.T("Папка закрыта: с вашей учётной записью Windows не открывается, нужны имя и пароль от " + r.D.IpText + ".");
            if (PlusAt(at) != null) return Lang.T(r.D.CanRead ? "Прочитать и показать общие папки только этого устройства" : r.D.Expanded ? "Свернуть папки" : "Показать папки");
            if (speed && r.D.Checked) return Lang.T(SpeedTip(r.D));
            string hint = Kind.Hint(r.D);
            if (r.D.NeedLogin) hint += (hint == "" ? "" : "\n") + "Общие папки закрыты: чтобы увидеть даже их список, нужны имя и пароль от этого устройства.";
            if (list.Cursor == Cursors.Hand) return Lang.T("Щёлкните, чтобы увидеть всё об этом устройстве");
            return string.Join("\n", new[] { cut, Lang.T(r.D.IpText + ": " + r.D.StateText), Lang.T(hint) }.Where(z => z != "").ToArray());
        }

        /// <summary>Щелчок по знаку вопроса у догадки: сразу "Да" или "Нет"</summary>
        void AskByClick(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || Control.ModifierKeys != Keys.None) return;
            Device d = MarkAt(e.Location); if (d == null) return;
            var m = new ContextMenuStrip(); AddYesNo(m.Items, d);
            m.ImageScalingSize = new Size((int)(22 * k), (int)(22 * k)); Theme.Apply(m); m.Show(list, e.Location);
        }
        /// <summary>У какого устройства под мышью знак вопроса.</summary>
        Device MarkAt(Point e)
        {
            ListViewItem it = list.GetItemAt(e.X, e.Y);
            if (it == null || it.Index >= rows.Count || rows[it.Index].Share != null || !rows[it.Index].D.Doubt) return null;
            Rectangle c = it.SubItems[10].Bounds; string s = it.SubItems[10].Text; s = s.Substring(0, s.IndexOf('?') + 1);      // до знака вопроса включительно
            const TextFormatFlags tf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            int w = TextRenderer.MeasureText(s, list.Font, Size.Empty, tf).Width, q = TextRenderer.MeasureText("?", list.Font, Size.Empty, tf).Width;
            int at = c.Left + (int)(6 * k) + w;      // правый край знака
            if (c.Width <= 0 || at > c.Right - (int)(2 * k) || !c.Contains(e)) return null;      // столбец скрыт или знак обрезан - не видно, не щёлкаем
            if (e.X < at - q - (int)(4 * k) || e.X > at + (int)(6 * k)) return null;
            return rows[it.Index].D;
        }

        /// <summary>Модель iPhone или iPad: спросить по Bluetooth у тех, кто рядом (только по нажатию). Связать ответ со строкой сети сам сканер не может:
        /// своё имя iPhone чужому компьютеру не называет, адреса случайные. Поэтому человек подтверждает: "это он?"</summary>
        void AskApple(Device d)
        {
            if (blueBusy) { lbStatus.Text = "Bluetooth занят: идёт поиск или вопрос к другому устройству"; return; }
            blueBusy = true; lbStatus.Text = "Ищу рядом iPhone и iPad по Bluetooth и спрашиваю модель, до двух минут...";
            string g = Kind.Guess(d); bool phone = d.Answered ? d.What == "Смартфон" : g.Contains("iPhone"), pad = d.Answered ? d.What == "Планшет" : g.Contains("iPad");      // ответ человека важнее догадки
            int at = turn; uint ip = d.Ip; string mac = d.Mac, was = d.What + "|" + d.Brand + "|" + d.Model;
            Func<bool> same = () => at == turn && devices.Contains(d) && d.Ip == ip && d.Mac == mac && d.What + "|" + d.Brand + "|" + d.Model == was
                && !devices.Any(x => x != d && x.Online && x.Ip == ip);      // адрес не перешёл к другому устройству      // пока спрашивали, строка не сменилась и ответ не дали
            new Thread(() =>
            {
                var got = new List<string>(); var said = new Dictionary<ulong, string>(); string err = "";
                try
                {
                    if (!Bt.Available()) err = NoBlue(Bt.HasModule(Bt.Modules()));
                    else
                    {
                        var until = DateTime.Now.AddSeconds(75);      // новых вопросов после этого не задаём: каждый может ждать ответа до 45 с
                        foreach (BtItem x in Bt.Scan().Where(CanAsk).OrderByDescending(x => x.Signal).Take(6))      // ближние первыми
                        {
                            if (DateTime.Now > until) break;
                            string m = ""; try { m = AppleModel.Ask(x.Address); } catch (Exception) { }
                            if (m != "") said[x.Address] = m;      // в общий словарь - из потока окна
                            if (phone && m.StartsWith("iPhone") || pad && m.StartsWith("iPad")) got.Add(m);
                        }
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                Ui(() =>
                {
                    blueBusy = false; lbStatus.Text = "";
                    foreach (var p in said) asked[p.Key] = p.Value;
                    if (err != "") { Warn(err); return; }
                    if (!same()) { lbStatus.Text = "Модель по Bluetooth не записана: пока шёл опрос, устройство или ответ о нём изменились"; return; }
                    List<string> models = got.Distinct().OrderBy(x => x).ToList();
                    string pick = PickApple(d, models);
                    if (pick == null) return;
                    if (!same()) { lbStatus.Text = "Модель по Bluetooth не записана: пока шёл опрос, устройство или ответ о нём изменились"; return; }
                    foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac)) { x.What = pick.StartsWith("iPad") ? "Планшет" : "Смартфон"; x.Brand = "Apple"; x.Model = pick; }
                    d.IsNew = false; SaveList(); Rebuild(); SyncBase(); OfferShare(d);
                });
            }) { IsBackground = true, Name = "apple model" }.Start();
        }

        /// <summary>Выбор модели из ответивших по Bluetooth; null - не он или ничего не ответило</summary>
        string PickApple(Device d, List<string> models)
        {
            string who = d.CustomName != "" ? d.CustomName : d.IpText;
            if (models.Count == 0) { Theme.Say(this, "Рядом по Bluetooth модель не назвал ни один iPhone или iPad.\nРазблокируйте устройство и поднесите к компьютеру, затем попробуйте ещё раз.", App.Title, MessageBoxButtons.OK, MessageBoxIcon.Information); return null; }
            if (models.Count == 1)
                return Theme.Say(this, "Рядом по Bluetooth отвечает: " + models[0] + ". Эту модель устройство называет само.\nЭто " + who + "?\nРядом может оказаться и чужое устройство: если не уверены, ответьте \"Нет\".", App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, null, null, true) == DialogResult.Yes ? models[0] : null;      // Enter не значит "да": рядом может быть чужое
            using (var f = new Form { Text = App.Title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = Font, ClientSize = new Size((int)(420 * k), (int)(230 * k)) })
            {
                var l = new Label { Text = "Рядом по Bluetooth отвечают разные модели. Какая из них " + who + "?", Left = (int)(12 * k), Top = (int)(10 * k), Width = (int)(396 * k), Height = (int)(36 * k), UseMnemonic = false };
                var box = new ListBox { Left = (int)(12 * k), Top = (int)(48 * k), Width = (int)(396 * k), Height = (int)(130 * k) }; box.Items.AddRange(models.Cast<object>().ToArray());
                var ok = new Button { Text = "Это она", DialogResult = DialogResult.OK, Left = (int)(200 * k), Top = (int)(190 * k), Width = (int)(100 * k), Height = (int)(27 * k) };
                var no = new Button { Text = "Ни одна", DialogResult = DialogResult.Cancel, Left = (int)(308 * k), Top = (int)(190 * k), Width = (int)(100 * k), Height = (int)(27 * k) };
                ok.Enabled = false; box.SelectedIndexChanged += delegate { ok.Enabled = box.SelectedIndex >= 0; };      // заранее ничего не выбрано
                f.Controls.AddRange(new Control[] { l, box, ok, no }); f.CancelButton = no; Theme.Apply(f);
                return f.ShowDialog(this) == DialogResult.OK ? box.SelectedItem as string : null;
            }
        }

        void AddYesNo(ToolStripItemCollection m, Device d)
        {
            string shown = Kind.What(d); uint ip = d.Ip; string mac = d.Mac;      // что человек видел, когда открыл меню
            Func<bool> still = () => Kind.What(d) == shown && d.Ip == ip && d.Mac == mac && devices.Contains(d);
            string[] row = FromPeople(d, shown); List<string[]> other = People.Others(d, 5); if (row != null) other.RemoveAll(x => People.Same(row, x[1], x[2]));
            ToolStripMenuItem yes = Item("Да, это " + Kind.Up(shown), delegate { if (!still()) Answer(d); else if (row != null) Told(d, row, row); else Confirm(d); }); yes.Image = VoteIcon(true); m.Add(yes);
            ToolStripMenuItem no = Item(row == null && other.Count == 0 ? "Нет, это другое..." : "Нет, это другое", null); no.Image = VoteIcon(false); m.Add(no);
            if (row == null && other.Count == 0) { no.Click += delegate { Answer(d); }; return; }
            foreach (string[] x in other) { string[] pick = x; no.DropDownItems.Add(Item(Base.Text(pick[0], pick[1], pick[2]), delegate { if (still()) Told(d, row, pick); })); }
            no.DropDownItems.Add(Item("Впишу сам...", delegate { Answer(d, still() ? row : null); }));
            if (row != null) no.DropDownItems.Add(Item("Точно не это, а что это, не знаю", delegate { if (still()) Told(d, row, null); }));
        }

        void ToggleByClick(MouseEventArgs e)
        {
            Device d = e.Button == MouseButtons.Left ? PlusAt(e.Location) : null;
            if (d != null) Open(d, !d.Expanded);
        }

        /// <summary>Чей плюсик или минус под мышью.</summary>
        Device PlusAt(Point at)
        {
            ListViewItem it = list.GetItemAt(at.X, at.Y);
            if (it == null || it.Index >= rows.Count) return null;
            Row r = rows[it.Index];
            if (r.Share != null || r.D.Shares.Count == 0 && !r.D.CanRead) return null;
            int x = list.GetItemRect(it.Index, ItemBoundsPortion.Icon).Left;
            return at.X >= x && at.X <= x + 12 * k ? r.D : null;
        }

        /// <summary>Раскрыть или свернуть папки одного устройства. Если их ещё не читали, прочитать только у него.</summary>
        void Open(Device d, bool on)
        {
            if (d.CanRead) { if (on) ReadShares(new[] { d }); return; }
            if (d.Shares.Count > 0 && d.Expanded != on) { d.Expanded = on; Rebuild(); }
        }

        List<Device> Selected()
        {
            if (tabs.Current >= TabBlue) return new List<Device>();      // таблицы устройств не видно: действовать вслепую нельзя
            return list.SelectedIndices.Cast<int>().Where(i => i < rows.Count).Select(i => rows[i].D).Distinct().ToList();
        }
        Row Current()
        {
            if (tabs.Current >= TabBlue) return null;
            int i = list.FocusedItem == null ? -1 : list.FocusedItem.Index;
            if (i < 0 || !list.SelectedIndices.Contains(i)) i = list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : -1;
            return i >= 0 && i < rows.Count ? rows[i] : null;
        }

        // ---------- действия с устройством ----------
        static bool Elevated
        {
            get { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int need);
        /// <summary>Человек сам выбрал "Запуск от имени администратора". Если контроль учётных записей (UAC) в Windows отключён или это
        /// встроенная учётная запись администратора, то с правами администратора идут все программы и перезапуск ничего не изменит.</summary>
        static bool ByChoice
        {
            get { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) { int v, n; return GetTokenInformation(id.Token, 18, out v, 4, out n) && v == 2; } }
        }

        bool adminYes;      // на этот раз человек уже согласился
        /// <summary>Риск объясняем, решает человек.</summary>
        bool SharesAllowed()
        {
            if (!Elevated || adminYes || set.AdminShares) return true;
            string t = (ByChoice ? "Программа запущена от имени администратора." : "В этой Windows программы запускаются сразу с правами администратора, даже обычным щелчком. Так бывает, когда отключён контроль учётных записей (UAC).")
                + "\n\nЧтобы прочитать папки, Windows сама предъявит каждому устройству вашу учётную запись администратора. В своей сети это обычно не страшно. В чужой или общей сети вредоносное устройство может этим воспользоваться."
                + (ByChoice ? "\n\nБезопаснее закрыть программу и открыть её обычным щелчком." : "") + "\n\nПрочитать общие папки?";
            using (var no = new CheckBox { Text = "Больше не спрашивать" })
            {
                if (Theme.Say(this, t, "KDG Gold Scanner", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, null, no, true) != DialogResult.Yes) return false;
                adminYes = true; if (no.Checked) { set.AdminShares = true; SaveSettings(); }
            }
            return true;
        }

        // Одна кнопка: первое нажатие читает и раскрывает папки, повторное всё сворачивает
        bool AnyOpen { get { return devices.Any(d => d.Expanded && d.Shares.Count > 0); } }

        void CollapseShares()
        {
            foreach (Device d in devices) d.Expanded = false;
            Rebuild();
            lbStatus.Text = "Папки свёрнуты";
        }

        int reading; void ShareLook() { btShares.Enabled = reading == 0 && tabs.Current < TabBlue; }      // на вкладках Bluetooth, USB и снимков не видно, у кого просим папки
        // Кнопка передаёт весь список, меню устройства - выбранные строки
        void ReadShares(IEnumerable<Device> from)
        {
            List<Device> t = from.Where(d => d.Online && d.Ports.Contains(445) && d.ShareNote != Device.Reading).ToList();
            if (t.Count == 0) { lbStatus.Text = devices.Any(d => d.Online) ? "Устройств с общими папками (порт 445) не найдено" : "Сначала нажмите \"Сканировать\": пока неизвестно, кто в сети"; return; }
            if (!SharesAllowed()) { lbStatus.Text = "Общие папки не читались"; return; }
            reading += t.Count; ShareLook(); int[] run = t.Select(d => { d.ShareNote = Device.Reading; return ++d.ShareRun; }).ToArray(); Rebuild();
            int left = t.Count, net = era; var half = new List<string>();
            lbStatus.Text = "Читаю общие папки: " + string.Join(", ", t.Select(d => d.IpText).ToArray());
            uint[] ip = t.Select(d => d.Ip).ToArray(); string[] mac = t.Select(d => d.Mac).ToArray();
            ShareResult.AskAll(t, n => net == era && t[n].ShareRun == run[n], (n, r) => Ui(() =>
                    {
                        Device x = t[n]; bool mine = x.ShareRun == run[n];      // начат более новый запрос - его состояние не трогаем
                        if (mine && (r == null || net != era || !x.Online || x.Ip != ip[n] || x.Mac != mac[n])) x.DropShares();      // пока спрашивали, строка могла стать другим устройством
                        else if (mine) { if (r.Half) half.Add(x.IpText); x.Shares = r.Shares; x.Locked = r.Locked; x.Unsure = r.Unsure; x.ShareNote = r.Note; x.Expanded = r.Shares.Count > 0; }
                        reading--; ShareLook(); Rebuild();
                        if (--left > 0) return;
                        string[] no = t.Where(q => q.Shares.Count == 0).Select(q => q.IpText + " " + q.ShareNote).ToArray();
                        lbStatus.Text = "Общие папки прочитаны, устройств: " + (t.Count - no.Length) + (no.Length > 0 ? ". Без списка: " + string.Join(", ", no) : "");
                        int closed = t.Sum(q => q.Locked.Count);
                        if (closed > 0) lbStatus.Text += ". Закрытых папок: " + closed;
                        if (half.Count > 0) lbStatus.Text += ". Проверены не все папки: " + string.Join(", ", half.ToArray());
                    }));
        }

        void FillDeviceMenu(ToolStripItemCollection m)
        {
            m.Clear();
            Row row = Current();
            if (row == null) { m.Add(new ToolStripMenuItem("Выберите устройство в таблице") { Enabled = false }); return; }
            Device d = row.D; string ip = d.IpText;
            bool many = Selected().Count > 1;
            if (row.Share != null) { string s = row.Share; m.Add(Item("Открыть папку " + s, delegate { OpenShare(d, s); }, "Enter")); m.Add(new ToolStripSeparator()); }

            if (!many && row.Share == null) m.Add(Item("Всё об этом устройстве", delegate { OpenCard(d, true); }));
            ToolStripMenuItem inv = Item("Расследовать: что это?", delegate { Investigate(); }, "F3"); inv.Enabled = scanner == null; m.Add(inv);
            if (!many && d.Doubt) AddYesNo(m, d);
            if (!many && (d.Answered ? (d.Brand == "Apple" || d.Brand == "") && d.Model == "" && (d.What == "Смартфон" || d.What == "Планшет") : System.Text.RegularExpressions.Regex.IsMatch(Kind.Guess(d), "iPhone|iPad"))) m.Add(Item("Узнать модель по Bluetooth...", delegate { AskApple(d); }));
            m.Add(Item(YesText(d), delegate { Answer(d); }, "F4"));
            m.Add(new ToolStripSeparator());
            ToolStripMenuItem web = Item("Открыть в браузере", null);
            var urls = new List<string>();
            foreach (int p in d.Ports)
                if (p == 80) urls.Add("http://" + ip); else if (p == 443) urls.Add("https://" + ip);
                else if (p == 5001) urls.Add("https://" + ip + ":5001"); else if (p == 5000 || p == 8080) urls.Add("http://" + ip + ":" + p);
            if (urls.Count == 0) { urls.Add("http://" + ip); urls.Add("https://" + ip); }
            foreach (string u in urls) { string x = u; web.DropDownItems.Add(Item(x, delegate { Start(x, ""); })); }
            m.Add(web);

            ToolStripMenuItem dirs = Item("Общие папки", null);
            ToolStripMenuItem read = Item("Показать папки", delegate { ReadShares(Selected()); });
            read.Enabled = btShares.Enabled; dirs.DropDownItems.Add(read); dirs.DropDownItems.Add(new ToolStripSeparator());
            dirs.DropDownItems.Add(Item(@"\\" + ip, delegate { OpenShare(d, ""); }));
            foreach (string s in d.Shares) { string x = s; dirs.DropDownItems.Add(Item(d.ShareName(x), delegate { OpenShare(d, x); })); }
            dirs.DropDownItems.Add(new ToolStripSeparator());
            dirs.DropDownItems.Add(Item("Диск C: (администратор, C$)", delegate { OpenShare(d, "C$"); }));
            m.Add(dirs);
            if (d.Ports.Contains(22)) m.Add(Item("Вход по SSH...", delegate { Ssh(d); }));
            if (CanPower(d))
            {
                ToolStripMenuItem off = Item("Выключить или перезагрузить", null);
                off.DropDownItems.Add(Item("Выключить через минуту...", delegate { Power(d, "/s"); })); off.DropDownItems.Add(Item("Перезагрузить через минуту...", delegate { Power(d, "/r"); })); off.DropDownItems.Add(Item("Отменить", delegate { Power(d, "/a"); }));
                m.Add(off);
            }
            m.Add(Item("Удалённый рабочий стол (RDP)", delegate { Start(Sys("mstsc.exe"), "/v:" + ip); }));
            m.Add(Item("Ping без остановки", delegate { Start(Sys("cmd.exe"), "/k ping -t " + ip); }));
            m.Add(Item("Трассировка (tracert)", delegate { Start(Sys("cmd.exe"), "/k tracert -d " + ip); }));
            m.Add(new ToolStripSeparator());
            ToolStripMenuItem wol = Item(many ? "Разбудить выбранные (WoL)" : "Разбудить (WoL)", delegate { WakeSelected(); });
            wol.Enabled = Selected().Any(x => x.Mac != "");
            m.Add(wol);
            ToolStripMenuItem re = Item("Проверить ещё раз", delegate { Rescan(); }); re.Enabled = scanner == null; m.Add(re);
            m.Add(new ToolStripSeparator());
            m.Add(Item("Когда появлялось в сети...", delegate { Theme.Say(this, Visits.Text(d), d.CustomName != "" ? d.CustomName : d.IpText, MessageBoxButtons.OK, MessageBoxIcon.Information); }));
            m.Add(Item("Моё название, место и комментарий...", delegate { EditName(); }, "F2"));
            if (many) m.Add(Item("Место для выбранных...", delegate { SetPlace(); }));
            if (d.Mac != "") m.Add(Item("Определить по MAC...", delegate { LookupMac(Macs.Show(d.Mac)); }));
            ToolStripMenuItem copy = Item("Копировать", null);
            copy.DropDownItems.Add(Item("IP: " + ip, delegate { Copy(ip); }));
            if (d.Mac != "") foreach (string form in Macs.Forms(d.Mac)) { string x = form; copy.DropDownItems.Add(Item("MAC: " + x, delegate { Copy(x); })); }
            if (d.HostName != "") copy.DropDownItems.Add(Item("Имя: " + d.HostName, delegate { Copy(d.HostName); }));
            copy.DropDownItems.Add(Item("Строки целиком", delegate { CopyRows(); }, "Ctrl+C"));
            m.Add(copy);
            m.Add(Item("Удалить из списка", delegate { DeleteSelected(); }, "Del"));
        }

        void Teach(string topic) { using (var h = new SnmpHelp(Font, Icon, k, "", topic)) h.ShowDialog(this); }
        static string Sys(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }

        void Start(string file, string args)
        {
            try { using (Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true })) { } }
            catch (Exception ex) { Warn("Не открылось: " + file + " " + args + "\n\n" + ex.Message); }
        }

        void OpenShare(Device d, string share)
        {
            // Имя папки прислало чужое устройство: открываем только Проводником и только как имя папки
            if (share.IndexOfAny(new[] { '\\', '/', '"' }) >= 0) { Warn("Странное имя папки, не открываю: " + share); return; }
            if (!SharesAllowed()) { lbStatus.Text = "Общие папки не читались"; return; }
            string path = @"\\" + d.IpText + (share == "" ? "" : @"\" + share), mac = d.Mac; uint ip = d.Ip; int at = turn;
            // Проводник тоже предъявит устройству учётную запись: те же проверки, что и при чтении папок
            new Thread(() =>
            {
                string bad; try { bad = ShareResult.Bad(ip, mac); } catch (Exception ex) { bad = ex.Message; }
                Ui(() => { if (at != turn) lbStatus.Text = "Папка не открыта: сеть сменилась"; else if (bad != null) lbStatus.Text = "Папка не открыта: " + Net.ToText(ip) + " " + bad; else Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + path + "\""); });
            }) { IsBackground = true, Name = "open" }.Start();
        }

        void OpenDefault()
        {
            Row r = Current();
            if (r == null) return;
            if (r.Share != null) { OpenShare(r.D, r.Share); return; }
            string ip = r.D.IpText; List<int> p = r.D.Ports;
            if (p.Contains(5001)) Start("https://" + ip + ":5001", "");
            else if (p.Contains(443)) Start("https://" + ip, "");
            else if (p.Contains(80)) Start("http://" + ip, "");
            else if (p.Contains(5000)) Start("http://" + ip + ":5000", "");
            else if (p.Contains(8080)) Start("http://" + ip + ":8080", "");
            else if (p.Contains(445)) OpenShare(r.D, "");
            else if (p.Contains(3389)) Start(Sys("mstsc.exe"), "/v:" + ip);
            else lbStatus.Text = ip + ": нечего открыть (нет веб-страницы, общих папок и RDP)";
        }

        void WakeSelected()
        {
            List<Device> t = Selected().Where(d => d.Mac != "").ToList();
            var names = new List<string>();
            foreach (Device d in t) if (Net.Wake(Net.ParseMac(d.Mac)).Count > 0) names.Add(d.CustomName != "" ? d.CustomName : d.IpText);
            lbStatus.Text = names.Count == 0 ? "Пакет WoL не отправлен: нет подключения к сети"
                : "Пакет WoL отправлен: " + string.Join(", ", names.ToArray()) + ". Проверьте через минуту (\"Проверить ещё раз\")";
        }

        void WakeByMac()
        {
            string[] v = Ask("Разбудить по MAC", new[] { "MAC устройства:" }, new[] { "" }, x => Net.ParseMac(x[0]) == null ? "MAC: 12 знаков, например 3C-7C-3F-00-11-22" : null);
            if (v == null) return;
            byte[] mac = Net.ParseMac(v[0]);
            List<string> to = Net.Wake(mac);
            lbStatus.Text = to.Count == 0 ? "Пакет WoL не отправлен: нет подключения к сети" : "Пакет WoL для " + Macs.Show(BitConverter.ToString(mac)) + " отправлен: " + string.Join(", ", to.ToArray());
        }

        static string YesText(Device d) { return d.Answered ? "Изменить ответ, что это..." : d.Guess == "" ? "Указать, что это..." : "Да, это оно..."; }

        // Ответ человека, что это за устройство. Запоминается по MAC, как и имя
        /// <summary>"Да" у догадки: записать её как ответ без окна; если чего-то не хватает или есть сомнение - то же окно, что "Да, это оно..."</summary>
        void Confirm(Device d)
        {
            string what, brand, model;
            if (!QuickAnswer(d, out what, out brand, out model)) { Answer(d); return; }
            foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac)) { x.What = what; x.Brand = brand; x.Model = model; }
            d.IsNew = false;
            SaveList(); Rebuild(); SyncBase(); OfferShare(d);
        }

        /// <summary>Ответ ровно из того, что человек видит в строке. Нельзя однозначно (два вида через "или", вид не из списка,
        /// марка или модель, которых в строке нет) - false, и откроется обычное окно</summary>
        static bool QuickAnswer(Device d, out string what, out string brand, out string model)
        {
            what = brand = model = "";
            string g = Kind.Guess(d), shown = Kind.What(d);
            if (shown == "" || System.Text.RegularExpressions.Regex.IsMatch(shown, @"\bили\b|/|^похоже|^возможно|^есть |^техника ")) return false;
            Hit h = Library.Find(d);
            bool lib = h != null && !h.Weak && h.Text != "" && shown == h.Text && Library.Better(d, g) == h.Text;      // строку уточнила открытая база: вид, марка и модель - из неё
            what = shown == Kind.Provider ? "Роутер провайдера" : Base.KindOf(lib ? h.Kind : g);
            if (what == "" || what == "Другое") return false;
            if (lib && h.Caught) return false;      // модель из текста устройства человек впишет сам, в окне
            if (lib) { brand = h.Brand; model = h.Model; }
            bool apple = System.Text.RegularExpressions.Regex.IsMatch(shown, @"\biP(hone|ad)\b");      // iPhone и iPad - всегда Apple, даже если слова Apple в строке нет
            if (!lib) { string b = apple ? "Apple" : Base.BrandOf(d.Vendor); if (b != "" && (apple || shown.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0)) brand = b; }
            if (brand != "" && !(apple && brand == "Apple") && shown.IndexOf(brand, StringComparison.OrdinalIgnoreCase) < 0) brand = model = "";
            if (model != "" && (shown.IndexOf(model, StringComparison.OrdinalIgnoreCase) < 0 || Base.Check(model, brand, d) != "")) return false;
            return true;
        }

        /// <summary>false - человек передумал</summary>
        bool Answer(Device d, string[] was = null)
        {
            using (var f = new AnswerForm(d, memory, Font, k))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac))
                {
                    if (f.Cleared) { x.What = x.Brand = x.Model = ""; continue; }
                    x.What = f.What; x.Brand = f.Brand; x.Model = f.Model; x.CustomName = f.Mine;
                }
            }
            d.IsNew = false;
            SaveList(); Rebuild(); SyncBase(); OfferShare(d, was); return d.Answered;
        }

        // Своя база: записать ответы этого ПК и узнать ответы с других. Папка сетевая, поэтому в фоне
        readonly object baseGate = new object();
        void SyncBase()
        {
            Base.Own(memory); Rebuild();
            string dir = set.BaseDir;
            new Thread(() =>
            {
                string err; lock (baseGate) err = Base.Sync(dir);
                Ui(() => { Rebuild(); if (err != "") lbStatus.Text = err; });
            }) { IsBackground = true, Name = "base" }.Start();
        }

        void EditName()
        {
            Row r = Current();
            if (r != null) EditName(this, r.D);
        }
        void EditName(Form over, Device d)
        {
            string[] v = Ask(over, "Устройство " + (d.Ip == 0 ? Macs.Show(d.Mac) : d.IpText), new[] { "Моё название:", PlaceLabel, "Комментарий:" }, new[] { d.CustomName, d.Place, d.Comment }, null);
            if (v == null) return;
            if (d.Mac != "" && !memory.Contains(d) && !memory.Any(x => x.Mac == d.Mac)) memory.Add(d);      // с карты портов: свич его видит, а сканеру оно не ответило
            foreach (Device x in memory)
                if (x == d || (d.Mac != "" && x.Mac == d.Mac)) { x.CustomName = v[0].Trim(); x.Place = v[1].Trim(); x.Comment = v[2].Trim(); }
            d.IsNew = false;
            SaveList(); Rebuild();
        }

        const string PlaceLabel = "Место (этаж, комната):";
        /// <summary>Одно место сразу нескольким: "2-й этаж", "бойлерная".</summary>
        void SetPlace()
        {
            List<Device> t = Selected(); if (t.Count == 0) return;
            string[] v = Ask("Место для выбранных: " + t.Count, new[] { PlaceLabel }, new[] { t.All(d => d.Place == t[0].Place) ? t[0].Place : "" }, null);
            if (v == null) return;
            foreach (Device d in t) foreach (Device x in memory) if (x == d || d.Mac != "" && x.Mac == d.Mac) x.Place = v[0].Trim();
            SaveList(); Rebuild();
        }

        void ShowMap(bool ports = false)
        {
            if (!devices.Any(d => d.Online)) { Theme.Say(this, "Карта строится по результатам сканирования. Сначала нажмите \"Сканировать\".", "Карта сети", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (var w = new MapForm(Font, Icon, k, () => devices, () => cbNet.SelectedItem as Adapter, () => scanner == null ? "" : "Сканирование ещё идёт, карта пополняется.", EditName, () => switches, () => memory, AskSwitch) { OpenPorts = ports }) w.ShowDialog(this);
        }

        void DeleteSelected()
        {
            List<Device> t = Selected();
            if (t.Count == 0) return;
            if (Theme.Say(this, "Удалить из списка: " + (t.Count == 1 ? t[0].IpText + " " + t[0].CustomName : t.Count + " устройств") + "?\nИмя и комментарий пропадут. Если устройство в сети, следующее сканирование найдёт его снова.",
                App.Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            foreach (Device d in t) { devices.Remove(d); memory.Remove(d); } whole = false; dropped = true;      // удалённое могло быть неузнанным
            SaveList(); Rebuild(); SyncBase();
        }

        void Copy(string s)
        {
            try { Clipboard.SetText(s); lbStatus.Text = "Скопировано"; }
            catch (System.Runtime.InteropServices.ExternalException) { lbStatus.Text = "Буфер обмена занят другой программой, повторите"; }
        }
        void CopyRows()
        {
            List<Device> t = Selected();
            if (t.Count > 0) Copy(string.Join("\r\n", t.Select(d => string.Join("\t", Enumerable.Range(0, ColNames.Length).Select(c => Cell(d, c) + (c == 10 && d.Doubt ? "?" : "")).ToArray())).ToArray()));
        }

        // ---------- файлы ----------
        void DoExport()
        {
            using (var dlg = new SaveFileDialog { Filter = Lang.T("CSV для Excel (*.csv)|*.csv|Страница HTML (*.html)|*.html"), DefaultExt = "csv", FileName = Lang.T("Сеть " + Dates.File(DateTime.Now) + ".csv"), AddExtension = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Export.Write(dlg.FileName, rows.Where(r => r.Share == null).Select(r => r.D));
                    lbStatus.Text = "Сохранено: " + dlg.FileName;
                }
                catch (Exception ex) { Warn("Файл не сохранён:\n" + ex.Message); }
            }
        }

        void SaveCopy()
        {
            using (var dlg = new SaveFileDialog { Filter = Lang.T("Список устройств (*.xml)|*.xml"), FileName = Lang.T("Устройства " + Dates.File(DateTime.Now) + ".xml") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { Store.Save(dlg.FileName, memory); lbStatus.Text = "Сохранено: " + dlg.FileName; }
                catch (Exception ex) { Warn("Файл не сохранён:\n" + ex.Message); }
            }
        }

        void ImportNames()
        {
            using (var dlg = new OpenFileDialog { Filter = Lang.T("Список устройств (*.xml)|*.xml") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                List<Device> l;
                try { l = Store.Load(dlg.FileName); }
                catch (Exception ex) { Warn("Файл не читается:\n" + ex.Message); return; }
                int added, named; Store.Merge(memory, l, out added, out named);
                SaveList(); Rebuild(); SyncBase();
                lbStatus.Text = "Загружено в память: добавлено устройств " + added + ", обновлено имён " + named;
            }
        }

        // ---------- окна ----------
        /// <summary>Простое окно с полями ввода; null = отмена. check возвращает текст ошибки или null.</summary>
        string[] Ask(string title, string[] labels, string[] values, Func<string[], string> check, params CheckBox[] extra) { return Ask(this, title, labels, values, check, extra); }
        string[] Ask(Form over, string title, string[] labels, string[] values, Func<string[], string> check, params CheckBox[] extra)
        {
            using (var f = new Form { Text = title, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink })
            {
                var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding((int)(10 * k)) };
                var boxes = new List<TextBox>();
                for (int i = 0; i < labels.Length; i++)
                {
                    t.Controls.Add(new Label { Text = labels[i], AutoSize = true, Anchor = AnchorStyles.Left }, 0, i);
                    var b = new TextBox { Text = values[i], Width = (int)(330 * k), AccessibleName = labels[i] };
                    if (labels[i] == PlaceLabel)
                    {   // уже введённые места подсказываются: одно и то же место должно писаться одинаково
                        b.AutoCompleteCustomSource.AddRange(memory.Select(d => d.Place).Where(x => x != "").Distinct().ToArray());
                        b.AutoCompleteSource = AutoCompleteSource.CustomSource; b.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
                    }
                    boxes.Add(b); t.Controls.Add(b, 1, i);
                }
                int row = labels.Length;
                foreach (CheckBox c in extra) { c.AutoSize = true; t.Controls.Add(c, 0, row); t.SetColumnSpan(c, 2); row++; }
                var p = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right };
                var cancel = new Button { Text = "Отмена", AutoSize = true, DialogResult = DialogResult.Cancel };
                var ok = new Button { Text = "OK", AutoSize = true };
                string[] result = null;
                ok.Click += delegate
                {
                    string[] v = boxes.Select(b => b.Text).ToArray();
                    string err = check == null ? null : check(v);
                    if (err != null) { Theme.Say(f, err, title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    result = v; f.DialogResult = DialogResult.OK;
                };
                p.Controls.Add(cancel); p.Controls.Add(ok);
                t.Controls.Add(p, 0, row); t.SetColumnSpan(p, 2);
                f.Controls.Add(t); f.AcceptButton = ok; f.CancelButton = cancel;
                Theme.Apply(f);
                f.ShowDialog(over);
                return result;
            }
        }

        static bool InRange(string s, int min, int max, out int v) { return int.TryParse(s.Trim(), out v) && v >= min && v <= max; }

        void EditSettings()
        {
            var names = new CheckBox { Text = "Узнавать имена устройств (DNS, NetBIOS, mDNS)", Checked = set.ResolveNames };
            int th = 0, dt = 0, tr = 0, pt = 0, po = 0; List<int> ports;
            string[] v = Ask("Настройки сканирования",
                new[] { "Порты:", "Адресов одновременно (1-64):", "Подробности одновременно (1-32):", "Проходов поиска (1-5):", "Ждать ping, мс:", "Ждать порт, мс:", "Общая папка базы для своих ПК:" },
                new[] { set.Ports, set.HostThreads.ToString(), set.DetailThreads.ToString(), set.Tries.ToString(), set.PingTimeout.ToString(), set.PortTimeout.ToString(), set.BaseDir },
                x => !Settings.TryPorts(x[0], out ports) ? "Порты: числа от 1 до 65535 через запятую"
                    : !InRange(x[1], 1, 64, out th) ? "Адресов одновременно: от 1 до 64"
                    : !InRange(x[2], 1, 32, out dt) ? "Подробности одновременно: от 1 до 32"
                    : !InRange(x[3], 1, 5, out tr) ? "Проходов поиска: от 1 до 5"
                    : !InRange(x[4], 200, 10000, out pt) ? "Ждать ping: от 200 до 10000 мс"
                    : !InRange(x[5], 200, 10000, out po) ? "Ждать порт: от 200 до 10000 мс" : null, names);
            if (v == null) return;
            Settings.TryPorts(v[0], out ports);
            set.Ports = string.Join(", ", ports.Select(p => p.ToString()).ToArray());
            set.HostThreads = th; set.DetailThreads = dt; set.Tries = tr; set.PingTimeout = pt; set.PortTimeout = po;
            set.ResolveNames = names.Checked; set.BaseDir = v[6].Trim().Trim('"');
            SaveSettings(); SyncBase();
        }

        void About()
        {
            Theme.Say(this, App.Title + " " + App.Version + "\n\nПрограмма кипрской компании KDG Gold, " + App.Site + "\nОрганизатор: Дмитрий Калиниченко\n\nБесплатна и для дома, и для бизнеса: на любом числе компьютеров, без регистрации.\nЛицензия Apache 2.0, без гарантий.\n\n# Портативная или установленная\n\nПортативная работает без прав администратора, а открыть порт в брандмауэре Windows можно только с ними. Поэтому она находит все устройства, но не видит, кто подключается к сети прямо сейчас и кто раздаёт в ней адреса: эти сообщения приходят на закрытые порты. Зато она ничего не меняет в Windows и хранит настройки в папке рядом с собой, её можно носить на флешке. Не понадобилась - удалите папку.\n\nУстановщик запускается с правами администратора: Windows один раз спросит подтверждение. С этими правами он разрешает сканеру открывать на время работы два порта, UDP 67 и 68. Поэтому установленная показывает то, чего портативная не видит: кто подключается к сети прямо сейчас и нет ли в ней второго роутера, который тоже раздаёт адреса. Из-за такого роутера у части устройств пропадает интернет. Сама программа после установки работает с обычными правами. Плюс ярлыки и один список устройств для всех пользователей компьютера.\n\n# Если решите удалить\n\nМы сами не любим, когда программы оставляют тонны мусора в реестре и в служебных файлах. Поэтому уделили этому особое внимание, прежде всего для самих себя: по чистоте после удаления установленная версия максимально приближена к портативной.\n\nУдалите сканер как любую программу, в параметрах Windows. Он уберёт за собой всё: файлы, настройки, ярлыки, свои записи в реестре, правила брандмауэра и служебную задачу. И даже то, что записала о нём сама Windows: счётчики запусков, файлы Prefetch и отчёты о сбоях. Останутся только записи в журнале событий Windows и её список фоновой активности, который она чистит сама. Если другой пользователь компьютера не вошёл в систему, в его части реестра останутся заметки Windows о сканере. Список устройств с вашими названиями перед удалением можно сохранить.\n\n# Подпись\n\nНастоящая программа подписана: правая кнопка по файлу > Свойства > Цифровые подписи > " + App.Signer + ". Если подписи нет или имя другое, это подделка.\n\n# Что программа делает в сети\n\nЧтобы узнать устройство, читает в вашей сети то, что оно показывает любому: имя, заглавную страницу, сертификат. Имена спрашивает и у DNS-сервера, который настроен на этом компьютере. Пароли не подбирает.\n\nПока открыта, слушает, кто просит адрес у роутера, а при запуске и сканировании спрашивает, кто в сети раздаёт адреса. Для этого установленный сканер открывает в брандмауэре Windows только два нужных ему порта, UDP 67 и 68. При выходе он сам их закрывает. Когда вы открываете список общих папок, Windows предъявляет устройству вашу учётную запись.\n\n# Ваши данные\n\nДанные о вашей сети сама никуда не отправляет. Общую базу устройств скачивает с нашего сайта сама. Кроме этого, в интернет обращается, только когда вы обновляете базу производителей (скачивает её с сайта IEEE), отправляете нам сообщение или ответ в общую базу, или включили автоматические отчёты о сбоях. Поиск по MAC открывает браузер и передаёт только начало адреса.\nЕсли вы согласились помогать общей базе устройств, раз в день скачивает её с нашего сайта и сразу отправляет ваши \"да\" и \"нет\" о моделях из неё.\n" + Lang.T("Достаточно одного ответа, дальше свежая база приходит каждый день сама, пока вы помогаете.") + " " + Lang.T("Для этого сервер выдаёт талон: в нём только срок и подпись сервера, у всех, кто получил его в тот же день, он одинаковый.") + "\n\nСписок устройств и имён:\n" + Store.FileName +
                (Setup.Here ? "" : "\n\nЗапущена без установки. Настройки и названия устройств лежат здесь: " + Place.Dir) + "\n\nБаза производителей (IEEE): от " + Dates.Day(Oui.Date) + ", записей " + Oui.Count + ".\nОткрытые базы признаков от " + Dates.Day(Library.Date) + ": Home Assistant, Recog (Rapid7), Nordic Semiconductor, AppleDB, usb.ids, mac-tracker (runZero).", App.Title, MessageBoxButtons.OK, MessageBoxIcon.Information, Flag.Cyprus((int)(48 * DeviceDpi / 96f)), null, false, true);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            bool inText = tbFrom.Focused || tbTo.Focused || tbFilter.Focused;
            switch (key)
            {
                case Keys.Control | Keys.D1: case Keys.Control | Keys.D2: case Keys.Control | Keys.D3: case Keys.Control | Keys.D4: case Keys.Control | Keys.D5: case Keys.Control | Keys.D6: tabs.Current = (key & Keys.KeyCode) - Keys.D1; return true;
                case Keys.F5: if (scanner == null) StartScan(); return true;
                case Keys.Escape:
                    if (tbFilter.Focused && tbFilter.Text != "") tbFilter.Text = ""; else if (scanner == null && card.Visible) { cardShut = true; HideCard(); } else StopScan();
                    return true;
                case Keys.Control | Keys.S: DoExport(); return true;
                case Keys.Control | Keys.D: CompareScans(); return true;
                case Keys.Control | Keys.M: ShowMap(); return true;
                case Keys.Control | Keys.T: ShowTips(); return true;
                case Keys.Control | Keys.F: tbFilter.Focus(); tbFilter.SelectAll(); return true;
                case Keys.Enter:
                    if (tbFrom.Focused || tbTo.Focused) { if (scanner == null) StartScan(); return true; }
                    if (list.Focused) { OpenDefault(); return true; }
                    break;
            }
            if (!inText && list.Focused)
                switch (key)
                {
                    case Keys.F2: EditName(); return true;
                    case Keys.F3: Investigate(); return true;
                    case Keys.F4: if (Current() != null) Answer(Current().D); return true;
                    case Keys.Delete: DeleteSelected(); return true;
                    case Keys.Control | Keys.C: CopyRows(); return true;
                    case Keys.Control | Keys.A:
                        list.BeginUpdate(); for (int i = 0; i < rows.Count; i++) list.SelectedIndices.Add(i); list.EndUpdate(); return true;
                    case Keys.Right:
                    case Keys.Left:
                        Row r = Current();
                        if (r != null && (r.D.CanRead && key == Keys.Right || r.D.Shares.Count > 0 && r.D.Expanded != (key == Keys.Right))) { Open(r.D, key == Keys.Right); return true; }
                        break;
                }
            return base.ProcessCmdKey(ref msg, key);
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // Без этого первый же запрос к устройству в сети заставляет Windows искать прокси-сервер и оставить в реестре две
            // записи о программе (Tracing). Прокси нужен только для интернета, там он указан отдельно
            System.Net.WebRequest.DefaultWebProxy = null;
            string key = args.Length == 0 ? "" : args[0].ToLowerInvariant(); bool quiet = args.Skip(1).Any(x => x.ToLowerInvariant() == "/quiet");
            if (key == "/install" || key == "/uninstall-run") Lang.Use(args.Where(x => x.StartsWith(Setup.Tongue)).Select(x => x.Substring(Setup.Tongue.Length)).FirstOrDefault());
            if (key == "/install") return Setup.Install(quiet);
            if (key == "/uninstall-run") return Setup.Remove(quiet, args.Any(x => x.ToLowerInvariant() == "/keep"));
            // Без окна: KDG_Gold_Scanner.exe /scan файл.csv|файл.html [от до]
            if (args.Length >= 2 && args[0].ToLowerInvariant() == "/scan") return ScanToFile(args);
            if (args.Length == 1 && args[0].ToLowerInvariant() == "/access") return Access.Guard();      // запускает только задача Windows
            Feedback.Early();
            try { Lang.Use(Settings.Load().Lang); } catch (Exception) { Lang.Use(""); }      // до первого окна и до русских надписей в полях классов
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (key == "/uninstall") return Setup.Uninstall();
            // Вторая копия не нужна: она спорила бы с первой за список. Показываем уже открытую, она может быть свёрнута к часам
            bool first = true; EventWaitHandle show = null;
            try { show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\KDG_NetScanner_window_" + Place.Dir.ToLowerInvariant().GetHashCode().ToString("X8"), out first); } catch (UnauthorizedAccessException) { }
            if (!first) { show.Set(); return 0; }
            // Ловушку сбоев ставим до первого окна: после него Windows Forms запрещает менять режим и программа падает при запуске
            Feedback.Watch(); var form = new MainForm(); Feedback.Known = form.Names; form.Shown += delegate { form.BeginInvoke(new Action(Feedback.Earlier)); };
            if (show != null) new Thread(() => { while (true) { show.WaitOne(); try { if (form.IsHandleCreated) form.BeginInvoke(new Action(form.Reveal)); } catch (InvalidOperationException) { } } }) { IsBackground = true, Name = "show" }.Start();
            Application.Run(form);
            return 0;
        }

        static int ScanToFile(string[] args)
        {
            uint a, b;
            if (args.Length >= 4) { if (!Net.TryParse(args[2], out a) || !Net.TryParse(args[3], out b) || b < a || b - a > 4095) return 2; }
            else
            {
                Adapter ad = Net.Adapters().FirstOrDefault();
                if (ad == null) return 3;
                a = ad.First; b = ad.Last;
                if (b - a > 1022) { a = (ad.Ip & 0xFFFFFF00) + 1; b = a + 253; }
            }
            var ips = new List<uint>();
            for (uint i = 0; i <= b - a; i++) ips.Add(a + i);
            var found = new Dictionary<uint, HostResult>();
            var done = new ManualResetEvent(false);
            Kind.Refresh();
            var st = Settings.Load(); People.Off = !st.BaseOn; var sc = new Scanner(st);
            sc.Found += r => { lock (found) found[r.Ip] = r; };
            sc.Finished += s => done.Set();
            sc.Start(ips);
            done.WaitOne();
            List<Device> known;
            string note;
            try { known = Store.LoadMain(out note); } catch (Exception) { known = new List<Device>(); }
            Export.Write(args[1], found.Values.OrderBy(r => r.Ip).Select(r =>
            {
                Device k = known.FirstOrDefault(x => r.Mac != "" ? x.Mac == r.Mac : x.Mac == "" && x.Ip == r.Ip && !string.IsNullOrEmpty(r.HostName) && string.Equals(x.HostName, r.HostName ?? "", StringComparison.OrdinalIgnoreCase));      // за роутером MAC не виден: если устройство теперь зовётся иначе или не назвалось, это может быть уже другое
                return new Device
                {
                    Ip = r.Ip, Mac = r.Mac, Ping = r.Ping, Lag = r.Lag, HostName = r.HostName ?? "", Ports = r.Ports ?? new List<int>(), AppleHint = r.AppleHint, TvPorts = r.TvPorts, Says = r.Says, Services = r.Services, Web = r.Web, Ttl = r.Ttl, Odd = r.Odd ?? new List<int>(),
                    Online = true, LastSeen = DateTime.Now, CustomName = k == null ? "" : k.CustomName, Comment = k == null ? "" : k.Comment, Place = k == null ? "" : k.Place, FirstSeen = k == null ? DateTime.MinValue : k.FirstSeen
                };
            }));
            return 0;
        }
    }
}
