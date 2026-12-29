// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Карточка устройства внизу окна и ссылки в первом столбце таблиц (идея Тима: должно быть видно, что строку можно щёлкнуть).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Первый столбец таблицы как ссылка: синий, под мышью подчёркнут, курсор - рука. Щелчок по строке открывает карточку.</summary>
    class Links
    {
        readonly ListView lv; readonly Func<Point, bool> busy; int hot = -1; Font under, plain;
        /// <param name="open">номер строки; щёлкнули ли по самой ссылке</param>
        /// <param name="taken">это место занято другим действием: плюсиком или знаком вопроса</param>
        public Links(ListView v, Action<int, bool> open, Func<Point, bool> taken = null)
        {
            lv = v; busy = taken ?? (p => false);
            lv.MouseMove += (s, e) => Hover(e.Location); lv.MouseLeave += delegate { Hover(new Point(-1, -1)); };
            lv.MouseUp += (s, e) =>
            {
                if (e.Button != MouseButtons.Left || Control.ModifierKeys != Keys.None || busy(e.Location)) return;
                ListViewItem it = lv.GetItemAt(e.X, e.Y); if (it != null) open(it.Index, At(e.Location) >= 0);
            };
            lv.Disposed += delegate { if (under != null) under.Dispose(); };
        }

        internal Font Under { get { if (under == null || plain != lv.Font) { if (under != null) under.Dispose(); plain = lv.Font; under = new Font(plain, plain.Style | FontStyle.Underline); } return under; } }

        /// <summary>Над чьей ссылкой мышь, -1 - ни над чьей. Ссылка - сам текст, а не вся ячейка.</summary>
        int At(Point p)
        {
            ListViewItem it = p.X < 0 ? null : lv.GetItemAt(p.X, p.Y); if (it == null || it.Text == "" || it.UseItemStyleForSubItems || busy(p)) return -1;
            Rectangle r = it.GetBounds(ItemBoundsPortion.Label); int w = TextRenderer.MeasureText(it.Text, lv.Font, Size.Empty, TextFormatFlags.NoPrefix).Width;
            return p.X >= r.Left && p.X <= Math.Min(r.Right, r.Left + w) ? it.Index : -1;
        }

        void Hover(Point p)
        {
            int now = At(p); lv.Cursor = now >= 0 || p.X >= 0 && busy(p) ? Cursors.Hand : Cursors.Default; if (now == hot) return;
            int was = hot; hot = now; Redo(was); Redo(now);
        }
        void Redo(int i)
        {
            int n = lv.VirtualMode ? lv.VirtualListSize : lv.Items.Count; if (i < 0 || i >= n) return;
            if (lv.VirtualMode) lv.Invalidate(lv.GetItemRect(i)); else if (!lv.Items[i].UseItemStyleForSubItems) lv.Items[i].SubItems[0].Font = i == hot ? Under : lv.Font;
        }

        /// <summary>Сделать первую ячейку строки ссылкой. Остальные ячейки сохраняют вид строки.</summary>
        public ListViewItem Mark(ListViewItem it, int index = -2)
        {
            Color back = it.BackColor == SystemColors.Window ? lv.BackColor : it.BackColor, fore = it.ForeColor == SystemColors.WindowText ? lv.ForeColor : it.ForeColor;
            it.UseItemStyleForSubItems = false;
            foreach (ListViewItem.ListViewSubItem x in it.SubItems) { x.BackColor = back; x.ForeColor = fore; }
            it.SubItems[0].ForeColor = Theme.Link(back); if (index == hot) it.SubItems[0].Font = Under;
            return it;
        }
        public void Clear() { hot = -1; }
    }

    /// <summary>Карточка: две колонки, "что" и "значение". Длинное значение переносится на следующую строку.</summary>
    class CardPane : Panel
    {
        readonly Label head = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false, AutoSize = false, Name = "cardHead", Tag = Theme.Raw };
        readonly Button shut = new Button { Dock = DockStyle.Right, Text = "Закрыть", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Name = "cardClose" };
        readonly ListView lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false, HeaderStyle = ColumnHeaderStyle.None, AccessibleName = "Всё об устройстве" };
        readonly float k; List<string[]> rows = new List<string[]>(); string title = ""; bool filling, ready; readonly Font bold;
        /// <summary>О чём карточка.</summary>
        public object Key;
        internal readonly Button Take = new Button { Dock = DockStyle.Right, Text = LocalUI.Own, AutoSize = true, Visible = false };
        public event Action Closed;
        public readonly Button Rename = new Button { Dock = DockStyle.Right, Text = "Изменить название...", AutoSize = true };
        readonly Label status = new Label { Dock = DockStyle.Right, AutoSize = true, Padding = new Padding(6, 4, 8, 0) };
        readonly FlowLayoutPanel sections = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        internal readonly CheckBox Star = new CheckBox { Text = ImportantWatch.Star, AutoSize = true, Margin = new Padding(6, 6, 3, 0) };
        internal readonly ComboBox Mark = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Метка" };
        internal readonly Button EditInventory = new Button { Text = "Изменить инвентарь...", AutoSize = true, Margin = new Padding(1) };
        HashSet<string[]> faded = new HashSet<string[]>();
        Story[] pages;
        int section;

        public CardPane(Font font, float scale)
        {
            k = scale; Font = font; bold = new Font(font, FontStyle.Bold); Dock = DockStyle.Bottom; Visible = false; Height = (int)(200 * k);
            var top = new Panel { Dock = DockStyle.Top, Height = (int)(32 * k), Padding = new Padding((int)(4 * k), (int)(1 * k), (int)(2 * k), (int)(1 * k)), BackColor = SystemColors.MenuBar };
            head.Font = bold; top.Controls.Add(head); top.Controls.Add(status); top.Controls.Add(Rename); top.Controls.Add(Take); top.Controls.Add(shut); lv.Columns.Add(""); lv.Columns.Add("");
            Controls.Add(lv); Controls.Add(sections); Controls.Add(top);
            for (int i = 0; i < Story.Sections.Length; i++)
            {
                int index = i;
                var tab = new Button { Text = Story.Sections[i], AutoSize = true, Margin = new Padding(1) };
                tab.Click += delegate { section = index; SelectSection(true); };
                sections.Controls.Add(tab);
            }
            sections.Controls.Add(Star);
            sections.Controls.Add(EditInventory);
            sections.Controls.Add(new Label { Text = "Метка", AutoSize = true, Margin = new Padding(8, 6, 2, 0) });
            Mark.Items.AddRange(Inventory.Marks);
            Mark.Width = (int)(160 * k);
            sections.Controls.Add(Mark);
            shut.Click += delegate { if (Closed != null) Closed(); };
            lv.ClientSizeChanged += delegate { Fill(); }; lv.HandleCreated += delegate { BeginInvoke(new Action(() => { ready = lv.IsHandleCreated; Fill(); })); }; lv.HandleDestroyed += delegate { ready = false; };      // пока окно списка создаётся, ни столбцов, ни строк в нём ещё нет: спросить о них - ошибка
            lv.KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.C) { CopyRows(); e.Handled = true; }
                else if (e.Control && e.KeyCode == Keys.A) foreach (ListViewItem i in lv.Items) i.Selected = true;
            };
        }
        protected override void Dispose(bool all) { base.Dispose(all); if (all) bold.Dispose(); }

        void CopyRows()
        {
            string[] l = lv.SelectedItems.Cast<ListViewItem>().Select(i => (string[])i.Tag).Distinct().Select(r => r[0] + ": " + r[1]).ToArray();
            if (l.Length > 0) try { Clipboard.SetDataObject(string.Join("\r\n", l), true, 5, 100); } catch (System.Runtime.InteropServices.ExternalException) { }
        }

        public void Put(object key, string name, params Story[] data)
        {
            Take.Visible = key is Device && ((Device)key).Received != null;
            bool other = !ReferenceEquals(key, Key); Key = key; name = Story.Plain(name);
            Device device = key as Device;
            sections.Visible = Rename.Visible = status.Visible = device != null;
            pages = data;
            if (other || section >= data.Length) section = 0;
            if (device != null)
            {
                Star.Checked = device.Important;
                Mark.SelectedIndex = (int)device.Mark;
                status.Text = Story.State(device) + "    " + device.IpText;
                int count = data[1].Issues;
                sections.Controls[1].Text = Lang.T(Story.Sections[1]) + (count > 0 ? " (" + count + ")" : "");
            }
            if (device != null && name == "") name = Lang.T("(без имени)");
            if (title != name) { title = name; head.Text = name; }
            SelectSection(other);
        }

        void SelectSection(bool other)
        {
            for (int i = 0; i < Story.Sections.Length; i++) sections.Controls[i].Enabled = section != i;
            EditInventory.Visible = Key is Device && section == 3;
            Story a = pages[section];
            if (!other && a.Rows.Count == rows.Count && a.Rows.Zip(rows, (x, y) => x[0] == y[0] && x[1] == y[1] && a.Faded.Contains(x) == faded.Contains(y)).All(x => x)) return;
            rows = a.Rows; faded = a.Faded; Fill(); if (other && lv.Items.Count > 0) lv.EnsureVisible(0);
        }
        public void Repaint() { Fill(); }

        void Fill()
        {
            if (filling || !ready || !lv.IsHandleCreated || lv.ClientSize.Width < 50) return; filling = true;
            try
            {
                int top = lv.TopItem == null ? 0 : lv.TopItem.Index;
                int one = rows.Count == 0 ? 0 : rows.Max(r => TextRenderer.MeasureText(r[0], lv.Font).Width) + (int)(14 * k); one = Math.Min(one, Math.Max((int)(80 * k), lv.ClientSize.Width * 2 / 5));
                int two = Math.Max((int)(120 * k), lv.Width - one - SystemInformation.VerticalScrollBarWidth - 6);
                lv.BeginUpdate(); lv.Items.Clear(); lv.Columns[0].Width = Lang.Rtl ? two : one; lv.Columns[1].Width = Lang.Rtl ? one : two;
                foreach (string[] r in rows)
                {
                    bool first = true;
                    foreach (string s in Wrap(r[1], two - (int)(14 * k)))
                    {
                        var item = new ListViewItem(Lang.Rtl ? new[] { s, first ? r[0] : "" } : new[] { first ? r[0] : "", s }) { Tag = r };
                        if (faded.Contains(r)) item.ForeColor = Theme.Muted;
                        lv.Items.Add(item);
                        first = false;
                    }
                }
                lv.EndUpdate(); if (top > 0 && top < lv.Items.Count) lv.TopItem = lv.Items[top];
            }
            finally { filling = false; }
        }

        int Wide(string s) { return TextRenderer.MeasureText(s, lv.Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width; }
        bool Fits(string s, int room) { return s.Length <= room && Wide(s) <= room; }      // знак не уже точки
        IEnumerable<string> Wrap(string s, int room)
        {
            string line = "";
            foreach (string word in s.Split(' '))
            {
                string w = word, next = line == "" ? w : line + " " + w;
                if (Fits(next, room)) { line = next; continue; }
                if (line != "") yield return line;
                while (w.Length > 1 && !Fits(w, room))
                {
                    int n = 1, most = Math.Min(w.Length, room); while (n < most) { int mid = (n + most + 1) / 2; if (Wide(w.Substring(0, mid)) <= room) n = mid; else most = mid - 1; }      // делим пополам: длинная строка без пробелов не должна задерживать окно
                    if (n < w.Length && char.IsHighSurrogate(w[n - 1])) n += n > 1 ? -1 : 1; yield return w.Substring(0, n); w = w.Substring(n);
                }
                line = w;
            }
            yield return line;
        }
    }
}
