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
    /// <summary>Все услышанные сети Wi-Fi; своя закрашена.</summary>
    class NetSheet : Sheet<Bss>
    {
        public string Own = "";
        public NetSheet() { Widths = Bss.Widths.Select(w => w + 15.0).ToArray(); SortCol = -1; Widen(); }
        protected override string[] Heads { get { return Bss.Heads; } }
        protected override string Text(Bss b, int c) { return b.Cell(c); }
        protected override Color? Fill(Bss b) { return Own != "" && b.Ssid == Own ? Look.Mix(Look.Back, Color.FromRgb(0x74, 0xB5, 0x83), 0.4) : (Color?)null; }
    }

    partial class MainWindow
    {
        readonly Border airPanel = new Border { Padding = new Thickness(8, 6), IsVisible = false }; readonly ComboBox airNet = new ComboBox { MinWidth = 200, IsVisible = false }; readonly TextBlock airAsk = new TextBlock { Text = "Ваша сеть:", VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        readonly SelectableTextBlock airText = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap }; readonly NetSheet netSheet = new NetSheet(); readonly TextBlock netHead = new TextBlock { TextWrapping = TextWrapping.Wrap }; Control netBox; Button airGo; List<Bss> air; DateTime airTime; bool airBusy, airFill; string airChosen = "";

        void BuildAir()
        {
            airGo = Act("Проверить каналы", CheckAir); var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { airGo, airAsk, airNet } };
            netBox = netSheet.Framed(); airPanel.Child = new StackPanel { Spacing = 6, Children = { row, new ScrollViewer { MaxHeight = 170, Content = airText }, netHead, netBox } }; netBox.IsVisible = netHead.IsVisible = false; netSheet.Sorted += ShowNets;
            airNet.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((s, n) => new TextBlock { Classes = { Words.Raw }, Text = s }); airNet.SelectionChanged += delegate { if (airFill) return; airChosen = airNet.SelectedItem as string ?? ""; ShowAir(); };
        }
        // Компьютер перешёл в другую сеть: услышанное и выбор относились к прежней
        volatile int airTurn; string lastAir;      // растёт со сменой Wi-Fi, в том числе когда выбрана сеть по кабелю
        void AirMoved(List<Adapter> ad) { string s = Net.AirSign(ad); if (lastAir != null && s != lastAir) { DropAir(); tipsNow = new List<Tip>(); CountTips(null); } lastAir = s; }
        void DropAir() { airTurn++; air = null; airTime = DateTime.MinValue; airChosen = ""; airText.Text = ""; airAsk.IsVisible = airNet.IsVisible = netBox.IsVisible = netHead.IsVisible = false; NetCard(); if (tabs.Current == 2) CheckAir(); }
        void TurnAir() { airPanel.IsVisible = tabs.Current == 2; if (airPanel.IsVisible && airTime == DateTime.MinValue) CheckAir(); }

        void ShowNets()
        {
            if (air == null) return; netSheet.Own = airNet.SelectedItem as string ?? ""; netSheet.Show(Bss.Sorted(air, netSheet.Own, netSheet.SortCol, netSheet.SortDown)); NetCard(); netBox.Height = Math.Min(28 + 22 * air.Count + 20, 190);
            netHead.Text = "Сети Wi-Fi вокруг: " + air.Count + ". " + (netSheet.Own == "" ? "" : "Цветом выделена сеть из списка \"Ваша сеть\". ") + "Пустая ячейка: данных нет.";
        }

        void CheckAir()
        {
            if (airBusy) return; airBusy = true; airGo.IsEnabled = false; airText.Text = "Слушаю эфир Wi-Fi, от 10 до 20 секунд..."; int at = airTurn;
            new Thread(() =>
            {
                List<Bss> l = null; string on = "", err = ""; try { l = Air.Listen(out on, out err); } catch (Exception ex) { err = ex.Message; }
                Ui(() => { airBusy = false; airGo.IsEnabled = true; if (at == airTurn) FillAir(l, on, err); else if (tabs.Current == 2) CheckAir(); });
            }) { IsBackground = true, Name = "wifi" }.Start();
        }
        void FillAir(List<Bss> l, string on, string err)
        {
            bool ok = err == "" && l != null; air = ok ? l : null; airTime = DateTime.Now; airAsk.IsVisible = airNet.IsVisible = ok; netBox.IsVisible = netHead.IsVisible = ok && l.Count > 0; if (!ok) { NetCard(); airText.Text = err; return; }
            string own = airChosen != "" && l.Any(b => b.Ssid == airChosen) ? airChosen : Air.Own(l, on, devices.Where(d => d.Online).Select(d => Net.ParseMac(d.Mac)).Where(m => m != null).Select(m => m.Aggregate(0UL, (a, x) => a << 8 | x)));
            airFill = true; airNet.ItemsSource = l.Where(b => b.Ssid != "").OrderByDescending(b => b.Rssi).Select(b => b.Ssid).Distinct().ToList(); airNet.SelectedItem = own == "" ? null : own; airFill = false; ShowAir();
        }
        void ShowAir()
        {
            if (air == null) return; ShowNets(); string own = airNet.SelectedItem as string ?? "";      // совет меняет каналы в списке, поэтому даём копию
            string s = own == "" ? "" : Air.Advise(air.Select(b => b.Copy()).ToList(), own);
            airText.Text = s == "" ? Air.Silent(air, own)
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
