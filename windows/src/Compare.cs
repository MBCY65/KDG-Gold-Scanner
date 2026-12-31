// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Сравнение сканирований. Каждое полное сканирование сохраняется само в отдельный файл, имя файла - дата и время.
// В окне сравнения можно выбрать любые два: новые, пропавшие и изменившиеся устройства выделены цветом и словом.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    /// <summary>Что было видно об одном устройстве в одном сканировании.</summary>
    public class Seen
    {
        public uint Ip; public bool Remote;
        /// <summary>Числится в утверждённой описи, но в тот день не отвечало: не новое, когда появится, и не пропавшее, пока молчит.</summary>
        public bool Away;
        public string Mac = "", Name = "", Host = "", Kind = "", Link = ""; public List<int> Ports = new List<int>();
        public List<string> Services;
        public string IpText { get { return Net.ToText(Ip); } }
        /// <summary>Вид для показа. До 1.42.1 у неизвестного устройства на его месте записан способ подключения.</summary>
        public string What { get { return Kind == "" || Kind == Link ? KdgNetScanner.Kind.Unknown : KdgNetScanner.Kind.Up(Kind); } }
        // "MY-NAS" и "MY-NAS.local" - одно и то же имя, полученное двумя способами
        public string Plain { get { return Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? Host.Substring(0, Host.Length - 6) : Host; } }
    }

    /// <summary>Одно сохранённое сканирование.</summary>
    public class Shot
    {
        /// <summary>Сколько последних снимков хранить для каждой сети: частые сканирования дома не вытеснят снимки офиса. Выбирает человек.</summary>
        public static int Keep = 20;
        /// <summary>Настройки не прочитались, и сколько хранить, неизвестно: ничего не удаляем.</summary>
        public static bool Hold;
        const int Most = 500;      // всех вместе: сетей может быть много
        public string Network = "";
        public DateTime When; public uint From, To; public string Scope = "", Gate = ""; public List<Seen> Items = new List<Seen>(); public string Path = "";
        /// <summary>Эталон из утверждённой описи: её номер, кто утвердил и дата на бумаге. У обычного снимка пусто.</summary>
        public string Register = "", By = ""; public DateTime On;
        /// <summary>Какие порты проверялись; null - снимок старый, неизвестно.</summary>
        public List<int> Asked;
        public static string Dir { get { return System.IO.Path.Combine(Place.Dir, "Scans"); } }
        const string Stamp = "yyyy-MM-dd HH-mm-ss";
        public const string Mask = "????-??-?? ??-??-??.xml";

        public Shot() { }
        public Shot(IEnumerable<Device> devices, uint from, uint to, uint gateway, List<int> ports, string scope = "")
        {
            Scope = scope; Asked = ports; When = DateTime.Now; From = from; To = to;
            foreach (Device d in devices.Where(x => x.Online && (x.Remote || x.Ip >= from && x.Ip <= to)).OrderBy(x => x.Ip))
                Items.Add(new Seen { Ip = d.Ip, Remote = d.Remote, Mac = d.Mac, Name = d.CustomName, Host = d.HostName, Kind = d.Firm, Link = KdgNetScanner.Kind.Link(d), Ports = d.Ports.ToList(),
                    Services = d.ScanServices == null ? null : d.ScanServices.OrderBy(x => x, StringComparer.Ordinal).ToList() });
            Seen g = gateway == 0 ? null : Items.FirstOrDefault(x => x.Ip == gateway); if (g != null) Gate = g.Mac;
        }

        internal XDocument Document(string network)
        {
            var root = new XElement("scan", new XAttribute("version", 2), new XAttribute("network", network), new XAttribute("when", When.ToString("s", CultureInfo.InvariantCulture)), new XAttribute("from", Net.ToText(From)), new XAttribute("to", Net.ToText(To)), new XAttribute("router", Gate), new XAttribute("scope", Scope));
            if (Register != "") root.Add(new XAttribute("register", Register), new XAttribute("by", Store.Clean(By)), new XAttribute("on", On.ToString("s", CultureInfo.InvariantCulture)));
            if (Asked != null) root.Add(new XAttribute("asked", string.Join(", ", Asked.Select(p => p.ToString()).ToArray())));
            foreach (Seen s in Items)
                root.Add(new XElement("device", new XAttribute("ip", s.IpText), s.Remote ? new XAttribute("remote", 1) : null, s.Away ? new XAttribute("away", 1) : null, new XAttribute("mac", s.Mac), new XAttribute("name", Store.Clean(s.Name)), new XAttribute("host", Store.Clean(s.Host)),
                    s.Services == null ? null : new XAttribute("services", Store.Clean(string.Join(",", s.Services.ToArray()))),
                    new XAttribute("kind", Store.Clean(s.Kind)), new XAttribute("link", s.Link), new XAttribute("ports", string.Join(", ", s.Ports.Select(p => p.ToString()).ToArray()))));
            return new XDocument(root);
        }

        public void Save()
        {
            if (Items.Count == 0) return;
            XDocument doc = Document(Network);
            Directory.CreateDirectory(Dir);
            for (DateTime t = When; ; t = t.AddSeconds(1))      // снимок другой копии программы за ту же секунду не затираем
            {
                Path = System.IO.Path.Combine(Dir, t.ToString(Stamp, CultureInfo.InvariantCulture) + ".xml");
                FileStream w;
                try { w = new FileStream(Path, FileMode.CreateNew, FileAccess.Write); }
                catch (IOException) { if (!File.Exists(Path) || (t - When).TotalSeconds > 60) throw; continue; }
                // Место кончилось посреди записи: недописанный снимок не оставляем
                try { using (w) doc.Save(w); break; }
                catch (Exception) { try { File.Delete(Path); } catch (IOException) { } catch (UnauthorizedAccessException) { } throw; }
            }
            Trim();
        }

        /// <summary>Все исправные снимки, новые сверху.</summary>
        public static List<Shot> All() { return Files().Select(f => Load(f)).Where(s => s != null).ToList(); }
        /// <summary>Лишние снимки; на входе новые сверху.</summary>
        public static List<Shot> Extra(List<Shot> l, int keep)
        {
            var stay = new List<Shot>(); var r = new List<Shot>();
            foreach (Shot s in l) if (stay.Count < Most && stay.Count(x => x.Same(s)) < keep) stay.Add(s); else r.Add(s);
            return r;
        }
        /// <summary>Удалить лишние. Занятый файл не беда: уйдёт в следующий раз.</summary>
        public static void Trim()
        {
            if (Hold) return; int keep = Settings.Kept(); if (keep == int.MaxValue) return; if (keep == 0) keep = Keep;
            foreach (Shot s in Extra(All(), keep)) try { File.Delete(s.Path); } catch (IOException ex) { Debug.WriteLine(ex.Message); } catch (UnauthorizedAccessException ex) { Debug.WriteLine(ex.Message); }
        }

        /// <summary>Сохранённые файлы, новые сверху.</summary>
        public static List<string> Files()
        {
            if (!Directory.Exists(Dir)) return new List<string>();
            return Directory.GetFiles(Dir, Mask).OrderByDescending(x => x, StringComparer.Ordinal).ToList();
        }

        static string Attr(XElement e, string n) { XAttribute a = e.Attribute(n); return a == null ? "" : a.Value; }
        /// <summary>null, если это не файл сканирования или он испорчен.</summary>
        public static Shot Load(string path)
        {
            XElement r;
            try { r = Store.Open(path).Root; }
            catch (XmlException) { return null; } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
            return Read(r, path);
        }

        internal static Shot Read(XElement r, string path)
        {
            var s = new Shot { Network = Attr(r, "network"), Path = path, Scope = Attr(r, "scope"), Gate = Attr(r, "router") };
            if (r.Name != "scan" || !Net.TryParse(Attr(r, "from"), out s.From) || !Net.TryParse(Attr(r, "to"), out s.To) || !DateTime.TryParse(Attr(r, "when"), CultureInfo.InvariantCulture, DateTimeStyles.None, out s.When)) return null;
            DateTime on; if (Attr(r, "by") != "" && DateTime.TryParse(Attr(r, "on"), CultureInfo.InvariantCulture, DateTimeStyles.None, out on)) { s.Register = Attr(r, "register"); s.By = Attr(r, "by"); s.On = on; }
            List<int> all; if (r.Attribute("asked") != null && Settings.TryPorts(Attr(r, "asked"), out all)) s.Asked = all;      // до 1.32.0 порты не записывались: неизвестно - это не "ни одного"
            foreach (XElement e in r.Elements("device"))
            {
                var d = new Seen { Remote = Attr(e, "remote") == "1", Away = Attr(e, "away") == "1", Mac = Attr(e, "mac"), Name = Attr(e, "name"), Host = Attr(e, "host"), Kind = Attr(e, "kind"), Link = Attr(e, "link") }; List<int> p;
                if (!Net.TryParse(Attr(e, "ip"), out d.Ip)) continue;
                if (e.Attribute("services") != null) d.Services = Attr(e, "services").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                if (Settings.TryPorts(Attr(e, "ports"), out p)) d.Ports = p;
                s.Items.Add(d);
            }
            return s;
        }

        public string Title { get { return Dates.Exact(When) + ", " + Net.ToText(From) + " - " + Net.ToText(To) + (Scope == "" ? "" : " + " + Scope) + ", устройств: " + Items.Count; } }
        /// <summary>Та же сеть: тот же диапазон и тот же роутер. Одинаковые адреса бывают и дома, и в офисе.</summary>
        public bool Same(Shot o) { return (Network == "" || o.Network == "" || Network == o.Network) && Scope == o.Scope && From == o.From && To == o.To && (Gate == "" || o.Gate == "" || Gate == o.Gate); }
    }

    public enum Change { New, Gone, Changed, Same }
    public class Diff
    {
        public Change Kind; public Seen Was, Now; public string Text = "";
        public string Description { get { return string.Join("; ", Text.Split(new[] { "; " }, StringSplitOptions.None).Select(Lang.T).ToArray()); } }
        public Seen Any { get { return Now ?? Was; } }

        /// <summary>Что из-за старого снимка сравнить нельзя; пусто - сравнивается всё.</summary>
        public static string Blind(Shot was, Shot now)
        {
            if (was.Asked != null && now.Asked != null) return "";
            return "\n" + (was.Asked == null && now.Asked == null ? "Оба снимка сделаны версией до 1.32.0: какие порты она проверяла, не записано, поэтому порты не сравниваются." : was.Asked == null ? "Первый снимок сделан версией до 1.32.0: какие порты она проверяла, не записано, поэтому об открывшихся портах не сказано." : "Второй снимок сделан версией до 1.32.0: какие порты она проверяла, не записано, поэтому о закрывшихся портах не сказано.");
        }

        public static List<Diff> Find(Shot was, Shot now)
        {
            var a = was.Items.ToList(); var b = now.Items.ToList(); var l = new List<Diff>();
            // Набор портов в настройках могли поменять: о непроверенном порте ничего не говорим
            // Открывшийся порт должен был проверяться раньше, закрывшийся - сейчас. В снимке до 1.32.0 этого не записано, и окно говорит об этом (Blind)
            Action<Func<Seen, Seen, bool>> pair = same =>
            {
                foreach (Seen x in b.ToList()) { Seen y = a.FirstOrDefault(z => same(z, x)); if (y == null) continue; a.Remove(y); b.Remove(x); l.Add(new Diff { Was = y, Now = x }); }
            };
            pair((x, y) => x.Mac != "" && x.Mac == y.Mac && x.Ip == y.Ip);
            pair((x, y) => x.Mac != "" && x.Mac == y.Mac);
            pair((x, y) => (x.Mac == "" || y.Mac == "") && x.Ip == y.Ip);
            // MAC другой, а имя в сети то же: телефон сменил случайный адрес или в компьютере другая сетевая карта.
            // Имя должно быть одно на всю сеть: "android" или "iPhone" бывает сразу у нескольких
            pair((x, y) => x.Plain != "" && string.Equals(x.Plain, y.Plain, StringComparison.OrdinalIgnoreCase) && Once(was, x.Plain) && Once(now, y.Plain));
            foreach (Diff d in l) { d.Text = Tell(d.Was, d.Now, was.Asked, now.Asked); d.Kind = d.Text == "" ? Change.Same : Change.Changed; }
            // Одна сетевая карта с двумя адресами: устройство не новое и не пропавшее, изменился только адрес
            foreach (Seen x in b)
            {
                Seen o = x.Mac == "" ? null : was.Items.FirstOrDefault(z => z.Mac == x.Mac);
                if (o != null)
                    l.Add(new Diff { Kind = Change.Changed, Now = x, Was = o, Text = "у того же устройства появился ещё один адрес" });
                else
                {
                    // IP мог перейти другому устройству. Сохраняем "новое" и показываем прежний MAC.
                    Seen previous = was.Items.FirstOrDefault(z => z.Ip == x.Ip && z.Mac != "");
                    l.Add(new Diff { Kind = Change.New, Now = x, Text = previous == null || x.Mac == "" ? "" : "MAC был " + Macs.Show(previous.Mac) });
                }
            }
            foreach (Seen x in a.Where(z => !z.Away)) { Seen o = x.Mac == "" ? null : now.Items.FirstOrDefault(z => z.Mac == x.Mac); l.Add(o == null ? new Diff { Kind = Change.Gone, Was = x } : new Diff { Kind = Change.Changed, Was = x, Text = "этого адреса больше нет, само устройство в сети: " + o.IpText }); }
            return l.OrderBy(d => (int)d.Kind).ThenBy(d => d.Any.Ip).ToList();
        }
        static bool Once(Shot s, string host) { return s.Items.Count(x => string.Equals(x.Plain, host, StringComparison.OrdinalIgnoreCase)) == 1; }

        static string Tell(Seen a, Seen b, List<int> first, List<int> second)
        {
            var t = new List<string>();
            if (a.Ip != b.Ip) t.Add("адрес был " + a.IpText);
            if (a.Mac != b.Mac && a.Mac != "" && b.Mac != "") t.Add("MAC был " + Macs.Show(a.Mac));
            // Пустое имя значит лишь, что устройство в этот раз не ответило
            if (a.Plain != "" && b.Plain != "" && !string.Equals(a.Plain, b.Plain, StringComparison.OrdinalIgnoreCase)) t.Add("имя в сети было " + a.Host);
            // За шлюзом TCP проверяется только при тишине ICMP, сравнить наборы портов нельзя.
            if (a.Remote || b.Remote || a.Away || b.Away) return string.Join("; ", t.ToArray());      // не отвечавшее не проверяли, сравнивать порты не с чем
            if (a.Services != null && b.Services != null)
            {
                string added = string.Join(", ", b.Services.Except(a.Services).ToArray());
                string gone = string.Join(", ", a.Services.Except(b.Services).ToArray());
                if (added != "") t.Add("появились службы " + added);
                if (gone != "") t.Add("больше не видны службы " + gone);
            }
            string open = Ports(b.Ports.Except(a.Ports).Where(p => first != null && first.Contains(p))), shut = Ports(a.Ports.Except(b.Ports).Where(p => second != null && second.Contains(p)));
            if (open != "") t.Add("открылись порты " + open);
            if (shut != "") t.Add("не отвечают порты " + shut);
            return string.Join("; ", t.ToArray());
        }
        static string Ports(IEnumerable<int> p) { return string.Join(", ", p.OrderBy(x => x).Select(x => x.ToString()).ToArray()); }
    }
}
