// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Bluetooth для Linux: спрашиваем службу BlueZ программами busctl и bluetoothctl, они есть почти в каждой системе. Вид устройства определяет общий Bluetooth.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace KdgNetScanner
{
    public static partial class Bt
    {
        public const string Off = "Bluetooth на этом компьютере выключен. Включить его можно в настройках системы.", NoModule = "Модуль Bluetooth не обнаружен. Чтобы видеть устройства Bluetooth, нужен компьютер с ним или USB-адаптер Bluetooth.", NoTools = "Служба Bluetooth не отвечает. Скорее всего, не установлен пакет bluez или его служба остановлена.";
        /// <summary>Версия модуля этого компьютера. Её сообщает только новая служба BlueZ; пусто - неизвестна.</summary>
        public static string Own = "";
        static bool HasModule() { try { return Directory.Exists("/sys/class/bluetooth") && Directory.EnumerateFileSystemEntries("/sys/class/bluetooth", "hci*").Any(); } catch (IOException) { return false; } }

        static List<Dictionary<string, object>> Objects(string kind)
        {
            string s = Tool.Run("busctl", "--system --timeout=5 call org.bluez / org.freedesktop.DBus.ObjectManager GetManagedObjects", 7000); if (s == "") return null;
            var all = new BusText(s).Next() as Dictionary<string, object>; if (all == null) return null;
            return all.Values.OfType<Dictionary<string, object>>().Where(o => o.ContainsKey(kind)).Select(o =>
            {
                var d = o[kind] as Dictionary<string, object>; object e; var power = o.TryGetValue("org.bluez.Battery1", out e) ? e as Dictionary<string, object> : null; if (d != null && power != null && power.TryGetValue("Percentage", out e)) d["Percentage"] = e; return d;
            }).Where(d => d != null).ToList();
        }
        static string Text(Dictionary<string, object> o, string k) { object e; return o.TryGetValue(k, out e) ? e as string ?? "" : ""; }
        static bool Yes(Dictionary<string, object> o, string k) { return Text(o, k) == "true"; }
        static long Num(Dictionary<string, object> o, string k) { long n; return long.TryParse(Text(o, k), out n) ? n : 0; }

        /// <summary>Около 12 секунд. null - искать нечем, причина в why. Вызывать не из потока окна.</summary>
        public static List<BtItem> Scan(out string why)
        {
            why = ""; if (!HasModule()) { why = NoModule; return null; }
            List<Dictionary<string, object>> on = Objects("org.bluez.Adapter1"); if (on == null) { why = NoTools; return null; } if (!on.Any(a => Yes(a, "Powered"))) { why = Off; return null; }
            Own = on.Where(a => Yes(a, "Powered")).Select(a => Core(Num(a, "Version"))).FirstOrDefault(v => v != "") ?? "";
            // Уровень сигнала служба сообщает, только пока кто-то ищет, поэтому читаем список, не останавливая поиск
            List<Dictionary<string, object>> l;
            try
            {
                var i = new ProcessStartInfo(Tool.Find("bluetoothctl"), "--timeout 15 scan on") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                using (Process p = Process.Start(i)) { p.OutputDataReceived += delegate { }; p.ErrorDataReceived += delegate { }; p.BeginOutputReadLine(); p.BeginErrorReadLine(); Thread.Sleep(11000); l = Objects("org.bluez.Device1"); try { p.Kill(true); } catch (InvalidOperationException) { } }
            }
            catch (System.ComponentModel.Win32Exception) { why = NoTools; return null; }
            if (l == null) { why = NoTools; return null; }
            var all = new Dictionary<ulong, BtItem>();
            foreach (Dictionary<string, object> o in l)
            {
                byte[] mac = KdgNetScanner.Net.ParseMac(Text(o, "Address")); if (mac == null) continue; bool here = o.ContainsKey("RSSI"), known = Yes(o, "Paired") || Yes(o, "Connected"); if (!here && !known) continue;      // слышали когда-то раньше
                BtItem x = Get(all, mac.Aggregate(0UL, (a, b) => a << 8 | b)); x.Connected = Yes(o, "Connected"); x.Paired = Yes(o, "Paired"); if (x.Connected && o.ContainsKey("Percentage")) x.Battery = (int)Num(o, "Percentage"); int rssi = here ? (int)Num(o, "RSSI") : -127; string name = Text(o, "Name"); uint cls = (uint)Num(o, "Class");
                if (name.Replace("-", "").Replace(":", "").Equals(Text(o, "Address").Replace(":", ""), StringComparison.OrdinalIgnoreCase)) name = ""; if (cls != 0) x.Guess = ByClass(cls);
                object e; List<ushort> ids = o.TryGetValue("UUIDs", out e) && e is List<object> ? Short(((List<object>)e).OfType<string>()) : new List<ushort>(); bool told = false; var firms = o.TryGetValue("ManufacturerData", out e) ? e as Dictionary<string, object> : null;
                if (firms != null) foreach (KeyValuePair<string, object> m in firms) { ushort firm; var d = m.Value as List<object>; if (d == null || !ushort.TryParse(m.Key, out firm)) continue; told = true; Hear(x, rssi, name, firm, d.Select(v => byte.Parse((string)v)).ToArray(), ids); }
                if (!told) Hear(x, rssi, name, 0, new byte[0], ids); x.Le = cls == 0; if (Text(o, "AddressType") == "random") x.Version = Since4; Finish(x);      // класс бывает только у обычного Bluetooth
            }
            return all.Values.OrderByDescending(x => x.Connected).ThenByDescending(x => x.Signal == 0 ? -200 : x.Signal).ToList();
        }
    }

    /// <summary>Ответ busctl: сначала вид данных, потом сами данные подряд. Вывод JSON не годится: номера производителей в нём не передаются. Словарь - Dictionary, список - List, остальное - строка.</summary>
    class BusText
    {
        readonly string s; int at;
        public BusText(string text) { s = text; }
        string Word()
        {
            while (at < s.Length && char.IsWhiteSpace(s[at])) at++; if (at >= s.Length) throw new FormatException("busctl");
            if (s[at] != '"') { int i = at; while (at < s.Length && !char.IsWhiteSpace(s[at])) at++; return s.Substring(i, at - i); }
            var b = new List<byte>();
            for (at++; at < s.Length && s[at] != '"'; at++)
            {
                if (s[at] != '\\') { if (s[at] < 128) b.Add((byte)s[at]); else { int n = char.IsSurrogatePair(s, at) ? 2 : 1; b.AddRange(Encoding.UTF8.GetBytes(s.Substring(at, n))); at += n - 1; } continue; }
                char c = s[++at]; if (c >= '0' && c <= '3') { b.Add(Convert.ToByte(s.Substring(at, 3), 8)); at += 2; } else if (c == 'x') { b.Add(Convert.ToByte(s.Substring(at + 1, 2), 16)); at += 2; }
                else { int k = "abfnrtv".IndexOf(c); b.Add(k < 0 ? (byte)c : new byte[] { 7, 8, 12, 10, 13, 9, 11 }[k]); }
            }
            at++; return Encoding.UTF8.GetString(b.ToArray());
        }
        /// <summary>Где кончается один вид, начатый с места i.</summary>
        static int End(string k, int i)
        {
            while (k[i] == 'a') i++; if (k[i] != '{' && k[i] != '(') return i + 1; int deep = 0;
            do { if (k[i] == '{' || k[i] == '(') deep++; else if (k[i] == '}' || k[i] == ')') deep--; i++; } while (deep > 0); return i;
        }
        public object Next() { return Read(Word()); }
        object Read(string k)
        {
            if (k[0] == 'v') return Next(); if (k[0] == '(') { var t = new List<object>(); for (int i = 1; i < k.Length - 1; ) { int e = End(k, i); t.Add(Read(k.Substring(i, e - i))); i = e; } return t; }
            if (k[0] != 'a') return Word(); int n = int.Parse(Word()); if (k[1] != '{') { var l = new List<object>(); for (int i = 0; i < n; i++) l.Add(Read(k.Substring(1))); return l; }
            var d = new Dictionary<string, object>(); for (int i = 0; i < n; i++) { string key = Word(); d[key] = Read(k.Substring(3, k.Length - 4)); } return d;
        }
    }

    class BlueSheet : Sheet<BtItem>
    {
        public BlueSheet() { Widths = new double[] { 230, 280, 180, 130, 150, 170, 150, 140 }; SortCol = -1; Widen(); }
        protected override string[] Heads { get { return new[] { "Имя", "Вероятно, это", "Производитель", "Версия Bluetooth", "Сигнал", "Связь с этим ПК", "В таблице сети", "Адрес" }; } }
        protected override string Text(BtItem x, int c) { return Cell(x, c); }
        public static string Cell(BtItem x, int c) { switch (c) { case 0: return x.Name == "" ? Lang.T("(без имени)") : x.Name; case 1: return Lang.T(Kind.Up(x.Guess)); case 2: return Lang.T(x.Maker); case 3: return Lang.T(x.Version); case 4: return Lang.T(x.SignalText); case 5: return Lang.T(x.StateText); case 6: return x.Twin == "" ? "" : Lang.T("вероятно, " + x.Twin); default: return Macs.Show(x.AddressText); } }
    }

    partial class MainWindow
    {
        readonly BlueSheet blue = new BlueSheet(); readonly TextBlock blueHead = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(9, 5) }; readonly DockPanel bluePanel = new DockPanel { IsVisible = false }; List<BtItem> lastBlue = new List<BtItem>(); bool blueBusy, blueDone, blueOk;      // blueOk - последний поиск удался: ничего не слышно - это тоже ответ

        void BuildBlue() { DockPanel.SetDock(blueHead, Dock.Top); bluePanel.Children.Add(blueHead); bluePanel.Children.Add(blue.Framed()); blue.Sorted += BlueRows; }
        void ScanBlue()
        {
            if (blueBusy) return; blueBusy = blueDone = true; blueHead.Text = "Bluetooth: ищу устройства рядом, около 12 секунд...";
            new Thread(() =>
            {
                List<BtItem> l = null; string why; try { l = Bt.Scan(out why); } catch (Exception ex) { why = "Bluetooth: ошибка. " + ex.Message; }
                Ui(() =>
                {
                    blueBusy = false; lastBlue = l ?? new List<BtItem>(); blueOk = l != null; tabs.Count(TabBlue, l == null ? -1 : l.Count); if (scanner == null && blueOk && Bt.Twins(lastBlue, devices)) SaveList(); BlueRows();
                    blueHead.Text = l == null ? why : "Рядом слышно устройств: " + l.Count + ". " + (Bt.Own == "" ? "" : "Модуль этого компьютера: Bluetooth " + Bt.Own + ". ") + "Здесь видна и техника соседей и прохожих: если её видно, это не значит, что она подключена к вам. У телефонов, часов и меток адрес меняется для защиты от слежки.";
                });
            }) { IsBackground = true, Name = "bluetooth" }.Start();
        }
        void BlueRows()
        {
            int c = blue.SortCol; List<BtItem> l = lastBlue.ToList();
            if (c >= 0) { l = (c == 4 ? l.OrderByDescending(x => x.Signal == 0 ? -200 : x.Signal) : l.OrderBy(x => BlueSheet.Cell(x, c) == "").ThenBy(x => BlueSheet.Cell(x, c), StringComparer.CurrentCultureIgnoreCase)).ToList(); if (blue.SortDown) l.Reverse(); }
            blue.Show(l); var old = cardKey as BtItem; BtItem now = old == null ? null : lastBlue.FirstOrDefault(x => x.Address == old.Address); if (now != null) FillCard(now); else if (old != null) HideCard();
        }
    }
}
