// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// 1.39 этап A1: таблица способов - как устройства называют себя. Встроенный набор (то, что программа уже умеет) + строки из
// подписанной общей базы (people.xml, секция <methods>). Строки базы только ДОБАВЛЯЮТ способы: встроенные id зарезервированы.
// В этапе A таблица ничего не делает в сети: она разбирает только уже полученные ответы (TXT Bonjour, описание UPnP).
// Проект и ограничения: reports\Сканер_1.39_этап_A_проект_2026-12-23.md, разделы 8-9.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace KdgNetScanner
{
    public sealed class Method
    {
        public string Id = "", Family = "", Service = "", Key = "", Level = "", Brand = "", BrandKey = "", Kind = "";
        public bool Builtin;
    }

    public static class Methods
    {
        public const int MaxRows = 500, MaxSectionBytes = 64 * 1024, MaxFromTable = 20;
        public static readonly string[] Levels = { "model", "family", "kind", "name" };
        // Семейства, которые этап A исполняет: разбор уже полученных ответов, без новых запросов
        public static readonly string[] Families = { "mdns-txt", "upnp-xml" };
        // Допустимые атрибуты по семействам. Любой другой (when, port, path, share...) - строка не берётся
        static readonly Dictionary<string, string[]> Allowed = new Dictionary<string, string[]>
        {
            { "mdns-txt", new[] { "id", "family", "service", "key", "level", "brand", "brandkey", "kind" } },
            { "upnp-xml", new[] { "id", "family", "key", "level", "brand", "brandkey", "kind" } },
        };
        static readonly Regex IdRx = new Regex(@"^[a-z0-9][a-z0-9-]{1,31}\z", RegexOptions.CultureInvariant),
            ServiceRx = new Regex(@"^_[a-z0-9-]{1,30}\._(tcp|udp)\z", RegexOptions.CultureInvariant),
            KeyRx = new Regex(@"^[A-Za-z0-9_-]{1,32}\z", RegexOptions.CultureInvariant);

        /// <summary>То, что программа уже умеет (1.38 и этап 0). Описывает существующий разбор; правила очистки остаются в коде.</summary>
        /// <summary>1.39 (Джон 233 Р3): коды, которые программа ставит сама, без строки таблицы (ответы IPP, eSCL, WSD). Заняты, как и встроенные.</summary>
        public static readonly string[] Direct = { "ipp-model", "escl-model", "wsd-model" };
        public static readonly IList<Method> Builtin = new List<Method>
        {
            B("airplay-model", "mdns-txt", "_airplay._tcp", "model", "model", "manufacturer"),
            B("googlecast-md", "mdns-txt", "_googlecast._tcp", "md", "model", ""),
            B("googlecast-fn", "mdns-txt", "_googlecast._tcp", "fn", "name", ""),
            B("airplay-integrator", "mdns-txt", "_airplay._tcp", "integrator", "name", ""),      // запасная марка AirPlay (если нет manufacturer): уровень "name" - сам моделью не бывает
            B("ipp-ty", "mdns-txt", "_ipp._tcp", "ty", "model", ""),
            B("ipps-ty", "mdns-txt", "_ipps._tcp", "ty", "model", ""),
            B("hap-md", "mdns-txt", "_hap._tcp", "md", "model", ""),
            B("device-info-model", "mdns-txt", "_device-info._tcp", "model", "model", ""),
            B("cisco-sb-model", "mdns-txt", "_csco-sb._tcp", "model", "model", ""),
            B("upnp-model", "upnp-xml", "", "modelName", "model", "manufacturer"),
            B("upnp-name", "upnp-xml", "", "friendlyName", "name", ""),
            B("upnp-line", "upnp-xml", "", "friendlyName", "model", ""),      // код линейки в имени (DABMAN i200)
            B("upnp-nas", "upnp-xml", "", "modelName", "model", "manufacturer"),      // NAS с 445: только коды линеек
        }.AsReadOnly();
        /// <summary>id встроенного способа уровня "модель" для точной службы и ключа TXT, "" - такого нет.</summary>
        internal static string BuiltinModel(string service, string key)
        {
            Method m = Builtin.FirstOrDefault(b => b.Family == "mdns-txt" && b.Level == "model" && b.Service == service && string.Equals(b.Key, key, StringComparison.OrdinalIgnoreCase));
            return m == null ? "" : m.Id;
        }
        static Method B(string id, string family, string service, string key, string level, string brandKey)
        {
            return new Method { Id = id, Family = family, Service = service, Key = key, Level = level, BrandKey = brandKey, Builtin = true };
        }

        /// <summary>Секция способов из корня базы. null - секции нет или она целиком не годится (тогда только встроенные).
        /// skipped - сколько строк не взято. Вызывать только после проверки подписи всего файла.</summary>
        public static List<Method> FromBase(XElement root, out int skipped)
        {
            skipped = 0;
            if (root == null) return null;
            var sections = root.Elements("methods").Take(2).ToList();
            if (sections.Count != 1) return null;      // нет или две - не гадаем, какая настоящая
            XElement s = sections[0];
            if ((string)s.Attribute("version") != "1" || System.Text.Encoding.UTF8.GetByteCount(s.ToString(SaveOptions.DisableFormatting)) > MaxSectionBytes) return null;
            var rows = s.Elements().Take(MaxRows + 1).ToList();
            if (rows.Count > MaxRows) return null;
            // Повтор id считаем по всем строкам, и по испорченным тоже: из двух строк с одним id не берётся ни одна
            var seen = new HashSet<string>(); var twice = new HashSet<string>(Builtin.Select(b => b.Id).Concat(Direct));
            foreach (XElement e in rows) { string id = (string)e.Attribute("id") ?? ""; if (!seen.Add(id)) twice.Add(id); }
            var taken = new List<Method>();
            foreach (XElement e in rows)
            {
                Method m = Row(e);
                if (m == null || twice.Contains(m.Id)) { skipped++; continue; }      // не годится, встроенный id или повтор
                taken.Add(m);
            }
            return taken;
        }

        /// <summary>Одна строка. null - не годится.</summary>
        internal static Method Row(XElement e)
        {
            if (e == null || e.Name != "m" || e.HasElements || e.Value.Trim() != "") return null;
            string family = Attr(e, "family"); string[] allowed;
            if (family == null || !Allowed.TryGetValue(family, out allowed)) return null;      // http-json, http-xml и прочие - не в этапе A
            if (e.Attributes().Any(a => a.Name.Namespace != XNamespace.None || !allowed.Contains(a.Name.LocalName))) return null;
            var m = new Method
            {
                Id = Attr(e, "id") ?? "", Family = family, Service = Attr(e, "service") ?? "", Key = Attr(e, "key") ?? "", Level = Attr(e, "level") ?? "",
                Brand = Attr(e, "brand") ?? "", BrandKey = Attr(e, "brandkey") ?? "", Kind = Attr(e, "kind") ?? "",
            };
            if (!IdRx.IsMatch(m.Id) || !KeyRx.IsMatch(m.Key) || !Levels.Contains(m.Level)) return null;
            if (family == "mdns-txt" && !ServiceRx.IsMatch(m.Service)) return null;
            if ((e.Attribute("brand") == null) == (e.Attribute("brandkey") == null) || m.Brand + m.BrandKey == "") return null;      // марка - ровно одно: постоянная или из поля
            if (m.BrandKey != "" && !KeyRx.IsMatch(m.BrandKey)) return null;
            if (m.Brand.Length > 40 || m.Brand.Any(char.IsControl) || m.Brand != m.Brand.Trim()) return null;
            if (m.Kind != "" && !Base.Kinds.Contains(m.Kind)) return null;
            return m;
        }
        static string Attr(XElement e, string n) { XAttribute a = e.Attribute(n); return a == null ? null : a.Value; }

        // 1.39 A4 (решение 23.12): таблица называет только службы и марки, а ключи полей - только из этих списков программы.
        // Так из ответа устройства нельзя взять пароль, имя или номер, как бы ни был записан ключ. Новые ключи добавляются выпуском.
        // Списки собраны по известным маркам: принтеры и МФУ (IPP, LPD, AirPrint), Apple, Google Cast, HomeKit, Sonos, Philips Hue, Shelly, Bose, Spotify Connect, UPnP/DLNA.
        // md - Google Cast, HomeKit; model - AirPlay, device-info, многие NAS и медиаплееры; ty, product, usb_MDL - принтеры и МФУ (IPP, LPD, eSCL);
        // modelid - Philips Hue; mdl - Ubiquiti и прочие; am - AirPlay-приёмники RAOP; mdnm - Sonos; hw_model, model_name, modelName, deviceModel, device_model - разные медиаустройства;
        // board - ESPHome (плата); prod - Lutron и другие умные дома. Значение каждого всё равно проверяется: буквы и цифры, без MAC и номеров.
        public static readonly string[] TxtModelKeys = { "md", "model", "ty", "product", "usb_MDL", "modelid", "mdl", "am", "mdnm", "hw_model", "model_name", "modelName", "deviceModel", "device_model", "board", "prod" };
        public static readonly string[] TxtBrandKeys = { "manufacturer", "mfg", "usb_MFG", "vendor", "vn", "mf", "brand", "integrator", "manufacturer_name" };
        public static readonly string[] XmlModelKeys = { "modelName", "modelNumber" };
        public static readonly string[] XmlBrandKeys = { "manufacturer" };
        internal static readonly HashSet<string> TxtKeys = new HashSet<string>(TxtModelKeys.Concat(TxtBrandKeys), StringComparer.OrdinalIgnoreCase),
            XmlKeys = new HashSet<string>(XmlModelKeys.Concat(XmlBrandKeys), StringComparer.OrdinalIgnoreCase);
        /// <summary>Строка таблицы, которую этап A исполняет: не встроенная, уровень model/family/kind (name - только в будущих выпусках),
        /// ключ и ключ марки - из списков программы, и не повтор встроенной пары служба+ключ.</summary>
        internal static bool Runs(Method m)
        {
            if (m == null || m.Builtin || m.Level == "name") return false;
            bool txt = m.Family == "mdns-txt";
            if (!(txt ? TxtModelKeys : XmlModelKeys).Contains(m.Key, StringComparer.OrdinalIgnoreCase)) return false;
            if (m.BrandKey != "" && !(txt ? TxtBrandKeys : XmlBrandKeys).Contains(m.BrandKey, StringComparer.OrdinalIgnoreCase)) return false;
            return !Builtin.Any(b => b.Family == m.Family && b.Service == m.Service && string.Equals(b.Key, m.Key, StringComparison.OrdinalIgnoreCase));
        }
        /// <summary>Строки таблицы для одного скана (без встроенных).</summary>
        internal static IList<Method> TableOfScan()
        {
            try { return Snapshot().Where(Runs).ToList().AsReadOnly(); }
            catch (Exception) { return new List<Method>().AsReadOnly(); }      // база не читается - только встроенные
        }

        /// <summary>Набор для одного скана: встроенные + строки принятой базы (если база не выключена). Скан держит этот список до конца.</summary>
        public static IList<Method> Snapshot()
        {
            List<Method> extra = People.Off ? null : People.MethodsOfBase();
            var l = new List<Method>(Builtin); if (extra != null) l.AddRange(extra);
            return l.AsReadOnly();
        }
    }

    /// <summary>1.39 этап A2: одно сведение об устройстве - какой способ, что сказал (Says - строка для показа, Model - модель отдельно, Name - имя рядом, для CodeLike), по какому правилу встаёт.</summary>
    internal sealed class Evidence
    {
        public const string Set = "set", Over = "over", Bonjour = "bonjour", IfNone = "ifnone", Raw = "raw";      // raw - сведение как пришло, до объединения: в выбор не входит, нужно для конфликта (A3)
        public readonly string Id, Rule, Says, Model, Name, Field, Instance, Brand, Key;      // Key - полная личность источника (экземпляр до сокращения + способ): один Key - один источник
        public Evidence(string id, string rule, string says, string model, string name, string field = "", string instance = "", string brand = "", string key = "")
        { Id = id ?? ""; Rule = rule; Says = says ?? ""; Model = model ?? ""; Name = name ?? ""; Field = field ?? ""; Instance = instance ?? ""; Brand = brand ?? ""; Key = key ?? ""; }
        public sealed class Choice { public string Says = "", Model = "", From = "", Brand = ""; }
        /// <summary>Одна и та же модель после нормализации: регистр, пробелы, дефис и пробел, знак +.</summary>
        public static bool Same(string a, string b) { return Norm(a) == Norm(b); }
        /// <summary>Точная модель - участвует в споре: не общая ("MediaRenderer") и не номер.</summary>
        /// <summary>Последняя точная модель каждого источника (Key), без предела хранения строк для показа. Спор - две разные точные модели или источников больше предела.</summary>
        public sealed class Models
        {
            public const int MaxKeys = 1000;
            sealed class One { public string Model, Brand, N, B, PN; public bool P; }      // PN - у печатных источников: модель с известной маркой впереди (Джон 215 п.6)
            static bool Printing(string key) { return key == "pick|ipp-model" || key == "pick|escl-model" || key == "pick|wsd-model" || key.EndsWith("|ipp-ty") || key.EndsWith("|ipps-ty"); }
            /// <summary>Второе написание печатного источника (Джон 215 п.6, 216 п.5): "марка|модель без марки". "HP DeskJet 2700" -> "HP|DESKJET2700"
            /// (первое слово отдельно и это известная марка, не спорит с маркой источника); "DeskJet 2700" с маркой HP -> то же. Слитное "HPM404" второго написания не получает.</summary>
            internal static string Split(string model, string brand)
            {
                model = (model ?? "").Trim();
                var m = System.Text.RegularExpressions.Regex.Match(model, @"\A([^\s_-]+)[\s_-]+(\S.*)\z");      // первое слово до пробела, дефиса или подчёркивания (Джон 218 п.4)
                string word = m.Success ? m.Groups[1].Value : model, head = Base.BrandOf(word);
                bool whole = head != "" && string.Equals(word, head, StringComparison.OrdinalIgnoreCase);      // слово целиком и есть марка: "Canon+" и "Canon-MF" - нет
                if (m.Success && whole) return (brand == "" || brand == head) && Exact(m.Groups[2].Value) ? head + "|" + Norm(m.Groups[2].Value) : "";
                return brand != "" && head == "" && !Norm(model).StartsWith(Norm(brand)) ? brand + "|" + Norm(model) : "";
            }
            static string Bare(string v) { return new string((v ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant(); }
            static bool PrintFrom(string id) { return id == "ipp-model" || id == "escl-model" || id == "wsd-model" || id == "ipp-ty" || id == "ipps-ty"; }
            readonly Dictionary<string, One> last = new Dictionary<string, One>(); public bool Over;
            public void Put(string key, string model, string brand = "")
            {
                One was; brand = brand ?? "";
                if (last.TryGetValue(key, out was) && was.Model == model && was.Brand == brand) return;      // тот же источник сказал то же
                if (!Exact(model)) { last.Remove(key); return; }
                var o = new One { Model = model, Brand = brand, N = Norm(model), B = Brand(brand) }; o.PN = o.N;
                if (Printing(key)) { o.P = true; string sp = Split(model, o.B); if (sp != "") o.PN = sp; }
                Keep(key, o);
            }
            static string Brand(string b) { return Base.BrandOf(b); }
            void Keep(string key, One o) { if (!last.ContainsKey(key) && last.Count >= MaxKeys) Over = true; else last[key] = o; }      // модель как пришла; нормализуется один раз
            public void Add(Models other) { foreach (var x in other.last) Keep(x.Key, new One { Model = x.Value.Model, Brand = x.Value.Brand, N = x.Value.N, B = x.Value.B, PN = x.Value.PN, P = x.Value.P }); Over |= other.Over; }      // копии: снятие марки в результате не меняет данные источника (Джон 217 п.4);      // уже проверенные - без повторного Exact
            public IEnumerable<KeyValuePair<string, string>> All { get { return last.Select(x => new KeyValuePair<string, string>(x.Key, x.Value.Model)); } }
            public string BrandAt(string key) { One o; return last.TryGetValue(key, out o) ? o.Brand : ""; }
            public bool Has(Func<string, bool> key) { return last.Keys.Any(key); }
            /// <summary>Марка, равная номеру, снимается у источника (Джон 216 п.4); второе написание пересчитывается.</summary>
            public void DropBrand(Func<string, bool> bad)
            {
                foreach (One o in last.Values.Where(x => x.Brand != "" && (bad(x.Brand) || bad(x.B))).ToList())
                { o.Brand = ""; o.B = ""; o.PN = o.N; if (o.P) { string sp = Split(o.Model, ""); if (sp != "") o.PN = sp; } }
            }
            public void Drop(Func<string, bool> bad) { foreach (string k in last.Where(x => bad(x.Value.Model)).Select(x => x.Key).ToList()) last.Remove(k); }      // общий шлюз (Джон 207)
            /// <summary>Разные варианты: модель (одна на нормализованную запись), а при разных известных марках одной модели - "модель (марка)" каждый.
            /// first - выбранная модель без источника в Models (марка неизвестна), идёт первой. До limit вариантов, more - есть ещё.</summary>
            public List<string> Variants(string first, int limit, out bool more, string firstBrand = "", string firstFrom = "")
            {
                // Все источники сравниваются; ограничивается только показ. Группа - одна нормализованная модель; внутри - разные известные марки
                more = false;
                var ent = new List<string[]>();      // n, второе написание, модель, марка - в прежнем порядке: выбранная, затем источники
                bool anyP = last.Values.Any(o => o.P);
                if (Exact(first)) { string fb = Brand(firstBrand), sp = anyP && PrintFrom(firstFrom) ? Split(first, fb) : ""; ent.Add(new[] { Norm(first), sp != "" ? sp : Norm(first), first, fb, Split(first, "") != "" ? "1" : "0" }); }      // второе написание - только у выбранной из печатного источника (Джон 216 п.5)
                foreach (One o in last.Values) ent.Add(new[] { o.N, o.PN, o.Model, o.B, Split(o.Model, "") != "" ? "1" : "0" });      // [4] - марка отдельным словом
                // одна группа - записи, связанные общим написанием (обычным или вторым у печатных, Джон 215 п.6); объединение транзитивно
                var up = Enumerable.Range(0, ent.Count).ToArray(); Func<int, int> root = null; root = a => up[a] == a ? a : (up[a] = root(up[a]));
                var byKey = new Dictionary<string, int>();
                for (int a = 0; a < ent.Count; a++) { int b; if (byKey.TryGetValue(ent[a][0], out b)) up[root(a)] = root(b); else byKey[ent[a][0]] = a; }      // обычное написание
                // второе написание "марка|код" связывает группы, только если ни в одной из них нет слитного "маркакод", записанного без отдельной марки (Джон 217 п.3)
                foreach (var link in Enumerable.Range(0, ent.Count).Where(a => ent[a][1] != ent[a][0]).GroupBy(a => ent[a][1]))
                {
                    string[] kb = link.Key.Split('|'); string slit = Norm(kb[0]) + kb[1];
                    var groups = link.Select(root).Distinct().ToList();
                    Func<int, bool> fused = g => Enumerable.Range(0, ent.Count).Any(a => root(a) == g && ent[a][0] == slit && ent[a][4] == "0");
                    if (groups.Any(fused)) continue;
                    foreach (int g in groups.Skip(1)) up[root(g)] = root(groups[0]);
                }
                var order = new List<int>(); var model = new Dictionary<int, string>(); var brands = new Dictionary<int, List<string>>();
                for (int a = 0; a < ent.Count; a++)
                {
                    int g0 = root(a); List<string> g; if (!brands.TryGetValue(g0, out g)) { order.Add(g0); model[g0] = ent[a][2]; brands[g0] = g = new List<string>(); }
                    if (ent[a][3] != "" && !g.Contains(ent[a][3])) g.Add(ent[a][3]);
                }
                var l = new List<string>();
                foreach (int n in order) { List<string> g = brands[n]; if (g.Count <= 1) l.Add(model[n]); else foreach (string br in g) l.Add(model[n] + " (" + br + ")"); }
                if (l.Count > limit) { more = true; l = l.Take(limit).ToList(); }      // выбранная - первая и при усечении остаётся
                return l;
            }
            public bool Clash { get { bool m; return Over || Variants("", 2, out m).Count > 1; } }
            public int Count { get { return last.Count; } }
        }
        /// <summary>Спор: все разные точные модели (до 5, "..." - есть ещё или источников сверх предела) через " / ", выбранная первой; "" - спора нет.
        /// Выбранная модель - отдельный источник, только если её способа (from) среди источников нет: запись без службы, девятое описание UPnP.
        /// Прежнее значение того же источника (HAP: первое и последнее) - не второй источник (Джон 189).</summary>
        public static string Others(Models all, string chosen, string from = "", string brand = "")
        {
            // Выбранная модель всегда первая: если её не говорит сейчас ни один источник (другой способ, или тот же источник сменил модель) - это тоже спор (Джон 190)
            bool more; List<string> l = all.Variants(chosen, 5, out more, brand, from);
            if (l.Count < 2 && !all.Over) return "";
            string s = string.Join(" / ", l.ToArray()); if (more || all.Over) s += (s == "" ? "" : " / ") + "...";
            return s;
        }
        /// <summary>Откуда модель - словами для карточки (id способа -> подпись).</summary>
        public static string Origin(string id)
        {
            switch (id)
            {
                case "airplay-model": return "AirPlay";
                case "googlecast-md": return "Google Cast";
                case "ipp-ty": case "ipps-ty": return "служба печати (IPP)";
                case "hap-md": return "HomeKit";
                case "device-info-model": return "сведения Apple (device-info)";
                case "cisco-sb-model": return "ответ Cisco (Bonjour)";
                case "upnp-model": return "описание UPnP";
                case "upnp-line": return "код в имени устройства (UPnP)";
                case "upnp-nas": return "описание NAS (UPnP)";
                case "ipp-model": return "ответ принтера (IPP)";
                case "escl-model": return "ответ сканера МФУ (eSCL)";
                case "wsd-model": return "ответ принтера или сканера (WSD)";
                default: return "";
            }
        }
        public static bool Exact(string m) { return !string.IsNullOrEmpty(m) && !Upnp.Generic(m) && !Upnp.IdLike(m); }
        static string Norm(string s) { return new string((s ?? "").ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_').ToArray()).Replace("PLUS", "+"); }
        /// <summary>Выбор этапа 0, записанный правилами: UPnP задаёт строку (и модель, если есть), код линейки её заменяет,
        /// модель Bonjour - только если модели нет и имени нет или модель похожа на код, Cisco и NAS - только если модели нет.</summary>
        public static Choice Pick(IEnumerable<Evidence> seen)
        {
            var c = new Choice();
            foreach (Evidence e in seen)
            {
                if (e.Rule == Raw) continue;
                bool take = e.Rule == Set || e.Rule == Over
                    || e.Rule == Bonjour && c.Model == "" && e.Model != "" && (c.Says == "" || Upnp.CodeLike(e.Model, c.Says, e.Name))
                    || e.Rule == IfNone && c.Model == "";
                if (take) { c.Says = e.Says; c.Model = e.Model; c.From = e.Id; c.Brand = e.Brand ?? ""; }
            }
            return c;
        }
    }
}
