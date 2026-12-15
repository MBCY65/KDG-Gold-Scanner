// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Подсказки, которые программа показывает сама: человек может отключить любую из них или все сразу и вернуть обратно.
using System;
using System.Collections.Generic;
using System.Linq;
#if !LINUX
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
#endif

namespace KdgNetScanner
{
    /// <summary>Что человек отключил. Хранится в его настройках.</summary>
    public class Hints
    {
        public const string NewDevice = "new", This = "Больше не показывать эту подсказку", All = "Больше не показывать никакие подсказки", Back = "Вернуть можно в меню \"Справка\", \"Показывать подсказки\"";
        readonly Settings set; readonly Action save;
        public Hints(Settings s, Action keep) { set = s; save = keep; }

        static string Clean(string key) { return key.Replace('|', '/'); }
        string[] List { get { return (set.Muted ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries); } }
        public bool Muted(string key) { return List.Contains(Clean(key)); }
        public bool Quiet { get { return set.Quiet; } set { set.Quiet = value; save(); } }
        /// <summary>Не показывать: отключена она сама или все.</summary>
        public bool Off(string key) { return set.Quiet || Muted(key); }
        public void Mute(string key, bool off)
        {
            IEnumerable<string> l = List.Where(x => x != Clean(key)); if (off) l = l.Concat(new[] { Clean(key) });
            set.Muted = string.Join("|", l.ToArray()); save();
        }
        public bool Full { get { return !set.Quiet && !set.AdminShares && List.Length == 0; } }
        public void Restore() { set.Quiet = false; set.AdminShares = false; set.Muted = ""; save(); }
    }

    /// <summary>Объяснения для человека: что это и как включить. Окно с ними - SnmpHelp.</summary>
    public static class Learn
    {
        public const string Wiki = "https://ru.wikipedia.org/wiki/SNMP";
        /// <summary>Марка и модель для поиска инструкции. Имён, адресов и MAC здесь не бывает.</summary>
        public static string NameOf(Device d) { return d == null ? "" : d.Model != "" ? (d.Brand + " " + d.Model).Trim() : d.Vendor.Split(',')[0].Trim(); }
        public const string Cable = "https://ru.wikipedia.org/wiki/%D0%A0%D0%B5%D1%84%D0%BB%D0%B5%D0%BA%D1%82%D0%BE%D0%BC%D0%B5%D1%82%D1%80_%D0%B4%D0%BB%D1%8F_%D0%BA%D0%B0%D0%B1%D0%B5%D0%BB%D1%8C%D0%BD%D1%8B%D1%85_%D0%BB%D0%B8%D0%BD%D0%B8%D0%B9";
        /// <summary>Модель мог вписать человек: в поиск уходят только буквы, цифры и знаки из названий моделей, не длиннее 60.</summary>
        public static string Clean(string s) { s = new string(s.Where(c => char.IsLetterOrDigit(c) || " -./+".IndexOf(c) >= 0).ToArray()).Trim(); return s.Length > 60 ? s.Substring(0, 60).Trim() : s; }
        public static string Search(string name, string topic = "ports") { name = Clean(name); return "https://www.google.com/search?q=" + Uri.EscapeDataString(((name == "" ? "managed switch" : name) + (topic == "cable" ? " cable test diagnostics" : " enable SNMP read only community"))); }

        public static string Heading(string topic) { return topic == "cable" ? "Как проверить кабель, не доставая его из стены" : "Порты свича: что это и как включить"; }
        /// <summary>Заголовок и текст каждой части.</summary>
        public static string[][] Parts(string topic)
        {
            if (topic == "cable") return new[] {
                new[] { "Зачем это нужно", "Если связь пропадает или скорость упала до 100 Мбит/с, часто виноват кабель. Многие управляемые свичи умеют проверить его сами. Приборы не нужны, и кабель не надо доставать из стены." },
                new[] { "Как это работает", "Свич посылает в кабель короткий импульс. От обрыва или замыкания импульс возвращается, как эхо. По времени свич вычисляет, на каком расстоянии повреждение, обычно с точностью до нескольких метров." },
                new[] { "Как проверить", "1. Откройте страницу настроек свича в браузере.\n2. Найдите раздел Diagnostics, а в нём Copper Test, Cable Test или Cable Diagnostics.\n3. Выберите порт, к которому подключён кабель. Если свич подключён к сканеру, порт виден на карте сети.\n4. Запустите проверку. Связь на этом порту прервётся на несколько секунд, поэтому не проверяйте порт, через который сейчас идёт копирование или работает этот компьютер." },
                new[] { "Что означает результат", "OK - кабель целый.\nOpen - обрыв, или на другом конце ничего не подключено. Рядом обычно указано расстояние.\nShort - замыкание между жилами.\nЕсли кабель очень короткий или устройство на другом конце выключено, результат бывает неточным." },
                new[] { "Если управляемого свича нет", "Подключите на это же место другой кабель и сканируйте снова: скорость от этого компьютера до каждого устройства видна в столбце \"Скорость\"." } };
            return new[] {
                new[] { "Зачем это нужно", "Сканер покажет, в какой порт свича включено каждое устройство, с какой скоростью оно подключено и нет ли на порту ошибок. Так легко найти нужный кабель или понять, почему компьютер работает медленно." },
                new[] { "Что такое SNMP", "Это общий для разных марок способ спросить у сетевого устройства о его состоянии. Сканер только читает и ничего не меняет." },
                new[] { "Где он бывает", "В управляемых свичах, у которых есть своя страница настроек. В обычных свичах без настроек его нет. В домашних роутерах и роутерах провайдера его обычно тоже нет, или он закрыт провайдером." },
                new[] { "Как включить", "1. Откройте страницу настроек свича в браузере.\n2. Найдите раздел SNMP, в нём пункт Communities. Раздел бывает отдельным или в группах Management, System, Administration или Security.\n3. Включите SNMP, версия 2c.\n4. Придумайте слово доступа (community) и добавьте его с правом только на чтение: Read Only. Не берите пароль и слово public: его знают все, в некоторых свичах оно стоит с завода.\n5. Если свич позволяет, разрешите доступ только с адреса этого компьютера.\n6. Сохраните настройки, чтобы они остались после выключения свича.\n7. Введите адрес свича и это слово в сканере: меню \"Сканирование\", \"Порты свича...\"." } };
        }
        /// <summary>Надпись и адрес каждой ссылки.</summary>
        public static string[][] Links(string name, string topic)
        {
            bool cable = topic == "cable"; name = Clean(name);
            return new[] { new[] { cable ? "Подробнее о таком способе в Википедии" : "Подробнее о SNMP в Википедии", cable ? Cable : Wiki }, new[] { name == "" ? "Найти инструкцию в Google" : "Найти в Google инструкцию для " + name, Search(name, topic) } };
        }
    }

#if !LINUX
    /// <summary>Всплывающее окошко у часов. Уведомление Windows галочек не умеет, поэтому своё. Ввод у человека не отнимает.</summary>
    class Notice : Form
    {
        static Notice open; static readonly Queue<Action> wait = new Queue<Action>();
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        readonly Timer timer = new Timer { Interval = 500 }; int left = 24;      // 12 секунд; под мышью время не идёт

        /// <summary>Игра или фильм на весь экран, показ презентации, тихие часы: своё окошко не поднимаем.</summary>
        public static bool Busy() { int s; try { return SHQueryUserNotificationState(out s) == 0 && s != 5; } catch (EntryPointNotFoundException) { return false; } }

        public static void Pop(Font font, float k, string title, string text, Hints hints, string key, Action click, Action changed)
        {
            Action go = () => { if (hints.Off(key)) { Next(); return; } open = new Notice(font, k, title, text, hints, key, click, changed); open.Show(); };
            if (open != null) { if (wait.Count < 3) wait.Enqueue(go); } else go();
        }
        static void Next() { open = null; if (wait.Count > 0) wait.Dequeue()(); }
        public static void Clear() { wait.Clear(); if (open != null) open.Close(); }

        Notice(Font font, float k, string title, string text, Hints hints, string key, Action click, Action changed)
        {
            Func<int, int> z = v => (int)(v * k); int wide = z(360);
            Text = title; Font = font; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; BackColor = Theme.Caption; Padding = new Padding(1); AutoScaleMode = AutoScaleMode.None;
            var t = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(z(12), z(8), z(8), z(8)), BackColor = Theme.Back, ForeColor = Theme.Text, Location = new Point(1, 1), Margin = Padding.Empty };
            var bold = new Font(font, FontStyle.Bold); Disposed += delegate { bold.Dispose(); timer.Dispose(); };
            var top = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = Padding.Empty };
            var head = new Label { Text = title, Font = bold, AutoSize = true, MinimumSize = new Size(wide - z(30), 0), MaximumSize = new Size(wide - z(30), 0), UseMnemonic = false, Cursor = Cursors.Hand, Margin = new Padding(0, z(3), 0, z(5)) };
            var shut = new Label { Text = "\u2715", AutoSize = true, Cursor = Cursors.Hand, AccessibleName = "Закрыть", AccessibleRole = AccessibleRole.PushButton, Padding = new Padding(z(5), z(2), z(5), z(2)), Margin = Padding.Empty };
            top.Controls.Add(head, 0, 0); top.Controls.Add(shut, 1, 0);
            var body = new Label { Text = text, AutoSize = true, MaximumSize = new Size(wide, 0), UseMnemonic = false, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 0, z(8)) };
            CheckBox one = new CheckBox { Text = Hints.This, AutoSize = true, Margin = new Padding(0, 0, 0, z(2)), Name = "one" }, all = new CheckBox { Text = Hints.All, AutoSize = true, Margin = Padding.Empty, Name = "all" };
            var back = new Label { Text = Hints.Back, AutoSize = true, MaximumSize = new Size(wide, 0), ForeColor = Theme.Muted, Visible = false, Margin = new Padding(0, z(5), 0, 0), Name = "back" };
            t.Controls.AddRange(new Control[] { top, body, one, all, back }); Controls.Add(t);
            shut.Click += delegate { Close(); };
            foreach (Label l in new[] { head, body }) l.Click += delegate { Close(); click(); };
            one.CheckedChanged += delegate { hints.Mute(key, one.Checked); back.Visible = one.Checked || all.Checked; Put(); changed(); };
            all.CheckedChanged += delegate { hints.Quiet = all.Checked; back.Visible = one.Checked || all.Checked; Put(); changed(); };
            timer.Tick += delegate { if (!Bounds.Contains(Cursor.Position) && --left <= 0) Close(); };
            FormClosed += delegate { timer.Stop(); if (open == this) Next(); };
            Load += delegate { Put(); timer.Start(); };
        }
        static Rectangle area = Rectangle.Empty;      // для проверок: показать в другом месте
        void Put() { Rectangle w = area.IsEmpty ? Screen.PrimaryScreen.WorkingArea : area; Location = new Point(w.Right - Width - 12, w.Bottom - Height - 12); }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 8; return p; } }      // не забирать фокус, не показывать в Alt+Tab, поверх окон
    }
#endif
}
