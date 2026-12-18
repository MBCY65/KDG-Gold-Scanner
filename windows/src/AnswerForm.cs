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
        string agreed = null, like = "";
        public bool Cleared;
        public string What { get { return what.SelectedItem as string ?? ""; } }      // сам пункт, а не надпись: на другом языке надпись переведена
        public string Brand { get { return brand.Text.Trim(); } }
        public string Model { get { return unknown.Checked ? "" : model.Text.Trim(); } }
        public string Mine { get { return mine.Text.Trim(); } }

        public AnswerForm(Device dev, IEnumerable<Device> all, Font font, float k)
        {
            d = dev; Font = font; Text = "Что это за устройство: " + d.IpText;
            FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            Func<int, int> z = v => (int)(v * k); ClientSize = new Size(z(530), z(322));
            int y = z(14);
            Action<string, Control, int> row = (t, c, w) => { Controls.Add(new Label { Text = t, Left = z(12), Top = y + z(3), AutoSize = true }); c.Left = z(110); c.Top = y; c.Width = z(w); Controls.Add(c); y += z(34); };
            row("Что это:", what, 250); row("Марка:", brand, 250);
            Controls.Add(new Label { Left = z(110), Top = y, Width = z(378), Height = z(50), UseMnemonic = false, Text = "Модель перепишите с наклейки снизу или сзади: строка Model или M/N, не S/N. Например: SG108E, а не \"чёрный свитч\"." }); y += z(52);
            row("Модель:", model, 250); unknown.Left = z(370); unknown.Top = model.Top + z(2); Controls.Add(unknown);
            note.Left = z(110); note.Top = y - z(4); note.Width = z(378); note.Height = z(36); Controls.Add(note);
            take.Left = z(110); take.Top = y + z(32); Controls.Add(take); y += z(66);
            row("Моё название:", mine, 250); Controls.Add(new Label { Text = "Любое, как вам удобно: \"Телевизор в спальне\". В интернет не уходит.", Left = z(110), Top = mine.Bottom + z(3), AutoSize = true });
            var drop = new Button { Name = "drop", Text = "Убрать ответ", Left = z(12), Top = z(284), Width = z(120), Height = z(27), Visible = d.Answered };
            var cancel = new Button { Text = "Отмена", Left = z(428), Top = z(284), Width = z(90), Height = z(27), DialogResult = DialogResult.Cancel };
            ok.SetBounds(z(320), z(284), z(100), z(27)); Controls.AddRange(new Control[] { drop, ok, cancel }); AcceptButton = ok; CancelButton = cancel;

            what.Items.AddRange(Base.Kinds); brand.Items.AddRange(Base.BrandList(all).ToArray());
            int sure; Known b = Base.Find(d, out sure); Match m = Regex.Match(d.Says, @"^(\S.{1,40}?) \((.+)\)$");
            string maker = Base.BrandOf(m.Success ? m.Groups[2].Value : ""); if (maker == "") maker = Base.BrandOf(d.Vendor); if (maker == "" && Regex.IsMatch(Kind.Guess(d), "iPhone|iPad|Apple")) maker = "Apple";
            what.SelectedItem = d.Answered ? d.What : b != null && sure > 0 ? b.What : Kind.IsProvider(d) ? "Роутер провайдера" : Base.KindOf(Kind.Guess(d));
            brand.Text = d.Answered ? d.Brand : b != null && sure > 0 ? b.Brand : maker;
            model.Text = d.Answered ? d.Model : b != null && sure > 0 ? b.Model : m.Success && d.SaysModel == m.Groups[1].Value && Base.BrandOf(m.Groups[2].Value) != "" ? m.Groups[1].Value : "";      // имя устройства - не модель
            // Марку и модель, которые показаны в таблице из открытых баз, тоже подставляем: "Да" значит согласие именно с тем, что видно
            Hit h = d.Answered || b != null && sure > 0 ? null : Library.Find(d);
            if (h != null && !h.Weak && h.Brand != "" && Library.Better(d, Kind.Guess(d)) == h.Text && (brand.Text == "" || Base.BrandOf(h.Brand) == Base.BrandOf(brand.Text)))
            {
                string hk = Base.KindOf(h.Kind); if (hk != "" && what.SelectedIndex < 0) what.SelectedItem = hk;
                brand.Text = h.Brand; if (model.Text == "" && !h.Caught) model.Text = h.Model;
            }
            unknown.Checked = d.Answered && d.Model == ""; mine.Text = d.CustomName;

            EventHandler look = delegate { Look(); };
            model.TextChanged += look; brand.TextChanged += look; unknown.CheckedChanged += look;
            take.Click += delegate { model.Text = like; model.Focus(); };
            drop.Click += delegate { Cleared = true; DialogResult = DialogResult.OK; };
            ok.Click += delegate { Done(); };
            Look(); Theme.Apply(this); Look();
            Shown += delegate { if (what.SelectedIndex < 0) what.Focus(); else if (brand.Text == "") brand.Focus(); else model.Focus(); };
        }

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
            if (what.SelectedIndex < 0) { Say("Выберите из списка, что это.", true); what.Focus(); return; }
            string s = unknown.Checked ? "" : Base.Check(model.Text, Brand, d);
            if (s.StartsWith("!")) { Say(s.Substring(1), true); model.Focus(); return; }
            // Сомнение показываем один раз: второе нажатие означает "да, именно так"
            if (s != "" && agreed != model.Text) { agreed = model.Text; Say(s + " Если верно, нажмите \"Сохранить\" ещё раз.", true); return; }
            DialogResult = DialogResult.OK;
        }
    }
}
