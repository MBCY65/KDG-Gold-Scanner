// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace KdgNetScanner
{
    sealed class DnsConfig
    {
        public readonly List<IPAddress> Servers = new List<IPAddress>();
        public string Source = "?", Encryption = "?", Stub = "";

        internal static string Doh(long flags)
        {
            if (flags == 1 || flags == 2) return "DoH";
            if (flags == 5 || flags == 6) return "DoH / UDP";
            return "DohFlags=0x" + flags.ToString("X");
        }
        public string Display
        {
            get
            {
                string list = string.Join(", ", Servers);
                return Stub == "" ? list : Stub + " (systemd-resolved) -> " + (list == "" ? "?" : list);
            }
        }

        static IEnumerable<string> Nameservers(string file)
        {
            foreach (string line in file.Split('\n'))
            {
                string[] words = line.Split('#', ';')[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length >= 2 && words[0] == "nameserver") yield return words[1];
            }
        }

        void Add(string word, int index)
        {
            IPAddress ip;
            string address = word.Split('#')[0];
            uint v4;
            if (!address.Contains(":") && (!Net.TryParse(address, out v4) || v4 >> 28 == 14)) return;
            if (!IPAddress.TryParse(address, out ip)) return;
            if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast) || ip.IsIPv6Multicast) return;
            if (ip.IsIPv6LinkLocal && ip.ScopeId == 0 && index > 0) ip.ScopeId = index;
            if (ip.ToString() == "127.0.0.53" || ip.ToString() == "127.0.0.54") Stub = ip.ToString();
            else if (!Servers.Contains(ip)) Servers.Add(ip);
        }

        // resolvectl dns <индекс> возвращает одну строку Link N (имя): адреса.
        public static DnsConfig Linux(string conf, string link, string fallback, string tls, int index)
        {
            var c = new DnsConfig { Source = "/etc/resolv.conf" };
            foreach (string s in Nameservers(conf)) c.Add(s, index);
            if (c.Stub == "" && c.Servers.Count != 0) return c;
            int before = c.Servers.Count;
            int colon = link.IndexOf(':');
            if (colon >= 0)
                foreach (string word in link.Substring(colon + 1).Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                    c.Add(word, index);
            if (c.Servers.Count > before) c.Source += " + resolvectl";
            else
            {
                foreach (string s in Nameservers(fallback)) c.Add(s, 0);
                if (c.Servers.Count > before) c.Source += " + /run/systemd/resolve/resolv.conf";
            }
            string mode = tls.Substring(tls.LastIndexOf(':') + 1).Trim();
            if (mode == "yes" || mode == "no" || mode == "opportunistic") c.Encryption = "DNSOverTLS=" + mode;
            return c;
        }

#if LINUX
        static string ReadFile(string path)
        {
            try { return File.ReadAllText(path); }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        public static DnsConfig Read(Adapter card)
        {
            string conf = ReadFile("/etc/resolv.conf");
            string dns = "", tls = "";
            if (card.Index > 0)
            {
                dns = Tool.Run("resolvectl", "dns " + card.Index, 900);
                tls = Tool.Run("resolvectl", "dnsovertls " + card.Index, 900);
            }
            return Linux(conf, dns, ReadFile("/run/systemd/resolve/resolv.conf"), tls, card.Index);
        }
#else
        public static DnsConfig Windows(string id, IEnumerable<IPAddress> servers)
        {
            var c = new DnsConfig { Source = "Windows API" };
            c.Servers.AddRange(servers.Distinct());
            var modes = new List<string>();
            foreach (IPAddress ip in c.Servers)
            {
                try
                {
                    string key = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters\" +
                        id + @"\DohInterfaceSettings\" + (ip.AddressFamily == AddressFamily.InterNetwork ? "Doh" : "Doh6") + @"\" + ip;
                    object flags = Microsoft.Win32.Registry.GetValue(key, "DohFlags", null);
                    if (flags != null) modes.Add(ip + " " + Doh(Convert.ToInt64(flags)));
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
            }
            if (modes.Count > 0) c.Encryption = string.Join(", ", modes);
            return c;
        }
#endif
    }

    sealed class DnsAnswer
    {
        public string Host, Server, Status;
        public long Ms;
        public string[] Addresses = new string[0];
        public bool Found { get { return Addresses.Length > 0; } }
        public string Time { get { return Why.Milliseconds(Ms); } }

        public string Line(bool negative)
        {
            bool missing = Status == "NXDOMAIN" || Status == "HostNotFound";
            string mark = negative && !Found && !missing ? "[?] " : Found != negative ? "[OK] " : "[!] ";
            string ips = Found ? "  " + string.Join(", ", Addresses) : "";
            return mark + Server + "  " + Host + ".  " + Status + ips + "  " + Time;
        }
    }

    // Один рекурсивный запрос A/IN к настроенному адресу. Не принимаем чужие
    // вопросы, неполные пакеты и адреса вне цепочки CNAME в секции ответов.
    static class WhyDns
    {
        public static string Negative(string zone)
        {
            zone = (zone ?? "").Trim().TrimEnd('.');
            if (zone.Length == 0 || zone.Length > 220 || zone.Split('.').Any(x =>
                !Regex.IsMatch(x, @"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z"))) zone = "invalid";
            return Guid.NewGuid().ToString("N") + "." + zone;
        }

        internal static byte[] Question(string host)
        {
            var bytes = new List<byte> { 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (string label in host.Split('.'))
            {
                bytes.Add((byte)label.Length);
                bytes.AddRange(Encoding.ASCII.GetBytes(label));
            }
            bytes.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            var data = bytes.ToArray();
            var id = Guid.NewGuid().ToByteArray();
            data[0] = id[0]; data[1] = id[1];
            return data;
        }

        static int U16(byte[] data, int i)
        {
            if (i + 2 > data.Length) throw new InvalidDataException();
            return data[i] * 256 + data[i + 1];
        }

        static string Name(byte[] data, ref int pos)
        {
            int i = pos, next = -1;
            var name = new StringBuilder();
            for (int steps = 0; steps < 128 && i < data.Length; steps++)
            {
                int n = data[i++];
                if (n == 0)
                {
                    pos = next < 0 ? i : next;
                    return name.ToString();
                }
                if (n >= 192)
                {
                    if (next < 0) next = i + 1;
                    int pointer = U16(data, i - 1) & 16383;
                    if (pointer >= i - 1 || pointer < 12) break;
                    i = pointer;
                    continue;
                }
                if (n > 63 || i + n > data.Length || name.Length + n > 253) break;
                if (name.Length > 0) name.Append('.');
                for (int j = 0; j < n; j++)
                {
                    byte b = data[i++];
                    if (b <= 32 || b >= 127 || b == '.') throw new InvalidDataException();
                    name.Append((char)b);
                }
            }
            throw new InvalidDataException();
        }

        internal static DnsAnswer Parse(byte[] data, byte[] request, string host)
        {
            if (data.Length < 12 || U16(data, 0) != U16(request, 0) || (data[2] & 0xF8) != 0x80 || U16(data, 4) != 1)
                throw new InvalidDataException();
            int pos = 12;
            if (!string.Equals(Name(data, ref pos), host, StringComparison.OrdinalIgnoreCase) ||
                U16(data, pos) != 1 || U16(data, pos + 2) != 1) throw new InvalidDataException();
            pos += 4;
            if ((data[2] & 2) != 0) return new DnsAnswer { Status = "TC" };
            int code = data[3] & 15;
            string[] codes = { "NOERROR", "FORMERR", "SERVFAIL", "NXDOMAIN", "NOTIMP", "REFUSED" };
            var answer = new DnsAnswer { Status = code < codes.Length ? codes[code] : "RCODE " + code };
            if (code != 0) return answer;
            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { host };
            var addresses = new SortedSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < U16(data, 6); i++)
            {
                string owner = Name(data, ref pos);
                int type = U16(data, pos), cls = U16(data, pos + 2), length = U16(data, pos + 8);
                pos += 10;
                int end = pos + length;
                if (end > data.Length) throw new InvalidDataException();
                if (cls == 1 && allowed.Contains(owner))
                {
                    if (type == 5)
                    {
                        allowed.Add(Name(data, ref pos));
                        if (pos != end) throw new InvalidDataException();
                    }
                    if (type == 1 && length == 4)
                        addresses.Add(new IPAddress(new[] { data[pos], data[pos + 1], data[pos + 2], data[pos + 3] }).ToString());
                }
                pos = end;
            }
            answer.Addresses = addresses.ToArray();
            return answer;
        }

        public static DnsAnswer Query(IPAddress server, string host)
        {
            byte[] query = Question(host);
            using (var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
            {
                socket.SendTimeout = 500;
                socket.ReceiveTimeout = 1200;
                socket.Connect(new IPEndPoint(server, 53));
                socket.Send(query);
                byte[] reply = new byte[4096];
                int size = socket.Receive(reply);
                Array.Resize(ref reply, size);
                return Parse(reply, query, host);
            }
        }
    }

    sealed partial class Why
    {
        public const string DnsPage = "Подробнее - Проверка DNS", Back = "Назад", Direct = "Запросить напрямую (UDP/53)";
        public const string Warning = "Прямой запрос к указанным серверам не шифруется и может обойти правила VPN.";
        const string DnsSettings = "Проверьте настройки DNS.";
        const string Redirect = "Для несуществующего имени получен адрес. Возможны фильтрация или страница входа.";
        const string Difference = "Ответы DNS различаются. Это возможно и при обычной работе CDN.";
        public DnsConfig Config = new DnsConfig();
        public readonly List<DnsAnswer> Names = new List<DnsAnswer>();
        public DnsAnswer Negative;
        public List<DnsAnswer> Replies = new List<DnsAnswer>();
        public IEnumerable<IPAddress> DirectServers { get { return Config.Servers.Take(4); } }
        public bool CanQuery { get { return !Moved && Negative != null && Config.Servers.Count > 0; } }
        public bool Unexpected { get { return Negative != null && (Negative.Found || Replies.Any(a => a.Host == Negative.Host && a.Found)); } }
        bool SlowDns { get { return Names.Any(a => a.Found && a.Ms >= 500); } }
        public bool Different
        {
            get
            {
                return Replies.Where(a => a.Status == "NOERROR" || a.Status == "NXDOMAIN")
                    .GroupBy(a => a.Host).Any(g => g.Select(a => a.Status + " " +
                        string.Join(",", a.Addresses.Distinct().OrderBy(s => s))).Distinct().Count() > 1);
            }
        }

        IEnumerable<string> DnsLines(bool local)
        {
            yield return Lang.T(DnsPage);
            if (local && Card != null) yield return new string((Card.Name ?? "").Where(c => !char.IsControl(c)).ToArray());
            yield return Lang.T("Серверы DNS") + " (" + Config.Source + ")  " + (Config.Display == "" ? "?" : Config.Display);
            if (CanQuery)
            {
                yield return Lang.T(Warning);
                yield return "UDP/53 A  " + string.Join(", ", DirectServers);
            }
            yield return Lang.T("Шифрование DNS") + "  " + Config.Encryption;
            yield return Lang.T("Настройки не подтверждают шифрование ответа. У браузера может быть свой DNS.");
            if (!CanTest) { yield return Lang.T("Внешние проверки пропущены."); yield break; }
            yield return "";
            yield return Lang.T("Поиск адресов через систему, возможен ответ из кеша.");
            foreach (DnsAnswer a in Names) yield return a.Line(false);
            yield return Lang.T("Ожидается NXDOMAIN. Система может отклонить имя без запроса.");
            yield return Negative.Line(true);
            if (Unexpected) yield return "[!] " + Lang.T(Redirect);
            if (Different) yield return "[!] " + Lang.T(Difference);
            if (Replies.Count == 0) yield break;
            yield return "";
            yield return "UDP/53 A";
            foreach (DnsAnswer a in Replies) yield return a.Line(a.Host == Negative.Host);
        }

        public string DnsText(bool local) { return string.Join(Environment.NewLine, DnsLines(local)); }
    }

    partial class WhyProbe
    {
        protected virtual DnsAnswer Resolve(string host)
        {
            IPAddress[] ips = Dns.GetHostAddresses(host + ".");
            return new DnsAnswer { Status = ips.Length == 0 ? "NODATA" : "OK", Addresses = ips.Select(a => a.ToString()).ToArray() };
        }

        protected virtual DnsAnswer Query(IPAddress server, string host) { return WhyDns.Query(server, host); }

        DnsAnswer Timed(CancellationToken stop, string host, IPAddress server)
        {
            var watch = Stopwatch.StartNew();
            var answer = Within(stop, server == null ? 2500 : 2000, () =>
            {
                try { return server == null ? Resolve(host) : Query(server, host); }
                catch (SocketException e) { return new DnsAnswer { Status = e.SocketErrorCode.ToString() }; }
                catch (InvalidDataException) { return new DnsAnswer { Status = "INVALID" }; }
                catch (Exception ex) { Debug.WriteLine(ex); return new DnsAnswer { Status = "ERROR" }; }
            }) ?? new DnsAnswer { Status = "TimedOut" };
            answer.Ms = watch.ElapsedMilliseconds;
            answer.Host = host;
            answer.Server = server == null ? "OS" : server.ToString();
            return answer;
        }

        // Только отдельное действие в подробностях. F5 не повторяет прямые запросы.
        public List<DnsAnswer> DirectQueries(Why result, CancellationToken stop)
        {
            var list = new List<DnsAnswer>();
            if (!result.CanQuery) return list;
            if (result.Card != null) gone = () => Left(result.Card.Ip, result.Since);
            try {
            Stay(result, stop);
            foreach (IPAddress server in result.DirectServers)
            {
                list.Add(Timed(stop, "example.com", server));
                list.Add(Timed(stop, result.Negative.Host, server));
            }
            Stay(result, stop);
            } catch (LinkLost) { result.Moved = true; list.Clear(); }
            return list;
        }
    }
}
