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
        public bool Is6 { get { return Mhz > 5924 && Mhz < 7126; } }
        public int Channel { get { return Mhz == 2484 ? 14 : Mhz == 5935 ? 2 : Is24 ? (Mhz - 2407) / 5 : Is6 ? (Mhz - 5950) / 5 : (Mhz - 5000) / 5; } }
        public int Cap;                     // свойства сети из маяка; бит 4 - нужен ключ, -1 - не сообщили
        public int Clients = -1;            // сколько устройств подключено, если точка это сообщает
        public bool Halves;                 // две отдельные полосы по 80 МГц
        public int Lo2, Hi2;                // вторая из них
        public bool WideSure;               // ширину сообщила сама точка; иначе Lo-Hi только для расчёта
        public bool NoDbm; public int Quality = -1;     // карта не измеряет силу в дБм: есть только условное качество в процентах или ничего
        public string Gen = "", Guard = ""; // поколение и защита; пусто - точка не сообщила
        public int Wide { get { return Hi - Lo; } }

        // У одной точки несколько сетей: адреса соседние, а первый байт может отличаться
        // У Ruckus сама точка, её 2,4 и 5 ГГц различаются двумя старшими битами четвёртого байта (1B, 5B, 9B)
        const ulong Same = 0xFFFF3FFFFF;
        public bool Near(Bss b, int far) { return Math.Abs((long)(Mac & Same) - (long)(b.Mac & Same)) <= far; }
        public Bss Copy() { return (Bss)MemberwiseClone(); }
        public bool SameRadio(Bss b) { return Mhz == b.Mhz && Near(b, 16); }

        /// <summary>Разбор того, что точка рассказывает о себе в маяке: ширина канала, загрузка, разрешённые каналы.</summary>
        public void Read(byte[] ie)
        {
            Lo = Mhz - 10; Hi = Mhz + 10;
            int at = 0, vw = 0, c0 = 0, c1 = 0, side = 0, gen = 0, wide = -1, mid6 = 0, wide7 = -1, mid7 = 0, far = 0; bool fast = false, rates = false, ht = false, wpa = false, broken = false, odd = false;
            var keys = new HashSet<int>(); bool ent2 = false, ent3 = false, entAny = false;
            while (at + 2 <= ie.Length)
            {
                int id = ie[at], n = ie[at + 1], p = at + 2;
                if (p + n > ie.Length) { broken = true; break; }
                if (id == 11 && n == 5) { Load = ie[p + 2] * 100 / 255; Clients = ie[p] | ie[p + 1] << 8; }
                if (id == 1 || id == 50) for (int i = 0; i < n; i++) { int r = ie[p + i] & 127; if (r == 12 || r == 18 || r == 24 || r == 36 || r == 48 || r == 72 || r == 96 || r == 108) fast = rates = true; else if (r == 2 || r == 4 || r == 11 || r == 22) rates = true; }
                if (id == 45 && n >= 26) gen = Math.Max(gen, 4);
                if (id == 191 && n >= 12 && !Is24) gen = Math.Max(gen, 5);       // на 2,4 ГГц пятого поколения в стандарте нет
                if (id == 48) Keys(ie, p, n, keys, ref broken, ref ent2, ref ent3, ref entAny);
                if (id == 221 && n >= 4)
                {
                    int who = ie[p] << 24 | ie[p + 1] << 16 | ie[p + 2] << 8 | ie[p + 3];
                    if (who == 0x0050F201) { if (n >= 6 && ie[p + 4] == 1 && ie[p + 5] == 0 && Whole(ie, p + 6, p + n)) wpa = true; else broken = true; }
                    if (who == 0x506F9A29 || who == 0x506F9A2A) Keys(ie, p + 4, n - 4, keys, ref broken, ref ent2, ref ent3, ref entAny);      // новые точки прячут WPA3 от старых устройств в отдельное поле
                }
                if (id == 255 && n > 0)
                    switch (ie[p])
                    {
                        case 35: if (n >= 22) gen = Math.Max(gen, 6); break;
                        case 108: if (n >= 15) gen = Math.Max(gen, 7); break;
                        case 152: if (n >= 5) gen = Math.Max(gen, 8); break;
                        case 36:        // на 6 ГГц ширина канала сообщается только здесь
                            if (n < 7) break; int has = ie[p + 1] | ie[p + 2] << 8 | ie[p + 3] << 16, o = p + 7 + ((has & 0x4000) != 0 ? 3 : 0) + ((has & 0x8000) != 0 ? 1 : 0);
                            if (Is6 && (has & 0x20000) != 0 && o + 5 <= p + n && wide < 0) 
                            {
                                wide = ie[o + 1] & 3; mid6 = ie[o + 2]; int gap = Math.Abs(ie[o + 3] - mid6);
                                if (wide == 3 && !Holds(2, mid6)) odd = true;      // первой называют середину той половины, где основной канал
                                if (wide == 3 && gap == 8) { if (!odd) mid6 = ie[o + 3]; else wide = 2; }
                                else if (wide == 3) { wide = 2; if (gap > 16 && Mid(2, ie[o + 3])) far = 5950 + ie[o + 3] * 5; else odd = true; }      // другие сочетания стандарт не определяет
                            }
                            break;
                        case 106: if (n >= 9 && (ie[p + 1] & 1) != 0) { wide7 = ie[p + 6] & 7; mid7 = wide7 >= 3 ? ie[p + 8] : ie[p + 7]; if (wide7 >= 3 && (!Holds(wide7 - 1, ie[p + 7]) || Math.Abs(ie[p + 8] - ie[p + 7]) != 4 << wide7 - 2)) wide7 = -1; } break;
                    }
                if (id == 61 && n >= 22) { ht = true; side = (ie[p + 1] & 4) == 0 ? 0 : ie[p + 1] & 3; if (side == 2 || side != 0 && !Mid(1, Channel + (side == 1 ? 2 : -2))) { side = 0; odd = true; } }
                if (id == 192 && n >= 5) { vw = ie[p]; c0 = ie[p + 1]; c1 = ie[p + 2]; }
                if (id == 7)
                    for (int q = p + 3; q + 2 < p + n; q += 3)
                        if (ie[q] < 200) for (int i = 0; i < ie[q + 1] && i < 32; i++) Allowed.Add(ie[q] + i * (ie[q] > 14 ? 4 : 1));
                at = p + n;
            }
            if (at + 1 == ie.Length && ie[at] != 0) broken = true;      // от поля остался один номер
            WideSure = !Is6 && (gen >= 4 ? ht : rates);
            if (side == 1) Hi += 20; else if (side == 3) Lo -= 20;
            if (Is5 && vw > 0 && c0 > 0)
            {
                int gap = Math.Abs(c1 - c0); bool full = vw == 1 && c1 > 0 && gap == 8, two = c1 > 0 && (vw == 3 || vw == 1) && gap > 16;
                if (vw > 3 || vw == 3 && !two || vw == 1 && c1 > 0 && !full && !two || full && !Holds(2, c0) || two && !Mid(2, c1)) odd = true;
                if (full && !Holds(2, c0)) full = false;
                if (Take(vw == 2 || full ? 3 : 2, 3, full ? c1 : c0)) { WideSure = true; if (two) far = 5000 + c1 * 5; } else odd = true;
            }
            // Непригодные сведения Wi-Fi 7 не должны портить ширину, которую точка назвала по-старому
            if (Take(wide, 3, mid6)) WideSure = true; else if (wide >= 0) odd = true;
            if (Take(wide7, Is6 ? 4 : Is5 ? 3 : 1, mid7)) { WideSure = true; far = 0; odd = false; }
            if (odd) { WideSure = false; far = 0; }      // половина, которой не может быть, не должна стать помехой другим
            if (far > 0) { Halves = true; Lo2 = far - 40; Hi2 = far + 40; }
            if (ie.Length == 0) return;       // маяк не дали прочитать: не гадаем
            Gen = gen == 8 ? "Wi-Fi 8 (bn)?" : gen == 7 ? "Wi-Fi 7 (be)" : gen == 6 ? (Is6 ? "Wi-Fi 6E (ax)" : "Wi-Fi 6 (ax)") : gen == 5 ? "Wi-Fi 5 (ac)" : gen == 4 ? "Wi-Fi 4 (n)" : !rates ? "" : Is5 ? "802.11a" : Is24 ? (fast ? "802.11g" : "802.11b") : "";
            Func<int[], bool> any = l => l.Any(keys.Contains);
            bool psk = any(new[] { 2, 4, 6, 19, 20 }), sae = any(new[] { 8, 9, 24, 25 });
            // Номер поколения у входа по учётной записи пишем, только когда он следует из способов входа однозначно
            if (broken) Guard = "неизвестная";      // часть сведений испорчена: остальным о защите не верим
            else if (entAny) Guard = "Enterprise";
            else if (ent2 || ent3) Guard = (ent2 ? wpa ? "WPA/WPA2" : "WPA2" : "") + (ent2 && ent3 ? "/" : "") + (ent3 ? "WPA3" : "") + " Enterprise";
            else if (psk || sae) Guard = (wpa ? "WPA/" : "") + (psk ? "WPA2" : "") + (psk && sae ? "/" : "") + (sae ? "WPA3" : "");
            else if (keys.Contains(18)) Guard = "без пароля, но шифруется";
            else if (keys.Count > 0) Guard = "неизвестная";
            else if (wpa) Guard = "WPA, устаревшая";
            else Guard = Cap < 0 ? "" : !rates ? "неизвестная" : (Cap & 16) != 0 ? "похоже на WEP, ненадёжно" : "без пароля, не шифруется";
        }

        // Какие середины полос бывают: 20, 40, 80, 160 и 320 МГц (0-4)
        bool Mid(int wide, int ch)
        {
            if (Is24) return wide == 0 ? ch >= 1 && ch <= 14 : wide == 1 && ch >= 3 && ch <= 11;
            if (Is6) return wide == 0 && ch == 2 || ch > 0 && ch <= 233 && (ch - (wide == 4 ? 31 : (2 << wide) - 1)) % (wide == 4 ? 32 : 4 << wide) == 0 && 5950 + ch * 5 + (10 << wide) <= 7125 && ch >= (2 << wide) - 1;
            int first = (2 << wide) + 34; if (wide > 3) return false;      // 36, 38, 42, 50
            return new[] { new[] { 36, 64 }, new[] { 100, 144 }, new[] { 149, 177 } }.Any(b => ch - 2 * ((1 << wide) - 1) >= b[0] && ch + 2 * ((1 << wide) - 1) <= b[1] && (ch - (first - 36) - b[0]) % (4 << wide) == 0);
        }

        // Середина допустима, и основной канал лежит внутри этой полосы
        bool Holds(int wide, int mid) { int f = (Is24 ? 2407 : Is6 ? 5950 : 5000) + mid * 5; return Mid(wide, mid) && Math.Abs(f - Mhz) < 10 << wide; }

        // Старое поле WPA после версии: общий шифр, шифры, способы входа, свойства. Чего-то с конца может не быть, но оборванного быть не должно
        static bool Whole(byte[] b, int q, int end)
        {
            if (q == end) return true; q += 4;
            for (int i = 0; i < 2 && q != end; i++) { if (q + 2 > end) return false; int c = b[q] | b[q + 1] << 8; q += 2 + 4 * c; if (c == 0) return false; }
            return q == end || q + 2 == end;
        }

        // Полоса шириной 20, 40, 80, 160 или 320 МГц вокруг названной середины; основной канал обязан быть внутри
        bool Take(int wide, int most, int mid)
        {
            if (wide < 0 || wide > most || !Mid(wide, mid)) return false;
            int half = 10 << wide, f = Is6 && mid == 2 ? 5935 : (Is24 ? 2407 : Is6 ? 5950 : 5000) + mid * 5; if (f - half >= Mhz || Mhz >= f + half) return false;
            Lo = f - half; Hi = f + half; return true;
        }

        // Способы входа из поля защиты (RSN): версия, общий шифр, шифры, потом нужный список. Отсутствующий хвост по стандарту значит вход по учётной записи, оборванный - поле испорчено
        static void Keys(byte[] b, int at, int n, HashSet<int> keys, ref bool broken, ref bool ent2, ref bool ent3, ref bool entAny)
        {
            int end = at + n, q = at + 2, c; var mine = new HashSet<int>(); bool must = false;
            if (n < 2 || (b[at] | b[at + 1] << 8) != 1) { broken = true; return; }
            if (q < end) { q += 4; if (q > end) { broken = true; return; } }
            if (q < end) { if (q + 2 > end) { broken = true; return; } c = b[q] | b[q + 1] << 8; q += 2 + 4 * c; if (c == 0 || q > end) { broken = true; return; } }
            if (q < end)
            {
                if (q + 2 > end) { broken = true; return; } c = b[q] | b[q + 1] << 8; q += 2; if (c == 0 || q + 4 * c > end) { broken = true; return; }
                for (int i = 0; i < c; i++, q += 4) mine.Add(b[q] == 0 && b[q + 1] == 0x0F && b[q + 2] == 0xAC ? b[q + 3] : 1000);
            }
            else mine.Add(1);
            if (q < end) { if (q + 2 > end) { broken = true; return; } must = (b[q] & 64) != 0; q += 2; }
            if (q < end) { if (q + 2 > end) { broken = true; return; } q += 2 + 16 * (b[q] | b[q + 1] << 8); if (q > end) { broken = true; return; } }      // ключи прежних подключений
            if (q < end && q + 4 > end) { broken = true; return; }      // шифр служебных кадров
            keys.UnionWith(mine); bool old = mine.Contains(1) || mine.Contains(3), sha = mine.Contains(5);
            if (mine.Contains(12) || mine.Contains(13)) ent3 = true;
            if (old && !sha) ent2 = true; else if (sha && !old && must) ent3 = true; else if (old || sha) entAny = true;
            if (new[] { 11, 14, 15, 16, 17, 22, 23 }.Any(mine.Contains)) entAny = true;
        }

        // ---------- как показать ----------
        public string BandText { get { return Is24 ? "2,4 ГГц" : Is5 ? "5 ГГц" : Is6 ? "6 ГГц" : ""; } }
        public string WideText { get { return !WideSure ? "" : Halves ? "80+80 МГц" : Wide + " МГц"; } }
        public string SignalText { get { return NoDbm ? Quality < 0 ? "" : "качество " + Quality + "%" : (Rssi >= -55 ? "отличный" : Rssi >= -67 ? "хороший" : Rssi >= -75 ? "средний" : "слабый") + " (" + Rssi + " дБм)"; } }
        public string Maker { get { if ((Mac >> 40 & 2) != 0) return ""; string v = Oui.Find(Air.MacText(Mac)); return v.StartsWith("(") ? "" : v; } }
        public static readonly string[] Heads = { "Сеть", "Версия Wi-Fi", "Диапазон", "Канал", "Ширина", "Сигнал", "Защита", "Эфир занят", "Подключено", "Производитель", "Адрес точки" };
        public static readonly int[] Widths = { 190, 105, 75, 55, 80, 135, 190, 85, 90, 170, 130 };
        /// <summary>Ячейка таблицы сетей. Пусто - данных нет. Имя сети - чужой текст, не переводится.</summary>
        public string Cell(int c)
        {
            switch (c)
            {
                case 0: return Ssid == "" ? Lang.T("(имя скрыто)") : Ssid;
                case 1: return Gen;
                case 2: return Lang.T(BandText);
                case 3: return Channel.ToString();
                case 4: return Lang.T(WideText);
                case 5: return Lang.T(SignalText);
                case 6: return Lang.T(Guard);
                case 7: return Load < 0 ? "" : Load + "%";
                case 8: return Clients < 0 ? "" : Clients.ToString();
                case 9: return Maker;
                default: return Macs.Show(Air.MacText(Mac));
            }
        }
        /// <summary>Порядок строк: столбец -1 - сначала своя сеть, дальше по силе сигнала. Пустые ячейки всегда внизу.</summary>
        public static List<Bss> Sorted(IEnumerable<Bss> all, string own, int col, bool down)
        {
            List<Bss> l = all.OrderBy(b => b.SignalText == "").ThenByDescending(b => b.Rssi).ToList();
            if (col < 0) return l.OrderBy(b => own != "" && b.Ssid == own ? 0 : 1).ToList();
            if (col == 5) return (down ? Enumerable.Reverse(l) : l).OrderBy(b => b.SignalText == "").ToList();
            Func<Bss, bool> none = b => col == 0 ? b.Ssid == "" : b.Cell(col) == "";
            Func<Bss, long> num = b => col == 2 ? b.Mhz : col == 3 ? b.Channel : col == 4 ? b.Halves ? 159 : b.Wide : col == 7 ? b.Load : col == 8 ? b.Clients : 0;
            IOrderedEnumerable<Bss> o = l.OrderBy(none);
            if (col == 2 || col == 3 || col == 4 || col == 7 || col == 8) o = down ? o.ThenByDescending(num) : o.ThenBy(num);
            else o = down ? o.ThenByDescending(b => b.Cell(col), StringComparer.CurrentCultureIgnoreCase) : o.ThenBy(b => b.Cell(col), StringComparer.CurrentCultureIgnoreCase);
            return o.ToList();
        }
    }

    public static partial class Air
    {
        // ---------- совет ----------
        static double Strong(int rssi) { return Math.Max(0, Math.Min(1, (rssi + 90) / 40.0)); }       // -90 почти не слышно, -50 рядом
        static double Harm(Bss b, int lo, int hi)
        {
            int both = Math.Max(0, Math.Min(b.Hi, hi) - Math.Max(b.Lo, lo)) + Math.Max(0, Math.Min(b.Hi2, hi) - Math.Max(b.Lo2, lo));      // у 80+80 мешают обе половины
            if (both <= 0) return 0;
            return Strong(b.Rssi) * Math.Max(0.5, both / (double)(hi - lo));    // даже частичное перекрытие мешает заметно
        }

        class Spot { public int Channel, Lo, Hi; public double Bad; public List<Bss> Who; public bool Radar; }

        static Spot Rate(int ch, int lo, int hi, List<Bss> others, int lo2 = 0, int hi2 = 0)
        {
            Func<Bss, double> harm = b => Math.Max(Harm(b, lo, hi), hi2 > 0 ? Harm(b, lo2, hi2) : 0);      // у 80+80 мешают и во второй половине
            var s = new Spot { Channel = ch, Lo = lo, Hi = hi, Radar = hi > 5250 && lo < 5725 };
            s.Who = others.Where(b => b.Rssi > -88 && harm(b) > 0).ToList();
            s.Bad = s.Who.Sum(harm);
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
        public static List<Bss> Radios(IEnumerable<Bss> all, bool six = false)
        {
            var l = new List<Bss>();
            foreach (Bss b in all.OrderByDescending(x => x.Rssi)) if ((b.Is24 || b.Is5 || six && b.Is6) && !l.Any(x => x.SameRadio(b))) l.Add(b);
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
            // Одна из сетей передатчика могла назвать ширину точнее той, что слышна громче: полоса у них общая
            foreach (Bss r in radios)
            {
                Bss b = all.Where(x => x.WideSure && x.SameRadio(r)).OrderByDescending(x => x.Halves).ThenByDescending(x => x.Wide).FirstOrDefault();
                if (b != null) { r.Lo = b.Lo; r.Hi = b.Hi; r.Lo2 = b.Lo2; r.Hi2 = b.Hi2; r.Halves = b.Halves; r.WideSure = true; }
            }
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

        /// <summary>Что сказать, когда совета нет: сколько точек слышно и почему.</summary>
        public static string Silent(List<Bss> all, string own)
        {
            return "Слышно точек Wi-Fi: " + Radios(all, true).Count + ". " + (own == "" ? "Какая сеть ваша, понять не удалось: выберите её в списке \"Ваша сеть\"." : "Выбранная сеть работает только на 6 ГГц, для этого диапазона советов по каналам нет.");
        }

        static string One(Bss me, List<Bss> radios, List<Bss> own)
        {
            List<Bss> others = radios.Where(b => b != me).ToList();
            string s = me.Is24 ? "2,4 ГГц: " : "5 ГГц: "; bool wide24 = me.Is24 && me.Wide > 20; int was = me.Channel;
            Spot now = me.Is24 ? Rate(was, me.Mhz - 10, me.Mhz + 10, others) : Rate(was, me.Lo, me.Hi, others, me.Lo2, me.Hi2);
            // У точки на двух отдельных полосах сменить надо обе, а какую пару она умеет, неизвестно: переезд не предлагаем
            if (me.Halves) return s + "точка занимает сразу две полосы (80+80 МГц), поэтому смену канала не предлагаем.";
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
                me.Mhz = (me.Is24 ? 2407 : 5000) + best.Channel * 5; me.Lo = best.Lo; me.Hi = best.Hi; me.Lo2 = me.Hi2 = 0;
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
        public static WifiLink Linked(string card = "", bool frequency = false)
        {
            IntPtr h = IntPtr.Zero, p; int used, size;
            try
            {
                if (WlanOpenHandle(2, IntPtr.Zero, out used, out h) != 0 || WlanEnumInterfaces(h, IntPtr.Zero, out p) != 0) return null;
                var cards = new List<Guid>(); for (int i = 0, n = Marshal.ReadInt32(p); i < n; i++) cards.Add((Guid)Marshal.PtrToStructure(p + 8 + i * 532, typeof(Guid)));
                WlanFreeMemory(p);
                foreach (Guid g in cards.Where(x => card == "" || string.Equals(x.ToString("B"), card, StringComparison.OrdinalIgnoreCase)))
                {
                    Guid c = g; if (WlanQueryInterface(h, ref c, 7, IntPtr.Zero, out size, out p, IntPtr.Zero) != 0) continue;
                    WifiLink w = null;
                    if (size >= 588 && Marshal.ReadInt32(p) == 1)
                    {
                        w = new WifiLink { NoDbm = true, Ssid = Ssid(p + 520), Quality = Marshal.ReadInt32(p + 576), Down = Marshal.ReadInt32(p + 580) / 1000, Up = Marshal.ReadInt32(p + 584) / 1000 };
                        // Силу в дБм карта сообщает отдельно. Нет ответа - проценты в дБм не пересчитываем
                        IntPtr r; int rs; if (WlanQueryInterface(h, ref c, 0x10000102, IntPtr.Zero, out rs, out r, IntPtr.Zero) == 0) { int dbm = rs >= 4 ? Marshal.ReadInt32(r) : 0; WlanFreeMemory(r); if (dbm < 0 && dbm > -120) { w.Rssi = dbm; w.NoDbm = false; } }
                        for (int j = 0; j < 6; j++) w.Mac = w.Mac << 8 | Marshal.ReadByte(p + 560 + j);
                    }
                    WlanFreeMemory(p);
                    if (w == null) continue;
                    // Только кеш WLAN для текущего BSSID, без сканирования эфира.
                    if (frequency && WlanGetNetworkBssList(h, ref c, IntPtr.Zero, 3, false, IntPtr.Zero, out p) == 0)
                    {
                        try
                        {
                            int total = Marshal.ReadInt32(p), count = Marshal.ReadInt32(p + 4);
                            for (int i = 0; i < count && i < (total - 8) / Entry; i++)
                            {
                                IntPtr q = p + 8 + i * Entry;
                                ulong mac = 0;
                                for (int j = 0; j < 6; j++) mac = mac << 8 | Marshal.ReadByte(q + 40 + j);
                                if (mac == w.Mac) { w.Mhz = Marshal.ReadInt32(q + 92) / 1000; break; }
                            }
                        }
                        finally { WlanFreeMemory(p); }
                    }
                    return w;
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
                            if (size >= 566 && Marshal.ReadInt32(p) == 1 && connected == "") connected = Ssid(p + 520);
                            WlanFreeMemory(p);
                        }
                        int x = WlanGetNetworkBssList(h, ref c, IntPtr.Zero, 3, false, IntPtr.Zero, out p);
                        if (x != 0) { bad = x; continue; }
                        int total = Marshal.ReadInt32(p), count = Marshal.ReadInt32(p + 4);
                        for (int i = 0; i < count && 8 + (i + 1) * Entry <= total; i++)
                        {
                            IntPtr q = p + 8 + i * Entry; ulong mac = 0;
                            for (int j = 0; j < 6; j++) mac = mac << 8 | Marshal.ReadByte(q + 40 + j);
                            var b = new Bss { Ssid = Ssid(q), Mac = mac, Rssi = Marshal.ReadInt32(q + 56), Cap = (ushort)Marshal.ReadInt16(q + 88), Mhz = Marshal.ReadInt32(q + 92) / 1000, Heard = Marshal.ReadInt64(q + 80) };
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
                        : bad == unchecked((int)0x80342002) && Setup.Seven ? "Wi-Fi на этом компьютере выключен. Включите его и нажмите \"Проверить каналы\"."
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
