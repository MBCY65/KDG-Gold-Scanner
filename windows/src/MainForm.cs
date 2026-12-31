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
        // Windows просит одну и ту же строку по нескольку раз на каждую ячейку. Пока идёт одна перерисовка, строка собирается один раз; потом забываем, чтобы не показать старое
        readonly Dictionary<int, ListViewItem> drawn = new Dictionary<int, ListViewItem>(); bool painting;
        public ListViewItem Once(int row, Func<int, ListViewItem> make) { ListViewItem x; if (!painting) return make(row); if (!drawn.TryGetValue(row, out x)) drawn[row] = x = make(row); return x; }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0F && !painting) { painting = true; try { base.WndProc(ref m); } finally { painting = false; drawn.Clear(); } return; }      // WM_PAINT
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
        public static readonly Color[] Hues = { Color.FromArgb(225, 228, 232), Color.FromArgb(255, 70, 50), Color.FromArgb(255, 185, 30), Color.FromArgb(90, 255, 130),
            Color.FromArgb(60, 225, 255), Color.FromArgb(70, 120, 255), Color.FromArgb(205, 90, 255) };      // неизвестна, меньше 100 Мбит, от 100 Мбит, от гигабита, 2,5, 5 и 10 Гбит
        int[] tint, mix = { };
        /// <summary>Цвета по скорости (Pace.Step) для каждого огонька; null - просто найденные, все зелёные.</summary>
        public void Show(int[] speeds, int[] all = null) { tint = speeds; mix = all ?? new int[0]; Invalidate(); }
        public Blinker(float k) { this.k = k; AutoSize = false; Size = new Size((int)(96 * k), (int)(22 * k)); Margin = new Padding((int)(6 * k), 0, (int)(6 * k), 0); Enabled = true; }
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
        /// <summary>Цвета включённого светодиода: сам цвет и раскалённая середина. Одни для свитча и строк таблицы (Тим 20.12.2026: "все по свечению одинаково"); лампочка базы - отдельный выпуклый светодиод, см. Led.</summary>
        static Color Shine(Color c0) { return Theme.Dim ? Theme.Mix(c0, Color.FromArgb(16, 24, 18), Theme.Glow == 2 ? 0.4 : 0.1) : c0; }
        static Color Hot(Color c0) { return Theme.Mix(Shine(c0), Color.White, Theme.Glow == 2 ? 0.2 : Theme.Dim ? 0.5 : 0.65); }
        static int Halo { get { return Theme.Glow == 2 ? 40 : Theme.Dim ? 105 : 130; } }
        /// <summary>Один утопленный огонёк: точка или полоска. Горит, как светодиод: светлая середина, цвет, вокруг свечение.</summary>
        static void Lamp(Graphics g, RectangleF o, bool line, float k, Color c0, bool lit)
        {
            Action<Color, float, float> spot = (c, more, down) => { using (var b = new SolidBrush(c)) { var q = new RectangleF(o.X - more, o.Y - more + down, o.Width + 2 * more, o.Height + 2 * more); if (line) g.FillRectangle(b, q); else g.FillEllipse(b, q); } };
            float rim = 1.1f * k; spot(Color.FromArgb(120, 124, 128), rim, 0.7f * k);      // освещённый нижний край дырочки: огонёк утоплен
            spot(Color.FromArgb(6, 8, 8), rim, 0);
            if (!lit) { spot(Theme.Mix(c0, Color.FromArgb(4, 10, 6), 0.84), 0, 0); return; }
            Color c1 = Shine(c0);
            if (line) { spot(Color.FromArgb(Halo / 3, c1), 1.8f * k, 0); spot(Color.FromArgb(Halo / 2, c1), k, 0); spot(c1, 0, 0); spot(Hot(c0), -0.8f * k, 0); return; }
            float far = 2.8f * k; var all = new RectangleF(o.X - far, o.Y - far, o.Width + 2 * far, o.Height + 2 * far);
            using (var p = new GraphicsPath()) { p.AddEllipse(all); using (var b = new PathGradientBrush(p) { CenterColor = Color.FromArgb(Math.Min(255, Halo * 2), c1), SurroundColors = new[] { Color.FromArgb(0, c1) } }) g.FillPath(b, p); }
            spot(c1, 0.2f * k, 0); spot(Hot(c0), -0.27f * o.Width, 0);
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
                Color c = Hues[parts[i].Key + 1]; int one = Math.Max(1, (int)k);
                if (lit) using (var b = new SolidBrush(Color.FromArgb(Halo / 2, c))) g.FillRectangle(b, x - one, y, w + 2 * one, size[i]);      // свечение по бокам
                using (var b = new SolidBrush(lit ? Shine(c) : Theme.Mix(c, Color.FromArgb(4, 10, 6), 0.84))) g.FillRectangle(b, x, y, w, size[i]);
                if (lit && w > 2 * one) using (var b = new SolidBrush(Theme.Mix(Shine(c), Hot(c), 0.7))) g.FillRectangle(b, x + one, y, w - 2 * one, size[i]);
                y += size[i];
            }
            g.SmoothingMode = was;
        }
        /// <summary>Тот же огонёк в строке таблицы, перед IP. look: 0 - не горит, дальше цвета по порядку Hues.</summary>
        public const int Looks = 8;
        const float BarWide = 2.6f, BarHigh = 9.5f;      // полоска одна и та же в строке и на значке коммутатора (Тим 29.12.2026)
        public static void InRow(Graphics g, float x, float mid, bool line, float k, int look)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; float w = (line ? BarWide : 5f) * k, h = (line ? BarHigh : 5f) * k;
            Lamp(g, new RectangleF(x - w / 2, mid - h / 2, w, h), line, k, Hues[look == 0 ? 0 : look - 1], look > 0);
        }
        public override Size GetPreferredSize(Size s) { return Size; }
        public override bool CanSelect { get { return false; } }      // Alt и стрелки сразу ведут в "Файл"; щелчок мышью работает
        static void Fill(Graphics g, Color c, float x, float y, float w, float h) { using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y, w, h); }
        /// <summary>Передняя панель коммутатора: крышка сверху, лицевая сторона, тень снизу; под каждым огоньком гнездо порта. Прямые линии - по целым точкам, иначе при масштабе 125 и 150% гнёзда выходят разными.</summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; GraphicsState keep = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias; Func<float, int> z = v => (int)Math.Round(v * k); int one = Math.Max(1, (int)k);
            float d = 3.4f * k, step = (Width - 20 * k) / 8, left = k + (Width - 2 * k - step * 8 - d - 4 * k) / 2; int h = z(20), w = Math.Min(z(8), (int)step - 2 * one), ph = z(7), bars = z(BarHigh);
            var r = new Rectangle(one, (Height - h) / 2, Width - 2 * one, h); Color notch = Color.FromArgb(58, 62, 66);
            using (var p = new GraphicsPath())
            {
                float c = 3 * k; p.AddArc(r.X, r.Y, c, c, 180, 90); p.AddArc(r.Right - c, r.Y, c, c, 270, 90); p.AddArc(r.Right - c, r.Bottom - c, c, c, 0, 90); p.AddArc(r.X, r.Bottom - c, c, c, 90, 90); p.CloseFigure();
                using (var b = new LinearGradientBrush(new Rectangle(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(24, 26, 28), Color.FromArgb(62, 66, 70), 90f)) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(110, 114, 118))) g.DrawPath(pen, p);
            }
            g.SmoothingMode = SmoothingMode.None; int py = r.Y + z(9.5f);
            Fill(g, Color.FromArgb(70, Color.White), r.X + 2 * one, r.Y + one, r.Width - 4 * one, one); Fill(g, Color.FromArgb(110, Color.Black), r.X + 2 * one, r.Bottom - one, r.Width - 4 * one, one);      // свет на ребре крышки и тень под дном
            for (int i = 0; i < 8; i++)
            {
                int px = (int)Math.Round(left + i * step + (d - w) / 2), cut = z(2);
                Fill(g, Color.FromArgb(104, 108, 112), px - one, py - one, w + 2 * one, ph + 2 * one); Fill(g, Color.FromArgb(8, 9, 10), px, py, w, ph);      // рамка и чёрное гнездо
                Fill(g, Color.FromArgb(Theme.Dim ? 110 : 190, 160, 70), px + cut, py, w - 2 * cut, one); Fill(g, notch, px, py + ph - cut, cut, cut); Fill(g, notch, px + w - cut, py + ph - cut, cut, cut);      // контакты и вырез под защёлку
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < on.Length; i++)
            {
                bool line = i == 8; Color c0 = Hues[tint == null ? 3 : tint[i] + 1]; float x = left + i * step;
                if (!line) Lamp(g, new RectangleF(x, r.Y + 5.2f * k - d / 2, d, d), false, k, c0, on[i]);
                else if (tint == null) Lamp(g, new RectangleF(x + (d - BarWide * k) / 2, (Height - BarHigh * k) / 2, BarWide * k, BarHigh * k), true, k, c0, on[i]);
                else for (int p = 0; p < 2; p++) Bar(g, new RectangleF(x - 1.2f * k + p * 5.4f * k, (Height - bars) / 2f, 3 * k, bars), k, mix.Where(s => s >= 2 == (p == 1)).ToArray(), on[i]);      // левая - медленные, меньше гигабита; правая - быстрые
            }
            g.Restore(keep);
        }
    }

    class Row { public Device D; public string Share; }

    public partial class MainForm : Form
    {
        static readonly string[] ColNames = ViewLayout.Names;
        static readonly int[] ColWidths = { 133, 145, 115, 122, 140, 60, 130, 145, 90, 110, 160, 130, 100, 85, 145, 138, 180 };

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
        StatusStrip foot; string dhcpText = "", dhcpTip = "";
        /// <summary>В узком окне сначала укорачивается "Кто раздаёт адреса" (полный текст - в подсказке), а сообщение слева остаётся целым. Не хватило и этого - сообщение целиком тоже в подсказке.</summary>
        void FitFoot()
        {
            if (foot == null || foot.IsDisposed) return; int edge = (int)(10 * k), grip = foot.SizingGrip ? foot.SizeGripBounds.Width : 0;
            Func<string, Font, int> wide = (t, font) => TextRenderer.MeasureText(t, font, Size.Empty, TextFormatFlags.NoPrefix).Width + edge;
            int need = wide(lbStatus.Text, lbStatus.Font), room = foot.ClientSize.Width - grip - wide(lbCount.Text, lbCount.Font), give = Math.Max(room - need, (int)(110 * k)); string s = dhcpText;
            if (wide(s, lbDhcp.Font) > give) { int a = 0, b = s.Length; while (a < b) { int m = (a + b + 1) / 2; if (wide(s.Substring(0, m).TrimEnd() + "...", lbDhcp.Font) <= give) a = m; else b = m - 1; } s = s.Substring(0, a).TrimEnd() + "..."; }
            if (lbDhcp.Text != s) lbDhcp.Text = s; lbDhcp.ToolTipText = s == dhcpText ? dhcpTip : Theme.Fold(dhcpText) + "\n\n" + dhcpTip;
            string tip = need > room - wide(s, lbDhcp.Font) ? Theme.Fold(lbStatus.Text) : ""; if (lbStatus.ToolTipText != tip) lbStatus.ToolTipText = tip;
        }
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
            Kind.VmNameOf = VmHere.Name;      // 1.39: названия ВМ этого ПК
            Text = App.Title;
            Font = Theme.Base;
            AutoScaleMode = AutoScaleMode.Dpi;
            using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;
            Icon = Mark.Icon;
            MinimumSize = new Size((int)(640 * k), (int)(220 * k));      // по высоте - меню, вкладки и пара строк: у кого три устройства, тому лишнее не нужно
            Size room = Screen.PrimaryScreen.WorkingArea.Size;      // первый запуск на небольшом экране: окно целиком
            Size = new Size(Math.Min((int)(1360 * k), room.Width * 94 / 100), Math.Min((int)(620 * k), room.Height * 94 / 100));      // с полями: края окна не упираются в край экрана
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            BuildBars();
            BuildList();
            SetupWatch();
            SetupUpdate(); SetupOffer();

            timer.Tick += delegate { Tick(); };
            lampBlink.Tick += delegate { LampTick(); };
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

        Font menuBold;      // один на всё время работы: меню строки собирается заново при каждом открытии
        /// <summary>Главное для этой строки, жирным (Тим 28.12: "Узнать модель по Bluetooth")</summary>
        ToolStripMenuItem Bold(ToolStripMenuItem i) { if (menuBold == null) menuBold = new Font(i.Font, FontStyle.Bold); i.Font = menuBold; return i; }

        ToolStripButton range;
        Action fitToolbar, rangeChanged;
        bool narrowToolbar;
        ToolStrip Toolbar(int edge)
        {
            return new ToolStrip { Name = "mainToolbar", RenderMode = ToolStripRenderMode.System, GripStyle = ToolStripGripStyle.Hidden,
                Padding = new Padding(edge - (int)(3 * k), 2, 4, 2), CanOverflow = false };
        }

        void EditRange()
        {
            using (var f = new Form { Text = "Диапазон адресов...", FormBorderStyle = FormBorderStyle.FixedDialog,
                Font = Font, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, StartPosition = FormStartPosition.CenterParent,
                ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false })
            {
                var panel = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding((int)(10 * k)) };
                var a = new TextBox { Text = tbFrom.Text, Width = (int)(155 * k) };
                var b = new TextBox { Text = tbTo.Text, Width = a.Width };
                var auto = new Button { Text = "Авто", AutoSize = true };
                var apply = new Button { Text = "Применить", AutoSize = true };
                var more = new Button { Text = Routes.Title, DialogResult = DialogResult.Retry, AutoSize = true };
                panel.Controls.Add(new Label { Text = "От:", AutoSize = true }); panel.Controls.Add(a);
                panel.Controls.Add(new Label { Text = "До:", AutoSize = true }); panel.Controls.Add(b);
                panel.Controls.Add(auto); panel.Controls.Add(apply); panel.Controls.Add(more); panel.SetColumnSpan(more, 2);
                f.Controls.Add(panel); f.AcceptButton = apply;
                auto.Click += delegate {
                    string[] bounds = ViewLayout.Range(cbNet.SelectedItem as Adapter);
                    a.Text = bounds[0]; b.Text = bounds[1];
                };
                apply.Click += delegate {
                    uint x, y;
                    string error = ViewLayout.Validate(a.Text, b.Text, out x, out y);
                    if (error != "") { Theme.Say(f, error, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    tbFrom.Text = Net.ToText(x); tbTo.Text = Net.ToText(y); f.DialogResult = DialogResult.OK;
                };
                Theme.Apply(f);
                if (range.Available)
                {
                    f.StartPosition = FormStartPosition.Manual;
                    Point p = range.Owner.PointToScreen(new Point(range.Bounds.Left, range.Bounds.Bottom));
                    Rectangle area = Screen.FromPoint(p).WorkingArea;
                    f.Location = new Point(Math.Max(area.Left, Math.Min(p.X, area.Right - f.Width)),
                        Math.Max(area.Top, Math.Min(p.Y, area.Bottom - f.Height)));
                }
                if (f.ShowDialog(this) == DialogResult.Retry) ChooseSubnets();
            }
        }

        void BuildBars()
        {
            foreach (ToolStripControlHost c in new ToolStripControlHost[] { tbFrom, tbTo, cbNet, tbFilter }) c.Width = (int)(c.Width * k);
            DrawGlyphs(); Lamp(); Relight(); SyncNear();

            var ms = new MenuStrip { RenderMode = ToolStripRenderMode.System };
            var file = new ToolStripMenuItem("&Файл");
            file.DropDownItems.Add(Item("Экспорт в CSV или HTML...", delegate { DoExport(); }, "Ctrl+S"));
            file.DropDownItems.Add(Item(NetworkReport.Title, delegate { SavePdf(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("Загрузить имена из файла...", delegate { ImportNames(); }));
            file.DropDownItems.Add(Item("Сохранить список с именами в файл...", delegate { SaveCopy(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("Выход", delegate { Close(); }));
            var scan = new ToolStripMenuItem("&Сканирование");
            scan.DropDownItems.Add(Item("Сканировать диапазон", delegate { if (scanner == null) StartScan(); }, "F5"));
            scan.DropDownItems.Add(Item("Диапазон адресов...", delegate { EditRange(); }));
            scan.DropDownItems.Add(Item("Авто", delegate { FindNet(true); }));
            scan.DropDownItems.Add(Item(Routes.Title, delegate { ChooseSubnets(); }));
            scan.DropDownItems.Add(Item("Остановить", delegate { StopScan(); }, "Esc"));
            scan.DropDownItems.Add(new ToolStripSeparator());
            scan.DropDownItems.Add(Item("Показать запомненные устройства, которых нет в таблице", delegate { ShowMemory(); }));
            scan.DropDownItems.Add(new ToolStripSeparator());
            listenItem.Click += delegate { set.Listen = !set.Listen; Listen(); };
            var pace = new ToolStripMenuItem(Pace.After) { Name = "paceAfter", ToolTipText = Lang.T(Pace.About) }; pace.Click += delegate { set.PaceAfter = !set.PaceAfter; SaveSettings(); }; scan.DropDownOpening += delegate { pace.Checked = set.PaceAfter; };
            var chime = new ToolStripMenuItem("Звук, когда сканирование закончено") { Name = "chime" }; chime.Click += delegate { set.Chime = !set.Chime; SaveSettings(); if (set.Chime) Chime(); }; scan.DropDownOpening += delegate { chime.Checked = set.Chime; };
            scan.DropDownItems.Add(chime); scan.DropDownItems.Add(pace); scan.DropDownItems.Add(watchItem); scan.DropDownItems.Add(listenItem);
            scan.DropDownItems.Add(Item("Настройки...", delegate { EditSettings(); }));
            AddMcp(scan);
            deviceMenu.DropDownOpening += delegate { FillDeviceMenu(deviceMenu.DropDownItems); };
            deviceMenu.DropDownItems.Add("-");
            var look = new ToolStripMenuItem("&Вид"); Theme.Glow = set.Glow;
            var glow = new ToolStripMenuItem("Яркость огоньков"); GlowItems(glow.DropDownItems); glow.DropDownOpening += delegate { for (int i = 0; i < GlowNames.Length; i++) ((ToolStripMenuItem)glow.DropDownItems[i]).Checked = set.Glow == i; };
            var cols = new ToolStripMenuItem("Столбцы"); cols.DropDownItems.Add("-"); cols.DropDownOpening += delegate { FillColumns(cols.DropDownItems); };
            ToolStripMenuItem light = Item("Светлая схема", delegate { SetTheme(false, Theme.Parse(set.DarkColor)); SaveSettings(); }), dark = Item("Тёмная схема", delegate { SetTheme(true, Theme.Parse(set.DarkColor)); SaveSettings(); });
            var tallItem = new ToolStripMenuItem("Высота окна по списку") { Name = "fitRows", ToolTipText = Lang.T("Окно само становится ниже или выше, чтобы под таблицей оставалась одна пустая строка. Потянете за край окна - высота останется вашей, а галочка снимется") };
            tallItem.Click += delegate { set.FitRows = !set.FitRows; snapped = false; SaveSettings(); FitHeight(); }; look.DropDownOpening += delegate { tallItem.Checked = set.FitRows; };
            look.DropDownOpening += delegate { light.Checked = !set.Dark; dark.Checked = set.Dark; };
            var byMark = Item("Фильтр по метке", null);
            foreach (DeviceMark? mark in Inventory.MarkOptions())
            {
                var choice = Item(Inventory.MarkLabel(mark), delegate { markFilter = mark; Rebuild(); });
                byMark.DropDownItems.Add(choice);
                byMark.DropDownOpening += delegate { choice.Checked = markFilter == mark; };
            }
            var compact = Item("Компактный", delegate { SelectView(true, false); });
            var detailed = Item("Подробный", delegate { SelectView(false, false); });
            look.DropDownOpening += delegate { compact.Checked = set.Compact; detailed.Checked = !set.Compact; };
            look.DropDownItems.AddRange(new ToolStripItem[] { compact, detailed, byMark, new ToolStripSeparator(), cols,
                Item("Вернуть исходный вид", delegate { SelectView(set.Compact, true); }), tallItem,
                new ToolStripSeparator(), light, dark, Item("Цвет фона...", delegate { PickColor(); }), glow, new ToolStripSeparator(), LangMenu() });

            var tools = new ToolStripMenuItem("Инструменты");
            tools.DropDownItems.Add(Item(ImportantWatch.Title, delegate { ShowWatch(); })); tools.DropDownItems.Add(Item(PhotoTitle, delegate { ShowPhotos(); }));
            var folders = Item("Показать папки", delegate { ToggleFolders(); });
            tools.DropDownOpening += delegate { folders.Enabled = btShares.Enabled; folders.Text = btShares.Text; };
            tools.DropDownItems.AddRange(new ToolStripItem[] {
                Item(Why.Title, delegate { ShowWhy(); }, "Ctrl+I"),
                Item("Советы по сети...", delegate { ShowTips(); }, "Ctrl+T"),
                Item("Проверка безопасности...", delegate { CheckSecurity(); }),
                Item(Igd.Title, delegate { CheckUpnp(); }),
                new ToolStripSeparator(), Item(IpPlan.Title, delegate { ShowIpPlan(); }),
                Item(LocalUI.Title, delegate { ShowLocal(); }), new ToolStripSeparator(),
                Item("Карта сети...", delegate { ShowMap(); }, "Ctrl+M"),
                Item("Порты свича...", delegate { ShowMap(true); }),
                Item("Сравнить снимки сети", delegate { CompareScans(); }, "Ctrl+D"),
                Item(Baseline.Title, delegate { CompareBaseline(); }), Item(RegisterDesk.Title, delegate { ShowRegister(); }), new ToolStripSeparator(),
                btPace, folders, Item("Разбудить по MAC...", delegate { WakeByMac(); }) });
            var help = new ToolStripMenuItem("С&правка");
            var know = new ToolStripMenuItem("Полезно знать");
            know.DropDownItems.Add(Item("Что включено в каждый порт свича...", delegate { Teach("ports"); })); know.DropDownItems.Add(Item("Как проверить кабель, не доставая его из стены...", delegate { Teach("cable"); }));
            help.DropDownItems.Add(know);
            var hintItem = new ToolStripMenuItem("Показывать подсказки") { ToolTipText = Lang.T("Снята - программа сама ничего не показывает, или часть подсказок отключена. Щелчок возвращает все") };
            hintItem.Click += delegate { if (Tips.Full) { Tips.Quiet = true; lbStatus.Text = "Подсказки отключены"; } else { Tips.Restore(); lbStatus.Text = "Все подсказки снова включены"; } HintsChanged(); };
            help.DropDownOpening += delegate { hintItem.Checked = Tips.Full; }; help.DropDownItems.Add(hintItem);
            help.DropDownItems.Add(Item("Определить устройство по MAC...", delegate { LookupMac(""); }));
            help.DropDownItems.Add(Item("Обновить базу производителей (MAC)", delegate { UpdateOui(); }));
            var participate = Item("Обращаться к серверу общей базы", delegate
            {
                set.Participate(!BaseOn);
                SaveSettings(); SyncNear(); Near.Forget(); DropUnsent();
                peopleLater = peopleAsked = false;
                Fresh(true);
            });
            participate.ToolTipText = Lang.T("Без этой галочки сканер не обращается к серверу общей базы: ни вопросов, ни ответов.");
            help.DropDownItems.Add(participate);
            var getBase = Item("Спросить общую базу сейчас", delegate { AskBase(); }); help.DropDownItems.Add(getBase);
            var helpBase = new ToolStripMenuItem("Подключить общую базу KDG") { Name = "vote", ToolTipText = Lang.T("Сканер спросит сервер KDG об устройствах, которых нет во встроенных списках. Сначала покажем, что уходит.") };
            Action leave = () => { set.Refuse(); SaveSettings(); SyncNear(); Near.Forget(); DropUnsent(); Rebuild(); Fresh(true); }; var stop = Item("Больше не отправлять мои ответы", delegate { leave(); });      // только прежнему участнику (до 1.42), который общую базу не подключил
            helpBase.Click += delegate { if (Asks) leave(); else AskVote(); }; var again = Item(Outbox.Menu, delegate { Out.Again(); }); help.DropDownOpening += delegate { again.Visible = Out.Count > 0; again.Enabled = !Sending; participate.Checked = BaseOn; helpBase.Checked = Asks; stop.Visible = !Asks && Helps; helpBase.Enabled = getBase.Enabled = BaseOn; }; help.DropDownItems.Add(helpBase); help.DropDownItems.Add(stop); help.DropDownItems.Add(again);
            help.DropDownItems.Add(Item("Сайт KDG Gold (kdggold.com)", delegate { Start(App.Home, ""); }));
            help.DropDownItems.Add(Item(TitleBar.FlagTip, delegate { AboutUs(); }));      // то же, что флажок в заголовке: для тех, кто работает с клавиатуры
            if (!Setup.Here) help.DropDownItems.Add(Item("Установить на этот компьютер...", delegate { InstallHere(); }));
            if (App.Feedback != "") help.DropDownItems.Add(Item("Сообщить об ошибке или пожелании...", delegate { using (var w = new FeedbackForm(Font, Icon, k, null)) w.ShowDialog(this); }));
            if (App.Feedback != "")
            {
                var auto = new ToolStripMenuItem("Отправлять отчёты о сбоях автоматически") { Name = "crashAuto", ToolTipText = Lang.T("При сбое программа сама отправит описание ошибки и сведения о компьютере, без окна. Без имён устройств, адресов и вашего текста") };
                auto.Click += delegate { set.CrashAuto = Feedback.Auto = !set.CrashAuto; SaveSettings(); }; help.DropDownOpening += delegate { auto.Checked = set.CrashAuto; };
                help.DropDownItems.Add(auto);
            }
            help.DropDownItems.Add(Item("Проверить обновления", delegate { CheckUpdates(); }));
            help.DropDownItems.Add(Item("О программе", delegate { About(); }));
            // Справа ссылка на сайт; флаг - в заголовке окна (Frame.cs)
            var home = new ToolStripMenuItem("kdggold.com") { Name = "home", Alignment = ToolStripItemAlignment.Right, AutoToolTip = false,
                ToolTipText = Lang.T("KDG Gold, Кипр. Открыть сайт"), AccessibleName = "Сайт KDG Gold, Кипр" };
            home.Font = new Font(ms.Font, FontStyle.Underline);
            home.Click += delegate { Start(App.Home, ""); };
            lamp = new ToolStripMenuItem("База") { Name = "lamp", Alignment = ToolStripItemAlignment.Right, AutoToolTip = false, ImageScaling = ToolStripItemImageScaling.None, AccessibleName = "Общая база устройств" };
            lamp.Click += delegate { AskBase(); };
            lights = new Blinker(k) { Name = "lights", AutoToolTip = false, ToolTipText = Lang.T(LightsTip), AccessibleRole = AccessibleRole.Graphic, AccessibleName = "Работа сканера" };
            // От значка компьютера до конца самого длинного IP: плюсик папок остаётся левее. Строка "Сеть" начинается от той же линии
            int edge = (int)(18 * k); lights.Margin = new Padding(edge - ms.Padding.Left, 0, (int)(6 * k), 0);
            ms.Layout += delegate { FitLights(ms); };
            lights.MouseDown += delegate { var m = new ContextMenuStrip(); GlowItems(m.Items); m.Closed += delegate { BeginInvoke((Action)m.Dispose); }; Theme.Apply(m); m.Show(ms, new Point(lights.Bounds.Left, ms.Height)); };
            ms.ShowItemToolTips = true;
            ms.Items.AddRange(new ToolStripItem[] { lights, file, scan, deviceMenu, tools, look, help, lamp, home });      // огоньки над столбцом IP: при сканировании смотрят туда; у прижатых вправо первый стоит правее

            var ts = Toolbar(edge);
            var pairRow = Toolbar(edge);
            var second = Toolbar(edge);
            pairRow.Visible = false;
            var network = new ToolStripLabel("Сеть:");
            var begin = new ToolStripLabel("От:");
            var end = new ToolStripLabel("До:");
            range = new ToolStripButton();
            var why = new ToolStripButton(Why.Title, null, delegate { ShowWhy(); }) { Name = "diagnose" };
            btScan.Name = "startStop";
            foreach (var button in new[] { range, why, btScan, btShares, btMap, btTips, btDiff })
                button.Padding = new Padding((int)(4 * k), (int)(2 * k), (int)(4 * k), (int)(2 * k));
            var subnets = new ToolStripButton(Routes.Title, null, delegate { ChooseSubnets(); });
            var autoBelow = new ToolStripButton("Авто", null, delegate { FindNet(true); });
            var online = new ToolStripControlHost(btOnline) { Margin = new Padding(8, 0, 2, 0), Alignment = ToolStripItemAlignment.Right };
            var filter = new ToolStripLabel("Фильтр:") { Alignment = ToolStripItemAlignment.Right };
            tbFilter.Alignment = ToolStripItemAlignment.Right;
            ts.Items.AddRange(new ToolStripItem[] { network, cbNet, range, btAuto, begin, tbFrom, end, tbTo, btScan, why });
            second.Items.AddRange(new ToolStripItem[] { subnets, autoBelow, btShares, btMap, btTips, btDiff, online, tbFilter, filter });
            btScan.Click += delegate { if (scanner == null) StartScan(); else StopScan(); };
            btAuto.Click += delegate { FindNet(true); };
            range.Click += delegate { EditRange(); };
            Action updateRange = delegate {
                string a = tbFrom.Text, b = tbTo.Text;
                range.Text = Lang.T(a + "-" + b == autoRange || a + b == "" ? "Диапазон ▼" : "Диапазон: свой ▼");
                range.ToolTipText = a + " - " + b;
            };
            rangeChanged = updateRange;
            tbFrom.TextChanged += delegate { updateRange(); };
            tbTo.TextChanged += delegate { updateRange(); };
            updateRange();
            bool busy = false;
            fitToolbar = delegate {
                if (busy || ClientSize.Width < 1) return;
                busy = true;
                try
                {
                    bool small = set.Compact;
                    Func<ToolStripItem, double> w = i => ((i.AutoSize ? i.GetPreferredSize(Size.Empty).Width : i.Width) + i.Margin.Horizontal) / k;
                    double group = w(btScan) + w(why);
                    var fit = new ToolbarFit(small, (ClientSize.Width - ts.Padding.Horizontal) / k - 12,
                        w(network) + group + (small ? w(range) : w(begin) + w(end) + w(tbFrom) + w(tbTo)),
                        w(btTips) + w(online) + w(filter), w(btShares), w(btAuto), w(subnets), w(btDiff), w(btMap), group);
                    narrowToolbar = fit.Narrow;
                    FitLights(ms);
                    range.Available = small;
                    begin.Available = end.Available = tbFrom.Available = tbTo.Available = !small;
                    btShares.Available = fit.Folders; subnets.Available = fit.Subnets;
                    btAuto.Available = fit.AutoTop; autoBelow.Available = fit.AutoBelow;
                    btDiff.Available = fit.Compare; btMap.Available = fit.Map;
                    cbNet.Width = (int)(fit.Network * k); tbFilter.Width = (int)(fit.Filter * k);
                    ToolStrip dest = fit.Wrap ? pairRow : ts;
                    if (btScan.Owner != dest) { dest.Items.Add(btScan); dest.Items.Add(why); }
                    pairRow.Visible = fit.Wrap;
                }
                finally { busy = false; }
            };
            EventHandler fitNow = delegate { fitToolbar(); };
            Resize += fitNow; Shown += fitNow;
            foreach (var b in new[] { btDiff, btTips, btShares, btScan, range }) b.TextChanged += fitNow;
            btPace.Click += delegate { if (pacing) { paceRun++; Pacing(false); lbStatus.Text = "Проверка ping остановлена"; } else MeasureSpeed(); };
            btMap.Click += delegate { ShowMap(); }; btTips.Click += delegate { ShowTips(); }; btDiff.Click += delegate { CompareScans(); };
            btShares.Click += delegate { ToggleFolders(); };
            cbNet.SelectedIndexChanged += delegate { UseAdapter(cbNet.SelectedItem as Adapter); LeaveSwitches(cbNet.SelectedItem as Adapter); ShowDhcp(); cbNet.ToolTipText = cbNet.SelectedItem == null ? "" : Theme.Fold(cbNet.SelectedItem.ToString()); };      // в узком поле адрес обрезан, подсказка показывает целиком
            tbFilter.TextChanged += delegate { Rebuild(); };
            btOnline.CheckedChanged += delegate { set.OnlyOnline = btOnline.Checked; Rebuild(); };

            var ss = new StatusStrip();
            lbCount.Font = new Font(Font, FontStyle.Bold);
            ss.ShowItemToolTips = true; ss.Items.Add(lbCount); ss.Items.Add(lbStatus); ss.Items.Add(lbDhcp); foot = ss; ShowDhcp(); EventHandler refoot = delegate { FitFoot(); }; ss.SizeChanged += refoot; lbStatus.TextChanged += refoot; lbCount.TextChanged += refoot; Shown += refoot;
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
            shotPane = new ComparePane(k, new Baseline(() => cbNet.SelectedItem as Adapter, CurrentShot), m => { Device d = memory.FirstOrDefault(x => x.Mac == m && x.CustomName != ""); return d == null ? "" : d.CustomName; }, delegate { set.Shots = Shot.Keep; SaveSettings(); }) { Dock = DockStyle.Fill, Visible = false }; Controls.Add(shotPane);
            card = new CardPane(Font, k); cardSplit = new Splitter { Dock = DockStyle.Bottom, Height = (int)(5 * k), MinExtra = (int)(120 * k), MinSize = (int)(130 * k), Visible = false, BackColor = SystemColors.MenuBar }; cardSplit.SplitterMoved += delegate { FitHeight(); };
            card.Star.Click += delegate { if (card.Key is Device) ToggleImportant(new List<Device> { (Device)card.Key }); };
            card.Mark.SelectionChangeCommitted += delegate
            {
                if (card.Key is Device) SetMark(new[] { (Device)card.Key }, (DeviceMark)card.Mark.SelectedIndex);
            };
            card.EditInventory.Click += delegate
            {
                Device d = card.Key as Device;
                if (d == null) return;
                var values = AskAbout(this, "Инвентарь", Inventory.Prompts(), Inventory.Form(d), Inventory.Check, "", new[] { d });
                if (values == null) return;
                Inventory.Apply(memory, d, values);
                SaveList(); Rebuild();
            };
            card.Closed += delegate { cardShut = true; HideCard(); };
            deviceLinks = new Links(list, (i, link) => { if (i < rows.Count && rows[i].Share == null) OpenCard(rows[i].D, link); }, p => PlusAt(p) != null || MarkAt(p) != null || SpeedAt(p) != null);
            netLinks = new Links(netList, (i, link) => OpenCard(netList.Items[i].Tag, link)); blueLinks = new Links(blue, (i, link) => OpenCard(blue.Items[i].Tag, link)); plugLinks = new Links(plugs, (i, link) => OpenCard(plugs.Items[i].Tag, link));
            foreach (ListView v in new[] { list, netList, blue, plugs }) { ListView q = v; q.SelectedIndexChanged += delegate { FollowCard(q); }; }
            strips = new Control[] { cardSplit, card, tabNote, netSplit, netPanel, airPanel, barRow, tabs, warnRow, offRow, updRow, second, pairRow, ts, ms, ss }; Controls.AddRange(strips);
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

        int[] InitialWidths()
        {
            string[] w = set.ViewColumns.Split(',');
            var sizes = new int[ColNames.Length];
            var compact = ViewLayout.CompactDefaults(true, true);
            Array.Clear(pinned, 0, pinned.Length);
            float wide = 1;
            // Шрифт берём из Windows, он бывает жирным или крупным: под него расширяем столбцы, а IP, MAC и время видны целиком всегда
            using (var usual = new Font(Font, FontStyle.Regular)) wide = Math.Max(1f, TextRenderer.MeasureText(ColNames[10] + ColNames[4], Font).Width / (float)TextRenderer.MeasureText(ColNames[10] + ColNames[4], usual).Width);
            var whole = new Dictionary<int, string> { { 5, Lang.T("нет пинга") }, { 0, "192.168.100.200" }, { 3, "DD-DD-DD-DD-DD-DD" }, { 9, Dates.Full(new DateTime(2026, 12, 28, 22, 48, 58)) }, { 13, Lang.T("от 1 Гбит/с") } };
            for (int i = 0; i < ColNames.Length; i++)
            {
                int x;
                if (i < w.Length && ViewLayout.TryWidth(w[i], 10, out x)) { pinned[i] = true; sizes[i] = x; continue; }
                x = (int)((set.Compact && compact[i] > 0 ? compact[i] : ColWidths[i]) * k * wide);
                if (whole.ContainsKey(i)) x = Math.Max(x, TextRenderer.MeasureText(whole[i], Font).Width + (int)((i == 0 ? 47 : i == 13 ? 20 : 8) * k));
                using (var b = new Font(Font, FontStyle.Bold)) x = Math.Max(x, TextRenderer.MeasureText(Lang.T(ColNames[i]), b).Width + (int)(8 * k) + (i == 13 ? DarkList.ButtonRoom(Font) : 0));      // заголовок виден целиком, у скорости и кнопка замера
                sizes[i] = x;
            }
            return sizes;
        }

        void BuildList()
        {
            widths = InitialWidths();
            for (int i = 0; i < ColNames.Length; i++) list.Columns.Add(ColNames[i], widths[i]);
            ArrangeColumns();
            SetupColumns();
            TabColor.Keep = delegate { set.TabColors = TabColor.Text; SaveSettings(); }; tabs.Paints(0, 1, 2, 3, 4, 6);
            DarkList.Switch(list, 3, () => Macs.Colon, FlipMac, "Вид MAC: через тире или через двоеточие. Так он показывается и копируется");
            DarkList.Button(list, 13, () => pacing, () => paced && devices.Any(d => d.Path != ""), () => btPace.Enabled, () => btPace.PerformClick(), Pace.About);
            btPace.EnabledChanged += delegate { DarkList.Redraw(list); };
            list.SmallImageList = BuildImages(); list.Spot = 13; list.Draw = SpeedLamp;
            list.RetrieveVirtualItem += (s, e) => { e.Item = list.Once(e.ItemIndex, DisplayItem); };
            list.ColumnClick += (s, e) =>
            {
                if (sortCol == e.Column) sortDesc = !sortDesc; else { sortCol = e.Column; sortDesc = false; }
                Rebuild();
            };
            list.MouseDown += (s, e) => ToggleByClick(e);
            list.MouseUp += (s, e) => AskByClick(e);
            list.DoubleClick += delegate { if (PlusAt(list.PointToClient(Cursor.Position)) == null && SpeedAt(list.PointToClient(Cursor.Position)) == null) OpenDefault(); };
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
            DrawGlyphs(); Lamp(); Relight(); fitToolbar();
            if (warnRow.Visible) ShowWarning();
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

        // Храним только востребованные сочетания вида, состояния, папок и огонька.
        readonly Dictionary<int, int> rowIcons = new Dictionary<int, int>();

        int RowIcon(Device d)
        {
            DeviceShape shape = DeviceArt.Shape(d);
            int state = d.Online ? 0 : d.Checked ? 1 : 2;
            int extra = d.NeedLogin ? 3 : d.CanRead ? 1 : d.Shares.Count == 0 ? 0 : d.Expanded ? 2 : 1;
            int lamp = LookOf(d);
            bool line = lamp >= 0 && Pulse.Of(d.Ip) >= 8;
            int id = (((int)shape * 3 + state) * 4 + extra) * (2 * Blinker.Looks + 1)
                + lamp + 1 + (line ? Blinker.Looks : 0);
            int index;
            if (rowIcons.TryGetValue(id, out index)) return index;
            ImageList images = list.SmallImageList;
            using (var icon = new Bitmap(images.ImageSize.Width, images.ImageSize.Height))
            {
                using (Graphics g = Graphics.FromImage(icon))
                {
                    if (extra == 1 || extra == 2)
                    {
                        g.ScaleTransform(k, k);
                        g.FillRectangle(Brushes.White, 1, 3, 9, 9);
                        g.DrawRectangle(Pens.Gray, 1, 3, 8, 8);
                        g.DrawLine(Pens.Black, 3, 7, 7, 7);
                        if (extra == 1) g.DrawLine(Pens.Black, 5, 5, 5, 9);
                        g.ResetTransform();
                    }
                    DrawDevice(g, shape, state, k);
                    if (lamp >= 0) Blinker.InRow(g, 35.5f * k, 8 * k, line, k, lamp);
                }
                index = images.Images.Count;
                if (extra == 3)
                {
                    using (Bitmap key = WindowsLock())
                    using (Bitmap locked = WithLock(icon, key)) images.Images.Add(locked);
                }
                else images.Images.Add(icon);
            }
            rowIcons[id] = index;
            return index;
        }

        static void DrawDevice(Graphics g, DeviceShape shape, int state, float scale)
        {
            Color rim = state != 0 ? Theme.Muted : Theme.Dark ? Color.FromArgb(175, 206, 232) : Color.FromArgb(50, 86, 125);
            using (var edge = new SolidBrush(rim))
            using (var face = new SolidBrush(state == 0 ? Color.FromArgb(55, 162, 241) : state == 1 ? Theme.Back : Color.FromArgb(160, 160, 160)))
            using (var light = new SolidBrush(state == 0 ? Color.FromArgb(184, 231, 255) : face.Color))
            using (var shade = new SolidBrush(state == 0 ? Color.FromArgb(23, 58, 97) : rim))
            {
                Func<int, int> px = v => (int)Math.Round(v * scale);
                DeviceArt.Draw(shape, (paint, x, y, w, h) =>
                    g.FillRectangle(paint == 0 ? edge : paint == 1 ? face : paint == 2 ? light : shade,
                        Rectangle.FromLTRB(px(14 + x), px(y), px(14 + x + w), px(y + h))));
            }
        }

        /// <summary>Тот же огонёк в столбце "Скорость", перед числом (Тим 20.12.2026).</summary>
        void SpeedLamp(Graphics g, int row, Rectangle r)
        {
            if (row < 0 || row >= rows.Count || rows[row].Share != null || !rows[row].D.Online) return;
            Device d = rows[row].D;
            if (SpeedWhy.ReplyOnly(d)) return;
            int look = LookOf(d);
            if (look < 0 || !tinted || r.Width < 16 * k) return;
            GraphicsState was = g.Save(); Blinker.InRow(g, r.Left + 9 * k, r.Top + (r.Height - 1) / 2f, Pulse.Of(d.Ip) >= 8, k, look); g.Restore(was);
        }
        string room; Font roomFont;      // место под огонёк перед числом
        string Room { get { if (roomFont != list.Font) { roomFont = list.Font; TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix; int w = Math.Max(1, TextRenderer.MeasureText("0 0", roomFont, Size.Empty, f).Width - TextRenderer.MeasureText("00", roomFont, Size.Empty, f).Width); room = new string(' ', (int)Math.Ceiling(11 * k / w)); } return room; } }
        /// <summary>Вид огонька устройства (Blinker.InRow); -1 - огонька нет.</summary>
        int LookOf(Device d)
        {
            if (set.Glow == 3) return -1;
            if (!d.Online) return d.Checked ? 0 : -1;
            if (Pulse.Of(d.Ip) < 0) return -1;
            int s = StepOf(d), look = !tinted ? 4 : s >= 0 ? s + 2 : 1;      // 4 - зелёный: просто найдено, как наверху
            if ((scanner != null || pacing) && Pulse.Later(d.Ip)) look = 0;
            else if ((scanner != null || pacing) && Pulse.Waits(d.Ip)) look = (pacing ? Environment.TickCount / 100 & 1 : Environment.TickCount / 350 + d.Ip & 1) == 0 ? Math.Max(1, look) : 0;      // опознаётся или измеряется - мигает, как наверху
            return look;
        }
        ImageList BuildImages()
        {
            var il = new ImageList { ImageSize = new Size((int)(41 * k), (int)(16 * k)), ColorDepth = ColorDepth.Depth32Bit };
            rowIcons.Clear();
            // При созданном дескрипторе Images.Add копирует пиксели сразу.
            IntPtr handle = il.Handle;
            using (var folder = new Bitmap(il.ImageSize.Width, il.ImageSize.Height))
            {
                using (Graphics g = Graphics.FromImage(folder))
                {
                    g.ScaleTransform(k, k);
                    g.FillRectangle(Brushes.Goldenrod, 14, 2, 6, 3);
                    g.FillRectangle(Brushes.Gold, 14, 4, 14, 9);
                    g.DrawRectangle(Pens.Goldenrod, 14, 4, 14, 9);
                }
                il.Images.Add(folder);
                using (Bitmap key = WindowsLock())
                using (Bitmap locked = WithLock(folder, key)) il.Images.Add(locked);
            }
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
                Rectangle all = SystemInformation.VirtualScreen; if (cx > all.Width) { cx = all.Width; x = all.X; } if (cy > all.Height) { cy = all.Height; y = all.Y; } cx = Math.Max(cx, MinimumSize.Width); cy = Math.Max(cy, MinimumSize.Height);      // экран стал меньше
                var r = new Rectangle(x, y, cx, cy);
                // размер прежний, место - середина того экрана, где окно закрыли, а если его уже нет - ближайшего (Тим 20.12.2026)
                { Rectangle a = Screen.FromRectangle(r).WorkingArea; r = Inside(r); Bounds = new Rectangle(a.X + (a.Width - r.Width) / 2, a.Y + (a.Height - r.Height) / 2, r.Width, r.Height); }
                if (w[4] == "1") WindowState = FormWindowState.Maximized;
            }
            if (set.Dark) SetTheme(true, Theme.Parse(set.DarkColor)); else Theme.Apply(this);
            btOnline.Checked = set.OnlyOnline;
            loaded = true; free = highWas = Height; Lamp();
            Listen(); Library.Warm(() => Ui(Lamp));
            plugTimer = new System.Windows.Forms.Timer { Interval = 700 }; plugTimer.Tick += delegate { if (plugBusy) return; plugTimer.Stop(); if (plugSeen) ShowPlugs(); };
            tbFrom.Text = set.LastFrom; tbTo.Text = set.LastTo;
            FindNet(false);
            // Сменили кабель, Wi-Fi или VPN: адреса меняются рывками, ждём, пока успокоится
            netTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            netTimer.Tick += delegate { netTimer.Stop(); FindNet(false); if (set.Listen && ears == null) Listen(); else { dhcpBy.Clear(); dhcpSaid = dhcpWhy = ""; ShowDhcp(); AskDhcp(); } };
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { LinkWatch.Look(); }); System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetChanged;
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
            exchange = new LocalUI(memory, Ui, LocalNotice, Rebuild, () => cbNet.SelectedItem as Adapter);
            card.Rename.Click += delegate { if (card.Key is Device) EditName(this, (Device)card.Key); };
            card.Take.Click += delegate { TakeLocal(); };
            exchange.Load();
            var mine = cbNet.SelectedItem as Adapter; if (mine != null) FitHeight(set.RowsOf(NetKey(mine)));      // сразу на столько строк, сколько нашлось в этой сети в прошлый раз; найдётся больше - окно вырастет (Тим 20.12.2026)
            SyncBase();
            if (set.Watch || set.WatchImportant) Watch();
            StartMcp();
            if (Elevated && ByChoice) lbStatus.Text = "Программа запущена от имени администратора. Для работы это не нужно, достаточно обычного запуска";
        }

        void OnStop()
        {
            StopMcp();
            if (waking != null) waking.Cancel();
            if (exchange != null) exchange.Dispose();
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetChanged; if (netTimer != null) netTimer.Dispose(); if (wifiTimer != null) wifiTimer.Dispose(); if (plugTimer != null) { plugTimer.Dispose(); plugTimer = null; } paceDue = false; if (paceWait != null) paceWait.Dispose();
            lampBlink.Stop();
            if (ears != null) ears.Stop();
            if (scanner != null) scanner.Stop();
            if (sweeper != null) sweeper.Stop();
            VmHere.Stop();
            important.Reset(); watchTimer.Stop(); DropTray();
            Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            set.Window = string.Join(",", new[] { r.X, r.Y, r.Width, r.Height, WindowState == FormWindowState.Maximized ? 1 : 0 });
            StoreWidths();
            set.LastFrom = tbFrom.Text; set.LastTo = tbTo.Text;
            try { set.Save(); } catch (Exception) { }
            if (dirty) SaveList();
        }

        void SaveList()
        {
            try { Store.SaveMain(memory); dirty = false; if (exchange != null) exchange.Publish(); }
            catch (Exception ex) { Warn("Список устройств не сохранён:\n" + Store.FileName + "\n\n" + ex.Message); }
            var known = new HashSet<Device>(memory); if (devices.RemoveAll(d => !known.Contains(d)) > 0) { whole = false; dropped = true; Rebuild(); }      // удалены в другой копии программы: иначе правка такой строки никуда бы не записалась
            Base.Own(memory);      // снимок своей базы и споры - по списку после слияния с файлом (Джон 196 C21, C24)
            if (Base.Stale) { Base.Stale = false; SyncBase(); }      // 1.39: слияние с файлом изменило модель или спор отвеченного - снимок своей базы обновить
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
            if (lastNet != "" && lastNet != a.Sign) OtherNet();
            else if (lastNet == "" && exchange != null) exchange.NetworkChanged();
            lastNet = Net.Chosen = a.Sign;      // неважно, сменилась сеть сама или её выбрал человек
            string[] bounds = ViewLayout.Range(a);
            tbFrom.Text = bounds[0]; tbTo.Text = bounds[1];
            autoRange = tbFrom.Text + "-" + tbTo.Text;
            rangeChanged();
            if (warned.Remove(Warnings.Offline)) RefreshWarnings();
        }

        static string Signs(IEnumerable<Adapter> l) { return string.Join("\n", l.Select(x => x.Sign).ToArray()); }
        void NetChanged(object s, EventArgs e) { LinkWatch.Look(); Ui(() => { netTimer.Stop(); netTimer.Start(); }); }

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
            if (ad.Count == 0) { if (lastNet != "") OtherNet(); lastNet = ""; Near.Reset(); routerNet = ""; RefreshWarnings(); lbStatus.Text = "Сеть не найдена: подключите кабель или Wi-Fi, адреса подставятся сами"; return; }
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
            ResetMcpScan(); switches = new List<Switch>(); SwitchPorts.Fill(devices, switches, cards);      // свичи были прежней сети, даже если адреса там такие же
            if (exchange != null) exchange.NetworkChanged();
            if (shotPane != null) shotPane.LeaveNetwork();
            era++; turn++; important.Reset(); Near.Reset(); plan = null; completed = null; scanNet = null; routerNet = "";      // прежний адаптер не наш: роутер проверим при следующем полном сканировании
            DropAir(); paceDue = false; if (pacing) lbStatus.Text = "Проверка ping остановлена"; paceRun++; Pacing(false); btPace.Enabled = false; if (sweeper != null) sweeper.Stop(); if (scanner != null) scanner.Stop(); clash = new Clash(); scannedOnce = false; if (set.Watch) watchNext = DateTime.Now.AddSeconds(3);      // замер шёл по адресам прежней сети
            foreach (Device d in devices.Union(memory)) { d.Online = d.Checked = d.Expanded = false; d.Check = null; d.DropShares(); }      // в другой сети под этими адресами чужие устройства
            whole = paced = false; Pulse.Start(true); tinted = false; Tint(); lights.Look(false);      // огоньки были об устройствах прежней сети
            warnings.Rules.Clear(); warned.Clear(); tipsNow = new List<Tip>(); warnRow.Visible = false; CountTips(null); Rebuild(); ShowOffer();      // предупреждения были о прежней сети
        }
        void DropAir() { airTurn++; air = null; airTime = DateTime.MinValue; airChosen = ""; airText.Text = ""; airAsk.Visible = airNet.Visible = netPanel.Visible = netSplit.Visible = false; NetCard(); if (tabs.Current == TabAir) CheckAir(); }
        volatile int airTurn; string lastAir;      // растёт со сменой Wi-Fi, в том числе когда выбрана сеть по кабелю
        void AirMoved(List<Adapter> ad) { string s = Net.AirSign(ad); if (lastAir != null && s != lastAir) { DropAir(); tipsNow = new List<Tip>(); CountTips(null); } lastAir = s; }
        volatile int turn;      // растёт только со сменой сети. Имени сети мало: можно уйти в другую и вернуться
        volatile int era; int scanEra;      // растёт с каждым сканированием и сменой сети: ответ, начатый раньше, уже не годится
        Shot completed;
        Shot CurrentShot()
        {
            if (completed == null || dropped || scanner != null || scanNet == null) return null;
            return new Shot(devices.Where(d => scanIps.Contains(d.Ip)), completed.From, completed.To,
                scanNet.Gateway, completed.Asked, completed.Scope) { Network = completed.Network };
        }

        void ShowRegister()
        {
            var net = cbNet.SelectedItem as Adapter; if (net == null) { Warn(Baseline.NoNet); return; }
            try
            {
                var desk = new RegisterDesk(net, () => dropped || scanner != null ? null : completed, () => memory, () => Recent().ToList(), () => { dirty = true; SaveList(); });      // не записалось - программа повторит сама, как и с другими правками
                using (var w = new RegisterForm(Font, Icon, k, desk, () => new Scanner(set) { Plan = plan }, NetGuard, (over, title, labels, values, check) => Ask(over, title, labels, values, check))) w.ShowDialog(this);
            }
            catch (Exception ex) { Warn(Lang.T("Ошибка") + "\n" + ex.Message); }
            Rebuild(); RefreshWarnings(); McpReadBaseline();
        }

        void ShowIpPlan()
        {
            var net = cbNet.SelectedItem as Adapter;
            if (net == null) { Warn(Baseline.NoNet); return; }
            try
            {
                bool ready = completed != null && !dropped && scanner == null && completed.Network == NetworkData.Id(net);
                var view = new IpPlan(net, devices.Union(memory),
                    ready ? scanIps.AsEnumerable() : Enumerable.Empty<uint>(), warned.Keys);
                using (var w = new IpPlanForm(Font, Icon, k, view)) w.ShowDialog(this);
            }
            catch (Exception ex) { Warn(Lang.T("Ошибка") + "\n" + ex.Message); }
        }

        Adapter scanNet;      // через какую сеть оно идёт: в списке за это время могут выбрать другую
        ScanPlan plan;
        HashSet<uint> scanIps = new HashSet<uint>();      // адреса, которые действительно проверяет полное сканирование

        // ---------- сканирование ----------
        /// <summary>Вся выбранная сеть без окон и смены вкладок: сканирование начинает слежение, а не человек.</summary>
        void ScanQuiet() { uint a, b; if (Net.Adapters().Count == 0) return; if (Net.TryParse(tbFrom.Text, out a) && Net.TryParse(tbTo.Text, out b) && b >= a && b - a <= 4095) ScanRange(a, b, true); }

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
        void ScanRange(uint a, uint b, bool quiet, List<Subnet> chosen = null)
        {
            if (scanner != null) return;
            quietRange = quiet || autoNext; autoNext = false;      // тихий скан и первый скан наблюдения запускает не человек (Джон 226 Р5)
            var ips = new List<uint>(); List<Adapter> mine = Net.Adapters(); var net = cbNet.SelectedItem as Adapter;
            if (net != null && net.Contains(a) && net.Contains(b)) mine = new List<Adapter> { net }; scanNet = net;      // у другой карты маска может быть иной, и служебные адреса тоже
            for (uint i = 0; i <= b - a; i++) if (!mine.Any(x => x.Service(a + i))) ips.Add(a + i);      // адрес сети и общий адрес: устройств там нет
            if (ips.Count == 0) { if (!quiet) Warn("Это служебный адрес сети, устройств на нём не бывает"); return; }
            if (scanFrom != ips[0] || scanTo != ips[ips.Count - 1]) scannedOnce = false;      // эти адреса целиком ещё не смотрели
            scanFrom = ips[0]; scanTo = ips[ips.Count - 1];
            plan = ScanPlan.ForRange(ips, net, Net.Adapters(), chosen, set);
            completed = null;
            if (warned.Remove(Warnings.Base)) { CountTips(null); ShowWarning(); }
            foreach (Device d in devices) d.ScanServices = null;
            scanIps = new HashSet<uint>(ips);
            foreach (Device d in devices.Where(x => scanIps.Contains(x.Ip))) plan.Mark(d, scanNet);      // снимки прежних версий (.1 - .254) остаются сравнимы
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
            return module && Setup.Seven ? "Bluetooth на этом компьютере выключен. Включить можно в Диспетчере устройств."
                : module ? "Bluetooth на этом компьютере выключен. Включить можно в Параметрах Windows (Устройства, Bluetooth) или в Диспетчере устройств."
                : "Модуль Bluetooth не обнаружен. Чтобы видеть устройства Bluetooth, нужен компьютер с ним или USB-адаптер Bluetooth.";
        }

        // Всё, что вставлено в USB этого компьютера. Обычно миллисекунды, но неисправный разветвитель может молчать долго, поэтому не в потоке окна
        List<UsbItem> lastPlugs = new List<UsbItem>(); bool plugBusy, plugSeen; System.Windows.Forms.Timer plugTimer;      // plugSeen: до сканирования или щелчка по вкладке числа на ярлычке нет, как и на остальных (Тим 29.12.2026)
        /// <summary>Вставили или вынули USB: число на ярлычке верно и без щелчка по вкладке (Тим 29.12.2026). Сообщения идут пачкой, поэтому ждём, пока стихнут.</summary>
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x219 && plugTimer != null) { plugTimer.Stop(); plugTimer.Start(); }      // WM_DEVICECHANGE
        }
        void ShowPlugs()
        {
            if (plugBusy) return; plugBusy = plugSeen = true;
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
            tabs.Count(TabPlug, err != "" ? -1 : l.Count);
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
            Scanner sc = Prepare(ips, range); if (sc == null) return;
            sc.Start(ips, range);
            if (range) AskDhcp();
        }
        /// <summary>Всё до запуска сканера: тесты проходят подготовку, обработчики и завершение без сети (Джон 229 Р2).</summary>
        internal Scanner Prepare(List<uint> ips, bool range)
        {
            VmHere.Refresh(() => Ui(() => { if (scanner == null) Rebuild(); }));      // 1.39: названия ВМ этого ПК, в фоне, без окон и прав; пришли после скана - перестроить список
            if (range) { ScanBlue(); ShowPlugs(); }
            if (scanner != null) return null;
            if (range) whole = dropped = false;
            middle = false; scanEra = ++era; if (!watchRun) Near.Open(); CheckRouter(scanNet, range); if (sweeper != null) sweeper.Stop(); late.Clear();
            paceRun++; Pacing(false); btPace.Enabled = false;      // замер скорости уступает место сканированию
            if (range) { paced = false; foreach (Device d in devices) { d.PathRate = 0; d.PaceFailed = false; } }
            if (!watchRun) { if (range) exchange.ClearScan(); else exchange.ClearScan(new HashSet<uint>(ips)); }
            rangeScan = range; seen.Clear(); nets = Net.Adapters();
            Kind.Refresh();
            if (range)
            {
                foreach (Device d in devices.Where(x => !scanIps.Contains(x.Ip))) d.Online = d.Checked = false;      // в памяти остаются, но в сети ли они, уже не знаем
                devices.RemoveAll(d => !scanIps.Contains(d.Ip));   // другой диапазон: прежняя сеть из таблицы уходит
                foreach (Device d in devices) d.IsNew = false;
                starting = true; try { Rebuild(); } finally { starting = false; }      // высоту окна уменьшит конец сканирования
            }
            var sc = new Scanner(set) { Plan = plan, Deep = deepNext }; deepNext = false;
            sc.Found += r => Ui(() => OnFound(sc, r));
            sc.Detailed += r => Ui(() => OnDetailed(sc, r));
            sc.Finished += stopped => Ui(() => OnFinished(sc, stopped));
            scanner = sc;
            btScan.Text = "Остановить"; btScan.Image = icoStop;
            bar.Value = 0; etaEnd = 0; lbLeft.Text = "0%"; barRow.Visible = true; scanTime.Restart(); timer.Start(); blink.Start(); ShowCount(); if (range) tinted = false; Tint();
            return sc;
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
            Device d = devices.FirstOrDefault(x => x.Ip == r.Ip && x.Mac == r.Mac)
                ?? devices.FirstOrDefault(x => x.Ip == r.Ip && x.Mac == "" && !Inventory.HasRecord(x)
                    && !memory.Any(y => y.Mac == r.Mac && Inventory.HasRecord(y)))
                // MAC не виден за роутером: там под тем же адресом может быть другое устройство. В своей сети это оно же
                ?? (r.Mac == "" && sc.Plan != null && sc.Plan.Route(r.Ip) != null
                    ? devices.Where(x => x.Remote && x.Ip == r.Ip && !Inventory.HasRecord(x)).OrderByDescending(x => x.LastSeen).FirstOrDefault() : null)
                ?? (r.Mac == "" && nets.Any(a => a.Contains(r.Ip)) ? devices.FirstOrDefault(x => x.Ip == r.Ip) : null);
            // Этот адрес с этим MAC уже записан: берём его запись, а не переселяем сюда другой адрес той же карты
            if (d == null && r.Mac != "" && !memory.Any(x => x.Ip == r.Ip && x.Mac == r.Mac))
            {
                // То же устройство с новым адресом. Если его прежний адрес тоже отвечает, это второй адрес той же карты.
                // Прежний адрес ещё проверяется - решим в конце сканирования (Moved). Тихий обход к этому времени уже закончен
                Device moved = devices.FirstOrDefault(x => x.Mac == r.Mac && !seen.Contains(x.Ip) && (Asked(x.Ip) ? watchRun : !x.Online));
                if (moved != null) { KdgNetScanner.Names.Move(moved, r.Ip); moved.DropShares(); d = moved; }
            }
            if (d == null)
            {
                // Из памяти берём только имя и комментарий, остальное сканирование определит заново.
                // По одному IP узнаём лишь там, где MAC не виден: в чужой сети под тем же адресом другое устройство.
                // Прежний адрес ещё проверяется - запись о нём не трогаем, он может ответить позже (Moved)
                d = memory.Where(x => !devices.Contains(x) && (r.Mac != "" ? x.Mac == r.Mac && (x.Ip == r.Ip || !seen.Contains(x.Ip) && (rangeScan && !Asked(x.Ip) || watchRun)) : x.Mac == "" && x.Ip == r.Ip)).OrderByDescending(x => x.Ip == r.Ip).FirstOrDefault();
                if (d != null) { KdgNetScanner.Names.Move(d, r.Ip); Forget(d, r.Mac != ""); devices.Add(d); }      // в late не идёт: запись уже своя, сливать её с другим адресом той же карты нельзя
            }
            if (d == null)
            {
                Device twin = r.Mac == "" ? null : memory.FirstOrDefault(x => x.Mac == r.Mac);
                d = new Device { Ip = r.Ip, Fresh = twin == null, FirstSeen = twin == null ? DateTime.Now : twin.FirstSeen };
                if (twin != null) { Inventory.Copy(d, twin); d.CustomName = twin.CustomName; d.Comment = twin.Comment; d.What = twin.What; d.Brand = twin.Brand; d.Model = twin.Model; d.Not = twin.Not; d.Shared = twin.Shared; }
                devices.Add(d); memory.Add(d); if (twin != null) late.Add(d);
            }
            foreach (Device o in devices) if (o != d && o.Ip == r.Ip) o.Online = false;   // адрес теперь у другого устройства
            if (sc.Plan != null) sc.Plan.Mark(d, scanNet);
            if (r.Mac != "" || d.Remote && rangeScan) d.Mac = r.Mac;
            DhcpTip tipHeard;
            if (!d.Remote && d.Mac != "" && tips.TryGetValue(d.Mac, out tipHeard)) ApplyTip(d, tipHeard);
            if (r.Mac != "") exchange.Seen(d);
            See(d); d.Ping = r.Ping; d.PingAt = d.LastSeen; if (!d.Remote && r.Mac != "") CheckClash(r.Ip, r.Mac);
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
                if (!memory.Contains(n) || !Inventory.UserData(old).SequenceEqual(Inventory.UserData(n))) continue;      // 1.38.1: введённое человеком в строках разное - не сливаем, прежняя строка остаётся (лишняя строка вместо потери); новую строку удалили во время скана - ничего не сливаем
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
            d.PaceFailed = false; d.Probed = DateTime.Now;
            d.PingAt = d.Probed;
            r.Check.Apply(d, r);
            d.ScanServices = r.Browsed ? r.Services : null;
            d.Ping = r.Ping; d.Lag = r.Lag; d.Ports = r.Ports; PortHistory.Record(d, d.Ports, d.Probed); d.AppleHint = r.AppleHint; d.WsdPc = r.WsdPc; d.TvPorts = r.TvPorts;
            Scanner.Refute(d, r);      // опровергнутая этим опросом прежняя модель не остаётся (Джон 208 E44)
            bool clashNow = false; { var got = new Device { Says = r.Says, SaysModel = r.SaysModel, SaysFrom = r.SaysFrom, SaysAlso = r.SaysAlso, SaysAt = DateTime.UtcNow }; if (got.SaysRank == 0) { if (d.SaysRank == 0 && r.Says != "") d.SetSays(r.Says, "", "", "", d.SaysAt); else if (d.SaysRank == 2 && r.Detailed) { System.Text.RegularExpressions.Match was = System.Text.RegularExpressions.Regex.Match(d.OwnSays, @"\(([^)]+)\)$"); string also = Evidence.Others(r.Models, d.OwnModel, "", was.Success ? was.Groups[1].Value : "");      /* марка тоже: Sony ABC123 и Samsung ABC123 - спор (Джон 195 E5) */ if (also != "") { d.SetSays("", "", "", also, DateTime.UtcNow); clashNow = true; } } }      /* прежняя модель и новая точная из этого прохода (таблица) - спор (Джон 194 E3) */ else if (d.OlderSays(got)) d.TakeSays(got); }      /* 1.39 A3: спор отменяет и прежнюю модель, одно имя спор не снимает */ if (r.Detailed) { d.SaysTable = r.SaysTable; d.TableFrom = r.TableModels; d.TableExact = r.TableExact; d.ProbeOwn = r.SaysModel != "" || r.SaysAlso != "" || clashNow;      /* и спор, созданный этим опросом со старой моделью (Джон 213) */ d.ProbeCodes = r.Models.All.Select(x => x.Value).Distinct().ToList(); }      // 1.39: ответ с одним именем не стирает прежнюю модель
            if (r.Web != "") d.Web = r.Web;
            if (r.Services.Count > 0) d.Services = r.Services;
            if (r.Ttl > 0) d.Ttl = r.Ttl;
            if (r.Odd != null) d.Odd = r.Odd;
            if (!d.Ports.Contains(445)) d.DropShares();
            else if (d.Shares.Count == 0 && d.ShareNote == "") d.ShareNote = Device.Unread;
            KdgNetScanner.Names.Take(d, r.HostName);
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

        // ---------- 1.39 этап C: молчащие устройства ----------
        string silentSign = ""; List<Device> silentAsked = new List<Device>(); bool deepNext, quietRange, autoNext;
        /// <summary>again - это конец "Проверить ещё раз" (Scanner.Deep). Окно модальное: после него сеть, проход и строки проверяются заново (Джон 226 Р1).</summary>
        void AskSilent(bool stopped, bool watched, bool again)
        {
            List<Device> asked = silentAsked; silentAsked = new List<Device>();
            if (stopped || scanEra != era) return;
            int at = era; Func<bool> fresh = () => at == era && scanner == null && !IsDisposed;
            if (again)
            {
                List<Device> still = asked.Where(d => devices.Contains(d) && Quiet.Is(d)).OrderBy(d => d.Ip).ToList();      // те же записи (IP и MAC), а не адреса: на адресе могло смениться устройство
                if (still.Count == 0) return;
                if (still.Count == 1) { if (Theme.Say(this, Quiet.Still(1), App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information, sayYes: "Подсказать", sayNo: "Не сейчас") == DialogResult.Yes) { if (!fresh() || !devices.Contains(still[0]) || !Quiet.Is(still[0])) silentSign = "";      /* согласие не состоялось: устройство ушло или назвалось - предложение можно повторить (Джон 228 Р1) */ else Answer(still[0]); } return; }      // за время вопроса устройство могло назваться или уйти (Джон 227 Р1)
                var mark = new HashSet<Device>(still); list.SelectedIndices.Clear();
                for (int i = 0; i < rows.Count; i++) if (mark.Contains(rows[i].D)) list.SelectedIndices.Add(i);
                Theme.Say(this, Quiet.Still(still.Count) + "\n\n" + string.Join(", ", still.Select(d => d.IpText)), App.Title, MessageBoxButtons.OK, MessageBoxIcon.Information); return;      // строки могут быть скрыты фильтром: адреса - в тексте (Р8)
            }
            if (!rangeScan || watched || quietRange) return;      // наблюдение сканирует раз в 5 минут: окно только после скана, запущенного человеком
            List<Device> l = Quiet.Of(devices); string sign = (scanNet == null ? "" : scanNet.NetKey) + "|" + Quiet.Sign(l);
            if (l.Count == 0 || sign == silentSign) return;      // тот же набор в той же сети второй раз не показываем
            silentSign = sign;
            if (Theme.Say(this, Quiet.Text(l), App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information, sayYes: "Проверить ещё раз", sayNo: "Закрыть") != DialogResult.Yes) return;
            if (!fresh()) { silentSign = ""; return; }      // пока окно было открыто, началось другое сканирование или сменилась сеть
            l = l.Where(d => devices.Contains(d) && Quiet.Is(d)).ToList(); if (l.Count == 0) { silentSign = ""; return; }      // все ушли, пока окно было открыто: подпись не держим (Джон 228 Р1)
            silentAsked = l; deepNext = true;
            rescanned.Clear(); foreach (Device d in l) rescanned.Add(d.Ip);
            Run(l.Select(d => d.Ip).Distinct().ToList(), false);
        }

        void OnFinished(Scanner sc, bool stopped)
        {
            if (sc != scanner) return;
            bool watched = watchRun, again = sc.Deep;
            bool moved = scanEra != era; if (moved) stopped = true;      // сеть сменилась: результат относится к прежней
            if (!moved && rangeScan && !stopped) ResetMcpScan();      // прежний снимок уже не последний, а новый появится после записи списка
            if (!moved) McpFinished(stopped);
            if (sc.Plan != null) sc.Plan.ForgetNeighbors();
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
            Twins(); SaveList(); CheckSwitches(); Rebuild(); if (Base.Stale) { Base.Stale = false; SyncBase(); } if (Near.Close(stopped)) CheckRouter(scanNet, false); if (whole && rangeScan && !stopped) { set.KeepRows(NetKey(scanNet), devices.Count(d => d.Online)); SaveSettings(); } AfterScan(fresh, home, stopped); if (moved && set.Watch) watchNext = DateTime.Now.AddSeconds(3);
            string kept = rangeScan && !stopped ? KeepScan(sc.Ports) : "";
            if (!stopped) RefreshWarnings();
            if (rangeScan && !stopped) { int at = era; ReadSwitches(() => { if (at == era) QuickTips(); }); }
            btPace.Enabled = Pace.Where(devices) != null; paceDue = !stopped && (paceDue || rangeScan && set.PaceAfter);
            int off = devices.Count(x => !x.Online && x.Checked), un = devices.Count(x => !x.Online && !x.Checked), nw = devices.Count(x => x.IsNew && x.Online);
            lbStatus.Text = (stopped ? "Остановлено. " : "Готово " + Dates.Time(DateTime.Now) + ". ") +
                "Не в сети: " + off + (un > 0 ? ", не проверено: " + un : "") + (nw > 0 ? ", новых: " + nw : "") + kept +
                (Oui.IsOld ? ". База MAC устарела: Справка, Обновить базу производителей" : "");
            paceSaid = lbStatus.Text; Settled();
            AskSilent(stopped || moved, watched, again); PaceSoon();
        }

        /// <summary>Всё, что может назвать человека или его технику: эти слова убираются из описания сбоя. Вызывается из любого потока.</summary>
        internal List<string> Names()
        {
            var l = new List<string> { set.SshUser, set.BaseDir, airChosen }; List<Bss> wifi = air; List<BtItem> blue = lastBlue; List<Switch> sw = switches;
            foreach (Device d in devices.ToArray().Concat(memory.ToArray()))
            {
                l.AddRange(new[] { d.HostName, d.HostName.Split('.')[0], d.CustomName, d.Comment, d.Place, d.Subnet, d.Via, d.BlueName, d.Says, d.Web, d.Dhcp, d.Dhcp.Split(",".ToCharArray())[0] });
                l.AddRange(Inventory.Values(d)); l.Add(d.Purpose);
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
                var now = new Shot(devices.Where(d => seen.Contains(d.Ip) && scanIps.Contains(d.Ip)), scanFrom, scanTo, gate, ports, plan.Scope) { Network = NetworkData.Id(a) };
                completed = now;
                McpCompleted(dropped ? null : now);      // список правили во время скана: прежний скан за последний не выдаём
                if (now.Items.Count == 0) return "";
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
        void CompareBaseline()
        {
            tabs.Current = TabShots;
            shotPane.CompareBaseline();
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
                    lv.Items.Add(new ListViewItem(new[] { Lang.T(x.From), Lang.T(x.Text), Lang.T(x.Means == "" ? "" : x.Means + (c.Against.Contains(x) ? " (не сходится)" : "")) }) { ToolTipText = Theme.Fold(Lang.T(x.Text)), ForeColor = c.Against.Contains(x) ? Theme.Bad : Theme.Text });
                more.Text = Lang.Lines(Kind.Hint(d));
            };
            Button again = null;
            Action run = () =>
            {
                again.Enabled = false; string was = head.Text.Split('\n')[0];
                head.Text = was + "\nПроверяю глубже, это займёт до полуминуты...";
                var sc = new Scanner(set) { Plan = plan }; uint ip = d.Ip; string mac = d.Mac; int at = turn;
                w.FormClosed += delegate { sc.Stop(); };
                new Thread(() =>
                {
                    HostResult r = null;
                    try { r = sc.Investigate(ip); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                    Ui(() =>
                    {
                        // Пока проверяли, адрес мог перейти к другому устройству: чужие признаки не приписываем
                        if (at != turn) r = null;      // или компьютер перешёл в другую сеть
                        if (d.Mac == mac && NetworkData.Answers(d, ip, r, cbNet.SelectedItem as Adapter)) { Apply(d, r); See(d, false); dirty = true; Rebuild(); if (Base.Stale) { Base.Stale = false; SyncBase(); } }      // глубокая проверка - не проход: принадлежность сети не меняет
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

        /// <summary>Открытый файл базы (номер базы, способы, новая версия) - сам, молча, раз в сутки. Не вышло - в другой раз, не чаще раза в час.</summary>
        void Fresh(bool now = false)
        {
            Lamp(); if (peopleBusy && now) peopleLater = true; if (peopleBusy || !now && People.Resting || !BaseOn) return;
            if (!People.Due || !Settings.MayFetch()) return;
            peopleBusy = true; Out.Light.Accepted = false; Lamp();
            new Thread(() =>
            {
                try { People.Update(); } catch (System.Net.WebException ex) { if (ex.Response != null) ex.Response.Close(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }      // фоновый поток: сбой в нём закрыл бы программу
                Ui(() => { peopleBusy = false; Rebuild(); Lamp(); if (peopleAsked) UpdatePeople(); else { Later(); Settled(); } });
            }) { IsBackground = true, Name = "people daily" }.Start();
        }
        /// <summary>Обмен названиями в одной сети включён только у помощника, который о нём знает.</summary>
        void SyncNear() { Near.Sweep(); bool on = Near.Enabled && Asks && People.HasPass && set.NearTold; Share.Near = Near.Enabled && Helps && set.NearTold; if (Near.On != on) { Near.On = on; Library.Forget(); } }
        void AskNear()
        {
            if (!Near.Enabled || !Asks || !People.HasPass || !set.NearTold || nearBusy || !Settings.MayFetch()) { SyncNear(); return; }      // обмен через сервер выключен (Тим 22.12): обращений нет. Включать - только с отдельным согласием
            SyncNear(); if (scanner != null || Near.Checking || Near.Tag == "" || !Near.Due) return;      // ждём и конца сканирования, и проверки роутера: кто закончит последним, тот и спросит
            int gen = Near.Turn; string body = Near.Question(Routes.NearCandidates(scanNet, devices)), pass = People.Pass, url = Near.Url(set.ShareUrl != "" ? set.ShareUrl : App.ShareTo); if (body == null) return;      // поколение берём вместе с вопросом
            nearBusy = true;
            new Thread(() =>
            {
                bool ok = false; try { ok = Near.Ask(url, body, pass, gen); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }      // фоновый поток: сбой в нём закрыл бы программу
                Ui(() => { nearBusy = false; if (ok) Rebuild(); if (gen != Near.Turn && scanner == null) AskNear(); });      // ответ отброшен из-за смены роутера - спросить уже о новой сети
            }) { IsBackground = true, Name = "near" }.Start();
        }
        /// <summary>Роутер этой сети для обмена названиями: при каждом сканировании (из Run, уже с новым era) дважды спрашиваем MAC шлюза запросом ARP.
        /// Пока ответа нет, обмен стоит (Near.Checking). Закончили - один общий шаг: перерисовать и, если сканирование уже кончилось, спросить сервер.</summary>
        void CheckRouter(Adapter net, bool full)
        {
            string key = net == null ? "" : NetKey(net) + "|" + net.Index;
            if (key != routerNet) { routerNet = key; Near.Reset(); }
            if (net == null || net.Vpn || !net.HasGateway || !net.Contains(net.Gateway)) return;
            int n = Near.Begin(), at = era; uint gw = net.Gateway;
            new Thread(() =>
            {
                string mac = null; var mine = new HashSet<string>();
                try
                {
                    foreach (var c in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()) { byte[] b = c.GetPhysicalAddress().GetAddressBytes(); if (b.Length == 6) mine.Add(BitConverter.ToString(b)); }
                    string a = Scanner.Arp(gw, net); Thread.Sleep(300); string b2 = Scanner.Arp(gw, net);
                    mac = a != null && a == b2 ? a : null;      // два ответа должны совпасть: иначе за этим адресом не один роутер
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                Ui(() => { bool done = Near.Done(n, at == era ? mac : null, mine, net, devices); Rebuild(); if (done && scanner == null) AskNear(); });      // спрашиваем только после итоговой проверки законченного прохода: его устройства уже отмечены
            }) { IsBackground = true, Name = "router" }.Start();
        }
        bool nearBusy; string routerNet = "";
        bool BaseOn { get { return set.BaseOn; } }      // ShareUrl="off" в settings.xml: общей базы нет совсем, программа за ней не ходит

        // Огонёк "База" справа вверху
        Blinker lights; readonly System.Windows.Forms.Timer blink = new System.Windows.Forms.Timer { Interval = 70 };
        /// <summary>Огоньки шириной до конца самого длинного IP (шрифт таблицы известен только после её вставки в окно). Узкое окно: сначала уступает место ссылка на сайт, и только потом огоньки.</summary>
        void FitLights(MenuStrip ms)
        {
            int to = (int)(42 * k) + TextRenderer.MeasureText("192.168.100.254", list.Font).Width - ms.Padding.Left - lights.Margin.Left; if (lights.Width != to) lights.Width = to;
            ToolStripItem home = ms.Items["home"]; Func<ToolStripItem, int> wide = x => x.Width + x.Margin.Horizontal; bool want = set.Glow != 3;
            int need = ms.Padding.Horizontal + 8; foreach (ToolStripItem x in ms.Items) if (x != lights && x != home && x.Available) need += wide(x);
            bool fits = want && ms.Width >= need + wide(lights), link = !narrowToolbar && home != null && (fits || !want) && ms.Width >= need + wide(home) + (fits ? wide(lights) : 0);
            if (lights.Available != fits) lights.Available = fits; if (home != null && home.Available != link) home.Available = link;
        }
        static readonly string[] GlowNames = { "По оформлению", "Ярко", "Тускло", "Без огоньков" };
        void GlowItems(ToolStripItemCollection to)
        {
            for (int i = 0; i < GlowNames.Length; i++) { int v = i; var t = new ToolStripMenuItem(GlowNames[i]) { Checked = set.Glow == i }; t.Click += delegate { set.Glow = v; SaveSettings(); ShowGlow(); }; to.Add(t); }
        }
        void ShowGlow() { Theme.Glow = set.Glow; Lamp(); FitLights(MainMenuStrip); lights.Invalidate(); Relight(); }
        void Relight() { ImageList old = list.SmallImageList; if (old == null) return; list.SmallImageList = BuildImages(); old.Dispose(); list.Invalidate(); }
        ToolStripMenuItem lamp; int lampNow = -1; readonly Image[] lampArt = new Image[12];      // вторая тройка - приглушённая, дальше те же погасшие
        // При запуске мигает, пока программа не убедится, что база свежая, и при каждом скачивании; потом горит ровно. Мигает жёлтым: каким будет ответ, ещё не знаем (Тим 20.12.2026)
        bool proved; int lampTicks; readonly System.Windows.Forms.Timer lampBlink = new System.Windows.Forms.Timer { Interval = 400 };
        bool Proving { get { return BaseOn && (!proved || peopleBusy || askBusy); } }
        void LampTick()
        {
            lampTicks++; Out.Light.Tick(); if (!proved && lampTicks == 6) Fresh(); if (lampTicks >= SendLight.Wake) proved = true;      // подошёл срок - тут же качаем новую, и лампочка мигает, пока не придёт
            if (!Proving && !Out.Light.Blinks) lampBlink.Stop(); Lamp();
        }
        void Lamp()
        {
            ShowUpdate();      // извещение о версии приходит с базой
            People.At = set.ShareUrl; if (People.Off == BaseOn) { People.Off = !BaseOn; if (lamp != null) Rebuild(); }
            if (lamp == null) return; lamp.Visible = BaseOn; if (!BaseOn) return;
            if (Out.Light.Failed && !Out.Light.Blinks && Out.Count == 0) Out.Light.Failed = false;      // неотправленного не осталось
            bool asks = Asks; int s = asks && Answers.Trouble ? 2 : People.State(asks && !Answers.MembersOnly), hue = Out.Light.Blinks || !(loaded && Proving) ? Out.Light.Hue(s) : 1, art = Theme.Glow == 2 ? hue + 3 : hue;
            if (loaded && (Proving || Out.Light.Blinks)) { if (!lampBlink.Enabled) { lampTicks = 0; lampBlink.Start(); } if ((Out.Light.Blinks ? Out.Light.Dark : lampTicks % 2 == 1) && Theme.Glow != 3) art += 6; }
            if (art != lampNow) { lampNow = art; lamp.Image = lampArt[art] ?? (lampArt[art] = Led(new[] { Color.FromArgb(0, 225, 60), Color.FromArgb(255, 200, 0), Color.FromArgb(245, 30, 30) }[hue], (int)(18 * k), art < 6)); }
            string t = s == 0 ? Lang.F("Общая база KDG подключена, проверена {0}. Нажмите, чтобы спросить её сейчас.", Dates.Day(People.Seen)) : s == 2 ? Lang.T("Нет связи с общей базой KDG, сканер попробует ещё раз. Встроенные списки работают.") : asks ? Lang.T(Answers.MembersText) : Lang.T("Общая база KDG не подключена, работают встроенные списки. Нажмите, чтобы узнать больше.");
            if (s == 0 && Answers.Rest > 0) t += "\n\n" + Lang.T(Answers.RestText);
            string holds = Library.Holds(); if (holds != "") t += "\n\n" + holds;
            if (Out.Light.Sending) t = Lang.T("Отправляю ответ в общую базу..."); else if (Proving) t = Lang.T("Связываюсь с общей базой KDG..."); else if (Out.Light.Failed && Out.Count > 0) t = Lang.T(Outbox.Saved); else if (Out.Light.Accepted && s != 0) t = Lang.T("Спасибо! Ваш ответ учтён в общей базе.");
            t = Theme.Fold(t); if (lamp.ToolTipText != t) lamp.ToolTipText = lamp.AccessibleDescription = t;
        }
        /// <summary>Щелчок по огоньку и строка меню: база подключена - спросить сейчас, нет - объяснить и предложить подключить.</summary>
        void AskBase()
        {
            if (!BaseOn) return; if (!Asks) AskVote(false);
            if (Asks) UpdatePeople(); else Fresh(true);
        }

        /// <summary>Выпуклый светодиод в металлической оправе. Рисуется в 8 раз крупнее и уменьшается, чтобы края были гладкими.</summary>
        static Image Led(Color c, int size, bool on = true)
        {
            bool night = Theme.Glow == 2; Color white = night ? Color.FromArgb(150, 150, 150) : Color.White; if (night) c = Theme.Mix(c, Color.FromArgb(40, 40, 40), 0.42);
            if (!on) { c = Theme.Mix(c, Color.FromArgb(30, 34, 32), 0.72); white = Theme.Mix(c, white, 0.35); }      // погасшее стекло: цвет угадывается, света нет, блик слабый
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
                    ball(3.6f, 3.3f, 10.8f, 8.8f, 8.4f, Theme.Mix(c, white, night ? 0.25 : 0.62), Theme.Mix(c, Color.Black, night ? 0.2 : 0.08));      // горящее стекло: свет идёт из середины, оправа остаётся металлом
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
            peopleAsked = Out.Light.Accepted = false; peopleBusy = true; Lamp(); lbStatus.Text = "Связываюсь с общей базой KDG...";
            new Thread(() =>
            {
                string err = null;
                try { People.Update(); }
                catch (System.Net.WebException ex) { err = ex.Message; if (ex.Response != null) ex.Response.Close(); }
                catch (Exception ex) { err = ex.Message; }      // любая ошибка - только сообщение: поток фоновый, сбой в нём закрыл бы программу
                Ui(() =>
                {
                    peopleBusy = peopleAsked = false; Rebuild(); Lamp(); if (!BaseOn) return;
                    if (err != null) { lbStatus.Text = "Общая база KDG не ответила, сканер попробует ещё раз."; Warn("Нет связи с общей базой KDG:\n" + err + "\n\nВстроенные списки и прежние ответы работают. Проверьте интернет и не закрыт ли программе выход в файрволе: нужен адрес feedback.kdggold.eu, порт 443."); }
                    else { lbStatus.Text = "Общая база KDG на связи."; AskServer(true); } Later();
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
            d.Check = null;
            if (!same) { d.Opened.Clear(); d.Probed = DateTime.MinValue; d.SetSays("", "", "", "", DateTime.MinValue); d.TableExact = d.ProbeOwn = false; d.ProbeCodes = new List<string>(); d.TableFrom = new List<string[]>(); d.HostName = d.SaysTable = d.SwitchDescription = d.Web = d.Dhcp = d.BlueName = d.BlueGuess = ""; d.Services = new HashSet<string>(); d.Ports = new List<int>(); d.TvPorts = new List<int>(); d.Odd = new List<int>(); d.Ttl = 0; }
            d.PaceFailed = false; d.DropShares(); d.Lag = new double[0]; d.Expanded = d.AppleHint = d.WsdPc = false; d.Ping = -1;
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
            if (markFilter.HasValue)
            {
                lbCount.Text = Lang.T(Inventory.MarkLabel(markFilter)) + " - " + rows.Count(r => r.Share == null);
                return;
            }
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
                case 1: { string own = LocalUI.Value(d, Local.Field.CustomName, d.CustomName); return own != "" || !Kind.IsVirtual(d.Mac) ? own : VmHere.Name(d.Mac) ?? ""; }      // 1.39: название ВМ этого ПК, пока человек не дал своё
                case 2: return d.HostName;
                case 3: return Macs.Show(d.Mac);
                case 4: return d.Vendor;
                case 5: return d.PingText;
                case 6: return d.PortsText;
                case 7: return d.SharesText;
                case 8: return LocalUI.Value(d, Local.Field.Comment, d.Comment);
                case 10: return Kind.Up(d.Guess);
                case 11: return d.FirstText;
                case 12: return LocalUI.Value(d, Local.Field.Place, d.Place);
                case 15: return Story.TableState(d);
                case 16: return Story.Name(d);
                case 14: return d.Subnet; case 13: return d.Speed;
                default: return d.SeenText;
            }
        }

        /// <summary>Ячейка на экране: то, что написала программа, - на языке программы; названия, место и комментарий человека - как есть.</summary>
        static string OnScreen(int c, string v, Device d) { if (c == 7 && d.Shares.Count > 0) return string.Join(", ", d.Shares.Select(d.ShareName).ToArray()); if (c == 9) return ViewLayout.Seen(d); return c == 15 || c == 16 || c == 1 || c == 2 || c == 8 || c == 12 || c == 14 || Lang.Code == "ru" ? v : Lang.T(v); }

        string DisplayText(Device d, int c, string value)
        {
            if (c == 10 && d.Doubt) return Kind.Mark(d);
            if (set.Compact && c == 16) value = Inventory.Compact(d, value);
            return d.Important && c == (set.Compact ? 16 : 1) ? "★ " + value : value;
        }

        ListViewItem DisplayItem(int i)
        {
            var item = MakeItem(i);
            if (i >= rows.Count || rows[i].Share != null) return item;
            Device d = rows[i].D;
            int name = set.Compact ? 16 : 1;
            item.SubItems[name].Text = DisplayText(d, name, item.SubItems[name].Text);
            if (SpeedWhy.ReplyOnly(d)) item.SubItems[13].ForeColor = Theme.Muted;
            else if (SpeedWhy.Clickable(d))
            {
                item.SubItems[13].Font = deviceLinks.Under;
                item.SubItems[13].ForeColor = Theme.Link(item.BackColor);
            }
            if (PortHistory.Old(d, DateTime.Now)) item.SubItems[6].ForeColor = Theme.Muted;
            return item;
        }
        ListViewItem MakeItem(int i)
        {
            if (i >= rows.Count) return new ListViewItem(new string[ColNames.Length]);
            if (rows[i].Share != null) return Line(i);
            ListViewItem item = deviceLinks.Mark(Line(i), i);
            if (!rows[i].D.Online && rows[i].D.Checked) item.SubItems[0].ForeColor = Theme.Muted;
            return item;
        }
        ListViewItem Line(int i)
        {
            Row r = rows[i]; Device d = r.D;
            ListViewItem it;
            if (r.Share != null)
            {
                it = new ListViewItem(Enumerable.Repeat("", ColNames.Length).ToArray()) { ImageIndex = d.Locked.Contains(r.Share) ? 1 : 0, Text = r.Share, IndentCount = 1 };
                if (Theme.Dark) it.ForeColor = Theme.Text;
                it.SubItems[2].Text = @"\\" + d.IpText + @"\" + r.Share;
                return it;
            }
            it = new ListViewItem(Enumerable.Range(0, ColNames.Length).Select(c => OnScreen(c, Cell(d, c), d)).ToArray());
            it.ImageIndex = RowIcon(d);
            if (Theme.Dark) it.ForeColor = Theme.Text;
            if (!d.Online && d.Checked) it.ForeColor = Theme.Muted;
            if (d.Online && d.IsNew) { it.BackColor = Theme.NewRow; if (Theme.Dark) it.ForeColor = Theme.NewText; }
            if (d.Online)
            {
                it.UseItemStyleForSubItems = false;
                foreach (ListViewItem.ListViewSubItem cell in it.SubItems) { cell.ForeColor = it.ForeColor; cell.BackColor = it.BackColor; }
                it.SubItems[15].ForeColor = d.IsNew ? Theme.Warm : Theme.Play;
            }
            if (it.SubItems[13].Text != "" && tinted && !SpeedWhy.ReplyOnly(d) && LookOf(d) >= 0) it.SubItems[13].Text = Room + it.SubItems[13].Text;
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
            Base.Own(memory); if (Base.Stale) { Base.Stale = false; SyncBase(); return; }      // 1.39 A3: снимок своей базы и споров - после любого изменения списка (SyncBase сам вызовет Rebuild)
            Kind.Era++; SubnetColumn();
            if (scanner == null) { Pulse.Order(devices.Where(d => d.Online).Select(d => d.Ip)); Tint(); if (!pacing) lights.Look(false); }      // удалили, выключили, узнали порт свича - огоньки всегда о тех же устройствах, что и таблица
            var sel = new HashSet<Tuple<Device, string>>();
            foreach (int i in list.SelectedIndices) if (i < rows.Count) sel.Add(Tuple.Create(rows[i].D, rows[i].Share));
            string f = tbFilter.Text.Trim();
            List<Device> view = devices.Where(d => Inventory.Matches(d, markFilter) && (!btOnline.Checked || d.Online) && (tabs.Current == 0 || tabs.Current >= TabBlue || LinkTab(d) == tabs.Current) &&
                (f == "" || d.RemoteNet.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || Macs.Like(d.Mac, f) || Enumerable.Range(0, ColNames.Length).Any(c => Cell(d, c).IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0))).ToList();
            view.Sort(Compare);
            rows.Clear();
            foreach (Device d in view)
            {
                rows.Add(new Row { D = d });
                if (d.Expanded) foreach (string s in d.Shares) rows.Add(new Row { D = d, Share = s });
            }
            ShowCount(); ShowTabs();
            btShares.Text = AnyOpen ? "Свернуть папки" : "Показать папки";
            // При изменении числа строк ListView меняет полосы прокрутки внутри EndUpdate.
            // Ширины задаём после него, когда уже известна ширина с вертикальной полосой.
            bool wasSizing = sizing;
            sizing = true;
            list.BeginUpdate();
            try
            {
                list.SelectedIndices.Clear();
                list.VirtualListSize = rows.Count;
                if (sel.Count > 0)
                    for (int i = 0; i < rows.Count; i++)
                        if (sel.Contains(Tuple.Create(rows[i].D, rows[i].Share))) list.SelectedIndices.Add(i);
            }
            finally { list.EndUpdate(); sizing = wasSizing; }
            ApplyColumns();
            list.Invalidate();
            Device shown = card.Key as Device; if (shown != null) { if (rows.Any(r => r.D == shown)) FillCard(shown); else HideCard(); }
            FitHeight();
        }

        // ---------- высота окна по списку ----------
        bool fitting, dragging, snapped, starting; int tallWas, highWas, wideWas, free;      // free - последняя высота, не навязанная краем экрана
        FormWindowState stateWas;
        /// <summary>Под последним устройством одна пустая строка. Считаем по всем устройствам, а не по найденным фильтром: при наборе и переходе на "Кабель" и обратно окно не прыгает.
        /// Пока идёт сканирование, окно только растёт. На вкладках с другим содержимым ему нужно своё место.</summary>
        /// <summary>Сеть для памяти о числе строк: своего адреса и номера карты тут нет, они меняются.</summary>
        static string NetKey(Adapter a) { return a.NetKey; }
        int RowsNow { get { return devices.Where(d => !btOnline.Checked || d.Online).Sum(d => 1 + (d.Expanded ? d.Shares.Count : 0)); } }
        /// <summary>expect - сколько строк ждать, пока таблица пуста.</summary>
        void FitHeight(int expect = 0)
        {
            // низкое окно - только для таблицы: карточке и другим вкладкам нужно место
            int least = (int)((card.Visible ? 380 : tabs.Current == 0 ? 220 : 300) * k); if (loaded && !fitting && MinimumSize.Height != least) { fitting = true; try { MinimumSize = new Size(MinimumSize.Width, least); } finally { fitting = false; } }
            if (!set.FitRows || !loaded || fitting || dragging || snapped || !Visible || WindowState != FormWindowState.Normal) return;
            for (int pass = 0; pass < 2; pass++)      // пропала полоса прокрутки - места стало больше, считаем ещё раз
            {
                int want;
                if (tabs.Current == 0)
                {
                    int n = RowsNow; bool none = n == 0 || rows.Count == 0; if (none) n = expect; if (n == 0 || !list.IsHandleCreated) return;
                    // у пустой таблицы высоту строки спрашиваем у Windows: сколько места заняли бы n строк (она прибавляет ещё одну)
                    Func<int, int> room = c => (int)((ApproxView(list.Handle, 0x1040, (IntPtr)c, (IntPtr)(-1)).ToInt64() >> 16) & 0xFFFF); Rectangle r;
                    if (none) { int one = room(2) - room(1); if (one <= 0) return; r = new Rectangle(0, room(1) - 2 * one, 1, one); } else { ListViewItem first = list.TopItem; if (first == null) return; r = list.GetItemRect(first.Index); } int spare = Math.Max(r.Height, barRow.Height); want = Height + r.Y + n * r.Height + (barRow.Visible ? spare - barRow.Height : spare) - list.ClientSize.Height;      // полоса сканирования встаёт на место пустой строки, окно не дёргается
                }
                else if (tabs.Current == TabWire) return; else want = Math.Max(Height, (int)(480 * k));
                Rectangle a = Screen.FromControl(this).WorkingArea; want = Math.Min(a.Height, Math.Max(MinimumSize.Height, want)); if (scanner != null || starting || tbFilter.Text.Trim() != "") want = Math.Max(want, Height);
                free = want; if (want == Height) return;
                fitting = true; try { SetBounds(Left, middle ? a.Y + (a.Height - want) / 2 : Math.Max(a.Y, Math.Min(Top, a.Bottom - want)), Width, want); } finally { fitting = false; }
            }
        }
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr ApproxView(IntPtr h, int m, IntPtr count, IntPtr size);
        bool middle = true;      // с открытия и до первого сканирования или перетаскивания окно стоит ровно посередине, и при новой высоте тоже
        protected override void OnResizeBegin(EventArgs e) { middle = false; dragging = true; tallWas = Height; base.OnResizeBegin(e); }
        /// <summary>Потянули за верхний или нижний край: высоту выбрал человек. Прижали к краю экрана - это на время.</summary>
        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e); dragging = false; if (WindowState != FormWindowState.Normal) return; if (Height == tallWas) { snapped = snapped && Held(); FitHeight(); return; }
            snapped = Height != free && Held();
            if (snapped) return; if (Height == free) { FitHeight(); return; }      // оторвали от края экрана: Windows вернула прежнюю высоту
            free = Height; if (set.FitRows) { set.FitRows = false; SaveSettings(); }
        }
        /// <summary>Окно прижато к краю экрана: половина или четверть.</summary>
        bool Held()
        {
            Rectangle a = Screen.FromControl(this).WorkingArea; int side = SystemInformation.FrameBorderSize.Width * 2 + 16; Func<int, int, bool> near = (x, y) => Math.Abs(x - y) <= side;
            return near(Width, a.Width / 2) && (near(Left, a.X) || near(Right, a.Right)) && (near(Height, a.Height) || near(Height, a.Height / 2) && (near(Top, a.Y) || near(Bottom, a.Bottom)));
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e); FormWindowState was = stateWas; stateWas = WindowState; int high = highWas, broad = wideWas; highWas = Height; wideWas = Width; if (!loaded || fitting || dragging || WindowState != FormWindowState.Normal) return;
            if (was == FormWindowState.Normal && (Height != high || Width != broad)) snapped = Height != free || Held();      // Win + стрелка
            if (!snapped) Ui(() => FitHeight());      // вернули из полного экрана, сменили ширину
        }

        // ---------- карточка устройства ----------
        /// <summary>Щёлкнули по строке. Закрытую человеком карточку открывает снова только сама ссылка.</summary>
        void OpenCard(object key, bool link)
        {
            if (key == null || cardShut && !link) return; cardShut = false; cardTab = tabs.Current; FillCard(key);
            if (card.Visible) return; card.Height = Math.Min(card.Height, Math.Max((int)(120 * k), ClientSize.Height / 2));
            card.Visible = cardSplit.Visible = true; Stack();
            FitHeight(); if (key is Device && list.FocusedItem != null) list.EnsureVisible(list.FocusedItem.Index);      // карточка могла закрыть нижнюю строку
        }
        // Открыта ли карточка, говорит Key: в трее Visible ложно и у открытой
        void HideCard() { bool open = card.Visible; card.Visible = cardSplit.Visible = false; card.Key = null; if (open) FitHeight(); }
        void FillCard(object key)
        {
            Device d = key as Device; BtItem b = key as BtItem; Bss w = key as Bss; UsbItem u = key as UsbItem;
            if (d != null) card.Put(d, Story.Name(d), Story.Pages(d, Recent(), cbNet.SelectedItem as Adapter, warnings.Rules));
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
        readonly ToolTip tip = new ToolTip { InitialDelay = 400, ReshowDelay = 200, AutoPopDelay = Hold.Long, ShowAlways = true };
        string tipText = "";

        void ShowTip(Point at)
        {
            string t = TipAt(at);
            if (t == tipText) return;
            tipText = t; tip.SetToolTip(list, Theme.Fold(t));
        }

        string paceBefore = "";      // итог сканирования: замер после него допишет свой рядом
        volatile int paceRun; bool pacing, paced;      // paced - после последнего сканирования скорость уже измеряли
        int rowPhase;
        int StepOf(Device d) { return Pace.Step(d); }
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
        bool paceDue; string paceSaid = ""; System.Windows.Forms.Timer paceWait;      // замер после сканирования ещё впереди; строка состояния к нему
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        /// <summary>Замер после сканирования начинается, когда закрыты окна с вопросами: иначе они закрывают таблицу и замера не видно (Тим 29.12.2026). Выбрали "Проверить ещё раз" - после этой проверки.</summary>
        void PaceSoon()
        {
            if (paceDue && (scanner != null || IsHandleCreated && !IsWindowEnabled(Handle)))
            {
                if (paceWait == null) { paceWait = new System.Windows.Forms.Timer { Interval = 200 }; paceWait.Tick += delegate { PaceSoon(); }; }
                paceWait.Start(); return;
            }
            if (paceWait != null) paceWait.Stop();
            if (!paceDue) return; paceDue = false; if (Pace.Where(devices) == null) return;
            MeasureSpeed(true); if (pacing) paceBefore = lbStatus.Text = paceSaid;
        }
        /// <summary>Скорость до каждого устройства своей сети, по очереди, чтобы замеры не мешали друг другу. Новое сканирование прерывает.</summary>
        void MeasureSpeed(bool after = false)
        {
            paceBefore = ""; paceDue = false;
            int run = ++paceRun; Adapter a = Pace.Where(devices); if (a == null) { btPace.Enabled = false; lbStatus.Text = Pace.Nothing; return; }
            List<Device> l = devices.Where(d => !d.Remote && d.Online && d.Ip != a.Ip && a.Contains(d.Ip)).OrderBy(d => d.Ip).ToList();
            paced = false; foreach (Device d in devices) { d.PathRate = 0; d.PaceFailed = false; } FillPorts();
            if (l.Count == 0) return; int done = 0, good = 0; int by = Pulse.Wait(devices.Where(d => d.Online).Select(d => d.Ip)); Pacing(true); lbStatus.Text = Pace.Progress(0, l.Count);
            new Thread(() =>
            {
                try
                {
                    bool air; long mine = Pace.Mine(a.Ip, out air); Func<bool> stop = () => IsDisposed || run != paceRun;
                    foreach (Device x in l)
                    {
                        Device d = x; double v; Pulse.Turn(d.Ip, by); try { v = Pace.Measure(d.Ip, stop); } finally { Pulse.Done(d.Ip, by); } if (stop()) return;
                        Ui(() => { if (run != paceRun) return; d.PathWifi = air; d.PathRate = Pace.Limited(v, mine); d.PaceFailed = d.PathRate <= 0; if (!d.PaceFailed) good++; FillPorts(); Tint(); lbStatus.Text = ++done < l.Count ? Pace.Progress(done, l.Count) : (paceBefore == "" ? "" : paceBefore + ". ") + Pace.Sum(good, done); });
                    }
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                finally { Ui(() => { if (run == paceRun) { paced = true; Pacing(false); } }); }
            }) { IsBackground = true, Name = "pace" }.Start();
        }

        // Уже на языке программы: текст ячейки (cut) может быть написан человеком, его не переводим
        string TipAt(Point at)
        {
            ListViewItem it = list.GetItemAt(at.X, at.Y);
            if (it == null || it.Index >= rows.Count) return "";
            Row r = rows[it.Index];
            string cut = ""; bool speed = false; int col = -1;
            int x = list.GetItemRect(it.Index).Left;
            foreach (ColumnHeader c in list.Columns.Cast<ColumnHeader>().OrderBy(c => c.DisplayIndex))
            {
                if (at.X >= x && at.X < x + c.Width && c.Index < it.SubItems.Count)
                {
                    string v = it.SubItems[c.Index].Text.TrimStart();
                    int room = c.Width - (int)((c.Index == 0 ? 51 : c.Index == 13 ? 22 : 10) * k);
                    if (v != "" && TextRenderer.MeasureText(v, list.Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width > room) cut = c.Text + ": " + v;
                    speed = c.Text == Lang.T("Скорость"); col = c.Index;
                    break;
                }
                x += c.Width;
            }
            if (r.Share != null) return !r.D.Locked.Contains(r.Share) ? cut : (cut == "" ? "" : cut + "\n") + Lang.T("Папка закрыта: с вашей учётной записью Windows не открывается, нужны имя и пароль от " + r.D.IpText + ".");
            if (PlusAt(at) != null) return Lang.T(r.D.CanRead ? "Прочитать и показать общие папки только этого устройства" : r.D.Expanded ? "Свернуть папки" : "Показать папки");
            if ((col == 5 && r.D.Ping < 0 || speed && r.D.Speed == "" && !pacing) && r.D.Asleep != "") return Lang.T(r.D.Asleep);
            if (col == 16) return (cut == "" ? "" : cut + "\n") + Lang.T("Метка") + " - " + Inventory.Mark(r.D);
            if (col == 6 && r.D.Ports.Count > 0) return (cut == "" ? "" : cut + "\n\n") + PortHistory.Tip(r.D) + "\n" + Lang.T("Открытые порты - это входы, через которые к устройству можно обратиться по сети. Например, 80 и 443 - его веб-страница, 445 - общие папки, 3389 - удалённый рабочий стол.");
            if (speed && r.D.Checked) return Pace.Tip(r.D, pacing, paced);
            string hint = Kind.Hint(r.D);
            if (r.D.NeedLogin) hint += (hint == "" ? "" : "\n") + "Общие папки закрыты: чтобы увидеть даже их список, нужны имя и пароль от этого устройства.";
            if (list.Cursor == Cursors.Hand) return Lang.T("Щёлкните, чтобы увидеть всё об этом устройстве");
            return string.Join("\n", new[] { cut, Lang.T(r.D.IpText + ": " + r.D.StateText), Lang.T(hint) }.Where(z => z != "").ToArray());
        }

        /// <summary>Щелчок по знаку вопроса у догадки: сразу "Да" или "Нет"</summary>
        Device SpeedAt(Point point)
        {
            var item = list.GetItemAt(point.X, point.Y);
            if (item == null || item.Index >= rows.Count || rows[item.Index].Share != null ||
                !item.SubItems[13].Bounds.Contains(point)) return null;
            Device d = rows[item.Index].D;
            return SpeedWhy.Clickable(d) ? d : null;
        }

        void AskByClick(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || Control.ModifierKeys != Keys.None) return;
            Device speed = SpeedAt(e.Location);
            if (speed != null)
            {
                var why = SpeedWhy.Row(speed);
                if (why != null) Theme.Say(this, why.Text(speed), Lang.T("Скорость") + " - " + speed.IpText,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Device d = MarkAt(e.Location); if (d == null) return;
            var m = new ContextMenuStrip(); AddYesNo(m.Items, d); if (Base.NoModel(d)) m.Items.Add(Item(YesText(d), delegate { Answer(d); }));
            m.Closed += delegate { BeginInvoke((Action)m.Dispose); };      // после нажатия: сначала сработает пункт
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
            // Ожидание видно в своём окошке: строку внизу человек не замечает и решает, что не сработало (Тим 28.12)
            bool ended = false; BlueWait wait = null;
            Action<List<string>, string> end = (all, err) =>
            {
                if (ended) return; ended = true; lbStatus.Text = "";
                if (!wait.Gone) wait.Close(); if (all == null) return;      // человек отменил
                if (err != "") { Warn(err); return; }
                if (!same()) { lbStatus.Text = "Модель по Bluetooth не записана: пока шёл опрос, устройство или ответ о нём изменились"; return; }
                List<string> models = all.Distinct().OrderBy(x => x).ToList();
                string pick = PickApple(d, models);
                if (pick == null) return;
                if (!same()) { lbStatus.Text = "Модель по Bluetooth не записана: пока шёл опрос, устройство или ответ о нём изменились"; return; }
                string[] had = Inventory.Had(d); foreach (Device x in memory.Union(new[] { d }).Where(x => (x == d || d.Mac != "" && x.Mac == d.Mac)).ToList()) if (Inventory.Takes(x, d, had)) { x.What = pick.StartsWith("iPad") ? "Планшет" : "Смартфон"; x.Brand = "Apple"; x.Model = pick; }
                d.IsNew = false; SaveList(); Rebuild(); SyncBase(); OfferShare(d);
            };
            wait = new BlueWait(this, k, all => end(all, "")); wait.Show(this);
            new Thread(() =>
            {
                var got = new List<string>(); var said = new Dictionary<ulong, string>(); string err = "";
                try
                {
                    if (!Bt.Available()) err = NoBlue(Bt.HasModule(Bt.Modules()));
                    else
                    {
                        var until = DateTime.Now.AddSeconds(75);      // новых вопросов после этого не задаём: каждый может ждать ответа до 45 с
                        List<BtItem> near = Bt.Scan().Where(CanAsk).OrderByDescending(x => x.Signal).Take(6).ToList(); int nth = 0;      // ближние первыми
                        foreach (BtItem x in near)
                        {
                            if (DateTime.Now > until || wait.Stop) break;
                            var now = got.Distinct().ToList(); int n = ++nth; Ui(() => wait.Tell(n, near.Count, now));
                            string m = ""; try { m = AppleModel.Ask(x.Address); } catch (Exception) { }
                            if (m != "") said[x.Address] = m;      // в общий словарь - из потока окна
                            if (phone && m.StartsWith("iPhone") || pad && m.StartsWith("iPad")) got.Add(m);
                        }
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                Ui(() =>
                {
                    blueBusy = false;
                    foreach (var p in said) asked[p.Key] = p.Value;
                    end(got, err);
                });
            }) { IsBackground = true, Name = "apple model" }.Start();
        }

        /// <summary>Окошко на время опроса по Bluetooth: что идёт сейчас, кто уже ответил, и выход, не дожидаясь остальных</summary>
        sealed class BlueWait : Form
        {
            public volatile bool Stop; public bool Gone; List<string> got = new List<string>(); bool said; readonly Label text; readonly Button stop; readonly Action<List<string>> end;
            public BlueWait(Form owner, float k, Action<List<string>> end)
            {
                this.end = end; Text = "Модель по Bluetooth"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = ShowInTaskbar = false; Font = owner.Font; ClientSize = new Size((int)(420 * k), (int)(150 * k));
                text = new Label { Text = Lang.T("Ищу рядом iPhone и iPad, около 12 секунд...") + "\n" + Lang.T("Держите телефон разблокированным рядом с компьютером."), Left = (int)(12 * k), Top = (int)(12 * k), Width = (int)(396 * k), Height = (int)(66 * k), UseMnemonic = false };
                var bar = new ProgressBar { Style = ProgressBarStyle.Marquee, Left = (int)(12 * k), Top = (int)(82 * k), Width = (int)(396 * k), Height = (int)(14 * k) };
                stop = new Button { Text = "Отмена", Left = (int)(248 * k), Top = (int)(110 * k), Width = (int)(160 * k), Height = (int)(27 * k) };
                stop.Click += delegate { Quit(got.Count > 0 ? got : null); }; KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Quit(null); };
                Controls.AddRange(new Control[] { text, bar, stop }); Theme.Apply(this);
                Rectangle o = owner.Bounds; StartPosition = FormStartPosition.Manual; Location = new Point(o.Left + (o.Width - Width) / 2, o.Top + (o.Height - Height) / 2);
            }
            void Quit(List<string> all) { if (said) return; said = Stop = true; end(all); }
            public void Tell(int n, int of, List<string> found)
            {
                if (IsDisposed || said) return; got = found;
                text.Text = Lang.F("Спрашиваю модель: {0} из {1}, до 30 секунд на каждое устройство...", n, of) + "\n" + (found.Count > 0 ? Lang.F("Ответили: {0}", string.Join(", ", found)) : Lang.T("Держите телефон разблокированным рядом с компьютером."));
                stop.Text = Lang.T(found.Count > 0 ? "Хватит, выбрать" : "Отмена");
            }
            protected override void OnFormClosing(FormClosingEventArgs e) { base.OnFormClosing(e); if (e.Cancel || Gone) return; Gone = true; Quit(null); }      // крестик - тоже отмена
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
            ToolStripMenuItem yes = Item("Да, это " + Kind.Agree(d, shown), delegate { if (!still()) Answer(d); else if (row != null) Told(d, row, row); else Confirm(d); }); yes.Image = VoteIcon(true); if (row != null) { string part = People.Part(d, row); if (part != "") yes.ToolTipText = Lang.F("Так ответили люди с похожими устройствами: {0}.", part); } m.Add(yes);
            Answers.Note more = Asks ? Answers.Wants(d) : null; bool bare = row == null && other.Count == 0 && more == null;      // more - варианты есть у сервера, их ещё не спрашивали
            ToolStripMenuItem no = Item(bare ? "Нет, это другое..." : "Нет, это другое", null); no.Image = VoteIcon(false); m.Add(no);
            if (bare) { no.Click += delegate { Answer(d); }; return; }
            Action fill = () =>
            {
                foreach (ToolStripItem x in no.DropDownItems.Cast<ToolStripItem>().ToList()) x.Dispose();
                foreach (string[] x in other) { string[] pick = x; no.DropDownItems.Add(Item(People.Shown(d, pick), delegate { if (still()) Told(d, row, pick); })); }
                if (more != null) no.DropDownItems.Add(new ToolStripMenuItem("Спрашиваю общую базу KDG...") { Enabled = false });
                no.DropDownItems.Add(Item("Впишу сам...", delegate { Answer(d, still() ? row : null); }));
                if (row != null) no.DropDownItems.Add(Item("Точно не это, а что это, не знаю", delegate { if (still()) Told(d, row, null); }));
            };
            fill(); if (more == null) return; bool sent = false;
            no.DropDownOpening += delegate      // спрашиваем, только когда человек открыл варианты
            {
                if (sent) return; sent = true;
                new Thread(() =>
                {
                    try { Answers.Ask(new List<Answers.Note> { more }, true); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }      // фоновый поток: сбой в нём закрыл бы программу
                    Ui(() => { if (no.IsDisposed) return; more = null; other = People.Others(d, 5); if (row != null) other.RemoveAll(x => People.Same(row, x[1], x[2])); fill(); Theme.Apply(no.DropDown); });
                }) { IsBackground = true, Name = "ask more" }.Start();
            };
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
            while (m.Count > 0) m[0].Dispose();      // Clear только вынул бы пункты, не освободив
            Row row = Current();
            if (row == null) { m.Add(new ToolStripMenuItem("Выберите устройство в таблице") { Enabled = false }); return; }
            Device d = row.D; string ip = d.IpText;
            bool many = Selected().Count > 1;
            var selection = Selected();

            // Порядок - от самого нужного к редкому (Тим 31.12.2026): скопировать, открыть, назвать, проверить, пометить, убрать
            ToolStripMenuItem copy = Item("Копировать", null);
            copy.DropDownItems.Add(Item("IP: " + ip, delegate { Copy(ip); }));
            if (d.Mac != "") foreach (string form in Macs.Forms(d.Mac)) { string x = form; copy.DropDownItems.Add(Item("MAC: " + x, delegate { Copy(x); })); }
            if (d.HostName != "") copy.DropDownItems.Add(Item("Имя: " + d.HostName, delegate { Copy(d.HostName); }));
            copy.DropDownItems.Add(Item("Строки целиком", delegate { CopyRows(); }, "Ctrl+C"));
            m.Add(copy);
            if (row.Share != null) { string s = row.Share; m.Add(Item("Открыть папку " + s, delegate { OpenShare(d, s); }, "Enter")); }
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
            m.Add(Item("Удалённый рабочий стол (RDP)", delegate { Start(Sys("mstsc.exe"), "/v:" + ip); }));
            if (d.Ports.Contains(22)) m.Add(Item("Вход по SSH...", delegate { Ssh(d); }));
            m.Add(new ToolStripSeparator());
            if (!many && row.Share == null) m.Add(Item("Всё об этом устройстве", delegate { OpenCard(d, true); }));
            if (!many && d.Doubt) AddYesNo(m, d);
            m.Add(Item("Моё название, место и комментарий...", delegate { EditName(); }, "F2"));
            if (many) m.Add(Item("Место для выбранных...", delegate { SetPlace(); }));
            m.Add(Item(YesText(d), delegate { Answer(d); }, "F4"));
            if (!many && (d.Answered ? (d.Brand == "Apple" || d.Brand == "") && d.Model == "" && (d.What == "Смартфон" || d.What == "Планшет") : System.Text.RegularExpressions.Regex.IsMatch(Kind.Guess(d), "iPhone|iPad"))) m.Add(Bold(Item("Узнать модель по Bluetooth...", delegate { AskApple(d); })));
            ToolStripMenuItem inv = Item("Расследовать: что это?", delegate { Investigate(); }, "F3"); inv.Enabled = scanner == null; m.Add(inv);
            m.Add(new ToolStripSeparator());
            ToolStripMenuItem re = Item("Проверить ещё раз", delegate { Rescan(); }); re.Enabled = scanner == null; m.Add(re);
            m.Add(Item("Ping без остановки", delegate { Start(Sys("cmd.exe"), "/k ping -t " + ip); }));
            m.Add(Item("Трассировка (tracert)", delegate { Start(Sys("cmd.exe"), "/k tracert -d " + ip); }));
            if (!many && row.Share == null) { ToolStripMenuItem quality = Item(Quality.Menu, delegate { ShowQuality(d); }); quality.Enabled = scanner == null && !Kind.IsSelf(d); m.Add(quality); }
            ToolStripMenuItem wol = Item(many ? "Разбудить выбранные (WoL)" : "Разбудить (WoL)", delegate { WakeSelected(); });
            wol.Enabled = Selected().Any(x => !x.Remote && x.Mac != "");
            m.Add(wol);
            m.Add(new ToolStripSeparator());
            var star = Item(ImportantWatch.Star, delegate { ToggleImportant(selection); });
            star.Checked = selection.All(x => x.Important);
            m.Add(star);
            var marks = Item("Метка", null);
            foreach (DeviceMark mark in Enum.GetValues(typeof(DeviceMark)))
            {
                var choice = Item(Inventory.Marks[(int)mark], delegate { SetMark(selection, mark); });
                choice.Checked = selection.All(x => x.Mark == mark);
                marks.DropDownItems.Add(choice);
            }
            m.Add(marks);
            m.Add(Item("Когда появлялось в сети...", delegate { Theme.Say(this, Visits.Text(d), d.CustomName != "" ? d.CustomName : d.IpText, MessageBoxButtons.OK, MessageBoxIcon.Information); }));
            if (d.Mac != "") m.Add(Item("Определить по MAC...", delegate { LookupMac(Macs.Show(d.Mac)); }));
            m.Add(new ToolStripSeparator());
            // Пункт виден у любого устройства (Тим 31.12.2026): где команда невозможна, она серая, а последняя строка объясняет, что для неё нужно
            ToolStripMenuItem off = Item("Выключить или перезагрузить", null); bool can = CanPower(d);
            off.DropDownItems.Add(Item("Выключить через минуту...", delegate { Power(d, "/s"); })); off.DropDownItems.Add(Item("Перезагрузить через минуту...", delegate { Power(d, "/r"); })); off.DropDownItems.Add(Item("Отменить", delegate { Power(d, "/a"); }));
            foreach (ToolStripItem x in off.DropDownItems) x.Enabled = can;
            off.DropDownItems.Add(new ToolStripSeparator()); off.DropDownItems.Add(Item("Что для этого нужно...", delegate { Theme.Say(this, PowerNeeds, "Выключить или перезагрузить", MessageBoxButtons.OK, MessageBoxIcon.Information); }));
            m.Add(off);
            m.Add(Item("Удалить из списка", delegate { DeleteSelected(); }, "Del"));
        }

        void ShowSecurity(SecurityView view) { using (var w = new SecurityForm(Font, Icon, k, view)) w.ShowDialog(this); }
        void CheckSecurity() { ShowSecurity(new SecurityView(devices, () => Recent())); }
        void ToggleFolders() { if (AnyOpen) CollapseShares(); else ReadShares(rows.Select(r => r.D).Distinct().ToList()); }
        void ShowWhy() { using (var w = new WhyForm(Font, Icon, k) { Near = () => Around.From(devices, Recent(), cbNet.SelectedItem as Adapter) }) w.ShowDialog(this); }
        void ShowQuality(Device d)
        {
            if (!Here(d)) return;
            using (var w = new QualityForm(Font, Icon, k, Story.Name(d), d.Ip, Quality.Gate(d, cbNet.SelectedItem as Adapter), () => scanner != null, NetGuard(), Road(d))) w.ShowDialog(this);
        }
        Func<string[]> Road(Device d) { var a = cbNet.SelectedItem as Adapter; return () => Quality.Road(d, a); }
        /// <summary>Видели ли устройство в этой сети после последней смены: строка из прежней сети может указывать на чужой адрес.</summary>
        bool Here(Device d) { if (NetworkData.Here(d, cbNet.SelectedItem as Adapter)) return true; Warn("Сначала выполните сканирование или нажмите F3."); return false; }
        /// <summary>Сменилось ли подключение с этой минуты. Можно спрашивать из любого потока.</summary>
        Func<bool> NetGuard() { var a = cbNet.SelectedItem as Adapter; uint mine = a == null ? 0 : a.Ip; LinkWatch.Look(); int was = turn, since = LinkWatch.Turn; return () => turn != was || LinkWatch.Lost(mine, since); }
        void Teach(string topic) { using (var h = new SnmpHelp(Font, Icon, k, "", topic)) h.ShowDialog(this); }
        static string Sys(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }

        internal void AboutUs() { Start(App.AboutUs, ""); }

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

        CancellationTokenSource waking;
        async void StartWake(WakeCheck check)
        {
            if (waking != null) waking.Cancel();
            using (var run = new CancellationTokenSource())
            {
                waking = run;
                await check.Run(text =>
                {
                    if (waking == run) lbStatus.Text = text;
                }, run.Token);
                if (waking == run) waking = null;
            }
        }

        void WakeSelected() { StartWake(new WakeCheck(Selected())); }

        void WakeByMac()
        {
            string[] v = AskAbout(this, "Разбудить по MAC", new[] { "MAC устройства:" }, new[] { "" }, x => Net.ParseMac(x[0]) == null ? "MAC: 12 знаков, например 3C-7C-3F-00-11-22" : null, "MAC: 12 знаков, например 3C-7C-3F-00-11-22", null);
            if (v == null) return;
            StartWake(WakeCheck.ByMac(memory, Net.ParseMac(v[0])));
        }

        static string YesText(Device d) { return Base.YesText(d); }

        // Ответ человека, что это за устройство. Запоминается по MAC, как и имя
        /// <summary>"Да" у догадки: записать её как ответ без окна; если чего-то не хватает или есть сомнение - то же окно, что "Да, это оно..."</summary>
        void Confirm(Device d)
        {
            string what, brand, model;
            if (!QuickAnswer(d, out what, out brand, out model)) { Answer(d); return; }
            string[] had = Inventory.Had(d); foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac).ToList()) if (Inventory.Takes(x, d, had)) { x.What = what; x.Brand = brand; x.Model = model; }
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
            bool apple = System.Text.RegularExpressions.Regex.IsMatch(lib ? shown : g, @"\biP(hone|ad)\b");      // iPhone и iPad - всегда Apple, даже если слова Apple в строке нет
            string[] self = lib ? null : Kind.SelfModel(d); if (self != null && shown.IndexOf(self[1], StringComparison.OrdinalIgnoreCase) >= 0) { brand = self[0]; model = self[1]; }
            if (!lib && model == "") { string b = apple ? "Apple" : Base.BrandOf(d.Vendor); if (b != "" && (apple || shown.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0)) brand = b; }
            if (brand != "" && !(apple && brand == "Apple") && shown.IndexOf(brand, StringComparison.OrdinalIgnoreCase) < 0) brand = model = "";
            if (model != "" && (shown.IndexOf(model, StringComparison.OrdinalIgnoreCase) < 0 || Base.Check(model, brand, d) != "")) return false;
            return true;
        }

        /// <summary>false - человек передумал</summary>
        bool Answer(Device d, string[] was = null)
        {
            string tag = Near.TagFor(d);      // сеть, где начали исправлять: пока человек печатает, компьютер может перейти в другую
            string[] had = Inventory.Had(d); string nameWas = d.CustomName;
            using (var f = new AnswerForm(d, memory, Font, k))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                foreach (Device x in memory.Union(new[] { d }).Where(x => x == d || d.Mac != "" && x.Mac == d.Mac))
                {
                    bool takes = Inventory.Takes(x, d, had);      // ответ другой строки этого MAC не заменяем (Джон 1389 C17)
                    if (f.Cleared) { if (takes) x.What = x.Brand = x.Model = ""; continue; }
                    if (takes) { x.What = f.What; x.Brand = f.Brand; x.Model = f.Model; } if (f.MineChanged && (x == d || Inventory.Follows(x.CustomName, nameWas))) x.CustomName = f.Mine;      /* название - только если человек его изменил, и у выбранной строки тоже (Джон 195 C13, 1387, 1388 C14) */
                }
            }
            int stamp = Settings.Stamp(set.Refused); d.IsNew = false;      // номер отказа - на момент ответа, до записи списка (Джон 314)
            SaveList(); Rebuild(); SyncBase(); OfferShare(d, was, tag, stamp); return d.Answered;
        }

        // Своя база: записать ответы этого ПК и узнать ответы с других. Папка сетевая, поэтому в фоне
        readonly object baseGate = new object();
        void SyncBase()
        {
            Base.Own(memory); Base.Stale = false; Rebuild();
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
            string[] was = { d.CustomName, d.Place, d.Comment };
            string[] v = AskAbout(over, "Устройство " + (d.Ip == 0 ? Macs.Show(d.Mac) : d.IpText), new[] { "Моё название:", PlaceLabel, "Комментарий:" }, was, null, "", new[] { d });
            if (v == null) return;
            if (d.Mac != "" && !memory.Contains(d) && !memory.Any(x => x.Mac == d.Mac)) memory.Add(d);      // с карты портов: свич его видит, а сканеру оно не ответило
            foreach (Device x in memory)
                if (x == d || (d.Mac != "" && x.Mac == d.Mac))
                {
                    // каждое поле - только если человек его изменил: правка комментария не стирает название другой строки того же MAC (Джон 1388 C15)
                    bool me = x == d;      // другой строке MAC - только если её значение было таким же (Джон 1390 C21)
                    if (v[0].Trim() != was[0].Trim() && (me || Inventory.Follows(x.CustomName, was[0]))) x.CustomName = v[0].Trim(); if (v[1].Trim() != was[1].Trim() && (me || Inventory.Follows(x.Place, was[1]))) x.Place = v[1].Trim(); if (v[2].Trim() != was[2].Trim() && (me || Inventory.Follows(x.Comment, was[2]))) x.Comment = v[2].Trim();
                }
            d.IsNew = false;
            SaveList(); Rebuild();
        }

        const string PlaceLabel = "Место (этаж, комната):";
        /// <summary>Одно место сразу нескольким: "2-й этаж", "бойлерная".</summary>
        DeviceMark? markFilter;
        void SetMark(IEnumerable<Device> selection, DeviceMark mark)
        {
            foreach (Device d in Inventory.Related(memory, selection)) d.Mark = mark;
            SaveList(); Rebuild();
        }

        void SetPlace() { SetPlace(Selected()); }
        internal void SetPlace(List<Device> t)      // список - для теста
        {
            if (t.Count == 0) return;
            bool same = t.All(d => d.Place == t[0].Place);
            string[] v = AskAbout(this, "Место для выбранных: " + t.Count, new[] { PlaceLabel }, new[] { same ? t[0].Place : "" }, null, "", t);
            if (v == null || !same && v[0].Trim() == "") return;      // места были разные и поле оставлено пустым - ничего не меняем (Джон 1391)
            var old = t.ToDictionary(d => d, d => d.Place);      // невыбранная строка того же MAC - только если её место было таким же (Джон 1390 C19)
            foreach (Device d in t) foreach (Device x in memory) if (x == d || d.Mac != "" && x.Mac == d.Mac && !old.ContainsKey(x) && Inventory.Follows(x.Place, old[d])) x.Place = v[0].Trim();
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
        int[] VisibleColumns()
        {
            return list.Columns.Cast<ColumnHeader>().Where(c => c.Width > 0).OrderBy(c => c.DisplayIndex).Select(c => c.Index).ToArray();
        }

        string ScreenText(Device d, int c) { return DisplayText(d, c, OnScreen(c, Cell(d, c), d)); }

        string RowsText(IEnumerable<Device> items)
        {
            var columns = VisibleColumns();
            return string.Join("\r\n", items.Select(d => string.Join("\t", columns.Select(c => ScreenText(d, c)))));
        }

        void CopyRows()
        {
            List<Device> t = Selected();
            if (t.Count > 0) Copy(RowsText(t));
        }

        // ---------- файлы ----------
        NetworkReport CurrentReport()
        {
            var columns = VisibleColumns();
            var items = rows.Where(r => r.Share == null).Select(r => r.D).ToList();
            return new NetworkReport(cbNet.SelectedItem as Adapter, set.Compact, columns, items,
                ScreenText, Recent(), warnings.Rules, dropped ? null : completed);
        }

        void SavePdf()
        {
            using (var dlg = new SaveFileDialog { Filter = "PDF (*.pdf)|*.pdf", DefaultExt = "pdf", AddExtension = true,
                Title = Lang.T(NetworkReport.Title), FileName = Lang.T("Сеть") + " " + Dates.File(DateTime.Now) + ".pdf" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    CurrentReport().Save(dlg.FileName);
                    lbStatus.Text = "Сохранено: " + dlg.FileName;
                }
                catch (Exception ex) { Warn("Файл не сохранён:\n" + ex.Message); }
            }
        }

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
        string[] Ask(Form over, string title, string[] labels, string[] values, Func<string[], string> check, params CheckBox[] extra) { return AskAbout(over, title, labels, values, check, "", null, extra); }
        /// <summary>hint - что писать, строкой под полями; у места свой пример. about - о каких устройствах речь: слева от кнопок, полный список в подсказке.</summary>
        string[] AskAbout(Form over, string title, string[] labels, string[] values, Func<string[], string> check, string hint, IList<Device> about, params CheckBox[] extra)
        {
            using (var tip = new ToolTip { AutoPopDelay = Hold.Long })
            using (var f = new Form { Text = title, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink })
            {
                var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding((int)(10 * k)) };
                var boxes = new List<TextBox>(); int row = 0;
                Action<string, int> faint = (s, at) => t.Controls.Add(new Label { Name = "hint", Text = Lang.T(s), Tag = Theme.Raw, AutoSize = true, MaximumSize = new Size((int)(330 * k), 0), UseMnemonic = false, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, (int)(4 * k)) }, 1, at);
                for (int i = 0; i < labels.Length; i++)
                {
                    t.Controls.Add(new Label { Text = labels[i], AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
                    var b = new TextBox { Text = values[i], Width = (int)(330 * k), AccessibleName = labels[i] };
                    if (labels[i] == PlaceLabel)
                    {   // уже введённые места подсказываются: одно и то же место должно писаться одинаково
                        b.AutoCompleteCustomSource.AddRange(memory.Select(d => d.Place).Where(x => x != "").Distinct().ToArray());
                        b.AutoCompleteSource = AutoCompleteSource.CustomSource; b.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
                    }
                    boxes.Add(b); t.Controls.Add(b, 1, row++); if (labels[i] == PlaceLabel) faint(Inventory.PlaceHint, row++);
                }
                if (hint != "") faint(hint, row++);
                foreach (CheckBox c in extra) { c.AutoSize = true; t.Controls.Add(c, 0, row); t.SetColumnSpan(c, 2); row++; }
                var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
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
                if (about == null || about.Count == 0) { t.Controls.Add(p, 0, row); t.SetColumnSpan(p, 2); }
                else
                {
                    var foot = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
                    foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                    var who = new Label { Name = "about", Text = Inventory.Who(about, 5), Tag = Theme.Raw, AutoSize = true, MaximumSize = new Size((int)(300 * k), 0), UseMnemonic = false, Anchor = AnchorStyles.Left, Margin = new Padding(3, (int)(4 * k), 3, 3) };
                    if (about.Count > 5) tip.SetToolTip(who, Inventory.Who(about, 40));
                    foot.Controls.Add(who, 0, 0); foot.Controls.Add(p, 1, 0); t.Controls.Add(foot, 0, row); t.SetColumnSpan(foot, 2);
                }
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
            Theme.Say(this, App.Title + " " + App.Version + "\n\nПрограмма кипрской компании KDG Gold, " + App.Site + "\nОрганизатор: Дмитрий Калиниченко\n\nБесплатна и для дома, и для бизнеса: на любом числе компьютеров, без регистрации.\nЛицензия Apache 2.0, без гарантий. У общей базы KDG свои условия: DATABASE-TERMS.md на странице программы.\n\n# Портативная или установленная\n\nПортативная работает без прав администратора, а открыть порт в брандмауэре Windows можно только с ними. Поэтому она находит все устройства, но не видит, кто подключается к сети прямо сейчас и кто раздаёт в ней адреса: эти сообщения приходят на закрытые порты. Зато она ничего не меняет в Windows и хранит настройки в папке рядом с собой, её можно носить на флешке. Не понадобилась - удалите папку.\n\n" + Setup.Firewall + "\n\nСама программа после установки работает с обычными правами. Плюс ярлыки и один список устройств для всех пользователей компьютера.\n\n# Если решите удалить\n\nМы сами не любим, когда программы оставляют тонны мусора в реестре и в служебных файлах. Поэтому уделили этому особое внимание, прежде всего для самих себя: по чистоте после удаления установленная версия максимально приближена к портативной.\n\nУдалите сканер как любую программу, в параметрах Windows (в Windows 7 - в панели управления). Он уберёт за собой всё: файлы, настройки, ярлыки, свои записи в реестре, правила брандмауэра и служебную задачу. И даже то, что записала о нём сама Windows: счётчики запусков, файлы Prefetch и отчёты о сбоях. Останутся только записи в журнале событий Windows и её список фоновой активности, который она чистит сама. Если другой пользователь компьютера не вошёл в систему, в его части реестра останутся заметки Windows о сканере. Список устройств с вашими названиями перед удалением можно сохранить.\n\n# Подпись\n\nНастоящая программа подписана: правая кнопка по файлу > Свойства > Цифровые подписи > " + App.Signer + ". Если подписи нет или имя другое, это подделка.\n\n# Что программа делает в сети\n\nЧтобы узнать устройство, читает в вашей сети то, что оно показывает любому: имя, заглавную страницу, сертификат. Имена спрашивает и у DNS-сервера, который настроен на этом компьютере. Пароли не подбирает.\n\nПока открыта, слушает, кто просит адрес у роутера, а при запуске и сканировании спрашивает, кто в сети раздаёт адреса. Когда вы открываете список общих папок, Windows предъявляет устройству вашу учётную запись.\n\n# Ваши данные\n\nЕсли вы не подключили общую базу KDG и не отвечаете на вопросы о моделях, сведения об устройствах вашей сети сама никуда не отправляет. Раз в день скачивает с нашего сайта небольшой открытый файл: номер базы, способы узнавания и известие о новой версии. Кроме этого, в интернет обращается, только когда вы обновляете базу производителей (скачивает её с сайта IEEE), проверяете, есть ли новая версия, отправляете нам сообщение или ответ в общую базу, или включили автоматические отчёты о сбоях. Поиск по MAC открывает браузер и передаёт только начало адреса.\n" + Lang.T(Why.Title) + " - " + Lang.T(Why.Notice) + "\nЕсли вы подключили общую базу, спрашивает наш сервер об устройствах, которых нет во встроенных списках: отправляет первые 6 знаков MAC-адреса, открытые порты и службы. Ваши \"да\" и \"нет\" о моделях уходят сразу.\n" + Lang.T("За ответ сервер выдаёт талон участника: в нём только срок и подпись сервера, у всех, кто получил его в тот же день, он одинаковый.") + "\n\nСписок устройств и имён:\n" + Store.FileName +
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
                case Keys.Control | Keys.I: ShowWhy(); return true;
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
            if (args.Length > 0 && string.Equals(args[0], "/mcp", StringComparison.OrdinalIgnoreCase)) return McpServer.MainLoop();
            // Без этого первый же запрос к устройству в сети заставляет Windows искать прокси-сервер и оставить в реестре две
            // записи о программе (Tracing). Прокси нужен только для интернета, там он указан отдельно
            System.Net.WebRequest.DefaultWebProxy = null;
            string key = args.Length == 0 ? "" : args[0].ToLowerInvariant(); bool quiet = args.Skip(1).Any(x => x.ToLowerInvariant() == "/quiet");
            if (key == "/install" || key == "/uninstall-run") Lang.Use(args.Where(x => x.StartsWith(Setup.Tongue)).Select(x => x.Substring(Setup.Tongue.Length)).FirstOrDefault());
            if (key == "/install") return Setup.Install(quiet, args.Any(x => x.ToLowerInvariant() == "/close"));
            if (key == "/check" && args.Length == 2) return Setup.Check(args[1]);      // установка проверяет, что новый файл запускается
            if (key == "/uninstall-run") return Setup.Remove(quiet, args.Any(x => x.ToLowerInvariant() == "/keep"));
            // Без окна: KDG_Gold_Scanner.exe /scan файл.csv|файл.html [от до]
            if (args.Length >= 2 && args[0].ToLowerInvariant() == "/scan") { string old = ""; try { old = Setup.OldNet(); } catch (Exception) { } return old != "" ? 1 : ScanToFile(args); }      // без окна: при старом .NET только код ошибки
            if (args.Length == 1 && args[0].ToLowerInvariant() == "/access") return Access.Guard();      // запускает только задача Windows
            Feedback.Early();
            try { Lang.Use(Settings.Load().Lang); } catch (Exception) { Lang.Use(""); }      // до первого окна и до русских надписей в полях классов
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (key == "/uninstall") return Setup.Uninstall();      // удалить можно и при старом .NET (Джон 237)
            string net = ""; try { net = Setup.OldNet(); } catch (Exception) { }
            if (net != "") { MessageBox.Show(Lang.T(net), App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return 1; }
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
            Kind.Refresh(); Kind.VmNameOf = VmHere.Name; VmHere.Refresh(null);      // 1.39: и без окна "виртуальная машина, на этом ПК"
            var st = Settings.Load(); People.Off = !st.BaseOn; People.At = st.ShareUrl; var local = Net.Adapters(); var home = local.FirstOrDefault();
            var sc = new Scanner(st) { Plan = ScanPlan.ForRange(ips, home, local, null, st) };
            sc.Found += r => { lock (found) found[r.Ip] = r; };
            sc.Finished += s => done.Set();
            sc.Start(ips);
            done.WaitOne();
            List<Device> known;
            string note;
            try { known = Store.LoadMain(out note); } catch (Exception) { known = new List<Device>(); }
            var rows = found.Values.OrderBy(r => r.Ip).Select(r =>
            {
                Device k = known.FirstOrDefault(x => r.Mac != "" ? x.Mac == r.Mac : x.Mac == "" && x.Ip == r.Ip && !string.IsNullOrEmpty(r.HostName) && string.Equals(x.HostName, r.HostName ?? "", StringComparison.OrdinalIgnoreCase));      // за роутером MAC не виден: если устройство теперь зовётся иначе или не назвалось, это может быть уже другое
                var result = new Device
                {
                    Ip = r.Ip, Mac = r.Mac, Ping = r.Ping, Lag = r.Lag, HostName = r.HostName ?? "", Ports = r.Ports ?? new List<int>(), AppleHint = r.AppleHint, WsdPc = r.WsdPc, TvPorts = r.TvPorts, Says = r.Says, SaysModel = r.SaysModel, SaysFrom = r.SaysFrom, SaysAlso = r.SaysAlso, Services = r.Services, Web = r.Web, Ttl = r.Ttl, Odd = r.Odd ?? new List<int>(),
                    Online = true, LastSeen = DateTime.Now, CustomName = k == null ? "" : k.CustomName, Comment = k == null ? "" : k.Comment, Place = k == null ? "" : k.Place, FirstSeen = k == null ? DateTime.MinValue : k.FirstSeen
                };
                if (k != null) Inventory.Copy(result, k);
                sc.Plan.Mark(result, home);
                return result;
            }).ToList();
            Base.Own(rows);      // спор по MAC - по всем результатам прохода до записи CSV/HTML (Джон 198 C31)
            Export.Write(args[1], rows);
            return 0;
        }
    }
}
