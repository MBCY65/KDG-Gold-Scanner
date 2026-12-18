// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// USB-приёмники беспроводных мышей, клавиатур, геймпадов, гарнитур. Это не Bluetooth: у каждого производителя свой радиоканал,
// по воздуху такое устройство не распознать, поэтому показываем только приёмники, вставленные в этот компьютер.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace KdgNetScanner
{
    public static class Receivers
    {
        [StructLayout(LayoutKind.Sequential)] struct Key { public Guid Set; public int Id; }
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(IntPtr cls, string e, IntPtr w, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInfo(IntPtr s, int i, byte[] info);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInstanceId(IntPtr s, byte[] info, StringBuilder id, int size, IntPtr need);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDevicePropertyW(IntPtr s, byte[] info, ref Key key, out int type, byte[] data, int size, out int need, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);

        static readonly Guid Mouse = new Guid("4d36e96f-e325-11ce-bfc1-08002be10318"), Keyboard = new Guid("4d36e96b-e325-11ce-bfc1-08002be10318"), Media = new Guid("4d36e96c-e325-11ce-bfc1-08002be10318"),
            Net = new Guid("4d36e972-e325-11ce-bfc1-08002be10318"), Blue = new Guid("e0cbf06c-cd8b-4647-bb8a-263b43f0f974"), XInput = new Guid("d61ca365-5af4-4486-998b-9db734c6ca3d");
        // Приёмники геймпадов, которые по названию не узнать
        static readonly HashSet<string> Pads = new HashSet<string> { "VID_045E&PID_0719", "VID_045E&PID_0291", "VID_045E&PID_02E6", "VID_045E&PID_02FE", "VID_28DE&PID_1142" };
        static readonly Dictionary<string, string> Makers = new Dictionary<string, string> {
            { "046D", "Logitech" }, { "045E", "Microsoft" }, { "145F", "Trust" }, { "1532", "Razer" }, { "1038", "SteelSeries" }, { "0B05", "ASUS" }, { "413C", "Dell" }, { "03F0", "HP" }, { "17EF", "Lenovo" }, { "28DE", "Valve" }, { "2DC8", "8BitDo" }, { "054C", "Sony" }, { "057E", "Nintendo" }, { "1B1C", "Corsair" } };

        class Part { public string Id, Says, Hard, Like, Desc, Maker, Driver; public Guid Class; }

        static readonly Guid Serial = new Guid("4d36e978-e325-11ce-bfc1-08002be10318"), Portable = new Guid("eec5ad98-8080-425f-922a-dabf3de3f69a"), Printer = new Guid("4d36e979-e325-11ce-bfc1-08002be10318");

        /// <summary>Всё, что вставлено в USB этого компьютера. Корневые разветвители самих портов не считаем.</summary>
        public static List<UsbItem> All()
        {
            List<Part> usb = Read("USB"), hid = Read("HID"); List<UsbItem> ports; var l = new List<UsbItem>();
            try { ports = UsbTree.Ports(); } catch (Exception) { ports = new List<UsbItem>(); }      // без скорости, но список покажем
            Dictionary<string, string[]> air = List(usb, hid).GroupBy(r => r[3]).ToDictionary(g => g.Key, g => g.First());
            foreach (Part p in usb.Where(p => Code(p.Id) != "" && !p.Id.Contains("&MI_")))
            {
                string c = Code(p.Id), code = c.Substring(4, 4) + ":" + c.Substring(13, 4), maker; string[] r, lib = Library.Usb(code);
                UsbItem u = ports.FirstOrDefault(x => p.Driver != "" && string.Equals(x.Driver, p.Driver, StringComparison.OrdinalIgnoreCase)) ?? new UsbItem();
                string tail = p.Id.Substring(p.Id.LastIndexOf('\\') + 1); if (!tail.Contains("&")) u.Serial = Clean(tail);      // с "&" - номер придумала Windows
                u.Code = code; u.Name = Clean(p.Says); u.System = Clean(p.Desc); u.Driver = p.Driver; if (u.Name == "" && lib != null) u.Name = lib[0];
                u.Maker = Makers.TryGetValue(c.Substring(4, 4), out maker) ? maker : lib != null ? lib[1] : p.Maker.StartsWith("(") || p.Maker.Contains("USB") ? "" : Clean(p.Maker);      // "USB-совместимое устройство" - не производитель
                if (u.Name == "") u.Name = u.System;
                if (air.TryGetValue(code, out r)) { u.Receiver = true; u.What = r[1]; if (r[2] != "") u.Maker = r[2]; }
                else u.Roles = Roles(usb.Where(x => Code(x.Id) == c).ToList(), hid.Where(x => Code(x.Id) == c).ToList());
                if (u.Hub && u.Roles.Count == 0) u.Roles.Add(Split);
                if (u.What == "" && u.Roles.Count == 0) u.What = "Назначение неизвестно";
                u.Hub |= u.Roles.Contains(Split); l.Add(u);
            }
            return l.OrderBy(u => u.Hub).ThenBy(u => u.Receiver ? 0 : 1).ThenBy(u => u.Name == "").ThenBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        const string Split = "Разветвитель USB";
        static string Clean(string s) { return Names.Tidy(s, 200); }

        // Чем занимается: классы, которые объявило само устройство, и чем его считает Windows
        static List<string> Roles(List<Part> usb, List<Part> hid)
        {
            var l = new List<string>(); Func<string, bool> has = c => usb.Any(x => x.Like.Contains(@"USB\CLASS_" + c)); Func<Guid, bool> set = g => usb.Any(x => x.Class == g);
            if (has("09")) { l.Add(Split); return l; }
            if (set(Blue) || has("E0&SUBCLASS_01&PROT_01")) { l.Add("Адаптер Bluetooth"); return l; }
            if (set(Portable) || has("06")) l.Add("Телефон, фотоаппарат или сканер");
            if (has("08")) l.Add("Диск, флешка или карта памяти");
            if (has("07") || set(Printer)) l.Add("Принтер");
            if (has("0E")) l.Add("Камера или захват видео");
            if (has("01") || set(Media)) l.Add("Звук: колонки, наушники или микрофон");
            if (set(Net)) l.Add("Сетевой адаптер");
            if (hid.Any(h => h.Class == Keyboard)) l.Add("Клавиатура"); if (hid.Any(h => h.Class == Mouse)) l.Add("Мышь");
            if (has("0B")) l.Add("Устройство чтения карт с чипом");
            if (set(Serial)) l.Add("Последовательный порт (COM)");
            if (l.Count == 0 && has("03")) l.Add("Устройство управления");
            return l;
        }

        // Что сейчас вставлено: код, класс и как устройство само назвалось
        static List<Part> Read(string bus)
        {
            var l = new List<Part>();
            IntPtr s = SetupDiGetClassDevs(IntPtr.Zero, bus, IntPtr.Zero, 6);       // 2 - вставлено сейчас, 4 - все классы
            if (s == new IntPtr(-1)) return l;
            int size = IntPtr.Size == 8 ? 32 : 28; var info = new byte[size]; info[0] = (byte)size;
            var name = new Key { Set = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), Id = 4 };
            var hard = new Key { Set = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 3 };
            Func<int, string> about = n => Text(s, info, new Key { Set = hard.Set, Id = n });
            for (int i = 0; SetupDiEnumDeviceInfo(s, i, info); i++)
            {
                var id = new StringBuilder(512);
                if (!SetupDiGetDeviceInstanceId(s, info, id, 512, IntPtr.Zero)) continue;
                l.Add(new Part { Id = id.ToString().ToUpperInvariant(), Says = Text(s, info, name), Hard = Text(s, info, hard).ToUpperInvariant(), Like = about(4).ToUpperInvariant(), Desc = about(14) != "" ? about(14) : about(2), Maker = about(13), Driver = about(11), Class = new Guid(info.Skip(4).Take(16).ToArray()) });
            }
            SetupDiDestroyDeviceInfoList(s);
            return l;
        }

        static string Text(IntPtr s, byte[] info, Key key)
        {
            var b = new byte[2048]; int type, need;
            return SetupDiGetDevicePropertyW(s, info, ref key, out type, b, b.Length, out need, 0) ? Encoding.Unicode.GetString(b, 0, Math.Min(need, b.Length)).TrimEnd('\0') : "";
        }

        static string Code(string id) { return Regex.Match(id, "VID_[0-9A-F]{4}&PID_[0-9A-F]{4}").Value; }

        /// <summary>Название не проводной мыши, а именно приёмника.</summary>
        public static bool IsReceiver(string says) { return Regex.IsMatch(says ?? "", @"receiver|wireless|dongle|2[.,]4\s*g|unifying|lightspeed", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }

        /// <summary>Многие мыши объявляют ещё и клавиатуру (для своих кнопок), поэтому при двух признаках верим названию, если в нём только одно из двух.</summary>
        public static string What(string says, bool mouse, bool keys, bool game, bool sound)
        {
            if (mouse && keys)
            {
                bool m = Regex.IsMatch(says ?? "", @"\b(mouse|mice|trackball)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), k = Regex.IsMatch(says ?? "", @"\b(keyboard|keypad|kb|combo|desktop|set)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (m != k) { if (m) keys = false; else if (Regex.IsMatch(says, @"\b(keyboard|keypad)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) mouse = false; }
            }
            return game ? "Геймпад или другой игровой контроллер" : sound ? "Беспроводные наушники, гарнитура или микрофон"
                : mouse && keys ? "Мышь или клавиатура" : mouse ? "Мышь" : keys ? "Клавиатура" : "Приёмник, назначение неизвестно";
        }

        /// <summary>Строки: название, что это, производитель, код USB.</summary>
        public static List<string[]> List() { return List(Read("USB"), Read("HID")); }
        static List<string[]> List(List<Part> usb, List<Part> hid)
        {
            var l = new List<string[]>();
            foreach (IGrouping<string, Part> g in usb.Where(p => Code(p.Id) != "").GroupBy(p => Code(p.Id)))
            {
                bool pad = Pads.Contains(g.Key);
                Part p = g.FirstOrDefault(x => pad || IsReceiver(x.Says));
                if (p == null || !pad && g.Any(x => x.Class == Net || x.Class == Blue)) continue;       // адаптеры Wi-Fi и Bluetooth - не приёмники
                List<Part> mine = hid.Where(h => Code(h.Id) == g.Key).ToList();
                bool game = pad || g.Any(x => x.Class == XInput) || mine.Any(h => h.Hard.Contains("HID_DEVICE_SYSTEM_GAME"));
                string vid = g.Key.Substring(4, 4), maker, says = Clean(p.Says);
                string[] usbName = Library.Usb(vid + ":" + g.Key.Substring(13, 4));
                if (usbName != null && says == "") says = usbName[0];      // один код бывает у приёмников разных мышей, поэтому собственное название не заменяем
                l.Add(new[] { says == "" ? "(без названия)" : says, What(says, mine.Any(h => h.Class == Mouse), mine.Any(h => h.Class == Keyboard), game, g.Any(x => x.Class == Media)),
                    Makers.TryGetValue(vid, out maker) ? maker : usbName != null ? usbName[1] : "", vid + ":" + g.Key.Substring(13, 4) });
            }
            return l;
        }
    }
}
