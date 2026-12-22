// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace KdgNetScanner
{
    internal enum DeviceMark { Unchecked, Own, Guest }

    internal static class Inventory
    {
        internal static readonly string[] Marks = { "Не проверено", "Своё", "Гостевое" };
        internal static string Mark(Device d) { return Lang.T(Marks[(int)d.Mark]); }
        internal static string Compact(Device d, string name)
        {
            // "?" в программе значит догадку (правило Тима 18.12); "не проверено" стоит у всех по умолчанию и знака не получает.
            if (d.Mark == DeviceMark.Unchecked) return name;
            return (d.Mark == DeviceMark.Own ? "✓ " : "◇ ") + (name == "" ? Mark(d) : name);
        }

        internal static IEnumerable<DeviceMark?> MarkOptions()
        {
            yield return null;
            foreach (DeviceMark mark in Enum.GetValues(typeof(DeviceMark))) yield return mark;
        }
        internal static string MarkLabel(DeviceMark? mark) { return mark.HasValue ? Marks[(int)mark.Value] : "Все метки"; }
        internal static bool Matches(Device d, DeviceMark? filter) { return !filter.HasValue || filter.Value == d.Mark; }

        // Если MAC пропал или появился, одного IP мало для переноса учётной записи.
        internal static bool HasRecord(Device d)
        {
            return d.Important || d.Mark != DeviceMark.Unchecked || Values(d).Any(v => v != "");
        }

        internal static IEnumerable<Device> Related(IEnumerable<Device> memory, IEnumerable<Device> selection)
        {
            var picked = new HashSet<Device>(selection);
            var macs = new HashSet<string>(picked.Select(x => x.Mac).Where(x => x != ""));
            return memory.Where(x => picked.Contains(x) || macs.Contains(x.Mac));
        }

        internal static readonly string[] Labels = { "Инвентарный номер", "Серийный номер", "Дата покупки", "Гарантия до", "Поставщик", "Ответственный", "Заметка" };
        static readonly string[] Keys = { "asset", "serial", "purchased", "warranty", "supplier", "responsible", "inventoryNote" };
        internal static string[] Values(Device d)
        {
            return new[] { d.Asset, d.Serial, d.Purchased, d.Warranty, d.Supplier, d.Responsible, d.InventoryNote };
        }
        internal static void Set(Device d, string[] values)
        {
            d.Asset = values[0]; d.Serial = values[1]; d.Purchased = values[2]; d.Warranty = values[3];
            d.Supplier = values[4]; d.Responsible = values[5]; d.InventoryNote = values[6];
        }
        internal static void Copy(Device to, Device from)
        {
            Set(to, Values(from)); to.Mark = from.Mark; to.Important = from.Important; to.Place = from.Place;
        }
        internal static IEnumerable<XAttribute> Attributes(Device d)
        {
            var values = Values(d);
            for (int i = 0; i < Keys.Length; i++)
                if (values[i] != "") yield return new XAttribute(Keys[i], Store.Clean(values[i]));
            if (d.Important) yield return new XAttribute("important", "1");
            if (d.Mark != DeviceMark.Unchecked) yield return new XAttribute("mark", d.Mark == DeviceMark.Own ? "own" : "guest");
        }
        internal static bool Read(Device d, XElement e)
        {
            Set(d, Keys.Select(k => (string)e.Attribute(k) ?? "").ToArray());
            string important = (string)e.Attribute("important");
            d.Important = important == "1";
            string mark = (string)e.Attribute("mark");
            d.Mark = mark == "own" ? DeviceMark.Own : mark == "guest" ? DeviceMark.Guest : DeviceMark.Unchecked;
            return (important == null || d.Important) && (mark == null || d.Mark != DeviceMark.Unchecked);
        }

        internal static string[] Prompts()
        {
            return Labels.Select((s, i) => i == 2 || i == 3 ? Lang.T(s) + " (YYYY-MM-DD)" : s).Concat(new[] { "Место (этаж, комната):" }).ToArray();
        }
        internal static string[] Form(Device d) { return Values(d).Concat(new[] { d.Place }).ToArray(); }
        static bool Date(string s, out DateTime day)
        {
            return DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
        }
        internal static string Check(string[] values)
        {
            for (int i = 0; i < values.Length; i++) values[i] = values[i].Trim();
            DateTime day;
            foreach (int i in new[] { 2, 3 })
                if (values[i] != "" && !Date(values[i], out day)) return "Введите дату в формате YYYY-MM-DD.";
            return null;
        }
        internal static void Apply(IEnumerable<Device> memory, Device d, string[] values)
        {
            foreach (Device x in Related(memory, new[] { d }))
            {
                Set(x, values);
                x.Place = values[Labels.Length];
            }
        }
        internal static string Reminder(Device d, DateTime today)
        {
            DateTime day;
            if (!Date(d.Warranty, out day)) return "";
            int left = (day - today.Date).Days;
            return left > 30 ? "" : Lang.T(left < 0 ? "Гарантия истекла" : left == 0 ? "Гарантия истекает сегодня" : "Гарантия скоро истекает");
        }
    }

    // История не входит в Ports: закрытый или пропущенный порт не даёт команд и признаков модели.
    internal static class PortHistory
    {
        internal static void Record(Device d, IEnumerable<int> ports, DateTime at)
        {
            if (at == DateTime.MinValue) return;
            foreach (int port in ports)
            {
                DateTime old;
                if (!d.Opened.TryGetValue(port, out old) || old < at) d.Opened[port] = at;
            }
        }
        internal static void Merge(Device d, Device other)
        {
            foreach (var group in other.Opened.GroupBy(p => p.Value)) Record(d, group.Select(p => p.Key), group.Key);
        }
        internal static bool Read(Device d, XElement e)
        {
            bool good = true;
            Record(d, d.Ports, d.Probed);
            foreach (var row in e.Elements("open"))
            {
                List<int> ports; DateTime at;
                if (DateTime.TryParseExact((string)row.Attribute("at"), "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out at)
                    && at != DateTime.MinValue && Settings.TryPorts((string)row.Attribute("ports"), out ports)
                    && ports.Count != 0) Record(d, ports, at);
                else good = false;
            }
            return good;
        }
        internal static IEnumerable<XElement> Save(Device d)
        {
            foreach (var group in d.Opened.GroupBy(p => p.Value))
                yield return new XElement("open", new XAttribute("at", group.Key.ToString("s", CultureInfo.InvariantCulture)),
                    new XAttribute("ports", string.Join(",", group.Select(p => p.Key).OrderBy(p => p))));
        }
        internal static bool Old(Device d, DateTime now) { return d.Probed == DateTime.MinValue || d.Probed > now || now - d.Probed >= TimeSpan.FromDays(1); }
        internal static IEnumerable<string> Previous(Device d)
        {
            var current = new HashSet<int>(d.Ports);
            foreach (var group in d.Opened.Where(p => !current.Contains(p.Key)).GroupBy(p => p.Value).OrderByDescending(g => g.Key))
                yield return string.Join(", ", group.Select(p => p.Key).OrderBy(p => p)) + " - " + Dates.Full(group.Key);
        }
        internal static string Tip(Device d)
        {
            return Lang.T("Последний раз открыты") + " - " + (d.Probed == DateTime.MinValue ? "?" : Dates.Full(d.Probed));
        }
    }
}
