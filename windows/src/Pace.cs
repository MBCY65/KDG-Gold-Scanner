// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Скорость от этого компьютера до устройства. На устройстве ничего не нужно: посылаем обычный ping, маленький и большой.
// Чем медленнее линия, тем дольше по ней идёт большой, и по разнице видна скорость самого медленного места на пути.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;

namespace KdgNetScanner
{
    public static class Pace
    {
        public const string Go = "Измерить скорость", Halt = "Остановить замер", After = "Измерять скорость после каждого сканирования",
            About = "Узнать скорость связи от этого компьютера до каждого устройства: столбец \"Скорость\". Каждому посылаются 20 ping, из них 10 крупных. Во время замера этот пункт его останавливает",
            AfterAbout = "Снята - сканирование ничего лишнего в сеть не посылает, скорость измеряется только кнопкой со спидометром в заголовке столбца \"Скорость\" или пунктом меню \"" + Go + "\"";
        public const string Nothing = "Измерять нечего: в списке нет включённых устройств из сети этого компьютера";
        /// <summary>Есть ли что мерить: включённое устройство из сети одной из карт этого компьютера, кроме самого компьютера. Тот же отбор, что у замера.</summary>
        public static Adapter Where(IEnumerable<Device> devices) { return KdgNetScanner.Net.Adapters().FirstOrDefault(x => devices.Any(d => d.Online && d.Ip != x.Ip && x.Contains(d.Ip))); }
        public static string Sum(int ok, int all) { return ok == all ? "Скорость измерена, устройств: " + all : "Скорость измерена у " + ok + " из " + all + ". Остальные не отвечают на большие запросы"; }

        const int Small = 1400, Big = 16000, Times = 10;
        /// <summary>Разница в битах на линии, туда и обратно, вместе со служебными.</summary>
        const double Bits = (Big - Small) * 8 * 1.03 * 2;

        /// <summary>Самый быстрый из ответов, мс; -1, если их слишком мало. Быстрейший меньше всего испорчен чужим трафиком.</summary>
        static double Best(Ping p, uint ip, int size, Func<bool> stop)
        {
            var b = new byte[size]; double best = double.MaxValue; int ok = 0;
            for (int i = 0; i < Times && !stop(); i++)
            {
                Pulse.Beat(); var w = Stopwatch.StartNew();
                try { PingReply r = p.Send(Net.ToAddress(ip), 500, b); w.Stop(); if (r.Status == IPStatus.Success && r.Buffer.Length == size) { ok++; best = Math.Min(best, w.Elapsed.TotalMilliseconds); Pulse.Beat(); } }
                catch (PingException) { }
                if (i == 2 && ok == 0) return -1;
                Thread.Sleep(5);
            }
            return ok < 4 ? -1 : best;
        }

        /// <summary>Мбит/с; 0 - узнать не удалось. Не из главного потока, меньше секунды.</summary>
        public static double Measure(uint ip, Func<bool> stop)
        {
            using (var p = new Ping())
            {
                double a = Best(p, ip, Small, stop); if (a < 0 || stop()) return 0;
                double b = Best(p, ip, Big, stop); if (b < 0 || stop()) return 0;
                return b - a < 0.005 ? 0 : Bits / (b - a) / 1000;      // большой пришёл не позже маленького: помешал чужой трафик, скорость неизвестна
            }
        }

        /// <summary>Как написать. mine - скорость карты этого компьютера (0 - неизвестна): быстрее неё измерить нельзя. air - на пути Wi-Fi, там ровных ступеней нет.</summary>
        public static string Tell(double mbit, long mine, bool air)
        {
            if (mbit <= 0) return "";
            if (mine > 0 && mbit >= mine * 0.6 && mine <= 1000) return Advice.Rate(mine);
            if (!air)
            {
                // Выше гигабита разница во времени меньше случайных колебаний, поэтому точную ступень не называем
                if (mbit >= 250) return mine > 0 && mine <= 1000 ? Advice.Rate(Math.Min(mine, 1000)) : "от 1 Гбит/с";
                if (mbit >= 60 && mbit <= 130) return Advice.Rate(100);
                if (mbit >= 7 && mbit <= 13) return Advice.Rate(10);
            }
            if (air && mbit > 1000) return "~1 Гбит/с";
            double step = Math.Pow(10, Math.Floor(Math.Log10(mbit))); return "~" + Math.Max(1, Math.Round(mbit / step) * step).ToString("0", CultureInfo.InvariantCulture) + " Мбит/с";
        }

        /// <summary>Мбит/с из написанного, для сортировки столбца.</summary>
        public static double Number(string s)
        {
            double v; string n = new string(s.SkipWhile(c => !char.IsDigit(c)).TakeWhile(c => char.IsDigit(c) || c == ',').ToArray());
            return double.TryParse(n, NumberStyles.AllowDecimalPoint, CultureInfo.GetCultureInfo("ru-RU"), out v) ? s.Contains("Гбит") ? v * 1000 : v : 0;
        }

        /// <summary>Цвет огонька, как у портов роутера: -1 - скорость неизвестна, 0 - меньше 100 Мбит/с, 1 - от 100 Мбит/с, 2 - от гигабита, 3 - от 2,5, 4 - от 5, 5 - от 10 Гбит/с.
        /// Время ответа ступеней выше гигабита не различает: там, где вышло "от гигабита", берём меньшую из скоростей карты (mine) и порта свича (port), если обе известны.</summary>
        public static int Step(string speed, string port = "", long mine = 0)
        {
            double v = Number(speed), p = Number(port); if (v >= 1000 && mine > 1000 && p > 1000) v = Math.Max(v, Math.Min(mine, p));
            return v <= 0 ? -1 : v < 100 ? 0 : v < 1000 ? 1 : v < 2500 ? 2 : v < 5000 ? 3 : v < 10000 ? 4 : 5;
        }

        /// <summary>Скорость карты с этим адресом, Мбит/с, и Wi-Fi ли это.</summary>
        public static long Mine(uint ip, out bool air)
        {
            air = false;
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                try { if (n.GetIPProperties().UnicastAddresses.Any(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && Net.ToUint(x.Address) == ip)) { air = Net.OnAir(n); return n.Speed <= 0 || n.Speed > 1000000000000 ? 0 : n.Speed / 1000000; } }
                catch (NetworkInformationException) { }
            return 0;
        }
    }
}
