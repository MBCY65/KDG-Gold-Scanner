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
        public bool CanTest { get { return !Moved && Card != null && Valid(Card.Ip) && Card.Gateway != 0; } }
        bool Online { get { return Far.Heard || Outside.Any(x => x.Ok); } }
        bool Resolved { get { return Names.Any(x => x.Found); } }
        const string Reconnect = "Подключитесь к сети заново.", Restart = "Перезагрузите роутер.";
        const string Later = "Подождите несколько минут и проверьте снова.";
        const string Other = "Попробуйте открыть другой сайт.", Settings = "Проверьте настройки VPN и прокси.";

        internal const string Lost = "Подключение к сети прервалось или сменилось во время проверки.";
        // Первый элемент - одна причина, остальные - шаги в порядке выполнения.
        public string[] Advice()
        {
            if (Moved) return new[] { Lost, "Проверить снова" };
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
                if (Detour) return new[] { "Прямое соединение по IP не удалось.", Settings, Other };
                if (Live && Wan != false && !Joining) return new[] { "Прямое соединение по IP не удалось.", Other, "Проверьте правила брандмауэра." };
                if (Wrong != 0) return new[] { "Возможно, в настройках указан неверный адрес роутера: в этой сети отвечает другой роутер.", CheckAddress };
                if (!RouterOk) return NoRouter();
                if (Joining) return new[] { "Роутер сейчас соединяется с провайдером.", Later, Call };
                if (Wan == false) return new[] { "Роутер сообщает, что у него нет связи с провайдером.", "Проверьте кабель провайдера и индикаторы на роутере.", Restart, Call };
                if (Beyond != 0) return new[] { "За роутером связь есть, но интернет не отвечает.", Later, Call };
                if (Wan == true) return new[] { "Роутер сообщает, что связь с провайдером есть, но интернет не отвечает.", Later, Restart, Call };
                return new[] { "Роутер отвечает. Проблема, вероятно, на роутере или у провайдера.", Restart, Call };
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
            if (Read && !Moved)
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
                        yield return RouterMark + Lang.T("Роутер") + "  " + (Card.Gateway == 0 ? "-" : Net.ToText(Card.Gateway) + (Outsider && !Ping ? "" : Ping ? " (ping)" : Arp ? " (ping -, ARP +)" : Mute || Slow ? " (ping -, ARP -)" : " (ping ?, ARP ?)"));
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
            if (!Ping && !Outsider)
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
            if (!Slow && !local && Read) lines.Insert(1, Lang.T(Road) + ": " + ChainText(false));      // на экране вместо строки рисунок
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
            result.Own = adapters.Select(a => a.Ip).ToArray();
            foreach (var n in up)
                try { result.Own6.AddRange(n.GetIPProperties().UnicastAddresses.Select(x => x.Address).Where(x => x.AddressFamily == AddressFamily.InterNetworkV6)); }
                catch (NetworkInformationException) { }
            result.Overlap = adapters.Any(a => a.Name != card.Name && a.Ip != 0 && (card.Contains(a.Ip) || a.Contains(card.Ip)));
            var ni = up.First(n => n.Name == card.Name);
            card.Id = ni.Id;
            if (card.Wired) result.Mac = BitConverter.ToString(ni.GetPhysicalAddress().GetAddressBytes());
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

        /// <summary>null - узнать не удалось.</summary>
        protected virtual bool? Proxy()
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
        /// <summary>Последний запрос не ушёл с этого компьютера: молчанием это считать нельзя.</summary>
        protected bool Stuck;
        protected virtual bool Ping(uint ip) { long ms = Scanner.PingTry(ip, 800); Stuck = ms < -1; return ms >= 0; }
        protected virtual bool Arp(Adapter card, Func<bool> stop) { bool yes = !string.IsNullOrEmpty(Scanner.Arp(card.Gateway, card, stop)); Unasked = Scanner.ArpFailed; return yes; }
        /// <summary>То же о запросе ARP: система не смогла спросить.</summary>
        protected bool Unasked;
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
        T Within<T>(CancellationToken stop, int ms, Func<T> ask)
        {
            Still(stop);
            var watch = Stopwatch.StartNew();
            var task = Task.Run(() =>
            {
                if (stop.IsCancellationRequested || watch.ElapsedMilliseconds >= ms || gone()) return default(T);
                try { return ask(); }
                catch (Exception ex) { Debug.WriteLine(ex); return default(T); }
            });
            T said = task.Wait(ms, stop) ? task.Result : default(T); Still(stop); return said;
        }

        bool Try(CancellationToken stop, List<Why.Attempt> list, string target, int ms, Func<bool> ask)
        {
            var watch = Stopwatch.StartNew();
            bool ok = Within(stop, ms, ask);
            list.Add(new Why.Attempt { Target = target, Ok = ok, Ms = watch.ElapsedMilliseconds });
            return ok;
        }

        public Why Run(CancellationToken stop, IProgress<string> progress = null, bool slow = false)
        {
            try { return Go(stop, progress, slow); }
            catch (LinkLost) { return new Why { Moved = true, Slow = slow }; }
        }

        Why Go(CancellationToken stop, IProgress<string> progress, bool slow)
        {
            LinkWatch.Look(); int since = LinkWatch.Turn;
            Why r = Within(stop, 4500, Read) ?? new Why();
            r.Slow = slow; r.Since = since;
            Adapter card = r.Card; if (card != null && Why.Valid(card.Ip)) gone = () => Left(card.Ip, since);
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
            // Свичи и соседи запомнены при сканировании: в другой сети они чужие
            if (card != null && !r.Overlap && Around.Fits(card, r.Wifi))
            {
                r.Switches = Around.Switches;
                Port port = r.Mac == "" ? null : SwitchPorts.Own(Around.Switches, r.Mac, out r.Plug);
                if (port == null) r.Plug = null; else r.Socket = port.Name;
            }
            if (r.CanTest)
            {
                if (progress != null) progress.Report("Роутер");
                bool? heard = slow ? false : (bool?)null;      // null - ответа не дождались или запрос не ушёл: это не молчание
                if (slow) Sample(r, stop, progress);
                else if (!r.Outsider) r.Ping = (heard = Within(stop, 1300, () => Ping(card.Gateway) ? true : Stuck ? (bool?)null : false)) == true;      // адрес не из этой сети: запрос ушёл бы за её пределы
                if (!r.Ping && !r.Outsider)
                {
                    var watch = Stopwatch.StartNew(); Func<bool> late = () => stop.IsCancellationRequested || gone() || watch.ElapsedMilliseconds >= ArpTime;
                    var arp = Within(stop, ArpTime, () => Arp(card, late) ? true : Unasked || late() ? (bool?)null : false);
                    r.Arp = arp == true; r.Mute = arp == false && heard == false;
                }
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
            r.Proxy = Within(stop, 2000, Proxy);
            if (r.NeedsChain)
            {
                if (progress != null) progress.Report("Место обрыва");
                FindBreak(r, stop);
            }
            Stay(r, stop);
            return r;
        }
    }
}
