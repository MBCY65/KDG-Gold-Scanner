// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace KdgNetScanner
{
    internal sealed class Reservation
    {
        public uint Ip;
        public string Purpose, Comment;
    }

    internal sealed class AddressRow
    {
        public uint Ip;
        public bool Busy, Conflict, Gateway, Boundary, Checked;
        public bool? Dhcp;
        public DateTime Last;
        public string Who = "", LastWho = "";
        public Reservation Reserve;

        public string[] Cells()
        {
            var status = new List<string>();
            if (Conflict) status.Add("[!] " + Lang.T(IpPlan.ClashText));
            if (Boundary) status.Add(Lang.T(IpPlan.Edge));
            if (Gateway) status.Add(Lang.T("Роутер"));
            if (Busy) status.Add(Lang.T(IpPlan.Occupied));
            else if (!Boundary) status.Add(Lang.T(Checked ? IpPlan.Silent : "ещё не проверено"));
            if (Last != DateTime.MinValue && !Busy) status.Add(Lang.T(IpPlan.SeenBefore));
            if (Reserve != null) status.Add(Lang.T(IpPlan.Reserved));
            return new[] { Net.ToText(Ip), string.Join(Lang.Comma, status.ToArray()), Who,
                Last == DateTime.MinValue ? "" : Dates.Exact(Last), LastWho,
                !Dhcp.HasValue ? "?" : Lang.T(Dhcp.Value ? "Да" : "Нет"),
                Reserve == null ? "" : Reserve.Purpose, Reserve == null ? "" : Reserve.Comment };
        }
    }

    internal sealed class IpPlan
    {
        public const string Title = "План IP-адресов", SuggestText = "Предложить свободный адрес";
        public const string Occupied = "Занят сейчас", Silent = "Молчит", SeenBefore = "Встречался раньше", Reserved = "Зарезервирован";
        public const string Edge = "Служебный адрес", ClashText = "Конфликт IP", Purpose = "Для чего", Previous = "Кто отвечал";
        public const string Unknown = "Диапазон DHCP неизвестен.", Caution = "Молчит - не значит свободен. Перед назначением проверьте адрес и DHCP на роутере.";
        public const string Add = "Сохранить резерв", Delete = "Удалить резерв", None = "Среди проверенных адресов подходящих нет.";
        public static readonly string[] Heads = { "Адрес", "Состояние", "Устройство", "Последний раз в сети", Previous, "DHCP", Purpose, "Комментарий" };
        const int QuietDays = 30;
        readonly Adapter net;
        readonly string file;
        readonly Dictionary<uint, AddressRow> known = new Dictionary<uint, AddressRow>();
        readonly HashSet<uint> scanned;
        readonly uint? poolStart, poolEnd;

        public string NoSuggestion { get { return scanned.Count == 0 ? Baseline.Scan : None; } }

        public string Info
        {
            get
            {
                return NetworkData.Label(net) + "    " + Net.ToText(net.From) + " - " + Net.ToText(net.To) + "    " +
                    (poolStart.HasValue ? "DHCP " + Net.ToText(poolStart.Value) + " - " + Net.ToText(poolEnd.Value) : Lang.T(Unknown)) +
                    "\n" + Lang.T(Caution);
            }
        }

        static string Who(string name, string host, string mac)
        {
            return string.Join("  ", new[] { name, host, Macs.Show(mac) }.Where(s => !string.IsNullOrEmpty(s)).Distinct().ToArray());
        }

        public IpPlan(Adapter net, IEnumerable<Device> devices, IEnumerable<uint> checkedIps,
            IEnumerable<string> alarms, uint? firstDhcp = null, uint? lastDhcp = null)
        {
            this.net = net;
            file = NetworkData.FileFor(net, "Plans");
            scanned = new HashSet<uint>(checkedIps.Where(net.Contains));
            if (firstDhcp.HasValue && firstDhcp <= lastDhcp) { poolStart = firstDhcp; poolEnd = lastDhcp; }
            string key = NetworkData.Id(net);
            foreach (Shot shot in Shot.All().Concat(new[] { Baseline.Load(net) }).Where(s => s != null && s.Network == key))
                foreach (Seen d in shot.Items.Where(d => !d.Remote && net.Contains(d.Ip)))
                {
                    AddressRow row = Remember(d.Ip);
                    if (shot.When > row.Last) { row.Last = shot.When; row.LastWho = Who(d.Name, d.Host, d.Mac); }
                }
            foreach (Device d in devices.Where(x => !x.Remote && net.Contains(x.Ip) && (x.LastNetwork == key || x.LastNetwork == "" && x.Online)))
            {
                AddressRow row = Remember(d.Ip);
                string name = Who(d.CustomName, d.HostName, d.Mac);
                if (d.Online)
                {
                    if (row.Busy && name != row.Who) row.Conflict = true;
                    row.Busy = true;
                    row.Who = row.Who == "" ? name : row.Who + " / " + name;
                }
                if (d.LastSeen > row.Last) { row.Last = d.LastSeen; row.LastWho = name; }
            }
            Remember(net.Ip).Busy = true;
            foreach (string alarm in alarms)
            {
                uint ip;
                if (alarm.StartsWith("ip", StringComparison.Ordinal) && uint.TryParse(alarm.Substring(2), out ip) && net.Contains(ip))
                    Remember(ip).Conflict = true;
            }
            XDocument doc = Store.Good(file, "plan");
            if (doc == null && (File.Exists(file) || File.Exists(file + ".bak"))) throw new InvalidDataException(Lang.T(Baseline.Broken));
            if (doc != null) Read(doc);
        }

        void Read(XDocument doc)
        {
            foreach (AddressRow row in known.Values) row.Reserve = null;
            foreach (XElement item in doc.Root.Elements("reserve"))
            {
                uint ip;
                if (!Net.TryParse((string)item.Attribute("ip") ?? "", out ip) || !net.Contains(ip) || net.Service(ip))
                    throw new InvalidDataException(Lang.T(Baseline.Broken));
                Remember(ip).Reserve = new Reservation { Ip = ip, Purpose = (string)item.Attribute("purpose") ?? "", Comment = (string)item.Attribute("comment") ?? "" };
            }
        }

        AddressRow Remember(uint ip)
        {
            AddressRow row = At(ip);
            known[ip] = row;
            return row;
        }

        public AddressRow At(uint ip)
        {
            if (!net.Contains(ip)) throw new ArgumentOutOfRangeException("ip");
            AddressRow row;
            if (known.TryGetValue(ip, out row)) return row;
            return new AddressRow { Ip = ip, Checked = scanned.Contains(ip), Gateway = ip == net.Gateway && net.Gateway != 0,
                Boundary = net.Service(ip), Dhcp = poolStart.HasValue ? (bool?)(ip >= poolStart && ip <= poolEnd) : null };
        }

        public void Change(uint ip, string purpose, string comment)
        {
            if (At(ip).Boundary) throw new ArgumentException(Lang.T(Edge));
            string address = Net.ToText(ip);
            XDocument updated = null;
            Store.Change(file, "plan", doc =>
            {
                updated = doc ?? new XDocument(new XElement("plan"));
                updated.Root.Elements("reserve").Where(x => (string)x.Attribute("ip") == address).Remove();
                if (purpose != null) updated.Root.Add(new XElement("reserve", new XAttribute("ip", address),
                    new XAttribute("purpose", Store.Clean(purpose.Trim())), new XAttribute("comment", Store.Clean((comment ?? "").Trim()))));
                return updated;
            });
            Read(updated);
        }

        public uint? Suggest(DateTime now)
        {
            DateTime cutoff = now.AddDays(-QuietDays);
            return scanned.Select(At).Where(r => !r.Busy && !r.Conflict && !r.Gateway && !r.Boundary &&
                r.Ip != net.From && r.Ip != net.To && r.Ip != net.Dhcp && r.Reserve == null && r.Dhcp != true &&
                r.Last <= cutoff).OrderBy(r => r.Last).ThenBy(r => r.Ip).Select(r => (uint?)r.Ip).FirstOrDefault();
        }

        // Для больших сетей строим только одну страницу. Число адресов /0 не помещается в uint.
        public int Pages { get { return (int)((net.To - net.From) / 256) + 1; } }
        public int PageOf(uint ip) { return (int)((ip - net.From) / 256); }
        public int Home { get { return PageOf(net.Ip); } }
        public List<AddressRow> Page(int page)
        {
            if (page < 0 || page >= Pages) throw new ArgumentOutOfRangeException("page");
            uint start = net.From + (uint)page * 256;
            return Enumerable.Range(0, 1 + (int)Math.Min(255u, net.To - start)).Select(i => At(start + (uint)i)).ToList();
        }
    }
}
