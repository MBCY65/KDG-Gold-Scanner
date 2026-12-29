// SPDX-License-Identifier: Apache-2.0
// Проверка по запросу. Не зависит от сканирования, его диапазона и сохранённых устройств.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace KdgNetScanner
{
    sealed partial class Why
    {
        public const string Title = "Почему нет интернета?", More = "Подробнее", Copy = "Скопировать результат";
        public const string Happened = "Что случилось", Do = "Что сделать";
        public Adapter Card;
        public bool Read, Vpn, Ping, Arp;
        public bool? Dhcp, Proxy;
        public WifiLink Wifi;
        public readonly List<Attempt> Outside = new List<Attempt>();

        public class Attempt
        {
            public string Target;
            public bool Ok;
            public long Ms;
            public override string ToString() { return Mark(Ok) + Target + "  " + Why.Milliseconds(Ms); }
        }

        public static bool Valid(uint ip) { return ip != 0 && (ip >> 16) != 0xA9FE; }
        public bool CanTest { get { return Card != null && Valid(Card.Ip) && Card.Gateway != 0; } }
        bool Online { get { return Far.Heard || Outside.Any(x => x.Ok); } }
        bool Resolved { get { return Names.Any(x => x.Found); } }
        const string Reconnect = "Подключитесь к сети заново.", Restart = "Перезагрузите роутер.";
        const string Other = "Попробуйте открыть другой сайт.", Settings = "Проверьте настройки VPN и прокси.";

        // Первый элемент - одна причина, остальные - шаги в порядке выполнения.
        public string[] Advice()
        {
            if (!Read) return new[] { "Не удалось прочитать настройки сети.", "Проверить снова" };
            if (Card == null) return new[] { "Нет подключения к сети.", "Проверьте кабель или подключитесь к Wi-Fi." };
            if (!Valid(Card.Ip) && Dhcp == true) return new[] { "Компьютер не получил адрес от роутера", Reconnect, Restart };
            if (!Valid(Card.Ip)) return new[] { "Нет рабочего адреса IPv4.", Reconnect, "Проверьте настройки IPv4 и DHCP." };
            if (Card.Gateway == 0) return new[] { "Не задан шлюз для выхода в интернет.", "Проверьте настройки IPv4 и DHCP.", "Если интернета нет, поставьте в свойствах подключения автоматическое получение адреса." };
            if (Unexpected) return new[] { Redirect, DnsSettings, Other };
            if (Slow)
            {
                string[] advice = SlowAdvice();
                if (advice != null) return advice;
            }
            if (!Online)
            {
                if (Vpn || Proxy == true) return new[] { "Прямое соединение по IP не удалось.", Settings, Other };
                if (!Ping && !Arp) return new[] { "Роутер не отвечает.", Reconnect, Restart };
                if (Resolved) return new[] { "Прямое соединение по IP не удалось.", Other, "Проверьте правила брандмауэра." };
                return new[] { "Роутер отвечает. Проблема, вероятно, на роутере или у провайдера.", Restart, "Если не помогло, позвоните провайдеру." };
            }
            if (!Resolved) return new[] { "Связь по IP есть, но DNS не находит адреса сайтов.", "Проверьте настройки DNS.", Reconnect };
            if (Names.Any(x => !x.Found)) return new[] { "DNS нашёл адрес только одного сайта.", Other, "Проверьте настройки DNS." };
            return Vpn || Proxy == true ? new[] { "Связь по IP и DNS работает.", Other, Settings } : new[] { "Связь по IP и DNS работает.", Other };
        }

        internal static string Milliseconds(object value)
        {
            return Lang.Code == "ru" ? value + " мс" : Lang.F("{%0} мс", value);
        }

        static string Mark(bool ok) { return ok ? "[OK] " : "[!] "; }
        static string Yes(bool? value) { return value.HasValue ? Lang.T(value.Value ? "Да" : "Нет") : "?"; }

        public IEnumerable<string> Checks(bool local)
        {
            if (Read)
            {
                string link = Card == null ? "" : " - " + (Card.Wired ? Lang.T("Кабель") : "Wi-Fi");
                if (Wifi != null)
                {
                    if (local) link += " " + new string(Wifi.Ssid.Where(c => !char.IsControl(c)).ToArray());
                    if (Wifi.Quality >= 0) link += " (" + Wifi.Quality + "%)";
                }
                yield return Mark(Card != null) + Lang.T("Подключение") + link;
                if (Card != null)
                {
                    string mode = !Dhcp.HasValue ? "DHCP ?" : Dhcp.Value ? "DHCP" : Lang.T("Вручную");
                    yield return Mark(Valid(Card.Ip)) + "IPv4  " + (Card.Ip == 0 ? "-" : Net.ToText(Card.Ip)) + " (" + mode + ")";
                    if (Valid(Card.Ip))
                        yield return Mark(Ping || Arp) + Lang.T("Роутер") + "  " + (Card.Gateway == 0 ? "-" : Net.ToText(Card.Gateway) + (Ping ? " (ping)" : Arp ? " (ping -, ARP +)" : " (ping -, ARP -)"));
                    if (CanTest)
                    {
                        yield return Mark(Online) + Lang.T("Интернет") + " (IPv4)";
                        yield return Mark(Resolved && Names.All(x => x.Found) && !SlowDns && !Unexpected) +
                            "DNS (OS)  " + Names.Count(x => x.Found) + "/" + Names.Count + "  " + string.Join(", ", Names.Select(a => a.Time));
                        if (SlowDns) yield return "[!] " + Lang.T("Система долго ищет адреса сайтов.");
                        if (Different) yield return "[!] " + Lang.T(Difference);
                    }
                    if (Config.Display != "" || CanTest) yield return Lang.T("Серверы DNS") + "  " + (Config.Display == "" ? "-" : Config.Display);
                    if (Slow) foreach (string line in SpeedChecks()) yield return line;
                }
            }
            if (Slow) yield return Lang.T(Limit);
            yield return Mark(Read && !Vpn && Proxy == false) + "VPN - " + Yes(Read ? (bool?)Vpn : null) + ", " + Lang.T("Прокси") + " - " + Yes(Proxy);
        }

        public IEnumerable<string> Details(bool local)
        {
            if (!CanTest) { yield return Lang.T("Внешние проверки пропущены."); yield break; }
            if (!Ping)
            {
#if LINUX
                yield return "ARP (UDP " + Net.ToText(Card.Gateway) + ":9)";
#else
                yield return "ARP " + Net.ToText(Card.Gateway);
#endif
            }
            yield return Lang.T("Только соединение TCP или ping. Данные приложения не отправляются.");
            foreach (Attempt a in Outside) yield return a.ToString();
            foreach (string line in DnsLines(local)) yield return line;
        }

        public string Text(bool details, bool local)
        {
            var lines = Checks(local).ToList();
            lines.Insert(0, Lang.T(Slow ? SlowMode : Offline));
            string[] a = Advice();
            lines.Add(""); lines.Add(Lang.T(Happened)); lines.Add(Lang.T(a[0]));
            // Если найдена другая проблема, оставляем и пояснение скорости канала.
            var link = Slow && CanTest ? SpeedWhy.Card(Link, Switches) : null;
            if (link != null && !a.Contains(link.Reason))
            {
                lines.Add(Lang.T(link.Reason));
                if (link.Step != "" && !a.Contains(link.Step)) a = a.Concat(new[] { link.Step }).ToArray();
            }
            lines.Add(""); lines.Add(Lang.T(Do));
            for (int i = 1; i < a.Length; i++) lines.Add(i + ". " + Lang.T(a[i]));
            if (details) { lines.Add(""); lines.Add(Lang.T(More)); lines.AddRange(Details(local)); }
            return string.Join(Environment.NewLine, lines);
        }
    }

    partial class WhyProbe
    {
#if !LINUX
        [System.Runtime.InteropServices.DllImport("iphlpapi.dll")]
        static extern int GetBestInterface(uint address, out int index);
#endif
        // Когда есть и кабель, и Wi-Fi, спрашиваем таблицу маршрутов ОС. Пакеты при этом не отправляются.
        static Adapter Preferred(List<Adapter> cards)
        {
            if (cards.Count < 2) return cards.FirstOrDefault();
#if LINUX
            string[] route = Tool.Run("ip", "-4 route get 1.1.1.1", 700).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            int i = Array.IndexOf(route, "dev");
            if (i >= 0 && i + 1 < route.Length) return cards.FirstOrDefault(a => a.Name == route[i + 1]) ?? cards[0];
#else
            int index;
            if (GetBestInterface(0x01010101, out index) == 0) return cards.FirstOrDefault(a => a.Index == index) ?? cards[0];
#endif
            return cards[0];
        }

        protected virtual Why Read()
        {
            var result = new Why { Read = true };
            var up = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).ToList();
            result.Vpn = up.Any(Routes.IsVpn);
            up.RemoveAll(n => n.NetworkInterfaceType == NetworkInterfaceType.Loopback || Routes.IsVpn(n));
            if (up.Count == 0) return result;
            var adapters = Net.Addresses(up.Where(n => n.Supports(NetworkInterfaceComponent.IPv4)));
            Adapter card = Preferred(adapters.Where(a => a.HasGateway && Why.Valid(a.Ip)).ToList());
            if (card == null)
            {
                // У подключённой карты может ещё не быть ни одного адреса. Виртуальные мосты не считаем кабелем.
                var real = Advice.Cards();
                var nic = real.Where(n => up.Any(i => i.Name == n.Name))
                    .OrderByDescending(n => Why.Valid(n.Ip)).FirstOrDefault();
                if (nic == null) return result;
                card = adapters.Where(a => a.Name == nic.Name).OrderByDescending(a => Why.Valid(a.Ip)).FirstOrDefault()
                    ?? new Adapter { Name = nic.Name, Wired = nic.Wired, Ip = nic.Ip, Gateway = nic.Gateway, Mask = nic.Mask };
            }
            var ni = up.First(n => n.Name == card.Name);
            card.Id = ni.Id;
            result.Card = card;
            try
            {
                long speed = ni.Speed;
                if (speed > 0 && speed <= 1000000000000) result.Link = new Nic { Wired = card.Wired, Speed = speed / 1000000 };
            }
            catch (NetworkInformationException) { }
            catch (NotSupportedException) { }
#if !LINUX
            var properties = ni.GetIPProperties();
            result.Config = DnsConfig.Windows(card.Id, properties.DnsAddresses);
            var ipv4 = ni.Supports(NetworkInterfaceComponent.IPv4) ? properties.GetIPv4Properties() : null;
            if (ipv4 != null) result.Dhcp = ipv4.IsDhcpEnabled;
#endif
            return result;
        }

        protected virtual bool Proxy()
        {
#if LINUX
            return LinuxProxy();
#else
            const string path = @"\Software\Microsoft\Windows\CurrentVersion\Internet Settings";
            const string policy = @"HKEY_LOCAL_MACHINE\Software\Policies\Microsoft\Windows\CurrentVersion\Internet Settings";
            object perUser = Microsoft.Win32.Registry.GetValue(policy, "ProxySettingsPerUser", null);
            string key = (perUser is int && (int)perUser == 0 ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER") + path;
            return Convert.ToInt32(Microsoft.Win32.Registry.GetValue(key, "ProxyEnable", 0)) != 0 ||
                !string.IsNullOrWhiteSpace(Microsoft.Win32.Registry.GetValue(key, "AutoConfigURL", null) as string);
#endif
        }

        protected virtual WifiLink Wireless(string id, bool frequency) { return Air.Linked(id, frequency); }
        protected virtual bool Ping(uint ip) { return Scanner.PingOnce(ip, 800) >= 0; }
        protected virtual bool Arp(Adapter card) { return !string.IsNullOrEmpty(Scanner.Arp(card.Gateway, card)); }
        protected virtual bool Connect(IPAddress ip)
        {
            using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                var ar = socket.BeginConnect(new IPEndPoint(ip, 443), null, null);
                using (var wait = ar.AsyncWaitHandle)
                {
                    if (!wait.WaitOne(1200)) return false;
                    socket.EndConnect(ar);
                    return true;
                }
            }
        }

        // Отдельный срок у каждой операции, включая системные вызовы без собственного тайм-аута.
        // Опоздавшая операция не пишет в результат. Закрытое окно не запускает следующие запросы.
        static T Within<T>(CancellationToken stop, int ms, Func<T> ask)
        {
            stop.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            var task = Task.Run(() =>
            {
                if (stop.IsCancellationRequested || watch.ElapsedMilliseconds >= ms) return default(T);
                try { return ask(); }
                catch (Exception ex) { Debug.WriteLine(ex); return default(T); }
            });
            return task.Wait(ms, stop) ? task.Result : default(T);
        }

        static bool Try(CancellationToken stop, List<Why.Attempt> list, string target, int ms, Func<bool> ask)
        {
            var watch = Stopwatch.StartNew();
            bool ok = Within(stop, ms, ask);
            list.Add(new Why.Attempt { Target = target, Ok = ok, Ms = watch.ElapsedMilliseconds });
            return ok;
        }

        public Why Run(CancellationToken stop, IProgress<string> progress = null, bool slow = false)
        {
            Why r = Within(stop, 4500, Read) ?? new Why();
            r.Slow = slow;
            Adapter card = r.Card;
            if (card != null)
            {
                if (slow)
                {
                    Nic n = Within(stop, 4500, () => LinkInfo(card));
                    if (n != null)
                    {
                        if (n.Speed <= 0 && r.Link != null) n.Speed = r.Link.Speed;
                        r.Link = n;
                    }
                }
                if (!card.Wired) r.Wifi = Within(stop, 1500, () => Wireless(card.Id, slow));
#if LINUX
                r.Config = Within(stop, 2500, () => DnsConfig.Read(card)) ?? new DnsConfig { Source = "?" };
                r.Dhcp = Within(stop, 2300, () => LinuxDhcp(card.Name));
#endif
            }
            if (r.CanTest)
            {
                if (progress != null) progress.Report("Роутер");
                if (slow) Sample(r, stop, progress);
                else r.Ping = Within(stop, 1300, () => Ping(card.Gateway));
                if (!r.Ping) r.Arp = Within(stop, 9500, () => Arp(card));
                if (progress != null) progress.Report("Интернет");
                foreach (string address in new[] { External, "8.8.8.8", "9.9.9.9" })
                {
                    var ip = IPAddress.Parse(address);
                    if (!Try(stop, r.Outside, "TCP " + address + ":443", 1600, () => Connect(ip)))
                        Try(stop, r.Outside, "ping " + address, 1300, () => Ping(Net.ToUint(ip)));
                }
                if (progress != null) progress.Report("DNS");
                foreach (string host in new[] { "kdggold.com", "example.com" })
                    r.Names.Add(Timed(stop, host, null));
                r.Negative = Timed(stop, WhyDns.Negative(Environment.GetEnvironmentVariable("KDG_DNS_NX_ZONE")), null);
            }
            if (progress != null) progress.Report("Прокси");
            r.Proxy = Within(stop, 2000, () => (bool?)Proxy());
            return r;
        }
    }
}
