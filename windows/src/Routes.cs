// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace KdgNetScanner
{
    internal sealed class Subnet
    {
        internal uint Network, Mask, Gateway;
        internal string Interface, Source, Name = "";
        internal bool Vpn, Manual, Selected;
        internal bool Large { get { return ~Mask >= 4096; } }
        internal string Cidr { get { return Net.ToText(Network) + "/" + Net.Bits(Mask); } }
        internal string Label { get { return Name == "" ? Cidr : Name; } }
        internal string Via { get { return (Gateway == 0 ? "" : Net.ToText(Gateway) + " ") + Interface + (Vpn ? " (VPN)" : ""); } }
        internal bool Contains(uint ip) { return (ip & Mask) == Network; }
        internal Dictionary<uint, string> Macs;
    }

    /// <summary>Не прерывалось ли подключение. Система сообщает об этом сразу, а окно программы ждёт две-три секунды, пока адреса успокоятся: замеру столько ждать нельзя.</summary>
    static class LinkWatch
    {
        static readonly object gate = new object(); static HashSet<string> up; static int turn;
        static readonly Dictionary<string, int> lost = new Dictionary<string, int>();
        internal static Func<HashSet<string>> Read = Present;      // меняют только тесты
        internal static int Turn { get { lock (gate) return turn; } }

        static HashSet<string> Present()
        {
            var r = new HashSet<string>();
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up && x.NetworkInterfaceType != NetworkInterfaceType.Loopback))
            {
                var p = n.GetIPProperties(); string gates = string.Join(",", p.GatewayAddresses.Select(g => g.Address.ToString()).Where(g => !g.Contains(":")).OrderBy(g => g, StringComparer.Ordinal).ToArray());
                foreach (var a in p.UnicastAddresses.Where(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)) r.Add(a.Address + "|" + n.Id + "|" + gates);
            }
            return r;
        }

        /// <summary>Сверить подключения с прошлым разом. Из любого потока.</summary>
        internal static void Look()
        {
            lock (gate)
            {
                HashSet<string> now;
                try { now = Read(); } catch (NetworkInformationException) { return; }      // карта исчезла посреди чтения: придёт следующее уведомление
                if (up != null) foreach (string x in up) if (!now.Contains(x)) lost[x] = ++turn;
                up = now;
            }
        }

        /// <summary>Пропадало ли подключение с этим адресом после отметки Turn. Вернулось оно потом или нет, неважно.</summary>
        internal static bool Lost(uint ip, int since)
        {
            string key = Net.ToText(ip) + "|"; lock (gate) return turn != since && lost.Any(x => x.Value > since && x.Key.StartsWith(key, StringComparison.Ordinal));
        }

        /// <summary>Пойдёт ли запрос через эту карту: у компьютера бывает второе подключение с более точным маршрутом. Пакеты не отправляются.</summary>
        internal static Func<uint, Adapter, bool> Through = Best;
#if LINUX
        static bool Best(uint ip, Adapter a)
        {
            string dev = null; uint most = 0, cost = 0;
            try
            {
                foreach (string line in File.ReadLines("/proc/net/route").Skip(1))
                {
                    string[] f = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries); uint to, mask, metric; int flags;
                    if (f.Length < 8 || !Hex(f[1], out to) || !Hex(f[7], out mask) || !int.TryParse(f[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out flags) || (flags & 1) == 0 || !uint.TryParse(f[6], out metric)) continue;
                    if ((ip & mask) != to || dev != null && (mask < most || mask == most && metric >= cost)) continue;
                    dev = f[0]; most = mask; cost = metric;
                }
            }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
            return dev == a.Name;
        }
        // Ядро пишет адреса байтами наоборот
        static bool Hex(string s, out uint v)
        {
            uint x; bool ok = uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out x); v = x << 24 | (x & 0xFF00) << 8 | x >> 8 & 0xFF00 | x >> 24; return ok;
        }
#else
        [DllImport("iphlpapi.dll")]
        static extern int GetBestInterface(uint address, out int index);
        internal static bool Best(uint ip, Adapter a)
        {
            int index; return a.Index == 0 || GetBestInterface(BitConverter.ToUInt32(Net.ToAddress(ip).GetAddressBytes(), 0), out index) == 0 && index == a.Index;
        }
#endif
    }

    // Сохраняем порядок подсетей. Пересечение принадлежит более узкому префиксу.
    internal sealed class ScanPlan
    {
        readonly Dictionary<uint, Subnet> targets = new Dictionary<uint, Subnet>();
        internal string Scope = "";
        internal Subnet Route(uint ip)
        {
            Subnet r; return targets.TryGetValue(ip, out r) ? r : null;
        }
        // Обычный диапазон (F5) тоже может лежать за роутером. Сохранённые галочки
        // здесь не расширяют его, SNMP без открытия окна не запрашиваем.
        internal static ScanPlan ForRange(List<uint> ips, Adapter home, List<Adapter> local, List<Subnet> chosen, Settings settings)
        {
            var initial = ips.ToArray();
            var plan = new ScanPlan(ips, local, chosen ?? new List<Subnet>());
            if (home == null) return plan;
            var outside = initial.Where(ip => !local.Any(a => a.Contains(ip))).ToList();
            if (outside.Count > 0)
            {
                var known = new Routes(home, local, settings.Subnets);
                known.ReadSystem(); known.Restore();
                foreach (var r in known.Rows.OrderByDescending(x => x.Mask))
                    foreach (uint ip in outside.Where(r.Contains))
                        if (!plan.targets.ContainsKey(ip)) plan.targets.Add(ip, r);
                // Диапазон ввели напрямую, а маршрут есть только у шлюза.
                uint mask = uint.MaxValue;
                uint lo = outside.Min(), hi = outside.Max();
                while ((lo & mask) != (hi & mask)) mask <<= 1;
                var fallback = new Subnet { Network = lo & mask, Mask = mask, Gateway = home.Gateway, Interface = home.Name, Vpn = home.Vpn };
                foreach (uint ip in outside)
                    if (!plan.targets.ContainsKey(ip) && (SwitchKey.Near(ip) || ip >> 22 == 0x191))
                        plan.targets.Add(ip, fallback);
            }
            foreach (Adapter a in local.Where(x => x.Vpn))
            {
                var vpn = new Subnet { Network = a.From, Mask = a.Mask, Gateway = a.Gateway, Interface = a.Name, Vpn = true };
                foreach (uint ip in initial.Where(a.Contains)) plan.targets[ip] = vpn;
            }
            return plan;
        }

        internal ScanPlan(List<uint> addresses, List<Adapter> local, IEnumerable<Subnet> chosen)
        {
            var used = new HashSet<uint>(addresses);
            var all = chosen.ToList();
            var rows = all.Where(x => x.Selected && !x.Large).OrderByDescending(x => x.Mask).ThenBy(x => x.Network).ToList();
            Scope = string.Join(",", rows.Select(x => x.Cidr).ToArray());
            foreach (var r in rows)
            {
                // Даже если выбрали общую сеть, более узкий путь через VPN требует своих ограничений.
                if (all.Any(x => x.Vpn && x.Mask > r.Mask && r.Contains(x.Network))) r.Vpn = true;
                uint end = r.Network | ~r.Mask;
                for (uint ip = r.Network; ip <= end; ip++)
                {
                    if (!used.Add(ip) || local.Any(a => a.Contains(ip))) continue;
                    if (r.Mask < 0xfffffffe && (ip == r.Network || ip == end)) continue;
                    targets.Add(ip, r); addresses.Add(ip);
                }
            }
        }
        internal void ForgetNeighbors()
        {
            foreach (var r in targets.Values.Distinct()) r.Macs = null;
        }
        internal void Mark(Device d, Adapter home)
        {
            var r = Route(d.Ip); string was = d.RemoteNet;
            d.RemoteNet = r == null ? "" : r.Cidr; if (was != d.RemoteNet) d.Check = null;      // за роутером службы проверяются не так: прежняя проверка к новому месту не относится
            d.Via = r == null ? "" : r.Via;
            d.Subnet = r != null ? r.Label : home == null ? "" : Net.ToText(home.From) + "/" + Net.Bits(home.Mask);
        }
    }

    // Один список на выбранную сеть. Таблицы соседей живут только до конца этого сканирования.
    internal sealed class Routes
    {
        internal readonly List<Subnet> Rows = new List<Subnet>();
        readonly Dictionary<uint, Dictionary<uint, string>> neighbors = new Dictionary<uint, Dictionary<uint, string>>();
        readonly List<Adapter> local;
        readonly Adapter home;
        readonly string key;
        readonly XElement saved;
        internal const string Limit = "Не больше 4096 адресов. Добавьте часть сети, например 10.1.2.0/24.";
        internal const string Invalid = "Введите другую частную подсеть, например 10.1.2.0/24.";
        internal const string Manual = "Добавлено вручную";
        internal const string Router = "SNMP роутера";
        internal const string Timeout = "Ожидание VPN, мс";
        internal const string Threads = "Потоки VPN";
        internal const string Bounds = "Для VPN выберите от 1 до 8 потоков и от 500 до 5000 мс.";
        internal const string Scan = "Сканировать отмеченные";
        internal const string Source = "Источник";
        internal const string AddText = "Добавить";
        internal const string Gateway = "Шлюз и интерфейс";
        internal const string Title = "Подсети...";

        internal static IEnumerable<Device> NearCandidates(Adapter home, IEnumerable<Device> devices)
        {
            return devices.Where(d => home != null && !home.Vpn && home.Contains(d.Ip) && d.CanShare);
        }

        internal static bool HomeRange(Adapter a, string start, string end, out uint first, out uint last)
        {
            first = a.First; last = a.Last;
            uint lo, hi;
            if (Net.TryParse(start, out lo) && Net.TryParse(end, out hi) && lo <= hi && a.Contains(lo) && a.Contains(hi))
            { first = lo; last = hi; }
            return last - first < 4096;
        }

        internal static bool IsVpn(NetworkInterface ni)
        {
            string s = (ni.Name + " " + ni.Description).ToLowerInvariant();
            return ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel || ni.NetworkInterfaceType == NetworkInterfaceType.Ppp ||
                new[] { "wireguard", "tailscale", "openvpn", "wintun", "tap-", "vpn" }.Any(s.Contains) ||
                new[] { "tun", "wg", "tailscale", "ppp", "tap" }.Any(x => s.StartsWith(x, StringComparison.Ordinal));
        }

        internal Routes(Adapter a, List<Adapter> all, string settings)
        {
            home = a; local = all;
            key = a.Id + "|" + a.From + "/" + Net.Bits(a.Mask) + "|" + a.Gateway + "|" + a.Wifi;
            try { saved = string.IsNullOrEmpty(settings) ? new XElement("nets") : XElement.Parse(settings); }
            catch (System.Xml.XmlException) { saved = new XElement("nets"); }
        }

        internal void ReadSystem()
        {
            try { SystemRoutes(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        internal void Discover(string switches, Func<bool> stop)
        {
            ReadSystem();
            var gateways = new HashSet<uint>(Rows.Where(x => !x.Vpn).Select(x => x.Gateway)) { home.Gateway };
            foreach (SwitchKey k in SwitchKey.Parse(switches))
            {
                if (stop()) return;
                if (!gateways.Contains(k.Ip) || !SwitchKey.Near(k.Ip) || k.Mac == "") continue;
                var matches = local.Where(a => a.Contains(k.Ip)).ToList();
                Adapter by = matches.Count == 1 ? matches[0] : null;
                if (by == null || by.Vpn) continue;
                try
                {
                    if (Scanner.Arp(k.Ip, by) != k.Mac || stop()) continue;
                    string word = k.Word;
                    if (word == "") continue;
                    using (var s = new Snmp(k.Ip, word, stop)) ReadRouter(s.Walk, k.Ip, by);
                }
                catch (Exception) { if (stop()) return; } // Недоступное устройство не мешает использовать маршруты ОС.
            }
            Restore();
        }

        internal void Restore()
        {
            foreach (var e in saved.Elements("net").Where(x => (string)x.Attribute("home") == key))
            {
                string cidr = (string)e.Attribute("id");
                Subnet r = Rows.FirstOrDefault(x => x.Cidr == cidr);
                if (r == null && (string)e.Attribute("manual") == "1") r = AddManual(cidr);
                if (r != null) { r.Name = (string)e.Attribute("name") ?? ""; r.Selected = !r.Large && (string)e.Attribute("on") == "1"; }
            }
        }

        internal bool Save(Settings set, string threads, string timeout)
        {
            int n, ms;
            if (!int.TryParse(threads, out n) || n < 1 || n > 8 || !int.TryParse(timeout, out ms) || ms < 500 || ms > 5000) return false;
            set.VpnThreads = n; set.VpnTimeout = ms;
            var here = saved.Elements("net").Where(x => (string)x.Attribute("home") == key).ToList();
            foreach (var e in here.Where(x => (string)x.Attribute("manual") == "1")) e.Remove();
            foreach (Subnet r in Rows)
            {
                here.Where(x => x.Parent != null && (string)x.Attribute("id") == r.Cidr).Remove();
                if (r.Manual || r.Name != "" || r.Selected)
                    saved.Add(new XElement("net", new XAttribute("home", key), new XAttribute("id", r.Cidr),
                        new XAttribute("manual", r.Manual ? 1 : 0), new XAttribute("name", Names.Tidy(r.Name, 64)),
                        new XAttribute("on", r.Selected && !r.Large ? 1 : 0)));
            }
            set.Subnets = saved.ToString(SaveOptions.DisableFormatting);
            return true;
        }

        internal Subnet AddManual(string text)
        {
            string[] p = (text ?? "").Split('/');
            uint ip; int bits;
            if (p.Length != 2 || !Net.TryParse(p[0], out ip) || !int.TryParse(p[1], out bits) || bits < 1 || bits > 31) return null;
            uint mask = uint.MaxValue << (32 - bits);
            var parent = Rows.Where(x => x.Mask < mask && x.Contains(ip)).OrderByDescending(x => x.Mask).FirstOrDefault();
            var r = Add(ip, mask, home.Gateway, home, Manual);
            if (r == null) return null;
            r.Manual = true;
            neighbors.TryGetValue(r.Gateway, out r.Macs);
            if (parent != null) { r.Gateway = parent.Gateway; r.Interface = parent.Interface; r.Vpn = parent.Vpn; r.Macs = parent.Macs; }
            return r;
        }

        internal Subnet Add(uint ip, uint mask, uint via, Adapter by, string source)
        {
            if (mask == 0 || mask == uint.MaxValue || (~mask & (~mask + 1)) != 0) return null;
            uint net = ip & mask;
            int bits = Net.Bits(mask);
            if (!(bits >= 8 && net >> 24 == 10 || bits >= 12 && net >> 20 == 0xac1 ||
                  bits >= 16 && net >> 16 == 0xc0a8 || bits >= 10 && net >> 22 == 0x191)) return null;
            if (local.Any(a => a.Mask <= mask && a.Contains(net)) || Rows.Any(x => x.Network == net && x.Mask == mask)) return null;
            var r = new Subnet { Network = net, Mask = mask, Interface = by.Name, Gateway = via, Source = source, Vpn = by.Vpn };
            Rows.Add(r); return r;
        }

        static uint Reverse(uint n) { return n >> 24 | (n >> 8 & 0xff00) | (n << 8 & 0xff0000) | n << 24; }
#if LINUX
        void SystemRoutes()
        {
            foreach (string line in File.ReadLines("/proc/net/route")) LinuxRow(line);
        }
#else
        [DllImport("iphlpapi.dll")]
        static extern int GetIpForwardTable(IntPtr table, ref int size, bool sorted);
        void SystemRoutes()
        {
            int size = 0;
            if (GetIpForwardTable(IntPtr.Zero, ref size, false) != 122 || size < 4) return;
            IntPtr table = Marshal.AllocHGlobal(size);
            try
            {
                if (GetIpForwardTable(table, ref size, false) != 0) return;
                // MIB_IPFORWARDROW: 14 DWORD, первые пять - адрес, маска, политика, шлюз и индекс.
                int count = Math.Min(Marshal.ReadInt32(table), (size - 4) / 56);
                for (int i = 0; i < count; i++)
                {
                    IntPtr p = IntPtr.Add(table, 4 + 56 * i);
                    var by = local.FirstOrDefault(a => a.Index == Marshal.ReadInt32(p, 16));
                    if (by == null || Marshal.ReadInt32(p, 20) == 2) continue;
                    Add(Reverse((uint)Marshal.ReadInt32(p)), Reverse((uint)Marshal.ReadInt32(p, 4)),
                        Reverse((uint)Marshal.ReadInt32(p, 12)), by, "Windows");
                }
            }
            finally { Marshal.FreeHGlobal(table); }
        }
#endif
        internal void LinuxRow(string line)
        {
            string[] f = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            uint ip, mask, via, flags;
            if (f.Length < 8 || !Hex(f[1], out ip) || !Hex(f[2], out via) || !Hex(f[7], out mask) ||
                !Hex(f[3], out flags) || (flags & 0x205) != 1) return;
            var by = local.FirstOrDefault(a => a.Name == f[0]);
            if (by != null) Add(Reverse(ip), Reverse(mask), Reverse(via), by, "Linux");
        }
        static bool Hex(string s, out uint n) { return uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n); }

        static uint Address(uint[] k, int start)
        {
            return k[start] << 24 | k[start + 1] << 16 | k[start + 2] << 8 | k[start + 3];
        }
        internal delegate List<KeyValuePair<uint[], Snmp.Val>> Column(string oid);
        static void Walk(Column s, string oid, Action<uint[], Snmp.Val> take)
        {
            try { foreach (var x in s("1.3.6.1.2.1.4." + oid)) take(x.Key, x.Value); }
            catch (SnmpException) { } // Старый и новый MIB могут поддерживаться независимо.
        }
        internal void ReadRouter(Column s, uint gateway, Adapter by)
        {
            Walk(s, "24.4.1.6", (k, v) => {
                if (k.Length == 13 && k.All(b => b <= 255) && (v.Long == 3 || v.Long == 4))
                    Add(Address(k, 0), Address(k, 4), gateway, by, Router);
            });
            Walk(s, "21.1.11", (k, v) => {
                if (k.Length == 4 && k.All(b => b <= 255) && v.Raw.Length == 4)
                    Add(Address(k, 0), (uint)v.Long, gateway, by, Router);
            });
            var macs = new Dictionary<uint, string>();
            Action<uint[], Snmp.Val> neighbor = (k, v) => {
                if (!(k.Length == 5 || k.Length == 7 && k[1] == 1 && k[2] == 4) ||
                    k.Skip(k.Length - 4).Any(b => b > 255) || v.Raw.Length != 6 || (v.Raw[0] & 1) != 0 || v.Raw.All(b => b == 0)) return;
                macs[Address(k, k.Length - 4)] = v.Mac;
            };
            Walk(s, "22.1.2", neighbor);
            Walk(s, "35.1.4", neighbor);
            neighbors[gateway] = macs;
            foreach (var r in Rows.Where(x => x.Gateway == gateway)) r.Macs = macs;
        }
    }
}
