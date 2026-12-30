// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KdgNetScanner
{
    partial class MainWindow
    {
        readonly Button compare = new Button { Content = "Сравнить" };
        const string DiffTip = "Что изменилось в сети: каждое полное сканирование сохраняется само, с датой и временем. Открывается вкладка \"Снимки\", там можно сравнить любые два";
        void Commands()
        {
            compare.Click += delegate { CompareScans(); };
            ToolTip.SetTip(compare, Lang.T(DiffTip));
            ToolTip.SetTip(tips, Lang.T("Ошибки и узкие места в сети: что видно, вероятная причина и что сделать. Ctrl+T"));
            ToolTip.SetTip(filter, Lang.T("Показать только строки с этим текстом"));
            ToolTip.SetTip(scan, Lang.T("Начать или остановить (F5 / Esc)"));
            ToolTip.SetTip(dirs, Lang.T("Показать общие папки всех устройств с открытым портом 445."));
            table.MacPress = FlipMac;
            table.ActDone = () => table.Paced && devices.Any(d => d.Path != "");
            table.ExplainSpeed = d =>
            {
                var why = SpeedWhy.Row(d);
                if (why != null) Say(why.Text(d));
            };
            table.Question = d => { var m = new ContextMenu(); AddYesNo(m, d); if (Base.NoModel(d)) m.Items.Add(Item(YesText(d), async () => { await Answer(this, d); })); m.Open(table); };
            table.FolderClick = d =>
            {
                if (d.CanRead) { if (dirs.IsEnabled) ReadShares(new[] { d }); }
                else { d.Expanded = !d.Expanded; Rebuild(); }
            };
            table.ContextRequested += (s, e) =>
            {
                e.Handled = true;
                if (!e.TryGetPosition(table, out Point p) || !Table.InHead(p)) { DeviceMenu().Open(table); return; }
                var popup = new ContextMenu();
                if (table.ColumnAt(p.X) == 13)
                {
                    MenuItem measure = Item(pacing ? Pace.Halt : Pace.Go, PaceClick);
                    measure.IsEnabled = pace.IsEnabled || pacing;
                    ToolTip.SetTip(measure, Lang.T(Pace.About));
                    popup.Items.Add(measure); popup.Items.Add(AfterItem()); popup.Items.Add(new Separator());
                }
                FillColumns(popup); popup.Open(table);
            };
        }

        static Button WithTip(string caption, Action click, string tip)
        {
            var b = Act(caption, click); ToolTip.SetTip(b, Lang.T(tip)); return b;
        }

        void StopScan()
        {
            if (scanner == null) return;
            scanner.Stop(); state.Text = "Останавливаю...";
        }

        MenuItem AfterItem()
        {
            MenuItem after = Item(Pace.After, () => { set.PaceAfter = !set.PaceAfter; SaveSettings(); });
            after.ToggleType = MenuItemToggleType.CheckBox; after.IsChecked = set.PaceAfter;
            ToolTip.SetTip(after, Lang.T(Pace.About)); return after;
        }

        void CompareCount(Shot now)
        {
            compare.Content = "Сравнить"; ToolTip.SetTip(compare, Lang.T(DiffTip));
            Shot was = Shot.Files().Where(f => f != now.Path).Take(30).Select(f => Shot.Load(f)).FirstOrDefault(s => s != null && s.Same(now));
            if (was == null) return;
            int n = Diff.Find(was, now).Count(d => d.Kind != Change.Same);
            if (n > 0) compare.Content = "Сравнить (" + n + ")";
            ToolTip.SetTip(compare, Lang.T((n == 0 ? "Ничего не изменилось" : "Изменений: " + n) + " с прошлого сканирования (" + Dates.Exact(was.When) + ").\n" + DiffTip));
        }

        void FlipMac()
        {
            Macs.Colon = set.MacColon = !Macs.Colon; SaveSettings(); Rebuild(); BlueRows();
            state.Text = "MAC показывается и копируется через " + (Macs.Colon ? "двоеточие: AA:BB:CC:DD:EE:FF" : "тире: AA-BB-CC-DD-EE-FF");
        }

        void FillColumns(ItemsControl list)
        {
            list.Items.Clear();
            var mac = Item("MAC через двоеточие", FlipMac);
            mac.ToggleType = MenuItemToggleType.CheckBox; mac.IsChecked = Macs.Colon;
            list.Items.Add(mac); list.Items.Add(new Separator());
            foreach (int c in table.OnScreen.Where(i => i != 0 && (set.Compact ? i != 9 && i != 12 : i != 16) && (i != Table.SubCol || table.SubShown)))
            {
                var m = new MenuItem { Header = Table.Names[c], ToggleType = MenuItemToggleType.CheckBox, IsChecked = !table.Hidden.Contains(c), StaysOpenOnClick = true };
                m.Click += delegate
                {
                    if (!table.Hidden.Remove(c)) table.Hidden.Add(c);
                    m.IsChecked = !table.Hidden.Contains(c); set.ViewHidden = string.Join(",", table.Hidden.Where(x => x != 16 || set.Compact).OrderBy(x => x));
                    FitColumns();
                    table.Show(table.Rows); SaveSettings();
                };
                list.Items.Add(m);
            }
        }

        void Scheme(bool dark)
        {
            set.Dark = dark; Paint(); SaveSettings();
        }

        // Предпросмотр без записи временного цвета в настройки.
        async void PickColor()
        {
            Color? chosen = await ChooseColor("Цвет фона", Look.Parse(set.DarkColor), c => Paint(c));
            if (chosen.HasValue) { set.DarkColor = Hex(chosen.Value); Scheme(true); }
            else Paint();
        }

        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        static readonly string[] standard = { "#8FA3B5", "#D9AE62", "#74B583", "#6FA3DB", "#B08CCB", "#D98F7A", "#5FB5B5" };
        static readonly (string, string)[] tabPalette = { ("Серый", "#8FA3B5"), ("Жёлтый", "#D9AE62"), ("Зелёный", "#74B583"), ("Синий", "#6FA3DB"), ("Фиолетовый", "#B08CCB"), ("Красный", "#D98F7A"), ("Бирюзовый", "#5FB5B5"), ("Розовый", "#D98CAE"), ("Коричневый", "#A98B70") };
        readonly string[] tabColors = new string[7];
        void ColorTabs()
        {
            ToolTip.SetTip(tabs, Lang.T("Правая кнопка на ярлычке: выбрать его цвет"));
            string[] old = set.TabColors.Split(';');
            for (int i = 0; i < Math.Min(old.Length, tabColors.Length); i++)
                if (old[i].Length == 7 && Color.TryParse(old[i], out Color c)) tabColors[i] = Hex(c);
            tabs.Custom = i => Look.Parse(tabColors[i == TabShots ? 6 : i] ?? standard[i == TabShots ? 6 : i]);
            tabs.Customize = (index, label, button) =>
            {
                int i = index == TabShots ? 6 : index;
                string title = "Цвет ярлычка \"" + label + "\"";
                void Save(string value)
                {
                    tabColors[i] = value == standard[i] ? null : value;
                    set.TabColors = tabColors.All(x => x == null) ? "" : string.Join(";", tabColors);
                    tabs.Paint(); SaveSettings();
                }
                var list = new ContextMenu();
                list.Items.Add(new MenuItem { Header = title, IsEnabled = false }); list.Items.Add(new Separator());
                foreach (var (name, value) in tabPalette)
                {
                    MenuItem item = Item(name + (value == standard[i] ? " (обычный)" : ""), () => Save(value));
                    item.Icon = new Border { Width = 15, Height = 15, Background = new SolidColorBrush(Look.Parse(value)) };
                    list.Items.Add(item);
                }
                list.Items.Add(Item("Другой цвет...", async () =>
                {
                    string was = tabColors[i];
                    Color? picked = await ChooseColor(title, tabs.Custom(index), c => { tabColors[i] = Hex(c); tabs.Paint(); }, true);
                    if (picked.HasValue) Save(Hex(picked.Value)); else { tabColors[i] = was; tabs.Paint(); }
                }));
                list.Items.Add(Item("Вернуть обычный", () => Save(null)));
                list.Items.Add(Item("Вернуть обычные у всех", () => { Array.Clear(tabColors); Save(null); }));
                list.Open(button);
            };
        }

        async Task<Color?> ChooseColor(string title, Color chosen, Action<Color> preview, bool tab = false)
        {
            var grid = new StackPanel { Width = 400, Spacing = 6 };
            var code = Word("");
            grid.Children.Add(Paragraph(tab ? "Ведите мышью: ярлычок меняется сразу" : "Ведите мышью: программа перекрашивается сразу"));
            var sliders = new List<Slider>();
            bool changing = false;
            void Preview(Color c)
            {
                chosen = c; code.Text = $"Цвет: #{c.R:X2}{c.G:X2}{c.B:X2}"; preview(c);
            }
            foreach (byte value in new[] { chosen.R, chosen.G, chosen.B })
            {
                var slider = new Slider { Minimum = 0, Maximum = 255, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true, Foreground = new[] { Brushes.Red, Brushes.Green, Brushes.Blue }[sliders.Count] };
                slider.ValueChanged += delegate
                {
                    if (!changing && sliders.Count == 3) Preview(Color.FromRgb((byte)sliders[0].Value, (byte)sliders[1].Value, (byte)sliders[2].Value));
                };
                sliders.Add(slider); grid.Children.Add(slider);
            }
            var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            foreach (var (name, hex) in tab ? tabPalette : new[] { ("Чёрный", "#000000"), ("Обычный тёмный", "#22272E"), ("Нейтральный серый", "#1E1E1E"), ("Графит", "#2D2D30"), ("Серый", "#45464A"), ("Серо-синий", "#26323D"), ("Тёмно-синий", "#0F1E36"), ("Зелёный", "#16291F"), ("Сливовый", "#2B1B33"), ("Кофейный", "#2E241D") })
            {
                Color c = Look.Parse(hex);
                var b = new Button { Background = new SolidColorBrush(c), Width = 34, Height = 30, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
                ToolTip.SetTip(b, Lang.T(name));
                b.Click += delegate { changing = true; sliders[0].Value = c.R; sliders[1].Value = c.G; sliders[2].Value = c.B; changing = false; Preview(c); };
                swatches.Children.Add(b);
            }
            grid.Children.Add(swatches); grid.Children.Add(code); Preview(chosen);
            return await Ask.Box(this, title, grid, "OK", "Отмена", null) ? chosen : null;
        }

        // Проигрываем тот же сигнал через системную звуковую службу.
        static void Chime()
        {
            Task.Run(() =>
            {
                using var sound = new MemoryStream();
                using var w = new BinaryWriter(sound);
                const int rate = 22050; int n = (int)(rate * 1.5);
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
                double[] note = { 659.25, 783.99, 1046.5 };
                for (int i = 0; i < n; i++)
                {
                    double v = 0; for (int j = 0; j < note.Length; j++) { double t = i / (double)rate - j * 0.17; if (t > 0) v += Math.Min(1, t * 200) * Math.Exp(-t * 4.5) * (Math.Sin(2 * Math.PI * note[j] * t) + 0.25 * Math.Sin(4 * Math.PI * note[j] * t)); }
                    w.Write((short)(v * Math.Min(1, (n - i) / 400.0) * 11000));
                }
                foreach (string player in new[] { "paplay", "aplay" })
                {
                    try
                    {
                        using var process = Process.Start(new ProcessStartInfo(Tool.Find(player)) { UseShellExecute = false, RedirectStandardInput = true });
                        sound.Position = 0; sound.CopyTo(process.StandardInput.BaseStream); process.StandardInput.Close();
                        if (!process.WaitForExit(5000)) process.Kill();
                        else if (process.ExitCode == 0) return;
                    }
                    catch (Exception ex) { Debug.WriteLine(ex); }
                }
            });
        }
    }
}
