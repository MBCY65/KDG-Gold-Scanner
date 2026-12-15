// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Эфир Wi-Fi: какие сети слышит этот компьютер и на какой канал лучше перевести свою. Только слушает, никуда не подключается.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace KdgNetScanner
{
    /// <summary>Одна услышанная сеть (одна точка на одном канале).</summary>
    public class Bss
    {
        public string Ssid = "";
        public ulong Mac;
        public int Rssi, Mhz;               // Mhz - частота основного канала
        public int Lo, Hi;                  // занятая полоса, МГц
        public int Load = -1;               // занятость эфира в процентах, если точка её сообщает
        public long Heard;                  // когда слышали в последний раз (время Windows)
        public HashSet<int> Allowed = new HashSet<int>();   // каналы, разрешённые в стране (сообщает сама точка)
        public bool Is24 { get { return Mhz > 2400 && Mhz < 2500; } }
        public bool Is5 { get { return Mhz > 5100 && Mhz < 5900; } }
        public int Channel { get { return Mhz == 2484 ? 14 : Is24 ? (Mhz - 2407) / 5 : (Mhz - 5000) / 5; } }
        public int Wide { get { return Hi - Lo; } }

        // У одной точки несколько сетей: адреса соседние, а первый байт может отличаться
        // У Ruckus сама точка, её 2,4 и 5 ГГц различаются двумя старшими битами четвёртого байта (1B, 5B, 9B)
        const ulong Same = 0xFFFF3FFFFF;
        public bool Near(Bss b, int far) { return Math.Abs((long)(Mac & Same) - (long)(b.Mac & Same)) <= far; }
        public bool SameRadio(Bss b) { return Mhz == b.Mhz && Near(b, 16); }

        /// <summary>Разбор того, что точка рассказывает о себе в маяке: ширина канала, загрузка, разрешённые каналы.</summary>
        public void Read(byte[] ie)
        {
            Lo = Mhz - 10; Hi = Mhz + 10;
            int at = 0, vw = 0, c0 = 0, c1 = 0, side = 0;
            while (at + 2 <= ie.Length)
            {
                int id = ie[at], n = ie[at + 1], p = at + 2;
                if (p + n > ie.Length) break;
                if (id == 11 && n == 5) Load = ie[p + 2] * 100 / 255;
                if (id == 61 && n >= 2) side = (ie[p + 1] & 4) == 0 ? 0 : ie[p + 1] & 3;
                if (id == 192 && n >= 3) { vw = ie[p]; c0 = ie[p + 1]; c1 = ie[p + 2]; }
                if (id == 7)
                    for (int q = p + 3; q + 2 < p + n; q += 3)
                        if (ie[q] < 200) for (int i = 0; i < ie[q + 1] && i < 32; i++) Allowed.Add(ie[q] + i * (ie[q] > 14 ? 4 : 1));
                at = p + n;
            }
            if (side == 1) Hi += 20; else if (side == 3) Lo -= 20;
            if (Is5 && vw > 0 && c0 > 0)
            {
                int mid = c0, half = 40;
                if (vw == 2) half = 80; else if (vw == 1 && c1 > 0 && Math.Abs(c1 - c0) == 8) { mid = c1; half = 80; }
                int f = 5000 + mid * 5;
                if (f - half < Mhz && Mhz < f + half) { Lo = f - half; Hi = f + half; }
            }
        }
    }

    public static partial class Air
    {
        // ---------- совет ----------
        static double Strong(int rssi) { return Math.Max(0, Math.Min(1, (rssi + 90) / 40.0)); }       // -90 почти не слышно, -50 рядом
        static double Harm(Bss b, int lo, int hi)
        {
            int both = Math.Min(b.Hi, hi) - Math.Max(b.Lo, lo);
            if (both <= 0) return 0;
            return Strong(b.Rssi) * Math.Max(0.5, both / (double)(hi - lo));    // даже частичное перекрытие мешает заметно
        }

        class Spot { public int Channel, Lo, Hi; public double Bad; public List<Bss> Who; public bool Radar; }

        static Spot Rate(int ch, int lo, int hi, List<Bss> others)
        {
            var s = new Spot { Channel = ch, Lo = lo, Hi = hi, Radar = hi > 5250 && lo < 5725 };
            s.Who = others.Where(b => b.Rssi > -88 && Harm(b, lo, hi) > 0).ToList();
            s.Bad = s.Who.Sum(b => Harm(b, lo, hi));
            return s;
        }

        static List<Spot> Options(Bss me, List<Bss> others)
        {
            var l = new List<Spot>();
            if (me.Is24) { foreach (int c in new[] { 1, 6, 11 }) l.Add(Rate(c, 2397 + c * 5, 2417 + c * 5, others)); return l; }
            int wide = me.Wide >= 160 ? 160 : me.Wide >= 80 ? 80 : me.Wide >= 40 ? 40 : 20, step = wide / 5;
            bool told = me.Allowed.Any(x => x > 14);
            foreach (int start in new[] { 36, 100, 149 })
                for (int c = start; ; c += step)
                {
                    if (c + step - 4 > (start == 36 ? 64 : start == 100 ? 140 : 165)) break;
                    List<int> need = Enumerable.Range(0, wide / 20).Select(i => c + i * 4).ToList();
                    if (told ? !need.All(me.Allowed.Contains) : start == 149) continue;     // верхние каналы разрешены не везде: только если точка сама так сообщает
                    if (need.Any(x => x >= 120 && x <= 128)) continue;                      // метеорадары: роутер молчит там до 10 минут
                    l.Add(Rate(c, 4990 + c * 5, 4990 + c * 5 + wide, others));
                }
            return l;
        }

        /// <summary>Одна запись на передатчик: несколько сетей одной точки считаются один раз.</summary>
        public static List<Bss> Radios(IEnumerable<Bss> all)
        {
            var l = new List<Bss>();
            foreach (Bss b in all.OrderByDescending(x => x.Rssi)) if ((b.Is24 || b.Is5) && !l.Any(x => x.SameRadio(b))) l.Add(b);
            return l;
        }

        static string Crowd(Spot s, List<Bss> own)
        {
            int n = s.Who.Count, d = n % 10, h = n % 100, far = s.Who.Count(b => b.Rssi < -75);
            if (n == 0) return "других сетей не слышно";
            return n + (d == 1 && h != 11 ? " сеть" : d >= 2 && d <= 4 && (h < 12 || h > 14) ? " сети" : " сетей") + (far == 0 ? "" : far < n ? ", из них слабых " + far : n == 1 ? ", слабая" : ", все слабые") + (s.Who.Any(own.Contains) ? ", считая вашу другую точку" : "");
        }

        /// <summary>Совет словами. Меняет каналы в переданном списке (вторая точка считается с учётом переезда первой), поэтому давать копию.</summary>
        public static string Advise(List<Bss> all, string ssid)
        {
            List<Bss> radios = Radios(all), mine = radios.Where(r => all.Any(b => b.Ssid == ssid && b.SameRadio(r))).ToList();
            if (ssid == "" || mine.Count == 0) return "";
            var points = new List<List<Bss>>();         // одна точка обычно вещает и на 2,4, и на 5 ГГц
            foreach (Bss m in mine)
            {
                List<Bss> p = points.FirstOrDefault(x => x.Count == 1 && x[0].Is24 != m.Is24 && x[0].Near(m, 64));
                if (p == null) points.Add(p = new List<Bss>());
                p.Add(m);
            }
            var t = new List<string>();
            for (int i = 0; i < points.Count; i++)
            {
                if (points.Count > 1) t.Add("Точка " + (i + 1) + " (" + Macs.Show(MacText(points[i][0].Mac)) + (i == 0 ? ", здесь слышна лучше всех" : "") + "):");
                foreach (Bss m in points[i].OrderBy(x => x.Mhz).ToList()) t.Add((points.Count > 1 ? "   " : "") + One(m, radios, mine));
            }
            return string.Join("\r\n", t.ToArray());
        }

        static string One(Bss me, List<Bss> radios, List<Bss> own)
        {
            List<Bss> others = radios.Where(b => b != me).ToList();
            string s = me.Is24 ? "2,4 ГГц: " : "5 ГГц: "; bool wide24 = me.Is24 && me.Wide > 20; int was = me.Channel;
            Spot now = me.Is24 ? Rate(was, me.Mhz - 10, me.Mhz + 10, others) : Rate(was, me.Lo, me.Hi, others);
            Spot best = Options(me, others).OrderBy(x => x.Bad + (x.Radar && x.Lo != now.Lo ? 0.3 : 0)).ThenBy(x => x.Channel).FirstOrDefault();
            bool odd = me.Is24 && was != 1 && was != 6 && was != 11;                  // между группами: мешают сразу две
            bool move = best != null && best.Lo != now.Lo && (now.Bad - best.Bad >= 0.4 && best.Bad <= now.Bad * 0.7 || odd && now.Who.Count > 0 && best.Bad <= now.Bad);
            if (!move)
                s += "оставьте канал " + was + ". " + (now.Who.Count == 0 ? "Других сетей на нём не слышно." : "Рядом на нём " + Crowd(now, own) + ", но заметно более свободного канала нет.");
            else
            {
                s += "переключите с канала " + was + " на канал " + best.Channel + ". Сейчас мешают: " + Crowd(now, own) + "; там: " + Crowd(best, own) + ".";
                // Проценты только измеренные: их сообщают сами точки
                int there = best.Who.Count == 0 || best.Who.Any(b => b.Load < 0) ? -1 : best.Who.Max(b => b.Load);
                if (there >= 0 && me.Load - there >= 5) s += " Эфир сейчас занят на " + me.Load + "%, там на " + there + "%.";
                if (best.Radar) s += " На этом канале роутер обязан уступать радарам: после включения он может минуту молчать, а изредка сам сменит канал. Это нормально.";
                me.Mhz = (me.Is24 ? 2407 : 5000) + best.Channel * 5; me.Lo = best.Lo; me.Hi = best.Hi;
            }
            // После смены канала роутер с шириной "авто 20/40" сам занимает 40 МГц и снова мешает соседям, поэтому о ширине говорим и при переезде
            return s + (wide24 || move && me.Is24 ? " Ширину канала поставьте 20 МГц, не \"авто\" и не 40: 40 МГц занимает почти весь диапазон." : "");
        }

        public static string MacText(ulong m) { return string.Join("-", Enumerable.Range(0, 6).Select(i => (m >> (40 - 8 * i) & 255).ToString("X2")).ToArray()); }

        /// <summary>Какая из услышанных сетей своя: та, к которой подключён ПК, или чья точка есть в таблице сети. Пусто - неясно.</summary>
        public static string Own(List<Bss> all, string connected, IEnumerable<ulong> macs)
        {
            if (connected != "" && all.Any(b => b.Ssid == connected)) return connected;
            List<Bss> l = macs.Select(m => new Bss { Mac = m }).ToList();
            return all.Where(b => b.Ssid != "" && l.Any(d => d.Near(b, 32))).GroupBy(b => b.Ssid).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(b => b.Rssi)).Select(g => g.Key).FirstOrDefault() ?? "";
        }

#if !LINUX
        // ---------- Windows ----------
        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int ver, IntPtr r, out int used, out IntPtr h);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr h, IntPtr r);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr h, IntPtr r, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanScan(IntPtr h, ref Guid i, IntPtr ssid, IntPtr ie, IntPtr r);
        [DllImport("wlanapi.dll")] static extern int WlanGetNetworkBssList(IntPtr h, ref Guid i, IntPtr ssid, int type, bool sec, IntPtr r, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr h, ref Guid i, int op, IntPtr r, out int size, out IntPtr data, IntPtr type);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

        public const string NoModule = "Модуль Wi-Fi не обнаружен. Совет по каналам может дать только компьютер, который сам слышит Wi-Fi, например ноутбук. Если Wi-Fi здесь есть, проверьте, включён ли он в Диспетчере устройств и в BIOS.";
        public const string Disabled = "Модуль Wi-Fi в компьютере есть, но он отключён. Включите его в Диспетчере устройств (Сетевые адаптеры) и нажмите \"Проверить каналы\".";

        /// <summary>Есть ли в компьютере карта Wi-Fi, пусть даже отключённая: у отключённой Windows не показывает сетей, но само устройство видно.</summary>
        public static bool HasCard()
        {
            foreach (string id in Bt.Modules("4d36e972-e325-11ce-bfc1-08002be10318").Where(x => Bt.HasModule(new[] { x })))
                try
                {
                    const string sys = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\";
                    string drv = Microsoft.Win32.Registry.GetValue(sys + @"Enum\" + id, "Driver", null) as string;
                    if (drv != null && Convert.ToString(Microsoft.Win32.Registry.GetValue(sys + @"Control\Class\" + drv, "*IfType", "")) == "71") return true;     // 71 - Wi-Fi
                }
                catch (Exception) { }       // ветка реестра закрыта: считаем, что не знаем
            return false;
        }

        const int Entry = 360;      // размер записи об одной сети (WLAN_BSS_ENTRY)

        static string Ssid(IntPtr p)
        {
            int n = Marshal.ReadInt32(p);
            if (n <= 0 || n > 32) return "";
            var b = new byte[n]; Marshal.Copy(p + 4, b, 0, n);
            return new string(Encoding.UTF8.GetString(b).Where(c => !char.IsControl(c)).ToArray());
        }

        static bool Lost(Bss b, long start) { return b.Heard != 0 && b.Rssi > -75 && b.Heard < start; }

        /// <summary>Windows помнит сеть ещё около двух минут после выключения или смены канала. Громкую сеть, которая за всё прослушивание не отозвалась, и старый канал той же точки убираем; слабые и так слышны не каждый раз.</summary>
        public static List<Bss> Fresh(List<Bss> all, long start)
        {
            return all.Where(b => !Lost(b, start) && !all.Any(x => x.Mac == b.Mac && x.Mhz != b.Mhz && x.Is24 == b.Is24 && x.Heard > b.Heard)).ToList();
        }

        /// <summary>К какой точке подключён этот компьютер и насколько хорошо её слышит; null - не по Wi-Fi.</summary>
        public static WifiLink Linked()
        {
            IntPtr h = IntPtr.Zero, p; int used, size;
            try
            {
                if (WlanOpenHandle(2, IntPtr.Zero, out used, out h) != 0 || WlanEnumInterfaces(h, IntPtr.Zero, out p) != 0) return null;
                var cards = new List<Guid>(); for (int i = 0, n = Marshal.ReadInt32(p); i < n; i++) cards.Add((Guid)Marshal.PtrToStructure(p + 8 + i * 532, typeof(Guid)));
                WlanFreeMemory(p);
                foreach (Guid g in cards)
                {
                    Guid c = g; if (WlanQueryInterface(h, ref c, 7, IntPtr.Zero, out size, out p, IntPtr.Zero) != 0) continue;
                    WifiLink w = null;
                    if (size >= 588 && Marshal.ReadInt32(p) == 1)
                    {
                        w = new WifiLink { Ssid = Ssid(p + 520), Quality = Marshal.ReadInt32(p + 576), Down = Marshal.ReadInt32(p + 580) / 1000, Up = Marshal.ReadInt32(p + 584) / 1000 };
                        for (int j = 0; j < 6; j++) w.Mac = w.Mac << 8 | Marshal.ReadByte(p + 560 + j);
                    }
                    WlanFreeMemory(p); if (w != null) return w;
                }
                return null;
            }
            catch (DllNotFoundException) { return null; }
            finally { if (h != IntPtr.Zero) WlanCloseHandle(h, IntPtr.Zero); }
        }

        /// <summary>От 10 до 20 секунд, вызывать не из потока окна. Пустая ошибка - всё получилось.</summary>
        public static List<Bss> Listen(out string connected, out string err)
        {
            connected = ""; err = "";
            var all = new Dictionary<string, Bss>();
            IntPtr h = IntPtr.Zero;
            try
            {
                int used, e = WlanOpenHandle(2, IntPtr.Zero, out used, out h), bad = 0;
                if (e == 1062) { err = "Служба Wi-Fi в Windows не запущена (Служба автонастройки WLAN)."; return null; }
                if (e != 0) { err = "Windows не дала доступ к Wi-Fi (ошибка " + e + ")."; return null; }
                IntPtr p; var cards = new List<Guid>();
                if (WlanEnumInterfaces(h, IntPtr.Zero, out p) == 0)
                {
                    int n = Marshal.ReadInt32(p);
                    for (int i = 0; i < n; i++) cards.Add((Guid)Marshal.PtrToStructure(p + 8 + i * 532, typeof(Guid)));
                    WlanFreeMemory(p);
                }
                if (cards.Count == 0) { err = HasCard() ? Disabled : NoModule; return null; }
                long start = DateTime.UtcNow.ToFileTimeUtc();
                // Обычно хватает двух прослушиваний; если громкая сеть в них не отозвалась, слушаем ещё, прежде чем решить, что её больше нет
                for (int pass = 0; pass < 2 || pass < 4 && all.Values.Any(b => Lost(b, start)); pass++)
                {
                    foreach (Guid g in cards) { Guid c = g; int x = WlanScan(h, ref c, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); if (x != 0) bad = x; }
                    Thread.Sleep(4500);
                    foreach (Guid g in cards)
                    {
                        Guid c = g; int size;
                        if (WlanQueryInterface(h, ref c, 7, IntPtr.Zero, out size, out p, IntPtr.Zero) == 0)
                        {
                            if (size >= 566 && Marshal.ReadInt32(p) == 1) connected = Ssid(p + 520);
                            WlanFreeMemory(p);
                        }
                        int x = WlanGetNetworkBssList(h, ref c, IntPtr.Zero, 3, false, IntPtr.Zero, out p);
                        if (x != 0) { bad = x; continue; }
                        int total = Marshal.ReadInt32(p), count = Marshal.ReadInt32(p + 4);
                        for (int i = 0; i < count && 8 + (i + 1) * Entry <= total; i++)
                        {
                            IntPtr q = p + 8 + i * Entry; ulong mac = 0;
                            for (int j = 0; j < 6; j++) mac = mac << 8 | Marshal.ReadByte(q + 40 + j);
                            var b = new Bss { Ssid = Ssid(q), Mac = mac, Rssi = Marshal.ReadInt32(q + 56), Mhz = Marshal.ReadInt32(q + 92) / 1000, Heard = Marshal.ReadInt64(q + 80) };
                            long off = (uint)Marshal.ReadInt32(q + 352), len = (uint)Marshal.ReadInt32(q + 356);
                            var ie = new byte[8 + i * Entry + off + len <= total ? (int)len : 0];
                            if (ie.Length > 0) Marshal.Copy(q + (int)off, ie, 0, ie.Length);
                            b.Read(ie);
                            string key = mac.ToString("X") + "/" + b.Mhz; Bss old;
                            if (all.TryGetValue(key, out old)) { b.Heard = Math.Max(b.Heard, old.Heard); if (old.Rssi >= b.Rssi) { old.Heard = b.Heard; continue; } }
                            all[key] = b;
                        }
                        WlanFreeMemory(p);
                    }
                }
                if (all.Count == 0)
                    err = bad == 5 ? "Windows не показывает программам сети Wi-Fi. Разрешите доступ: Параметры, Конфиденциальность, Расположение."
                        : bad == unchecked((int)0x80342002) ? "Wi-Fi на этом компьютере выключен. Включите его (Параметры Windows, Сеть и Интернет, Wi-Fi) и нажмите \"Проверить каналы\"."
                        : "Сетей Wi-Fi не слышно" + (bad == 0 ? "." : " (ошибка " + bad + "). Проверьте, включён ли Wi-Fi.");
                return Fresh(all.Values.ToList(), start);
            }
            catch (DllNotFoundException) { err = NoModule; return null; }
            finally { if (h != IntPtr.Zero) WlanCloseHandle(h, IntPtr.Zero); }
        }
#endif
    }
}
