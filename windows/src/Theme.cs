// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Оформление. Светлая схема - обычный вид Windows, в неё не вмешиваемся. В тёмной фон выбирает человек,
// остальные цвета считаются от фона так, чтобы текст читался на любом.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace KdgNetScanner
{
    public static class Theme
    {
        /// <summary>Шрифт окон: системный, для китайского - с нужными иероглифами того же размера.</summary>
        public static Font Base { get { Font f = SystemFonts.MessageBoxFont; return Lang.Face == "Segoe UI" ? f : new Font(Lang.Face, f.SizeInPoints); } }
        public static bool Dark;
        public static readonly object Raw = new object();      // метка списка, строки которого - данные человека: не переводить
        public static readonly Color Usual = Color.FromArgb(0x22, 0x27, 0x2E);      // тёмный серо-синий: не чёрный и не зелёный, мягкий для глаз (решение Тима 15.12)
        static Color back = Usual;
        public static Color Back { get { return Dark ? back : SystemColors.Window; } }
        public static Color Panel, Text, Muted, Line, Hover, Select, SelectText, Bad, NewRow, NewText, Play, Stop, Caption, CaptionOff, Edge, Warm;

        static Theme() { Set(false, Usual); }

        public static void Set(bool dark, Color c)
        {
            Dark = dark; back = c = Color.FromArgb(c.R, c.G, c.B);
            // Заголовок и рамка должны быть видны и на чёрном, и на белом соседнем окне, и на своём фоне
            Caption = Color.FromArgb(58, 110, 165);
            for (double t = 0.15; dark && t < 1 && Contrast(Caption, c) < 1.7; t += 0.15) Caption = Mix(Color.FromArgb(58, 110, 165), Best(c), t);
            CaptionOff = Mix(Caption, Color.FromArgb(118, 118, 118), 0.65); Edge = Mix(Caption, Color.FromArgb(128, 128, 128), 0.5);
            if (!dark)
            {
                Panel = SystemColors.MenuBar; Text = SystemColors.WindowText; Muted = SystemColors.GrayText; Line = Color.FromArgb(185, 185, 185); Hover = SystemColors.Highlight;
                Select = SystemColors.Highlight; SelectText = SystemColors.HighlightText; Bad = Color.Firebrick; NewRow = Color.LightYellow; NewText = SystemColors.WindowText; Warm = Color.FromArgb(160, 76, 0); Play = Color.Green; Stop = Color.Firebrick;
                return;
            }
            Text = Best(c);
            bool white = Text.R > 128;
            // Полосы меню чуть отличаются от таблицы. На среднем фоне уходим от цвета текста, чтобы он не потерял чёткость
            Color away = white ? Color.Black : Color.White;
            Panel = Light(c) < 0.05 ? Mix(c, Color.White, 0.08) : Mix(c, away, 0.12);
            Muted = Read(Mix(Text, c, 0.35), Contrast(Text, Panel) < Contrast(Text, c) ? Panel : c, 4.2); Line = Mix(c, Text, 0.3); Hover = Mix(Panel, Text, 0.2);      // линия 0.3: сетка таблицы видна и на очень тёмном фоне
            Select = Mix(c, white ? Color.FromArgb(0, 110, 215) : Color.FromArgb(120, 190, 255), 0.65); SelectText = Best(Select);
            Bad = Read(white ? Color.FromArgb(255, 120, 115) : Color.FromArgb(150, 10, 10), c, 4.5);
            Warm = Read(white ? Color.FromArgb(235, 150, 60) : Color.FromArgb(120, 55, 0), c, 4.5);
            NewRow = Mix(c, Color.FromArgb(255, 205, 40), 0.22); NewText = Best(NewRow);
            Play = Read(Color.FromArgb(60, 190, 80), Panel, 3); Stop = Read(Color.FromArgb(230, 75, 70), Panel, 3);
        }

        public static string ToText(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }
        public static Color Parse(string s)
        {
            int v;
            return s != null && s.Length == 7 && s[0] == '#' && int.TryParse(s.Substring(1), System.Globalization.NumberStyles.AllowHexSpecifier, null, out v) ? Color.FromArgb(v >> 16 & 255, v >> 8 & 255, v & 255) : Usual;
        }

        /// <summary>Огоньки и светодиод приглушены: по выбору человека, а сами - в тёмном оформлении.</summary>
        public static int Glow; public static bool Dim { get { return Glow == 2 || Glow != 1 && Dark; } }
        public static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
        static double Lin(int v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        static double Light(Color c) { return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B); }
        /// <summary>Контраст по WCAG: 1 - не видно, 21 - чёрное на белом, для текста нужно от 4,5.</summary>
        public static double Contrast(Color a, Color b) { double x = Light(a) + 0.05, y = Light(b) + 0.05; return x > y ? x / y : y / x; }
        public static Color On(Color bg) { return Best(bg); }
        static Color Best(Color bg)
        {
            Color soft = Color.FromArgb(230, 230, 230), dark = Color.FromArgb(20, 20, 20);
            if (Contrast(soft, bg) >= 7) return soft;
            if (Contrast(dark, bg) >= 7) return dark;
            return Contrast(Color.White, bg) >= Contrast(Color.Black, bg) ? Color.White : Color.Black;
        }
        static Color Read(Color c, Color bg, double need)
        {
            Color to = Best(bg);
            for (double t = 0; t < 1; t += 0.1) { Color x = Mix(c, to, t); if (Contrast(x, bg) >= need) return x; }
            return to;
        }

        /// <summary>Синий цвет ссылки, читаемый на этом фоне.</summary>
        public static Color Link(Color bg) { return SystemInformation.HighContrast ? SystemColors.HotTrack : Read(Best(bg).R > 128 ? Color.FromArgb(110, 180, 255) : Color.FromArgb(0, 90, 200), bg, 4.5); }

        // ---------- применение к окну ----------
        class Was { public Color Back, Fore; public BorderStyle Border; public FlatStyle Flat; public bool Visual, Grid; }
        static readonly ConditionalWeakTable<Control, Was> was = new ConditionalWeakTable<Control, Was>();

        // Письмо справа налево: всё, что стояло слева, встаёт справа. Таблицы, адреса и выпадающие списки остаются как были: в них цифры и латиница
        static readonly ConditionalWeakTable<Control, object> turned = new ConditionalWeakTable<Control, object>();
        static void Order(Control c, List<KeyValuePair<Control, Control[]>> l)
        {
            if (c is ToolStrip || c is SplitContainer == false && c.Controls.Count == 0) return;
            if (!(c is SplitContainer)) l.Add(new KeyValuePair<Control, Control[]>(c, c.Controls.Cast<Control>().ToArray()));
            foreach (Control x in c.Controls) Order(x, l);
        }
        static void Turn(Control c)
        {
            foreach (Control x in c.Controls)
            {
                var tb = x as TextBox;
                if (x is ListView || x is ComboBox || x is NumericUpDown || tb != null && !tb.Multiline) x.RightToLeft = RightToLeft.No;
                if (!(c is TableLayoutPanel) && !(c is FlowLayoutPanel) && !(c is SplitContainer))      // эти зеркалят сами
                {
                    if (x.Dock == DockStyle.Left) x.Dock = DockStyle.Right;
                    else if (x.Dock == DockStyle.Right) x.Dock = DockStyle.Left;
                    else if (x.Dock == DockStyle.None)
                    {
                        AnchorStyles a = x.Anchor, side = a & (AnchorStyles.Left | AnchorStyles.Right); int left = c.ClientSize.Width - x.Right;
                        if (side == AnchorStyles.Left) x.Anchor = a & ~AnchorStyles.Left | AnchorStyles.Right; else if (side == AnchorStyles.Right) x.Anchor = a & ~AnchorStyles.Right | AnchorStyles.Left;
                        x.Left = left;
                    }
                }
                var ts = x as ToolStrip;
                if (x is StatusStrip) ((StatusStrip)x).SizingGrip = false;      // с уголком Windows рисует эту строку вверх ногами
                if (ts != null) { foreach (ToolStripControlHost h in ts.Items.OfType<ToolStripControlHost>()) if (h is ToolStripTextBox || h is ToolStripComboBox) h.RightToLeft = RightToLeft.No; }
                else if (!(x is ListView) && !(x is ComboBox) && !(x is NumericUpDown)) Turn(x);
            }
        }
        /// <summary>Чем рисовать строку: справа налево только ту, где есть иврит.</summary>
        public static TextFormatFlags Dir(string s) { return Lang.Right(s) ? TextFormatFlags.RightToLeft : 0; }

        public static void Apply(Control c)
        {
            object done;
            if (Lang.Code != "ru") Words(c); else Narrow(c);      // надписи окна; изменённые потом переводятся подпиской на изменение, остальное - там, где пишут
            if (Lang.Rtl && (c is Form || c is ToolStrip) && !turned.TryGetValue(c, out done)) {
                turned.Add(c, c); var order = new List<KeyValuePair<Control, Control[]>>(); Order(c, order);
                c.RightToLeft = RightToLeft.Yes; Turn(c);
                foreach (var p in order) for (int i = 0; i < p.Value.Length; i++) if (p.Key.Controls.Contains(p.Value[i])) p.Key.Controls.SetChildIndex(p.Value[i], i);      // Windows при повороте пересоздаёт элементы и путает их порядок, а от него зависит, кто к какому краю прижат
            }
            if (c is Form) Frame.Attach((Form)c);
            if (Dark) Remember(c);      // сначала запомнить всё окно: цвет вложенных элементов берётся от внешних
            Paint(c); Hold.Keep(c);
        }

        /// <summary>Перевод надписей окна по русскому тексту. Поля ввода не трогаем: там данные человека.</summary>
        public static void Words(Control c)
        {
            bool first = Hook(c);
            if (!(c is TextBoxBase) && !(c is ListControl) && !(c is NumericUpDown) && !ReferenceEquals(c.Tag, Raw))
            {
                c.Text = Lang.T(c.Text);
                if (first && !(c is LinkLabel)) c.TextChanged += Again;      // надпись, которую программа меняет потом; у ссылок места ссылок считает сам код
            }
            c.AccessibleName = Lang.T(c.AccessibleName);
            var lc = c as ListControl;
            if (lc != null && first && !ReferenceEquals(c.Tag, Raw) && !(c is ComboBox && ((ComboBox)c).DropDownStyle != ComboBoxStyle.DropDownList))
            { lc.FormattingEnabled = true; lc.Format += (s, e) => { if (e.Value is string) e.Value = Lang.T((string)e.Value); }; }      // строки списков: в данных остаётся русский
            var ts = c as ToolStrip;
            if (ts != null) { Words(ts.Items); if (first) ts.ItemAdded += (s, e) => Word(e.Item); }
            if (c.ContextMenuStrip != null) Words(c.ContextMenuStrip);
            if (c is ListView) foreach (ColumnHeader h in ((ListView)c).Columns) h.Text = Lang.T(h.Text);
            foreach (Control x in c.Controls) Words(x);
            if (first) c.ControlAdded += (s, e) => Words(e.Control);
        }
        public static void Words(ToolStripItemCollection items) { foreach (ToolStripItem i in items) Word(i); }
        /// <summary>Подсказка не шире 70 букв: Windows сама переносит строку только у края экрана. Иероглиф занимает две буквы и пробелов между словами не имеет.</summary>
        public static string Fold(string s)
        {
            const int most = 70; if (string.IsNullOrEmpty(s) || s.Length <= most / 2) return s; var all = new List<string>();
            foreach (string one in s.Replace("\r\n", "\n").Split('\n'))
            {
                string left = one.TrimStart(' ');
                while (true)
                {
                    int i = 0, used = 0, gap = 0; for (; i < left.Length; i++) { used += left[i] >= 0x2E80 ? 2 : 1; if (used > most) break; if (left[i] == ' ') gap = i; }
                    if (i == left.Length) break;
                    if (gap < i / 2) { gap = i; while (gap > 0 && !Cut(left, gap)) gap--; if (gap == 0) gap = char.IsLowSurrogate(left[i]) ? i - 1 : i; }      // иероглифы и длинный адрес без пробелов режем по ширине
                    all.Add(left.Substring(0, gap).TrimEnd()); left = left.Substring(gap).TrimStart(' ');
                }
                all.Add(left);
            }
            return string.Join("\n", all.ToArray());
        }
        /// <summary>Можно ли начать новую строку с этого знака: не со знака препинания, не с половины эмодзи и не с его оттенка кожи или продолжения.</summary>
        static bool Cut(string s, int at)
        {
            char c = s[at]; return "，。；：、）」！？\u200D\uFE0F".IndexOf(c) < 0 && s[at - 1] != '\u200D' && !char.IsLowSurrogate(c) && !(c == '\uD83C' && at + 1 < s.Length && s[at + 1] >= '\uDFFB' && s[at + 1] <= '\uDFFF');
        }
        /// <summary>По-русски переводить нечего, но длинные подсказки меню и кнопок тоже надо сузить.</summary>
        static void Narrow(Control c)
        {
            var ts = c as ToolStrip; if (ts != null) { foreach (ToolStripItem i in ts.Items) Narrow(i); if (Hook(ts)) ts.ItemAdded += (s, e) => Narrow(e.Item); }
            if (c.ContextMenuStrip != null) Narrow(c.ContextMenuStrip); foreach (Control x in c.Controls) Narrow(x);
        }
        static void Narrow(ToolStripItem i) { i.ToolTipText = Fold(i.ToolTipText); var d = i as ToolStripDropDownItem; if (d != null) Narrow(d.DropDown); }
        static void Word(ToolStripItem i)
        {
            if (!(i is ToolStripTextBox) && !(i is ToolStripComboBox)) i.Text = Lang.T(i.Text);
            i.ToolTipText = Fold(Lang.T(i.ToolTipText)); i.AccessibleName = Lang.T(i.AccessibleName);
            if (Hook(i) && !(i is ToolStripTextBox) && !(i is ToolStripComboBox)) i.TextChanged += Again;
            var dd = i as ToolStripDropDownItem;
            if (dd != null && dd.HasDropDownItems) Words(dd.DropDown);
            else if (dd != null && Hook(dd.DropDown)) { dd.DropDown.ItemAdded += (s, e) => Word(e.Item); }      // меню, которое строится при открытии
        }
        static void Again(object s, EventArgs e)
        {
            var c = s as Control; if (c != null) { string t = Lang.T(c.Text); if (t != c.Text) c.Text = t; return; }
            var i = s as ToolStripItem; if (i != null) { string t = Lang.T(i.Text); if (t != i.Text) i.Text = t; }
        }
        static readonly ConditionalWeakTable<object, object> hooked = new ConditionalWeakTable<object, object>();
        /// <summary>Первый раз видим этот элемент - подписаться на его изменения можно; второй раз (схему сменили) - уже подписаны.</summary>
        static bool Hook(object o) { object x; if (hooked.TryGetValue(o, out x)) return false; hooked.Add(o, o); return true; }
        static void Remember(Control c)
        {
            Was w;
            if (!was.TryGetValue(c, out w))
            {
                w = new Was { Back = c.BackColor, Fore = c.ForeColor };
                if (c is TextBox) w.Border = ((TextBox)c).BorderStyle;
                if (c is ButtonBase) { w.Flat = ((ButtonBase)c).FlatStyle; w.Visual = ((ButtonBase)c).UseVisualStyleBackColor; }
                if (c is ComboBox) w.Flat = ((ComboBox)c).FlatStyle;
                if (c is ListView) { w.Grid = ((ListView)c).GridLines; w.Border = ((ListView)c).BorderStyle; }
                was.Add(c, w);
            }
            foreach (Control x in c.Controls) Remember(x);
        }

        static void Paint(Control c)
        {
            Was w;
            if (!was.TryGetValue(c, out w)) { if (c is ListView) { DarkList.Attach((ListView)c); Grid.Attach((ListView)c); } foreach (Control x in c.Controls) Paint(x); return; }       // светлую схему не трогаем
            TextBox tb = c as TextBox; ButtonBase bb = c as ButtonBase; ComboBox cb = c as ComboBox; ListView lv = c as ListView; ToolStrip ts = c as ToolStrip; Button bt = c as Button;
            c.SuspendLayout();
            bool field = tb != null || cb != null || lv != null;
            if (ts != null)
            {
                if (Dark) ts.Renderer = new DarkStrip();
                else ts.RenderMode = ToolStripRenderMode.System;
            }
            else if (!(c is ThinBar) && !(c is ColorField) && !(c is TitleBar) && !(c is TabBar) && !(c is MedalRow))
            {
                c.BackColor = !Dark || w.Back == Color.Transparent ? w.Back : field ? Back : bt != null ? Mix(Panel, Text, 0.1) : Panel;
                c.ForeColor = !Dark ? w.Fore : w.Fore == SystemColors.GrayText ? Muted : Text;
            }
            if (tb != null) tb.BorderStyle = Dark ? BorderStyle.FixedSingle : w.Border;
            if (cb != null) cb.FlatStyle = Dark ? FlatStyle.Popup : w.Flat;
            if (cb != null) DarkCombo.Attach(cb);
            if (bt != null)
            {
                bt.FlatStyle = Dark ? FlatStyle.Flat : w.Flat;
                if (Dark) bt.FlatAppearance.BorderColor = Mix(Panel, Text, 0.4); else bt.UseVisualStyleBackColor = w.Visual;
            }
            if (lv != null) { lv.GridLines = !Dark && w.Grid; DarkList.Attach(lv); lv.OwnerDraw = Dark; lv.BorderStyle = Dark ? BorderStyle.None : w.Border; DarkList.Attach(lv); Grid.Attach(lv); }
            if (c is Form || tb != null || lv != null || c is RichTextBox || c is Panel && ((Panel)c).AutoScroll) Native(c);
            foreach (Control x in c.Controls) Paint(x);
            c.ResumeLayout(); c.Invalidate();
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int v, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
        [DllImport("uxtheme.dll", EntryPoint = "#133")] static extern bool AllowDarkModeForWindow(IntPtr h, bool on);

        // Заголовок окна и полосы прокрутки. Функции #133 и #135 есть в Windows 10 с 1903; не вышло - останутся обычными
        static void Native(Control c)
        {
            if (!c.IsHandleCreated) { c.HandleCreated -= Late; c.HandleCreated += Late; return; }
            try
            {
                if (Environment.OSVersion.Version.Build < 18362) return;
                bool on = Dark && Text.R > 128;       // на светлом фоне и полосы прокрутки светлые
                SetPreferredAppMode(on ? 2 : 0); AllowDarkModeForWindow(c.Handle, on);
                int v = on ? 1 : 0;
                if (c is Form) { if (DwmSetWindowAttribute(c.Handle, 20, ref v, 4) != 0) DwmSetWindowAttribute(c.Handle, 19, ref v, 4); }
                else SetWindowTheme(c.Handle, on ? "DarkMode_Explorer" : null, null);
            }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
        }
        static void Late(object s, EventArgs e) { var c = (Control)s; if (Dark || c.GetType() != typeof(TextBox)) Native(c); }

        /// <summary>Сообщение: как обычное окно Windows, но в цветах программы и со своей рамкой.</summary>
        public static DialogResult Say(IWin32Window owner, string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon, Image picture = null, CheckBox tick = null, bool safe = false, bool scroll = false, string sayYes = "Да", string sayNo = "Нет")
        {
            using (var f = new Form { Text = title, Font = Theme.Base, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = owner == null, TopMost = owner == null, StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink })      // без окна-хозяина (установка, удаление) сообщение оставалось за чужими окнами
            {
                float k; using (Graphics g = f.CreateGraphics()) k = g.DpiX / 96f;
                var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding((int)(12 * k)) };
                Icon ic = icon == MessageBoxIcon.Warning ? SystemIcons.Warning : icon == MessageBoxIcon.Question ? SystemIcons.Question : SystemIcons.Information;
                t.Controls.Add(new PictureBox { Image = picture ?? ic.ToBitmap(), SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(0, 0, (int)(12 * k), 0) }, 0, 0);
                Panel roll = null;
                if (!scroll) t.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size((int)(430 * k), 0), UseMnemonic = false }, 1, 0);
                else
                {
                    // Длинный текст: прокручивается колесом и клавишами. Строка с "# " в начале - заголовок раздела
                    roll = new Panel { AutoScroll = true, Size = new Size((int)(440 * k) + SystemInformation.VerticalScrollBarWidth, (int)(400 * k)) };
                    var all = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
                    foreach (string part in text.Split(new[] { "\n\n" }, StringSplitOptions.None))
                    {
                        bool head = part.StartsWith("# ");
                        all.Controls.Add(new Label { Text = head ? part.Substring(2) : part, AutoSize = true, MaximumSize = new Size((int)(430 * k), 0), UseMnemonic = false, Margin = new Padding(0, head ? (int)(8 * k) : 0, 0, (int)((head ? 4 : 10) * k)), Font = head ? new Font(f.Font, FontStyle.Bold) : f.Font });
                    }
                    if (buttons == MessageBoxButtons.YesNo) roll.Height = Math.Min(Math.Max(roll.Height, all.PreferredSize.Height + (int)(6 * k)), (owner == null ? Screen.PrimaryScreen : Screen.FromHandle(owner.Handle)).WorkingArea.Height - (int)(150 * k));      // согласие видно целиком, если помещается на экран
                    roll.Controls.Add(all); t.Controls.Add(roll, 1, 0);
                }
                if (tick != null) { tick.AutoSize = true; tick.Margin = new Padding(0, (int)(10 * k), 0, 0); t.Controls.Add(tick, 1, 1); }
                var p = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, Margin = new Padding(0, (int)(12 * k), 0, 0) };
                bool ask = buttons == MessageBoxButtons.YesNo;
                var ok = new Button { Text = ask ? sayYes : "OK", AutoSize = true, DialogResult = ask ? DialogResult.Yes : DialogResult.OK };
                Button first = ok; if (ask || buttons == MessageBoxButtons.OKCancel) { var no = new Button { Text = ask ? sayNo : "Отмена", AutoSize = true, DialogResult = ask ? DialogResult.No : DialogResult.Cancel }; if (safe) first = no; p.Controls.Add(no); f.CancelButton = no; if (safe) { f.AcceptButton = no; f.Shown += delegate { no.Select(); }; } } else f.CancelButton = ok;
                if (roll != null)
                {
                    first.PreviewKeyDown += (s, e) => { if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) e.IsInputKey = true; };
                    first.KeyDown += (s, e) =>
                    {
                        int line = first.Font.Height * 3, page = roll.ClientSize.Height - line, now = -roll.AutoScrollPosition.Y;
                        int to = e.KeyCode == Keys.Up ? now - line : e.KeyCode == Keys.Down ? now + line : e.KeyCode == Keys.PageUp ? now - page : e.KeyCode == Keys.PageDown ? now + page : e.KeyCode == Keys.Home ? 0 : e.KeyCode == Keys.End ? roll.DisplayRectangle.Height : -1;
                        if (to != -1) { roll.AutoScrollPosition = new Point(0, Math.Max(0, to)); e.Handled = true; }
                    };
                    f.Shown += delegate { first.Focus(); roll.AutoScrollPosition = Point.Empty; };
                }
                p.Controls.Add(ok); if (!safe) f.AcceptButton = ok;
                t.Controls.Add(p, 0, 2); t.SetColumnSpan(p, 2); f.Controls.Add(t);
                Apply(f);
                if (owner == null) { f.Icon = Mark.Icon; f.Load += delegate { f.Location = new Point((Screen.PrimaryScreen.WorkingArea.Width - f.Width) / 2, (Screen.PrimaryScreen.WorkingArea.Height - f.Height) / 2); }; }
                return f.ShowDialog(owner);
            }
        }
    }

    /// <summary>Меню, панель и строка состояния в тёмной схеме.</summary>
    class DarkStrip : ToolStripProfessionalRenderer
    {
        public DarkStrip() { RoundedEdges = false; }
        static void Fill(Graphics g, Rectangle r, Color c) { using (var b = new SolidBrush(c)) g.FillRectangle(b, r); }
        static void Hot(ToolStripItemRenderEventArgs e) { if (e.Item.Enabled && (e.Item.Selected || e.Item.Pressed)) Fill(e.Graphics, new Rectangle(Point.Empty, e.Item.Size), Theme.Hover); }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { Fill(e.Graphics, e.AffectedBounds, Theme.Panel); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown) using (var p = new Pen(Theme.Line)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) { Hot(e); }
        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.ToolStrip.Name == "mainToolbar")
            {
                var rect = new Rectangle(Point.Empty, e.Item.Size);
                Color accent = e.Item.Name == "diagnose" ? Theme.Warm : e.Item.Name == "startStop" ? Theme.Play : Theme.Text;
                Fill(e.Graphics, rect, Theme.Mix(Theme.Panel, accent, e.Item.Selected || e.Item.Pressed ? .32 : .12));
                using (var p = new Pen(Theme.Mix(Theme.Panel, accent, .42)))
                    e.Graphics.DrawRectangle(p, 0, 0, rect.Width - 1, rect.Height - 1);
            }
            else Hot(e);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Muted; base.OnRenderItemText(e); }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = e.Item.Enabled ? Theme.Text : Theme.Muted; base.OnRenderArrow(e); }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var p = new Pen(Theme.Line))
                if (e.Vertical) e.Graphics.DrawLine(p, e.Item.Width / 2, 4, e.Item.Width / 2, e.Item.Height - 4); else e.Graphics.DrawLine(p, 4, e.Item.Height / 2, e.Item.Width - 4, e.Item.Height / 2);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle; float s = r.Height / 16f;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.Text, 1.8f * s)) e.Graphics.DrawLines(p, new[] { new PointF(r.X + 3 * s, r.Y + 8 * s), new PointF(r.X + 6.5f * s, r.Y + 11.5f * s), new PointF(r.X + 13 * s, r.Y + 4.5f * s) });
            e.Graphics.SmoothingMode = SmoothingMode.Default;
        }
    }

    /// <summary>Таблица в тёмной схеме: рисуем сами, у Windows цвет линеек и шапки не меняется.</summary>
    class DarkList : NativeWindow
    {
        static readonly ConditionalWeakTable<ListView, DarkList> all = new ConditionalWeakTable<ListView, DarkList>();
        readonly ListView lv;
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

        // Переключатель из двух знаков в заголовке столбца
        int column = -1, shown = -1; Func<bool> second; Action flip; string hint; ToolTip tip; bool over;
        public static void Switch(ListView v, int col, Func<bool> isSecond, Action click, string about) { Attach(v); DarkList x; all.TryGetValue(v, out x); x.column = col; x.second = isSecond; x.flip = click; x.hint = about; x.Tip(); }
        // Кнопка действия в заголовке другого столбца (замер скорости): выпуклая, со своим значком
        int act = -1; Func<bool> busy, done, can; Action press; string actHint;
        public static void Button(ListView v, int col, Func<bool> running, Func<bool> ready, Func<bool> allowed, Action click, string about) { Attach(v); DarkList x; all.TryGetValue(v, out x); x.act = col; x.busy = running; x.done = ready; x.can = allowed; x.press = click; x.actHint = about; x.Tip(); }
        // Во время замера кнопка мигает синим, и вместе с ней красная точка в правом верхнем углу, как лампочка тревоги (идеи Тима)
        Timer blink; bool lit; int ticks;
        void Blink(bool on)
        {
            if (!on) { if (blink != null && blink.Enabled) blink.Stop(); lit = false; return; }
            if (blink == null)
            {
                blink = new Timer { Interval = 100 }; lv.Disposed += delegate { blink.Dispose(); };
                blink.Tick += delegate
                {
                    bool stop = lv.IsDisposed || !busy(), was = lit; if (stop) { blink.Stop(); lit = false; } else lit = ++ticks / 5 % 2 == 0;
                    if (Handle == IntPtr.Zero) return; if (stop || Own && lit != was) InvalidateRect(Handle, IntPtr.Zero, false); else Swing();
                };
            }
            if (!blink.Enabled) { ticks = 0; lit = true; blink.Start(); }
        }
        void Tip() { if (tip != null) return; tip = new ToolTip(); lv.Disposed += delegate { tip.Dispose(); }; }
        /// <summary>Название и кнопка - одна группа по центру столбца: название, промежуток, кнопка. Пустое место, если столбец слишком узкий.</summary>
        const int ActGap = 6;
        int ActSize { get { return Bold.Height + 7; } }
        int ActText() { return TextRenderer.MeasureText(lv.Columns[act].Text, Bold, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width; }
        Rectangle Act(Rectangle r)
        {
            int w = ActSize, all = ActText() + ActGap + w; if (r.Width < all + 12) return Rectangle.Empty;
            int x = r.Left + (r.Width - all) / 2 + ActText() + ActGap; return new Rectangle(x, r.Top + (r.Height - 1 - w) / 2, w, w);
        }
        /// <summary>Ширина, которую столбцу с кнопкой нужно под название и кнопку.</summary>
        public static int ButtonRoom(Font f) { using (var b = new Font(f, FontStyle.Bold)) return b.Height + 7 + ActGap + 16; }
        Rectangle gauge;      // где кнопка нарисована: стрелку двигаем только здесь, шапку целиком не перерисовываем
        // Стрелка во время замера ходит там, где её не закрывает светодиод
        float Needle { get { return busy() ? 0.27f + 0.24f * (float)Math.Sin(Environment.TickCount % 1200 / 1200.0 * 2 * Math.PI) : 0.72f; } }
        void Swing()
        {
            if (Own || gauge.IsEmpty || Handle == IntPtr.Zero) return;
            using (var b = new Bitmap(gauge.Width + 2, gauge.Height + 2)) using (Graphics g = Graphics.FromHwnd(Handle))
            {
                using (Graphics q = Graphics.FromImage(b)) { q.Clear(HeadBack); Speedo.Draw(q, new Rectangle(1, 1, gauge.Width, gauge.Height), can(), true, lit, done(), Needle, HeadBack); }
                g.DrawImageUnscaled(b, gauge.X - 1, gauge.Y - 1);
            }
        }
        /// <summary>Кнопка-спидометр: до замера светлая, во время замера мигает синим и красным светодиодом, стрелка ходит, когда скорость измерена, горит синим ровно (Тим 20 и 29.12.2026). При высокой контрастности Windows - прежний простой рисунок её цветами.</summary>
        void Gauge(Graphics g, Rectangle r)
        {
            Rectangle p = Act(r); bool run = busy(), off = !run && !can(); Blink(run); bool on = run ? lit : done(); gauge = p; if (p.IsEmpty) return;
            if (!Own) { Speedo.Draw(g, p, !off, run, lit, on, Needle, HeadBack); return; }
            Color face = on ? SystemColors.Highlight : SystemColors.Control, ink = on ? SystemColors.HighlightText : off ? SystemColors.GrayText : SystemColors.ControlText, edge = SystemColors.ControlText;
            using (var f = new SolidBrush(face)) g.FillRectangle(f, p);
            Color hi = SystemColors.ControlLightLight, lo = SystemColors.ControlDark;
            Rectangle q = Rectangle.Inflate(p, -1, -1);
            using (var a = new Pen(hi)) { g.DrawLine(a, q.Left, q.Top, q.Right - 1, q.Top); g.DrawLine(a, q.Left, q.Top, q.Left, q.Bottom - 1); }
            using (var a = new Pen(lo)) { g.DrawLine(a, q.Left, q.Bottom - 1, q.Right - 1, q.Bottom - 1); g.DrawLine(a, q.Right - 1, q.Top, q.Right - 1, q.Bottom - 1); }
            using (var a = new Pen(edge)) g.DrawRectangle(a, p.X, p.Y, p.Width - 1, p.Height - 1);
            // Спидометр: толстая дуга, три деления, стрелка и ось. Целые пиксели и толщина от 2 px - без размытия
            var sm = g.SmoothingMode; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float s = Math.Max(2f, (float)Math.Round(p.Width / 12f)), cx = p.X + p.Width / 2, cy = p.Y + (int)Math.Round(p.Height * 0.66), rad = (float)Math.Round(p.Width * 0.36);
            using (var a = new Pen(ink, s) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round }) g.DrawArc(a, cx - rad, cy - rad, 2 * rad, 2 * rad, 180, 180);
            using (var a = new Pen(ink, Math.Max(1.5f, s * 0.75f)))
                foreach (double d in new[] { 225.0, 270, 315 }) { double k = d * Math.PI / 180; g.DrawLine(a, cx + (float)Math.Cos(k) * (rad - s - 3), cy + (float)Math.Sin(k) * (rad - s - 3), cx + (float)Math.Cos(k) * (rad - s), cy + (float)Math.Sin(k) * (rad - s)); }
            using (var a = new Pen(ink, s) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Triangle }) { double k = 305 * Math.PI / 180; g.DrawLine(a, cx, cy, cx + (float)Math.Cos(k) * (rad - s - 1), cy + (float)Math.Sin(k) * (rad - s - 1)); }
            using (var f = new SolidBrush(ink)) g.FillEllipse(f, cx - s, cy - s, 2 * s, 2 * s);
            if (run && lit) { float d = Math.Max(5f, p.Width / 4.5f), x = p.Right - 2 - d, y = p.Top + 2; using (var f = new SolidBrush(face)) g.FillEllipse(f, x - 1.5f, y - 1.5f, d + 3, d + 3); using (var f = new SolidBrush(SystemColors.HighlightText)) g.FillEllipse(f, x, y, d, d); using (var a = new Pen(SystemColors.Highlight)) g.DrawEllipse(a, x, y, d, d); }
            g.SmoothingMode = sm;
        }
        public static void Redraw(ListView v) { DarkList x; if (all.TryGetValue(v, out x) && x.Handle != IntPtr.Zero) InvalidateRect(x.Handle, IntPtr.Zero, false); }
        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr h, IntPtr r, bool erase);
        /// <summary>Место кнопки в заголовке: 0 - слева от названия, 1 - справа. Пустое, если столбец слишком узкий.</summary>
        Rectangle Toggle(Rectangle r, int i) { int w = Bold.Height + 3; return r.Width < 2 * (w + 8) + TextRenderer.MeasureText(lv.Columns[column].Text, Bold).Width ? Rectangle.Empty : new Rectangle(i == 0 ? r.Left + 6 : r.Right - 7 - w, r.Top + (r.Height - 1 - w) / 2, w, w); }
        /// <summary>Какая кнопка под мышью: 0 и 1 - переключатель, 2 - кнопка действия, -1 - никакая.</summary>
        int Hit(IntPtr l)
        {
            int v = (int)(l.ToInt64() & 0xFFFFFFFF); var p = new Point((short)(v & 0xFFFF), (short)(v >> 16)); var r = new Box();
            if (column >= 0 && column < lv.Columns.Count && SendBox(Handle, GetBox, (IntPtr)column, ref r) != IntPtr.Zero && r.R > r.L)
            { Rectangle all = Rectangle.FromLTRB(r.L, r.T, r.R, r.B); if (Toggle(all, 0).Contains(p)) return 0; if (Toggle(all, 1).Contains(p)) return 1; }
            if (act >= 0 && act < lv.Columns.Count && SendBox(Handle, GetBox, (IntPtr)act, ref r) != IntPtr.Zero && r.R > r.L && Act(Rectangle.FromLTRB(r.L, r.T, r.R, r.B)).Contains(p)) return 2;
            return -1;
        }
        void Signs(Graphics g, Rectangle r)
        {
            for (int i = 0; i < 2; i++)
            {
                Rectangle p = Toggle(r, i); if (p.IsEmpty) return; bool on = second() == (i == 1);
                using (var f = new SolidBrush(on ? HeadText : HeadBack)) g.FillRectangle(f, p);
                using (var n = new Pen(on ? HeadText : HeadLine)) g.DrawRectangle(n, p.X, p.Y, p.Width - 1, p.Height - 1);
                // Знак рисуем сами: буквой он слишком мелкий
                int d = Math.Max(2, p.Width / 8), x = p.X + p.Width / 2, y = p.Y + p.Height / 2;
                using (var f = new SolidBrush(on ? HeadBack : HeadText))
                    if (i == 0) g.FillRectangle(f, x - d * 2, y - d / 2, d * 4, d); else { g.FillRectangle(f, x - d / 2, y - d * 2, d, d); g.FillRectangle(f, x - d / 2, y + d, d, d); }
            }
        }

        public static void Attach(ListView v) { DarkList x; if (!all.TryGetValue(v, out x)) all.Add(v, new DarkList(v)); else x.Place(); }

        DarkList(ListView v)
        {
            lv = v;
            lv.DrawColumnHeader += Head; lv.DrawSubItem += Cell;
            lv.DrawItem += (s, e) => { };
            lv.HandleCreated += delegate { Catch(); };
            lv.HandleDestroyed += delegate { ReleaseHandle(); };
            if (lv.IsHandleCreated) Catch();
        }
        void Catch() { Hold.Keep(lv.Handle); ReleaseHandle(); IntPtr h = SendMessage(lv.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); if (h != IntPtr.Zero) { AssignHandle(h); Place(); } }

        [StructLayout(LayoutKind.Sequential)] struct WindowPos { public IntPtr Hwnd, After; public int X, Y, Cx, Cy, Flags; }
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int flags);
        [DllImport("user32.dll")] static extern int GetScrollPos(IntPtr h, int bar);
        [StructLayout(LayoutKind.Sequential)] struct Item { public int Mask, Cxy; public IntPtr Text, Bmp; public int Max, Fmt; public IntPtr Param; public int Image, Order, Type; public IntPtr Filter; public int State; }
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
        [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr SendItem(IntPtr h, int m, IntPtr i, ref Item x);
        [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr SendBox(IntPtr h, int m, IntPtr i, ref Box x);
        const int Format = 4, Center = 2, Justify = 3, GetItem = 0x120B, SetItem = 0x120C, GetBox = 0x1207;

        /// <summary>Названия столбцов по центру. Выравниваем только шапку: данные в строках остаются слева.</summary>
        bool own;
        void Centered()
        {
            for (int i = 0; i < lv.Columns.Count; i++)
            {
                var x = new Item { Mask = Format };
                own = true; bool got = SendItem(Handle, GetItem, (IntPtr)i, ref x) != IntPtr.Zero; own = false;
                if (!got || (x.Fmt & Justify) == Center) continue;
                x.Mask = Format; x.Fmt = x.Fmt & ~Justify | Center; SendItem(Handle, SetItem, (IntPtr)i, ref x);
            }
        }
        /// <summary>Шапка в светлой схеме: свой фон, жирный шрифт, линии того же места, что у таблицы, и черта под заголовками.</summary>
        void Paint()
        {
            RECT(); if (wide <= 0 || high <= 0) return;
            using (Graphics g = Graphics.FromHwnd(Handle)) using (BufferedGraphics q = BufferedGraphicsManager.Current.Allocate(g, new Rectangle(0, 0, wide, high)))
            {
                using (var f = new SolidBrush(HeadBack)) q.Graphics.FillRectangle(f, 0, 0, wide, high);
                for (int i = 0; i < lv.Columns.Count; i++) { var r = new Box(); if (SendBox(Handle, GetBox, (IntPtr)i, ref r) != IntPtr.Zero && r.R > r.L) Title(q.Graphics, i, Rectangle.FromLTRB(r.L, 0, r.R, high)); }
                using (var p = new Pen(HeadLine)) q.Graphics.DrawLine(p, 0, high - 1, wide, high - 1);
                q.Render();
            }
        }
        int wide, high;
        void RECT() { var r = new Box(); GetClientRect(Handle, ref r); wide = r.R; high = r.B; }
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, ref Box r);
        static bool Own { get { return SystemInformation.HighContrast; } }
        static Color HeadBack { get { return Own ? SystemColors.Control : Theme.Dark ? Theme.Mix(Theme.Panel, Theme.Text, 0.12) : Color.FromArgb(222, 232, 243); } }
        static Color HeadText { get { return Own ? SystemColors.ControlText : Theme.Dark ? Theme.On(HeadBack) : Color.FromArgb(20, 45, 80); } }
        static Color HeadLine { get { return Own ? SystemColors.ControlText : Theme.Dark ? Theme.Mix(Theme.Panel, Theme.Text, 0.45) : Color.FromArgb(120, 155, 195); } }
        Font bold, plain;
        Font Bold { get { if (bold == null || plain != lv.Font) { if (bold != null) bold.Dispose(); plain = lv.Font; bold = new Font(plain, FontStyle.Bold); } return bold; } }

        void Title(Graphics g, int col, Rectangle r)
        {
            if (r.Width <= 0 || r.Height <= 1) return;
            using (var p = new Pen(HeadLine)) g.DrawLine(p, r.Right - 1, r.Top, r.Right - 1, r.Bottom - 1);
            if (r.Width <= 5) return;
            GraphicsState saved = g.Save();
            g.SetClip(new Rectangle(r.Left, r.Top, r.Width - 1, r.Height - 1), CombineMode.Intersect);
            try { TitleContent(g, col, r); }
            finally { g.Restore(saved); }
        }

        void TitleContent(Graphics g, int col, Rectangle r)
        {
            string s = lv.Columns[col].Text;
            const TextFormatFlags flags = Flags | TextFormatFlags.PreserveGraphicsClipping;
            Rectangle b = col == act ? Act(r) : Rectangle.Empty;
            if (!b.IsEmpty) TextRenderer.DrawText(g, s, Bold, new Rectangle(b.Left - ActGap - ActText(), r.Top, ActText() + 2, r.Height - 1), HeadText, flags | TextFormatFlags.NoPadding | Theme.Dir(s));
            else TextRenderer.DrawText(g, s, Bold, new Rectangle(r.Left + 2, r.Top, r.Width - 5, r.Height - 1), HeadText, flags | TextFormatFlags.HorizontalCenter | Theme.Dir(s));
            if (col == column) Signs(g, r);
            if (col == act) Gauge(g, r);
        }

        // Таблица спрашивает, сколько места занять шапке: просим выше обычного, чтобы заголовок отличался от строки
        const int Layout = 0x1205;
        [StructLayout(LayoutKind.Sequential)] struct Plan { public IntPtr Rect, Pos; }
        void Higher(IntPtr l)
        {
            var a = (Plan)Marshal.PtrToStructure(l, typeof(Plan)); if (a.Rect == IntPtr.Zero || a.Pos == IntPtr.Zero) return;
            var r = (Box)Marshal.PtrToStructure(a.Rect, typeof(Box)); var w = (WindowPos)Marshal.PtrToStructure(a.Pos, typeof(WindowPos));
            int add = lv.Font.Height * 9 / 5 - w.Cy; if (add <= 0 || w.Cy <= 0) return;
            w.Cy += add; r.T += add; Marshal.StructureToPtr(w, a.Pos, false); Marshal.StructureToPtr(r, a.Rect, false);
        }
        const int NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 16;

        /// <summary>Поставить шапку заново: после смены схемы сдвиг другой.</summary>
        void Place() { if (Handle != IntPtr.Zero) SetWindowPos(Handle, IntPtr.Zero, -GetScrollPos(lv.Handle, 0), 0, 0, 0, NoSize | NoZOrder | NoActivate); }

        // Место шапки правее последнего столбца
        protected override void WndProc(ref Message m)
        {
            if (column >= 0 || act >= 0)
            {
                if (m.Msg == 0x201 || m.Msg == 0x203)
                {
                    int h = Hit(m.LParam);
                    if (h == 2) { tip.Hide(lv); if (busy() || can()) press(); InvalidateRect(Handle, IntPtr.Zero, false); return; }      // кнопка действия не сортирует
                    if (h >= 0) { tip.Hide(lv); flip(); return; }      // как выключатель света: повторное нажатие на тот же знак возвращает прежний вид (Тим 20.12.2026). Не сортирует
                }
                if (m.Msg == 0x200)
                {
                    int h = Hit(m.LParam); bool now = h >= 0;
                    if (now && (!over || h != shown)) { var r = new Box(); SendBox(Handle, GetBox, (IntPtr)(h == 2 ? act : column), ref r); tip.Show(Theme.Fold(Lang.T(h == 2 ? actHint : hint)), lv, r.L - GetScrollPos(lv.Handle, 0), r.B + 4); } else if (!now && over) tip.Hide(lv);
                    over = now; shown = h;
                }
                if (m.Msg == 0x2A3 && over) { over = false; tip.Hide(lv); }
                if (m.Msg == 0x20 && over) { Cursor.Current = Cursors.Hand; m.Result = (IntPtr)1; return; }
            }
            // Windows рисует черту шапки на точку левее линии таблицы под ней. Сдвигаем шапку на эту точку; в тёмной схеме линии свои и совпадают
            if (m.Msg == 0x46 && !Theme.Dark && lv.GridLines)
            {
                var w = (WindowPos)Marshal.PtrToStructure(m.LParam, typeof(WindowPos));
                if ((w.Flags & NoMove) == 0) { w.X++; Marshal.StructureToPtr(w, m.LParam, false); }
            }
            if (m.Msg == 0x0F) Centered();
            base.WndProc(ref m);
            // Таблица спрашивает у шапки, как выравнивать строки: отвечаем "слева", по центру стоят только названия
            if (m.Msg == GetItem && !own && m.Result != IntPtr.Zero && m.LParam != IntPtr.Zero)
            {
                var q = (Item)Marshal.PtrToStructure(m.LParam, typeof(Item));
                if ((q.Mask & Format) != 0 && (q.Fmt & Justify) == Center) Marshal.WriteInt32(m.LParam, (int)Marshal.OffsetOf(typeof(Item), "Fmt"), q.Fmt & ~Justify);
            }
            if (m.Msg == 0x0F && !Theme.Dark) Paint();
            if (m.Msg == Layout && m.Result != IntPtr.Zero) Higher(m.LParam);
            if (m.Msg != 0x0F || !Theme.Dark) return;
            int x = lv.Columns.Cast<ColumnHeader>().Sum(c => c.Width);
            using (Graphics g = Graphics.FromHwnd(Handle))
            using (var b = new SolidBrush(HeadBack)) using (var p = new Pen(HeadLine))
            {
                RectangleF r = g.VisibleClipBounds;
                if (r.Right > x) { g.FillRectangle(b, x, 0, r.Right - x, r.Height); g.DrawLine(p, x, r.Height - 1, r.Right, r.Height - 1); }
            }
        }

        void Head(object s, DrawListViewColumnHeaderEventArgs e)
        {
            // Windows вызывает DrawColumnHeader и для скрытых столбцов.
            if (e.Bounds.Width <= 0 || e.Header.Width == 0) return;
            using (var b = new SolidBrush(HeadBack)) e.Graphics.FillRectangle(b, e.Bounds);
            Title(e.Graphics, e.ColumnIndex, e.Bounds);
            using (var p = new Pen(HeadLine)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right - 1, e.Bounds.Bottom - 1);
        }

        const TextFormatFlags Flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

        static void Cell(object s, DrawListViewSubItemEventArgs e)
        {
            var v = (ListView)s; ListViewItem it = e.Item; Rectangle r = e.Bounds;
            if (r.Width <= 0) return;
            bool sel = v.SelectedIndices.Contains(e.ItemIndex);
            bool own = it.BackColor != v.BackColor;
            using (var b = new SolidBrush(sel ? Theme.Select : own ? it.BackColor : Theme.Back)) e.Graphics.FillRectangle(b, r);
            using (var p = new Pen(Theme.Line)) { e.Graphics.DrawLine(p, r.Right - 1, r.Top, r.Right - 1, r.Bottom); e.Graphics.DrawLine(p, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1); }
            int x = r.Left + 3;
            if (e.ColumnIndex == 0 && v.CheckBoxes)
            {
                CheckBoxState st = it.Checked ? CheckBoxState.CheckedNormal : CheckBoxState.UncheckedNormal; Size cz = CheckBoxRenderer.GetGlyphSize(e.Graphics, st);
                CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(r.Left + 4, r.Top + (r.Height - cz.Height) / 2), st); x = Math.Max(it.GetBounds(ItemBoundsPortion.Label).Left, r.Left + cz.Width + 6);
            }
            if (e.ColumnIndex == 0 && v.SmallImageList != null && it.ImageIndex >= 0)
            {
                Rectangle ic = it.GetBounds(ItemBoundsPortion.Icon);
                Size z = v.SmallImageList.ImageSize;
                GraphicsState was = e.Graphics.Save(); e.Graphics.SetClip(r, CombineMode.Intersect);
                v.SmallImageList.Draw(e.Graphics, ic.Left, r.Top + (r.Height - z.Height) / 2, it.ImageIndex);
                e.Graphics.Restore(was);
                x = ic.Left + z.Width + 1;
            }
            if (x < r.Right) TextRenderer.DrawText(e.Graphics, e.SubItem.Text, it.UseItemStyleForSubItems ? v.Font : e.SubItem.Font, new Rectangle(x, r.Top, r.Right - x - 2, r.Height), sel ? Theme.SelectText : it.UseItemStyleForSubItems ? it.ForeColor : e.SubItem.ForeColor, Flags | Theme.Dir(e.SubItem.Text));
            var own1 = v as DeviceList; if (own1 != null && own1.Draw != null && own1.Spot == e.ColumnIndex) own1.Draw(e.Graphics, e.ItemIndex, r);
        }
    }

    /// <summary>Линии всех таблиц. В светлой схеме Windows рисует сетку почти белой (#F0F0F0), поверх неё проводим такую же заметнее. В тёмной строки рисует DarkList, а здесь сетка пустого места: без неё оно выглядит ровным чёрным полем.</summary>
    class Grid : NativeWindow
    {
        static readonly ConditionalWeakTable<ListView, Grid> all = new ConditionalWeakTable<ListView, Grid>();
        static readonly Color Light = Color.FromArgb(224, 224, 224);
        readonly ListView lv;
        public static void Attach(ListView v) { Grid x; if (!all.TryGetValue(v, out x)) all.Add(v, new Grid(v)); }
        Grid(ListView v)
        {
            lv = v; lv.HandleCreated += delegate { ReleaseHandle(); AssignHandle(lv.Handle); }; lv.HandleDestroyed += delegate { ReleaseHandle(); };
            if (lv.IsHandleCreated) AssignHandle(lv.Handle);
        }
        struct Box { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box r);
        [DllImport("user32.dll")] static extern int GetScrollPos(IntPtr h, int bar);

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x0F && lv.View == View.Details && lv.Columns.Count > 0 && !SystemInformation.HighContrast && (Theme.Dark ? lv.OwnerDraw : lv.GridLines)) try { Draw(); } catch (Exception) { }      // строку могли удалить прямо сейчас: нарисуем в следующий раз
        }
        void Draw()
        {
            int top = 0; Box hr; IntPtr head = SendMessage(lv.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); if (head != IntPtr.Zero && GetWindowRect(head, out hr)) top = hr.B - hr.T;
            int n = lv.VirtualMode ? lv.VirtualListSize : lv.Items.Count, h, y, x = -GetScrollPos(lv.Handle, 0), end = lv.ClientSize.Height, d = Theme.Dark ? 1 : 0;      // свои линии тёмной схемы на точку левее, чем у Windows
            if (n > 0)
            {
                Rectangle r = lv.GetItemRect(n - 1); h = r.Height; y = r.Bottom; if (h < 4) return;
                if (!Theme.Dark) y = y > top ? top + (y - top) % h : top;      // светлая: по всем видимым строкам
            }
            else { h = Math.Max(lv.SmallImageList == null ? 0 : lv.SmallImageList.ImageSize.Height, lv.Font.Height) + 3; y = top; if (!Theme.Dark) return; }      // пустая светлая: высоту строки знает только Windows
            using (Graphics g = Graphics.FromHwnd(lv.Handle)) using (var p = new Pen(Theme.Dark ? Theme.Line : Light))
            {
                g.SetClip(new Rectangle(0, top, lv.ClientSize.Width, Math.Max(0, end - top)));
                foreach (ColumnHeader c in lv.Columns.Cast<ColumnHeader>().OrderBy(c => c.DisplayIndex)) { if (c.Width <= 0) continue; x += c.Width; if (y < end) g.DrawLine(p, x - d, Theme.Dark ? y : top, x - d, end); }
                for (int r = Theme.Dark ? y + h - 1 : y - 1; r < end; r += h) g.DrawLine(p, 0, r, Theme.Dark ? Math.Max(x, 0) : lv.ClientSize.Width, r);
            }
        }
    }

    /// <summary>Рамка и стрелка выпадающего списка: у Windows они остаются белыми.</summary>
    class DarkCombo : NativeWindow
    {
        static readonly ConditionalWeakTable<ComboBox, DarkCombo> all = new ConditionalWeakTable<ComboBox, DarkCombo>();
        readonly ComboBox cb;
        public static void Attach(ComboBox c) { DarkCombo x; if (!all.TryGetValue(c, out x)) all.Add(c, new DarkCombo(c)); }
        DarkCombo(ComboBox c)
        {
            cb = c;
            cb.HandleCreated += delegate { ReleaseHandle(); AssignHandle(cb.Handle); };
            cb.HandleDestroyed += delegate { ReleaseHandle(); };
            if (cb.IsHandleCreated) AssignHandle(cb.Handle);
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x0F || !Theme.Dark) return;
            int w = cb.Width, h = cb.Height, b = SystemInformation.VerticalScrollBarWidth; float s = h / 23f;
            using (Graphics g = Graphics.FromHwnd(cb.Handle))
            using (var fill = new SolidBrush(Theme.Panel)) using (var back = new Pen(Theme.Back)) using (var line = new Pen(cb.Focused ? Theme.Text : Theme.Muted)) using (var ink = new SolidBrush(Theme.Text))
            {
                if (cb.DropDownStyle == ComboBoxStyle.DropDownList)        // выбранную строку рисуем сами: у списка с фокусом Windows заливает её светлым
                {
                    var r = new Rectangle(1, 1, w - b - 2, h - 2);
                    using (var bg = new SolidBrush(Theme.Back)) g.FillRectangle(bg, r);
                    TextRenderer.DrawText(g, cb.GetItemText(cb.SelectedItem), cb.Font, r, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | Theme.Dir(cb.GetItemText(cb.SelectedItem)));
                }
                g.FillRectangle(fill, w - b - 1, 1, b, h - 2);
                g.DrawRectangle(back, 1, 1, w - b - 3, h - 3); g.DrawRectangle(line, 0, 0, w - 1, h - 1);
                float x = w - 1 - b / 2f, y = h / 2f;
                g.FillPolygon(ink, new[] { new PointF(x - 4 * s, y - 2 * s), new PointF(x + 4 * s, y - 2 * s), new PointF(x, y + 2.5f * s) });
            }
        }
    }

    /// <summary>Поле цвета: по горизонтали цвет, по вертикали насыщенность. Отдельный вид - полоса яркости.</summary>
    class ColorField : Control
    {
        public double H, S, V;        // 0-1
        public bool Bar;
        public event Action Picked;

        public ColorField()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true; Cursor = Cursors.Cross;
        }

        public static Color From(double h, double s, double v)
        {
            double x = (h % 1) * 6; int i = (int)x; double f = x - i, p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f)), r, g, b;
            switch (i) { case 0: r = v; g = t; b = p; break; case 1: r = q; g = v; b = p; break; case 2: r = p; g = v; b = t; break; case 3: r = p; g = q; b = v; break; case 4: r = t; g = p; b = v; break; default: r = v; g = p; b = q; break; }
            return Color.FromArgb((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255));
        }
        public static void To(Color c, out double h, out double s, out double v)
        {
            int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            v = max / 255.0; s = max == 0 ? 0 : 1 - (double)min / max; h = c.GetHue() / 360.0;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; int w = Width, n = Height;
            if (Bar) using (var b = new LinearGradientBrush(new Rectangle(0, -1, w, n + 2), From(H, S, 1), Color.Black, LinearGradientMode.Vertical)) g.FillRectangle(b, ClientRectangle);
            else
            {
                // Показываем ярче, чем выйдет на самом деле: на тёмном поле цвета не различить, а точный цвет видно на самой программе
                double v = 0.55 + 0.45 * V;
                for (int x = 0; x < w; x += 2)
                    using (var b = new LinearGradientBrush(new Rectangle(x, -1, 2, n + 2), From(Math.Min(0.9999, (double)x / w), 1, v), From(0, 0, v), LinearGradientMode.Vertical)) g.FillRectangle(b, x, 0, 2, n);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var a = new Pen(Color.Black, 3)) using (var b = new Pen(Color.White, 1.5f))
                if (Bar) { int y = (int)((1 - V) * (n - 1)); var r = new Rectangle(1, Math.Max(2, Math.Min(n - 6, y - 2)), w - 3, 4); g.DrawRectangle(a, r); g.DrawRectangle(b, r); }
                else { float x = (float)(H * w), y = (float)((1 - S) * (n - 1)); g.DrawEllipse(a, x - 6, y - 6, 12, 12); g.DrawEllipse(b, x - 6, y - 6, 12, 12); }
            g.SmoothingMode = SmoothingMode.None;
            using (var p = new Pen(Focused ? Theme.Text : Theme.Line)) g.DrawRectangle(p, 0, 0, w - 1, n - 1);
        }

        static double In(double x) { return Math.Max(0, Math.Min(1, x)); }
        void At(Point p)
        {
            if (Bar) V = In(1 - (double)p.Y / (Height - 1)); else { H = Math.Min(0.9999, In((double)p.X / Width)); S = In(1 - (double)p.Y / (Height - 1)); }
            Done();
        }
        void Done() { Invalidate(); if (Picked != null) Picked(); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) At(e.Location); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) At(e.Location); base.OnMouseMove(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            double up = e.KeyCode == Keys.Up ? 0.02 : e.KeyCode == Keys.Down ? -0.02 : 0, side = e.KeyCode == Keys.Right ? 0.01 : e.KeyCode == Keys.Left ? -0.01 : 0;
            if (up != 0 || side != 0) { if (Bar) V = In(V + up + side); else { S = In(S + up); H = Math.Min(0.9999, In(H + side)); } Done(); }
            base.OnKeyDown(e);
        }
    }

    /// <summary>Окно "Цвет фона": программа перекрашивается сразу, пока ведёшь мышью. Отмена возвращает как было.</summary>
    class ColorForm : Form
    {
        static readonly string[,] Ready = { { "Чёрный", "#000000" }, { "Обычный тёмный", "#22272E" }, { "Нейтральный серый", "#1E1E1E" }, { "Графит", "#2D2D30" }, { "Серый", "#45464A" }, { "Серо-синий", "#26323D" }, { "Тёмно-синий", "#0F1E36" }, { "Зелёный", "#16291F" }, { "Сливовый", "#2B1B33" }, { "Кофейный", "#2E241D" } };
        public ColorField Field, Bright;
        public Color Chosen;

        public ColorForm(Color now, float k, Font font, Action<Color> show, string title = "Цвет фона", string how = "Ведите мышью: программа перекрашивается сразу", string[,] ready = null)
        {
            ready = ready ?? Ready;
            Func<int, int> z = v => (int)(v * k);
            Text = title; Font = font; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(z(404), z(344));
            Chosen = now;
            Field = new ColorField { Left = z(12), Top = z(34), Width = z(330), Height = z(180), AccessibleName = "Цвет и насыщенность" };
            Bright = new ColorField { Bar = true, Left = z(354), Top = z(34), Width = z(38), Height = z(180), AccessibleName = "Яркость" };
            var code = new Label { Left = z(12), Top = z(312), Width = z(150), Height = z(20) };
            Action<Color, bool> put = (c, move) =>
            {
                Chosen = c; code.Text = "Цвет: " + Theme.ToText(c);
                if (move) { double h, s, v; ColorField.To(c, out h, out s, out v); Field.H = Bright.H = h; Field.S = Bright.S = s; Field.V = Bright.V = v; }
                Field.Invalidate(); Bright.Invalidate();
            };
            Field.Picked += delegate { Bright.H = Field.H; Bright.S = Field.S; put(ColorField.From(Field.H, Field.S, Field.V), false); show(Chosen); };
            Bright.Picked += delegate { Field.V = Bright.V; put(ColorField.From(Field.H, Field.S, Field.V), false); show(Chosen); };
            var tip = new ToolTip { AutoPopDelay = Hold.Long };
            for (int i = 0; i < ready.GetLength(0); i++)
            {
                Color c = Theme.Parse(ready[i, 1]);
                var b = new SwatchButton { Left = z(12 + i * 38), Top = z(250), Width = z(34), Height = z(30), Paint_ = c, AccessibleName = ready[i, 0] };
                b.Click += delegate { put(c, true); show(c); };
                tip.SetToolTip(b, Theme.Fold(Lang.T(ready[i, 0]))); Controls.Add(b);
            }
            // Слово в другом языке бывает длиннее: правый край не выходит за окно
            var bright = new Label { Left = z(344), Top = z(10), AutoSize = true }; bright.SizeChanged += delegate { if (!Lang.Rtl) bright.Left = Math.Min(z(344), z(398) - bright.Width); }; bright.Text = "Яркость";
            var ok = new Button { Text = "OK", Left = z(208), Top = z(305), Width = z(88), Height = z(27), DialogResult = DialogResult.OK };
            var no = new Button { Text = "Отмена", Left = z(304), Top = z(305), Width = z(88), Height = z(27), DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { new Label { Text = how, Left = z(12), Top = z(10), AutoSize = true }, bright, Field, Bright, new Label { Text = "Готовые цвета:", Left = z(12), Top = z(226), AutoSize = true }, code, ok, no });
            AcceptButton = ok; CancelButton = no;
            put(now, true);
        }
    }

    class SwatchButton : Button
    {
        public Color Paint_;
        protected override void OnPaint(PaintEventArgs e)
        {
            using (var b = new SolidBrush(Paint_)) e.Graphics.FillRectangle(b, ClientRectangle);
            using (var p = new Pen(Focused ? Theme.Text : Color.Gray, Focused ? 3 : 1)) e.Graphics.DrawRectangle(p, Focused ? 1 : 0, Focused ? 1 : 0, Width - (Focused ? 3 : 1), Height - (Focused ? 3 : 1));
        }
    }
}
