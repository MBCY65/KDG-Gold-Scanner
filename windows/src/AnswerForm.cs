// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Окно "Что это за устройство". Память ответов - в Answer.cs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    /// <summary>Окно "Что это за устройство".</summary>
    public class AnswerForm : Form
    {
        readonly ComboBox what = new ComboBox { Name = "what", DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 20, AccessibleName = "Что это" };
        readonly ComboBox brand = new ComboBox { Name = "brand", AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems, MaxLength = 40, AccessibleName = "Марка" };
        readonly TextBox model = new TextBox { Name = "model", MaxLength = 60, AccessibleName = "Модель" }, mine = new TextBox { Name = "mine", MaxLength = 100, AccessibleName = "Моё название" };
        readonly CheckBox unknown = new CheckBox { Name = "unknown", Text = "Не знаю модель", AutoSize = true };
        readonly Label note = new Label { Name = "note", UseMnemonic = false };
        readonly Button take = new Button { Name = "take", Visible = false, AutoSize = true }, ok = new Button { Name = "ok", Text = "Сохранить" };
        readonly Device d; readonly List<string[]> known = Base.Models();
        string agreed = null, like = ""; string[] auto = { "", "", "" }, shown = { "", "", "" };      // auto - что подставлено автоматически (вид, марка, модель)
        readonly IEnumerable<Device> all;
        public bool Cleared;
        public string What { get { return what.SelectedItem as string ?? ""; } }      // сам пункт, а не надпись: на другом языке надпись переведена
        public string Brand { get { return brand.Text.Trim(); } }
        public string Model { get { return unknown.Checked ? "" : model.Text.Trim(); } }
        public string Mine { get { return mine.Text.Trim(); } }
        string mineStart = "";
        /// <summary>Человек изменил название в окне: сравнение с тем, что окно показало при открытии, а не с исходной строкой (обрезка и пробелы не в счёт, Джон 1387).</summary>
        public bool MineChanged { get { return Mine != mineStart; } }

        public AnswerForm(Device dev, IEnumerable<Device> all, Font font, float k)
        {
            d = dev; this.all = all; Font = font; Text = "Что это за устройство: " + d.IpText;
            FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            Func<int, int> z = v => (int)(v * k); ClientSize = new Size(z(530), z(336));
            int y = z(14);
            Action<string, Control, int> row = (t, c, w) => { Controls.Add(new Label { Text = t, Left = z(12), Top = y + z(3), AutoSize = true }); c.Left = z(110); c.Top = y; c.Width = z(w); Controls.Add(c); y += z(34); };
            row("Что это:", what, 250); row("Марка:", brand, 250);
            Controls.Add(new Label { Left = z(110), Top = y, Width = z(378), Height = z(50), UseMnemonic = false, Text = "Модель перепишите с наклейки снизу или сзади: строка Model или M/N, не S/N. Например: SG108E, а не \"чёрный свитч\"." }); y += z(52);
            row("Модель:", model, 250); unknown.Left = z(370); unknown.Top = model.Top + z(2); Controls.Add(unknown);
            note.Left = z(110); note.Top = y - z(4); note.Width = z(378); note.Height = z(36); Controls.Add(note);
            take.Left = z(110); take.Top = y + z(32); Controls.Add(take); y += z(66);
            row("Моё название:", mine, 250); Controls.Add(new Label { Text = "Любое, как вам удобно: \"Телевизор в спальне\". В интернет не уходит.", Left = z(110), Top = mine.Bottom + z(3), Width = z(408), Height = z(32), UseMnemonic = false });
            var drop = new Button { Name = "drop", Text = "Убрать ответ", Left = z(12), Top = z(298), Width = z(120), Height = z(27), Visible = d.Answered };
            var cancel = new Button { Text = "Отмена", Left = z(428), Top = z(298), Width = z(90), Height = z(27), DialogResult = DialogResult.Cancel };
            ok.SetBounds(z(320), z(298), z(100), z(27)); Controls.AddRange(new Control[] { drop, ok, cancel }); AcceptButton = ok; CancelButton = cancel;

            var photo = new Button { Name = "photo", Text = "С фото...", Left = z(370), Top = brand.Top - z(1), Width = z(118), Height = z(25) }; photo.Click += delegate { FromPhoto(k); }; Controls.Add(photo);
            what.FormattingEnabled = true; what.Format += (s, e) => { if (Lang.Code == "ru") e.Value = Lang.Short(e.Value as string); };
            what.Items.AddRange(Base.Kinds); brand.Items.AddRange(Base.BrandList(all).ToArray());
            Fill(Base.Prefill(d, all));
            unknown.Checked = d.Answered && d.Model == ""; mine.Text = d.CustomName; mineStart = Mine;

            EventHandler look = delegate { Look(); };
            model.TextChanged += look; brand.TextChanged += look; unknown.CheckedChanged += look;
            take.Click += delegate { model.Text = like; model.Focus(); };
            drop.Click += delegate { Cleared = true; DialogResult = DialogResult.OK; };
            ok.Click += delegate { Done(); };
            Look(); Theme.Apply(this); Look();
            Shown += delegate { if (what.SelectedIndex < 0) what.Focus(); else if (brand.Text == "") brand.Focus(); else model.Focus(); };
        }

        /// <summary>Прочитать марку и модель со снимка наклейки. В поля попадает только то, что человек взял кнопкой в окне снимка.</summary>
        void FromPhoto(float k)
        {
            string[] f = PhotoJob.Choose(this, false); if (f.Length == 0) return;
            Control button = Controls["photo"]; button.Enabled = false; Say(Lang.T("Читаю..."), false); Bitmap b = null; bool given = false; Disposed += delegate { if (!given && b != null) b.Dispose(); };
            new Thread(() =>      // большой снимок открывается не сразу, окно не ждёт
            {
                try { b = PhotoRead.Open(f[0]); } catch (Exception) { }
                try { BeginInvoke(new Action(delegate { if (IsDisposed || !Visible) return; given = true; button.Enabled = true; Look(); FromPhoto(b, f[0], k); })); } catch (InvalidOperationException) { if (b != null) b.Dispose(); }      // окно уже закрыли
            }) { IsBackground = true, Name = "photo" }.Start();
        }
        void FromPhoto(Bitmap b, string file, float k)
        {
            if (b == null) { Say(Lang.F("Этот файл не открылся как фотография: {0}", Path.GetFileName(file)), true); return; }
            var models = known.Concat(People.Models()).Concat(all.Where(x => x.SaysModel != "").Select(x => new[] { Base.BrandOf(x.Vendor), x.SaysModel })).ToList(); PhotoLook w;
            try { w = new PhotoLook(b, Brand, unknown.Checked ? "" : model.Text.Trim(), brand.Items.Cast<string>(), models, Font, k, true); } catch (Exception e) { b.Dispose(); if (!PhotoJob.Lack(e)) throw; Say(Lang.T(PhotoJob.Lost), true); return; }
            using (w) if (w.ShowDialog(this) == DialogResult.OK) { if (w.Brand != "") brand.Text = w.Brand; if (w.Model != "") { unknown.Checked = false; model.Text = w.Model; } ok.Focus(); }
        }

        void Set(int i, string v) { if (i == 0) { what.SelectedItem = v; if (what.SelectedItem as string != v) what.SelectedIndex = -1; } else if (i == 1) brand.Text = v; else model.Text = v; }
        void Fill(string[] f) { what.SelectedItem = f[0]; if (what.SelectedItem as string != f[0]) what.SelectedIndex = -1; brand.Text = f[1]; model.Text = f[2]; auto = Now; shown = (string[])f.Clone(); }
        string[] Now { get { return new[] { what.SelectedItem as string ?? "", brand.Text.Trim(), model.Text.Trim() }; } }
        void Say(string s, bool bad) { note.Text = s; note.ForeColor = bad ? Theme.Bad : Theme.Text; }

        void Look()
        {
            model.Enabled = !unknown.Checked; agreed = null; like = ""; string s = unknown.Checked || model.Text.Trim() == "" ? "" : Base.Check(model.Text, Brand, d);
            if (s == "" && !unknown.Checked) like = Base.Near(model.Text, Brand, known);
            take.Visible = like != ""; take.Text = "Да, это " + like;
            Say(unknown.Checked ? "Хорошо. В базу моделей ничего не попадёт." : like != "" ? "Может быть, это " + like + "? Такая модель уже записана. Если нет, просто сохраните." : s.TrimStart('!'), s != "");
        }

        void Done()
        {
            // 1.39 (Джон 192-194): окно открыто раньше, чем пришёл спор, другая модель или переезд на другой адрес. Живая строка - по MAC в текущем списке.
            // Каждое поле отдельно: если человек его не трогал, а подстановка теперь другая - заменяем и просим нажать ещё раз
            if (!d.Answered)
            {
                Device live = d.Mac == "" || all.Contains(d) ? d : all.Where(x => x.Mac == d.Mac).OrderByDescending(x => x.LastSeen).FirstOrDefault() ?? d;
                string[] f = Base.Prefill(live, all), now = Now; bool changed = false;
                for (int i = 0; i < 3; i++) if (now[i] == auto[i] && f[i] != shown[i]) { Set(i, f[i]); auto[i] = Now[i]; shown[i] = f[i]; changed = true; }      /* только подставленные поля: введённое вручную остаётся ручным (Джон 195 C9) */
                if (changed) { Say("Сведения об устройстве изменились, поля обновлены. Проверьте и нажмите \"Сохранить\" ещё раз.", true); return; }
            }
            if (what.SelectedIndex < 0) { Say("Выберите из списка, что это.", true); what.Focus(); return; }
            string s = unknown.Checked ? "" : Base.Check(model.Text, Brand, d);
            if (s.StartsWith("!")) { Say(s.Substring(1), true); model.Focus(); return; }
            // Сомнение показываем один раз: второе нажатие означает "да, именно так"
            if (s != "" && agreed != model.Text) { agreed = model.Text; Say(s + " Если верно, нажмите \"Сохранить\" ещё раз.", true); return; }
            DialogResult = DialogResult.OK;
        }
    }
}
