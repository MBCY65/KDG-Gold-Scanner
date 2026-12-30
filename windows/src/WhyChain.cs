// SPDX-License-Identifier: Apache-2.0
// Путь от этого компьютера до интернета: на каком устройстве обрыв и почему.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace KdgNetScanner
{
    /// <summary>Что сканер уже знает об этой сети. Нужно, только когда роутер молчит.</summary>
    sealed class Around
    {
        /// <summary>Подключение, через которое получена таблица. null - неизвестно, тогда знания не используем.</summary>
        public Adapter Of;
        public List<Switch> Switches = new List<Switch>();
        /// <summary>Routers - похожие на роутер, Others - остальные, кто отвечал при последнем сканировании.</summary>
        public uint[] Routers = new uint[0], Others = new uint[0];
        List<Device> near;

        /// <summary>Из потока окна: только снимок. Вид устройств определяется потом, в фоне: с большой общей базой это долго.</summary>
        public static Around From(IEnumerable<Device> devices, List<Switch> switches, Adapter of)
        {
            return new Around { Of = of, Switches = switches, near = devices.Where(d => d.Online && !d.Remote && d.Ip != 0).Select(d => d.McpCopy()).ToList() };
        }

        /// <summary>Разобрать, кто здесь роутер. first - чей вид нужен обязательно. Кого не успели, тот просто сосед.</summary>
        public void Sort(uint first, CancellationToken stop, int ms)
        {
            if (near == null) return;
            var watch = System.Diagnostics.Stopwatch.StartNew(); var routers = new List<uint>();
            foreach (Device d in near.OrderBy(x => x.Ip == first ? 0 : 1))
            {
                stop.ThrowIfCancellationRequested(); if (watch.ElapsedMilliseconds >= ms && d.Ip != first) break;
                try { if (IsRouter(d)) routers.Add(d.Ip); }
                catch (InvalidOperationException) { }      // список внутри строки как раз меняет сканирование
            }
            Routers = routers.Distinct().ToArray(); Others = near.Select(d => d.Ip).Distinct().Except(Routers).ToArray(); near = null;
        }

        /// <summary>Таблица получена через это же подключение. Одинаковые адреса бывают и в разных сетях.</summary>
        public bool Fits(Adapter card, WifiLink wifi)
        {
            return Of != null && Of.Name == card.Name && Of.Ip == card.Ip && Of.Mask == card.Mask && Of.Gateway == card.Gateway && (Of.Id == "" || card.Id == "" || Of.Id == card.Id) &&
                (card.Wired || Of.Wifi != "" && wifi != null && Of.Wifi == wifi.Ssid);      // имя Wi-Fi не узнали - сеть могла смениться
        }

        static bool IsRouter(Device d)
        {
            return Base.IsRouter(d.What) || !d.Answered && Kind.What(d).StartsWith("роутер", StringComparison.OrdinalIgnoreCase);
        }
    }

    sealed partial class Why
    {
        public enum At { Good, Broken, Unknown }
        public sealed class Hop
        {
            /// <summary>Name переводится, Note - как есть.</summary>
            public string Name, Note = ""; public At State;
            /// <summary>Что положить в копию вместо Note: модель и порт свич называет сам, там может быть что угодно.</summary>
            public string Plain;
            public string Mark { get { return State == At.Good ? "[OK] " : State == At.Broken ? "[!] " : "[?] "; } }
        }

        public const string Road = "Путь до интернета";
        internal string Mac = "";
        /// <summary>Свич, к порту которого подключён этот ПК, и ответил ли он. null - не спрашивали.</summary>
        internal Switch Plug; internal string Socket = ""; internal bool? PlugHeard;
        /// <summary>Другой роутер этой сети: заданный вручную адрес, похоже, неверный.</summary>
        internal uint Instead;
        internal int Planned, Asked, Heard;      // Asked - только те, чья проверка закончилась; неспрошенный - не молчащий
        /// <summary>Роутер молчит, и это проверено до конца: запрос ушёл, ARP дождались.</summary>
        internal bool Mute;
        /// <summary>Роутер прямо сейчас соединяется с провайдером.</summary>
        internal bool Joining;
        /// <summary>Подключение сменилось или прерывалось, пока шла проверка: выводить не из чего.</summary>
        internal bool Moved; internal int Since;
        /// <summary>Адреса этого компьютера; есть ли у него второе подключение с пересекающейся сетью: чей это ответ, тогда не понять.</summary>
        internal uint[] Own = new uint[0]; internal bool Overlap; internal List<IPAddress> Own6 = new List<IPAddress>();
        /// <summary>Что сам роутер сказал о связи с провайдером. null - не сказал.</summary>
        internal bool? Wan;
        /// <summary>Самый дальний ответивший за роутером. Чей он, по адресу не узнать: провайдер, второй роутер, сеть здания.</summary>
        internal uint Beyond;

        internal const int Enough = 3;      // молчание одного-двух устройств ничего не значит: они могли уснуть
        const string CheckAddress = "Сверьте адрес роутера в свойствах подключения этого компьютера.";
        const string CheckRouter = "Проверьте, включён ли роутер и подключён ли к нему кабель.";
        const string Call = "Если не помогло, позвоните провайдеру.";

        bool RouterOk { get { return Ping || Arp || Online && !Vpn || Answered; } }
        internal bool Outsider { get { return Card.Mask != 0 && Card.Mask < 0xFFFFFFFE && !Card.Contains(Card.Gateway); } }
        /// <summary>Сам роутер ответил на прямой запрос DNS: он на месте и адрес его верный.</summary>
        bool Answered { get { return Says(ip => Card != null && ip == Card.Gateway); } }
        /// <summary>Другой роутер, отвечающий вместо заданного.</summary>
        uint Wrong { get { return Answered ? 0 : Instead; } }
        static readonly string[] Codes = { "NOERROR", "FORMERR", "SERVFAIL", "NXDOMAIN", "NOTIMP", "REFUSED", "TC" };
        /// <summary>Ответил ли на прямой запрос такой сервер DNS. Годится и ответ с ошибкой: сервер на месте, хотя имени не нашёл. Служба DNS на самом этом компьютере не в счёт. Ответ самой системы не годится: она могла ответить из памяти.</summary>
        bool Says(Func<uint, bool> server) { uint ip; return Replies.Any(a => Told(a) && Net.TryParse(a.Server, out ip) && ip >> 24 != 127 && !Own.Contains(ip) && server(ip)); }
        /// <summary>Ответил хоть один сервер: кабель, Wi-Fi и свич работают.</summary>
        bool Spoke { get { return Says(ip => true) || Replies.Any(a => Told(a) && Sixth(a.Server)); } }
        static bool Told(DnsAnswer a) { return Codes.Contains(a.Status) || a.Status.StartsWith("RCODE "); }
        bool Sixth(string server) { IPAddress a; return IPAddress.TryParse(server, out a) && a.AddressFamily == AddressFamily.InterNetworkV6 && !IPAddress.IsLoopback(a) && !Own6.Any(x => x.GetAddressBytes().SequenceEqual(a.GetAddressBytes())); }
        static readonly string[] Refused = { "NXDOMAIN", "HostNotFound", "NODATA", "NoData", "NOERROR", "OK" };
        /// <summary>DNS, возможно, работает. Точно - когда сервер за пределами этой сети ответил на прямой запрос. Система могла и сама отклонить случайное имя, поэтому это повод не называть место обрыва, а не доказательство связи.</summary>
        bool Live { get { return Unexpected || Says(ip => Card != null && !Card.Contains(ip)) || Resolved && Negative != null && Refused.Contains(Negative.Status); } }
        bool Detour { get { return Vpn || Proxy != false; } }
        /// <summary>Молчание ещё не обрыв: виноват может быть сам ПК (VPN, прокси, брандмауэр) или страница входа.</summary>
        bool Foggy { get { return Detour || Live; } }
        bool Blurred { get { return Detour || Live && Wan != false; } }
        bool Whole { get { return Planned > 0 && Asked == Planned; } }
        bool PlugDown { get { return PlugHeard == false && Heard == 0 && Whole && Mute && !Spoke; } }      // отвечает хоть кто-то - свич работает, молчит только его адрес управления
        internal bool NeedsChain { get { return CanTest && !Online && !Slow && !Detour; } }

        string[] NoRouter()
        {
            if (Outsider) return new[] { "Адрес роутера в настройках не из сети этого компьютера.", Dhcp == true ? Reconnect : CheckAddress, Restart };
            if (!Mute && !Slow) return new[] { "Проверить роутер не удалось.", "Проверить снова" };      // не спросили - не значит молчит, даже если соседи отвечают
            if (PlugDown) return new[] { "Не отвечает свич, к которому подключён этот компьютер.", "Проверьте питание свича и кабель до него." };
            if (PlugHeard == true || Heard > 0 || Spoke) return new[] { "Роутер не отвечает, а другие устройства сети отвечают.", CheckRouter, Restart };
            if (Asked >= Enough && Whole && Mute) return Card.Wired
                ? new[] { "Не отвечает ни роутер, ни другие устройства сети.", "Проверьте кабель этого компьютера. Если он идёт в свич, проверьте питание свича.", Restart }
                : new[] { "Не отвечает ни роутер, ни другие устройства сети.", Reconnect, Restart };
            return new[] { "Роутер не отвечает.", Reconnect, Restart };
        }

        /// <summary>Устройства по пути. За местом обрыва ничего не утверждаем.</summary>
        public List<Hop> Chain()
        {
            var l = new List<Hop>(); if (!Read || Moved) return l;
            bool broken = false, lost = false;
            Action<string, string, At> add = (name, note, at) =>
            {
                if (broken || lost && at == At.Broken) at = At.Unknown; else if (at == At.Broken) broken = true;
                l.Add(new Hop { Name = name, Note = note, State = at });
            };
            bool ready = CanTest;
            add("Этот компьютер", Card == null || Card.Ip == 0 ? "" : Net.ToText(Card.Ip), ready ? At.Good : At.Broken);
            if (Plug != null && ready)
            {
                add("Свич", (Plug.Model != "" ? Plug.Model : Net.ToText(Plug.Ip)) + (Socket == "" ? "" : ", " + Socket), RouterOk || PlugHeard == true || Spoke ? At.Good : PlugDown && !Foggy ? At.Broken : At.Unknown);
                l[l.Count - 1].Plain = Net.ToText(Plug.Ip);
            }
            else if (ready && !RouterOk && !Foggy && !Outsider && !Spoke && Mute && Wrong == 0 && Heard == 0 && Asked >= Enough && Whole) add(Card.Wired ? "Кабель или свич" : "Wi-Fi", "", At.Broken);
            add(RouterHop, Card == null || Card.Gateway == 0 ? "" : Net.ToText(Card.Gateway) + (Wrong == 0 ? "" : " -> " + Net.ToText(Wrong) + "?"), RouterOk && (Online || Wrong == 0) ? At.Good : ready && (Foggy || !Mute && !Outsider && !RouterOk) ? At.Unknown : At.Broken);
            lost = l[l.Count - 1].State == At.Unknown;      // о роутере ничего не узнали: обрыв дальше него тоже не называем
            bool said = Wan == true && Beyond == 0 || Joining;      // роутер ручается за связь с провайдером, а кто виноват дальше, неизвестно
            add(Beyond == 0 ? Uplink : "Сеть за роутером", Beyond == 0 ? "" : Net.ToText(Beyond), Online || Beyond != 0 ? At.Good : Blurred || said ? At.Unknown : At.Broken);
            add("Интернет", "", Online ? At.Good : Blurred || said || Beyond != 0 && Wan == false ? At.Unknown : At.Broken);
            return l;
        }

        /// <summary>Не "провайдер": без ответа самого роутера не узнать, на чьей стороне обрыв. Известно лишь, что эта связь не работает.</summary>
        const string Uplink = "Связь с провайдером";
        const string RouterHop = "Роутер";
        /// <summary>Отметка роутера одна и та же на рисунке и в подробностях.</summary>
        string RouterMark { get { Hop h = CanTest ? Chain().FirstOrDefault(x => x.Name == RouterHop) : null; return h == null ? "[!] " : h.Mark; } }

        /// <summary>Тот же путь строкой: для копирования и программ чтения с экрана.</summary>
        internal string ChainText(bool local)
        {
            return string.Join("  ->  ", Chain().Select(h => { string note = local ? h.Note : h.Plain ?? h.Note; return h.Mark + Lang.T(h.Name) + (note == "" ? "" : " " + note); }).ToArray());
        }
    }

    partial class WhyProbe
    {
        /// <summary>Знания сканера о сети. Пусто - цепочка обойдётся без них.</summary>
        internal Around Around = new Around();
        const int Deepest = 5;

        /// <summary>null - узнать не удалось: запрос не ушёл или срок вышел. late - дальше спрашивать нельзя.</summary>
        protected virtual bool? Hears(uint ip, Adapter card, Func<bool> late)
        {
            long ms = Scanner.PingTry(ip, 800); if (ms >= 0) return true;
            if (late()) return null;
            if (!string.IsNullOrEmpty(Scanner.Arp(ip, card, late))) return true;
            return ms < -1 || Scanner.ArpFailed || late() ? (bool?)null : false;
        }

        /// <summary>Кто ответил на запрос к 1.1.1.1, срок жизни которого кончился на этом узле. 0 - никто.</summary>
        protected virtual uint Node(int ttl)
        {
#if LINUX
            var m = System.Text.RegularExpressions.Regex.Match(Tool.Run("ping", "-n -c 1 -W 1 -t " + ttl + " " + External, 2200), @"From (\d+\.\d+\.\d+\.\d+)[^\n]*ime to live");
            uint ip; return m.Success && Net.TryParse(m.Groups[1].Value, out ip) ? ip : 0;
#else
            using (var p = new Ping())
            {
                PingReply r = p.Send(IPAddress.Parse(External), 1200, new byte[32], new PingOptions(ttl, false));
                return r.Status == IPStatus.TtlExpired && r.Address != null && r.Address.AddressFamily == AddressFamily.InterNetwork ? Net.ToUint(r.Address) : 0;
            }
#endif
        }

        protected virtual bool? WanLine(Adapter card, CancellationToken stop, out bool joining) { return Igd.Line(card, stop, out joining); }

        /// <summary>Опрос сразу всех. Кто не успел, того в ответе нет: это не "молчит", а "неизвестно". После срока никого больше не спрашиваем.</summary>
        Dictionary<TKey, T> Together<TKey, T>(CancellationToken stop, int ms, IEnumerable<TKey> keys, Func<TKey, Func<bool>, T> ask)
        {
            Still(stop);
            var done = new ConcurrentDictionary<TKey, T>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Func<bool> late = () => stop.IsCancellationRequested || watch.ElapsedMilliseconds >= ms || gone();
            Task[] all = keys.Select(k => Task.Run(() =>
            {
                if (late()) return;
                try { done[k] = ask(k, late); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            })).ToArray();
            Task.WaitAll(all, ms, stop); Still(stop);
            return done.ToArray().ToDictionary(x => x.Key, x => x.Value);
        }

        /// <summary>Подключение то же, что в начале: и карта, и имя Wi-Fi. У другой сети бывают такие же адреса.</summary>
        void Stay(Why r, CancellationToken stop)
        {
            LinkWatch.Look(); Still(stop);      // уведомление о смене сети могло ещё не прийти: сверяем сами
            if (r.Card == null || r.Card.Wired || r.Wifi == null) return;
            WifiLink now = Within(stop, 1500, () => Wireless(r.Card.Id, false)); if (now != null && now.Ssid != r.Wifi.Ssid) throw new LinkLost();
        }

        void FindBreak(Why r, CancellationToken stop)
        {
            Adapter card = r.Card; bool trust = !r.Overlap && Around.Fits(card, r.Wifi);
            if (r.Outsider) return;      // роутер не спрашивали, искать обрыв по соседям не с чем
            if (trust && !card.Wired)
            {
                WifiLink now = Within(stop, 1500, () => Wireless(card.Id, false)); trust = now != null;      // за время проверки могли перейти в другую сеть с такими же адресами
                if (trust && r.Wifi != null && now.Ssid != r.Wifi.Ssid) throw new LinkLost();
            }
            if (trust) Around.Sort(card.Gateway, stop, 2500);
            Func<uint, bool> other = ip => trust && ip != 0 && ip != card.Ip && !r.Own.Contains(ip) && ip != card.Gateway && card.Contains(ip) && !card.Service(ip) && LinkWatch.Through(ip, card);
            // Адрес выдал сам роутер или сканер видел роутер на этом месте - значит, адрес верный, а второй роутер это точка доступа
            bool manual = trust && r.Dhcp == false && !Around.Routers.Contains(card.Gateway);
            if (!r.Ping && !r.Arp)
            {
                var routers = Around.Routers.Where(other).Take(4).ToList();
                var rest = Around.Others.Where(other).Except(routers).Take(6).ToList();
                uint plug = r.Plug != null && other(r.Plug.Ip) ? r.Plug.Ip : 0;
                var ask = routers.Concat(rest).Concat(new[] { plug }.Where(x => x != 0)).Distinct().ToList();
                if (ask.Count == 0) return;
                var heard = Together(stop, Neighbours, ask, (ip, late) => Hears(ip, card, late)).Where(x => x.Value.HasValue).ToDictionary(x => x.Key, x => x.Value.Value);
                Func<uint, bool> yes = ip => { bool b; return heard.TryGetValue(ip, out b) && b; };
                r.Planned = ask.Count; r.Asked = heard.Count; r.Heard = heard.Count(x => x.Value); if (manual && r.Mute) r.Instead = routers.FirstOrDefault(yes);
                if (heard.ContainsKey(plug)) r.PlugHeard = yes(plug);
                return;
            }
            r.Beyond = Together(stop, 2600, Enumerable.Range(2, Deepest - 1), (ttl, late) => Node(ttl)).OrderBy(x => x.Key).Select(x => x.Value).LastOrDefault(ip => ip != 0 && ip != card.Ip && ip != card.Gateway && !r.Own.Contains(ip));
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                try
                {
                    var said = Within(stop, WanTime, () => { bool joining; bool? up = WanLine(card, limit.Token, out joining); return Tuple.Create(up, joining); });
                    if (said != null) { r.Wan = said.Item1; r.Joining = said.Item2; }
                }
                finally { limit.Cancel(); }      // опоздавший опрос роутера прекращается, а не идёт дальше сам по себе
            // По адресу роутера отвечает другая техника, и за ней никого нет
            if (manual && r.Beyond == 0 && r.Wan == null && !r.Joining && Around.Others.Contains(card.Gateway))
            {
                var found = Together(stop, Neighbours, Around.Routers.Where(other).Take(4), (ip, late) => Hears(ip, card, late));
                r.Instead = found.Where(x => x.Value == true).Select(x => x.Key).OrderBy(ip => ip).FirstOrDefault();
            }
        }

        /// <summary>Пока шла проверка, подключение пропало или сменилось: дальше спрашивать нельзя, в новой сети под теми же адресами чужие устройства.</summary>
        sealed class LinkLost : Exception { }
        Func<bool> gone = () => false;
        void Still(CancellationToken stop) { stop.ThrowIfCancellationRequested(); if (gone()) throw new LinkLost(); }
        protected virtual bool Left(uint ip, int since) { return LinkWatch.Lost(ip, since); }

        internal static int Neighbours = 6000, WanTime = 7000, ArpTime = 9500;      // меняют только тесты
    }
}
