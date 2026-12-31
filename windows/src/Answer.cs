// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// "Да, это оно": ответ человека, что это за устройство, и своя база таких ответов.
// База общая для компьютеров одного хозяина через папку, в интернет ничего не уходит.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    /// <summary>Ответ о другом устройстве, записанный на этом или соседнем ПК.</summary>
    public class Known
    {
        public string Mac = "", What = "", Brand = "", Model = "", Says = "", Ports = "", Can = "";
        public string Text { get { return Base.Text(What, Brand, Model); } }
    }

    public static class Base
    {
        public static readonly string[] Kinds = {
            "Роутер", "Роутер провайдера", "Точка Wi-Fi", "Коммутатор (свитч)", "NAS-хранилище", "Сервер", "Компьютер", "Ноутбук", "Мини-компьютер", "KVM-консоль", "Смартфон", "Планшет", "Часы или браслет",
            "Телевизор", "ТВ-приставка", "Игровая приставка", "Колонка или саундбар", "Ресивер или усилитель", "Аудиоплеер", "Интернет-радио", "Принтер или МФУ", "Камера", "Видеорегистратор", "IP-телефон", "Платёжный терминал",
            "Умная розетка или выключатель", "Умный свет", "Датчик", "Центр умного дома", "Термостат или отопление", "Кондиционер", "Холодильник", "Стиральная машина", "Кухонная техника", "Робот-пылесос", "Сушильная машина", "Пылесос", "Климатическая техника", "Бытовая техника", "Садовая техника", "Электронная книга", "Другое" };

        // Слово из догадки программы - строка списка. Порядок важен: "точка Wi-Fi" раньше "роутера"
        static readonly string[][] Map = {
            new[] { "телевизор или", "" }, new[] { "или телевизор", "" }, new[] { "роутер или", "" }, new[] { "iPhone или", "" }, new[] { "Xbox или", "" },
            new[] { "коммутатор", "Коммутатор (свитч)" }, new[] { "точка Wi-Fi", "Точка Wi-Fi" }, new[] { "роутер", "Роутер" }, new[] { "NAS-хранилище", "NAS-хранилище" }, new[] { "KVM", "KVM-консоль" }, new[] { "Raspberry", "Мини-компьютер" }, new[] { "умного дома", "" }, new[] { "сервер", "Сервер" },
            new[] { "телевизор", "Телевизор" }, new[] { "Apple TV", "ТВ-приставка" }, new[] { "ТВ-приставк", "ТВ-приставка" }, new[] { "PlayStation", "Игровая приставка" }, new[] { "Xbox", "Игровая приставка" }, new[] { "Nintendo", "Игровая приставка" }, new[] { "Steam Deck", "Игровая приставка" },
            new[] { "радио", "Интернет-радио" }, new[] { "аудиоплеер", "Аудиоплеер" }, new[] { "ресивер", "Ресивер или усилитель" }, new[] { "колонк", "Колонка или саундбар" }, new[] { "3D-принтер", "Другое" }, new[] { "принтер", "Принтер или МФУ" },
            new[] { "видеорегистратор", "" }, new[] { "камера", "Камера" }, new[] { "IP-телефон", "IP-телефон" }, new[] { "iPhone", "Смартфон" }, new[] { "iPad", "Планшет" }, new[] { "смартфон", "Смартфон" }, new[] { "часы", "Часы или браслет" },
            new[] { "свет", "Умный свет" }, new[] { "кондиционер", "Кондиционер" }, new[] { "холодильник", "Холодильник" }, new[] { "стиральная", "Стиральная машина" }, new[] { "кухонная", "Кухонная техника" }, new[] { "робот-пылесос", "Робот-пылесос" },
            new[] { "пылесос или очиститель", "Бытовая техника" }, new[] { "пылесос", "Пылесос" }, new[] { "сушильная", "Сушильная машина" }, new[] { "климатическая", "Климатическая техника" }, new[] { "бытовая техника", "Бытовая техника" }, new[] { "бытовую технику", "Бытовая техника" }, new[] { "садовая", "Садовая техника" }, new[] { "термостат", "Термостат или отопление" },
            new[] { "кассу или", "" }, new[] { "платёжный терминал", "Платёжный терминал" }, new[] { "компьютер", "Компьютер" } };
        public static bool IsRouter(string what) { return what == "Роутер" || what == "Роутер провайдера"; }
        public static string KindOf(string guess) { foreach (string[] m in Map) if (guess.IndexOf(m[0], StringComparison.OrdinalIgnoreCase) >= 0) return m[1]; return ""; }

        // Марки, которые видно в названии производителя. Первое слово ищем, второе показываем
        static readonly string[] Brands = {
            "Apple", "Samsung", "Xiaomi", "Huawei", "Honor", "Google", "Motorola", "Nokia", "OPPO", "OnePlus", "Sony", "LG Electronics=LG", "Hisense", "Philips", "Panasonic", "TCL", "Sharp", "Roku", "Amazon",
            "Verifone", "Ingenico", "PAX Computer=PAX", "BBPOS", "Dspread", "Clover Network=Clover", "Sunmi", "Toast, Inc=Toast", "Synology", "QNAP", "TerraMaster=TerraMaster", "Asustor", "Cisco", "Ruckus", "Ubiquiti", "MikroTik", "Routerboard=MikroTik", "NETGEAR", "D-Link", "Zyxel", "TP-Link", "Tenda", "Keenetic", "AVM=AVM", "Aruba", "Sipeed", "Raspberry", 
            "ASUSTek=ASUS", "Micro-Star=MSI", "Dell", "Lenovo", "Hewlett Packard=HP", "HP Inc=HP", "Acer", "Gigabyte", "Intel Corporate=", "Microsoft", "Nintendo", "Valve",
            "Canon", "Brother", "Epson", "Kyocera", "Lexmark", "Xerox", "Hikvision", "Dahua", "Reolink", "Axis", "Sonos", "Bose", "Denon", "Marantz", "Yamaha", "Onkyo", "Pioneer", "WiiM", "Linkplay=", "Bosch", "Siemens", "BSH", "Miele", "Electrolux", "Whirlpool", "Haier", "Midea", "Gree", "Daikin", "Mitsubishi Electric", "Arcelik", "Smeg", "Versuni", "Dyson",
            "iRobot", "Roborock", "Dreame", "Liebherr", "Groupe SEB", "SharkNinja", "Shelly", "Yealink", "Grandstream" };
        public static List<string> BrandList(IEnumerable<Device> mine)
        {
            return Brands.Select(b => b.Split('=').Last()).Concat(mine.Select(d => d.Brand)).Concat(shared.Select(x => x.Brand)).Where(b => b != "").Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(b => b, StringComparer.OrdinalIgnoreCase).ToList();
        }
        /// <summary>Марка по названию производителя; пусто, если это только изготовитель чипа или марка нам не известна.</summary>
        public static string BrandOf(string s)
        {
            s = s ?? ""; if (s == "") return "";
            string c; lock (brandSeen) if (brandSeen.TryGetValue(s, out c)) return c;
            c = "";
            foreach (KeyValuePair<Regex, string> b in BrandRx.Value) if (b.Key.IsMatch(s)) { c = b.Value; break; }
            if (c == "") c = Brands.Select(b => b.Split('=').Last()).FirstOrDefault(b => b != "" && string.Equals(b, s.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";      // уже марка: "LG", "HP" - та же марка
            lock (brandSeen) { if (brandSeen.Count >= 5000) brandSeen.Clear(); brandSeen[s] = c; }      // полный - начинаем заново, новые значения не идут мимо кеша (Джон 191)
            return c;
        }
        // 1.39: выражения строятся один раз, ответы помнятся - марку из ответов устройств спрашивают тысячи раз за скан (Джон 190)
        static readonly Dictionary<string, string> brandSeen = new Dictionary<string, string>();
        static readonly Lazy<List<KeyValuePair<Regex, string>>> BrandRx = new Lazy<List<KeyValuePair<Regex, string>>>(() => Brands.Select(b => { string[] p = b.Split('='); return new KeyValuePair<Regex, string>(new Regex(@"(^|[^\p{L}\d])" + Regex.Escape(p[0]) + @"($|[^\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), p.Last()); }).ToList());

        /// <summary>Вариант для меню: вид устройства на языке программы, марка и модель как есть.</summary>
        public static string Shown(string[] r) { string w = Text(r[0], "", ""), m = Text("", r[1], r[2]); return w == "" ? m : Lang.T(w) + " " + m; }
        public static string Text(string what, string brand, string model)
        {
            if (what == "Другое") what = "";
            if (what == "Коммутатор (свитч)") what = "Коммутатор";
            if (model.StartsWith(brand + " ", StringComparison.OrdinalIgnoreCase)) brand = "";
            return string.Join(" ", new[] { what, brand, model }.Where(x => x != "").ToArray());
        }

        // ---------- проверка названия ----------
        static readonly HashSet<string> Plain = new HashSet<string>(("белый белая белое беленький чёрный черный чёрная черная черненький серый серая синий старый старая новый новая большой маленький мой моя моё наш роутер модем свитч коммутатор " +
            "хаб точка камера телевизор телик тв принтер телефон смартфон айфон ноутбук ноут компьютер комп пк кубик колонка радио плеер приставка розетка лампа лампочка холодильник чайник пылесос коробка коробочка штука устройство нас сервер вайфай wifi wi-fi " +
            "не знаю незнаю нет без названия модель в на из для и дома офис кухня зал спальня white black grey my old new router switch hub modem camera tv printer phone laptop computer speaker unknown none test model home device").Split(' '));

        public static string Norm(string s) { return Regex.Replace(s ?? "", @"[^\p{L}\d+]", "").ToUpperInvariant(); }

        /// <summary>Что не так с моделью: "!" в начале - сохранить нельзя, иначе предупреждение. Пусто - всё хорошо.</summary>
        public static string Check(string model, string brand, Device d)
        {
            string s = model.Trim(), n = Norm(s);
            if (n == "") return "!Впишите модель с наклейки или отметьте \"Не знаю модель\".";
            if (n.Length < 2) return "!Слишком коротко. Нужна модель целиком, как на наклейке.";
            string[] w = s.ToLowerInvariant().Split(new[] { ' ', ',', '.', '-', '_', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
            if (w.All(Plain.Contains) || Plain.Contains(s.ToLowerInvariant())) return "!Это описание, а не модель. Своё название впишите ниже, в \"Моё название\".";
            if (n == Norm(brand)) return "!Это марка, а нужна модель: посмотрите на наклейке.";
            uint ip; string mac = d.Mac.Replace("-", "");
            if (Net.ParseMac(s) != null || mac != "" && n.Contains(mac)) return "!Это MAC-адрес, а не модель. Модель на наклейке рядом.";
            if (Net.TryParse(s, out ip)) return "!Это IP-адрес, а не модель.";
            if (Regex.IsMatch(s, @"^\s*(S/?N|serial|серийный)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return "!Это серийный номер. Нужна строка Model или M/N.";
            if (n.Length >= 11 && n.Count(char.IsDigit) >= 8 && !s.Contains(" ")) return "Похоже на серийный номер (S/N). Проверьте, что это строка Model или M/N.";
            if (!Regex.IsMatch(s, "[A-Za-z0-9]")) return "Модель обычно пишут латинскими буквами и цифрами.";
            return "";
        }

        /// <summary>Похожая модель той же марки, уже записанная раньше: вероятно, опечатка.</summary>
        public static string Near(string model, string brand, IEnumerable<string[]> known)
        {
            string n = Norm(model);
            if (n.Length < 4) return "";
            foreach (string[] k in known.Where(k => k[1] != "" && (brand == "" || k[0] == "" || Norm(k[0]) == Norm(brand))))
            {
                if (k[1] == model.Trim()) return "";
            }
            foreach (string[] k in known.Where(k => k[1] != "" && (brand == "" || k[0] == "" || Norm(k[0]) == Norm(brand))))
                if (Norm(k[1]) == n || Distance(Norm(k[1]), n) <= (n.Length >= 8 ? 2 : 1)) return k[1];
            return "";
        }
        static int Distance(string a, string b)
        {
            var p = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int diag = p[0]; p[0] = i;
                for (int j = 1; j <= b.Length; j++) { int t = p[j]; p[j] = Math.Min(Math.Min(p[j], p[j - 1]) + 1, diag + (a[i - 1] == b[j - 1] ? 0 : 1)); diag = t; }
            }
            return p[b.Length];
        }

        // ---------- база ----------
        static volatile Known[] shared = new Known[0];      // ответы с других ПК
        static volatile Known[] own = new Known[0];
        public static List<string[]> Models() { return own.Concat(shared).Select(x => new[] { x.Brand, x.Model }).ToList(); }

        static string Signs(Device d) { return string.Join(",", d.Ports.Concat(d.TvPorts).Distinct().OrderBy(x => x).Select(x => x.ToString()).ToArray()); }
        static string Abilities(Device d) { return string.Join(",", d.Services.OrderBy(x => x, StringComparer.Ordinal).ToArray()); }

        /// <summary>1.39 A3: снимок изменился - общую папку надо переписать (SyncBase).</summary>
        public static volatile bool Stale;
        static volatile HashSet<string> argued = new HashSet<string>();
        static string ownSign = null;
        /// <summary>1.39 A3, одно место: снимок своей базы и споров из списка. Вызывается в конце любого изменения списка (Rebuild, SaveList).
        /// Спор - свойство MAC: спор на любой строке MAC делает спорными все строки этого MAC. Строка без MAC спорна только сама (Device.SaysAlso).</summary>
        public static void Own(IEnumerable<Device> mine)
        {
            var list = mine.ToList(); Settle(list); Snapshot(list);
        }
        /// <summary>1.39 A3 (координатор 23.12), шаг до снимка: только вычисляемые отметки, данные строк не меняются.
        /// Пока на какой-то строке MAC свой спор, остальные строки MAC отмечены его вариантами: их модель не видит ни один вывод.
        /// Спора нет, а точные модели строк одного MAC разные - все строки показывают самую свежую.</summary>
        internal static void Settle(List<Device> list)
        {
            foreach (Device d in list) { d.MacDispute = ""; d.MacView = null; }
            foreach (var g in list.Where(d => d.Mac != "").GroupBy(d => d.Mac))
            {
                Device src = g.Where(d => d.SaysAlso != "").OrderByDescending(d => d.SaysUtc).ThenBy(d => d.Ip).FirstOrDefault();      // равные даты - меньший IP (Джон 201)
                if (src != null) { foreach (Device d in g) if (d.SaysAlso == "") d.MacDispute = src.SaysAlso; continue; }
                Device top = g.Where(d => d.SaysRank == 2).OrderByDescending(d => d.SaysUtc).ThenBy(d => d.Ip).FirstOrDefault(); if (top == null) continue;
                foreach (Device d in g) if (d != top && d.SaysRank == 2 && !Evidence.Same(d.OwnModel, top.OwnModel)) d.MacView = new[] { top.OwnSays, top.OwnModel, top.OwnFrom };
            }
        }
        static void Snapshot(List<Device> list)
        {
            var a = new HashSet<string>(list.Where(d => d.SaysAlso != "" && d.Mac != "").Select(d => d.Mac));
            var o = list.Where(d => d.Answered && d.HasOui).Select(d => new Known { Mac = d.Mac, What = d.What, Brand = d.Brand, Model = d.Model, Says = a.Contains(d.Mac) ? "" : d.Says, Ports = Signs(d), Can = Abilities(d) }).ToArray();
            Func<string[], string> one = f => string.Concat(f.Select(x => x.Length + ":" + x).ToArray());      // длина перед каждым полем: разделитель внутри значения не склеивает разные снимки (Джон 198 C35)
            string sign = string.Join("\n", o.Select(k => one(new[] { k.Mac, k.What, k.Brand, k.Model, k.Says, k.Ports, k.Can })).OrderBy(x => x, StringComparer.Ordinal).Concat(a.OrderBy(x => x, StringComparer.Ordinal)).ToArray());
            own = o; argued = a;
            if (sign != ownSign) { if (ownSign != null) Stale = true; ownSign = sign; }
        }
        /// <summary>Модель устройства спорна: после Settle спор MAC стоит на каждой его строке.</summary>
        public static bool Argued(Device d) { return d.SaysAlso != "" || d.MacDispute != ""; }

        /// <summary>Что база говорит об устройстве. sure: 2 - это же самое устройство (тот же MAC), 1 - та же модель, 0 - только похоже.</summary>
        /// <summary>1.39 A3: что подставить в окно ответа - вид, марка, модель. Одна функция для Windows и Linux; окно сверяет её же перед сохранением.
        /// При споре модели (SaysAlso) модель не даёт ни один автоматический источник: ни ответ устройства, ни своя база по OUI, ни открытые базы.
        /// Остаются ответ владельца и запись по полному MAC.</summary>
        /// <summary>Модель названа в строке целиком: DS218 не совпадает с DS218+ (Джон 194 C2).</summary>
        static bool Whole(Device d, Known x)
        {
            // Модель названа целиком: коды сравниваются после удаления разделителей, "+" значим. DS218 не DS218+, USG20 не USG20-VPN,
            // а USG20 VPN и USG20-VPN - одно (Джон 194 C2, 195 C12, C16). Марка перед кодом не мешает
            string m = Norm(x.Model); if (m == "") return false;
            Match p = Regex.Match(d.Says, @"^(\S.*?) \((.+)\)$");
            string said = Norm(d.SaysModel != "" ? d.SaysModel : p.Success ? p.Groups[1].Value : d.Says);
            return said == m || said == Norm(x.Brand) + m;
        }
        /// <summary>1.41, единый принцип для всех видов: вид понятен, а марка и модель нет - предложить указать их. Ответившего не беспокоим: "Не знаю модель" - тоже ответ.</summary>
        public static bool NoModel(Device d)
        {
            string g = Kind.Guess(d); if (d.Answered || g == "этот компьютер" || KindOf(g) == "" || Prefill(d, null)[2] != "") return false;
            Hit h = Library.Find(d); return h == null || h.Weak || h.Model == "" || Library.Better(d, g) != h.Text;      // модель уже видна в строке - обычное "Да, это оно"
        }
        public static string YesText(Device d) { return d.Answered ? "Изменить ответ, что это..." : Kind.What(d) == "" ? "Указать, что это..." : NoModel(d) ? "Указать марку и модель..." : "Да, это оно..."; }
        public static string[] Prefill(Device d, IEnumerable<Device> all)
        {
            int sure; Known b = Find(d, out sure); bool dispute = all == null ? Argued(d) : d.SaysAlso != "" || d.Mac != "" && all.Any(x => x.Mac == d.Mac && x.SaysAlso != "");      // окно - по живому списку, остальное - по снимку      // спор на любой строке этого MAC (Джон 195 C10)
            if (dispute && b != null && sure < 2) { b = null; sure = 0; }
            Match m = Kind.PrinterElse(d) ? Match.Empty : Regex.Match(d.Says, @"^(\S.{1,40}?) \((.+)\)$");      // 1.41: модель чужого принтера к ПК и NAS не относится
            string maker = BrandOf(dispute || Kind.PrinterElse(d) ? "" : Kind.Who(d) != "" ? Kind.Who(d) : m.Success ? m.Groups[2].Value : ""); string[] self = dispute ? null : Kind.SelfModel(d);
            if (self != null && Kind.NewMaker(d)) maker = self[0]; else if (maker == "") maker = BrandOf(d.Vendor); if (maker == "" && Regex.IsMatch(Kind.Guess(d), "iPhone|iPad|Apple")) maker = "Apple";
            string what = d.Answered ? d.What : b != null && sure > 0 ? b.What : Kind.IsProvider(d) ? "Роутер провайдера" : Kind.Guess(d) == "похоже на NAS-хранилище" ? "" : KindOf(Kind.Guess(d));      // одна марка карты - вид не подставляем (Джон 227 Р2)
            string brand = d.Answered ? d.Brand : b != null && sure > 0 ? b.Brand : maker;
            string model = d.Answered ? d.Model : b != null && sure > 0 ? b.Model : self != null ? self[1] : "";      // 1.42.1: модель видна в столбце - она же и в окне
            // Марку и модель, которые показаны в таблице из открытых баз, тоже подставляем: "Да" значит согласие именно с тем, что видно
            Hit h = d.Answered || b != null && sure > 0 ? null : Library.Find(d);
            if (h != null && !h.Weak && h.Brand != "" && Library.Better(d, Kind.Guess(d)) == h.Text && (brand == "" || BrandOf(h.Brand) == BrandOf(brand)))
            {
                string hk = KindOf(h.Kind); if (hk != "" && (what == "" || !Kinds.Contains(what))) what = hk;
                brand = h.Brand; if ((model == "" || self != null && Kind.What(d) == h.Text) && h.Model != "" && !h.Caught && !dispute) model = h.Model;
            }
            return new[] { what ?? "", brand ?? "", model ?? "" };
        }
        public static Known Find(Device d, out int sure)
        {
            sure = 0;
            if (own.Length + shared.Length == 0 || d.Mac == "") return null;
            Known k = shared.FirstOrDefault(x => x.Mac == d.Mac);
            if (k != null) { sure = 2; return k; }
            if (Kind.IsRandom(d.Mac) || d.Mac.Length < 8) return null;
            if (Kind.PrinterElse(d)) return null;      // назвался моделью подключённого принтера: такой же принтер в базе - не это устройство (Джон 278)
            if (Argued(d)) return null;      // у самого устройства спор модели: подтверждение только по полному MAC (Джон 196 C20)
            string oui = d.Mac.Substring(0, 8);
            List<Known> near = own.Concat(shared).Where(x => x.Mac != d.Mac && x.Model != "" && x.Mac.StartsWith(oui) && !Kind.IsRandom(x.Mac) && !argued.Contains(x.Mac)).ToList();
            if (near.Count == 0) return null;
            // Та же модель: устройство само её называет. Одинаковые порты этого не доказывают: у всех NAS одной марки они одни и те же
            List<Known> same = near.Where(x => d.Says != "" && x.Says == d.Says && Whole(d, x)).ToList();
            if (One(same)) { sure = 1; return same[0]; }
            string ports = Signs(d), can = Abilities(d);
            if (ports + can == "") return null;
            same = near.Where(x => x.Ports == ports && x.Can == can && (x.Says == d.Says || x.Says == "" || d.Says == "")).ToList();
            return One(same) ? same[0] : null;
        }
        static bool One(List<Known> l) { return l.Count > 0 && l.Select(x => Norm(x.Brand + x.Model)).Distinct().Count() == 1; }

        // Каждый ПК пишет в общую папку только свой файл и читает остальные: затереть друг друга они не могут
        static string Mine { get { return "devices-" + Regex.Replace(Environment.MachineName, @"[^\w-]", "_") + ".xml"; } }

        /// <summary>Записать свои ответы и прочитать чужие. Папка сетевая и может не отвечать: вызывать не из окна.</summary>
        public static string Sync(string dir)
        {
            if (dir == "") { shared = new Known[0]; return ""; }
            try
            {
                if (!Directory.Exists(dir)) return "Общая папка базы недоступна: " + dir;
                var root = new XElement("known", new XAttribute("version", 1));
                foreach (Known k in own)
                    root.Add(new XElement("device", new XAttribute("mac", k.Mac), new XAttribute("what", k.What), new XAttribute("brand", k.Brand), new XAttribute("model", k.Model), new XAttribute("says", Store.Clean(k.Says)), new XAttribute("ports", k.Ports), new XAttribute("can", Store.Clean(k.Can))));
                string file = Path.Combine(dir, Mine), text = root.ToString();
                if (Store.Ready && (own.Length > 0 || File.Exists(file))) if (!File.Exists(file) || File.ReadAllText(file) != text) File.WriteAllText(file, text);
                var l = new List<Known>();
                foreach (FileInfo f in new DirectoryInfo(dir).GetFiles("devices-*.xml").Where(f => !f.Name.Equals(Mine, StringComparison.OrdinalIgnoreCase) && f.Length < 2000000).Take(50))
                    try { l.AddRange(Read(f.FullName)); } catch (XmlException) { } catch (IOException) { }      // сосед как раз пишет: прочитаем в другой раз
                shared = l.ToArray();
                return "";
            }
            catch (IOException ex) { return "Общая папка базы: " + ex.Message; }
            catch (UnauthorizedAccessException ex) { return "Общая папка базы: " + ex.Message; }
        }

        static List<Known> Read(string path)
        {
            using (XmlReader r = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                return XDocument.Load(r).Root.Elements("device").Take(5000).Select(e => new Known { Mac = Get(e, "mac"), What = Kinds.Contains(Get(e, "what")) ? Get(e, "what") : "Другое", Brand = Get(e, "brand"), Model = Get(e, "model"), Says = Get(e, "says"), Ports = Get(e, "ports"), Can = Get(e, "can") })
                    .Where(x => Net.ParseMac(x.Mac) != null && x.Text != "").ToList();
        }
        static string Get(XElement e, string n)
        {
            XAttribute a = e.Attribute(n); string s = a == null ? "" : new string(a.Value.Where(c => !char.IsControl(c)).ToArray());
            int max = n == "what" || n == "brand" || n == "model" ? 60 : 1000; return s.Length > max ? s.Substring(0, max) : s;
        }
    }
}
