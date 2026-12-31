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
    /// <summary>1.39 этап A0: шов для обращений к сети из Scanner.Detail. В программе - прямой вызов; тесты подменяют его
    /// записью (ответы настоящей сети) и повтором (эталон: тот же вход - тот же результат, без сети).</summary>
    internal class ScanIo
    {
        internal static readonly ScanIo Live = new ScanIo();
        internal virtual T Call<T>(string what, uint ip, string args, Func<T> live) { return live(); }
    }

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
        public bool WsdPc;      // 1.39: ответ WS-Discovery с типом pub:Computer (только на время скана, как AppleHint)
        public string Says = "";
        public string SaysModel = "";      // модель отдельным полем, как её объявило устройство; имя сюда не попадает
        public string SaysAlso = "";      // 1.39 A3: спор - все разные точные модели через " / "; тогда Says, SaysModel и SaysFrom пусты
        internal string SaysBrand = "";      // марка выбранного сведения - для порядка вариантов спора
        public string SaysFrom = "";      // 1.39 этап A2: id способа, давшего модель (Methods); "" - модели нет или откуда - неизвестно
        internal readonly List<Evidence> Seen = new List<Evidence>();      // сведения по порядку прихода
        internal readonly List<string> Ids = new List<string>(); internal bool IdsFull;      // серийники всех ответов устройства за этот опрос - только в памяти, для шлюза (Джон 207, 208)
        internal bool SeenFull;      // строк сведений больше, чем храним для показа
        internal readonly Evidence.Models Models = new Evidence.Models();      // точные модели всех источников - для спора (A3)
        internal bool SeenClash { get { return Models.Clash; } }
        internal readonly List<Evidence> TableSeen = new List<Evidence>();      // 1.39 A4: сведения по строкам таблицы - отдельно, свой предел; в выбор не входят
        internal bool TableFull;
        internal Mdns.Info Bonjour; internal readonly List<Upnp.Info> Upnps = new List<Upnp.Info>(); internal bool Settled;      // для Settle (таблица и спор после сети)
        public bool TableExact;      // A4: таблица назвала точную модель (любую, и за пределом показа) - свой опрос не перекрывается чужими сведениями
        public string SaysTable = "";      // для показа: "что сказало [id]; ..."
        /// <summary>1.39 (Джон 232 Р1): точные модели строк таблицы этого опроса после фильтров: {id, модель}. Только для кода способа в отправке.</summary>
        public List<string[]> TableModels { get { return TableFull ? new List<string[]>() : TableSeen.Where(e => e.Model != "").Select(e => new[] { e.Id, e.Model }).ToList(); } }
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
        /// <summary>1.39 этап C: "Проверить ещё раз" молчащих - подробности всеми способами, как в глубокой проверке.</summary>
        public bool Deep;
        readonly ManualResetEvent bonjourDone = new ManualResetEvent(false);
        Dictionary<uint, string> wsdSeen = new Dictionary<uint, string>();      // 1.39: ответы на общий Probe WS-Discovery (Windows отвечает только на него)
        readonly ManualResetEvent wsdDone = new ManualResetEvent(false);
        bool wsdStarted;
        void WsdBrowse(List<uint> local) { wsdStarted = true; new Thread(() => { try { if (set.ResolveNames && local.Count > 0) wsdSeen = Printers.WsdMulticast(local, () => stop); } catch (Exception ex) { Debug.WriteLine(ex); } wsdDone.Set(); }) { IsBackground = true, Name = "wsd" }.Start(); }
        string WsdKnown(uint ip, int wait) { if (!wsdDone.WaitOne(0)) Wait(wsdDone, wait, () => stop); string x; lock (wsdSeen) return wsdDone.WaitOne(0) && wsdSeen.TryGetValue(ip, out x) ? x : null; }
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
        internal ScanIo io = ScanIo.Live;      // 1.39 этап A0: все обращения Detail к сети идут через него - запись и повтор для эталона
        /// <summary>Только для тестов: подробности по записанным ответам (bonjour - что сказал Bonjour, как после Browse).</summary>
        /// <summary>1.39 этап A2: сведение добавлено - строка, модель и источник заново выбираются по всем сведениям (Evidence.Pick).</summary>
        static void Heard(HostResult r, Evidence e)
        {
            r.Seen.Add(e); if (e.Id == "cisco-sb-model" || e.Id == "upnp-line" || e.Id == "ipp-model" || e.Id == "escl-model" || e.Id == "wsd-model") r.Models.Put("pick|" + e.Id, e.Model, e.Brand);      // Bonjour, UPnP и NAS - уже среди сведений своего источника; прямой вопрос Cisco и код линейки - свои
            Evidence.Choice c = Evidence.Pick(r.Seen);
            r.Says = c.Says; r.SaysModel = c.Model; r.SaysFrom = c.Model == "" ? "" : c.From; r.SaysBrand = c.Model == "" ? "" : c.Brand;
        }
        /// <summary>Сведения как пришли - не больше MaxSeen на устройство всего; сверх - флаг, и флаг спора, если среди них новая точная модель.</summary>
        static void AddRaw(HostResult r, IEnumerable<Evidence> raw)
        {
            foreach (Evidence e in raw)
            {
                r.Models.Put(e.Key == "" ? e.Id + "|" + e.Instance : e.Key, e.Model, e.Brand);
                if (r.Seen.Count(x => x.Rule == Evidence.Raw) < MaxSeen) r.Seen.Add(e); else r.SeenFull = true;
            }
        }
        internal const int MaxSeen = 40;
        /// <summary>Прежняя модель карточки, которую этот опрос опроверг (в ней серийник из его ответов), снимается до объединения (Джон 208 E44).</summary>
        internal static void Refute(Device d, HostResult r)
        {
            if (!r.Detailed) return;
            Func<string, string> bare = x => Regex.Replace(x.Trim(), @"\s*\([^()]*\)$", "");      // "X12 (Canon)" - марку показа не сравниваем (Джон 209 E54)
            if (Refused(r, d.OwnModel) || d.SaysAlso.Split(new[] { " / " }, StringSplitOptions.None).Any(x => x.Trim() != "" && Refused(r, bare(x)))) d.SetSays("", "", "", "", d.SaysAt);
        }
        /// <summary>Общий шлюз (Джон 207, координатор 23.12): модель, в которой есть серийник из любого ответа этого устройства (другая запись, другое
        /// описание, другой способ), не идёт ни в выбор, ни в спор, ни в подсказку. Сведение целиком убирается: серийник не показываем. Серийники - только в памяти.</summary>
        internal static bool Refused(HostResult r, string v)
        {
            return !string.IsNullOrEmpty(v) && (r.IdsFull || Printers.SerialWord.IsMatch(v) || Printers.Mine(v, new string[0], r.Ids));      // явная пометка S/N - тоже (Джон 208 E47)
        }
        static string Bare(string v) { return new string((v ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant(); }
        internal static bool BrandIsId(HostResult r, string b) { Func<string, bool> eq = v => { string n = Bare(v); return n != "" && !Printers.IsPlaceholder(n) && r.Ids.Any(x => Bare(x) == n); };      // заглушки ("0000", "N/A") марку не снимают (Джон 219 п.2)
 return eq(b) || eq(Base.BrandOf(b)); }      // и полное название, чья краткая марка равна номеру (Джон 217 п.4)
        internal static void Gate(HostResult r)
        {
            Func<string, bool> bad = v => Refused(r, v);
            r.Models.Drop(bad); r.Models.DropBrand(b => BrandIsId(r, b));
            int gone = r.Seen.RemoveAll(e => bad(e.Model));      // проверяется сама модель, а не подпись "модель (марка)" (Джон 208)
            for (int i = 0; i < r.Seen.Count; i++)      // марка, равная номеру целиком (без регистра и разделителей), снимается, модель остаётся (Джон 215, координатор 23.12)
            {
                Evidence e = r.Seen[i]; if (!BrandIsId(r, e.Brand)) continue;
                string says = e.Says.Replace(" (" + e.Brand + ")", ""); if (Bare(says).Contains(Bare(e.Brand))) says = e.Model;
                r.Seen[i] = new Evidence(e.Id, e.Rule, says, e.Model, e.Name, e.Field, e.Instance, "", e.Key); gone++;
            }
            if (gone == 0) return;
            Evidence.Choice c = Evidence.Pick(r.Seen);
            r.Says = c.Says; r.SaysModel = c.Model; r.SaysFrom = c.Model == "" ? "" : c.From; r.SaysBrand = c.Model == "" ? "" : c.Brand;
        }
        internal void DetailReplay(HostResult r, Dictionary<uint, Mdns.Info> said, bool deep)
        {
            bonjour = said ?? new Dictionary<uint, Mdns.Info>(); browsed = said != null; bonjourDone.Set(); wsdDone.Set();
            Detail(r, deep);
        }
        public Scanner(Settings s) : this(s, Net.Mine(), PingOnce, null) { Table = Methods.TableOfScan(); }      // 1.39 A4 включён (координатор 23.12, Джон 214): строки принятой базы на всё сканирование
        /// <summary>1.39 A4: строки таблицы сообщества на всё это сканирование (без встроенных). Пусто - только встроенные (так и в проверках, если не задано).</summary>
        internal IList<Method> Table = new List<Method>();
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
                        WsdBrowse(local);
                        bonjour = Mdns.Browse(local, () => stop, new HashSet<string>(Table.Where(t => t.Family == "mdns-txt").Select(t => t.Service)));
                        browsed = local.Count != 0;
                    }
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                if (!wsdStarted) wsdDone.Set();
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
                        Pulse.At(r.Ip, pulse); try { Detail(r, Deep); } catch (Exception ex) { Debug.WriteLine(ex); }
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
                string mac = Arp(ip, a, () => stop, true);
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
                WsdBrowse(local);
                bonjour = Mdns.Browse(local, () => stop, new HashSet<string>(Table.Where(t => t.Family == "mdns-txt").Select(t => t.Service)));
                browsed = local.Count != 0;
            }
            catch (SocketException) { }
            if (!wsdStarted) wsdDone.Set();
            bonjourDone.Set();
            HostResult r = Probe(ip);
            if (r != null) Detail(r, true);
            return r != null && r.Detailed ? r : null;
        }

        internal const int MaxFromTable = Methods.MaxFromTable;
        /// <summary>1.39 A4: строки таблицы по уже полученным ответам (TXT Bonjour и поля описаний UPnP). Новых запросов нет.
        /// Сведения - отдельный список (до 20), в выбор модели не входят и в окно ответа не подставляются; точная модель участвует в споре.
        /// Источник - экземпляр службы (описание) и поле, а не строка таблицы: две строки про одно поле - один источник.</summary>
        void Tabled(HostResult r, Mdns.Info m, List<Upnp.Info> ups)
        {
            if (Table.Count == 0) return;
            var txtRows = Table.Where(t => t.Family == "mdns-txt").ToList(); var xml = Table.Where(t => t.Family == "upnp-xml").ToList();
            if (m != null && txtRows.Count > 0)
            {
                if (m.TxtFull && txtRows.Any(t => t.Level == "model" && (m.TxtDropped.Contains(t.Service) || m.TxtDropped.Contains("*")))) r.Models.Over = true;      // не поместился экземпляр нужной службы: в нём могла быть модель
                var bySvc = txtRows.GroupBy(t => t.Service).ToDictionary(g => g.Key, g => g.ToList());
                foreach (Mdns.Txt x in m.Txts)
                {
                    List<Method> rows; if (!bySvc.TryGetValue(x.Svc, out rows)) continue;
                    foreach (Method t in rows)
                    {
                        string v; if (x.Kv.TryGetValue(t.Key, out v)) Table1(r, t, v, BrandOf(t, x.Kv), x.Inst, "txt|" + x.Full + "|" + t.Key.ToLowerInvariant(), LabelNames(x));
                    }
                }
            }
            if (xml.Any(t => t.Level == "model") && ups.Any(u => u.DocsMore)) r.Models.Over = true;      // описаний больше, чем читаем: в пропущенном могла быть модель
            if (xml.Count > 0)
                for (int u = 0; u < ups.Count; u++)
                    for (int i = 0; i < ups[u].Docs.Count; i++)
                        foreach (Method t in xml)
                        {
                            string v; if (ups[u].Docs[i].TryGetValue(t.Key, out v)) Table1(r, t, v, BrandOf(t, ups[u].Docs[i]), "описание " + (i + 1), "xml|" + u + "." + i + "|" + t.Key.ToLowerInvariant(), new string[0]);
                        }
            r.SaysTable = string.Join("; ", r.TableSeen.Select(e => e.Says + " [" + e.Id + "]").ToArray());
        }
        /// <summary>Марка: постоянная из строки или из поля - только известная марка (не имя, не номер).</summary>
        static string BrandOf(Method t, Dictionary<string, string> kv) { string b; return t.Brand != "" ? Base.BrandOf(t.Brand) != "" ? Base.BrandOf(t.Brand) : t.Brand : kv.TryGetValue(t.BrandKey, out b) ? Base.BrandOf(b) : ""; }
        // Значение строки таблицы уровня model/family: код модели - буквы и цифры (оба), без MAC и длинных шестнадцатеричных номеров
        static readonly Regex TableValue = new Regex(@"^(?=.*\p{L})(?=.*\d)[\p{L}\d][\p{L}\d +._/,()-]{1,39}\z", RegexOptions.CultureInvariant),
            MacLike = new Regex(@"[0-9A-Fa-f]{12}", RegexOptions.CultureInvariant);      // проверяется после удаления любых разделителей
        /// <summary>Имена, с которыми нельзя путать модель: имя экземпляра целиком (с точками) и его первая часть; для UPnP - friendlyName описаний.</summary>
        /// <summary>Метка экземпляра как пришла (с точками и "._") и её первая часть: служба отрезается по известной службе записи (Джон 196 E17, 203 E20).</summary>
        static IEnumerable<string> LabelNames(Mdns.Txt x)
        {
            string label = x.Full.Length > x.Svc.Length + 1 ? x.Full.Substring(0, x.Full.Length - x.Svc.Length - 1) : x.Full;
            return new[] { label, label.Split('.')[0] }.Concat(NamesOf(x.Inst));
        }
        static IEnumerable<string> NamesOf(string inst)
        {
            if (string.IsNullOrEmpty(inst)) yield break;
            int k = inst.IndexOf("._", StringComparison.Ordinal); string whole = k > 0 ? inst.Substring(0, k) : inst; yield return whole; yield return whole.Split('.')[0];
        }
        static void Table1(HostResult r, Method t, string v, string brand, string inst, string key, IEnumerable<string> names = null)
        {
            v = (v ?? "").Trim(); if (v.Length > 2 && v[0] == '(' && v[v.Length - 1] == ')') v = v.Substring(1, v.Length - 2).Trim();      // product=(MF645C) у IPP (Джон 194 E2)
            if (t.Level != "kind" && (Printers.Code(v, names ?? NamesOf(inst), null) == "" || Upnp.IdLike(v))) return;      // общий фильтр с B1      // имена, пароли, номера и MAC не берём
            key += "|" + brand;      // два правила одного поля с разными марками - разные источники: их несогласие видно как спор
            if (t.Level == "model") r.Models.Put(key, v, brand);      // спор - по всем точным моделям (Put сам отбрасывает общие), без потерь на пределе показа
            if (r.TableFull) return;
            if (t.Level == "model" && !Evidence.Exact(v)) return;      // общие моделью не считаем
            if (r.TableSeen.Count >= MaxFromTable) { if (!r.TableSeen.Any(e => e.Key == key && e.Id == t.Id)) r.TableFull = true; return; }
            if (r.TableSeen.Any(e => e.Key == key && e.Id == t.Id)) return;
            string says = t.Level == "kind" ? t.Kind : v;      // вид - только из строки таблицы, значение поля не показываем
            if (says == "") return;
            if (brand != "" && says.IndexOf(brand, StringComparison.OrdinalIgnoreCase) < 0) says += " (" + brand + ")";
            r.TableSeen.Add(new Evidence(t.Id, Evidence.Raw, says, t.Level == "model" ? v : "", "", t.Key, inst, brand, key));
        }

        /// <summary>Подробности об устройстве. Таблица и спор - после всех сетевых шагов и при остановке тоже (Джон 189): на решения о запросах не влияют,
        /// а спорная модель не остаётся в результате, даже если скан прерван.</summary>
        void Detail(HostResult r, bool deep = false)
        {
            try { Steps(r, deep); }
            finally { Settle(r); }
        }
        void Settle(HostResult r)
        {
            if (r.Settled) return; r.Settled = true;
            Gate(r);      // и при раннем выходе из Steps (остановка): номера уже собраны (Джон 216 п.3)
            Tabled(r, r.Bonjour, r.Upnps);
            r.Models.DropBrand(b => BrandIsId(r, b));      // марка, равная номеру, - и у строк таблицы (Джон 216 п.4)
            for (int i = 0; i < r.TableSeen.Count; i++)
            {
                Evidence e = r.TableSeen[i]; if (!BrandIsId(r, e.Brand)) continue;
                string says = e.Says.Replace(" (" + e.Brand + ")", ""); if (Bare(says).Contains(Bare(e.Brand))) says = e.Model;
                r.TableSeen[i] = new Evidence(e.Id, e.Rule, says, e.Model, e.Name, e.Field, e.Instance, "", e.Key);
                r.SaysTable = string.Join("; ", r.TableSeen.Select(x => x.Says + " [" + x.Id + "]").ToArray());
            }
            r.Models.Drop(v => Refused(r, v)); if (r.TableSeen.RemoveAll(e => Refused(r, e.Model) || Refused(r, e.Says)) > 0) r.SaysTable = string.Join("; ", r.TableSeen.Select(e => e.Says + " [" + e.Id + "]").ToArray());      // строки таблицы - тоже через шлюз (Джон 208 E48)
            r.TableExact = r.Models.Has(k => k.StartsWith("txt|", StringComparison.Ordinal) || k.StartsWith("xml|", StringComparison.Ordinal));      // после общего фильтра (Джон 212)
            r.SaysAlso = Evidence.Others(r.Models, r.SaysModel, r.SaysFrom, r.SaysBrand);
            // 1.39 A3 (Джон 188): спорное устройство остаётся без модели и без строки "само называет себя" - тогда ни окно ответа, ни своя база,
            // ни общая папка, ни угадывание марки спорного не видят. Варианты - только в SaysAlso, для показа
            if (r.SaysAlso != "") { r.Says = r.SaysModel = r.SaysFrom = ""; }
        }
        void Steps(HostResult r, bool deep)
        {
            io.Call("start", r.Ip, deep ? "deep" : "", () => true);      // для записи эталона: с каким режимом пришли
            for (int i = 0; i < 2 && !stop; i++)     // первый ответ бывает медленным (сон), берём лучший
            {
                long ms = io.Call("ping", r.Ip, set.PingTimeout.ToString(), () => PingOnce(r.Ip, set.PingTimeout));
                if (ms >= 0 && (r.Ping < 0 || ms < r.Ping)) r.Ping = ms;
            }
            if (stop) return;
            r.Lag = io.Call("lags", r.Ip, "", () => Lags(r));
            if (r.Lag.Length > 0) r.Ping = Math.Min(r.Ping, (long)r.Lag[0]);
            if (stop) return;
            // Имя узнаём, пока идут порты: на молчащее устройство уходит до восьми секунд. Точные времена отклика уже сняты, мешать нечему
            string name = null; int lane = Pulse.Mine; Thread who = null;
            if (set.ResolveNames) { who = new Thread(() => { Pulse.Mine = lane; try { name = io.Call("name", r.Ip, "", () => Names.Resolve(r.Ip, () => stop)); } catch (Exception ex) { Debug.WriteLine(ex); } }) { IsBackground = true, Name = "name" }; who.Start(); }
            r.Ports = io.Call("ports", r.Ip, "main:" + string.Join(",", ports), () => ScanPorts(r.Ip, ports, 12));
            if (who != null) { while (!who.Join(50)) if (stop) return; if (!string.IsNullOrEmpty(name)) r.HostName = name; }
            Wait(bonjourDone, 8000, () => stop); if (stop) return;
            r.Browsed = browsed;
            Mdns.Info m;
            if (bonjour.TryGetValue(r.Ip, out m)) { r.Services = m.Services; r.Ids.AddRange(m.Serials); r.IdsFull |= m.SerialsFull; }      // номера Bonjour - сразу: Gate бывает и при раннем выходе
            r.Bonjour = m;
            // Ждём уже запущенные DNS и Bonjour до дополнительных подключений.
            bool gentle = Kind.Gentle(r.Mac, name + (m == null ? "" : " " + m.Name + " " + m.Model), r.Services);
            if (!gentle && Kind.IsRandom(r.Mac) && !r.Ports.Contains(62078)) r.AppleHint = io.Call("open", r.Ip, "49152", () => PortOpen(r.Ip, 49152));
            if (stop) return;
            var ups = r.Upnps;      // прочитанные описания UPnP - для строк таблицы
            bool extra = !gentle && !Kind.IsPayment(r.Mac) && !r.AppleHint && !r.Ports.Contains(62078) && !r.Ports.Contains(445) && !r.Ports.Contains(3389);
            if (extra) r.TvPorts = io.Call("ports", r.Ip, "tv:" + string.Join(",", Kind.TvPortList), () => ScanPorts(r.Ip, Kind.TvPortList, 14));
            if (stop) return;
            if (set.ResolveNames && extra)
            {
                Adapter a = adapters.FirstOrDefault(x => x.Contains(r.Ip));
                Upnp.Info f = io.Call("upnp", r.Ip, (r.TvPorts.Contains(8009) ? "cast" : "") + "@" + Net.ToText(a == null ? 0 : a.Ip), () => Upnp.Ask(r.Ip, a == null ? 0 : a.Ip, r.TvPorts.Contains(8009), () => stop));
                if (f != null) { r.Ids.AddRange(f.Serials); r.IdsFull |= f.SerialsFull; if (f.Empty) f = null; }      // серийники всех прочитанных описаний (Джон 208 E42)
                if (f != null) ups.Add(f);
                if (f != null) { if (string.IsNullOrEmpty(name)) r.HostName = f.Name; AddRaw(r, f.Raw); Heard(r, new Evidence(f.Model != "" ? "upnp-model" : "upnp-name", Evidence.Set, f.Says, f.Model, f.Name, f.Model != "" ? "modelName" : "friendlyName", "описание", f.Maker)); }
                // 1.38: общая модель (iRadio Renderer), а в имени устройства - код линейки изготовителя: берём только "линейка + код" из таблицы Upnp.Lines
                string line = f == null ? "" : Upnp.LineModel(f.Name, f.Model);
                if (line != "") Heard(r, new Evidence("upnp-line", Evidence.Over, line + " (" + Upnp.LineBrand(f.Name) + ")", line, f.Name, "friendlyName", "описание", Upnp.LineBrand(f.Name)));
            }
            if (stop) return;
            // Ни одного порта: похоже на спящий телефон. За эти секунды он мог проснуться, спрашиваем ещё раз
            if (!gentle && r.Ports.Count == 0 && r.TvPorts.Count == 0)
            {
                r.Ports = io.Call("ports", r.Ip, "main:" + string.Join(",", ports), () => ScanPorts(r.Ip, ports, 12)); if (stop) return;
                if (!r.AppleHint && Kind.IsRandom(r.Mac) && !r.Ports.Contains(62078)) r.AppleHint = io.Call("open", r.Ip, "49152", () => PortOpen(r.Ip, 49152));
                if (set.ResolveNames && string.IsNullOrEmpty(r.HostName) && (r.Ports.Count > 0 || r.AppleHint)) r.HostName = io.Call("name", r.Ip, "again", () => Names.Resolve(r.Ip, () => stop));
                if (stop) return;
            }
            if (m != null)
            {
                AddRaw(r, m.Raw); r.SeenFull |= m.RawFull; r.Models.Add(m.Models);      // сведения - всегда, и при пустой выбранной модели
                if (m.Model != "") Heard(r, new Evidence(m.ModelFrom, Evidence.Bonjour, m.Model + (m.Maker == "" || m.Model.IndexOf(m.Maker, StringComparison.OrdinalIgnoreCase) >= 0 ? "" : " (" + m.Maker + ")"), m.Model, m.Name, "", "", m.Maker));      // имя уже есть: модель Bonjour - только похожая на код (Evidence.Pick)
                if (string.IsNullOrEmpty(r.HostName)) r.HostName = m.Name != "" ? m.Name : m.Host;      // NAS без ответа на вопрос об имени: "LABNAS" из объявления общих папок (30.12.2026)
                // Объявленная служба - такой же признак, как её открытый порт
                foreach (KeyValuePair<string, int> x in Case.SamePort) if (m.Services.Contains(x.Key) && !r.TvPorts.Contains(x.Value)) r.TvPorts.Add(x.Value);
            }
            // 1.38: два узких добавления - только если устройство больше ничего о себе не сказало, признаки техники и прежние вопросы не меняются
            if (set.ResolveNames && r.SaysModel == "" && !gentle && !Kind.IsPayment(r.Mac))      // 1.39: как и выше - только имя без модели способы Cisco и NAS не отменяет
            {
                Adapter via = adapters.FirstOrDefault(x => x.Contains(r.Ip));
                // Коммутаторы Cisco Small Business на общий вопрос Bonjour молчат, а на прямой называют модель (SG350-10)
                string cisco = Oui.Find(r.Mac).IndexOf("Cisco", StringComparison.OrdinalIgnoreCase) >= 0 ? io.Call("cisco", r.Ip, "@" + Net.ToText(via == null ? 0 : via.Ip), () => Mdns.CiscoModel(r.Ip, via == null ? 0 : via.Ip, 1500, () => stop)) : "";
                if (cisco != "") Heard(r, new Evidence("cisco-sb-model", Evidence.IfNone, cisco + " (Cisco)", cisco, "", "model", "_csco-sb._tcp (прямой вопрос)", "Cisco"));
                // NAS с 445 проба по UPnP не спрашивала. Берём только NAS известных марок и только код модели (DS920+, TS-464):
                // имя, общее описание ("Virtual Printer" у ПК) и номера не берутся, марку пишем свою, а не присланную строку
                else if (!extra && !r.AppleHint && !r.Ports.Contains(62078) && r.Ports.Contains(445))
                {
                    Upnp.Info f = io.Call("upnp", r.Ip, "nas@" + Net.ToText(via == null ? 0 : via.Ip), () => Upnp.Ask(r.Ip, via == null ? 0 : via.Ip, false, () => stop));
                    string brand = f == null ? "" : Upnp.NasBrand(f.Maker); if (f != null && brand != "") ups.Add(f);
                    if (f != null) { r.Ids.AddRange(f.Serials); r.IdsFull |= f.SerialsFull; }      // таблица читает описания NAS только известных марок, как и выбор
                    Func<string, string, bool> nasCode = (nb, nm) => Upnp.NasModel.IsMatch(nm) || Upnp.NasBrand(nb) == "Synology" && Kind.SynoRouterModel.IsMatch(nm);      // роутер Synology с открытым 445 (SRM раздаёт папки) - код тоже берём (Джон 226 Р2)
                    if (f != null) AddRaw(r, f.Raw.Where(x => Upnp.NasBrand(x.Brand) != "" && nasCode(x.Brand, x.Model) && !Upnp.IdLike(x.Model)));      // сведения NAS - с тем же отбором, что и выбор, по марке своего же описания
                    if (brand != "" && nasCode(brand, f.Model) && !Upnp.IdLike(f.Model)) { bool rt = !Upnp.NasModel.IsMatch(f.Model); Heard(r, new Evidence(rt ? "upnp-model" : "upnp-nas", Evidence.IfNone, f.Model + " (" + brand + ")", f.Model, f.Name, "modelName", rt ? "описание UPnP" : "описание NAS", brand)); }      // код роутера - нейтральный источник (Джон 227 Р4)
                }
                if (stop) return;
            }
            if (set.ResolveNames && !gentle && !Kind.IsPayment(r.Mac) && !stop) Print(r, m);      // 1.39 B1: принтеры и МФУ - только по признакам печати
            Gate(r);
            r.HostName = Names.Tidy(r.HostName); r.Says = Names.Tidy(r.Says);      // откуда бы имя ни пришло
            if (stop) return;
            if (deep || (set.ResolveNames && !gentle)) r.Web = io.Call("web", r.Ip, string.Join(",", r.Ports) + (deep ? ":deep" : ""), () => { r.Check.Paged = true; return Web.Read(r.Ip, r.Ports, () => stop, r.Check); });
            if (stop) return;
            if (adapters.Any(x => x.Contains(r.Ip))) r.Ttl = io.Call("ttl", r.Ip, "", () => Ttl(r.Ip));      // через роутер число уже меньше исходного
            if (!gentle)
            {
                Func<string> guess = () => Kind.Guess(new Device { Ip = r.Ip, Mac = r.Mac, HostName = r.HostName ?? "", Says = r.Says, SaysModel = r.SaysModel, SaysFrom = r.SaysFrom, SaysAlso = r.SaysAlso, Services = r.Services, Ports = r.Ports, TvPorts = r.TvPorts, Lag = r.Lag, Web = r.Web, Ttl = r.Ttl, AppleHint = r.AppleHint, WsdPc = r.WsdPc });
                string g = guess();
                // 1.39 B1: вид "компьютер" по WS-Discovery - только у неузнанного устройства ("", "похоже", "есть ...") с TTL Windows (65-128); молчание ничего не значит
                if (Quiet.Unnamed(g) && set.ResolveNames && !Kind.IsPayment(r.Mac) && r.Ttl > 64 && r.Ttl <= 128 && !stop)
                { string ipT = Net.ToText(r.Ip); r.WsdPc = io.Call("wsdpc", r.Ip, "", () => Printers.WsdIsComputer(WsdKnown(r.Ip, 4000), ipT)); if (r.WsdPc) g = guess(); }
                if (!deep) deep = Quiet.Unnamed(g);      // глубокая проверка (F3) тоже спрашивает WSD (Джон 223 Р1)
            }
            if (deep && !stop) r.Odd = io.Call("ports", r.Ip, "odd:" + string.Join(",", Case.OddPorts), () => ScanPorts(r.Ip, Case.OddPorts, 20));
            if (stop) return;
            r.Check.Asked = r.Odd == null ? ports.ToArray() : ports.Union(Case.OddPorts).ToArray();
            r.Detailed = true;
        }

        /// <summary>1.39 B1: IPP (модель принтера) и eSCL (модель МФУ). Спрашиваем только устройство с признаком печати: объявленная служба печати
        /// или открытые 9100/515; eSCL - только объявленный _uscan._tcp. Модель идёт в выбор и спор, номера - только в общий шлюз.</summary>
        void Print(HostResult r, Mdns.Info m)
        {
            Func<string, bool> has = svc => m != null && m.Print.Contains(svc);      // объявлена точная служба _tcp (PTR или TXT, TTL > 0)
            Func<string, string> pathOf = svc => m == null ? "" : m.PathOf(svc);
            bool printer = has("_ipp") || has("_ipps") || has("_printer") || has("_pdl-datastream") || r.Ports.Contains(9100) || r.Ports.Contains(515);
            string ip = Net.ToText(r.Ip); var sw = Stopwatch.StartNew(); const int Budget = 3850;      // запас на шаг таймера (Джон 218 п.5)      // общий срок на адрес (Джон 215 п.3)
            Func<int> left = () => Math.Min(2500, Budget - (int)sw.ElapsedMilliseconds);
            bool sign = printer;      // признак печати - и для WSD, даже если 631 закрыт
            if (printer && !r.Ports.Contains(631)) printer = !ports.Contains(631) && io.Call("open", r.Ip, "631", () => PortOpen(r.Ip, 631, Math.Max(200, Math.Min(set.PortTimeout, Math.Min(1000, left())))));      // 631 уже в опросе портов и закрыт - не спрашиваем; своя проверка - не дольше 1 с (Джон 216 п.3)      // 631 в обычном списке нет: сначала дешёвая проверка (координатор 23.12)
            if (printer && !stop)
            {
                string rp = pathOf("_ipp"); int ms = left();
                SelfSaid p = io.Call("ipp", r.Ip, "", () => Printers.IppAsk(ip, rp, () => stop, ms));      // путь в запись не идёт: в нём бывает номер
                Took(r, p, "ipp-model", "printer-make-and-model", "ответ IPP");
            }
            if (stop) return;
            if (has("_uscan") && r.Ports.Contains(80))
            {
                string rs = pathOf("_uscan"); int ms = left();
                SelfSaid p = io.Call("escl", r.Ip, "", () => Printers.EsclAsk(ip, 80, rs, () => stop, ms));
                Took(r, p, "escl-model", "MakeAndModel", "ответ eSCL");
            }
            if (stop || !sign && !has("_uscan") || r.Seen.Any(e => e.Id == "ipp-model" || e.Id == "escl-model")) return;      // WSD - только если IPP и eSCL модели не дали
            { int ms = left(); SelfSaid p = io.Call("wsd", r.Ip, "", () => ms < 200 ? null : Printers.WsdAsk(ip, () => stop, ms, 3702, WsdKnown(r.Ip, 0))); Took(r, p, "wsd-model", "ThisModel", "ответ WSD"); }      // вызов есть всегда, бюджет решается внутри: повтор не зависит от скорости (Джон 221 Р1)
        }
        void Took(HostResult r, SelfSaid p, string id, string field, string where)
        {
            if (p == null) return;
            r.Ids.AddRange(p.Ids); r.IdsFull |= p.IdsFull;
            if (p.Model != "") Heard(r, new Evidence(id, Evidence.IfNone, p.Model + (p.Brand == "" || p.Model.IndexOf(p.Brand, StringComparison.OrdinalIgnoreCase) >= 0 ? "" : " (" + p.Brand + ")"), p.Model, "", field, where, p.Brand));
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

        internal static long PingOnce(uint ip, int timeout) { return Math.Max(-1, PingTry(ip, timeout)); }

        /// <summary>Мс; -1 - ответа нет; -2 - этот компьютер не смог отправить запрос, о связи это ничего не говорит.</summary>
        internal static long PingTry(uint ip, int timeout)
        {
            try
            {
                using (var p = new Ping())
                {
                    Pulse.Beat(); PingReply x = p.Send(Net.ToAddress(ip), timeout); if (x.Status == IPStatus.Success) Pulse.Beat();
                    // "узел недоступен" присылает роутер или сам ПК, это не ответ устройства
                    return x.Status == IPStatus.Success ? x.RoundtripTime : x.Status == IPStatus.NoResources || x.Status == IPStatus.HardwareError || x.Status == IPStatus.Unknown ? -2 : -1;
                }
            }
            catch (PingException) { return -2; }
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

        /// <summary>Дополнить проверку служб для описи: редкие порты и страницы, если сканирование их не спрашивало. null - остановили или на адресе уже не это устройство.</summary>
        internal ServiceCheck Complete(uint ip, string mac, ServiceCheck was)
        {
            if (stop || MacAt(ip) != mac) return null;
            var c = new ServiceCheck { Ip = was.Ip, When = was.When, Ports = was.Ports, Asked = was.Asked, Paged = was.Paged };
            foreach (int p in was.Logins) c.Logins.Add(p); foreach (var x in was.Certificates) c.Certificates[x.Key] = x.Value;
            int[] left = Case.OddPorts.Except(was.Asked).ToArray(); if (left.Length > 0) { c.Ports = c.Ports.Union(ScanPorts(ip, left, 20)).OrderBy(p => p).ToArray(); c.Asked = c.Asked.Union(left).ToArray(); }
            if (!c.Paged && !stop) { Web.Read(ip, c.Ports, () => stop, c); c.Paged = true; }
            if (stop || MacAt(ip) != mac) return null;      // уснуло или ушло посреди проверки: закрытых портов отсюда не следует
            c.Added = DateTime.Now; return c;
        }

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

#if !LINUX
        /// <summary>То же, но через ту карту, которой к этому адресу пойдёт сама Windows: команде shutdown карту не укажешь, а у двух сетей бывают одинаковые адреса.</summary>
        public static string MacByRoute(uint ip)
        {
            Adapter a = Net.Adapters().FirstOrDefault(x => x.Mask < 0xFFFFFFFE && x.Contains(ip) && LinkWatch.Best(ip, x));
            return a == null ? "" : Arp(ip, a) ?? "";
        }
#endif

        /// <summary>Последний запрос ARP этого потока система не смогла отправить: "никого нет" отсюда не следует.</summary>
        [ThreadStatic] internal static bool ArpFailed;

#if !LINUX      // для Linux - в его проекте
        internal static string Arp(uint ip, Adapter by, Func<bool> stop = null, bool sure = false)      // sure важно только для Linux: SendARP и так спрашивает сеть при каждом вызове (проверено записью пакетов 30.12.2026)
        {
            var mac = new byte[8];
            int len = mac.Length;
            uint d = BitConverter.ToUInt32(Net.ToAddress(ip).GetAddressBytes(), 0);
            uint s = BitConverter.ToUInt32(Net.ToAddress(by.Ip).GetAddressBytes(), 0);
            Pulse.Beat(); int said = SendARP(d, s, mac, ref len); ArpFailed = said != 0 && said != 31 && said != 67;      // 31 и 67 - ответа не было
            if (said != 0 || len != 6) return null;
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
        static Dictionary<uint, string> hosts; static int hostsAt; static DateTime hostsOf; static readonly object hostsGate = new object();
        /// <summary>Имя этого адреса в файле hosts. Это пометка на этом компьютере, а не имя устройства, поэтому показываем её отдельно.</summary>
        public static string InHosts(uint ip)
        {
            lock (hostsGate)
            {
                if (hosts == null || unchecked(Environment.TickCount - hostsAt) > 10000 || unchecked(Environment.TickCount - hostsAt) < 0) { hosts = ReadHosts(); hostsAt = Environment.TickCount; }
                string n; return hosts.TryGetValue(ip, out n) ? n : "";
            }
        }
#if LINUX
        const string HostsFile = "/etc/hosts";
#else
        static readonly string HostsFile = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
#endif
        static Dictionary<uint, string> ReadHosts()
        {
            for (int i = 0; ; i++)
            {
                try
                {
                    DateTime t = File.GetLastWriteTimeUtc(HostsFile); if (hosts != null && t == hostsOf) return hosts;
                    using (var f = new FileStream(HostsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f)) { var all = Listed(r); hostsOf = t; return all; }
                }
                catch (FileNotFoundException) { hostsOf = DateTime.MinValue; return new Dictionary<uint, string>(); }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
                if (i == 3) return hosts ?? new Dictionary<uint, string>();      // занят (Джон 282): остаёмся при прежнем, время не запоминаем - прочитаем в следующий раз
                Thread.Sleep(30);
            }
        }
        internal static Dictionary<uint, string> Listed(TextReader file)
        {
            var all = new Dictionary<uint, string>(); string line; IPAddress a;
            while ((line = file.ReadLine()) != null)
            {
                string[] w = line.Split('#')[0].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length < 2 || !IPAddress.TryParse(w[0], out a) || a.AddressFamily != AddressFamily.InterNetwork) continue;
                uint ip = Net.ToUint(a); if (ip != 0 && !IPAddress.IsLoopback(a) && !all.ContainsKey(ip)) all[ip] = Tidy(w[1]);      // Windows отвечает первым именем
            }
            return all;
        }
        /// <summary>Имя назначает само устройство: без управляющих и невидимых знаков и не длиннее 100.</summary>
        internal static string Tidy(string s, int most = 100)
        {
            s = new string((s ?? "").Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format && c != '\u2028' && c != '\u2029').ToArray()).Trim();
            if (s.Length > most) s = s.Substring(0, char.IsHighSurrogate(s[most - 1]) ? most - 1 : most); return s;
        }
        // Имена NetBIOS записаны в кодировке самой Windows: русской, греческой, турецкой
        /// <summary>1.39: имя NetBIOS с буквами не из ASCII. Кодировка чужого ПК неизвестна: пробуем свою OEM, затем русскую (866), греческую (737),
        /// турецкую (857) и западную (850); берём ту, где все знаки выше ASCII - буквы одного письма. Ничья - своя OEM. Без таких букв - своя OEM как раньше.</summary>
        internal static string NbText(byte[] b, int at, int n, Encoding own = null)      // own - только для проверки "как на Windows другого языка"
        {
            own = own ?? Oem(); if (!b.Skip(at).Take(n).Any(x => x >= 0x80)) return own.GetString(b, at, n);
            string best = null; int top = -1;
            foreach (int cp in new[] { own.CodePage, 866, 737, 857, 850 })
            {
                Encoding e; try { e = cp == own.CodePage ? own : Encoding.GetEncoding(cp); } catch (ArgumentException) { continue; } catch (NotSupportedException) { continue; }
                string t = e.GetString(b, at, n); int score = Readable(t);
                if (score > top) { top = score; best = t; }
            }
            return best ?? own.GetString(b, at, n);
        }
        /// <summary>Оценка расшифровки: знак выше ASCII не буква - нечитаемо (-1). В слове кириллица или греческий вперемешку с латиницей - штраф;
        /// слово только из латинских букв с акцентами (без обычных латинских) - штраф: так выглядит русское имя, прочитанное западной кодировкой.</summary>
        static int Readable(string t)
        {
            if (t.Any(c => c >= 0x80 && !char.IsLetter(c))) return -1;
            int score = t.Count(c => c >= 0x80);
            foreach (string w in System.Text.RegularExpressions.Regex.Split(t, @"[^\p{L}]+"))
            {
                bool ascii = w.Any(c => c < 0x80), cyr = w.Any(c => c >= 0x0400 && c <= 0x04FF), gr = w.Any(c => c >= 0x0370 && c <= 0x03FF);
                int ext = w.Count(c => c >= 0x80 && c <= 0x024F);
                if (cyr && gr) score -= 100;
                else if ((cyr || gr) && (ascii || ext > 0)) score -= 1;      // "ПКUSER" бывает и по-настоящему (Джон 233): лёгкий штраф
                else if (!ascii && ext >= 2) score -= 50;
            }
            return score - 5 * t.Count(c => c >= 0x80 && char.IsLower(c));      // имена NetBIOS - заглавными: строчная буква выше ASCII - признак чужой кодировки
        }
        static Encoding Oem() { int n = System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage; try { return Encoding.GetEncoding(n < 400 ? 437 : n); } catch (ArgumentException) { return Encoding.ASCII; } catch (NotSupportedException) { return Encoding.ASCII; } }

        /// <summary>Имя после опроса. Устройство промолчало - прежнее остаётся, но не то, что версии до 1.41 взяли из hosts.</summary>
        internal static void Take(Device d, string name)
        {
            if (!string.IsNullOrEmpty(name)) d.HostName = name;
            else d.HostName = Own(d);
        }
        /// <summary>Запомненное имя, если оно не взято из hosts. Спрашивать до смены адреса строки.</summary>
        internal static string Own(Device d) { return d.HostName != "" && d.HostName.Equals(InHosts(d.Ip), StringComparison.OrdinalIgnoreCase) ? "" : d.HostName; }
        /// <summary>Та же запись на новом адресе: имя из hosts остаётся у прежнего адреса.</summary>
        internal static void Move(Device d, uint ip) { if (d.Ip != ip) d.HostName = Own(d); d.Ip = ip; }
        internal static string DnsOnly(uint ip, Func<bool> stop) { return Tidy(FromDns(ip, stop)); }
        static string FromDns(uint ip, Func<bool> stop)
        {
            if (InHosts(ip) != "") return "";      // Windows ответила бы записью из hosts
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
                    return NbText(r, o, 15).Trim(' ', '\0');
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

        internal static string ReadName(byte[] r, ref int o) { return string.Join(".", ReadLabels(r, ref o).ToArray()); }
        /// <summary>1.39 A2: имя DNS по меткам (точка внутри метки - часть метки, а не граница).</summary>
        internal static List<string> ReadLabels(byte[] r, ref int o)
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
            return parts;
        }
    }

    /// <summary>
    /// Телевизоры, плееры, колонки, ресиверы и радио сами сообщают имя, марку и модель (UPnP).
    /// Спрашиваем только в локальной сети; описание читаем только с того же адреса, который ответил.
    /// </summary>
    public static class Upnp
    {
        public class Info { public string Name = "", Says = "", Model = "", Maker = ""; internal List<string> Serials = new List<string>(); internal bool SerialsFull, Empty; internal List<Evidence> Raw = new List<Evidence>(); internal Dictionary<string, string> Fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); internal bool DocsMore; internal List<Dictionary<string, string>> Docs = new List<Dictionary<string, string>>(); }      // Raw (1.39 A2): модели всех прочитанных описаний, до выбора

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

        internal static List<string> Discover(uint ip, uint local, string target, Func<bool> stop, int most = 4)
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
                    while (sw.ElapsedMilliseconds < 1800 && urls.Count < most && !stop())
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
            string castUrl = "http://" + host + ":8008/ssdp/device-desc.xml"; if (cast && !urls.Contains(castUrl)) urls.Add(castUrl);
            // 1.39 этап 0 (Джон 167, 169): первое описание - как раньше. Если в нём нет ни модели, ни кода линейки (одно имя), смотрим остальные,
            // не дольше 4 с; из них берём только код линейки или модель, похожую на код (буквы с цифрами), не общую и не совпадающую с именем
            var sw = Stopwatch.StartNew();
            return Choose(urls.TakeWhile(x => !stop()).Select(x => Parse(Get(x, host))), () => stop() || sw.ElapsedMilliseconds > 4000);
        }
        /// <summary>Выбор описания (вынесен для тестов). Описания читаются по одному, по мере надобности. late - срок вышел (проверяется после первого ответа).</summary>
        static Info Keep(Info f, List<Evidence> raw, List<Dictionary<string, string>> docs, bool more) { if (f != null) { f.Raw = raw; f.Docs = docs; f.DocsMore = more; } return f; }
        internal static Info Choose(IEnumerable<Info> found, Func<bool> late)
        {
            Info first = null; var raw = new List<Evidence>(); var docs = new List<Dictionary<string, string>>(); bool more = false;
            var ids = new List<string>(); bool full = false;      // серийники всех прочитанных описаний (Джон 208 E42)
            Func<Info, Info> keep = x => { if (x != null) { x.Serials = ids; x.SerialsFull = full; } return Keep(x, raw, docs, more); };
            foreach (Info f in found)
            {
                if (f != null) { foreach (string v in f.Serials) if (!ids.Contains(v)) { if (ids.Count < 50) ids.Add(v); else full = true; } full |= f.SerialsFull; }
                if (f == null || f.Empty) { if (first != null && late()) break; continue; }
                if (f.Fields.Count > 0) { if (docs.Count < 8) docs.Add(f.Fields); else more = true; }      // 1.39 A4: поля прочитанных описаний - для строк таблицы, без новых запросов
                if (f.Model != "" && raw.Count < 8) raw.Add(new Evidence("upnp-model", Evidence.Raw, f.Says, f.Model, f.Name, "modelName", "описание " + (raw.Count + 1), f.Maker, "upnp|" + (raw.Count + 1)));
                if (first == null) { first = f; if (!Generic(f.Model) || LineModel(f.Name, f.Model) != "") return keep(f); }      // общее "Media Renderer" - ищем дальше, не нашли - вернём его
                else if (LineModel(f.Name, f.Model) != "") return keep(f);      // код линейки - из имени этого описания (Джон 208)
                else if (CodeLike(f.Model, first.Name, f.Name)) { f.Name = first.Name; return keep(f); }      // имя - первого описания, как в 1.38.0, и пустое (Джон 207 E40, 208)
                if (late()) break;
            }
            if (first == null && (ids.Count > 0 || full)) return new Info { Empty = true, Serials = ids, SerialsFull = full };      // описаний для выбора нет, серийники - для шлюза
            return keep(first);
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

        /// <summary>Описание без комментариев и инструкций обработки: документ читается разбором XML (DTD и внешние сущности запрещены, размер ограничен)
        /// и записывается заново. Без комментариев - как есть, как в 1.38.0; с комментариями, но не XML - null (не гадаем, что спрятано).</summary>
        internal static string NoComments(string xml)
        {
            if (xml == null || xml.IndexOf("<!--", StringComparison.Ordinal) < 0) return xml;
            if (xml.Length > 65536) return null;
            var rs = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536, IgnoreComments = true, IgnoreProcessingInstructions = true };
            try
            {
                var sb = new StringBuilder();
                using (var r = System.Xml.XmlReader.Create(new StringReader(xml), rs))
                using (var w = System.Xml.XmlWriter.Create(sb, new System.Xml.XmlWriterSettings { OmitXmlDeclaration = true, ConformanceLevel = System.Xml.ConformanceLevel.Document }))
                    w.WriteNode(r, true);
                return sb.ToString();
            }
            catch (System.Xml.XmlException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
        public static Info Parse(string xml)
        {
            if (xml != null) xml = xml.TrimStart('\uFEFF');      // сигнатура UTF-8 в начале (Джон 209 E52)
            xml = NoComments(xml); if (xml == null) return null;      // 1.39: комментарии убирает разбор XML, а не поиск по тексту (Джон 194 E1, 195 E7, 196 E15)
            Doc doc = Scan(xml) ?? Loose(xml);      // модель - элементом XML, а не поиском по тексту (Джон 208 E43); имя и марка для показа - как в 1.38.0
            string name = Tag(xml, "friendlyName"), maker = Tag(xml, "manufacturer"), model = doc != null ? doc.Model : "";
            Func<Info> none = () => doc != null && (doc.Serials.Count > 0 || doc.Full) ? new Info { Empty = true, Serials = doc.Serials, SerialsFull = doc.Full } : null;      // в выбор не годится, но его серийники защищают другие описания (Джон 208 E42)
            if (name == "" && model == "") return none();
            string makerSaid = maker;
            // Модели нет - устройство назвало только имя, а в нём бывает имя хозяина. Пишем без скобок: "Название (Марка)" дальше понимается как модель
            string says = model == "" ? name.Replace("(", "").Replace(")", "") : model;
            if (maker != "" && says.IndexOf(maker, StringComparison.OrdinalIgnoreCase) < 0) says += model == "" ? ", " + maker : " (" + maker + ")";
            List<string> ns, sn; List<string> all = doc == null || doc.Full ? null : doc.Serials; var fields = Fields(xml, out ns, out sn, all);
            // серийники всего документа, любой глубины (Джон 207 E37); документ не дочитан - проверить нечем, модели нет
            if (model != "" && (all == null || Printers.Mine(model, new string[0], all) || Printers.SerialWord.IsMatch(model))) model = "";      // кандидат в модель не содержит серийник описания (Джон 206 E35); равенство с friendlyName не проверяем:
            // у многих устройств имя по умолчанию = модель (RT-AX88U), а показ в своей сети не урезаем (Тим 22.12); имена и серийники наружу не идут
            if (model == "" && name == "") return none();
            if (model == "") { says = name.Replace("(", "").Replace(")", ""); if (maker != "" && says.IndexOf(maker, StringComparison.OrdinalIgnoreCase) < 0) says += ", " + maker; }
            return new Info { Name = name, Says = says, Model = model, Maker = makerSaid, Fields = fields, Serials = doc != null ? doc.Serials : sn, SerialsFull = doc == null || doc.Full };
        }
        /// <summary>1.39 A4: простые поля первого устройства описания (&lt;ключ&gt;значение&lt;/ключ&gt;), первое значение каждого ключа, до 60 полей.</summary>
        /// <summary>Документ не разобран как XML (неэкранированный &amp;, обрыв): как в 1.38.0 - модель поиском по тексту, номера - тоже поиском, по всему тексту.</summary>
        static Doc Loose(string xml)
        {
            var d = new Doc { Model = Tag(xml, "modelName") };
            foreach (Match m in Regex.Matches(xml, @"<(?:[\w.-]+:)?serialNumber\b[^>]*>([^<]{0,300})<", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            { string v = WebUtility.HtmlDecode(m.Groups[1].Value); if (!d.Serials.Contains(v)) { if (d.Serials.Count < 50) d.Serials.Add(v); else d.Full = true; } }
            return d;
        }
        internal sealed class Doc { public List<string> Serials = new List<string>(); public bool Full; public string Name = "", Maker = "", Model = ""; }
        /// <summary>Один разбор XML описания: все serialNumber любой глубины полностью (Джон 207 E37; больше 50 разных - Full), первые friendlyName,
        /// manufacturer, modelName - элементами с одним текстом (Джон 208 E43). null - документ не разобран целиком.</summary>
        internal static Doc Scan(string xml)
        {
            if (xml == null) return null;
            var doc = new Doc(); var l = doc.Serials; string tag = null; bool simple = false;
            var rs = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536, IgnoreComments = true, IgnoreProcessingInstructions = true };
            try
            {
                using (var x = System.Xml.XmlReader.Create(new StringReader(xml ?? ""), rs))
                {
                    int nodes = 0; var text = new StringBuilder(); int at = -1; var sn = new StringBuilder(); int sat = -1;
                    while (x.Read())
                    {
                        if (++nodes > 20000) return null;
                        if (x.NodeType == System.Xml.XmlNodeType.Element)
                        {
                            if (sat >= 0) return null;      // элемент внутри номера - испорчено
                            if (string.Equals(x.LocalName, "serialNumber", StringComparison.OrdinalIgnoreCase))      // номер - на любой глубине, и внутри других полей (Джон 209 E51)
                            { if (!x.IsEmptyElement) { sat = x.Depth; sn.Clear(); } if (at >= 0) simple = false; continue; }
                            if (at >= 0) { simple = false; continue; }      // вложенный элемент - поле не простое
                            string k = new[] { "friendlyName", "manufacturer", "modelName" }.FirstOrDefault(t => string.Equals(t, x.LocalName, StringComparison.OrdinalIgnoreCase));
                            if (k == null || x.IsEmptyElement) continue;
                            tag = k; at = x.Depth; text.Clear(); simple = true; continue;
                        }
                        bool txt = x.NodeType == System.Xml.XmlNodeType.Text || x.NodeType == System.Xml.XmlNodeType.CDATA || x.NodeType == System.Xml.XmlNodeType.Whitespace || x.NodeType == System.Xml.XmlNodeType.SignificantWhitespace;
                        if (txt) { if (sat >= 0 && sn.Length < 4096) sn.Append(x.Value); if (at >= 0 && text.Length < 4096) text.Append(x.Value); continue; }
                        if (x.NodeType != System.Xml.XmlNodeType.EndElement) continue;
                        if (sat >= 0 && x.Depth == sat) { string v = sn.ToString(); if (!l.Contains(v)) { if (l.Count < 50) l.Add(v); else doc.Full = true; } sat = -1; continue; }
                        if (at >= 0 && x.Depth == at)
                        {
                            string v = text.ToString();
                            if (simple)
                            {
                                string t = Names.Tidy(new string(v.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim(), 60);
                                if (tag == "friendlyName" && doc.Name == "" && v.Length <= 300) doc.Name = t;
                                if (tag == "manufacturer" && doc.Maker == "" && v.Length <= 300) doc.Maker = t;
                                if (tag == "modelName" && doc.Model == "" && v.Length <= 300) doc.Model = t;
                            }
                            at = -1; tag = null;
                        }
                    }
                }
            }
            catch (System.Xml.XmlException) { return null; }
            catch (ArgumentException) { return null; }
            return doc;
        }
        static Dictionary<string, string> Fields(string xml, out List<string> names, out List<string> serials, List<string> docSerials = null)
        {
            names = new List<string>(); serials = new List<string>();      // все friendlyName и serialNumber этого описания полностью - только для чистки у источника (Джон 205 E29-E33, 206 E34)
            var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var whole = new StringBuilder();
            // Строгий разбор: только корень root -> device -> простые поля этого устройства (без вложенных). Испорченный или чужой документ - ничего.
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rs = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536, IgnoreComments = true, IgnoreProcessingInstructions = true };
                using (var x = System.Xml.XmlReader.Create(new StringReader(xml), rs))
                {
                    var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); int nodes = 0, elements = 0; bool inDevice = false, done = false;
                    string cur = null; var text = new StringBuilder(); bool simple = false;      // текущее поле из списка: только текст, без вложенных элементов
                    while (x.Read())      // каждый узел проходит через счётчики (Джон 191: вложенные и CDATA не обходят пределы)
                    {
                        if (++nodes > 2000 || x.Depth > 16) return d;
                        if (x.NodeType == System.Xml.XmlNodeType.Element && ++elements > 200) return d;      // описание больше 200 элементов - не читаем
                        if (x.NodeType == System.Xml.XmlNodeType.Element)
                        {
                            if (x.Depth == 0 && x.LocalName != "root") return d;
                            if (x.Depth == 1 && x.LocalName == "device") { if (done || inDevice) return d; inDevice = !x.IsEmptyElement; done = true; continue; }      // только первое устройство; пустое - конец
                            if (cur != null) { simple = false; continue; }      // вложенный элемент внутри поля - поле не простое
                            if (inDevice && x.Depth == 2 && !x.IsEmptyElement && (Methods.XmlKeys.Contains(x.LocalName) || x.LocalName == "friendlyName" || x.LocalName == "serialNumber")) { cur = x.LocalName; text.Clear(); whole.Clear(); simple = true; }
                            continue;
                        }
                        if (cur != null && (x.NodeType == System.Xml.XmlNodeType.Text || x.NodeType == System.Xml.XmlNodeType.CDATA || x.NodeType == System.Xml.XmlNodeType.Whitespace || x.NodeType == System.Xml.XmlNodeType.SignificantWhitespace) && x.Depth == 3) { whole.Append(x.Value); if (text.Length < 200) text.Append(x.Value.Length > 200 ? x.Value.Substring(0, 200) : x.Value); continue; }
                        if (x.NodeType != System.Xml.XmlNodeType.EndElement) continue;
                        if (cur != null && x.Depth == 2)
                        {
                            string v = Names.Tidy(new string(text.ToString().Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim(), 60);
                            if (cur == "friendlyName") { if (simple) names.Add(whole.ToString()); }
                            else if (cur == "serialNumber") { if (simple) serials.Add(whole.ToString()); }
                            else if (simple && v != "" && !found.ContainsKey(cur)) raw[cur] = whole.ToString();
                            if (cur == "friendlyName" || cur == "serialNumber") { }
                            else if (simple && v != "" && !found.ContainsKey(cur)) found[cur] = v;
                            cur = null;
                        }
                        else if (inDevice && x.Depth == 1 && x.LocalName == "device") inDevice = false;
                    }
                    if (done) { var ids = docSerials ?? serials; foreach (string k in found.Keys.ToList()) if (Printers.Mine(raw[k], names, ids)) found.Remove(k); return found; }      // документ дочитан до конца без ошибок; имена и серийники наружу не идут
                }
            }
            catch (System.Xml.XmlException) { }
            catch (ArgumentException) { }
            return d;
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
        /// <summary>1.39: модель из второго источника берём, только если она похожа на код (в одном слове буквы и цифры: SG350-10, i200, HW-Q90R),
        /// не общая, не номер устройства и не повторяет имя - в имени бывает имя хозяина.</summary>
        internal static bool CodeLike(string model, params string[] names)
        {
            if (string.IsNullOrEmpty(model) || model.Length > 40 || Generic(model) || IdLike(model)) return false;
            // имя внутри модели ("Ivan Bedroom TV2" при имени "Ivan Bedroom") - это имя хозяина; модель внутри имени ("QNAP TS-464", "TS-464") - нормально
            model = Regex.Replace(model, @"[\s\u00A0\u2000-\u200B\u202F\u3000]+", " ").Trim();      // неразрывные и прочие пробелы - как обычные
            if (model.Split(' ').Length > 2) return false;      // "Ivan Bedroom TV2": три слова и больше - похоже на имя, во втором источнике не берём
            var plain = names.Where(n => !string.IsNullOrEmpty(n)).SelectMany(n => new[] { n, Regex.Replace(n, @"\s*\([^()]*\)\s*$", ""), n.Split(',')[0] })      // "A1 (Samsung)" и "A1, Samsung" (Upnp.Parse) - имя "A1"
                .Select(n => Regex.Replace(n, @"[\s\u00A0\u2000-\u200B\u202F\u3000]+", " ").Trim()).Where(n => n != "");
            if (plain.Any(n => string.Equals(n, model, StringComparison.OrdinalIgnoreCase) || n.Length >= 3 && model.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            return Regex.IsMatch(model, @"(?<![A-Za-z0-9])(?=[A-Za-z0-9+-]*[A-Za-z])(?=[A-Za-z0-9+-]*[0-9])[A-Za-z0-9+-]{2,}(?![A-Za-z0-9])");
        }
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
        // Host - имя, под которым устройство объявляет общие папки
        public class Info { public HashSet<string> Services = new HashSet<string>(); public string Name = "", Model = "", Maker = "", Host = ""; internal bool AirModel; internal string ModelFrom = ""; internal readonly List<string> Serials = new List<string>(); internal bool SerialsFull; internal readonly List<Evidence> Raw = new List<Evidence>(); internal readonly List<string> RawKeys = new List<string>(); internal bool RawFull; internal Evidence.Models Models = new Evidence.Models(); internal readonly List<Txt> Txts = new List<Txt>(); internal bool TxtFull; internal readonly HashSet<string> TxtDropped = new HashSet<string>();
            /// <summary>Службы строк таблицы этого скана: TXT храним только для них (Джон 194 E4). null - храним все (тесты, запись эталона).</summary>
            internal HashSet<string> Wanted;
            /// <summary>1.39 B1: точные службы печати и сканирования (_tcp, TTL > 0) - отдельно от таблицы A4. Print - итог: перечисленные службы и службы
            /// действующих экземпляров; путь rp/rs - у экземпляра, при отзыве (TTL 0) уходит вместе с ним (Джон 216 п.6).</summary>
            internal readonly HashSet<string> Print = new HashSet<string>();
            internal readonly HashSet<string> PrintEnum = new HashSet<string>(); internal readonly Dictionary<string, string> PrintInst = new Dictionary<string, string>(), PrintPaths = new Dictionary<string, string>();
            internal string PathOf(string svc) { return PrintInst.Where(x => x.Value == svc && PrintPaths.ContainsKey(x.Key)).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => PrintPaths[x.Key]).FirstOrDefault() ?? ""; }
            internal void PrintSum() { Print.Clear(); Print.UnionWith(PrintEnum); Print.UnionWith(PrintInst.Values); } }
        internal static readonly string[] PrintTypes = { "_ipp", "_ipps", "_printer", "_pdl-datastream", "_uscan" };
        static bool Is(List<string> l, int at, string v) { return string.Equals(l[at], v, StringComparison.OrdinalIgnoreCase); }
        /// <summary>Служба печати по имени строго заданной формы: n = 3 - "служба._tcp.local", n = 4 - "экземпляр.служба._tcp.local". Иначе "".</summary>
        static string PrintOf(List<string> l, int n)
        {
            if (l.Count != n || !Is(l, n - 1, "local") || !Is(l, n - 2, "_tcp")) return "";
            string s = l[n - 3].ToLowerInvariant(); return Array.IndexOf(PrintTypes, s) >= 0 ? s : "";
        }
        static void PrintPtr(Info f, List<string> owner, List<string> target, uint ttl)
        {
            if (owner.Count == 4 && Is(owner, 0, "_services") && Is(owner, 1, "_dns-sd") && Is(owner, 2, "_udp") && Is(owner, 3, "local"))      // перечисление служб
            {
                string svc = PrintOf(target, 3); if (svc == "") return;
                if (ttl > 0) f.PrintEnum.Add(svc); else f.PrintEnum.Remove(svc);
            }
            else
            {
                string svc = PrintOf(owner, 3); if (svc == "" || PrintOf(target, 4) != svc) return;      // служба -> её экземпляр
                string inst = string.Join(".", target.ToArray()).ToLowerInvariant();
                if (ttl > 0) f.PrintInst[inst] = svc; else { f.PrintInst.Remove(inst); f.PrintPaths.Remove(inst); }
            }
            f.PrintSum();
        }
        static void PrintTxt(byte[] r, int o, int len, Info f, List<string> labels, uint ttl)
        {
            string svc = PrintOf(labels, 4); if (svc == "") return;
            string inst = string.Join(".", labels.ToArray()).ToLowerInvariant();
            if (ttl == 0) { f.PrintInst.Remove(inst); f.PrintPaths.Remove(inst); f.PrintSum(); return; }
            f.PrintInst[inst] = svc; f.PrintPaths.Remove(inst); f.PrintSum();      // новое объявление заменяет прежний путь
            if (svc != "_ipp" && svc != "_uscan") return;
            string want = svc == "_ipp" ? "rp" : "rs";
            for (int p = o, e = o + len; p < e && p + 1 + r[p] <= e; p += r[p] + 1)
            {
                string s; try { s = new UTF8Encoding(false, true).GetString(r, p + 1, r[p]); } catch (DecoderFallbackException) { continue; }
                int q = s.IndexOf('='); if (q < 1 || !string.Equals(s.Substring(0, q), want, StringComparison.OrdinalIgnoreCase)) continue;
                string v = Printers.SafePath(s.Substring(q + 1)); if (v != null) f.PrintPaths[inst] = v;      // сырое значение целиком, до любой обрезки для показа
                return;
            }
        }
        /// <summary>1.39 A4: одна запись TXT как пришла (для строк таблицы): full - экземпляр до сокращения, inst - для показа. Последнее значение каждого ключа.</summary>
        internal sealed class Txt { public string Full = "", Inst = "", Svc = ""; public Dictionary<string, string> Kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }      // AirModel: модель из AirPlay, где и марка - пара из одного описания

        static readonly string[] Types = { "_services._dns-sd._udp", "_airplay._tcp", "_raop._tcp", "_googlecast._tcp", "_spotify-connect._tcp", "_sonos._tcp", "_androidtvremote2._tcp", "_ipp._tcp", "_ipps._tcp", "_printer._tcp", "_pdl-datastream._tcp", "_uscan._tcp", "_hap._tcp", "_matter._tcp", "_device-info._tcp", "_smb._tcp" };

        static byte[] Query(string type)
        {
            var q = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (string l in (type + ".local").Split('.')) { q.Add((byte)l.Length); q.AddRange(Encoding.ASCII.GetBytes(l)); }
            q.AddRange(new byte[] { 0, 0, 12, 0x80, 1 });      // PTR, ответ прямо нам
            return q.ToArray();
        }

        public static Dictionary<uint, Info> Browse(IEnumerable<uint> locals, Func<bool> stop, HashSet<string> wanted = null)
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
                                if (!all.TryGetValue(ip, out f)) all[ip] = f = new Info { Wanted = wanted ?? new HashSet<string>() };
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
            var all = new Info(); Read(r, all);      // серийники всех записей пакета (Джон 208 E45)
            if (all.SerialsFull) return "";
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
                    {
                        var own = OwnIds(r, o, len, null);      // общий фильтр и здесь: модель - не имя и не серийник этой записи (Джон 207 E39)
                        for (int p = o, e = o + len; p < e && p + 1 + r[p] <= e; p += r[p] + 1)
                        {
                            string s = Encoding.UTF8.GetString(r, p + 1, r[p]);
                            if (s.StartsWith("model=", StringComparison.OrdinalIgnoreCase) && CiscoLine.IsMatch(s.Substring(6).Trim()) && !own(s.Substring(6)) && !Printers.Mine(s.Substring(6), new string[0], all.Serials)) return s.Substring(6).Trim();
                        }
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
                    List<string> labels = Names.ReadLabels(r, ref o); string owner = string.Join(".", labels.ToArray());
                    int type = r[o] << 8 | r[o + 1], len = r[o + 8] << 8 | r[o + 9];
                    uint ttl = (uint)(r[o + 4] << 24 | r[o + 5] << 16 | r[o + 6] << 8 | r[o + 7]);
                    o += 10;
                    if (o + len > r.Length) break;      // запись обрезана
                    if (type == 12) { int p = o; List<string> target = Names.ReadLabels(r, ref p); if (p == o + len) { AddService(f, owner.StartsWith("_services.") ? string.Join(".", target.ToArray()) : owner); PrintPtr(f, labels, target, ttl); if (ttl > 0 && f.Host == "" && target.Count == 4 && owner.Equals("_smb._tcp.local", StringComparison.OrdinalIgnoreCase) && Service(target) == "_smb._tcp") f.Host = Clean(target[0]); } }      // цель ровно до конца RDATA - и для списка служб (Джон 217 п.6, 218 п.5)      // цель ровно до конца RDATA (Джон 217 п.6)
                    if (type == 16) PrintTxt(r, o, len, f, labels, ttl);
                    if (type == 16) { string svc = Service(labels); var own = OwnIds(r, o, len, labels, f); Text(r, o, len, owner, f, svc, own); Collect(r, o, len, labels, svc, f, own); }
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

        /// <summary>Чистка у источника (Джон 205, 206 E34, E35): имена и серийники одной записи TXT - полностью, до обрезки показа; функция говорит,
        /// что значение - имя или серийник этой записи. Используется для всех кандидатов в модель записи; имена показываются как прежде.</summary>
        static Func<string, bool> OwnIds(byte[] r, int o, int len, List<string> labels, Info keepIn = null)
        {
            List<string> keep = keepIn == null ? null : keepIn.Serials; bool full = false;
            // имя экземпляра сюда не входит: у принтеров и приставок оно по умолчанию равно модели (Canon "MF230 Series") - его проверяет только таблица (NamesOf)
            var names = new List<string>(); var serials = new List<string>();
            for (int p = o, e = o + len; p < e && p + 1 + r[p] <= e; p += r[p] + 1)
            {
                string s = Encoding.UTF8.GetString(r, p + 1, r[p]); int q = s.IndexOf('='); if (q < 1) continue;
                string k = s.Substring(0, q).ToLowerInvariant().Replace("_", "").Replace("-", ""), v = s.Substring(q + 1);
                if (k == "fn" || k == "n" || k == "name" || k == "friendlyname" || k == "dn" || k == "devicename") names.Add(v);
                else if (k == "sn" || k == "serial" || k == "serialnumber" || k == "ser" || k == "serialno" || k == "usbsn" || k == "s/n") serials.Add(v);      // serialNo - у Cisco (Джон 207)
            }
            if (keep != null) foreach (string v in serials) if (!keep.Contains(v)) { if (keep.Count < 50) keep.Add(v); else full = true; }      // серийники всех записей устройства - для общего шлюза (Джон 207 E38, 208 E46)
            if (full) keepIn.SerialsFull = true;
            return v => Printers.Mine(v, names, serials);
        }
        static void Text(byte[] r, int o, int len, string owner, Info f, string svc, Func<string, bool> own)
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
            string am = "", ak = "", ai = "";      // 1.39 этап 0 (Джон 169): модель и марка AirPlay - парой из одной записи, независимо от порядка полей
            for (int e = o + len; o < e && o + 1 + r[o] <= e; o += r[o] + 1)      // 1.39: строка TXT не выходит за свою запись
            {
                string s = Encoding.UTF8.GetString(r, o + 1, r[o]);
                int q = s.IndexOf('=');
                if (q < 1) continue;
                string key = s.Substring(0, q).ToLowerInvariant(), v = Clean(s.Substring(q + 1));
                if (v == "") continue;
                if ((key == "model" || key == "md" || key == "ty") && own(s.Substring(q + 1))) continue;      // кандидат в модель - не имя и не серийник записи (Джон 206 E35)
                string id = Methods.BuiltinModel(svc, key);
                if (air) { if (key == "model") am = v; else if (key == "manufacturer") ak = v; else if (key == "integrator") ai = v; continue; }
                // NAS подписываются как "Xserve", чтобы Mac нарисовал им значок сервера: это не модель
                string fired = cast && key == "md" ? "googlecast-md" : ipp && key == "ty" ? "ipp" : hap && key == "md" && f.Model == "" ? "hap-md" : "device-info-model";      // какое правило старого выбора сработало (первое истинное)
                if (cast && key == "md" || ipp && key == "ty" || hap && key == "md" && f.Model == "" || info && key == "model" && f.Model == "" && !v.StartsWith("Xserve") && !v.StartsWith("RackMac")) { f.Model = v; f.AirModel = false; f.Maker = ""; f.ModelFrom = id == fired || fired == "ipp" && (id == "ipp-ty" || id == "ipps-ty") ? id : ""; }      // id "" - ключ подошёл по старому правилу, но служба не та: откуда - неизвестно      // марка AirPlay не приклеивается к модели другой службы
                else if (cast && key == "fn") f.Name = v;
            }
            if (air) { string mk = ak != "" ? ak : ai; if (am != "") { f.Model = am; f.AirModel = true; f.Maker = mk; f.ModelFrom = svc == "_airplay._tcp" ? "airplay-model" : ""; } else if (f.Model == "" && mk != "") f.Maker = mk; }
        }

        /// <summary>Точная служба по меткам: [экземпляр].[_служба].[_tcp|_udp].local, иначе "".</summary>
        internal static string Service(List<string> l)
        {
            int n = l.Count; if (n != 4 || !string.Equals(l[n - 1], "local", StringComparison.OrdinalIgnoreCase)) return "";
            string p = l[n - 2].ToLowerInvariant(), sv = l[n - 3].ToLowerInvariant();
            return (p == "_tcp" || p == "_udp") && System.Text.RegularExpressions.Regex.IsMatch(sv, "^_[a-z0-9-]{1,30}$") ? sv + "." + p : "";
        }
        /// <summary>1.39 A2: сведения из одной записи TXT как пришли, отдельно от старого выбора (он не меняется): модель по встроенному способу точной службы,
        /// марка и имя - из той же записи, независимо от порядка полей. Cisco - с той же проверкой, что CiscoTxt; device-info без Xserve/RackMac.</summary>
        static void Collect(byte[] r, int o, int len, List<string> labels, string svc, Info f, Func<string, bool> own)
        {
            if (svc == "") return;
            var kv = new Dictionary<string, string>();
            for (int p = o, e = o + len; p < e && p + 1 + r[p] <= e; p += r[p] + 1)
            {
                string s = Encoding.UTF8.GetString(r, p + 1, r[p]); int q = s.IndexOf('=');
                if (q < 1) continue;
                string key = s.Substring(0, q).ToLowerInvariant(), v = Clean(s.Substring(q + 1));
                if (v == "" || svc == "_device-info._tcp" && key == "model" && (v.StartsWith("Xserve") || v.StartsWith("RackMac"))) continue;
                if (Methods.BuiltinModel(svc, key) != "" && own(s.Substring(q + 1))) continue;      // кандидат в модель - не имя и не серийник записи (Джон 206 E35)
                bool first = svc == "_hap._tcp" && key == "md" || svc == "_device-info._tcp" && key == "model";      // как старый выбор: у HAP и device-info - первое значение, у остальных - последнее
                if (!first || !kv.ContainsKey(key)) kv[key] = v;
            }
            string full = labels[0] + "." + svc, inst = Clean(labels[0]);      // full - для узнавания повтора (до сокращения), inst - для показа
            var t = new Txt { Full = full, Inst = inst + "." + svc, Svc = svc };
            for (int p = o, e = o + len; p < e && p + 1 + r[p] <= e; p += r[p] + 1)      // для таблицы - только ключи из списка программы (их немного), последнее значение
            {
                string s = Encoding.UTF8.GetString(r, p + 1, r[p]); int q = s.IndexOf('=');
                if (q < 1 || !Methods.TxtKeys.Contains(s.Substring(0, q))) continue;
                string v = Clean(s.Substring(q + 1)); if (v != "" && !own(s.Substring(q + 1))) t.Kv[s.Substring(0, q)] = v; else t.Kv.Remove(s.Substring(0, q));
            }
            int at = f.Txts.FindIndex(x => x.Full == full);
            if (at >= 0) f.Txts[at] = t;
            else if (t.Kv.Count > 0 && (f.Wanted == null || f.Wanted.Contains(svc))) { if (f.Txts.Count < Evidence.Models.MaxKeys) f.Txts.Add(t); else { f.TxtFull = true; if (f.TxtDropped.Count < 1000) f.TxtDropped.Add(svc); else f.TxtDropped.Add("*"); } }      // не поместившиеся - запоминаем их службу
            string name = kv.ContainsKey("fn") && svc == "_googlecast._tcp" ? kv["fn"] : inst;
            foreach (KeyValuePair<string, string> x in kv)
            {
                string id = Methods.BuiltinModel(svc, x.Key); if (id == "") continue;
                if (id == "cisco-sb-model" && !CiscoLine.IsMatch(x.Value)) continue;
                string brand = id == "airplay-model" ? (kv.ContainsKey("manufacturer") ? kv["manufacturer"] : kv.ContainsKey("integrator") ? kv["integrator"] : "") : id == "cisco-sb-model" ? "Cisco" : "";
                Seen(f, full + "|" + id, new Evidence(id, Evidence.Raw, x.Value, x.Value, name, x.Key, inst + "." + svc, brand, full + "|" + id));
            }
        }
        /// <summary>Повтор той же записи (тот же экземпляр и способ) заменяет прежнее сведение: марка могла прийти позже. До 200 экземпляров;
        /// сверх того не храним, но новая точная модель (не общая и не номер) отмечается флагом спора.</summary>
        static void Seen(Info f, string key, Evidence e)
        {
            f.Models.Put(key, e.Model, e.Brand);
            int i = f.RawKeys.IndexOf(key);
            if (i >= 0) { f.Raw[i] = e; return; }
            if (f.Raw.Count < MaxRaw) { f.RawKeys.Add(key); f.Raw.Add(e); } else f.RawFull = true;
        }
        internal const int MaxRaw = 200;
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
