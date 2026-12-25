// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Карта сети: роутер в середине, слева кабель, справа Wi-Fi. Экран, печать, PDF и картинка рисуются одной процедурой.
// Чего сканер видеть не может (обычный свич), написано прямо на карте. Окно и файлы - в MapForm.cs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace KdgNetScanner
{
    public enum MapView { All, Wired, Wifi, Ports }

    /// <summary>Цвета карты. На бумаге всегда светлые.</summary>
    public class MapLook
    {
        public Color Back = Color.White, Text = Color.Black, Muted = Color.FromArgb(95, 95, 95), Box = Color.FromArgb(246, 248, 251), Card = Color.White, Line = Color.FromArgb(196, 204, 214),
            Wired = Color.FromArgb(36, 98, 176), Wifi = Color.FromArgb(24, 132, 72), Unclear = Color.FromArgb(125, 125, 125), Place = Color.FromArgb(160, 76, 0);
        public static MapLook Screen()
        {
            if (!Theme.Dark) return new MapLook();
            Color b = Theme.Back, t = Theme.Text;
            Func<Color, Color> see = c => { for (double m = 0; m < 1; m += 0.1) { Color x = Theme.Mix(c, t, m); if (Theme.Contrast(x, b) >= 4.5) return x; } return t; };
            return new MapLook { Back = b, Text = t, Muted = Theme.Muted, Box = Theme.Mix(b, t, 0.05), Card = Theme.Mix(b, t, 0.1), Line = Theme.Mix(b, t, 0.3), Unclear = Theme.Muted,
                Wired = see(Color.FromArgb(80, 150, 235)), Wifi = see(Color.FromArgb(60, 180, 105)), Place = see(Color.FromArgb(235, 150, 60)) };
        }
        public Color Of(string link) { return link == "кабель" ? Wired : link == "Wi-Fi" ? Wifi : Unclear; }
    }

    public class MapItem { public Device D; public List<Device> All = new List<Device>(); public bool On; public string Name = "", Sub = "", Place = "", Kind = "", Link = ""; public RectangleF Box;
        /// <summary>Название дал человек: не переводим.</summary>
        public bool Own { get { return D != null && D.CustomName != "" && D.CustomName == Name; } }
        /// <summary>Чем карточку узнать в своей раскладке: MAC не меняется, адрес может.</summary>
        public string Id { get { if (D == null) return ""; string mac = All.Select(x => x.Mac).Where(x => x != "").OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault(); return mac ?? D.IpText; } } }      // у NAS с двумя картами D бывает то одной, то другой: меньший MAC не меняется
    public class MapGroup { public uint Gateway; public string Title = "", Link = "", Note = ""; public List<MapItem> Items = new List<MapItem>(); public RectangleF Box; public int Cols; public bool Loose;
        public PointF Anchor;      // где рамка стоит до того, как растянулась под вынесенные карточки: от этой точки считаются их места
        public string Name = "";      // порт свича: скорость в заголовке может смениться, место рамки - нет
        public string Id { get { return Name != "" ? Name : Title + "|" + Link; } } }

    /// <summary>Что взяли мышью на карте: карточку, рамку (за заголовок) или роутер в середине.</summary>
    public class MapGrip { public MapItem Item; public MapGroup Group; public bool Router; public PointF From, Anchor; }

    /// <summary>
    /// Своя раскладка карты (план улучшений, п. 1): куда человек перетащил рамки, карточки и роутер. Для каждого вида карты и каждой сети отдельно.
    /// Новые устройства встают сами по раскладке программы. Хранится в map_layout.xml рядом с настройками, никуда не отправляется.
    /// </summary>
    public class MapPlaces
    {
        public float Aspect, Widest;      // пропорция и предел ширины, при которых раскладку начали: всё нетронутое раскладывается так же и не уползает от окна
        public PointF? Router; public readonly Dictionary<string, PointF> Groups = new Dictionary<string, PointF>(), Cards = new Dictionary<string, PointF>();      // рамка - угол на карте, карточка - от угла своей рамки
        public readonly Dictionary<string, int> Cols = new Dictionary<string, int>();      // сколько столбцов было в рамке: устройств прибавилось - рамка растёт вниз, а не вширь на соседей
        public string Plan = ""; public float PlanW;      // план помещения: файл в папке maps рядом с данными и его ширина на карте
        public readonly HashSet<string> Moved = new HashSet<string>();      // рамки, которые человек передвинул сам: их место не трогаем, остальные при росте соседей сдвигаются вниз
        static Dictionary<string, MapPlaces> all;
        static string FileName { get { return Path.Combine(Place.Dir, "map_layout.xml"); } }
        public static MapPlaces Of(string key) { Load(); MapPlaces p; return all.TryGetValue(key, out p) ? p : null; }
        public static MapPlaces Make(string key, float aspect, float widest) { Load(); var p = new MapPlaces { Aspect = aspect, Widest = widest }; all[key] = p; return p; }
        public static void Drop(string key) { Load(); all.Remove(key); Save(key); }
        static void Load()
        {
            if (all != null) return; all = new Dictionary<string, MapPlaces>();
            try
            {
                XDocument d = Store.Good(FileName, "layout"); if (d == null) return;
                foreach (XElement m in d.Root.Elements("map").Take(200))
                {
                    var p = new MapPlaces { Aspect = Num(m, "aspect"), Widest = Num(m, "widest"), Plan = Safe((string)m.Attribute("plan") ?? ""), PlanW = Math.Max(0, Num(m, "planw")) };
                    foreach (XElement x in m.Elements().Take(2000))
                    {
                        var at = new PointF(Num(x, "x"), Num(x, "y")); string id = (string)x.Attribute("id") ?? "";
                        if (x.Name == "router") p.Router = at; else if (x.Name == "group" && id != "") { p.Groups[id] = at; if ((string)x.Attribute("moved") == "1") p.Moved.Add(id); int c; if (int.TryParse((string)x.Attribute("cols"), out c) && c > 0 && c < 50) p.Cols[id] = c; } else if (x.Name == "card" && id != "") p.Cards[id] = at;
                    }
                    all[(string)m.Attribute("key") ?? ""] = p;
                }
            }
            catch (Exception) { }      // файл испорчен или недоступен: раскладка программы, ничего страшного
        }
        /// <summary>Записать раскладку одного вида. Остальные виды берутся из файла как есть: их могла поменять другая копия программы, а не прочитанное не теряется.</summary>
        public static void Save(string key)
        {
            Load(); MapPlaces p; all.TryGetValue(key, out p);
            XElement mine = p == null ? null : new XElement("map", new XAttribute("key", key), new XAttribute("aspect", Text(p.Aspect)), new XAttribute("widest", Text(p.Widest)), p.Plan == "" ? null : new XAttribute("plan", p.Plan), p.Plan == "" ? null : new XAttribute("planw", Text(p.PlanW)),
                p.Router.HasValue ? new XElement("router", At(p.Router.Value)) : null,
                p.Groups.Select(g => new XElement("group", new XAttribute("id", g.Key), At(g.Value), p.Cols.ContainsKey(g.Key) ? new XAttribute("cols", p.Cols[g.Key]) : null, p.Moved.Contains(g.Key) ? new XAttribute("moved", "1") : null)),
                p.Cards.Select(g => new XElement("card", new XAttribute("id", g.Key), At(g.Value))));
            try
            {
                Store.Change(FileName, "layout", x =>
                {
                    XDocument d = x ?? new XDocument(new XElement("layout"));
                    foreach (XElement old in d.Root.Elements("map").Where(m => (string)m.Attribute("key") == key).ToList()) old.Remove();
                    if (mine != null) d.Root.AddFirst(mine);      // последняя изменённая - первой: читаются первые 200
                    return d;
                });
            }
            catch (Exception) { }      // не записалось - раскладка остаётся до закрытия программы
        }
        /// <summary>Только имя файла в папке maps: из файла раскладки нельзя попасть в чужую папку.</summary>
        /// <summary>Только имя вида plan_<16 знаков>.<расширение>: из файла раскладки нельзя попасть в чужой файл.</summary>
        static string Safe(string n) { return System.Text.RegularExpressions.Regex.IsMatch(n, @"\Aplan_[0-9a-f]{16}\.(png|jpg|jpeg|bmp|gif)\z") ? n : ""; }
        public static string Folder { get { return Path.Combine(Place.Dir, "maps"); } }
        const long Biggest = 25 * 1024 * 1024; const int Side = 8000; const long Pixels = 30000000;
        // Картинки держим не больше трёх, лишние освобождаем: план может быть сканом на десятки мегабайт в памяти
        static readonly List<KeyValuePair<string, Image>> pictures = new List<KeyValuePair<string, Image>>();
        static Image Cached(string name) { int i = pictures.FindIndex(x => x.Key == name); if (i < 0) return null; var e = pictures[i]; pictures.RemoveAt(i); pictures.Add(e); return e.Value; }
        static void Keep(string name, Image i)
        {
            int was = pictures.FindIndex(x => x.Key == name); if (was >= 0) { Free(pictures[was].Value, i); pictures.RemoveAt(was); }
            pictures.Add(new KeyValuePair<string, Image>(name, i));
            while (pictures.Count > 3) { Free(pictures[0].Value, null); pictures.RemoveAt(0); }
        }
        static void Free(Image old, Image now) { if (old != null && old != now) old.Dispose(); }
        static readonly HashSet<string> broken = new HashSet<string>();
        /// <summary>Картинка плана; null - файла нет или он не открывается.</summary>
        public Image Picture()
        {
            if (Plan == "" || broken.Contains(Plan)) return null; Image i = Cached(Plan); if (i != null) return i;
            try { string f = Path.Combine(Folder, Plan); i = Plain(f) ? Open(File.ReadAllBytes(f)) : null; } catch (Exception) { i = null; }
            if (i == null) { broken.Add(Plan); return null; }      // не открывается - не пробуем на каждой перерисовке
            Keep(Plan, i); return i;
        }
        /// <summary>Обычный файл не больше предела: не ссылка и не точка соединения.</summary>
        static bool Plain(string f) { var fi = new FileInfo(f); return fi.Exists && fi.Length <= Biggest && (fi.Attributes & FileAttributes.ReparsePoint) == 0 && (new DirectoryInfo(Path.GetDirectoryName(f)).Attributes & FileAttributes.ReparsePoint) == 0; }
        /// <summary>Ширина и высота из заголовка файла, до распаковки: огромная картинка в маленьком файле не займёт гигабайты памяти. false - формат не узнан.</summary>
        static bool Measure(byte[] d, out int w, out int h)
        {
            w = h = 0; Func<int, int> be = i => d[i] << 8 | d[i + 1]; Func<int, int> le = i => d[i] | d[i + 1] << 8;
            try
            {
                if (d.Length > 24 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') { w = be(16) << 16 | be(18); h = be(20) << 16 | be(22); return true; }
                if (d.Length > 10 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F') { w = le(6); h = le(8); return true; }
                if (d.Length > 26 && d[0] == 'B' && d[1] == 'M') { w = Math.Abs(BitConverter.ToInt32(d, 18)); h = Math.Abs(BitConverter.ToInt32(d, 22)); return true; }
                if (d.Length > 4 && d[0] == 0xFF && d[1] == 0xD8)
                    for (int i = 2; i + 9 < d.Length; )
                    {
                        if (d[i] != 0xFF) { i++; continue; }
                        int m = d[i + 1]; if (m == 0xFF) { i++; continue; } if (m == 0xD8 || m == 0x01 || m >= 0xD0 && m <= 0xD7) { i += 2; continue; }
                        if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC) { h = be(i + 5); w = be(i + 7); return true; }
                        i += 2 + be(i + 2);
                    }
            }
            catch (Exception) { }
            return false;
        }
        static string Check(byte[] d)
        {
            int w, h; if (!Measure(d, out w, out h)) return "Это не картинка или она слишком мала.";
            if (w < 20 || h < 20) return "Это не картинка или она слишком мала.";
            if (w > Side || h > Side || (long)w * h > Pixels) return "Картинка слишком большая: больше 8000 точек по стороне или 30 миллионов точек всего. Уменьшите её.";
            return "";
        }
        static Image Open(byte[] data)
        {
            if (Check(data) != "") return null;
#if LINUX
            return Image.FromBytes(data);
#else
            try { using (var s = new MemoryStream(data)) using (Image i = Image.FromStream(s)) return new Bitmap(i); }      // копия: исходный поток можно закрыть
            catch (Exception) { return null; }
#endif
        }
        /// <summary>Взять картинку плана: копия ложится в папку maps под именем по её содержимому. Ответ - текст ошибки или "".</summary>
        public static string Take(string file, out string name)
        {
            name = "";
            try
            {
                var fi = new FileInfo(file); if (!fi.Exists) return "Файл не найден.";
                if (fi.Length > Biggest) return "Картинка больше 25 МБ. Уменьшите её или сохраните в JPG.";
                byte[] data = File.ReadAllBytes(file); string bad = Check(data); if (bad != "") return bad;
                Image test = Open(data); if (test == null) return "Это не картинка или она слишком мала.";
                try {
                string ext = Path.GetExtension(file).ToLowerInvariant(); if (!new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }.Contains(ext)) ext = ".png";
                string hash; using (var h = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(h.ComputeHash(data)).Replace("-", "").Substring(0, 16).ToLowerInvariant();
                string n = "plan_" + hash + ext; Directory.CreateDirectory(Folder); string to = Path.Combine(Folder, n);
                if ((new DirectoryInfo(Folder).Attributes & FileAttributes.ReparsePoint) != 0 || File.Exists(to) && (new FileInfo(to).Attributes & FileAttributes.ReparsePoint) != 0) { test.Dispose(); return "Папка maps - ссылка на другое место, план туда не кладём."; }
                if (!File.Exists(to) || !File.ReadAllBytes(to).SequenceEqual(data)) File.WriteAllBytes(to, data);      // испорченная копия заменяется
                broken.Remove(n); Keep(n, test); name = n; return "";
                } catch (Exception) { test.Dispose(); throw; }
            }
            catch (Exception ex) { name = ""; return ex.Message; }
        }
        static object[] At(PointF p) { return new object[] { new XAttribute("x", Text(p.X)), new XAttribute("y", Text(p.Y)) }; }
        static string Text(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        static float Num(XElement e, string n) { float v; return float.TryParse((string)e.Attribute(n), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v) ? Math.Max(-20000, Math.Min(20000, v)) : 0; }      // место карточки считается от угла рамки и бывает левее или выше его
    }

    /// <summary>Содержание карты и раскладка. Размеры в условных точках, масштаб задаёт тот, кто рисует.</summary>
    public class NetMap
    {
        public MapView View; public MapItem Router; public string Net = "", Busy = ""; public DateTime When; public int Hidden, Inside, Total, Off, Ips; public bool OnAir; public string Sheet = ""; public Switch Sw;
        public bool ByPlace; public SizeF Size;
        public string Key = ""; public MapPlaces Places;      // своя раскладка этого вида карты; null - раскладка программы
        IEnumerable<MapGroup> Groups { get { return Left.Concat(Right).Concat(Below); } }
        public readonly List<MapGroup> Left = new List<MapGroup>(), Right = new List<MapGroup>(), Below = new List<MapGroup>();
        public IEnumerable<MapItem> Items { get { IEnumerable<MapItem> l = Left.Concat(Right).Concat(Below).SelectMany(g => g.Items); return Router == null ? l : l.Concat(new[] { Router }); } }

        public static readonly string[] Titles = { "общая", "проводная", "Wi-Fi", "порты свича" };
        public const string Virtual = "виртуальная машина"; const string NoPlace = "Место не указано";

        // ---------- что на карте ----------
        static readonly string[][] Classes = {
            new[] { "Сетевое оборудование", "Роутер", "Роутер провайдера", "Точка Wi-Fi", "Коммутатор (свитч)" }, new[] { "Компьютеры и серверы", "Сервер", "Компьютер", "Ноутбук", "Мини-компьютер", "KVM-консоль" }, new[] { "Хранилища (NAS)", "NAS-хранилище" },
            new[] { "Телефоны и планшеты", "Смартфон", "Планшет", "Часы или браслет", "Электронная книга" }, new[] { "Телевизоры и приставки", "Телевизор", "ТВ-приставка", "Игровая приставка" },
            new[] { "Музыка", "Колонка или саундбар", "Ресивер или усилитель", "Аудиоплеер", "Интернет-радио" }, new[] { "Принтеры", "Принтер или МФУ" }, new[] { "Камеры", "Камера", "Видеорегистратор" },
            new[] { "Умный дом и техника", "Умная розетка или выключатель", "Умный свет", "Датчик", "Центр умного дома", "Термостат или отопление", "Кондиционер", "Холодильник", "Стиральная машина", "Кухонная техника", "Робот-пылесос", "Сушильная машина", "Пылесос", "Климатическая техника", "Бытовая техника", "Садовая техника" },
            new[] { "Другие", "IP-телефон", "Платёжный терминал", "Другое" } };
        public static string Class(Device d)
        {
            string g = Kind.Guess(d), w = d.Answered ? d.What : Base.KindOf(g); if (w == "") w = Base.KindOf(d.Guess);
            string[] c = Classes.FirstOrDefault(x => x.Skip(1).Contains(w)); if (c != null) return c[0];
            Func<string, bool> has = s => g.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
            return has("сетевое оборудование") || has("точка") ? Classes[0][0] : has("компьютер") || has("Mac") ? Classes[1][0] : has("телевизор") ? Classes[4][0] : has("музык") ? Classes[5][0] :
                has("умного дома") || has("умное устройство") || has("бытовую") || has("бытовая") || has("пылесос") || has("медприбор") ? Classes[8][0] : has("iPhone") || has("смартфон") ? Classes[3][0] : "Другие";
        }
        static int Order(string title) { int i = Array.FindIndex(Classes, c => c[0] == title); return i < 0 ? 99 : i; }

        public static NetMap Build(IEnumerable<Device> devices, MapView view, bool byPlace, bool withOff, Adapter net)
        {
            var m = new NetMap { View = view, ByPlace = byPlace };
            List<Device> all = devices.Where(d => d.Online || withOff && d.Checked).OrderBy(d => d.Ip).ToList();
            if (all.Any(d => d.Online)) m.When = all.Where(d => d.Online).Max(d => d.LastSeen);
            if (net != null)
            {
                m.OnAir = !net.Wired;
                m.Net = KdgNetScanner.Net.ToText(net.Ip & net.Mask) + "/" + KdgNetScanner.Net.Bits(net.Mask);
                Device r = net.HasGateway ? all.FirstOrDefault(d => d.Ip == net.Gateway) : null;
                if (r != null) { m.Router = Item(new List<Device> { r }); m.Router.Link = ""; all.Remove(r); }
            }
            var routed = all.Where(d => d.Remote).GroupBy(d => d.RemoteNet).ToList();
            all.RemoveAll(d => d.Remote);
            List<MapItem> list = Same(all).Select(Item).ToList(), inside = list.Where(x => x.Kind == Virtual).ToList(); list = list.Except(inside).ToList();
            Func<MapItem, bool> point = x => x.Kind == "точка Wi-Fi" || x.D.What == "Точка Wi-Fi";
            if (view != MapView.All) m.Inside = inside.Count;
            if (view == MapView.Wired) { m.Hidden = list.Count(x => x.Link == ""); list = list.Where(x => x.Link == "кабель").ToList(); }
            // Точка Wi-Fi сама обычно подключена кабелем, но на карте Wi-Fi она нужна
            if (view == MapView.Wifi) { m.Hidden = list.Count(x => x.Link == "" && !point(x)); list = list.Where(x => x.Link == "Wi-Fi" || point(x)).ToList(); }
            var branches = new List<MapGroup>();
            if (view == MapView.All)
                foreach (var group in routed)
                {
                    Device first = group.First();
                    uint via; KdgNetScanner.Net.TryParse(first.Via.Split(' ')[0], out via);
                    branches.Add(new MapGroup { Gateway = via, Name = "net|" + group.Key,
                        Title = first.Subnet, Note = first.Via, Items = Same(group.ToList()).Select(Item).ToList() });
                }
            else m.Hidden += routed.Sum(g => g.Count());
            m.Show(list.Concat(view == MapView.All ? inside : new List<MapItem>()).Concat(branches.SelectMany(b => b.Items)));
            List<MapItem> loose = list.Where(x => x.Link == "" && view == MapView.All).ToList();
            List<MapGroup> wired = m.Split(list.Where(x => x.Link == "кабель"), "кабель"), wifi = m.Split(list.Where(x => x.Link == "Wi-Fi" || x.Link == "" && view == MapView.Wifi), "Wi-Fi");
            // Почти всё неизвестно (ПК сам на Wi-Fi) - неизвестные занимают обычное место и тоже собраны по видам
            bool spread = loose.Count > 3 && loose.Count * 2 > list.Count;
            if (spread) { wired.AddRange(m.Split(loose, "")); loose.Clear(); }
            if (view == MapView.All && wired.Count > 0 && wifi.Count > 0 && !spread) { m.Left.AddRange(wired); m.Right.AddRange(wifi); }
            else
                foreach (MapGroup g in wired.Concat(wifi)) (m.Left.Sum(x => x.Items.Count + 1) <= m.Right.Sum(x => x.Items.Count + 1) ? m.Left : m.Right).Add(g);
            foreach (var branch in branches)
                (m.Left.Sum(x => x.Items.Count + 1) <= m.Right.Sum(x => x.Items.Count + 1) ? m.Left : m.Right).Add(branch);
            if (loose.Count > 0) m.Below.Add(new MapGroup { Title = "Способ неизвестен", Items = loose, Loose = true });
            if (view == MapView.All && inside.Count > 0) m.Below.Add(new MapGroup { Title = "Виртуальные машины", Items = inside, Loose = true });
            m.Key = view + "|" + (byPlace ? "place" : "kind") + "|" + (net == null ? "" : net.Wifi + "|" + KdgNetScanner.Net.ToText(net.Ip & net.Mask) + "/" + KdgNetScanner.Net.Bits(net.Mask) + "|" + KdgNetScanner.Net.ToText(net.Gateway) + "|" + KdgNetScanner.Net.ToText(net.Dhcp)); m.Places = MapPlaces.Of(m.Key); return m;      // Wi-Fi, шлюз и DHCP: дом и офис с одинаковой подсетью - разные сети; свой адрес компьютера в ключ не входит, он меняется
        }

        /// <summary>Карта портов: в середине свич, вокруг его порты, в каждом то, что за ним видно.</summary>
        public static NetMap Build(IEnumerable<Device> devices, IEnumerable<Device> memory, Switch sw)
        {
            var m = new NetMap { View = MapView.Ports, Sw = sw, When = sw.When }; List<Device> all = devices.Where(d => d.Online).OrderBy(d => d.Ip).ToList(), old = memory.ToList();
            Device me = all.FirstOrDefault(d => d.Ip == sw.Ip) ?? new Device { Ip = sw.Ip, Mac = sw.Mac, What = "Коммутатор (свитч)", Online = true }; Device was = all.Contains(me) || me.Mac == "" ? null : old.FirstOrDefault(d => d.Mac == me.Mac); if (was != null) { me.CustomName = was.CustomName; me.Place = was.Place; me.Comment = was.Comment; }
            m.Router = Item(new List<Device> { me }); m.Router.Link = ""; if (me.CustomName == "") m.Router.Name = SwitchPorts.Title(sw);
            var seen = new HashSet<string> { me.Mac }; var groups = new List<MapGroup>();
            foreach (Port p in sw.Ports.Where(x => x.Macs.Count > 0))
            {
                const int most = 12; var l = new List<Device>(); int strange = 0;
                foreach (string mac in p.Macs.Where(x => x != me.Mac))
                {
                    seen.Add(mac); List<Device> d = all.Where(x => x.Mac == mac).ToList(); if (d.Count > 0) { l.AddRange(d); continue; }
                    Device o = old.FirstOrDefault(x => x.Mac == mac); if (o == null && strange++ >= most) continue;
                    l.Add(new Device { Mac = mac, Online = true, CustomName = o == null ? "" : o.CustomName, Place = o == null ? "" : o.Place, Comment = o == null ? "" : o.Comment, What = o == null ? "" : o.What, HostName = o == null ? "" : o.HostName, MacDispute = o == null || !Base.Argued(o) ? "" : o.SaysAlso != "" ? o.SaysAlso : o.MacDispute });      /* отметка спора MAC и на временной строке (Джон 201 C48) */      // в сети, но сканеру не ответило
                }
                if (l.Count == 0) continue;
                List<MapItem> items = Same(l.OrderBy(d => d.Ip == 0 ? uint.MaxValue : d.Ip).ToList()).Select(Item).OrderBy(x => x.Kind == "роутер" || Base.IsRouter(x.D.What) ? 0 : x.Kind == "точка Wi-Fi" || x.D.What == "Точка Wi-Fi" ? 1 : 2).ToList();      // первым тот, через кого подключены остальные
                groups.Add(new MapGroup { Name = p.Name, Title = p.Name + (p.Rate == "" ? "" : ", " + p.Rate), Link = "кабель", Items = items, Note = Behind(p, items) + (strange > most ? ", и ещё адресов: " + (strange - most) : "") });
            }
            int half = groups.Sum(g => g.Items.Count + 1), sum = 0; foreach (MapGroup g in groups) { (sum * 2 < half ? m.Left : m.Right).Add(g); sum += g.Items.Count + 1; }
            List<MapItem> lost = Same(all.Where(d => !seen.Contains(d.Mac) && d.Mac != "").ToList()).Select(Item).ToList();
            if (lost.Count > 0) m.Below.Add(new MapGroup { Title = "Порт неизвестен", Items = lost, Loose = true });
            m.Key = "ports|" + KdgNetScanner.Net.ToText(sw.Ip) + "|" + sw.Mac; m.Places = MapPlaces.Of(m.Key); m.Show(m.Items.Where(x => x != m.Router).ToList()); return m;      // MAC: свичи с одним адресом дома и в офисе - разные
        }

        static string Behind(Port p, List<MapItem> l)
        {
            string say = "";
            Action<string> add = s => say += (say == "" ? "" : ", ") + s;
            int real = l.Count(x => x.Kind != Virtual); bool air = l.Any(x => x.Kind == "точка Wi-Fi" || x.D.What == "Точка Wi-Fi"), way = l.Any(x => x.Kind == "роутер" || Base.IsRouter(x.D.What));
            if (p.Neighbor != "" && !air && !way) add("сосед " + p.Neighbor);      // точка или роутер и так показаны рамкой
            if (real > 1) add(way ? "роутер и всё, что за ним" : air ? "точка Wi-Fi и кто к ней подключён" : p.Neighbor != "" ? "всё, что за ним" : "вероятно, здесь обычный свич");
            if (l.Count > 0 && l.All(x => x.D.Ip == 0)) add(l.Count == 1 ? "сканеру не ответило" : "сканеру не ответили");
            return (p.Label == "" ? "" : "\"" + p.Label + "\"" + (say == "" ? "" : "\n")) + say;      // подпись порта - своей строкой
        }

        List<MapGroup> Split(IEnumerable<MapItem> items, string link)
        {
            return items.GroupBy(x => ByPlace ? (x.Place == "" ? NoPlace : x.Place) : Class(x.D), StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(g => ByPlace ? (g.Key == NoPlace ? 1 : 0) : Order(g.Key)).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).Select(g => new MapGroup { Title = g.Key, Link = link, Items = g.ToList() }).ToList();
        }

        void Show(IEnumerable<MapItem> l)
        {
            List<MapItem> all = l.Concat(Router == null ? new MapItem[0] : new[] { Router }).ToList();
            Total = all.Count; Ips = all.Sum(x => x.All.Count); Off = all.Count(x => !x.On);
        }

        /// <summary>Компьютер или NAS с двумя сетевыми картами - одно устройство с двумя адресами. Названия, данные человеком, должны не спорить.</summary>
        static List<List<Device>> Same(List<Device> l)
        {
            var o = new List<List<Device>>();
            Func<Device, string> host = d => (d.HostName.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? d.HostName.Substring(0, d.HostName.Length - 6) : d.HostName).ToUpperInvariant();
            foreach (Device d in l)
            {
                string c = Class(d), v = d.Vendor, n = host(d); bool box = n != "" && v != "" && !Kind.IsRandom(d.Mac) && (c == Classes[1][0] || c == Classes[2][0]);
                List<Device> to = o.FirstOrDefault(x => x.All(y => (y.CustomName == "" || d.CustomName == "" || Bare(y.CustomName) == Bare(d.CustomName)) && (y.Place == "" || d.Place == "" || y.Place == d.Place)) && (d.Mac != "" && x.Any(y => y.Mac == d.Mac) || box && host(x[0]) == n && x[0].Vendor == v && Class(x[0]) == c));
                if (to == null) o.Add(new List<Device> { d }); else to.Add(d);
            }
            return o;
        }

        /// <summary>"NAS, порт 1" и "NAS, порт 2" - одно устройство "NAS".</summary>
        static string Bare(string name) { return System.Text.RegularExpressions.Regex.Replace(name, @"[\s,;:(-]*(порт|port|lan|eth)\s*-?\d+\)?$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant); }

        public static List<MapItem> Named(IEnumerable<Device> l) { return Same(l.ToList()).Select(Item).ToList(); }

        static MapItem Item(List<Device> all)
        {
            Device d = all.OrderByDescending(y => y.Online).ThenByDescending(y => y.CustomName != "").First();
            string g = Kind.Guess(d), known = Kind.FromBase(d, g); if (known == "") known = g;
            string host = d.HostName.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? d.HostName.Substring(0, d.HostName.Length - 6) : d.HostName;
            var x = new MapItem { D = d, All = all, On = all.Any(y => y.Online), Kind = g, Link = all.Select(y => KdgNetScanner.Kind.Link(y)).OrderBy(y => y == "кабель" ? 0 : y == "Wi-Fi" ? 1 : 2).First(), Place = all.Select(y => y.Place).FirstOrDefault(y => y != "") ?? "" };
            x.Name = d.CustomName != "" ? d.CustomName : known != "" ? Kind.Up(known) : host != "" ? host : d.Vendor != "" ? d.Vendor : "Неизвестное устройство";
            string more = d.CustomName != "" && known != "" ? Kind.Up(known) : host != x.Name ? host : "";
            x.Sub = d.Ip == 0 ? Macs.Show(d.Mac) : string.Join(", ", all.OrderBy(y => y.Ip).Select((y, i) => i == 0 || y.Ip >> 8 != all.Min(z => z.Ip) >> 8 ? y.IpText : y.IpText.Substring(y.IpText.LastIndexOf('.'))).ToArray()) + (x.On ? "" : ", не в сети") + (more == "" ? "" : "  " + more);
            return x;
        }

        // ---------- листы ----------
        /// <summary>Большая карта по листам: fits говорит, читается ли такой лист. Роутер повторяется на каждом.</summary>
        public List<NetMap> Sheets(Func<NetMap, bool> fits)
        {
            if (Places != null || fits(this)) return new List<NetMap> { this };      // своя раскладка или план - всегда один лист, уменьшенный: на листах их не повторить
            var parts = new List<KeyValuePair<int, MapGroup>>(); const int most = 18;
            for (int side = 0; side < 3; side++)
                foreach (MapGroup g in side == 0 ? Left : side == 1 ? Right : Below)
                    for (int i = 0; i < g.Items.Count; i += most) parts.Add(new KeyValuePair<int, MapGroup>(side, new MapGroup { Gateway = g.Gateway, Title = g.Title + (i == 0 ? "" : ", продолжение"), Link = g.Link, Note = g.Note, Loose = g.Loose, Items = g.Items.Skip(i).Take(most).ToList() }));
            var o = new List<NetMap>(); NetMap cur = null;
            foreach (var p in parts)
            {
                if (cur != null) { cur.Put(p); if (fits(cur)) continue; cur.Drop(p); }
                cur = new NetMap { View = View, Router = Router, Net = Net, Busy = Busy, When = When, Hidden = Hidden, Inside = Inside, Total = Total, Off = Off, Ips = Ips, OnAir = OnAir, ByPlace = ByPlace, Sw = Sw }; cur.Put(p); o.Add(cur);
            }
            for (int i = 0; i < o.Count; i++) o[i].Sheet = ", лист " + (i + 1) + " из " + o.Count;
            if (o.Count == 0) o.Add(this);      // рамок нет, а не влезло (роутер утащили далеко): один лист как есть
            return o;
        }
        List<MapGroup> Side(int i) { return i == 0 ? Left : i == 1 ? Right : Below; }
        void Put(KeyValuePair<int, MapGroup> p) { Side(p.Key).Add(p.Value); }
        void Drop(KeyValuePair<int, MapGroup> p) { Side(p.Key).Remove(p.Value); }

        // ---------- раскладка ----------
        const float Pad = 8, Gap = 6, Head = 24, Edge = 24, Spread = 46, RouterW = 250, RouterH = 66;
        float cardW = 190, cardH = 40, headH, footH; RectangleF center, cloud; string foot = ""; double shape = 1, wide;
        static Font F(float size, bool bold) { return new Font(Lang.Face, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.World); }
        static readonly Font fName = F(12.5f, true), fSub = F(11f, false), fTitle = F(19, true), fFoot = F(11.5f, false);

        SizeF Stack(List<MapGroup> l, int cols)
        {
            float w = 0, h = 0;
            foreach (MapGroup g in l) { g.Cols = Math.Min(cols, g.Items.Count); SizeF s = Frame(g); w = Math.Max(w, s.Width); h += s.Height + 12; }
            return new SizeF(w, Math.Max(0, h - 12));
        }
        static float Top(MapGroup g) { return Head + (g.Note == "" ? 0 : 15 * g.Note.Split('\n').Length); }
        SizeF Frame(MapGroup g) { int rows = (g.Items.Count + g.Cols - 1) / g.Cols; return new SizeF(Pad * 2 + g.Cols * cardW + (g.Cols - 1) * Gap, Top(g) + Pad + rows * cardH + (rows - 1) * Gap); }

        /// <summary>Раскладывает карту под лист или окно с таким отношением ширины к высоте. widest - предел ширины, 0 - любая.</summary>
        public void Arrange(double aspect, double widest = 0)
        {
            if (Places != null && Places.Aspect > 0) { aspect = Places.Aspect; widest = Places.Widest; } shape = aspect; wide = widest;
            using (var b = new Bitmap(1, 1)) using (Graphics g = Graphics.FromImage(b))
            {
                List<MapItem> all = Items.ToList();
                cardW = Math.Max(170, Math.Min(250, all.Select(x => 42 + Math.Max(Wide(g, x.Name, fName), Math.Min(200, Wide(g, x.Sub, fSub)))).DefaultIfEmpty(0).Max()));
                cardH = (ByPlace ? Below.SelectMany(q => q.Items) : all).Any(x => x.Place != "" && x != Router) ? 54 : 40;
                double best = -1; int bl = 1, br = 1;
                for (int l = 1; l <= (Left.Count == 0 ? 1 : 8); l++)
                    for (int r = 1; r <= (Right.Count == 0 ? 1 : 8); r++)
                    {
                        SizeF s = Measure(g, l, r); double z = Math.Min(aspect / s.Width, 1.0 / s.Height); if (widest > 0) z = s.Width <= widest ? 1 / s.Height : 1e-6 / s.Width;
                        if (z > best * 1.02) { best = z; bl = l; br = r; }
                    }
                Size = Measure(g, bl, br); Put(bl, br); Apply();
            }
        }
        static float Wide(Graphics g, string s, Font f) { return g.MeasureString(Lang.T(s), f, 2000, StringFormat.GenericTypographic).Width + 4; }

        SizeF Measure(Graphics g, int l, int r)
        {
            SizeF a = Stack(Left, l), b = Stack(Right, r); float w = Math.Max(2 * Edge + RouterW + 2 * Spread + a.Width + b.Width, 620);
            float h = Tall(a, b);
            foreach (MapGroup x in Below) x.Cols = Math.Max(1, Math.Min(x.Items.Count, (int)((w - 2 * Edge - 2 * Pad + Gap) / (cardW + Gap))));
            if (Below.Count > 0) h += 30 + (Beside(w) ? Below.Max(x => Frame(x).Height) : Below.Sum(x => Frame(x).Height) + 14 * (Below.Count - 1)) + 14;
            foot = Lang.T(Explain()); headH = 58; footH = 34 + g.MeasureString(foot, fFoot, (int)(w - 2 * Edge)).Height;
            return new SizeF(w, headH + h + footH + 14);
        }
        bool Beside(float w) { return Below.Sum(x => Frame(x).Width) + 14 * (Below.Count - 1) <= w - 2 * Edge; }
        static float Tall(SizeF a, SizeF b) { return Math.Max(Math.Max(a.Height, b.Height) + 12, RouterH + 140); }

        void Put(int l, int r)
        {
            SizeF a = Stack(Left, l), b = Stack(Right, r); float tall = Tall(a, b), mid = headH + tall / 2, x0 = (Size.Width - a.Width - b.Width - RouterW - 2 * Spread) / 2;
            center = new RectangleF(x0 + a.Width + Spread, mid - RouterH / 2, RouterW, RouterH);
            cloud = new RectangleF(center.X + center.Width / 2 - 55, center.Y - 62, 110, 30);
            if (Router != null) Router.Box = center;
            Column(Left, x0, a, mid, true); Column(Right, center.Right + Spread, b, mid, false);
            // Нижние рамки - рядом, если помещаются; первая под роутером, к ней идёт линия
            float y = headH + tall + 30, x1 = 0; bool row = Beside(Size.Width), both = row && Below.Count > 1;
            foreach (MapGroup g in Below)
            {
                SizeF s = Frame(g); float all = both ? Below.Sum(q => Frame(q).Width) + 14 * (Below.Count - 1) : s.Width;
                float x = both && g != Below[0] ? x1 : Math.Max(Edge, Math.Min(Size.Width - Edge - all, center.X + (center.Width - s.Width) / 2));
                g.Box = new RectangleF(x, y, s.Width, s.Height); Cards(g); x1 = x + s.Width + 14; if (!row) y += s.Height + 14;
            }
        }
        void Column(List<MapGroup> l, float x, SizeF s, float mid, bool toRight)
        {
            float y = mid - s.Height / 2;
            foreach (MapGroup g in l) { SizeF q = Frame(g); g.Box = new RectangleF(toRight ? x + s.Width - q.Width : x, y, q.Width, q.Height); Cards(g); y += q.Height + 12; }
        }
        /// <summary>Своя раскладка поверх раскладки программы: перенести роутер, рамки и карточки, рамки обнять вокруг своих карточек, карту расширить.</summary>
        void Apply()
        {
            foreach (MapGroup q in Groups) q.Anchor = q.Box.Location;
            if (Places == null) return;
            if (Places.Router.HasValue) { PointF r = Places.Router.Value; float dx = r.X - center.X, dy = r.Y - center.Y; center.Offset(dx, dy); cloud.Offset(dx, dy); if (Router != null) Router.Box = center; }
            List<MapGroup> fresh = Groups.Where(q => !Places.Groups.ContainsKey(q.Id)).ToList();
            foreach (MapGroup q in Groups.Except(fresh))
            {
                PointF a = Places.Groups[q.Id]; int c;
                if (Places.Cols.TryGetValue(q.Id, out c) && q.Items.Count > 0) { q.Cols = Math.Min(c, q.Items.Count); q.Box = new RectangleF(a, Frame(q)); Cards(q); q.Anchor = a; }
                else Shift(q, a.X - q.Box.X, a.Y - q.Box.Y);
            }
            foreach (MapGroup q in Groups)
            {
                var moved = new List<RectangleF>(); var rest = new List<MapItem>();
                foreach (MapItem i in q.Items) { PointF c; if (Places.Cards.TryGetValue(q.Id + "|" + i.Id, out c)) { i.Box.Location = new PointF(q.Anchor.X + c.X, q.Anchor.Y + c.Y); moved.Add(i.Box); } else rest.Add(i); }
                if (moved.Count > 0)      // остальные карточки по сетке рамки, но в клетки, занятые вынесенными, не встают
                {
                    int cols = Math.Max(1, q.Cols), k = 0;
                    foreach (MapItem i in rest)
                        for (; ; k++)
                        {
                            var r = new RectangleF(q.Anchor.X + Pad + k % cols * (cardW + Gap), q.Anchor.Y + Top(q) + k / cols * (cardH + Gap), cardW, cardH);
                            if (k > 4000 || !moved.Any(m => m.IntersectsWith(r))) { i.Box = r; k++; break; }
                        }
                }
                if (!fresh.Contains(q)) Wrap(q);
            }
            // рамки, которые человек не трогал, стоят там, где были при первом переносе; выросла соседняя - сдвигаются вниз, а не лезут под неё
            var busy = new List<RectangleF> { Sw == null ? RectangleF.Union(center, cloud) : center };
            // и передвинутые человеком тоже: выросла рамка над ними - они уходят вниз, а не прячутся под ней (наложенные друг на друга рамки читать нельзя)
            foreach (MapGroup q in Groups.Except(fresh).OrderBy(q => q.Box.Y).ThenBy(q => q.Box.X).ToList())
            {
                for (int n = 0; n < 500; n++) { RectangleF hit = busy.FirstOrDefault(r => r.IntersectsWith(RectangleF.Inflate(q.Box, 5, 5))); if (hit.IsEmpty) break; Shift(q, 0, hit.Bottom + 12 - q.Box.Y); }
                busy.Add(q.Box);
            }
            // рамка, которой при раскладке человека не было (появился новый вид устройств или место): ряд под картой, никого не закрывает
            float x = Edge, y = Groups.Except(fresh).Select(q => q.Box.Bottom).Concat(new[] { center.Bottom, headH }).Max() + 20, row = 0;
            foreach (MapGroup q in fresh)
            {
                if (x > Edge && x + q.Box.Width > Math.Max(Size.Width, 600) - Edge) { x = Edge; y += row + 12; row = 0; }
                Shift(q, x - q.Box.X, y - q.Box.Y); Wrap(q); x += q.Box.Width + 12; row = Math.Max(row, q.Box.Height);
            }
            Image pic = Places.Picture(); RectangleF plan = pic == null || Places.PlanW <= 0 ? RectangleF.Empty : PlanBox(pic);
            float right = Groups.Select(q => q.Box.Right).Concat(new[] { center.Right, cloud.Right, plan.Right }).Max(), low = Groups.Select(q => q.Box.Bottom).Concat(new[] { center.Bottom, plan.Bottom }).Max();
            Size = new SizeF(Math.Max(Size.Width, right + Edge), Math.Max(Size.Height, low + 14 + footH + 14));
        }
        static void Shift(MapGroup q, float dx, float dy) { q.Box.Offset(dx, dy); foreach (MapItem i in q.Items) i.Box.Offset(dx, dy); q.Anchor = new PointF(q.Anchor.X + dx, q.Anchor.Y + dy); }      // угол сетки, а не рамки: рамка с вынесенной влево карточкой шире сетки
        /// <summary>Рамка вокруг своих карточек: вынесли карточку - рамка растянулась за ней.</summary>
        void Wrap(MapGroup q)
        {
            if (q.Items.Count == 0) return; float t = Top(q);
            q.Box = RectangleF.FromLTRB(q.Items.Min(i => i.Box.X) - Pad, q.Items.Min(i => i.Box.Y) - t, q.Items.Max(i => i.Box.Right) + Pad, q.Items.Max(i => i.Box.Bottom) + Pad);
        }

        /// <summary>Что под мышью: карточка, роутер или заголовок рамки. null - пустое место.</summary>
        public MapGrip Grip(PointF q)
        {
            if (Places != null && center.Contains(q)) return new MapGrip { Router = true, From = center.Location };      // роутер нарисован поверх всего
            var cards = Groups.SelectMany(g => g.Items.Select(i => new { g, i, moved = Places != null && Places.Cards.ContainsKey(g.Id + "|" + i.Id) })).ToList();
            foreach (var c in cards.Where(c => c.moved).Reverse().Concat(cards.Where(c => !c.moved).Reverse())) if (c.i.Box.Contains(q)) return new MapGrip { Item = c.i, Group = c.g, From = c.i.Box.Location, Anchor = c.g.Anchor };
            if (center.Contains(q)) return new MapGrip { Router = true, From = center.Location };
            foreach (MapGroup g in Groups.Reverse()) if (g.Box.Contains(q) && q.Y < g.Box.Y + Top(g)) return new MapGrip { Group = g, From = g.Box.Location, Anchor = g.Anchor };
            return null;
        }
        /// <summary>Устройство под мышью: то, что видно сверху.</summary>
        public MapItem Hit(PointF q) { MapGrip g = Grip(q); return g == null ? null : g.Router ? Router : g.Item; }
        /// <summary>Сдвинуть взятое, пока тянут мышью. Выше заголовка карты и левее края не уходит.</summary>
        public void Move(MapGrip m, float dx, float dy)
        {
            RectangleF b = m.Router ? (Sw == null ? RectangleF.Union(center, cloud) : center) : m.Item != null ? m.Item.Box : m.Group.Box;
            dx = Math.Max(dx, (m.Item != null ? 4 + Pad : 4) - b.X);      // у карточки слева ещё край рамки
            dy = Math.Max(dy, headH + (m.Item != null ? Top(m.Group) : 0) - b.Y);      // заголовок рамки не уходит на заголовок карты
            if (m.Router) { center.Offset(dx, dy); cloud.Offset(dx, dy); if (Router != null) Router.Box = center; }
            else if (m.Item != null) m.Item.Box.Offset(dx, dy);
            else { m.Group.Box.Offset(dx, dy); foreach (MapItem i in m.Group.Items) i.Box.Offset(dx, dy); }
        }
        /// <summary>Отпустили: запомнить место. Потом карту раскладывают заново (Arrange), чтобы рамки обняли карточки.</summary>
        public void Keep(MapGrip m)
        {
            if (!Pin()) return;
            if (m.Router) Places.Router = center.Location;
            else if (m.Item != null) Places.Cards[m.Group.Id + "|" + m.Item.Id] = new PointF(m.Item.Box.X - m.Anchor.X, m.Item.Box.Y - m.Anchor.Y);
            else { Places.Groups[m.Group.Id] = new PointF(m.Anchor.X + m.Group.Box.X - m.From.X, m.Anchor.Y + m.Group.Box.Y - m.From.Y); Places.Moved.Add(m.Group.Id); }
            if (m.Item != null) { Places.Moved.Add(m.Group.Id); Places.Groups[m.Group.Id] = m.Anchor; }      // вынесли карточку - рамка тоже стоит, где поставил человек
            MapPlaces.Save(Key);
        }
        /// <summary>Первое изменение: всё остальное остаётся там, где стоит сейчас, и потом не уползает. false - запоминать нельзя (лист печати).</summary>
        bool Pin()
        {
            if (Places != null) return true; if (Key == "" || Sheet != "") return false;
            Places = MapPlaces.Make(Key, (float)shape, (float)wide); Places.Router = center.Location;
            foreach (MapGroup q in Groups) { Places.Groups[q.Id] = q.Anchor; Places.Cols[q.Id] = Math.Max(1, q.Cols); }
            return true;
        }
        /// <summary>Поставить план помещения (имя из MapPlaces.Take) или убрать его (""). Сначала во всю ширину карты.</summary>
        public void SetPlan(string name) { if (!Pin()) return; Places.Plan = name; Places.PlanW = name == "" ? 0 : Math.Max(300, Size.Width - 2 * Edge); MapPlaces.Save(Key); }
        /// <summary>План крупнее или мельче.</summary>
        public void Scale(float by) { if (Places == null || Places.Plan == "") return; Places.PlanW = Math.Max(150, Math.Min(6000, Places.PlanW * by)); MapPlaces.Save(Key); }
        public bool HasPlan { get { return Places != null && Places.Plan != ""; } }
        const float PlanMost = 6000;      // предел плана на карте по любой стороне: длинная узкая картинка не раздует карту и сохранённую картинку
        RectangleF PlanBox(Image i) { float k = i.Height / (float)Math.Max(1, i.Width), w = Math.Min(Places.PlanW, Math.Min(PlanMost, PlanMost / Math.Max(0.01f, k))); return new RectangleF(Edge, headH, w, w * k); }
        /// <summary>Вернуть раскладку программы для этого вида карты.</summary>
        public void Forget() { if (Key != "") MapPlaces.Drop(Key); Places = null; }

        void Cards(MapGroup g) { for (int i = 0; i < g.Items.Count; i++) g.Items[i].Box = new RectangleF(g.Box.X + Pad + i % g.Cols * (cardW + Gap), g.Box.Y + Top(g) + i / g.Cols * (cardH + Gap), cardW, cardH); }

        public static string Count(int n) { int a = n % 100, b = n % 10; return n + " " + (a > 10 && a < 20 ? "устройств" : b == 1 ? "устройство" : b > 1 && b < 5 ? "устройства" : "устройств"); }

        /// <summary>Что на карте показать нельзя и почему.</summary>
        string Explain()
        {
            var t = new List<string>();
            if (Sw != null)
            {
                string[] free = Sw.Ports.Where(p => !p.Up && !p.Group).Select(p => p.Name).ToArray();
                return "Данные свича " + SwitchPorts.Title(Sw) + " (" + (Sw.Model == "" ? "" : Sw.Model + ", ") + KdgNetScanner.Net.ToText(Sw.Ip) + ") прочитаны в " + Dates.Time(Sw.When) + ". Указана скорость порта: если за ним точка Wi-Fi или обычный свич, у самих устройств она может быть другой."
                    + (free.Length == 0 ? "" : " Ничего не подключено: " + string.Join(", ", free) + ".") + (Below.Count == 0 ? "" : " Порт неизвестен у тех, кто давно ничего не передавал через этот свич: он помнит устройство несколько минут.");
            }
            if (View != MapView.Wifi) t.Add("Обычный свич (неуправляемый, без настройки) на карте не показан, даже если он есть. У него нет своего адреса, поэтому сканеры сети его не видят или видят не всегда, а устройства за ним выглядят подключёнными прямо к роутеру. Это особенность таких свичей, а не ошибка.");
            else t.Add("К какой точке Wi-Fi подключено устройство, при обычном сканировании не видно: это знают только сами точки и роутер.");
            if (View == MapView.All && Below.Any(g => g.Items.Any(i => i.Kind == Virtual))) t.Add("Виртуальные машины работают внутри одного из компьютеров.");
            if (OnAir) t.Add("Этот компьютер сам подключён не кабелем, поэтому почти не различает, кто в сети на кабеле, а кто на Wi-Fi. С компьютера на кабеле карта будет точнее.");
            else t.Add("Кабель или Wi-Fi определяется по скорости ответа, изредка возможна ошибка.");
            if (View != MapView.All && Hidden > 0) t.Add("Не показано: " + Count(Hidden) + ", кабель или Wi-Fi определить не удалось. Смотрите общую карту.");
            if (View != MapView.All && Inside > 0) t.Add("Виртуальные машины (" + Inside + ") тоже только на общей карте: они работают внутри компьютеров.");
            return string.Join(" ", t.ToArray());
        }

        // ---------- рисование ----------
        static readonly StringFormat one = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center };
        static readonly StringFormat mid1 = new StringFormat(one) { Alignment = StringAlignment.Center };

        static GraphicsPath Round(RectangleF r, float q)
        {
            var p = new GraphicsPath(); q *= 2;
            p.AddArc(r.X, r.Y, q, q, 180, 90); p.AddArc(r.Right - q, r.Y, q, q, 270, 90); p.AddArc(r.Right - q, r.Bottom - q, q, q, 0, 90); p.AddArc(r.X, r.Bottom - q, q, q, 90, 90); p.CloseFigure(); return p;
        }
        static void Plate(Graphics g, RectangleF r, float q, Color fill, Color line, float w) { using (GraphicsPath p = Round(r, q)) using (var b = new SolidBrush(fill)) using (var n = new Pen(line, w)) { g.FillPath(b, p); g.DrawPath(n, p); } }
        static void Write(Graphics g, string s, Font f, Color c, RectangleF r, StringFormat how, bool raw = false) 
        {
            if (!raw) s = Lang.T(s);
            using (var b = new SolidBrush(c)) using (var turn = new StringFormat(how))
            {
                // Иврит читается справа налево, но место строки на карте то же: "ближний" край у него правый
                if (Lang.Right(s)) { turn.FormatFlags |= StringFormatFlags.DirectionRightToLeft; if (how.Alignment == StringAlignment.Near) turn.Alignment = StringAlignment.Far; }
                g.DrawString(s, f, b, r, turn);
            }
        }
        static Pen Wire(MapLook c, string link) { var p = new Pen(c.Of(link), 2); if (link == "Wi-Fi") p.DashPattern = new[] { 4f, 2.5f }; else if (link == "") p.DashPattern = new[] { 1f, 2f }; return p; }

        public void Draw(Graphics g, MapLook c, Device picked)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            Write(g, "Карта сети: " + Titles[(int)View] + (Sw == null ? "" : " " + SwitchPorts.Title(Sw)) + Sheet, fTitle, c.Text, new RectangleF(Edge, 10, Size.Width - 2 * Edge, 26), one);
            string sub = (When == DateTime.MinValue ? "" : Sw != null ? "Порты прочитаны " + Dates.Full(When) + ".  " : "Сканирование " + Dates.Full(When) + ".  ") + (Net == "" ? "" : "Сеть " + Net + ".  ") + "На карте " + Count(Total) + (Ips > Total ? ", адресов " + Ips : "") + (Off > 0 ? ", не в сети: " + Off : "") + "." + (Busy == "" ? "" : "  " + Busy);
            Write(g, sub, fSub, c.Muted, new RectangleF(Edge, 36, Size.Width - 2 * Edge, 18), one);
            Image pic = HasPlan && Places.PlanW > 0 ? Places.Picture() : null;
            if (pic != null)      // план помещения под всем остальным, приглушённый, чтобы значки читались
            {
                RectangleF r = PlanBox(pic); g.DrawImage(pic, r);
                using (var veil = new SolidBrush(Color.FromArgb(c.Back.GetBrightness() < 0.5f ? 150 : 110, c.Back))) g.FillRectangle(veil, r.X, r.Y, r.Width, r.Height);
                using (var edge = new Pen(c.Line, 1)) g.DrawRectangle(edge, r.X, r.Y, r.Width, r.Height);
            }

            float x = center.X + center.Width / 2;
            if (Places == null)
            {
                Wires(g, c, Left.Where(q => GatewayCard(q) == null).ToList(), true);
                Wires(g, c, Right.Where(q => GatewayCard(q) == null).ToList(), false);
                foreach (var q in Left.Concat(Right))
                {
                    var via = GatewayCard(q);
                    if (via != null) using (Pen p = Wire(c, "")) Connect(g, p, via.Box, q.Box, false);
                }
                if (Sw == null && Below.Count > 0 && Below[0].Items.Any(i => i.Kind != Virtual)) using (Pen p = Wire(c, "")) g.DrawLine(p, x, center.Bottom, x, Below[0].Box.Y);
            }
            else      // своя раскладка: к каждой рамке своя линия с изломом, откуда бы рамка ни стояла
            {
                foreach (MapGroup q in Left.Concat(Right)) using (Pen p = Wire(c, q.Link)) Connect(g, p, GatewayCard(q) == null ? center : GatewayCard(q).Box, q.Box, Sw == null);
                if (Sw == null && Below.Count > 0 && Below[0].Items.Any(i => i.Kind != Virtual)) using (Pen p = Wire(c, "")) Connect(g, p, center, Below[0].Box, Sw == null);
            }
            if (Sw == null) using (Pen p = new Pen(c.Muted, 2)) g.DrawLine(p, x, cloud.Bottom, x, center.Y);
            if (Sw == null) { Plate(g, cloud, 14, c.Box, c.Muted, 1.2f); Write(g, "Интернет", fSub, c.Text, cloud, mid1); }
            Action middle = () => { if (Router != null) Card(g, c, Router, picked, true); else { Plate(g, center, 8, c.Card, c.Muted, 1.6f); Write(g, "Роутер в этой сети не найден", fSub, c.Muted, center, mid1); } };
            if (Places == null) middle();
            foreach (MapGroup q in Left.Concat(Right).Concat(Below))
            {
                Plate(g, q.Box, 7, pic != null ? Color.FromArgb(120, c.Box) : c.Box, c.Line, 1);      // на плане рамка полупрозрачная: видно, где она стоит
                Write(g, q.Title + (Sw != null && !q.Loose && q.Items.Count < 2 ? "" : " (" + q.Items.Count + ")"), fName, q.Loose ? c.Muted : c.Of(q.Link), new RectangleF(q.Box.X + Pad, q.Box.Y, q.Box.Width - 2 * Pad, Head), one, q.Name.StartsWith("net|"));
                if (q.Note != "") { int i = 0; foreach (string s in q.Note.Split('\n')) Write(g, s, fSub, c.Muted, new RectangleF(q.Box.X + Pad, q.Box.Y + Head - 4 + 15 * i++, q.Box.Width - 2 * Pad, 16), one); }
                if (Places == null) foreach (MapItem i in q.Items) Card(g, c, i, picked, false);
            }
            if (Places != null)      // своя раскладка: рамки могли наехать друг на друга, поэтому сначала все рамки, потом все карточки и роутер поверх
            { foreach (var p in Left.Concat(Right).Concat(Below).SelectMany(q => q.Items.Select(i => new { i, moved = Places.Cards.ContainsKey(q.Id + "|" + i.Id) })).OrderBy(p => p.moved).ToList()) Card(g, c, p.i, picked, false); middle(); }      // вынесенные - последними, поверх

            float y = Size.Height - footH; x = Edge;
            foreach (var l in new[] { new[] { "кабель", "Кабель" }, new[] { "Wi-Fi", "Wi-Fi" }, new[] { "", "Способ подключения неизвестен" } })
            {
                if (!(l[0] == "" && Sw == null && Below.Any(q => q.Items.Any(i => i.Kind != Virtual)) || Left.Concat(Right).Any(q => q.Link == l[0]))) continue;
                using (Pen p = Wire(c, l[0])) g.DrawLine(p, x, y + 8, x + 34, y + 8);
                float w = Wide(g, l[1], fFoot); Write(g, l[1], fFoot, c.Text, new RectangleF(x + 40, y, w + 6, 16), one); x += 40 + w + 26;
            }
            using (var b = new SolidBrush(c.Muted)) using (var way = new StringFormat()) { if (Lang.Right(foot)) way.FormatFlags |= StringFormatFlags.DirectionRightToLeft; g.DrawString(foot, fFoot, b, new RectangleF(Edge, y + 22, Size.Width - 2 * Edge, footH), way); }
        }

        MapItem GatewayCard(MapGroup q)
        {
            return q.Gateway == 0 ? null : Items.FirstOrDefault(i => i != Router && i.All.Any(d => !d.Remote && d.Ip == q.Gateway));
        }
        void Wires(Graphics g, MapLook c, List<MapGroup> l, bool left)
        {
            if (l.Count == 0) return;
            float cy = center.Y + center.Height / 2, from = left ? center.X : center.Right, bus = left ? center.X - Spread / 2 : center.Right + Spread / 2;
            List<float> y = l.Select(q => q.Box.Y + Math.Min(q.Box.Height / 2, Head / 2 + 20)).ToList();
            using (Pen p = l.All(q => q.Link == l[0].Link) ? Wire(c, l[0].Link) : new Pen(c.Muted, 2)) { g.DrawLine(p, from, cy, bus, cy); g.DrawLine(p, bus, Math.Min(cy, y.Min()), bus, Math.Max(cy, y.Max())); }
            for (int i = 0; i < l.Count; i++) using (Pen p = Wire(c, l[i].Link)) g.DrawLine(p, bus, y[i], left ? l[i].Box.Right : l[i].Box.X, y[i]);
        }

        /// <summary>Линия от роутера к рамке: сбоку - через середину по горизонтали, сверху или снизу - по вертикали. Рамка поверх роутера - без линии.</summary>
        static void Connect(Graphics g, Pen p, RectangleF a, RectangleF b, bool sky)
        {
            Action<PointF[]> lines = l => { for (int i = 1; i < l.Length; i++) g.DrawLine(p, l[i - 1].X, l[i - 1].Y, l[i].X, l[i].Y); };
            if (b.X >= a.Right || b.Right <= a.X)
            {
                bool right = b.X >= a.Right; float ay = a.Y + a.Height / 2, by = b.Y + Math.Min(b.Height / 2, Head / 2 + 20), x0 = right ? a.Right : a.X, x1 = right ? b.X : b.Right, mx = (x0 + x1) / 2;
                lines(new[] { new PointF(x0, ay), new PointF(mx, ay), new PointF(mx, by), new PointF(x1, by) });
            }
            else if (b.Y >= a.Bottom || b.Bottom <= a.Y)
            {
                bool down = b.Y >= a.Bottom; float ax = a.X + a.Width / (down || !sky ? 2 : 4f / 3),      // вверх - не через "Интернет"
                    bx = Math.Max(b.X + 20, Math.Min(b.Right - 20, ax)), y0 = down ? a.Bottom : a.Y, y1 = down ? b.Y : b.Bottom, my = (y0 + y1) / 2;
                lines(new[] { new PointF(ax, y0), new PointF(ax, my), new PointF(bx, my), new PointF(bx, y1) });
            }
        }

        void Card(Graphics g, MapLook c, MapItem i, Device picked, bool big)
        {
            RectangleF r = i.Box; bool me = i.Kind == "этот компьютер", hot = picked != null && i.All.Contains(picked); Color t = i.On ? c.Text : c.Muted;
            Plate(g, r, 5, c.Card, hot ? Theme.Caption : big ? c.Text : me ? c.Wired : c.Line, hot ? 2.6f : big || me ? 1.6f : 1);
            MapSign.Draw(g, Sign(i), r.X + 7, r.Y + (r.Height - 22) / 2, !i.On ? c.Muted : big ? c.Text : c.Of(i.Link));
            bool place = i.Place != "" && (big || !ByPlace || i.Link == ""); float x = r.X + 36, w = r.Width - 40, y = r.Y + (r.Height - (place ? 48 : 32)) / 2;
            Write(g, i.Name, fName, t, new RectangleF(x, y, w, 16), one, i.Own); Write(g, i.Sub, fSub, c.Muted, new RectangleF(x, y + 16, w, 16), one);
            if (place) Write(g, i.Place, fSub, c.Place, new RectangleF(x, y + 32, w, 16), one, true);
        }

        internal string Sign(MapItem i)
        {
            if (i == Router && Sw != null) return "net";
            if (i == Router || i.Kind == "точка Wi-Fi" || i.D.What == "Точка Wi-Fi" || i.Kind == "роутер" || Base.IsRouter(i.D.What)) return "wifi";
            string w = i.D.Answered ? i.D.What : Base.KindOf(i.Kind); if (w == "Игровая приставка") return "game"; if (w == "Сервер") return "nas";
            int n = Order(Class(i.D)); return n < 9 ? new[] { "net", "pc", "nas", "phone", "tv", "music", "print", "cam", "home" }[n] : "other";
        }
    }

    /// <summary>Значки устройств, 22 на 22.</summary>
    static class MapSign
    {
        public static void Draw(Graphics g, string s, float x, float y, Color c)
        {
            using (var p = new Pen(c, 1.7f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) using (var f = new SolidBrush(c))
            {
                Action<float, float, float, float> box = (a, b, w, h) => g.DrawRectangle(p, x + a, y + b, w, h), line = (a, b, d, e) => g.DrawLine(p, x + a, y + b, x + d, y + e);
                Action<float, float> dot = (a, b) => g.FillEllipse(f, x + a, y + b, 2.5f, 2.5f);
                Action<float[]> shape = a => g.DrawPolygon(p, Enumerable.Range(0, a.Length / 2).Select(i => new PointF(x + a[i * 2], y + a[i * 2 + 1])).ToArray());
                switch (s)
                {
                    case "pc": box(2, 3, 18, 12); line(11, 15, 11, 19); line(6, 19, 16, 19); break;
                    case "nas": box(4, 2, 14, 18); line(4, 8, 18, 8); line(4, 14, 18, 14); dot(13.5f, 3.8f); dot(13.5f, 9.8f); dot(13.5f, 15.8f); break;
                    case "phone": box(6, 1.5f, 10, 19); line(9.5f, 17.5f, 12.5f, 17.5f); break;
                    case "tv": box(1.5f, 4, 19, 12); line(6, 19, 16, 19); break;
                    case "game": g.DrawArc(p, x + 1.5f, y + 6, 11, 11, 90, 180); g.DrawArc(p, x + 9.5f, y + 6, 11, 11, 270, 180); line(7, 6, 15, 6); line(7, 17, 15, 17); line(5, 11.5f, 9, 11.5f); line(7, 9.5f, 7, 13.5f); dot(14, 10.2f); break;
                    case "music": box(5, 2, 12, 18); g.DrawEllipse(p, x + 7.5f, y + 10, 7, 7); dot(9.8f, 4.6f); break;
                    case "print": box(2, 8, 18, 8); box(6, 2, 10, 6); line(6, 13, 16, 13); line(6, 13, 6, 20); line(6, 20, 16, 20); line(16, 20, 16, 13); break;
                    case "cam": box(2, 6, 12, 9); shape(new[] { 14f, 9, 20, 6, 20, 15, 14, 12 }); break;
                    case "home": shape(new[] { 2f, 11, 11, 2, 20, 11, 17, 11, 17, 20, 5, 20, 5, 11 }); break;
                    case "net": box(1.5f, 7, 19, 8); dot(4.5f, 9.8f); dot(8.5f, 9.8f); dot(12.5f, 9.8f); break;
                    case "wifi": box(2, 13, 18, 6); dot(5, 14.8f); dot(9, 14.8f); g.DrawArc(p, x + 7, y + 7, 8, 8, 215, 110); g.DrawArc(p, x + 3.5f, y + 2.5f, 15, 15, 220, 100); break;
                    default: g.DrawEllipse(p, x + 2, y + 2, 18, 18); dot(9.8f, 14.3f); g.DrawArc(p, x + 8, y + 5.4f, 6, 5.4f, 180, 220); line(11, 10.8f, 11, 12); break;
                }
            }
        }
    }
}
