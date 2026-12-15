// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Главное окно Linux: полоса "Проверить каналы" на вкладке Wi-Fi и значок программы в меню Linux.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace KdgNetScanner
{
    partial class MainWindow
    {
        readonly Border airPanel = new Border { Padding = new Thickness(8, 6), IsVisible = false }; readonly ComboBox airNet = new ComboBox { MinWidth = 200, IsVisible = false }; readonly TextBlock airAsk = new TextBlock { Text = "Ваша сеть:", VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        readonly SelectableTextBlock airText = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap }; Button airGo; List<Bss> air; DateTime airTime; bool airBusy, airFill; string airChosen = "";

        void BuildAir()
        {
            airGo = Act("Проверить каналы", CheckAir); var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { airGo, airAsk, airNet } };
            airPanel.Child = new StackPanel { Spacing = 6, Children = { row, new ScrollViewer { MaxHeight = 170, Content = airText } } };
            airNet.SelectionChanged += delegate { if (airFill) return; airChosen = airNet.SelectedItem as string ?? ""; ShowAir(); };
        }
        void TurnAir() { airPanel.IsVisible = tabs.Current == 2; if (airPanel.IsVisible && airTime == DateTime.MinValue) CheckAir(); }

        void CheckAir()
        {
            if (airBusy) return; airBusy = true; airGo.IsEnabled = false; airText.Text = "Слушаю эфир Wi-Fi, от 10 до 20 секунд...";
            new Thread(() =>
            {
                List<Bss> l = null; string on = "", err = ""; try { l = Air.Listen(out on, out err); } catch (Exception ex) { err = ex.Message; }
                Ui(() => { airBusy = false; airGo.IsEnabled = true; FillAir(l, on, err); });
            }) { IsBackground = true, Name = "wifi" }.Start();
        }
        void FillAir(List<Bss> l, string on, string err)
        {
            bool ok = err == "" && l != null; air = ok ? l : null; airTime = DateTime.Now; airAsk.IsVisible = airNet.IsVisible = ok; if (!ok) { airText.Text = err; return; }
            string own = airChosen != "" && l.Any(b => b.Ssid == airChosen) ? airChosen : Air.Own(l, on, devices.Where(d => d.Online).Select(d => Net.ParseMac(d.Mac)).Where(m => m != null).Select(m => m.Aggregate(0UL, (a, x) => a << 8 | x)));
            airFill = true; airNet.ItemsSource = l.Where(b => b.Ssid != "").OrderByDescending(b => b.Rssi).Select(b => b.Ssid).Distinct().ToList(); airNet.SelectedItem = own == "" ? null : own; airFill = false; ShowAir();
        }
        void ShowAir()
        {
            if (air == null) return; string own = airNet.SelectedItem as string ?? "";      // совет меняет каналы в списке, поэтому даём копию
            string s = own == "" ? "" : Air.Advise(air.Select(b => new Bss { Ssid = b.Ssid, Mac = b.Mac, Rssi = b.Rssi, Mhz = b.Mhz, Lo = b.Lo, Hi = b.Hi, Load = b.Load, Allowed = b.Allowed }).ToList(), own);
            airText.Text = s == "" ? "Слышно точек Wi-Fi: " + Air.Radios(air).Count + ". Какая сеть ваша, понять не удалось: выберите её в списке \"Ваша сеть\"."
                : s + (s.Contains("переключите") && airNet.ItemCount > 1 ? "\n\nЕсли в доме несколько своих сетей, меняйте канал у одной, а потом нажмите \"Проверить каналы\" снова: иначе обе могут оказаться на одном канале." : "") + "\n\nПроверено в " + Dates.Time(airTime) + ".";
        }

        // ---------- значок ----------
        static string Share(string s) { string d = Environment.GetEnvironmentVariable("XDG_DATA_HOME"); return Path.Combine(string.IsNullOrEmpty(d) || !Path.IsPathRooted(d) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share") : d, s); }
        const string WmName = Program.WmName; static string Entry { get { return Share("applications/" + WmName + ".desktop"); } }
        static string Picture { get { return Share("icons/hicolor/256x256/apps/" + WmName + ".png"); } }

        /// <summary>Значок в меню программ только для этого пользователя. Повторное нажатие убирает.</summary>
        void ToggleIcon()
        {
            try
            {
                if (File.Exists(Entry)) { File.Delete(Entry); if (File.Exists(Picture)) File.Delete(Picture); state.Text = "Значок убран из меню программ"; return; }
                Directory.CreateDirectory(Path.GetDirectoryName(Entry)); Directory.CreateDirectory(Path.GetDirectoryName(Picture));
                using (Stream s = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico")) using (var b = Bitmap.DecodeToWidth(s, 256)) b.Save(Picture);
                var q = new StringBuilder("\""); foreach (char c in Environment.ProcessPath) { if ("\"`$\\".IndexOf(c) >= 0) q.Append('\\'); if (c == '%') q.Append('%'); q.Append(c); }
                // В файле .desktop обратная черта сама пишется дважды
                File.WriteAllText(Entry, "[Desktop Entry]\nType=Application\nName=KDG Gold Scanner\nComment=Network scanner\nComment[ru]=Сетевой сканер\nExec=" + q.Append('"').ToString().Replace("\\", "\\\\") + "\nIcon=" + WmName + "\nTerminal=false\nCategories=Network;\nStartupWMClass=" + WmName + "\n");
                state.Text = "Значок добавлен в меню программ. Если перенести программу в другую папку, уберите его и добавьте снова";
            }
            catch (Exception ex) { if (!(ex is IOException || ex is UnauthorizedAccessException)) throw; Say("Значок не добавлен:\n" + ex.Message); }
        }
    }
}
