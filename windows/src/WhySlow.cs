// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace KdgNetScanner
{
    sealed partial class Why
    {
        public const string Offline = "Интернет не работает", SlowMode = "Интернет работает медленно";
        public const string Notice = "Проверка включает внешние адреса и контрольные запросы DNS.";
        public const string Limit = "Скорость интернета не измеряем. Ответы на ping могут ограничиваться.";
        public bool Slow;
        public Nic Link;
        internal IEnumerable<Switch> Switches = new Switch[0];
        public double LocalRate;
        public readonly Series Near = new Series(), Far = new Series();

        public sealed class Series
        {
            readonly List<long> replies = new List<long>();
            public int Sent { get; private set; }
            public int Lost { get { return Sent - replies.Count; } }
            public bool Heard { get { return replies.Count > 0; } }
            long Spread { get { return replies.Max() - replies.Min(); } }

            public void Add(long? ms)
            {
                Sent++;
                if (ms >= 0) replies.Add(ms.Value);
            }

            // При полном молчании нельзя отличить фильтр ICMP от потери связи.
            public bool Bad(int latency, int spread)
            {
                return Heard && (Lost >= 2 || replies.OrderBy(t => t).ElementAt(replies.Count / 2) >= latency || Spread >= spread);
            }

            public string Describe(string target, bool bad)
            {
                string range = Heard ? Why.Milliseconds(replies.Min() + "-" + replies.Max()) : "?";
                string jitter = replies.Count > 1 ? Why.Milliseconds(Spread) : "?";
                return (Heard ? Mark(!bad) : "[?] ") + "ping " + target + "  " + range + ", " +
                    Lang.F("разброс {0}, без ответа {1}/{2}", jitter, Lost, Sent);
            }
        }

        bool Weak
        {
            get
            {
                if (Wifi == null) return false;
                return !Wifi.NoDbm && Wifi.Rssi < 0 ? Wifi.Rssi < -72 : Wifi.Quality >= 0 && Wifi.Quality < 45;
            }
        }
        bool NearBad { get { return Card.Wired ? Near.Bad(10, 30) : Near.Bad(40, 80); } }
        bool FarBad { get { return Far.Bad(150, 100); } }
        const string Closer = "Подойдите ближе к роутеру и проверьте снова. Если стало хорошо, поможет точка Wi-Fi ближе к этому месту.";
        const string Quiet = "Проверьте ещё раз, когда никто ничего не качает.";

        string[] SlowAdvice()
        {
            var diagnosis = SpeedWhy.Card(Link, Switches);
            if (Weak) return new[] { "Слабый сигнал Wi-Fi", diagnosis == null ? Closer : diagnosis.Step };
            if (diagnosis != null && diagnosis.Weight != Weight.Note)
                return new[] { diagnosis.Reason, diagnosis.Step };
            if (NearBad)
                return new[] { "Задержки или потери уже до роутера. Возможна нагрузка на роутер.", Card.Wired ? Other : Closer, Quiet };
            if (!Online || !Resolved || Names.Any(x => !x.Found)) return null;
            if (FarBad && Near.Heard && Near.Lost == 0 && !Vpn && Proxy == false)
                return new[] { "До роутера связь стабильна. Возможна задержка на стороне провайдера или дальше.", Other, Quiet };
            if (SlowDns) return new[] { "Система долго ищет адреса сайтов.", DnsSettings, Quiet };
            if (diagnosis != null) return new[] { diagnosis.Reason, diagnosis.Step == "" ? Quiet : diagnosis.Step };
            diagnosis = Card.Wired ? SpeedWhy.PingAdvice(LocalRate, null) : null;
            if (diagnosis != null) return new[] { diagnosis.Reason, diagnosis.Step };
            return new[] { "Место замедления установить не удалось.", Vpn || Proxy == true ? Settings : Other, Quiet };
        }

        static string Rate(long n) { return n <= 0 ? "?" : Lang.F("{0} Мбит/с", n); }

        IEnumerable<string> SpeedChecks()
        {
            long speed = Link == null ? 0 : Link.Speed;
            if (Card.Wired)
            {
                string duplex = Link != null && Link.Half ? Lang.T("полудуплекс") :
                    Link != null && Link.Full ? Lang.T("полный дуплекс") : "?";
                string mode = Link != null && Link.Forced ? ", " + Lang.T("Вручную") : "";
                var diagnosis = SpeedWhy.Card(Link, Switches, out speed);
                if (speed > 0 && Link.Speed <= 0) mode += ", SNMP";
                string mark = diagnosis != null && diagnosis.Weight != Weight.Note ? "[!] " : speed > 0 ? "[OK] " : "[?] ";
                yield return mark + "Ethernet  " + Rate(speed) + ", " + duplex + mode +
                    "  (" + Lang.T("Карта поддерживает") + " " + Rate(Link == null ? 0 : Link.Can) + ")";
            }
            else
            {
                var w = Wifi ?? new WifiLink { Quality = -1 };
                string signal = !w.NoDbm && w.Rssi < 0 ? w.Rssi + " dBm" : w.Quality >= 0 ? w.Quality + "%" : "?";
                yield return (Weak ? "[!] " : signal == "?" ? "[?] " : "[OK] ") + Lang.T("Сигнал") + "  " + signal +
                    ", " + (w.Mhz > 0 ? w.Mhz.ToString() : "?") + " " + Lang.T("МГц") + "  Wi-Fi  ↓ " + Rate(w.Down) + "  ↑ " + Rate(w.Up);
                if (speed > 0) yield return Lang.T("Скорость") + "  " + Rate(speed);
            }
            if (!CanTest) yield break;
            yield return Near.Describe(Net.ToText(Card.Gateway), NearBad);
            yield return Far.Describe(WhyProbe.External, FarBad);
            double estimate = Pace.Limited(LocalRate, speed);
            yield return Lang.T(SpeedWhy.ReplyTitle) + " - " + Lang.T("Роутер") + " (Pace)  " +
                (estimate > 0 ? "~" + Lang.F("{0} Мбит/с", Lang.Num(estimate, "0.#")) : "?");
            if (estimate > 0)
            {
                if (SpeedWhy.Estimate(estimate) > 0)
                    yield return Lang.T(SpeedWhy.PingCell(estimate)) + " (" + Lang.T(SpeedWhy.EstimateTitle) + "). " + Lang.T(SpeedWhy.PathInfo);
                else yield return Lang.T(SpeedWhy.ReplyInfo);
                yield return Lang.T(SpeedWhy.PortHelp);
            }
        }
    }

    partial class WhyProbe
    {
        internal const string External = "1.1.1.1";
        protected virtual Nic LinkInfo(Adapter card)
        {
            return Advice.Cards().FirstOrDefault(n => n.Name == card.Name);
        }
        protected virtual long Echo(uint ip) { return Scanner.PingOnce(ip, 500); }
        protected virtual double Measure(uint ip, Func<bool> stop) { return Pace.Measure(ip, stop); }

        protected virtual void Pause(CancellationToken stop) { if (stop.WaitHandle.WaitOne(120)) stop.ThrowIfCancellationRequested(); }

        void Sample(Why r, CancellationToken stop, IProgress<string> progress)
        {
            uint gateway = r.Card.Gateway;
            if (progress != null) progress.Report("ping");
            uint outside = Net.ToUint(System.Net.IPAddress.Parse(External));
            for (int i = 0; i < 10; i++)
            {
                if (i > 0) Pause(stop);
                if (!r.Outsider) r.Near.Add(Within(stop, 900, () => (long?)Echo(gateway)));
                r.Far.Add(Within(stop, 900, () => (long?)Echo(outside)));
            }
            r.Ping = r.Near.Heard;
            if (!r.Ping || r.Card.Mask == 0 || gateway == r.Card.Ip || !r.Card.Contains(gateway)) return;
            if (progress != null) progress.Report("Pace");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            r.LocalRate = Within(stop, 5000, () => Measure(gateway, () => stop.IsCancellationRequested || watch.ElapsedMilliseconds >= 4400));
        }
    }
}
