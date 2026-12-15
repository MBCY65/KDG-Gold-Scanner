// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Слежение за сетью в фоне, история появлений, одинаковые IP и лишний DHCP, управление своим ПК, столбцы.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace KdgNetScanner
{
    /// <summary>Когда устройство видели: промежутки "с - по". Хранится строкой, последние 60.</summary>
    public static class Visits
    {
        const int Gap = 16;      // минут: слежение смотрит раз в 5 минут, один-два пропуска - это сон телефона, а не уход
        const string F = "yyyy-MM-ddTHH:mm";

        public static List<DateTime[]> Read(string s)
        {
            var l = new List<DateTime[]>();
            foreach (string x in (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = x.Split('/'); DateTime a, b;
                if (p.Length == 2 && DateTime.TryParseExact(p[0], F, CultureInfo.InvariantCulture, DateTimeStyles.None, out a) && DateTime.TryParseExact(p[1], F, CultureInfo.InvariantCulture, DateTimeStyles.None, out b) && b >= a) l.Add(new[] { a, b });
            }
            return l;
        }

        public static string Add(string s, DateTime t)
        {
            List<DateTime[]> l = Read(s); t = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
            DateTime[] last = l.LastOrDefault();
            if (last != null && t < last[1]) return s;                       // часы перевели назад: старое не портим
            if (last != null && (t - last[1]).TotalMinutes <= Gap) last[1] = t; else l.Add(new[] { t, t });
            return Join(l);
        }

        /// <summary>Сложить две истории одного адреса: их могли вести две копии программы.</summary>
        public static string Both(string a, string b)
        {
            if (a == b || string.IsNullOrEmpty(b)) return a; if (string.IsNullOrEmpty(a)) return b;
            var l = new List<DateTime[]>();
            foreach (DateTime[] x in Read(a).Concat(Read(b)).OrderBy(x => x[0]))
            {
                DateTime[] last = l.LastOrDefault();
                if (last != null && (x[0] - last[1]).TotalMinutes <= Gap) { if (x[1] > last[1]) last[1] = x[1]; } else l.Add(x);
            }
            return Join(l);
        }
        static string Join(List<DateTime[]> l) { return string.Join(";", l.Skip(Math.Max(0, l.Count - 60)).Select(x => x[0].ToString(F, CultureInfo.InvariantCulture) + "/" + x[1].ToString(F, CultureInfo.InvariantCulture)).ToArray()); }

        public static string Text(Device d)
        {
            List<DateTime[]> l = Read(d.Visits); var b = new StringBuilder();
            b.Append("Впервые замечено: " + (d.FirstSeen == DateTime.MinValue ? "раньше, чем сканер начал вести историю" : Dates.Full(d.FirstSeen)) + ".\n");
            if (l.Count == 0) return b + "Появления пока не записаны.";
            b.Append("\nБыло в сети, последние сначала:\n");
            foreach (DateTime[] x in Enumerable.Reverse(l).Take(20))
                b.Append(Dates.Full(x[0]) + (x[1] == x[0] ? "" : " - " + (x[1].Date == x[0].Date ? Dates.Time(x[1]) : Dates.Full(x[1]))) + "\n");
            return b + "\nЗаписывается, когда сканер проверяет сеть. Подробная история получается, если включено \"Следить за сетью\".";
        }
    }

    /// <summary>Два устройства с одним IP: на адрес отвечает то одно, то другое. Просто перешедший адрес так не выглядит: прежний хозяин не возвращается.</summary>
    public class Clash
    {
        readonly Dictionary<uint, List<KeyValuePair<DateTime, string>>> log = new Dictionary<uint, List<KeyValuePair<DateTime, string>>>();

        public static Tip Say(uint ip, string one, string two)
        {
            return new Tip { Key = "ip" + ip, Title = "На адрес " + Net.ToText(ip) + " отвечают два устройства", See = one + " и " + two + ". Из-за этого у обоих может пропадать связь.", Why = "одному из них адрес задан вручную, а роутер выдал такой же другому. Если это один NAS с двумя портами, всё в порядке.", Do = "Дайте одному из них другой адрес, лучше всего включите в нём автоматическое получение." };
        }

        /// <summary>Возвращает два MAC, если адрес спорный, иначе null.</summary>
        public string[] See(uint ip, string mac, DateTime t)
        {
            if (mac == "") return null;
            List<KeyValuePair<DateTime, string>> l;
            if (!log.TryGetValue(ip, out l)) log[ip] = l = new List<KeyValuePair<DateTime, string>>();
            l.RemoveAll(x => (t - x.Key).TotalMinutes > 60);
            if (l.Count == 0 || l[l.Count - 1].Value != mac) l.Add(new KeyValuePair<DateTime, string>(t, mac));
            else l[l.Count - 1] = new KeyValuePair<DateTime, string>(t, mac);
            int n = l.Count;
            return n >= 3 && l[n - 3].Value == mac ? new[] { l[n - 2].Value, mac } : null;
        }
    }
}
