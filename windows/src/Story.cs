// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Карточка: всё, что известно об одном устройстве, строками "что - значение". Только то, что уже узнано, ничего не спрашиваем.
using System;
using System.Collections.Generic;
using System.Linq;

namespace KdgNetScanner
{
    /// <summary>Строки уже на языке программы: значение бывает чужим или человеческим текстом, его не переводим.</summary>
    public class Story
    {
        public readonly List<string[]> Rows = new List<string[]>();
        /// <summary>Своё: слова программы, переводятся.</summary>
        void Say(string what, string value) { Raw(what, Lang.T(value)); }
        /// <summary>Чужое: имена, адреса, номера - как есть.</summary>
        void Raw(string what, string value) { value = Plain(value); if (value != "") Rows.Add(new[] { Lang.T(what), value }); }

        // Знаки, которые переворачивают текст: чужое имя могло бы исказить всю строку
        static bool Turns(char c) { return c >= '\u202A' && c <= '\u202E' || c >= '\u2066' && c <= '\u2069'; }

        public static string Plain(string s) { return new string((s ?? "").Where(c => !Turns(c)).Select(c => char.IsControl(c) || c == '\u2028' || c == '\u2029' ? ' ' : c).ToArray()).Trim(); }

        static readonly string[] Foreign = { "Имя в сети", "Само называет себя", "Страница и службы", "Запрос адреса (DHCP)" };

        internal static readonly string[] Sections = { "Общие сведения", "Безопасность", "Наблюдение", "Инвентарь" };

        internal int Issues;
        internal readonly HashSet<string[]> Faded = new HashSet<string[]>();
        void PortRow(string title, string value, bool faded)
        {
            if (value == "") return;
            Raw(title, value);
            if (faded) Faded.Add(Rows.Last());
        }
        internal static string State(Device d)
        {
            string s = Lang.T(d.StateText);
            return s.Length == 0 ? s : Lang.Big(s[0]) + s.Substring(1);
        }

        internal static string TableState(Device d)
        {
            if (d.Online || !d.Checked || d.LastSeen == DateTime.MinValue) return State(d);
            int days = (DateTime.Today - d.LastSeen.Date).Days;
            if (days == 0 || days == 1)
                return Lang.F(days == 0 ? "Не в сети, был сегодня {0}" : "Не в сети, был вчера {0}", d.LastSeen.ToString("HH:mm"));
            return Lang.F("Не в сети, был {0}", d.LastSeen.ToShortDateString());
        }

        internal static bool HasPlace(IEnumerable<Device> devices)
        {
            return devices.Any(d => !string.IsNullOrWhiteSpace(LocalUI.Value(d, Local.Field.Place, d.Place)));
        }

        internal static string Name(Device d)
        {
            string name = LocalUI.Value(d, Local.Field.CustomName, d.CustomName);
            return name != "" ? name : (KdgNetScanner.Kind.IsVirtual(d.Mac) ? KdgNetScanner.Kind.VmNameOf(d.Mac) : null) ?? d.HostName;      // 1.39: название ВМ этого ПК
        }

        // Разделы используют уже собранные сведения. При открытии не опрашиваем сеть.
        internal static Story[] Pages(Device d, IEnumerable<Switch> recent, Adapter net, List<Mapping> rules)
        {
            var general = Of(d);
            var security = new Story();
            var history = new Story();
            var inventory = new Story();
            foreach (Finding f in Security.ForDevice(d, recent))
                security.Raw(f.Port + " - " + Dates.Full(f.When), f.Problem + " " + f.Risk + " " + f.Advice);
            if (net != null && net.HasGateway && !d.Remote)
                foreach (Mapping rule in rules.Where(x => d.Ip == net.Gateway || d.Ip == x.Ip))
                    security.Raw(Igd.Title, Net.ToText(net.Gateway) + " - " + rule.Show(new[] { d }));
            security.Issues = security.Rows.Count;
            if (security.Issues == 0)
                security.Say("Безопасность", d.Online && d.Check != null && d.Check.Ip == d.Ip && d.Check.When == d.Probed
                    ? "По имеющимся данным замечаний нет." : "Сначала выполните сканирование или нажмите F3.");
            history.Raw("Состояние", State(d));
            history.Raw("Впервые замечено", d.FirstText);
            history.Raw("Был в сети", d.SeenText);
            if (d.Online) history.Say("Отклик", d.Lag.Length < 3 ? d.PingText : Lag(d.Lag));
            foreach (DateTime[] visit in Visits.Read(d.Visits).AsEnumerable().Reverse().Take(20))
                history.Raw("Был в сети", Dates.Full(visit[0]) + (visit[0] == visit[1] ? "" : " - " + Dates.Full(visit[1])));
            var values = Inventory.Values(d);
            for (int i = 0; i < values.Length; i++)
            {
                string reminder = i == 3 ? Inventory.Reminder(d, DateTime.Today) : "";
                inventory.Raw(Inventory.Labels[i], (values[i] == "" ? "-" : values[i]) + (reminder == "" ? "" : " - " + reminder));
            }
            inventory.Raw("Моё название", d.CustomName);
            inventory.Raw("Имя в сети", d.HostName);
            inventory.Raw("IP", d.IpText);
            inventory.Raw("Производитель", d.Vendor);
            inventory.Raw("Модель", d.Model);
            inventory.Raw("MAC", Macs.Show(d.Mac));
            inventory.Raw("Место", d.Place == "" ? "-" : d.Place);
            inventory.Raw("Комментарий", d.Comment);
            if (d.Received != null) inventory.Rows.AddRange(general.Rows.Take(LocalUI.Options(d.Received).Count()));
            return new[] { general, security, history, inventory };
        }

        public static Story Of(Device d)
        {
            var a = new Story(); var c = new Case(d);
            if (d.Received != null)
                foreach (var o in LocalUI.Options(d.Received))
                {
                    var row = LocalUI.Row(o);
                    if (!d.Received.used.ContainsKey(o.Field)) row[0] += " ?";
                    a.Rows.Add(row);
                }
            a.Raw("Что это", Lang.T(Kind.Up(d.Guess)) + (c.Level == "" ? "" : " (" + Lang.T(c.Level) + ")"));
            a.Raw("Моё название", d.CustomName); a.Raw("Место", d.Place); a.Raw("Комментарий", d.Comment);
            a.Raw("Производитель", d.Vendor); a.Raw("Модель", d.Model);
            a.Raw("Имя в сети", d.HostName);
            bool old = PortHistory.Old(d, DateTime.Now);
            a.PortRow("Открытые порты", d.PortsText, old);
            if (d.Probed != DateTime.MinValue) a.Raw("Проверены", Dates.Full(d.Probed));
            foreach (string row in PortHistory.Previous(d)) a.PortRow("Последний раз открыты", row, true);
            a.Raw("IP", d.IpText); a.Raw("MAC", Macs.Show(d.Mac));
            if (d.Online) a.Say("Отклик", d.Lag.Length < 3 ? d.PingText : Lag(d.Lag));
            if (!SpeedWhy.ReplyOnly(d)) a.Say("Скорость", d.Speed);
            if (d.Online && !d.Remote && d.Path != "")
                a.Raw(SpeedWhy.ReplyTitle, Lang.T(d.Path) + ". " + SpeedWhy.ReplyNote(d));
            a.Say(d.Ping < 0 ? "Почему нет пинга" : "Почему нет скорости", d.Asleep);
            a.Raw("Порт свича", d.Socket + (d.Socket == "" || d.SocketRate == "" ? "" : ", " + Lang.T(d.SocketRate)));
            foreach (Clue x in c.Clues.Where(x => x.From != "Место в сети"))
                a.Raw(x.From, (Foreign.Contains(x.From) ? x.Text : Lang.T(x.Text)) + (x.Means == "" || x.Text == x.Means ? "" : " \u2192 " + Lang.T(x.Means)));
            a.Raw("Общие папки", d.Shares.Count > 0 ? string.Join(", ", d.Shares.Select(d.ShareName).ToArray()) : Lang.T(d.ShareNote));
            return a;
        }

        // "Обычный" - первая четверть замеров, как во всей программе
        static string Ms(double v) { return Lang.Num(v, v < 10 ? "0.0" : "0"); }
        static string Lag(double[] l) { return "от " + Ms(l[0]) + " до " + Ms(l[l.Length - 1]) + " мс, обычный " + Ms(l[l.Length / 4]) + " мс"; }

        public static Story Of(BtItem x)
        {
            var a = new Story();
            a.Raw("Имя", x.Name); a.Say("Вероятно, это", Kind.Up(x.Guess)); a.Raw("Производитель", x.Maker); a.Say("Версия Bluetooth", x.Version);
            a.Say("Вид связи", x.Le ? "Bluetooth LE, с малым расходом энергии" : "обычный Bluetooth");
            a.Say("Связь с этим ПК", x.StateText); if (x.Battery >= 0) a.Raw("Заряд", x.Battery + "%");
            a.Say("Сигнал", x.SignalText); if (x.Twin != "") a.Raw("В таблице сети", Lang.T("вероятно,") + " " + x.Twin);
            a.Raw("Адрес", Macs.Show(x.AddressText)); if (x.Used != DateTime.MinValue) a.Raw("Последнее подключение", Dates.Full(x.Used));
            return a;
        }

        public static Story Of(Bss b)
        {
            var a = new Story(); for (int i = 0; i < Bss.Heads.Length; i++) a.Raw(Bss.Heads[i], b.Cell(i));
            a.Raw("Частота", b.Mhz + " " + Lang.T("МГц"));
            if (b.Allowed.Count > 0) a.Raw("Каналы, разрешённые в стране точки", string.Join(", ", b.Allowed.OrderBy(x => x).Select(x => x.ToString()).ToArray()));
            return a;
        }

        public static Story Of(UsbItem u)
        {
            var a = new Story();
            a.Raw("Название", u.Name); a.Raw("Что это", u.WhatText); a.Raw("Производитель", u.Maker);
            a.Say("Версия USB", u.Version); a.Say("Работает сейчас", u.RateText);
            if (u.Slow) a.Say("Почему медленнее", "Так бывает из-за порта, кабеля или разветвителя. Попробуйте другой порт или кабель.");
            if (u.Base != "" && !string.Equals(u.Base, u.Name, StringComparison.OrdinalIgnoreCase)) a.Raw("Название в базе USB", u.Base);
            a.Raw("Название в системе", u.System); a.Raw("Серийный номер", u.Serial); a.Raw("Код USB", u.Code);
            return a;
        }
    }
}
