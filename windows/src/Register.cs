// SPDX-License-Identifier: Apache-2.0
// Опись сети для утверждения: что в сети есть, чьё оно, зачем и разрешено ли. Только данные, без окон и печати.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace KdgNetScanner
{
    /// <summary>Решение человека: место ли этому устройству в сети. Чьё оно - отвечает метка, это другой вопрос.</summary>
    internal enum Permission { Undecided, Yes, No }

    /// <summary>Опись одного сканирования. Всё, что попадает на бумагу, лежит в ней самой: правка списка устройств утверждённый документ не меняет.</summary>
    internal sealed class Register
    {
        internal enum Probe { None, Partly, Full }

        internal sealed class Note { public int Port; public bool Important; public string Problem = "", Advice = ""; }

        internal sealed class Entry
        {
            public Seen Seen; public string What = "", Purpose = "", Responsible = "", Place = "", Asset = "";
            public Permission Allowed; public DateTime LastSeen;
            /// <summary>Строка списка, из которой взяты сведения. На диск не пишется.</summary>
            internal Device Source;
            /// <summary>Проверялись ли службы. "Замечаний нет" можно писать, только если проверялись.</summary>
            public Probe Checked; public DateTime CheckedAt; public int[] Ports = new int[0];
            public List<Note> Notes = new List<Note>();
            public bool Online { get { return !Seen.Away; } }
        }

        internal enum Trouble { Stranger, Forbidden, Undecided }
        /// <summary>Was - строка описи; у постороннего устройства её нет.</summary>
        internal sealed class Issue { public Trouble Kind; public Seen Now; public Entry Was; }

        const string Folder = "Registers", Root = "register";
        internal const string NoName = "Укажите, кто утвердил опись.", WrongDay = "Дата утверждения не может быть раньше сканирования и позже сегодняшнего дня.";

        public string Company = "", Network = "", Card = "", Lang = "", Program = "", Scope = "", Gate = "";
        public DateTime When; public uint From, To; public List<int> Asked;
        public List<Entry> Items = new List<Entry>();
        /// <summary>Кто утвердил и какая дата стоит на бумаге. Пусто - ещё не утверждали.</summary>
        public string By = ""; public DateTime On;
        public bool Approved { get { return By != ""; } }

        public int Count(Permission p) { return Items.Count(x => x.Allowed == p); }

        /// <summary>Снимок и список одной и той же сети. Устройства, которые числятся в этой сети, но не ответили, попадают в опись как "не в сети".</summary>
        public static Register Make(Adapter net, Shot shot, IEnumerable<Device> devices, IEnumerable<Switch> switches)
        {
            string id = NetworkData.Id(net);
            if (net == null || shot == null || shot.Network != id || shot.Items.Count == 0) throw new InvalidDataException(Baseline.Scan);
            var r = new Register { Network = id, Card = net.Name, Lang = KdgNetScanner.Lang.Code, Program = App.Version, When = Second(shot.When), From = shot.From, To = shot.To, Scope = shot.Scope, Gate = shot.Gate, Asked = shot.Asked == null ? null : shot.Asked.ToList() };
            var all = devices.ToList(); var recent = (switches ?? new Switch[0]).ToList(); var taken = new HashSet<Device>();
            foreach (Seen s in shot.Items)
            {
                Device d = all.FirstOrDefault(x => x.Ip == s.Ip && x.Mac == s.Mac && x.Remote == s.Remote); if (d == null && s.Mac != "") { var kin = all.Where(x => x.Mac == s.Mac && x.Remote == s.Remote).Take(2).ToList(); if (kin.Count == 1) d = kin[0]; }      // после скана устройство сменило адрес
                if (d != null) taken.Add(d);
                Entry made = Row(s, d ?? new Device { Ip = s.Ip, Mac = s.Mac, CustomName = s.Name, LastSeen = shot.When }, d != null, recent, shot.When); made.Source = d; r.Items.Add(made);
            }
            var here = new HashSet<string>(shot.Items.Select(x => x.Mac).Where(x => x != ""));
            foreach (Device d in all.Where(x => !taken.Contains(x) && !x.Remote && x.LastNetwork == id && x.FirstSeen <= shot.When && x.Ip >= shot.From && x.Ip <= shot.To && !here.Contains(x.Mac) && !shot.Items.Any(s => x.Mac == "" && s.Ip == x.Ip)).OrderBy(x => x.Ip))
                { Entry made = Row(new Seen { Away = true, Ip = d.Ip, Mac = d.Mac, Name = d.CustomName, Host = d.HostName, Kind = d.Firm, Link = Kind.Link(d), Ports = d.Probed > shot.When ? new List<int>() : d.Ports.ToList() }, d, true, new List<Switch>(), shot.When); made.Source = d; r.Items.Add(made); }
            return r;
        }

        static Entry Row(Seen s, Device d, bool known, List<Switch> recent, DateTime scan)
        {
            if (known) s = new Seen { Away = s.Away, Ip = s.Ip, Remote = s.Remote, Mac = s.Mac, Name = s.Name, Host = s.Host, Kind = d.Firm, Link = s.Link, Ports = s.Ports, Services = s.Services };      // что это - по нынешнему списку: человек мог ответить после сканирования
            var e = new Entry { Seen = new Seen { Away = s.Away, Ip = s.Ip, Remote = s.Remote, Mac = s.Mac, Name = Plain(d.CustomName), Host = Plain(s.Host), Kind = s.Kind, Link = s.Link, Ports = s.Ports.ToList(), Services = s.Services == null ? null : s.Services.ToList() },
                What = Plain(KdgNetScanner.Lang.T(s.What)), Purpose = Plain(d.Purpose), Responsible = Plain(d.Responsible), Place = Plain(d.Place), Asset = Plain(d.Asset), Allowed = d.Allowed, LastSeen = Second(d.LastSeen) };
            if (s.Away && e.LastSeen > Second(scan)) e.LastSeen = DateTime.MinValue;      // ответило уже после этого скана: когда отвечало до него, неизвестно
            if (s.Away) return e;      // прежняя проверка - о прошлом, в опись этого дня не идёт
            if (e.LastSeen > Second(scan)) e.LastSeen = Second(scan);
            if (d.Ip != s.Ip) return e;
            // Проверка другого дня в опись этого дня не идёт
            if (Security.Current(d) && d.Check.Asked != null && d.Check.When.Date == scan.Date)
            {
                e.Ports = d.Check.Asked.Distinct().OrderBy(p => p).ToArray(); e.CheckedAt = Second(d.Check.Added > d.Check.When ? d.Check.Added : d.Check.When);
                e.Checked = d.Check.Paged && Case.OddPorts.All(e.Ports.Contains) ? Probe.Full : Probe.Partly;
            }
            foreach (Finding f in Security.ForDevice(d, recent).Where(x => x.When.Date == scan.Date)) e.Notes.Add(new Note { Port = f.Port, Important = f.Important, Problem = Plain(f.Problem + " " + f.Risk), Advice = Plain(f.Advice) });
            return e;
        }

        static string Plain(string s) { return Store.Clean(s).Replace("\u200E", "").Replace("\u200F", "").Trim(); }
        static DateTime Second(DateTime t) { return new DateTime(t.Ticks - t.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified); }

        /// <summary>Номер на каждом листе: день сканирования и отпечаток содержимого. Другое содержимое - другой номер, поэтому бумага сверяется с тем, что лежит в программе.</summary>
        public string Number
        {
            get
            {
                using (var hash = SHA256.Create())
                {
                    string h = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Body().ToString(SaveOptions.DisableFormatting)))).Replace("-", "");
                    return When.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " / " + h.Substring(0, 4) + "-" + h.Substring(4, 4);
                }
            }
        }

        static string Day(DateTime t) { return t.ToString("s", CultureInfo.InvariantCulture); }
        static string List(IEnumerable<int> l) { return string.Join(", ", l.Select(x => x.ToString(CultureInfo.InvariantCulture))); }
        static XAttribute Some(string name, string value) { return value == "" ? null : new XAttribute(name, value); }

        XElement Body()
        {
            var root = new XElement(Root, new XAttribute("version", 1), Some("company", Store.Clean(Company)), new XAttribute("network", Network), new XAttribute("card", Store.Clean(Card)), new XAttribute("lang", Lang), new XAttribute("program", Program), new XAttribute("when", Day(When)),
                new XAttribute("from", Net.ToText(From)), new XAttribute("to", Net.ToText(To)), Some("scope", Scope), Some("router", Gate), Asked == null ? null : new XAttribute("asked", List(Asked)));
            foreach (Entry e in Items)
            {
                var x = new XElement("device", new XAttribute("ip", e.Seen.IpText), e.Seen.Remote ? new XAttribute("remote", 1) : null, e.Seen.Away ? new XAttribute("away", 1) : null, Some("mac", e.Seen.Mac), Some("name", Store.Clean(e.Seen.Name)), Some("host", Store.Clean(e.Seen.Host)),
                    Some("kind", Store.Clean(e.Seen.Kind)), Some("link", Store.Clean(e.Seen.Link)), new XAttribute("ports", List(e.Seen.Ports)), e.Seen.Services == null ? null : new XAttribute("services", Store.Clean(string.Join(",", e.Seen.Services))),
                    Some("what", e.What), Some("purpose", e.Purpose), Some("responsible", e.Responsible), Some("place", e.Place), Some("asset", e.Asset),
                    e.Allowed == Permission.Undecided ? null : new XAttribute("allowed", e.Allowed == Permission.Yes ? "yes" : "no"), new XAttribute("seen", Day(e.LastSeen)));
                if (e.Checked != Probe.None) x.Add(new XAttribute("checked", e.Checked == Probe.Full ? "full" : "partly"), new XAttribute("checkedAt", Day(e.CheckedAt)), new XAttribute("checkedPorts", List(e.Ports)));
                foreach (Note n in e.Notes) x.Add(new XElement("note", new XAttribute("port", n.Port), n.Important ? new XAttribute("important", 1) : null, new XAttribute("problem", n.Problem), new XAttribute("advice", n.Advice)));
                root.Add(x);
            }
            return root;
        }

        static string Dir(string network) { return Path.Combine(Place.Dir, Folder, network); }
        static string FileFor(string network, string number) { return Path.Combine(Dir(network), number.Replace(" / ", " ") + ".xml"); }

        /// <summary>Повторная запись той же описи отметку об утверждении не стирает.</summary>
        public void Save()
        {
            string number = Number;
            Store.Change(FileFor(Network, number), Root, old =>
            {
                Register was = old == null ? null : Read(old.Root);
                if (was == null || was.Number != number || !was.Approved) { XDocument spare = Store.Parse(Store.Bytes(FileFor(Network, number) + ".bak"), Root); was = spare == null ? null : Read(spare.Root); }      // основной файл правлен мимо программы или запись утверждения оборвалась: отметка могла уцелеть в запасном
                if (was != null && was.Number == number && was.Approved && !Approved) { By = was.By; On = was.On; }
                XElement x = Body(); x.Add(new XAttribute("number", number)); if (Approved) x.Add(new XAttribute("by", By), new XAttribute("on", Day(On)));
                return new XDocument(x);
            });
        }

        static string Attr(XElement e, string n) { return (string)e.Attribute(n) ?? ""; }
        static DateTime Time(XElement e, string n) { return DateTime.ParseExact(Attr(e, n), "s", CultureInfo.InvariantCulture, DateTimeStyles.None); }
        static List<int> Numbers(string s) { return s.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => int.Parse(x, NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture)).ToList(); }
        static uint Address(XElement e, string n) { uint ip; if (!Net.TryParse(Attr(e, n), out ip)) throw new FormatException(n); return ip; }

        /// <summary>null - не опись, испорчена или правлена мимо программы: номер должен сойтись с содержимым.</summary>
        static Register Read(XElement x)
        {
            if (x.Name != Root || Attr(x, "version") != "1") return null;
            try
            {
                var r = new Register { Company = Attr(x, "company"), Network = Attr(x, "network"), Card = Attr(x, "card"), Lang = Attr(x, "lang"), Program = Attr(x, "program"), When = Time(x, "when"), From = Address(x, "from"), To = Address(x, "to"), Scope = Attr(x, "scope"), Gate = Attr(x, "router"),
                    Asked = x.Attribute("asked") == null ? null : Numbers(Attr(x, "asked")), By = Attr(x, "by") };
                if (r.By != "") r.On = Time(x, "on");
                foreach (XElement e in x.Elements("device"))
                {
                    string allowed = Attr(e, "allowed"), check = Attr(e, "checked");
                    var d = new Entry { What = Attr(e, "what"), Purpose = Attr(e, "purpose"), Responsible = Attr(e, "responsible"), Place = Attr(e, "place"), Asset = Attr(e, "asset"), LastSeen = Time(e, "seen"),
                        Allowed = allowed == "yes" ? Permission.Yes : allowed == "no" ? Permission.No : Permission.Undecided, Checked = check == "full" ? Probe.Full : check == "partly" ? Probe.Partly : Probe.None,
                        Seen = new Seen { Ip = Address(e, "ip"), Remote = Attr(e, "remote") == "1", Away = Attr(e, "away") == "1", Mac = Attr(e, "mac"), Name = Attr(e, "name"), Host = Attr(e, "host"), Kind = Attr(e, "kind"), Link = Attr(e, "link"), Ports = Numbers(Attr(e, "ports")),
                            Services = e.Attribute("services") == null ? null : Attr(e, "services").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList() } };
                    if (d.Checked != Probe.None) { d.CheckedAt = Time(e, "checkedAt"); d.Ports = Numbers(Attr(e, "checkedPorts")).ToArray(); }
                    foreach (XElement n in e.Elements("note")) d.Notes.Add(new Note { Port = Numbers(Attr(n, "port")).Single(), Important = Attr(n, "important") == "1", Problem = Attr(n, "problem"), Advice = Attr(n, "advice") });
                    r.Items.Add(d);
                }
                return r.Items.Count > 0 && r.Number == Attr(x, "number") ? r : null;
            }
            catch (FormatException) { return null; } catch (OverflowException) { return null; } catch (InvalidOperationException) { return null; }
        }

        static Register Open(string path)
        {
            // Основной файл испорчен или правлен - годится запасной, если он цел
            foreach (string file in new[] { path, path + ".bak" })
            {
                XDocument d = Store.Parse(Store.Bytes(file), Root); Register r = d == null ? null : Read(d.Root);
                if (r != null && FileFor(r.Network, r.Number).Equals(path, StringComparison.OrdinalIgnoreCase)) return r;
            }
            return null;
        }

        /// <summary>Все исправные описи этой сети, новые сверху.</summary>
        public static List<Register> All(Adapter net)
        {
            string dir = Dir(NetworkData.Id(net)); if (net == null || !Directory.Exists(dir)) return new List<Register>();
            return Directory.GetFiles(dir, "*.xml").Concat(Directory.GetFiles(dir, "*.xml.bak").Select(x => x.Substring(0, x.Length - 4))).Distinct(StringComparer.OrdinalIgnoreCase).Select(Open).Where(r => r != null).OrderByDescending(r => r.When).ToList();
        }

        /// <summary>Опись подписали на бумаге: с этого момента она и есть эталон сети. day - дата на бумаге. null - готово, иначе что исправить.</summary>
        public string Approve(Adapter net, string who, DateTime day, DateTime today)
        {
            who = Plain(new string((who ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray())); if (who.Length > 100) who = who.Substring(0, 100).Trim();
            if (who == "") return NoName;
            if (day.Date < When.Date || day.Date > today.Date) return WrongDay;
            if (NetworkData.Id(net) != Network) return Baseline.Wrong;
            string by = By; DateTime on = On;
            try
            {
                By = who; On = day.Date; Save();
                Baseline.Save(net, Shot(true));      // не удалось - отметка в самой описи осталась, повтор её не испортит
            }
            catch (Exception) { By = by; On = on; throw; }
            return null;
        }

        /// <summary>Снимок для эталона. Он из самой описи, а не из свежего скана: между печатью и подписью проходят дни.</summary>
        internal Shot Shot(bool approved)
        {
            return new Shot { Network = Network, When = When, From = From, To = To, Scope = Scope, Gate = Gate, Asked = Asked, Items = Items.Select(x => x.Seen).ToList(),
                Register = approved ? Number : "", By = approved ? By : "", On = approved ? On : DateTime.MinValue };
        }

        /// <summary>Действующая опись этой сети: та, что стала эталоном. null - эталона нет или его никто не утверждал.</summary>
        public static Register Current(Adapter net)
        {
            Shot s = Baseline.Load(net); if (s == null || s.Register == "") return null;
            Register r = Open(FileFor(s.Network, s.Register)); if (r == null) throw new InvalidDataException(KdgNetScanner.Lang.T(Baseline.Broken));
            if (s.By != "") { r.By = s.By; r.On = s.On; }      // кто и когда утвердил, решает эталон: в файле описи эти слова в номер не входят
            return r;
        }

        /// <summary>Чего не должно быть в сети сейчас. Запрещённое показываем, пока оно в сети: утверждение описи его не узаконило.</summary>
        public List<Issue> Review(Shot now)
        {
            var l = new List<Issue>(); if (now == null || now.Network != Network) return l;
            foreach (Diff d in Diff.Find(Shot(false), now))
            {
                if (d.Now == null) continue;
                Entry e = d.Kind == Change.New ? null : Items.FirstOrDefault(x => x.Seen == d.Was);
                if (e != null && (e.Seen.Mac != "" && d.Now.Mac != "" ? e.Seen.Mac != d.Now.Mac : e.Seen.Ip != d.Now.Ip)) e = null;      // совпало только имя: чужой "iPhone" разрешения не наследует
                if (e == null) l.Add(new Issue { Kind = Trouble.Stranger, Now = d.Now });
                else if (e.Allowed != Permission.Yes) l.Add(new Issue { Kind = e.Allowed == Permission.No ? Trouble.Forbidden : Trouble.Undecided, Now = d.Now, Was = e });
            }
            return l.OrderBy(x => (int)x.Kind).ThenBy(x => x.Now.Ip).ToList();
        }
    }
}
