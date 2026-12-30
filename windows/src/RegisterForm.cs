// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KdgNetScanner
{
    /// <summary>Опись сети: решить по каждому устройству, проверить, сохранить PDF, а когда его подпишут - утвердить.</summary>
    sealed class RegisterForm : Form
    {
        readonly RegisterDesk desk; readonly Func<Scanner> tool; readonly Func<Func<bool>> guard; readonly Func<Form, string, string[], string[], Func<string[], string>, string[]> ask;
        readonly ListView table = new ListView { Name = "devices", View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, ShowItemToolTips = true, HideSelection = false, GridLines = true, AccessibleName = RegisterDesk.Name };
        readonly TextBox purpose = Box("purpose", RegisterDesk.Purpose, 512), responsible = Box("responsible", RegisterDesk.Responsible, 128), place = Box("place", RegisterDesk.Location, 128), company = Box("company", RegisterDesk.Company, 200);
        readonly Label info = Word(""), state = Word("");
        readonly Button write = Key("write", RegisterDesk.Write), yes = Key("yes", RegisterDesk.Yes), no = Key("no", RegisterDesk.No), open = Key("open", RegisterDesk.Undecided), make = Key("make", RegisterDesk.Make), print = Key("print", RegisterDesk.Print), sign = Key("sign", RegisterDesk.Sign), close = Key("close", "Закрыть");
        readonly ComboBox saved = new ComboBox { Name = "saved", DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = RegisterDesk.Saved, Tag = Theme.Raw };
        List<RegisterDesk.Line> picked = new List<RegisterDesk.Line>(); readonly HashSet<TextBox> touched = new HashSet<TextBox>(); bool filling, waiting; Scanner busy;

        static Label Word(string text) { return new Label { Text = text, AutoSize = true, UseMnemonic = false, Margin = new Padding(6, 7, 3, 3) }; }
        static TextBox Box(string name, string text, int most) { return new TextBox { Name = name, MaxLength = most, AccessibleName = text }; }
        static Button Key(string name, string text) { return new Button { Name = name, Text = text, AutoSize = true }; }

        public RegisterForm(Font font, Icon icon, float scale, RegisterDesk desk, Func<Scanner> tool, Func<Func<bool>> guard, Func<Form, string, string[], string[], Func<string[], string>, string[]> ask)
        {
            this.desk = desk; this.tool = tool; this.guard = guard; this.ask = ask;
            Text = RegisterDesk.Name; Font = font; Icon = icon; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            Func<int, int> z = n => (int)(n * scale); var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(z(1160), area.Width - z(60)), Math.Min(z(640), area.Height - z(80))); MinimumSize = new Size(z(560), z(420));
            for (int i = 0; i < RegisterDesk.Heads.Length; i++) table.Columns.Add(Lang.T(RegisterDesk.Heads[i]), z(RegisterDesk.Widths[i]));
            purpose.Width = z(200); responsible.Width = z(150); place.Width = z(120); company.Width = z(230); saved.Width = z(430);
            Func<DockStyle, Control[], FlowLayoutPanel> row = (dock, all) => { var p = new FlowLayoutPanel { Dock = dock, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(z(5), z(2), z(5), z(2)) }; p.Controls.AddRange(all); return p; };
            // Разрешение переносится на другую строку только целиком
            var allow = row(DockStyle.None, new Control[] { Word(RegisterDesk.Allowed), yes, no, open }); allow.WrapContents = false; allow.Margin = allow.Padding = Padding.Empty;
            var top = row(DockStyle.Top, new Control[] { info }); top.SizeChanged += delegate { info.MaximumSize = new Size(Math.Max(z(200), top.Width - z(30)), 0); };
            var fields = row(DockStyle.Bottom, new Control[] { Word(RegisterDesk.Purpose), purpose, Word(RegisterDesk.Responsible), responsible, Word(RegisterDesk.Location), place, write, allow });
            var paper = row(DockStyle.Bottom, new Control[] { Word(RegisterDesk.Company), company, make, state });
            var kept = row(DockStyle.Bottom, new Control[] { Word(RegisterDesk.Saved), saved, print, sign, close });
            Controls.Add(table); Controls.Add(top); Controls.Add(fields); Controls.Add(paper); Controls.Add(kept);
            Theme.Apply(this);
            foreach (TextBox t in new[] { purpose, responsible, place }) { TextBox b = t; b.TextChanged += delegate { if (!filling) { touched.Add(b); write.Enabled = picked.Count > 0; } }; }
            // Выделение меняется несколькими событиями подряд: смотрим один раз, когда оно улеглось
            table.SelectedIndexChanged += delegate { if (filling || waiting || !IsHandleCreated) return; waiting = true; BeginInvoke((Action)delegate { waiting = false; if (!IsDisposed && !filling) Turn(); }); };
            write.Click += delegate { Put(null); }; yes.Click += delegate { Put(Permission.Yes); }; no.Click += delegate { Put(Permission.No); }; open.Click += delegate { Put(Permission.Undecided); };
            make.Click += delegate { if (busy != null) { busy.Stop(); make.Enabled = false; } else Make(); };
            print.Click += delegate { Register r = Chosen; if (r != null) Print(r, false); }; sign.Click += delegate { Sign(); }; close.Click += delegate { Close(); };
            saved.SelectedIndexChanged += delegate { Keys_(); };
            company.Text = desk.LastCompany; Fill(null);
        }

        Register Chosen { get { return saved.SelectedIndex < 0 || saved.SelectedIndex >= desk.All.Count ? null : desk.All[saved.SelectedIndex]; } }

        /// <summary>Перерисовать всё. chosen - какую сохранённую опись выбрать, null - прежнюю или верхнюю.</summary>
        void Fill(string chosen)
        {
            chosen = chosen ?? (Chosen == null ? null : Chosen.Number); var was = new HashSet<Device>(picked.Select(x => x.Device).Where(x => x != null)); int top = table.TopItem == null ? 0 : table.TopItem.Index;
            filling = true; info.Text = desk.Info; table.BeginUpdate(); table.Items.Clear();
            foreach (RegisterDesk.Line line in desk.Lines)
            {
                string[] cells = line.Cells(); var item = new ListViewItem(cells) { Tag = line, ForeColor = line.Bad ? Theme.Warm : line.Entry.Online ? Theme.Text : Theme.Muted, ToolTipText = Theme.Fold(string.Join("  ", cells.Where(x => x != "").ToArray())) };
                table.Items.Add(item); if (line.Device != null && was.Contains(line.Device)) item.Selected = true;
            }
            table.EndUpdate(); if (top > 0 && top < table.Items.Count) try { table.TopItem = table.Items[top]; } catch (NullReferenceException) { }      // так ListView отвечает, пока окно не показано
            saved.Items.Clear(); saved.Items.AddRange(desk.All.Select(r => (object)RegisterDesk.Label(r)).ToArray());
            int at = desk.All.FindIndex(r => r.Number == chosen); saved.SelectedIndex = desk.All.Count == 0 ? -1 : Math.Max(0, at);
            filling = false; Load_();
        }

        /// <summary>Отметили другие строки: набранное относится к прежним, записываем им.</summary>
        void Turn() { if (touched.Count > 0) Try(() => { var next = Marked(); Store_(null); picked = next; Fill(null); }); else Load_(); }
        List<RegisterDesk.Line> Marked() { return table.SelectedItems.Cast<ListViewItem>().Select(x => (RegisterDesk.Line)x.Tag).ToList(); }

        void Load_()
        {
            picked = Marked(); filling = true;
            purpose.Text = RegisterDesk.Same(picked, x => x.Purpose) ?? ""; responsible.Text = RegisterDesk.Same(picked, x => x.Responsible) ?? ""; place.Text = RegisterDesk.Same(picked, x => x.Place) ?? "";
            filling = false; touched.Clear(); Keys_();
        }

        void Keys_()
        {
            // Таблицу не выключаем: выключенную Windows красит белым и в тёмном виде
            bool free = busy == null, some = free && picked.Any(x => x.Device != null);
            purpose.Enabled = responsible.Enabled = place.Enabled = yes.Enabled = no.Enabled = open.Enabled = some; write.Enabled = some && touched.Count > 0;
            company.Enabled = saved.Enabled = free; print.Enabled = free && Chosen != null; sign.Enabled = free && Chosen != null && (desk.Current == null || desk.Current.Number != Chosen.Number);
            make.Enabled = desk.Ready; make.Text = free ? RegisterDesk.Make : RegisterDesk.Stop;
        }

        bool Store_(Permission? allowed)
        {
            if (picked.Count == 0 || touched.Count == 0 && !allowed.HasValue) return false;
            var l = picked; string a = touched.Contains(purpose) ? purpose.Text : null, b = touched.Contains(responsible) ? responsible.Text : null, c = touched.Contains(place) ? place.Text : null;
            touched.Clear(); desk.Put(l, a, b, c, allowed); return true;
        }
        void Put(Permission? allowed) { Try(() => { if (Store_(allowed)) Fill(null); }); }
        void Try(Action go) { try { go(); } catch (Exception ex) { Warn(Lang.T("Ошибка") + "\n" + ex.Message); } }
        void Warn(string s) { Theme.Say(this, s, RegisterDesk.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); }

        async void Make()
        {
            Put(null); bool stopped = false;
            try
            {
                if (desk.Late) Theme.Say(this, RegisterDesk.Old, RegisterDesk.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Scanner sc = busy = tool(); Keys_();
                Func<bool> moved = guard(); await desk.Check(sc.Complete, () => sc.Stopped || moved(), (done, all) => { if (!IsDisposed && all > 0) state.Text = Lang.F("Проверяю службы: {0} из {1}", done, all); });
                stopped = sc.Stopped;
            }
            catch (Exception ex) { stopped = true; if (!IsDisposed) Warn(Lang.T("Ошибка") + "\n" + ex.Message); }
            finally { busy = null; }
            if (IsDisposed) return; state.Text = ""; Keys_(); if (stopped) return;
            Try(() => { Register r = desk.Draft(company.Text); if (r == null) { desk.Look(); Fill(null); return; } if (Print(r, true)) { desk.Look(); Fill(r.Number); } });
        }

        /// <summary>Сначала запись в программе, потом бумага: у каждого листа с номером должна быть своя опись.</summary>
        bool Print(Register r, bool fresh)
        {
            using (var dlg = new SaveFileDialog { Filter = "PDF (*.pdf)|*.pdf", DefaultExt = "pdf", AddExtension = true, Title = Lang.T(RegisterDesk.Name), FileName = RegisterDesk.FileName(r) })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                try { if (fresh) r.Save(); else r = desk.Reread(r); ReportPdf.Save(r, dlg.FileName); state.Text = Lang.T("Сохранено:") + " " + dlg.FileName; return true; }
                catch (Exception ex) { Warn("Файл не сохранён:\n" + ex.Message); return true; }
            }
        }

        void Sign()
        {
            Register r = Chosen; if (r == null) return; Put(null);
            string[] v = ask(this, RegisterDesk.Name, RegisterDesk.SignFields, new[] { r.By, r.Approved ? r.On.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : RegisterDesk.Today }, x => RegisterDesk.Fault(r, x)); if (v == null) return;
            Try(() =>
            {
                if (Theme.Say(this, desk.Question(r), RegisterDesk.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, null, null, true) != DialogResult.Yes) return;
                string bad = desk.Approve(r, v); if (bad != null) { Warn(bad); return; } Fill(r.Number);
            });
        }

        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy != null) busy.Stop(); else if (touched.Count > 0) Try(() => Store_(null)); base.OnFormClosing(e); }
        protected override bool ProcessCmdKey(ref Message m, Keys key)
        {
            if (key == Keys.Escape) { Close(); return true; }
            if (key == Keys.Enter && (purpose.Focused || responsible.Focused || place.Focused)) { Control was = ActiveControl; Put(null); if (was.CanFocus) was.Focus(); return true; }
            if (key == (Keys.Control | Keys.A) && table.Focused) { filling = true; foreach (ListViewItem i in table.Items) i.Selected = true; filling = false; Turn(); return true; }
            return base.ProcessCmdKey(ref m, key);
        }
    }
}
