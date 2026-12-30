// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace KdgNetScanner
{
    sealed class RegisterSheet : Sheet<RegisterDesk.Line>
    {
        public RegisterSheet() { Widths = RegisterDesk.Widths.Select(x => (double)x).ToArray(); CanSort = false; Widen(); }
        protected override string[] Heads { get { return RegisterDesk.Heads; } }
        RegisterDesk.Line last; string[] cells;
        protected override string Text(RegisterDesk.Line row, int c) { if (row != last || c == 0) { cells = row.Cells(); last = row; } return cells[c]; }
        protected override string Tip(RegisterDesk.Line row, int c) { string s = row.Cells()[c]; return s == "" ? null : s; }
        protected override Color Ink(RegisterDesk.Line row) { return row.Bad ? Look.Warm : row.Entry.Online ? Look.Text : Look.Muted; }
    }

    /// <summary>Опись сети: решить по каждому устройству, проверить, сохранить PDF, а когда его подпишут - утвердить.</summary>
    sealed class RegisterWindow : Sub
    {
        readonly RegisterDesk desk; readonly Func<Scanner> tool; readonly Func<Func<bool>> guard; readonly Func<Window, string, string[], string[], Func<string[], string>, Task<string[]>> ask;
        readonly RegisterSheet table = new RegisterSheet(); readonly TextBlock info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8) }, state = new TextBlock { TextWrapping = TextWrapping.Wrap };
        readonly TextBox purpose = new TextBox { Width = 200, MaxLength = 512 }, responsible = new TextBox { Width = 150, MaxLength = 128 }, place = new TextBox { Width = 120, MaxLength = 128 }, company = new TextBox { Width = 230, MaxLength = 200 };
        readonly Button write, yes, no, open, make, print, sign; readonly ComboBox saved = new ComboBox { MinWidth = 300, MaxWidth = 520 };
        List<RegisterDesk.Line> picked = new List<RegisterDesk.Line>(); readonly HashSet<TextBox> touched = new HashSet<TextBox>(); bool filling, closed; Scanner busy;

        public RegisterWindow(Window on, RegisterDesk desk, Func<Scanner> tool, Func<Func<bool>> guard, Func<Window, string, string[], string[], Func<string[], string>, Task<string[]>> ask) : base(on, RegisterDesk.Name, 1160, 640)
        {
            this.desk = desk; this.tool = tool; this.guard = guard; this.ask = ask;
            write = Act(RegisterDesk.Write, () => Put(null)); yes = Act(RegisterDesk.Yes, () => Put(Permission.Yes)); no = Act(RegisterDesk.No, () => Put(Permission.No)); open = Act(RegisterDesk.Undecided, () => Put(Permission.Undecided));
            make = Act(RegisterDesk.Make, () => { if (busy != null) { busy.Stop(); make.IsEnabled = false; } else Make(); }); print = Act(RegisterDesk.Print, async () => { Register r = Chosen; if (r != null) await Print(r, false); }); sign = Act(RegisterDesk.Sign, Sign);
            var dock = new DockPanel();
            Action<Dock, Control> put = (side, c) => { DockPanel.SetDock(c, side); dock.Children.Add(c); };
            Func<Control[], WrapPanel> row = all => { var p = new WrapPanel { Margin = new Thickness(8, 3) }; foreach (Control c in all) { c.Margin = new Thickness(4, 2); c.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(c); } return p; };
            Func<string, TextBlock> word = s => new TextBlock { Text = s };
            put(Dock.Top, info); put(Dock.Bottom, row(new Control[] { word(RegisterDesk.Saved), saved, print, sign, Act("Закрыть", Close) }));
            put(Dock.Bottom, row(new Control[] { word(RegisterDesk.Company), company, make, state }));
            // Разрешение переносится на другую строку только целиком
            var allow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; TextBlock said = word(RegisterDesk.Allowed); said.VerticalAlignment = VerticalAlignment.Center; allow.Children.AddRange(new Control[] { said, yes, no, open });
            put(Dock.Bottom, row(new Control[] { word(RegisterDesk.Purpose), purpose, word(RegisterDesk.Responsible), responsible, word(RegisterDesk.Location), place, write, allow }));
            dock.Children.Add(table.Framed()); Content = dock;
            foreach (TextBox b in new[] { purpose, responsible, place })
            {
                b.TextChanged += delegate { if (!filling && (b.Text ?? "") != (string)b.Tag) { touched.Add(b); write.IsEnabled = picked.Count > 0; } };
                b.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Put(null); b.Focus(); } };
            }
            // Готовая надпись внутри ComboBoxItem в закрытом списке рисуется чёрной, поэтому шаблон
            saved.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Register>((r, _) => { var t = new TextBlock { Text = r == null ? "" : RegisterDesk.Label(r), TextTrimming = TextTrimming.CharacterEllipsis }; t.Classes.Add(Words.Raw); return t; });
            table.Marked += Turn; saved.SelectionChanged += delegate { if (!filling) Free(); };
            Closing += delegate { closed = true; if (busy != null) busy.Stop(); else if (touched.Count > 0) Store_(null); };
            company.Text = desk.LastCompany; Fill(null);
        }

        Register Chosen { get { return saved.SelectedIndex < 0 || saved.SelectedIndex >= desk.All.Count ? null : desk.All[saved.SelectedIndex]; } }

        void Fill(string chosen)
        {
            chosen = chosen ?? Chosen?.Number; var was = new HashSet<Device>(picked.Select(x => x.Device).Where(x => x != null)); Device at = table.Current?.Device;
            filling = true; info.Text = desk.Info; table.Show(desk.Lines); foreach (var x in desk.Lines) if (x.Device != null && was.Contains(x.Device)) { table.Picked.Add(x); if (x.Device == at || table.Current == null) table.Current = x; }
            table.InvalidateVisual(); saved.ItemsSource = desk.All.ToArray();
            saved.SelectedIndex = desk.All.Count == 0 ? -1 : Math.Max(0, desk.All.FindIndex(r => r.Number == chosen)); filling = false; Load_();
        }

        /// <summary>Отметили другие строки: набранное относится к прежним, записываем им.</summary>
        void Turn() { if (filling) return; if (touched.Count > 0) Try(() => { var next = table.Picked.ToList(); Store_(null); picked = next; Fill(null); }); else Load_(); }

        void Load_()
        {
            picked = table.Rows.Where(table.Picked.Contains).ToList(); filling = true;
            Action<TextBox, Func<Register.Entry, string>> set = (b, what) => { string s = RegisterDesk.Same(picked, what) ?? ""; b.Tag = s; b.Text = s; };
            set(purpose, x => x.Purpose); set(responsible, x => x.Responsible); set(place, x => x.Place); filling = false; touched.Clear(); Free();
        }

        void Free()
        {
            bool free = busy == null, some = free && picked.Any(x => x.Device != null);
            purpose.IsEnabled = responsible.IsEnabled = place.IsEnabled = yes.IsEnabled = no.IsEnabled = open.IsEnabled = some; write.IsEnabled = some && touched.Count > 0;
            table.IsEnabled = company.IsEnabled = saved.IsEnabled = free; print.IsEnabled = free && Chosen != null; sign.IsEnabled = free && Chosen != null && desk.Current?.Number != Chosen.Number;
            make.IsEnabled = desk.Ready; make.Content = Lang.T(free ? RegisterDesk.Make : RegisterDesk.Stop);
        }

        bool Store_(Permission? allowed)
        {
            if (picked.Count == 0 || touched.Count == 0 && !allowed.HasValue) return false;
            Func<TextBox, string> typed = b => touched.Contains(b) ? b.Text ?? "" : null; string a = typed(purpose), r = typed(responsible), c = typed(place); touched.Clear(); desk.Put(picked, a, r, c, allowed); return true;
        }
        void Put(Permission? allowed) { Try(() => { if (Store_(allowed)) Fill(null); }); }
        void Try(Action go) { try { go(); } catch (Exception ex) { Warn(Lang.T("Ошибка") + "\n" + ex.Message); } }
        async void Warn(string s) { if (!closed) await Ask.Say(this, s); }

        async void Make()
        {
            Put(null); bool stopped = false;
            try
            {
                if (desk.Late) await Ask.Say(this, RegisterDesk.Old);
                Scanner sc = busy = tool(); Free();
                Func<bool> moved = guard(); await desk.Check(sc.Complete, () => sc.Stopped || moved(), (done, all) => { if (!closed && all > 0) state.Text = Lang.F("Проверяю службы: {0} из {1}", done, all); });
                stopped = sc.Stopped;
            }
            catch (Exception ex) { stopped = true; Warn(Lang.T("Ошибка") + "\n" + ex.Message); }
            finally { busy = null; }
            if (closed) return; state.Text = ""; Free(); if (stopped) return;
            try { Register r = desk.Draft(company.Text); if (r == null) { desk.Look(); Fill(null); } else if (await Print(r, true)) { desk.Look(); Fill(r.Number); } } catch (Exception ex) { Warn(Lang.T("Ошибка") + "\n" + ex.Message); }
        }

        /// <summary>Сначала запись в программе, потом бумага: у каждого листа с номером должна быть своя опись.</summary>
        async Task<bool> Print(Register r, bool fresh)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Lang.T(RegisterDesk.Name), SuggestedFileName = RegisterDesk.FileName(r), DefaultExtension = "pdf", ShowOverwritePrompt = true, FileTypeChoices = new[] { new FilePickerFileType("PDF") { Patterns = new[] { "*.pdf" } } } });
            if (file == null) return false; if (!file.Path.IsAbsoluteUri || !file.Path.IsFile) { Warn("Сохранить можно только в обычную папку."); return false; }
            try { if (fresh) r.Save(); else r = desk.Reread(r); ReportPdf.Save(r, file.Path.LocalPath); state.Text = Lang.T("Сохранено:") + " " + file.Path.LocalPath; } catch (Exception ex) { Warn("Файл не сохранён:\n" + ex.Message); }
            return true;
        }

        async void Sign()
        {
            Register r = Chosen; if (r == null) return; Put(null);
            string[] v = await ask(this, RegisterDesk.Name, RegisterDesk.SignFields, new[] { r.By, r.Approved ? r.On.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : RegisterDesk.Today }, x => RegisterDesk.Fault(r, x)); if (v == null) return;
            try { if (!await Ask.Sure(this, desk.Question(r))) return; string bad = desk.Approve(r, v); if (bad != null) Warn(bad); else Fill(r.Number); } catch (Exception ex) { Warn(Lang.T("Ошибка") + "\n" + ex.Message); }
        }
    }
}
