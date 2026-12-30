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
    // Состояние проверки отделено от результатов сканирования и от подсказок.
    internal sealed class ImportantWatch
    {
        internal const string Title = "Наблюдение", Star = "★ Важное устройство", Enable = "Следить за важными устройствами";
        internal const string Frequency = "Интервал проверки (секунды)", Delay = "Сообщить через (минуты)";
        internal const string Services = "Ранее открытые порты", Log = "Журнал событий за сутки";
        internal const string Info = "Проверки идут, пока программа открыта. Отметьте важные устройства звёздочкой в карточке.";
        internal const string Discover = "Следить за сетью и сообщать о новых устройствах";

        internal static void Mark(List<Device> memory, List<Device> selected)
        {
            bool value = !selected.All(d => d.Important);
            foreach (Device d in Inventory.Related(memory, selected)) d.Important = value;
        }

        internal sealed class Signal
        {
            TimeSpan? since;
            internal bool Down;
            internal string Read(bool ok, TimeSpan now, int minutes)
            {
                if (ok)
                {
                    since = null;
                    if (!Down) return "";
                    Down = false;
                    return Lang.T("Вернулось");
                }
                if (!since.HasValue) since = now;
                if (Down || now - since.Value < TimeSpan.FromMinutes(minutes)) return "";
                Down = true;
                return Lang.T("Пропало");
            }
        }

        internal static int[] Ports(Device d)
        {
            return d.Ports.Union(d.Opened.Keys).Where(p => p > 0 && p <= 65535).OrderBy(p => p).ToArray();
        }
        internal static bool Here(Device d, Adapter net, string network, ScanPlan plan)
        {
            return d.Important && net != null && network != "" && d.LastNetwork == network &&
                (net.Contains(d.Ip) && !net.Service(d.Ip) || plan != null && plan.Route(d.Ip) != null);
        }

        sealed class Sample
        {
            internal Device Device;
            internal uint Ip;
            internal string Mac;
            internal int[] Ports;
            internal Dictionary<int, bool> Results = new Dictionary<int, bool>();
            internal TimeSpan At;
            internal DateTime Time;
        }
        sealed class Status
        {
            internal uint Ip;
            internal string Mac;
            internal readonly Dictionary<int, Signal> Signals = new Dictionary<int, Signal>();
            internal string Text;
        }
        readonly Dictionary<Device, Status> states = new Dictionary<Device, Status>();
        readonly List<KeyValuePair<DateTime, string>> events = new List<KeyValuePair<DateTime, string>>();
        readonly Func<TimeSpan> elapsed;
        readonly Func<uint, Adapter, string> arp;
        readonly Func<uint, int, long> ping;
        readonly Func<uint, int, int, bool> tcp;

        internal ImportantWatch() : this(null, (ip, by) => Scanner.Arp(ip, by), Scanner.PingOnce, null) { }
        internal ImportantWatch(Func<TimeSpan> time, Func<uint, Adapter, string> resolve, Func<uint, int, long> echo,
            Func<uint, int, int, bool> connect)
        {
            var clock = Stopwatch.StartNew();
            elapsed = time ?? (() => clock.Elapsed);
            arp = resolve; ping = echo; tcp = connect;
        }
        internal void Changed(List<Device> memory, List<Device> selected)
        {
            foreach (var d in Inventory.Related(memory, selected)) states.Remove(d);
            Cancel();
        }
        TimeSpan next;
        Scanner active;
        internal void Configure(Settings set, bool enabled, bool reply, bool ports, int seconds, int minutes)
        {
            if (enabled != set.WatchImportant || reply != set.WatchReply || ports != set.WatchPorts) Reset();
            if (seconds != set.WatchSeconds) next = TimeSpan.Zero;
            set.WatchImportant = enabled; set.WatchReply = reply; set.WatchPorts = ports;
            set.WatchSeconds = seconds; set.WatchMinutes = minutes;
        }
        void Cancel()
        {
            if (active != null) active.Stop();
            active = null;
            next = TimeSpan.Zero;
        }
        internal void Reset()
        {
            Cancel();
            states.Clear();
        }

        internal void Tick(Settings set, List<Device> memory, Adapter net, ScanPlan plan, Action<Action> post, Action<string> notify)
        {
            if (!set.WatchImportant || active != null || elapsed() < next || net == null) return;
            next = elapsed() + TimeSpan.FromSeconds(set.WatchSeconds);
            string network = NetworkData.Id(net);
            var batch = memory.Where(d => Here(d, net, network, plan)).Select(d => new Sample {
                Device = d, Ip = d.Ip, Mac = d.Mac, Ports = set.WatchPorts ? Ports(d) : new int[0]
            }).ToList();
            var included = new HashSet<Device>(batch.Select(b => b.Device));
            foreach (var old in states.Keys.Where(d => !included.Contains(d)).ToList()) states.Remove(old);
            if (batch.Count == 0) return;
            var options = set.Copy();
            var probe = new Scanner(options, new List<Adapter> { net }, ping, tcp);
            active = probe;
            new Thread(() =>
            {
                try
                {
                    System.Threading.Tasks.Parallel.ForEach(batch, new System.Threading.Tasks.ParallelOptions {
                        MaxDegreeOfParallelism = Math.Max(1, Math.Min(8, options.VpnThreads))
                    }, b =>
                    {
                        if (probe.Stopped || !options.WatchReply && b.Ports.Length == 0) return;
                        bool local = net.Contains(b.Ip) && !net.Vpn && net.Mask < 0xFFFFFFFE && net.Ip != b.Ip;
                        string mac = local && (options.WatchReply || b.Mac != "") ? arp(b.Ip, net) : null;
                        bool match = !local || b.Mac == "" || b.Mac == mac;
                        if (options.WatchReply && !probe.Stopped)
                            b.Results[0] = match && (!string.IsNullOrEmpty(mac) || ping(b.Ip, options.PingTimeout) >= 0);
                        foreach (int p in b.Ports)
                        {
                            if (probe.Stopped) return;
                            b.Results[p] = match && probe.WatchPort(b.Ip, p, local ? options.PortTimeout : options.VpnTimeout);
                        }
                        b.At = elapsed();
                        b.Time = DateTime.Now;
                    });
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                post(() =>
                {
                    if (probe != active) return;
                    active = null;
                    var messages = new List<string>();
                    var known = new HashSet<Device>(memory);
                    foreach (var b in batch)
                        if (b.Time != DateTime.MinValue && known.Contains(b.Device) && b.Device.Important &&
                            b.Ip == b.Device.Ip && b.Mac == b.Device.Mac && b.Device.LastNetwork == network)
                            Accept(b, options.WatchMinutes, messages);
                    if (messages.Count > 0) notify(string.Join("\n", messages.Take(4)) + (messages.Count > 4 ? "\n+" + (messages.Count - 4) : ""));
                });
            }) { Name = "important", IsBackground = true }.Start();
        }

        static string Name(Device d) { return d.IpText + "  " + Story.Plain(Story.Name(d)); }
        void Accept(Sample b, int minutes, List<string> messages)
        {
            Status status;
            if (!states.TryGetValue(b.Device, out status) || b.Ip != status.Ip || b.Mac != status.Mac)
                states[b.Device] = status = new Status { Ip = b.Ip, Mac = b.Mac };
            var results = new List<string>();
            foreach (var pair in b.Results)
            {
                Signal signal;
                if (!status.Signals.TryGetValue(pair.Key, out signal)) status.Signals[pair.Key] = signal = new Signal();
                string change = signal.Read(pair.Value, b.At, minutes);
                string what = pair.Key == 0 ? Lang.T("Отклик") : "TCP " + pair.Key;
                results.Add(what + (pair.Value ? " +" : signal.Down ? " -" : " ?"));
                if (change == "") continue;
                string msg = change + " - " + what + " - " + Name(b.Device);
                messages.Add(msg);
                events.Add(new KeyValuePair<DateTime, string>(b.Time, Dates.Full(b.Time) + "   " + msg));
            }
            status.Text = Dates.Time(b.Time) + "   " + string.Join(", ", results);
            Trim();
        }
        void Trim()
        {
            DateTime cutoff = DateTime.Now.AddDays(-1);
            events.RemoveAll(e => e.Key < cutoff);
            if (events.Count > 2000) events.RemoveRange(0, events.Count - 2000);
        }
        internal string[] Journal()
        {
            Trim();
            return events.OrderByDescending(e => e.Key).Select(e => e.Value).ToArray();
        }
        internal string[] Rows(List<Device> memory, Adapter net, ScanPlan plan)
        {
            string network = NetworkData.Id(net);
            return memory.Where(d => d.Important).OrderBy(d => d.Ip).Select(d =>
            {
                Status s;
                string state = !Here(d, net, network, plan) ? Lang.T("Вне текущей сети") :
                    states.TryGetValue(d, out s) && d.Ip == s.Ip && d.Mac == s.Mac ? s.Text : Lang.T("Не проверено");
                return "★ " + Name(d) + "    " + state;
            }).ToArray();
        }
    }
}
