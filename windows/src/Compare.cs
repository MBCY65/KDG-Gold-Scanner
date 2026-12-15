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
        public uint Ip; public string Mac = "", Name = "", Host = "", Kind = "", Link = ""; public List<int> Ports = new List<int>();
        public string IpText { get { return Net.ToText(Ip); } }
        // "HOME-NAS" и "HOME-NAS.local" - одно и то же имя, полученное двумя способами
        public string Plain { get { return Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? Host.Substring(0, Host.Length - 6) : Host; } }
    }

    /// <summary>Одно сохранённое сканирование.</summary>
    public class Shot
    {
        /// <summary>Сколько последних снимков хранить для каждой сети: частые сканирования дома не вытеснят снимки офиса. Выбирает человек.</summary>
        public static int Keep = 20;
        const int Most = 500;      // всех вместе: сетей может быть много
        public DateTime When; public uint From, To; public string Gate = ""; public List<Seen> Items = new List<Seen>(); public string Path = "";
        public static string Dir { get { return System.IO.Path.Combine(Place.Dir, "Scans"); } }
        const string Stamp = "yyyy-MM-dd HH-mm-ss";
        public const string Mask = "????-??-?? ??-??-??.xml";

        public Shot() { }
        public Shot(IEnumerable<Device> devices, uint from, uint to, uint gateway)
        {
            When = DateTime.Now; From = from; To = to;
            foreach (Device d in devices.Where(x => x.Online && x.Ip >= from && x.Ip <= to).OrderBy(x => x.Ip))
                Items.Add(new Seen { Ip = d.Ip, Mac = d.Mac, Name = d.CustomName, Host = d.HostName, Kind = d.Guess, Link = KdgNetScanner.Kind.Link(d), Ports = d.Ports.ToList() });
            Seen g = gateway == 0 ? null : Items.FirstOrDefault(x => x.Ip == gateway); if (g != null) Gate = g.Mac;
        }

        public void Save()
        {
            if (Items.Count == 0) return;
            Path = System.IO.Path.Combine(Dir, When.ToString(Stamp, CultureInfo.InvariantCulture) + ".xml");
            var root = new XElement("scan", new XAttribute("version", 1), new XAttribute("when", When.ToString("s", CultureInfo.InvariantCulture)), new XAttribute("from", Net.ToText(From)), new XAttribute("to", Net.ToText(To)), new XAttribute("router", Gate));
            foreach (Seen s in Items)
                root.Add(new XElement("device", new XAttribute("ip", s.IpText), new XAttribute("mac", s.Mac), new XAttribute("name", Store.Clean(s.Name)), new XAttribute("host", Store.Clean(s.Host)),
                    new XAttribute("kind", Store.Clean(s.Kind)), new XAttribute("link", s.Link), new XAttribute("ports", string.Join(", ", s.Ports.Select(p => p.ToString()).ToArray()))));
            Directory.CreateDirectory(Dir);
            using (var w = new FileStream(Path, FileMode.Create, FileAccess.Write)) new XDocument(root).Save(w);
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
            foreach (Shot s in Extra(All(), Keep)) try { File.Delete(s.Path); } catch (IOException ex) { Debug.WriteLine(ex.Message); } catch (UnauthorizedAccessException ex) { Debug.WriteLine(ex.Message); }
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
            var s = new Shot { Path = path, Gate = Attr(r, "router") };
            if (r.Name != "scan" || !Net.TryParse(Attr(r, "from"), out s.From) || !Net.TryParse(Attr(r, "to"), out s.To) || !DateTime.TryParse(Attr(r, "when"), CultureInfo.InvariantCulture, DateTimeStyles.None, out s.When)) return null;
            foreach (XElement e in r.Elements("device"))
            {
                var d = new Seen { Mac = Attr(e, "mac"), Name = Attr(e, "name"), Host = Attr(e, "host"), Kind = Attr(e, "kind"), Link = Attr(e, "link") }; List<int> p;
                if (!Net.TryParse(Attr(e, "ip"), out d.Ip)) continue;
                if (Settings.TryPorts(Attr(e, "ports"), out p)) d.Ports = p;
                s.Items.Add(d);
            }
            return s;
        }

        public string Title { get { return Dates.Exact(When) + ", " + Net.ToText(From) + " - " + Net.ToText(To) + ", устройств: " + Items.Count; } }
        /// <summary>Та же сеть: тот же диапазон и тот же роутер. Одинаковые адреса бывают и дома, и в офисе.</summary>
        public bool Same(Shot o) { return From == o.From && To == o.To && (Gate == "" || o.Gate == "" || Gate == o.Gate); }
    }

    public enum Change { New, Gone, Changed, Same }
    public class Diff
    {
        public Change Kind; public Seen Was, Now; public string Text = "";
        public Seen Any { get { return Now ?? Was; } }

        public static List<Diff> Find(Shot was, Shot now)
        {
            var a = was.Items.ToList(); var b = now.Items.ToList(); var l = new List<Diff>();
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
            foreach (Diff d in l) { d.Text = Tell(d.Was, d.Now); d.Kind = d.Text == "" ? Change.Same : Change.Changed; }
            // Одна сетевая карта с двумя адресами: устройство не новое и не пропавшее, изменился только адрес
            foreach (Seen x in b) { Seen o = x.Mac == "" ? null : was.Items.FirstOrDefault(z => z.Mac == x.Mac); l.Add(o == null ? new Diff { Kind = Change.New, Now = x } : new Diff { Kind = Change.Changed, Now = x, Was = o, Text = "у того же устройства появился ещё один адрес" }); }
            foreach (Seen x in a) { Seen o = x.Mac == "" ? null : now.Items.FirstOrDefault(z => z.Mac == x.Mac); l.Add(o == null ? new Diff { Kind = Change.Gone, Was = x } : new Diff { Kind = Change.Changed, Was = x, Text = "этого адреса больше нет, само устройство в сети: " + o.IpText }); }
            return l.OrderBy(d => (int)d.Kind).ThenBy(d => d.Any.Ip).ToList();
        }
        static bool Once(Shot s, string host) { return s.Items.Count(x => string.Equals(x.Plain, host, StringComparison.OrdinalIgnoreCase)) == 1; }

        static string Tell(Seen a, Seen b)
        {
            var t = new List<string>();
            if (a.Ip != b.Ip) t.Add("адрес был " + a.IpText);
            if (a.Mac != b.Mac && a.Mac != "" && b.Mac != "") t.Add("MAC был " + Macs.Show(a.Mac));
            // Пустое имя значит лишь, что устройство в этот раз не ответило
            if (a.Plain != "" && b.Plain != "" && !string.Equals(a.Plain, b.Plain, StringComparison.OrdinalIgnoreCase)) t.Add("имя в сети было " + a.Host);
            string open = Ports(b.Ports.Except(a.Ports)), shut = Ports(a.Ports.Except(b.Ports));
            if (open != "") t.Add("открылись порты " + open);
            if (shut != "") t.Add("не отвечают порты " + shut);
            return string.Join("; ", t.ToArray());
        }
        static string Ports(IEnumerable<int> p) { return string.Join(", ", p.OrderBy(x => x).Select(x => x.ToString()).ToArray()); }
    }
}
