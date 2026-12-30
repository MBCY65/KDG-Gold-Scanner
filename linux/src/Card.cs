// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Linux: карточка устройства внизу окна и вкладка USB. Что вставлено в USB, рассказывает само ядро в /sys, права администратора не нужны.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KdgNetScanner
{
    static class UsbTree
    {
        const string Root = "/sys/bus/usb/devices";
        static string Read(string dir, string file) { try { return Names.Tidy(File.ReadAllText(Path.Combine(dir, file)), 200); } catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; } }

        public static string Set() { try { return string.Join("|", Directory.GetFileSystemEntries(Root).OrderBy(x => x, StringComparer.Ordinal)); } catch (Exception) { return ""; } }
        public static List<UsbItem> All()
        {
            var l = new List<UsbItem>(); if (!Directory.Exists(Root)) return l; string[] all = Directory.GetFileSystemEntries(Root);
            foreach (string d in all)
            {
                string name = Path.GetFileName(d), v = Read(d, "idVendor"), p = Read(d, "idProduct"); if (v == "" || name.StartsWith("usb")) continue;      // usb1, usb2 - сами порты компьютера
                var u = new UsbItem { Code = (v + ":" + p).ToUpperInvariant(), Name = Read(d, "product"), Maker = Read(d, "manufacturer"), Serial = Read(d, "serial"), Driver = name };
                string[] lib = Library.UsbAny(u.Code); u.Known(lib[0]); if (lib[1] != "" && (u.Maker == "" || Library.Usb(u.Code) != null || System.Text.RegularExpressions.Regex.IsMatch(u.Maker, "^(generic|msft|usb|unknown|manufacturer)\\W*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))) u.Maker = lib[1];      // своё название производителя точнее, чем владелец кода
                string[] ver = Read(d, "version").Split('.'); int a, b; if (ver.Length == 2 && int.TryParse(ver[0], out a) && int.TryParse(ver[1], System.Globalization.NumberStyles.HexNumber, null, out b)) u.Bcd = a << 8 | b;
                string s = Read(d, "speed"); int mbit; if (s == "1.5") u.Speed = 0; else if (int.TryParse(s, out mbit)) { u.Speed = mbit >= 5000 ? 3 : mbit >= 480 ? 2 : 1; u.Super = u.CanSuper = mbit >= 5000; u.SuperPlus = u.CanPlus = mbit >= 10000; }
                try { Able(u, File.ReadAllBytes(Path.Combine(d, "bos_descriptors"))); } catch (IOException) { } catch (UnauthorizedAccessException) { }      // есть в ядрах с 6.11
                u.Roles = Roles(Read(d, "bDeviceClass"), all.Where(x => Path.GetFileName(x).StartsWith(name + ":")).ToList()); u.Hub = u.Roles.Contains(Split); if (u.Roles.Count == 0) u.What = "Назначение неизвестно"; l.Add(u);
            }
            return l.OrderBy(u => u.Hub).ThenBy(u => u.Name == "").ThenBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Что умеет устройство, даже если сейчас работает медленнее: 3 - USB 3, 10 - USB 3.1 и новее.</summary>
        static void Able(UsbItem u, byte[] b)
        {
            for (int at = b.Length > 0 ? b[0] : 0; at > 0 && at + 3 <= b.Length && b[at] >= 3; at += b[at]) 
            {
                int n = b[at]; if (at + n > b.Length) return; if (b[at + 1] != 16) continue;      // оборванной записи не верим
                if (b[at + 2] == 3 && n >= 10 && (b[at + 4] & 8) != 0) u.CanSuper = true;      // список скоростей: третий бит - 5 Гбит/с
                if (b[at + 2] != 10) continue;
                for (int i = at + 12; i + 4 <= at + n; i += 4) { uint v = BitConverter.ToUInt32(b, i); double g = (v >> 16) * new[] { 1e-9, 1e-6, 1e-3, 1 }[v >> 4 & 3]; if (g >= 10) u.CanPlus = u.CanSuper = true; }
            }
        }

        const string Split = "Разветвитель USB";
        static List<string> Roles(string cls, List<string> parts)
        {
            var l = new List<string>(); List<string> c = parts.Select(p => Read(p, "bInterfaceClass") + Read(p, "bInterfaceSubClass") + Read(p, "bInterfaceProtocol")).ToList();
            if (cls == "09" || c.Any(x => x.StartsWith("09"))) { l.Add(Split); return l; } if (c.Any(x => x == "e00101")) { l.Add("Адаптер Bluetooth"); return l; }
            Action<string, string> put = (k, what) => { if (c.Any(x => x.StartsWith(k))) l.Add(what); };
            put("06", "Телефон, фотоаппарат или сканер"); put("08", "Диск, флешка или карта памяти"); put("07", "Принтер"); put("0e", "Камера или захват видео"); put("01", "Звук: колонки, наушники или микрофон");
            if (parts.Any(p => Directory.Exists(Path.Combine(p, "net")))) l.Add("Сетевой адаптер"); put("030101", "Клавиатура"); put("030102", "Мышь"); put("0b", "Устройство чтения карт с чипом");
            if (parts.Any(p => Directory.Exists(Path.Combine(p, "tty")) || Directory.Exists(p) && Directory.GetDirectories(p, "ttyUSB*").Length > 0)) l.Add("Последовательный порт (COM)"); if (l.Count == 0) put("03", "Устройство управления"); return l;
        }
    }

    class UsbSheet : Sheet<UsbItem>
    {
        public UsbSheet() { Widths = new double[] { 280, 310, 210, 120, 270, 110 }; SortCol = -1; CanSort = false; Links = true; Widen(); }
        protected override string[] Heads { get { return new[] { "Название", "Что это", "Производитель", "Версия USB", "Работает сейчас", "Код USB" }; } }
        protected override string Text(UsbItem u, int c) { switch (c) { case 0: return u.NameText; case 1: return u.WhatText; case 2: return u.Maker; case 3: return Lang.T(u.Version); case 4: return Lang.T(u.RateText); default: return u.Code; } }
        protected override Color CellInk(UsbItem u, int c, Color usual) { return c == 4 && u.Slow ? Look.Warm : usual; }
    }

    partial class MainWindow
    {
        readonly UsbSheet usb = new UsbSheet(); readonly TextBlock usbHead = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(9, 5) }; readonly DockPanel usbPanel = new DockPanel { IsVisible = false };
        void ShowUsb()
        {
            if (usbBusy) return; usbBusy = true;      // обычно миллисекунды, но неисправное устройство может задержать ответ
            new System.Threading.Thread(() =>
            {
                List<UsbItem> l; string err = "", was = UsbTree.Set(); try { l = UsbTree.All(); } catch (Exception ex) { l = new List<UsbItem>(); err = ex.Message; }
                Ui(() => { usbBusy = false; if (closing) return; plugged = was; FillUsb(l, err); });      // набор прочитан до списка: перемену между ними увидит следующая проверка
            }) { IsBackground = true, Name = "usb" }.Start();
        }
        bool usbBusy; string plugged;      // null - список ещё не читали: до сканирования или щелчка по вкладке числа на ярлычке нет, как и на остальных (Тим 29.12.2026)
        /// <summary>Вставили или вынули USB: число на ярлычке верно и без щелчка по вкладке (Тим 29.12.2026).</summary>
        void Plugs()
        {
            if (usbBusy || plugged == null) return; string now = UsbTree.Set();
            if (now != plugged) ShowUsb();
        }
        void FillUsb(List<UsbItem> l, string err)
        {
            usb.Show(l); tabs.Count(TabUsb, err != "" ? -1 : l.Count); int slow = l.Count(u => u.Slow);
            usbHead.Text = err != "" ? "Не удалось прочитать список USB. " + err : "Подключено к USB этого компьютера: " + l.Count + "." + (slow == 0 ? "" : " Работают медленнее, чем умеют: " + slow + ".");
            var old = cardKey as UsbItem; if (old == null) return; UsbItem now = l.FirstOrDefault(u => u.Driver == old.Driver && u.Code == old.Code && u.Serial == old.Serial); if (now != null) FillCard(now); else HideCard();
        }

        // ---------- карточка: всё об устройстве, по строке которого щёлкнули ----------
        readonly Grid split = new Grid { RowDefinitions = new RowDefinitions("*,0,0") }; readonly Border cardBox = new Border(); readonly GridSplitter cardLine = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, IsVisible = false };
        readonly TextBlock cardHead = new TextBlock { FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { Words.Raw } }; readonly Grid cardRows = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(9, 2, 18, 8) }; readonly ScrollViewer cardView = new ScrollViewer();
        object cardKey; string cardSays = ""; int cardTab; bool cardShut; double cardHigh = 210;

        readonly WrapPanel sections = new WrapPanel();
        readonly TextBlock cardStatus = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
        Button rename, editInventory;
        readonly CheckBox star = new CheckBox { Content = ImportantWatch.Star, Margin = new Thickness(4, 0, 12, 0) };
        readonly ComboBox markBox = new ComboBox { MinWidth = 144, ItemsSource = Inventory.Marks.Select(Lang.T).ToArray() };
        bool fillingMark;

        async void EditInventory()
        {
            if (cardKey is not Device d) return;
            var values = await Fields("Инвентарь", Inventory.Prompts(), Inventory.Form(d), Inventory.Check, about: new[] { d });
            if (values == null) return;
            Inventory.Apply(memory, d, values);
            SaveList(); Rebuild();
        }

        void SetMark(IEnumerable<Device> selected, DeviceMark mark)
        {
            foreach (Device d in Inventory.Related(memory, selected)) d.Mark = mark;
            SaveList(); Rebuild();
        }
        int section;

        Control BuildCard(Control body)
        {
            DockPanel.SetDock(usbHead, Dock.Top); usbPanel.Children.Add(usbHead); usbPanel.Children.Add(usb.Framed());
            Button shut = Act("Закрыть", () => { cardShut = true; HideCard(); }); shut.Name = "cardClose"; var top = new DockPanel { Margin = new Thickness(9, 3, 5, 3) }; DockPanel.SetDock(shut, Dock.Right); top.Children.Add(shut);
            takeLocal = Act(LocalUI.Own, TakeLocal);
            DockPanel.SetDock(takeLocal, Dock.Right);
            top.Children.Add(takeLocal);
            rename = Act("Изменить название...", () => { if (cardKey is Device d) Edit(this, d); });
            DockPanel.SetDock(rename, Dock.Right); top.Children.Add(rename);
            DockPanel.SetDock(cardStatus, Dock.Right); top.Children.Add(cardStatus);
            foreach (string title in Story.Sections)
            {
                int index = sections.Children.Count;
                var button = Act(title, () => {
                    section = index;
                    FillCard(cardKey); cardView.Offset = new Vector(0, 0);
                });
                button.Margin = new Thickness(1);
                sections.Children.Add(button);
            }
            editInventory = Act("Изменить инвентарь...", EditInventory);
            star.Click += delegate { if (cardKey is Device d) ToggleImportant(new List<Device> { d }); };
            sections.Children.Add(star);
            sections.Children.Add(editInventory);
            sections.Children.Add(Word("Метка"));
            sections.Children.Add(markBox);
            markBox.SelectionChanged += delegate
            {
                if (!fillingMark && cardKey is Device d && markBox.SelectedIndex >= 0)
                    SetMark(new[] { d }, (DeviceMark)markBox.SelectedIndex);
            };
            DockPanel.SetDock(sections, Dock.Top);
            top.Children.Add(cardHead); DockPanel.SetDock(top, Dock.Top);
            cardView.Content = cardRows; cardBox.Child = new DockPanel { Children = { top, sections, cardView } }; cardBox.IsVisible = false; Grid.SetRow(cardLine, 1); Grid.SetRow(cardBox, 2); split.Children.Add(body); split.Children.Add(cardLine); split.Children.Add(cardBox);
            table.Links = blue.Links = netSheet.Links = true;
            table.Linked += (d, link) => { if (!(d is Folder)) OpenCard(d, link); }; blue.Linked += (x, link) => OpenCard(x, link); netSheet.Linked += (x, link) => OpenCard(x, link); usb.Linked += (x, link) => OpenCard(x, link);
            table.Followed = blue.Followed = netSheet.Followed = usb.Followed = () => cardBox.IsVisible; return split;
        }
        /// <summary>Закрытую человеком карточку открывает снова только сама ссылка. Открытая идёт за выбранной строкой.</summary>
        void OpenCard(object key, bool link)
        {
            if (cardShut && !link) return; cardShut = false; cardTab = tabs.Current; FillCard(key); if (cardBox.IsVisible) return;
            cardBox.IsVisible = cardLine.IsVisible = true; ScheduleFit(); split.RowDefinitions[1].Height = new GridLength(5); split.RowDefinitions[2].Height = new GridLength(Math.Min(cardHigh, Math.Max(120, split.Bounds.Height / 2)));
        }
        void HideCard() { if (cardBox.IsVisible) { cardHigh = split.RowDefinitions[2].ActualHeight; ScheduleFit(); } cardBox.IsVisible = cardLine.IsVisible = false; split.RowDefinitions[1].Height = split.RowDefinitions[2].Height = new GridLength(0); cardKey = null; cardSays = ""; }
        /// <summary>Вкладка сменилась: карточка другой таблицы не нужна.</summary>
        void TurnCard() { if (cardKey != null && (cardKey is Device ? tabs.Current >= TabBlue : tabs.Current != cardTab)) HideCard(); }
        /// <summary>После сканирования сведения новые, а устройство могло уйти из списка.</summary>
        void RefreshCard() { var d = cardKey as Device; if (d == null) return; if (table.Rows.Contains(d)) FillCard(d); else HideCard(); }
        /// <summary>Точка та же, если тот же её адрес; канал мог смениться.</summary>
        void NetCard() { var old = cardKey as Bss; if (old == null) return; Bss now = air == null ? null : air.Where(b => b.Mac == old.Mac).OrderBy(b => b.Mhz != old.Mhz).FirstOrDefault(); if (now != null) FillCard(now); else HideCard(); }
        void FillCard(object key)
        {
            Device d = key as Device; BtItem b = key as BtItem; Bss w = key as Bss; UsbItem u = key as UsbItem; bool other = !ReferenceEquals(key, cardKey); cardKey = key;
            takeLocal.IsVisible = d != null && d.Received != null;
            if (other) section = 0;
            sections.IsVisible = cardStatus.IsVisible = rename.IsVisible = d != null;
            List<string[]> l;
            Story page = null;
            if (d != null)
            {
                var pages = Story.Pages(d, Recent(), nets.SelectedItem as Adapter, warnings.Rules);
                page = pages[section];
                l = page.Rows;
                editInventory.IsVisible = section == 3;
                fillingMark = true;
                star.IsChecked = d.Important;
                markBox.SelectedIndex = (int)d.Mark;
                fillingMark = false;
                cardStatus.Text = Story.State(d) + "    " + d.IpText;
                int count = pages[1].Issues;
                ((Button)sections.Children[1]).Content = Lang.T(Story.Sections[1]) + (count > 0 ? " (" + count + ")" : "");
                for (int i = 0; i < Story.Sections.Length; i++) sections.Children[i].IsEnabled = section != i;
            }
            else l = (b != null ? Story.Of(b) : w != null ? Story.Of(w) : Story.Of(u)).Rows;
            string name = d != null ? Story.Name(d) : b != null ? b.Name == "" ? Lang.T("(без имени)") : b.Name : w != null ? w.Cell(0) : u.NameText; name = Story.Plain(name);
            if (d != null && name == "") name = Lang.T("(без имени)");
            string says = name + "\n" + string.Join("\n", l.Select(r => (page != null && page.Faded.Contains(r) ? "1" : "0") + r[0] + "\t" + r[1])); if (says == cardSays) return; cardSays = says; cardHead.Text = Words.Turned(name);      // выделенный человеком текст без нужды не сбиваем
            cardRows.Children.Clear(); cardRows.RowDefinitions.Clear(); int n = 0; var line = new SolidColorBrush(Look.Dark ? Look.Line : Color.FromRgb(224, 224, 224));
            foreach (string[] r in l)
            {
                cardRows.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); var a = new TextBlock { Classes = { Words.Raw }, Text = Words.Turned(r[0]), Margin = new Thickness(0, 3, 18, 3) }; var v = new SelectableTextBlock { Classes = { Words.Raw }, Text = r[1], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3) };
                if (page != null && page.Faded.Contains(r)) a.Foreground = v.Foreground = new SolidColorBrush(Look.Muted);
                if (!Lang.Right(r[1])) { v.FlowDirection = FlowDirection.LeftToRight; if (Lang.Rtl) v.TextAlignment = TextAlignment.Right; }      // адреса и коды и в иврите читаются слева направо
                var rule = new Border { BorderBrush = line, BorderThickness = new Thickness(0, 0, 0, 1) }; Grid.SetColumnSpan(rule, 2); foreach (Control x in new Control[] { rule, a, v }) { Grid.SetRow(x, n); cardRows.Children.Add(x); } Grid.SetColumn(v, 1); n++;
            }
            if (other) cardView.Offset = new Vector(0, 0);
        }
        void PaintCard() { cardBox.Background = new SolidColorBrush(Look.Panel); cardLine.Background = new SolidColorBrush(Look.HeadLine); if (cardKey != null) { cardSays = ""; FillCard(cardKey); } }
    }
}
