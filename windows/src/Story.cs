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

        public static Story Of(Device d)
        {
            var a = new Story(); var c = new Case(d);
            a.Raw("Что это", Lang.T(Kind.Up(d.Guess)) + (c.Level == "" ? "" : " (" + Lang.T(c.Level) + ")"));
            a.Raw("Моё название", d.CustomName); a.Raw("Место", d.Place); a.Raw("Комментарий", d.Comment);
            a.Say("Состояние", d.StateText);
            a.Raw("IP", d.IpText); a.Raw("MAC", Macs.Show(d.Mac));
            if (d.Online) a.Say("Отклик", d.Lag.Length < 3 ? d.PingText : Lag(d.Lag));
            a.Say("Скорость", d.Speed);
            a.Raw("Порт свича", d.Socket + (d.Socket == "" || d.SocketRate == "" ? "" : ", " + Lang.T(d.SocketRate)));
            foreach (Clue x in c.Clues.Where(x => x.From != "Место в сети"))
                a.Raw(x.From, (Foreign.Contains(x.From) ? x.Text : Lang.T(x.Text)) + (x.Means == "" || x.Text == x.Means ? "" : " \u2192 " + Lang.T(x.Means)));
            a.Raw("Общие папки", d.Shares.Count > 0 ? string.Join(", ", d.Shares.Select(d.ShareName).ToArray()) : Lang.T(d.ShareNote));
            a.Raw("Впервые замечено", d.FirstText); a.Raw("Был в сети", d.SeenText);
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
