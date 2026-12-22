// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Сканирование: сначала поиск (ARP в своей сети, ping в чужой), затем подробности по найденным.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace KdgNetScanner
{
    public class HostResult
    {
        public uint Ip;
        public string Mac = "";
        public long Ping = -1;
        public double[] Lag = new double[0];
        internal readonly ServiceCheck Check = new ServiceCheck();
        public bool Detailed, Browsed;
        public string HostName;
        public bool AppleHint;
        public string Says = "";
        public string SaysModel = "";      // модель отдельным полем, как её объявило устройство; имя сюда не попадает
        public HashSet<string> Services = new HashSet<string>();
        public List<int> TvPorts = new List<int>();
        public string Web = "";
        public int Ttl;
        public List<int> Odd;           // null = не проверяли
        public List<int> Ports;
    }

    public partial class Scanner
    {
        readonly Settings set;
        readonly List<Adapter> adapters;
        readonly Func<uint, int, long> echo;
        readonly Func<uint, int, int, bool> connect;
        readonly List<int> ports;
        volatile bool stop;
        Dictionary<uint, Mdns.Info> bonjour = new Dictionary<uint, Mdns.Info>();
        volatile bool browsed;
        readonly ManualResetEvent bonjourDone = new ManualResetEvent(false);
        int checkedCount, detailedCount, foundCount;

        // События приходят из рабочих потоков
        public event Action<HostResult> Found;
        public event Action<HostResult> Detailed;
        public event Action<bool> Finished;   // true = остановлено человеком

        public int Total { get; private set; }
        public int Checked { get { return checkedCount; } }
        public int FoundCount { get { return foundCount; } }
        public int DetailedCount { get { return detailedCount; } }

        internal ScanPlan Plan;
        public Scanner(Settings s) : this(s, Net.Mine(), PingOnce, null) { }
        internal Scanner(Settings s, List<Adapter> local, Func<uint, int, long> ping, Func<uint, int, int, bool> tcp)
        {
            set = s.Copy(); ports = s.PortList(); adapters = local;
            echo = ping; connect = tcp ?? PortOpen;
        }
        public void Stop() { ended = ended ?? Stopwatch.StartNew(); stop = true; }
        int pulse;      // чьи огоньки: запоздавший поток остановленного сканирования новых не зажигает
        volatile Stopwatch ended;      // сколько прошло после остановки: срок на завершение один на всё сканирование
        /// <summary>Порты, которые проверяет именно это сканирование: в настройках их за это время могли поменять.</summary>
        public List<int> Ports { get { return ports; } }

        public void Start(List<uint> ips, bool fresh = false)
        {
            pulse = Pulse.Start(ips.Count > 0 && fresh); Total = ips.Count * set.Tries;   // ход считаем по всем проходам, чтобы полоса шла ровно
            new Thread(() => Run(ips)) { IsBackground = true, Name = "scan" }.Start();
        }

        /// <summary>Быстро узнать, кто отвечает в своей сети: адрес и MAC. asked - какие адреса действительно проверены. Вызывать не из потока окна.</summary>
        public Dictionary<uint, string> Sweep(uint from, uint to, HashSet<uint> asked)
        {
            var up = new Dictionary<uint, string>(); var ips = new List<uint>();
            for (uint i = from; i <= to && i >= from; i++) if (adapters.Any(a => !a.Vpn && a.Mask < 0xFFFFFFFE && a.Contains(i))) ips.Add(i);
            Parallel(ips, 16, ip => { string m = Arp(ip, adapters.First(a => !a.Vpn && a.Mask < 0xFFFFFFFE && a.Contains(ip))); lock (up) { asked.Add(ip); if (m != null) up[ip] = m; } });
            return stop ? null : up;
        }

        // На удалённом канале следим только за уже найденными устройствами.
        // Старую таблицу ARP роутера не используем как признак доступности.
        internal void WatchRemote(Dictionary<uint, string> up, HashSet<uint> asked, Dictionary<uint, string> known)
        {
            if (up == null || Plan == null) return;
            foreach (var group in known.Keys.Where(ip => Route(ip) != null || Vpn(ip)).GroupBy(Route))
            {
                bool vpn = group.Key == null || group.Key.Vpn;
                Parallel(group.ToList(), vpn ? set.VpnThreads : Math.Min(8, set.HostThreads), ip => {
                    var r = RemoteProbe(ip, null, vpn);
                    lock (up) { asked.Add(ip); if (r != null) up[ip] = known[ip]; }
                });
            }
        }

        void Run(List<uint> ips)
        {
            // Отдельный проход со всеми повторами на подсеть. Удалённые узлы не попадают
            // в очередь локальных запросов (mDNS, UPnP, TV, измерение задержек).
            var home = ips.Where(ip => Route(ip) == null && !Vpn(ip)).ToList();
            if (home.Count != 0) Local(home);
            if (!stop)
                foreach (var group in ips.Where(ip => Route(ip) != null || Vpn(ip)).GroupBy(Route))
                {
                    if (stop) break;
                    Routed(group.ToList(), group.Key);
                }
            if (Finished != null) Finished(stop);
        }

        Subnet Route(uint ip) { return Plan == null ? null : Plan.Route(ip); }
        bool Vpn(uint ip) { return adapters.Any(a => a.Vpn && a.Contains(ip)); }

        void Routed(List<uint> left, Subnet route)
        {
            bool vpn = route == null || route.Vpn;
            for (int pass = 1; pass <= set.Tries && left.Count != 0 && !stop; pass++)
            {
                var missed = new List<uint>();
                int remaining = set.Tries - pass;
                Parallel(left, vpn ? set.VpnThreads : set.HostThreads, ip =>
                {
                    HostResult r = RemoteProbe(ip, route, vpn);
                    if (stop) return;
                    Interlocked.Add(ref checkedCount, r == null ? 1 : remaining + 1);
                    if (r == null) { lock (missed) missed.Add(ip); return; }
                    Interlocked.Increment(ref foundCount);
                    Pulse.Seen(ip, pulse); Pulse.At(ip, pulse);
                    try
                    {
                        if (Found != null) Found(r);
                        if (!vpn && set.ResolveNames) r.HostName = Names.DnsOnly(ip, () => stop);
                        r.Detailed = true;
                        Interlocked.Increment(ref detailedCount);
                        if (!stop && Detailed != null) Detailed(r);
                    }
                    finally { Pulse.Done(ip, pulse); }
                });
                left = missed;
            }
        }

        HostResult RemoteProbe(uint ip, Subnet route, bool vpn)
        {
            long ms = echo(ip, vpn ? set.VpnTimeout : set.PingTimeout);
            var r = new HostResult { Ip = ip, Ping = ms, Ports = new List<int>() };
            if (ms < 0)
            {
                foreach (int port in new[] { 80, 443, 22 })
                {
                    if (stop) return null;
                    if (connect(ip, port, vpn ? set.VpnTimeout : Math.Min(set.PortTimeout, 400)))
                    { r.Ports.Add(port); break; }
                }
                if (r.Ports.Count == 0) return null;
            }
            string mac;
            var macs = route == null ? null : route.Macs;
            if (macs != null && macs.TryGetValue(ip, out mac)) r.Mac = mac;
            return r;
        }

        void Local(List<uint> ips)
        {
            new Thread(() =>
            {
                try
                {
                    if (set.ResolveNames)
                    {
                        var local = adapters.Where(a => !a.Vpn && a.Mask < 0xFFFFFFFE && ips.Any(a.Contains)).Select(a => a.Ip).ToList();
                        bonjour = Mdns.Browse(local, () => stop);
                        browsed = local.Count != 0;
                    }
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                bonjourDone.Set();
            }) { IsBackground = true, Name = "bonjour" }.Start();
            var details = new Queue<HostResult>();
            bool searching = true;
            var workers = new List<Thread>();
            for (int i = 0; i < set.DetailThreads; i++)
            {
                var w = new Thread(() =>
                {
                    while (true)
                    {
                        HostResult r;
                        lock (details)
                        {
                            while (details.Count == 0 && searching && !stop) Monitor.Wait(details, 500);
                            if (stop || details.Count == 0) return;
                            r = details.Dequeue();
                        }
                        Pulse.At(r.Ip, pulse); try { Detail(r); } catch (Exception ex) { Debug.WriteLine(ex); }
                        Pulse.Done(r.Ip, pulse);
                        Interlocked.Increment(ref detailedCount);
                        if (!stop && Detailed != null) Detailed(r);
                    }
                }) { IsBackground = true };
                w.Start(); workers.Add(w);
            }

            // Неответившие проверяются ещё раз отдельным проходом: спящий телефон или потерянный пакет
            List<uint> left = ips;
            for (int pass = 1; pass <= set.Tries && left.Count > 0 && !stop; pass++)
            {
                int skipped = set.Tries - pass;
                var missed = new List<uint>();
                Parallel(left, pass == 1 ? set.HostThreads : set.HostThreads * 2, ip =>      // во втором проходе почти все молчат: только ждём, по 3 секунды на адрес
                {
                    HostResult r = null;
                    try { r = Probe(ip); } catch (Exception ex) { Debug.WriteLine(ex); }
                    if (r != null)
                    {
                        Interlocked.Increment(ref foundCount); Pulse.Seen(ip, pulse);
                        if (Found != null) Found(r);
                        lock (details) { details.Enqueue(r); Monitor.Pulse(details); }
                    }
                    else lock (missed) missed.Add(ip);
                    Interlocked.Add(ref checkedCount, r != null ? skipped + 1 : 1);
                });
                lock (missed) { left = missed.ToList(); } left.Sort();
            }
            lock (details) { searching = false; Monitor.PulseAll(details); }
            Join(workers);
        }

        /// <summary>Ждать не дольше ms и не дольше, чем до остановки.</summary>
        internal static bool Wait(WaitHandle h, int ms, Func<bool> stop)
        {
            for (var w = Stopwatch.StartNew(); !stop(); )
            {
                long left = Math.Max(0, ms - w.ElapsedMilliseconds);
                if (h.WaitOne((int)Math.Min(100, left))) return true;
                if (left == 0) return false;
            }
            return false;
        }

        void Parallel(List<uint> items, int threads, Action<uint> work)
        {
            int next = -1, lane = Pulse.Mine;      // помощники мигают огоньком того же устройства
            var list = new List<Thread>();
            for (int i = 0; i < Math.Min(threads, items.Count); i++)
            {
                var t = new Thread(() =>
                {
                    int n; Pulse.Mine = lane;
                    while (!stop && (n = Interlocked.Increment(ref next)) < items.Count) try { work(items[n]); } catch (Exception ex) { Debug.WriteLine(ex); }      // сбой на одном адресе не должен закрывать программу
                }) { IsBackground = true };
                t.Start(); list.Add(t);
            }
            Join(list);
        }
        // Ping и веб-страницу Windows не прерывает. После кнопки "Остановить" их не ждём: ответ всё равно уже никому не нужен, поток закончится сам
        void Join(List<Thread> list)
        {
            foreach (Thread t in list)
                while (!t.Join(50)) if (stop && ended.ElapsedMilliseconds > 700) return;
        }

        /// <summary>null = устройства нет. В своей сети решает ARP: на него отвечает любое устройство, даже если ping закрыт.</summary>
        HostResult Probe(uint ip)
        {
            Adapter a = adapters.FirstOrDefault(x => x.Contains(ip));
            if (a != null && a.Mask < 0xFFFFFFFE)
            {
                string mac = Arp(ip, a);
                return mac == null ? null : new HostResult { Ip = ip, Mac = mac, Ping = PingOnce(ip, 1000) };
            }
            long ms = PingOnce(ip, set.PingTimeout);
            return ms < 0 ? null : new HostResult { Ip = ip, Ping = ms };
        }

        /// <summary>Глубокая проверка одного устройства. До полуминуты, вызывать не из потока окна. null - не ответило или остановлено.</summary>
        public HostResult Investigate(uint ip)
        {
            if (Route(ip) != null || Vpn(ip))
            {
                var remote = RemoteProbe(ip, Route(ip), Vpn(ip) || Route(ip).Vpn);
                if (remote != null) remote.Detailed = true;
                return stop ? null : remote;
            }
            try
            {
                var local = adapters.Where(a => !a.Vpn && a.Mask < 0xFFFFFFFE && a.Contains(ip)).Select(a => a.Ip).ToList();
                bonjour = Mdns.Browse(local, () => stop);
                browsed = local.Count != 0;
            }
            catch (SocketException) { }
            bonjourDone.Set();
            HostResult r = Probe(ip);
            if (r != null) Detail(r, true);
            return r != null && r.Detailed ? r : null;
        }

        void Detail(HostResult r, bool deep = false)
        {
            for (int i = 0; i < 2 && !stop; i++)     // первый ответ бывает медленным (сон), берём лучший
            {
                long ms = PingOnce(r.Ip, set.PingTimeout);
                if (ms >= 0 && (r.Ping < 0 || ms < r.Ping)) r.Ping = ms;
            }
            if (stop) return;
            r.Lag = Lags(r);
            if (r.Lag.Length > 0) r.Ping = Math.Min(r.Ping, (long)r.Lag[0]);
            if (stop) return;
            // Имя узнаём, пока идут порты: на молчащее устройство уходит до восьми секунд. Точные времена отклика уже сняты, мешать нечему
            string name = null; int lane = Pulse.Mine; Thread who = null;
            if (set.ResolveNames) { who = new Thread(() => { Pulse.Mine = lane; try { name = Names.Resolve(r.Ip, () => stop); } catch (Exception ex) { Debug.WriteLine(ex); } }) { IsBackground = true, Name = "name" }; who.Start(); }
            r.Ports = ScanPorts(r.Ip, ports, 12);
            if (who != null) { while (!who.Join(50)) if (stop) return; if (!string.IsNullOrEmpty(name)) r.HostName = name; }
            Wait(bonjourDone, 8000, () => stop); if (stop) return;
            r.Browsed = browsed;
            Mdns.Info m;
            if (bonjour.TryGetValue(r.Ip, out m)) r.Services = m.Services;
            // Ждём уже запущенные DNS и Bonjour до дополнительных подключений.
            bool gentle = Kind.Gentle(r.Mac, name + (m == null ? "" : " " + m.Name + " " + m.Model), r.Services);
            if (!gentle && Kind.IsRandom(r.Mac) && !r.Ports.Contains(62078)) r.AppleHint = PortOpen(r.Ip, 49152);
            if (stop) return;
            bool extra = !gentle && !Kind.IsPayment(r.Mac) && !r.AppleHint && !r.Ports.Contains(62078) && !r.Ports.Contains(445) && !r.Ports.Contains(3389);
            if (extra) r.TvPorts = ScanPorts(r.Ip, Kind.TvPortList, 14);
            if (stop) return;
            if (set.ResolveNames && extra)
            {
                Adapter a = adapters.FirstOrDefault(x => x.Contains(r.Ip));
                Upnp.Info f = Upnp.Ask(r.Ip, a == null ? 0 : a.Ip, r.TvPorts.Contains(8009), () => stop);
                if (f != null) { r.Says = f.Says; r.SaysModel = f.Model; if (string.IsNullOrEmpty(name)) r.HostName = f.Name; }
                // 1.38: общая модель (iRadio Renderer), а в имени устройства - код линейки изготовителя: берём только "линейка + код" из таблицы Upnp.Lines
                string line = f == null ? "" : Upnp.LineModel(f.Name, f.Model);
                if (line != "") { r.SaysModel = line; r.Says = line + " (" + Upnp.LineBrand(f.Name) + ")"; }
            }
            if (stop) return;
            // Ни одного порта: похоже на спящий телефон. За эти секунды он мог проснуться, спрашиваем ещё раз
            if (!gentle && r.Ports.Count == 0 && r.TvPorts.Count == 0)
            {
                r.Ports = ScanPorts(r.Ip, ports, 12); if (stop) return;
                if (!r.AppleHint && Kind.IsRandom(r.Mac) && !r.Ports.Contains(62078)) r.AppleHint = PortOpen(r.Ip, 49152);
                if (set.ResolveNames && string.IsNullOrEmpty(r.HostName) && (r.Ports.Count > 0 || r.AppleHint)) r.HostName = Names.Resolve(r.Ip, () => stop);
                if (stop) return;
            }
            if (m != null)
            {
                if (r.Says == "" && m.Model != "") { r.SaysModel = m.Model; r.Says = m.Model + (m.Maker == "" || m.Model.IndexOf(m.Maker, StringComparison.OrdinalIgnoreCase) >= 0 ? "" : " (" + m.Maker + ")"); }
                if (string.IsNullOrEmpty(r.HostName)) r.HostName = m.Name;
                // Объявленная служба - такой же признак, как её открытый порт
                foreach (KeyValuePair<string, int> x in Case.SamePort) if (m.Services.Contains(x.Key) && !r.TvPorts.Contains(x.Value)) r.TvPorts.Add(x.Value);
            }
            // 1.38: два узких добавления - только если устройство больше ничего о себе не сказало, признаки техники и прежние вопросы не меняются
            if (set.ResolveNames && r.Says == "" && !gentle && !Kind.IsPayment(r.Mac))
            {
                Adapter via = adapters.FirstOrDefault(x => x.Contains(r.Ip));
                // Коммутаторы Cisco Small Business на общий вопрос Bonjour молчат, а на прямой называют модель (SG350-10)
                string cisco = Oui.Find(r.Mac).IndexOf("Cisco", StringComparison.OrdinalIgnoreCase) >= 0 ? Mdns.CiscoModel(r.Ip, via == null ? 0 : via.Ip, 1500, () => stop) : "";
                if (cisco != "") { r.SaysModel = cisco; r.Says = cisco + " (Cisco)"; }
                // NAS с 445 проба по UPnP не спрашивала. Берём только NAS известных марок и только код модели (DS920+, TS-464):
                // имя, общее описание ("Virtual Printer" у ПК) и номера не берутся, марку пишем свою, а не присланную строку
                else if (!extra && !r.AppleHint && !r.Ports.Contains(62078) && r.Ports.Contains(445))
                {
                    Upnp.Info f = Upnp.Ask(r.Ip, via == null ? 0 : via.Ip, false, () => stop);
                    string brand = f == null ? "" : Upnp.NasBrand(f.Maker);
                    if (brand != "" && Upnp.NasModel.IsMatch(f.Model) && !Upnp.IdLike(f.Model)) { r.SaysModel = f.Model; r.Says = f.Model + " (" + brand + ")"; }
                }
                if (stop) return;
            }
            r.HostName = Names.Tidy(r.HostName); r.Says = Names.Tidy(r.Says);      // откуда бы имя ни пришло
            if (stop) return;
            if (deep || (set.ResolveNames && !gentle)) r.Web = Web.Read(r.Ip, r.Ports, () => stop, r.Check);
            if (stop) return;
            if (adapters.Any(x => x.Contains(r.Ip))) r.Ttl = Ttl(r.Ip);      // через роутер число уже меньше исходного
            if (!deep && !gentle)
            {
                string g = Kind.Guess(new Device { Ip = r.Ip, Mac = r.Mac, HostName = r.HostName ?? "", Says = r.Says, Services = r.Services, Ports = r.Ports, TvPorts = r.TvPorts, Lag = r.Lag, Web = r.Web, Ttl = r.Ttl, AppleHint = r.AppleHint });
                deep = g == "" || g.StartsWith("есть ") || g.StartsWith("похоже");
            }
            if (deep && !stop) r.Odd = ScanPorts(r.Ip, Case.OddPorts, 20);
            if (stop) return;
            r.Detailed = true;
        }

        // Точные времена отклика, чтобы отличить Wi-Fi от кабеля. Имеет смысл, только если сам ПК подключён кабелем и устройство в той же сети
        double[] Lags(HostResult r)
        {
            Adapter a = adapters.FirstOrDefault(x => x.Contains(r.Ip));
            if (r.Ping < 0 || a == null || !a.Wired || a.Ip == r.Ip) return new double[0];
            var t = new List<double>();
            int lost = 0;
            for (int i = 0; i < 15 && lost < 3 && !stop; i++)
            {
                var sw = Stopwatch.StartNew();
                long ms = PingOnce(r.Ip, 1000); if (ms < 0) { lost++; continue; }
                // Windows сама меряет целыми мс: 0 - ответ быстрее 1 мс. Наш точный замер на занятом или медленном ПК бывает завышен, больше её числа не берём
                if (i > 0) t.Add(Math.Min(sw.Elapsed.TotalMilliseconds, ms + 1.2));     // первый ответ может быть медленным из-за сна
                Thread.Sleep(40);
            }
            t.Sort();
            return t.ToArray();
        }

        static int Ttl(uint ip)
        {
            try { using (var p = new Ping()) { Pulse.Beat(); PingReply x = p.Send(Net.ToAddress(ip), 1500); if (x.Status != IPStatus.Success) return 0; var o = x.Options; return o == null ? 0 : o.Ttl; } }
            catch (PingException) { return 0; }
        }

        internal static long PingOnce(uint ip, int timeout)
        {
            try
            {
                using (var p = new Ping())
                {
                    Pulse.Beat(); PingReply x = p.Send(Net.ToAddress(ip), timeout); if (x.Status == IPStatus.Success) Pulse.Beat();
                    // "узел недоступен" присылает роутер или сам ПК, это не ответ устройства
                    return x.Status == IPStatus.Success ? x.RoundtripTime : -1;
                }
            }
            catch (PingException) { return -1; }
        }

        List<int> ScanPorts(uint ip, IEnumerable<int> which, int threads)
        {
            var open = new List<int>();
            Parallel(which.Select(p => (uint)p).ToList(), threads, p =>
            {
                if (PortOpen(ip, (int)p)) lock (open) open.Add((int)p);
            });
            lock (open) { List<int> l = open.ToList(); l.Sort(); return l; }
        }

        internal bool Stopped { get { return stop; } }

        // Только установка TCP-соединения, без чтения баннера и входа.
        internal bool WatchPort(uint ip, int port, int timeout) { return !stop && connect(ip, port, timeout); }

        bool PortOpen(uint ip, int port, int timeout = 0)
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                {
                    Pulse.Beat(); IAsyncResult ar = s.BeginConnect(new IPEndPoint(Net.ToAddress(ip), port), null, null);
                    using (var handle = ar.AsyncWaitHandle)
                    {
                        if (!Wait(handle, timeout > 0 ? timeout : set.PortTimeout, () => stop)) return false;
                        s.EndConnect(ar);
                    }
                    Pulse.Beat(); return true;
                }
            }
            catch (SocketException) { return false; }
        }

#if !LINUX
        [DllImport("iphlpapi.dll")]
        static extern int SendARP(uint dest, uint src, byte[] mac, ref int len);
#endif

        /// <summary>MAC того, кто сейчас отвечает на адресе; пусто - не в своей сети или не отвечает. Вызывать не из потока окна.</summary>
        public static string MacAt(uint ip)
        {
            Adapter a = Net.Mine().FirstOrDefault(x => x.Mask < 0xFFFFFFFE && x.Contains(ip));
            return a == null ? "" : Arp(ip, a) ?? "";
        }

#if !LINUX      // для Linux - в его проекте
        internal static string Arp(uint ip, Adapter by)
        {
            var mac = new byte[8];
            int len = mac.Length;
            uint d = BitConverter.ToUInt32(Net.ToAddress(ip).GetAddressBytes(), 0);
            uint s = BitConverter.ToUInt32(Net.ToAddress(by.Ip).GetAddressBytes(), 0);
            Pulse.Beat(); if (SendARP(d, s, mac, ref len) != 0 || len != 6) return null;
            Pulse.Beat();
            return mac.Take(6).All(b => b == 0) ? null : BitConverter.ToString(mac, 0, 6);
        }
#endif
    }

    /// <summary>Огоньки в окне: первые восемь найденных устройств - по огоньку, остальные - общая полоска. Считает настоящие запросы к ним и ответы.</summary>
    static class Pulse
    {
        public const int Lanes = 9;      // последняя - полоска
        static readonly int[] count = new int[Lanes]; static readonly Dictionary<uint, int> lanes = new Dictionary<uint, int>(); [ThreadStatic] static int lane;
        /// <summary>Чей огонёк у этого потока, от единицы; 0 - ещё ничей: поиск по пустым адресам огоньков не зажигает.</summary>
        public static int Mine { get { return lane; } set { lane = value; } }
        /// <summary>Новое сканирование сети начинает с погашенных, повторная проверка выбранных прежние не трогает.</summary>
        public static int Start(bool fresh) { lock (lanes) { busy.Clear(); later.Clear(); if (fresh) lanes.Clear(); return ++run; } }
        static int run;
        public static void Seen(uint ip, int by) { lock (lanes) { if (by != run) return; busy.Add(ip); if (!lanes.ContainsKey(ip)) lanes[ip] = Math.Min(lanes.Count + 1, Lanes); } }
        static readonly HashSet<uint> busy = new HashSet<uint>();      // найдены, но ещё не опознаны до конца
        static readonly HashSet<uint> later = new HashSet<uint>();      // до них замер скорости ещё не дошёл: огонёк погашен
        /// <summary>Замер скорости: эти устройства ждут очереди, их огоньки погашены и загораются по одному (Тим 20.12.2026). Остатки остановленного сканирования убирает.</summary>
        public static int Wait(IEnumerable<uint> ips) { lock (lanes) { busy.Clear(); later.Clear(); later.UnionWith(ips); return ++run; } }
        /// <summary>Замер дошёл до этого адреса: мигает только он.</summary>
        public static void Turn(uint ip, int by) { lock (lanes) if (by == run) { later.RemoveWhere(x => x <= ip); busy.Add(ip); } At(ip, by); }
        public static bool Later(uint ip) { lock (lanes) return later.Contains(ip); }
        /// <summary>Весь огонёк ещё ждёт: у точки - её устройство, у полоски - все.</summary>
        public static bool Dark(int i) { lock (lanes) return later.Count > 0 && lanes.Where(x => x.Value == i + 1).All(x => later.Contains(x.Key)); }
        /// <summary>Сканирование закончено: огоньки по порядку адресов, как строки таблицы. Первые восемь строк - точки, остальные - полоски.</summary>
        public static void Order(IEnumerable<uint> ips) { lock (lanes) { lanes.Clear(); foreach (uint ip in ips.Distinct().OrderBy(x => x)) lanes[ip] = Math.Min(lanes.Count + 1, Lanes); } }
        public static bool Waits(uint ip) { lock (lanes) return busy.Contains(ip); }
        /// <summary>Огонёк устройства, от нуля; -1 - нет.</summary>
        public static int Of(uint ip) { int n; lock (lanes) return lanes.TryGetValue(ip, out n) ? n - 1 : -1; }
        public static void Done(uint ip, int by) { lock (lanes) if (by == run) busy.Remove(ip); }
        public static bool Busy(int i) { lock (lanes) return busy.Any(ip => lanes.ContainsKey(ip) && lanes[ip] == i + 1); }
        public static void At(uint ip, int by) { lock (lanes) { lane = 0; if (by == run) lanes.TryGetValue(ip, out lane); } }
        /// <summary>Сколько огоньков горит: по числу найденных, девятая - полоска.</summary>
        public static int Lit { get { lock (lanes) return Math.Min(lanes.Count, Lanes); } }
        public static void Beat() { if (lane > 0) Interlocked.Increment(ref count[lane - 1]); }
        public static int Count(int i) { return Volatile.Read(ref count[i]); }
    }

    /// <summary>Имя устройства: DNS, затем NetBIOS (ПК, NAS), затем mDNS (Apple, принтеры, NAS).</summary>
    public static class Names
    {
        public static string Resolve(uint ip, Func<bool> stop)
        {
            string n = Tidy(FromDns(ip, stop));
            if (n == "" && !stop()) n = Tidy(FromNetBios(ip));
            if (n == "" && !stop()) n = Tidy(FromMdns(ip));
            return n;
        }
        /// <summary>Имя назначает само устройство: без управляющих и невидимых знаков и не длиннее 100.</summary>
        internal static string Tidy(string s, int most = 100)
        {
            s = new string((s ?? "").Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format && c != '\u2028' && c != '\u2029').ToArray()).Trim();
            if (s.Length > most) s = s.Substring(0, char.IsHighSurrogate(s[most - 1]) ? most - 1 : most); return s;
        }
        // Имена NetBIOS записаны в кодировке самой Windows: русской, греческой, турецкой
        static Encoding Oem() { int n = System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage; try { return Encoding.GetEncoding(n < 400 ? 437 : n); } catch (ArgumentException) { return Encoding.ASCII; } catch (NotSupportedException) { return Encoding.ASCII; } }

        internal static string DnsOnly(uint ip, Func<bool> stop) { return Tidy(FromDns(ip, stop)); }
        static string FromDns(uint ip, Func<bool> stop)
        {
            try
            {
                IAsyncResult ar = Dns.BeginGetHostEntry(Net.ToAddress(ip), null, null);
                if (!Scanner.Wait(ar.AsyncWaitHandle, 5000, stop)) return "";
                string n; try { n = Dns.EndGetHostEntry(ar).HostName ?? ""; } finally { ar.AsyncWaitHandle.Close(); }
                return n == Net.ToText(ip) || n == "_gateway" ? "" : n;      // _gateway придумывает сам Linux
            }
            catch (SocketException) { return ""; }
            catch (ArgumentException) { return ""; }
        }

        static byte[] Ask(uint ip, int port, byte[] q)
        {
            for (int i = 0; i < 2; i++)
                try
                {
                    using (var u = new UdpClient(AddressFamily.InterNetwork))
                    {
                        u.Client.ReceiveTimeout = 700;
                        u.Connect(Net.ToAddress(ip), port);
                        Pulse.Beat(); u.Send(q, q.Length);
                        IPEndPoint from = null;
                        byte[] got = u.Receive(ref from); Pulse.Beat(); return got;
                    }
                }
                catch (SocketException) { }
            return null;
        }

        static string FromNetBios(uint ip)
        {
            var q = new byte[50];
            q[0] = 0x4B; q[1] = 0x47; q[5] = 1; q[12] = 0x20; q[13] = (byte)'C'; q[14] = (byte)'K';
            for (int i = 15; i < 45; i++) q[i] = (byte)'A';
            q[47] = 0x21; q[49] = 1;
            byte[] r = Ask(ip, 137, q);
            if (r == null || r.Length < 57) return "";
            for (int i = 0, o = 57; i < r[56] && o + 18 <= r.Length; i++, o += 18)
                if (r[o + 15] == 0 && (r[o + 16] & 0x80) == 0)
                    return Oem().GetString(r, o, 15).Trim(' ', '\0');
            return "";
        }

        static string FromMdns(uint ip)
        {
            var q = new List<byte> { 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            byte[] a = Net.ToAddress(ip).GetAddressBytes();
            foreach (string l in new[] { a[3].ToString(), a[2].ToString(), a[1].ToString(), a[0].ToString(), "in-addr", "arpa" })
            { q.Add((byte)l.Length); q.AddRange(Encoding.ASCII.GetBytes(l)); }
            q.AddRange(new byte[] { 0, 0, 12, 0, 1 });
            byte[] r = Ask(ip, 5353, q.ToArray());
            if (r == null || r.Length < 12) return "";
            try
            {
                int o = 12, qd = r[4] << 8 | r[5], an = r[6] << 8 | r[7];
                for (int i = 0; i < qd; i++) { ReadName(r, ref o); o += 4; }
                for (int i = 0; i < an; i++)
                {
                    ReadName(r, ref o);
                    int type = r[o] << 8 | r[o + 1], len = r[o + 8] << 8 | r[o + 9];
                    o += 10;
                    if (type == 12) { int p = o; return ReadName(r, ref p); }
                    o += len;
                }
            }
            catch (IndexOutOfRangeException) { }   // испорченный ответ из сети
            catch (ArgumentException) { }
            return "";
        }

        internal static string ReadName(byte[] r, ref int o)
        {
            var parts = new List<string>();
            int p = o, jumps = 0; bool jumped = false;
            while (r[p] != 0)
            {
                if ((r[p] & 0xC0) == 0xC0)
                {
                    if (++jumps > 20) throw new IndexOutOfRangeException();
                    int t = (r[p] & 0x3F) << 8 | r[p + 1];
                    if (!jumped) { o = p + 2; jumped = true; }
                    p = t;
                }
                else { parts.Add(Encoding.UTF8.GetString(r, p + 1, r[p])); p += r[p] + 1; }
            }
            if (!jumped) o = p + 1;
            return string.Join(".", parts.ToArray());
        }
    }

    /// <summary>
    /// Телевизоры, плееры, колонки, ресиверы и радио сами сообщают имя, марку и модель (UPnP).
    /// Спрашиваем только в локальной сети; описание читаем только с того же адреса, который ответил.
    /// </summary>
    public static class Upnp
    {
        public class Info { public string Name = "", Says = "", Model = "", Maker = ""; }

        static byte[] Query(string host, string target)
        {
            return Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: " + host + ":1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: " + target + "\r\n\r\n");
        }

        internal static string Location(byte[] bytes, string target)
        {
            if (bytes.Length > 8192) return "";
            string location = "", service = "";
            string[] lines = Encoding.ASCII.GetString(bytes).Split('\n');
            if (target == Igd.Search && !Regex.IsMatch(lines[0], @"^HTTP/1\.[01] 200\b")) return "";
            foreach (string line in lines)
            {
                if (line.Trim() == "") break;
                if (line.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase)) location = line.Substring(9).Trim();
                if (line.StartsWith("ST:", StringComparison.OrdinalIgnoreCase)) service = line.Substring(3).Trim();
            }
            if (target == Igd.Search && service != target && service != "urn:schemas-upnp-org:device:InternetGatewayDevice:2") return "";
            return location;
        }

        internal static List<string> Discover(uint ip, uint local, string target, Func<bool> stop)
        {
            var urls = new List<string>();
            string host = Net.ToText(ip);
            try
            {
                using (var u = new UdpClient(new IPEndPoint(local == 0 ? IPAddress.Any : Net.ToAddress(local), 0)))
                {
                    byte[] one = Query(host, target), all = Query("239.255.255.250", target);
                    if (target == Igd.Search)
                    {
                        u.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, Net.ToAddress(local).GetAddressBytes());
                        u.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
                    }
                    for (int i = 0; i < 2 && !stop(); i++)
                    {
                        Pulse.Beat(); u.Send(one, one.Length, new IPEndPoint(Net.ToAddress(ip), 1900));
                        // Часть техники отвечает только на общий вопрос ко всей сети
                        try { if (local != 0) u.Send(all, all.Length, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900)); } catch (SocketException) { }
                    }
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 1800 && urls.Count < 4 && !stop())
                    {
                        u.Client.ReceiveTimeout = (int)Math.Max(1, Math.Min(200, 1800 - sw.ElapsedMilliseconds));
                        IPEndPoint from = null;
                        byte[] r;
                        try { r = u.Receive(ref from); Pulse.Beat(); }
                        catch (SocketException) { continue; }      // срок общий, он в условии цикла
                        if (from.Address.ToString() != host) continue;
                        string url = Location(r, target);
                        if (url != "" && !urls.Contains(url)) urls.Add(url);
                    }
                }
            }
            catch (SocketException) { }
            return urls;
        }

        public static Info Ask(uint ip, uint local, bool cast, Func<bool> stop)
        {
            string host = Net.ToText(ip);
            var urls = Discover(ip, local, "upnp:rootdevice", stop);
            if (cast) urls.Add("http://" + host + ":8008/ssdp/device-desc.xml");
            foreach (string x in urls) { if (stop()) return null; Info f = Parse(Get(x, host)); if (f != null) return f; }
            return null;
        }

        static WebResponse Sent(HttpWebRequest q) { Pulse.Beat(); return q.GetResponse(); }
        public static string Get(string url, string host)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != "http" || u.Host != host) return "";
            try
            {
                var q = (HttpWebRequest)WebRequest.Create(u);
                q.Timeout = q.ReadWriteTimeout = 2000; q.AllowAutoRedirect = false; q.Proxy = null;
                using (WebResponse a = Sent(q))
                using (Stream s = a.GetResponseStream())
                {
                    Pulse.Beat();
                    var b = new byte[65536]; int n = 0, c;
                    var sw = Stopwatch.StartNew();
                    while (n < b.Length && sw.ElapsedMilliseconds < 3000 && (c = s.Read(b, n, b.Length - n)) > 0) n += c;
                    return Encoding.UTF8.GetString(b, 0, n);
                }
            }
            catch (WebException) { return ""; }
            catch (IOException) { return ""; }
            catch (ProtocolViolationException) { return ""; }
        }

        public static Info Parse(string xml)
        {
            string name = Tag(xml, "friendlyName"), maker = Tag(xml, "manufacturer"), model = Tag(xml, "modelName");
            if (name == "" && model == "") return null;
            string makerSaid = maker;
            // Модели нет - устройство назвало только имя, а в нём бывает имя хозяина. Пишем без скобок: "Название (Марка)" дальше понимается как модель
            string says = model == "" ? name.Replace("(", "").Replace(")", "") : model;
            if (maker != "" && says.IndexOf(maker, StringComparison.OrdinalIgnoreCase) < 0) says += model == "" ? ", " + maker : " (" + maker + ")";
            return new Info { Name = name, Says = says, Model = model, Maker = makerSaid };
        }

        static readonly Regex GenericModel = new Regex(@"^\W*([A-Za-z]+\s+)?(media\s*(renderer|server|player)|renderer|mediarenderer|mediaserver|av\s*renderer|dmr|dms|upnp\b.*|digital media (renderer|server)|windows media player.*|linux.*|generic.*|device|print server)(\s*v?\d+(\.\d+)*)?\W*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // Коды моделей NAS по линейкам: Synology DS920+, RS1221+, DS224j; QNAP TS-464, TVS-h874; TerraMaster F4-424, U8-450; Asustor AS5304T
        internal static readonly Regex NasModel = new Regex(@"^((DS|RS|DVA|FS|SA|HD|UC|DX|RX)\d{2,4}(\+|xs\+?|j|play|slim|II)?|(TS|TVS|TBS|HS)(-h)?-?\d{3,4}((A|AX|C|D|DX|XU|U|T|TE|P|E|X|RP)\d?)?(-\d{1,2}G)?|(F|U|T|D)\d{1,2}-\d{3}( Pro)?|AS\d{4}(T|TE|RD|RS|D)?)$", RegexOptions.CultureInvariant);
        static readonly string[] Nas = { "Synology", "QNAP", "TerraMaster", "Asustor" };
        internal static string NasBrand(string maker) { string b = Base.BrandOf(maker ?? ""); return Nas.Contains(b) ? b : ""; }
        // Линейки, у которых модель видна только в имени устройства (friendlyName), а modelName общий.
        // Берётся только совпавшая часть "линейка + код", всё остальное имя никуда не идёт. В 1.39 марки добавляются строкой.
        internal class Line { public string Word, Code, Brand; public Regex Rx; }
        internal static readonly Line[] Lines = MakeLines(new[] {
            // Imperial (Telestar) DABMAN: сетевые радио серии i - i100, i200, i250, i410 BT, i610
            new[] { "DABMAN", @"i[0-9]{2,3}", "Imperial" },
        });
        static Line[] MakeLines(string[][] rows)
        {
            return rows.Select(x => new Line { Word = x[0], Code = x[1], Brand = x[2], Rx = new Regex(@"^\s*" + Regex.Escape(x[0]) + @"\s+(?<code>" + x[1] + @")(?<bt>\s+BT)?(?![\p{L}\p{N}_-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) }).ToArray();
        }
        static Line LineOf(string name, out Match m)
        {
            m = null;
            foreach (Line l in Lines) { m = l.Rx.Match(name ?? ""); if (m.Success) return l; }
            return null;
        }
        internal static string LineModel(string name, string model)
        {
            if (!Generic(model)) return "";
            Match m; Line l = LineOf(name, out m);
            if (l == null) return "";
            return l.Word + " " + m.Groups["code"].Value.ToLowerInvariant() + (m.Groups["bt"].Success ? " BT" : "");
        }
        internal static string LineBrand(string name) { Match m; Line l = LineOf(name, out m); return l == null ? "" : l.Brand; }
        internal static bool Generic(string model) { return model == "" || GenericModel.IsMatch(model); }
        // Похоже на номер устройства, а не модель: MAC (подряд или с разделителями), UUID, 10+ цифр
        internal static bool IdLike(string v)
        {
            return v != "" && Regex.IsMatch(v, @"[0-9A-Fa-f]{12}|[0-9A-Fa-f]{2}([:-][0-9A-Fa-f]{2}){5}|[0-9A-Fa-f]{4}[.-][0-9A-Fa-f]{4}[.-][0-9A-Fa-f]{4}|[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-|\d{10,}", RegexOptions.CultureInvariant);
        }

        static string Tag(string xml, string tag)
        {
            Match m = Regex.Match(xml, "<" + tag + ">([^<]{1,300})</" + tag + ">", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!m.Success) return "";
            string s = new string(WebUtility.HtmlDecode(m.Groups[1].Value).Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
            return Names.Tidy(s, 60);
        }
    }

    /// <summary>
    /// Bonjour (mDNS): техника сама объявляет, что умеет (AirPlay, Chromecast, Spotify, печать, умный дом), и часто называет модель.
    /// Один общий вопрос на всё сканирование, только в локальной сети.
    /// </summary>
    public static class Mdns
    {
        public class Info { public HashSet<string> Services = new HashSet<string>(); public string Name = "", Model = "", Maker = ""; }

        static readonly string[] Types = { "_services._dns-sd._udp", "_airplay._tcp", "_raop._tcp", "_googlecast._tcp", "_spotify-connect._tcp", "_sonos._tcp", "_androidtvremote2._tcp", "_ipp._tcp", "_ipps._tcp", "_printer._tcp", "_pdl-datastream._tcp", "_hap._tcp", "_matter._tcp", "_device-info._tcp" };

        static byte[] Query(string type)
        {
            var q = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (string l in (type + ".local").Split('.')) { q.Add((byte)l.Length); q.AddRange(Encoding.ASCII.GetBytes(l)); }
            q.AddRange(new byte[] { 0, 0, 12, 0x80, 1 });      // PTR, ответ прямо нам
            return q.ToArray();
        }

        public static Dictionary<uint, Info> Browse(IEnumerable<uint> locals, Func<bool> stop)
        {
            var all = new Dictionary<uint, Info>();
            var to = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);
            foreach (uint local in locals)
                try
                {
                    using (var u = new UdpClient(new IPEndPoint(Net.ToAddress(local), 0)))
                    {
                        var sw = Stopwatch.StartNew();
                        for (int round = 0; round < 3 && !stop(); round++)
                        {
                            foreach (string t in Types) { byte[] q = Query(t); Pulse.Beat(); u.Send(q, q.Length, to); }
                            while (sw.ElapsedMilliseconds < (round + 1) * 1500 && !stop())
                            {
                                u.Client.ReceiveTimeout = (int)Math.Max(1, (round + 1) * 1500 - sw.ElapsedMilliseconds);
                                IPEndPoint from = null;
                                byte[] r;
                                try { r = u.Receive(ref from); Pulse.Beat(); }
                                catch (SocketException ex) { if (ex.SocketErrorCode == SocketError.TimedOut) break; continue; }
                                byte[] a = from.Address.GetAddressBytes(); Array.Reverse(a);
                                uint ip = BitConverter.ToUInt32(a, 0);
                                Info f;
                                if (!all.TryGetValue(ip, out f)) all[ip] = f = new Info();
                                Read(r, f);
                            }
                        }
                    }
                }
                catch (SocketException) { }
            return all;
        }

        static readonly Regex CiscoLine = new Regex(@"^(?:(?:SG|SF|SX|SRW|CBS)\d{3}[A-Z]{0,2}|C1[0-9]00)(?:-(?:\d{1,3}[A-Z]{0,4}|[A-Z]{1,2}|K9)){0,4}$", RegexOptions.CultureInvariant);
        static readonly Regex CiscoOwner = new Regex(@"^[^.]+\._csco-sb\._tcp\.local\.?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Прямой вопрос Bonjour коммутатору Cisco Small Business: только поле model, и только в виде кода Cisco (SG350-10, CBS350-24P-4G).
        /// Серийный номер, MAC, имя и прочие поля TXT не читаются. Ответ - только от спрошенного адреса, с карты сети устройства.</summary>
        public static string CiscoModel(uint ip, uint local, int ms, Func<bool> stop)
        {
            try
            {
                using (var u = local == 0 ? new UdpClient(AddressFamily.InterNetwork) : new UdpClient(new IPEndPoint(Net.ToAddress(local), 0)))
                {
                    var to = new IPEndPoint(Net.ToAddress(ip), 5353); var sw = Stopwatch.StartNew();
                    if (stop()) return "";
                    byte[] q = Query("_csco-sb._tcp"); u.Send(q, q.Length, to); Pulse.Beat();
                    while (sw.ElapsedMilliseconds < ms && !stop())
                    {
                        u.Client.ReceiveTimeout = (int)Math.Max(1, Math.Min(100, ms - sw.ElapsedMilliseconds));      // короткими шагами: отмена срабатывает сразу
                        IPEndPoint from = null; byte[] r;
                        try { r = u.Receive(ref from); } catch (SocketException) { continue; }
                        if (!from.Address.Equals(to.Address)) continue;
                        string v = CiscoTxt(r); if (v != "") return v;
                    }
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            return "";
        }

        internal static string CiscoTxt(byte[] r)
        {
            try
            {
                int o = 12, qd = r[4] << 8 | r[5], n = (r[6] << 8 | r[7]) + (r[8] << 8 | r[9]) + (r[10] << 8 | r[11]);
                for (int i = 0; i < qd; i++) { Names.ReadName(r, ref o); o += 4; }
                for (int i = 0; i < n; i++)
                {
                    string owner = Names.ReadName(r, ref o);
                    int type = r[o] << 8 | r[o + 1], len = r[o + 8] << 8 | r[o + 9];
                    o += 10;
                    if (o + len > r.Length) return "";
                    if (type == 16 && CiscoOwner.IsMatch(owner))
                        for (int p = o, e = o + len; p < e && p + 1 + r[p] <= e; p += r[p] + 1)
                        {
                            string s = Encoding.UTF8.GetString(r, p + 1, r[p]);
                            if (s.StartsWith("model=", StringComparison.OrdinalIgnoreCase) && CiscoLine.IsMatch(s.Substring(6).Trim())) return s.Substring(6).Trim();
                        }
                    o += len;
                }
            }
            catch (IndexOutOfRangeException) { }
            catch (ArgumentException) { }
            return "";
        }

        public static void Read(byte[] r, Info f)
        {
            try
            {
                int o = 12, qd = r[4] << 8 | r[5], n = (r[6] << 8 | r[7]) + (r[8] << 8 | r[9]) + (r[10] << 8 | r[11]);
                for (int i = 0; i < qd; i++) { Names.ReadName(r, ref o); o += 4; }
                for (int i = 0; i < n; i++)
                {
                    string owner = Names.ReadName(r, ref o);
                    int type = r[o] << 8 | r[o + 1], len = r[o + 8] << 8 | r[o + 9];
                    o += 10;
                    if (type == 12) { int p = o; AddService(f, owner.StartsWith("_services.") ? Names.ReadName(r, ref p) : owner); }
                    if (type == 16) Text(r, o, len, owner, f);
                    o += len;
                }
            }
            catch (IndexOutOfRangeException) { }   // испорченный ответ из сети
            catch (ArgumentException) { }
        }

        static void AddService(Info f, string s)
        {
            if (f.Services.Count < 60 && s.StartsWith("_") && s.IndexOf('.') > 0) f.Services.Add(s.Substring(0, s.IndexOf('.')).ToLowerInvariant());
        }

        static void Text(byte[] r, int o, int len, string owner, Info f)
        {
            bool air = owner.Contains("._airplay."), cast = owner.Contains("._googlecast."), ipp = owner.Contains("._ipp"), info = owner.Contains("._device-info."), hap = owner.Contains("._hap.");
            if (!air && !cast && !ipp && !info && !hap)
            {
                int at = owner.IndexOf("._", StringComparison.Ordinal);
                if (at <= 0) return;
                string service = owner.Substring(at + 1).Split('.')[0].ToLowerInvariant();
                if (Kind.ApplianceService(new[] { service }) == "") return;
                AddService(f, owner.Substring(at + 1));
                if (f.Name == "") f.Name = Clean(owner.Substring(0, at));
                return;
            }
            if ((air || ipp) && f.Name == "") f.Name = Clean(owner.Substring(0, owner.IndexOf("._")));
            for (int e = o + len; o < e; o += r[o] + 1)
            {
                string s = Encoding.UTF8.GetString(r, o + 1, r[o]);
                int q = s.IndexOf('=');
                if (q < 1) continue;
                string key = s.Substring(0, q).ToLowerInvariant(), v = Clean(s.Substring(q + 1));
                if (v == "") continue;
                // NAS подписываются как "Xserve", чтобы Mac нарисовал им значок сервера: это не модель
                if (air && key == "model" || cast && key == "md" || ipp && key == "ty" || hap && key == "md" && f.Model == "" || info && key == "model" && f.Model == "" && !v.StartsWith("Xserve") && !v.StartsWith("RackMac")) f.Model = v;
                else if (air && (key == "manufacturer" || key == "integrator" && f.Maker == "")) f.Maker = v;
                else if (cast && key == "fn") f.Name = v;
            }
        }

        static string Clean(string s)
        {
            return Names.Tidy(new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()), 60);
        }
    }

    public class ShareResult
    {
        public List<string> Shares = new List<string>(); public HashSet<string> Locked = new HashSet<string>(), Unsure = new HashSet<string>(); public string Note = "";
        public bool Half { get { return Unsure.Count > 0; } }      // не про все папки успели узнать, открываются ли они

        const int Few = 8; static readonly SemaphoreSlim few = new SemaphoreSlim(Few);      // сразу не больше восьми устройств
        /// <summary>Прочитать по очереди. need - нужен ли ещё ответ этого устройства: спрашиваем перед самым обращением, за это время компьютер мог перейти в другую сеть.
        /// done получает номер устройства и ответ (null - не спрашивали). Обе вызываются не из потока окна.</summary>
        public static void AskAll(List<Device> l, Func<int, bool> need, Action<int, ShareResult> done)
        {
            uint[] ip = l.Select(d => d.Ip).ToArray(); string[] mac = l.Select(d => d.Mac).ToArray(); int next = -1;
            for (int i = 0; i < Math.Min(Few, ip.Length); i++)
                new Thread(() => { int n; while ((n = Interlocked.Increment(ref next)) < ip.Length) { int i1 = n; done(i1, Ask(ip[i1], mac[i1], () => need(i1))); } }) { IsBackground = true, Name = "shares" }.Start();
        }
        /// <summary>Адрес из домашней или офисной сети. В интернет с учётной записью не ходим.</summary>
        public static bool Near(uint ip) { return SwitchKey.Near(ip) || ip >> 16 == 0xA9FE || Net.Adapters().Any(a => a.Contains(ip)); }
        /// <summary>Почему к этому устройству нельзя обращаться; null - можно. Учётную запись предъявляем только в местной сети и только тому самому: за это время адрес мог перейти к другому. Вызывать не из потока окна.</summary>
        public static string Bad(uint ip, string mac)
        {
            if (!Near(ip)) return "(адрес не из местной сети)"; 
            return mac != "" && Net.Adapters().All(a => a.Ip != ip) && Scanner.MacAt(ip) != mac ? "(не ответило)" : null;      // MAC был виден, а теперь нет: мы уже в другой сети
        }
        /// <summary>Прочитать список папок.</summary>
        static ShareResult Ask(uint ip, string mac, Func<bool> need)
        {
            if (!few.Wait(60000)) return new ShareResult { Note = "(не ответило)" };
            bool gave = false;
            try
            {
                if (!need()) return null;
                string bad = Bad(ip, mac); if (bad != null) return new ShareResult { Note = bad };
                if (!need()) return null;
                gave = true; return Smb.Read(ip, need, () => few.Release());      // место освобождает само чтение, когда действительно закончится
            }
            catch (Exception ex) { return new ShareResult { Note = "(" + ex.Message + ")" }; }
            finally { if (!gave) few.Release(); }
        }
    }

#if !LINUX
    /// <summary>
    /// Список общих папок. Windows входит на устройство с текущей учёткой и отдаёт ему ответ для проверки пароля (NTLM),
    /// поэтому при сканировании это не вызывается никогда: только по кнопке и только для выбранных устройств.
    /// </summary>
    public static class Smb
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ShareInfo1 { public string Name; public uint Type; public string Remark; }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetShareEnum(string server, int level, out IntPtr buf, int prefMax, out int read, out int total, ref int resume);
        [DllImport("netapi32.dll")]
        static extern int NetApiBufferFree(IntPtr buf);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public uint Attr; public long Created, Accessed, Written; public uint SizeHigh, SizeLow, R0, R1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFile(string path, out FindData data);
        [DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr h);

        static bool IsDenied(int code) { return code == 5 || code == 65 || code == 86 || code == 1219 || code == 1272 || code == 1326 || code == 1327 || code == 1331 || code == 1909; }

        // Папка закрыта, если её содержимое нельзя посмотреть с текущей учёткой. Папки проверяются по одной:
        // при отказе в самом входе остальные не пробуем, иначе NAS заблокирует этот компьютер за подбор пароля
        static void FindLocked(string ip, List<string> shares, Func<bool> need, HashSet<string> locked, HashSet<string> sure)
        {
            for (int i = 0; i < shares.Count; i++)
            {
                if (!need()) return;      // остановили, сеть сменилась или ответа уже не ждут: к следующей папке не обращаемся
                FindData fd;
                IntPtr h = FindFirstFile(@"\\" + ip + @"\" + shares[i] + @"\*", out fd);
                int code = h == new IntPtr(-1) ? Marshal.GetLastWin32Error() : 0;
                if (code == 0) { FindClose(h); lock (locked) sure.Add(shares[i]); continue; }
                if (!IsDenied(code)) continue;
                lock (locked) locked.Add(shares[i]);
                if (code != 5 && code != 65) return;      // остальные останутся непроверенными
            }
        }

        /// <summary>over - обращение к устройству закончилось: оно может идти и после того, как мы перестали ждать.</summary>
        public static ShareResult Read(uint ip, Func<bool> need, Action over)
        {
            var r = new ShareResult();
            List<string> found = null; int code = -1; HashSet<string> locked = new HashSet<string>(), sure = new HashSet<string>(); bool left = false; int users = 2;
            ManualResetEvent got = null; Thread t;
            Action bye = () => { if (Interlocked.Decrement(ref users) == 0) got.Dispose(); };      // закрывает тот из двух потоков, который закончил последним
            // Вызов Windows нельзя прервать, поэтому ждём его в отдельном потоке не дольше 8 с
            try
            {
                got = new ManualResetEvent(false);
            t = new Thread(() =>
            {
                try
                {
                    List<string> l; int c = Enum(Net.ToText(ip), out l); found = l; code = c; got.Set();
                    if (c == 0) FindLocked(Net.ToText(ip), l.ToList(), () => !Volatile.Read(ref left) && need(), locked, sure);
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                finally { got.Set(); bye(); over(); }
            }) { IsBackground = true, Name = "smb" };
                t.Start();
            }
            catch (Exception) { if (got != null) got.Dispose(); over(); throw; }      // поток не начался: место в очереди освобождаем сами
            bool heard = got.WaitOne(8000); bye(); if (!heard) { Volatile.Write(ref left, true); r.Note = "(не ответило)"; return r; }
            if (code == 0)
            {
                r.Shares = found; r.Note = found.Count == 0 ? "(нет)" : "";
                t.Join(8000); Volatile.Write(ref left, true); lock (locked) { r.Locked = new HashSet<string>(locked); r.Unsure = new HashSet<string>(found.Where(s => !locked.Contains(s) && !sure.Contains(s))); }
            }
            else r.Note = IsDenied(code) ? "(нужен вход)" : "(ошибка " + code + ")";
            return r;
        }

        static int Enum(string ip, out List<string> list)
        {
            list = new List<string>();
            IntPtr buf = IntPtr.Zero; int read, total, resume = 0;
            try
            {
                int rc = NetShareEnum(@"\\" + ip, 1, out buf, -1, out read, out total, ref resume); if (rc != 0) return rc;
                int size = Marshal.SizeOf(typeof(ShareInfo1));
                for (int i = 0; i < read; i++)
                {
                    var s = (ShareInfo1)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + (long)i * size), typeof(ShareInfo1));
                    if ((s.Type & 0xFFFF) == 0 && (s.Type & 0x80000000) == 0 && !s.Name.EndsWith("$")) list.Add(s.Name);
                }
            }
            finally { if (buf != IntPtr.Zero) NetApiBufferFree(buf); }
            list.Sort(StringComparer.CurrentCultureIgnoreCase);
            return 0;
        }
    }
#endif
}
