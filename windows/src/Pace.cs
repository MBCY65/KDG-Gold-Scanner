// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Разница во времени ответов на маленький и большой ping зависит в том числе от обработки ICMP.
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
        public const string Go = "Оценить ответ на ping", Halt = "Остановить замер", After = "Оценивать ответ на ping после каждого сканирования",
            About = "До 20 ping на устройство, из них 10 крупных. Оценка ответа не показывает скорость порта. Нажмите ещё раз, чтобы остановить.";
        public const string Nothing = "Измерять нечего: в списке нет включённых устройств из сети этого компьютера";
        /// <summary>Есть ли что мерить: включённое устройство из сети одной из карт этого компьютера, кроме самого компьютера. Тот же отбор, что у замера.</summary>
        public static Adapter Where(IEnumerable<Device> devices) { return KdgNetScanner.Net.Adapters().FirstOrDefault(x => !x.Vpn && devices.Any(d => !d.Remote && d.Online && d.Ip != x.Ip && x.Contains(d.Ip))); }
        public static string Sum(int ok, int all) { return Lang.F("Оценка ответа на ping получена для {0} из {1} устройств", ok, all); }
        public static string Progress(int done, int all) { return Lang.F("Проверяю ответы на ping - {0} из {1}", done, all); }

        internal static string Reply(string path)
        {
            if (path == "") return "";
            return "ответ " + (path.StartsWith("~") ? path : "~" + path);
        }

        internal static string Tip(Device d, bool pacing, bool paced)
        {
            if (SpeedWhy.ReplyOnly(d)) return Lang.T(d.Speed) + " (ping)\n" + SpeedWhy.ReplyNote(d);
            if (SpeedWhy.FromPing(d)) return Lang.T(d.Speed) + " (" + Lang.T(SpeedWhy.EstimateTitle) + ")\n" + SpeedWhy.ReplyNote(d);
            string port = d.Socket == "" || d.SocketRate == "" ? "" : "\nПорт свича " + d.Socket + ": " + d.SocketRate;
            if (SpeedWhy.ShowPort(d)) return Lang.T(port.TrimStart());
            if (d.Speed != "") return Lang.T("Скорость: " + d.Speed + ", с такой скоростью этот компьютер подключён к сети." + port);
            if (!d.Online) return Lang.T("Скорость: неизвестна, устройство не в сети." + port);
            return Lang.T(pacing ? "Проверяю ответы на ping" : paced ? "Не удалось оценить ответ на ping" : Go);
        }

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

        internal static double Limited(double mbit, long mine)
        {
            return mine > 0 ? Math.Min(mbit, mine) : mbit;
        }

        // Не округляем ответ до стандартных скоростей Ethernet.
        public static string Tell(double mbit, long mine)
        {
            if (mbit <= 0) return "";
            mbit = Limited(mbit, mine);
            return "~" + Advice.Rate(Math.Max(1, (long)Math.Round(mbit)));
        }

        /// <summary>Мбит/с из написанного, для сортировки столбца.</summary>
        public static double Number(string s)
        {
            double v; string n = new string(s.SkipWhile(c => !char.IsDigit(c)).TakeWhile(c => char.IsDigit(c) || c == ',').ToArray());
            return double.TryParse(n, NumberStyles.AllowDecimalPoint, CultureInfo.GetCultureInfo("ru-RU"), out v) ? s.Contains("Гбит") ? v * 1000 : v : 0;
        }

        public static int Step(Device d)
        {
            long v = SpeedWhy.FromPing(d) ? SpeedWhy.Estimate(d.PathRate) : SpeedWhy.LinkRate(d.LocalCard, d.SpeedPort);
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
