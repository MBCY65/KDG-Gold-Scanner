// SPDX-License-Identifier: Apache-2.0
// 1.39 B1: разбор ответов принтеров, МФУ и Windows-ПК. Только чистые функции "байты -> марка, модель, вид", без сети.
// Берём только модель и марку: имя, серийный номер, расположение, адреса и идентификаторы не читаются вовсе.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace KdgNetScanner
{
    /// <summary>Что сказал принтер или ПК о себе: только вид, марка и модель.</summary>
    internal sealed class SelfSaid
    {
        public string Kind = "", Brand = "", Model = "";
        internal List<string> Ids = new List<string>(); internal bool IdsFull;      // номера из ответа - только в памяти, для общего шлюза; в эталон и файл не идут
        public override string ToString() { return Kind + "|" + Brand + "|" + Model; }
    }

    internal static class Printers
    {
        public const int MaxReply = 65536;      // ответ больше - не разбираем
        // Значение модели: буквы и цифры, до 60 знаков, без управляющих
        static string Tidy(string s, int max = 60)
        {
            s = new string((s ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray());
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length == 0 || s.Length > max ? "" : s;
        }

        // ---------- IPP (RFC 8011): Get-Printer-Attributes только для printer-make-and-model и printer-device-id
        /// <summary>Запрос Get-Printer-Attributes. uri - ipp://адрес:631/ipp/print (адрес устройства, путь из DNS-SD rp или стандартный).</summary>
        public static byte[] IppRequest(string uri, int id = 1)
        {
            if (uri == null || Encoding.UTF8.GetByteCount(uri) > 1023) throw new ArgumentException("printer-uri");      // длина поля IPP - 2 байта; адрес длиннее 1023 не шлём (Джон 194 P10)
            var b = new List<byte> { 2, 0, 0, 0x0B };      // версия 2.0, операция Get-Printer-Attributes
            b.AddRange(BitConverter.GetBytes(id).Reverse());
            b.Add(0x01);      // operation-attributes
            Attr(b, 0x47, "attributes-charset", "utf-8");
            Attr(b, 0x48, "attributes-natural-language", "en");
            Attr(b, 0x45, "printer-uri", uri);
            Attr(b, 0x44, "requested-attributes", "printer-make-and-model");
            Attr(b, 0x44, "", "printer-device-id");
            b.Add(0x03);      // конец
            return b.ToArray();
        }
        static void Attr(List<byte> b, byte tag, string name, string value)
        {
            byte[] n = Encoding.ASCII.GetBytes(name), v = Encoding.UTF8.GetBytes(value);
            b.Add(tag); b.Add((byte)(n.Length >> 8)); b.Add((byte)n.Length); b.AddRange(n); b.Add((byte)(v.Length >> 8)); b.Add((byte)v.Length); b.AddRange(v);
        }
        /// <summary>Разбор ответа IPP: из всех атрибутов читаются только два нужных; любая ошибка длины - null.</summary>
        /// <summary>Строгий разбор целиком (координатор 23.12, Джон 206). Весь ответ проверяется по таблице типов RFC 8010: первая группа - операция,
        /// группы только известные, продолжение атрибута - только после атрибута своей группы, коллекции сбалансированы, длина значения по типу, не больше 32767.
        /// Любое нарушение - отказ целиком. Структура цела, а текст атрибута не UTF-8 (или язык не печатный ASCII) - посторонний атрибут отбрасывается;
        /// испорченные имя, серийник, device-id, а также любое из них не текстовым типом - модель не принимается (сравнить не с чем).</summary>
        public static SelfSaid IppParse(byte[] r) { return IppParse(r, null); }
        /// <summary>ids - сюда кладутся номера из ответа (только в память, для общего шлюза), и когда модель не принята.</summary>
        public static SelfSaid IppParse(byte[] r, List<string> ids)
        {
            if (r == null || r.Length < 9 || r.Length > MaxReply || r[0] < 1 || r[0] > 2) return null;
            int status = r[2] << 8 | r[3]; if (status > 0x00FF) return null;      // только successful-ok*
            int p = 8; string last = ""; int attrs = 0, depth = 0; byte group = 0; bool end = false, bad = false, member = false, lostId = false;      // lostId - поле номера есть, но не читается (Джон 216 п.1)
            var has = new List<bool>();      // на каждом уровне коллекции: был ли уже именованный член (Джон 207 P40)
            var got = new List<KeyValuePair<string, string>>();      // атрибуты группы принтера верхнего уровня: имя и текст (null - текст испорчен)
            while (p < r.Length)
            {
                byte tag = r[p++];
                if (tag == 0x03) { end = true; break; }
                if (tag < 0x10)
                {
                    if (depth != 0 || member) return null;      // группа внутри коллекции
                    // порядок групп ответа Get-Printer-Attributes (RFC 8011 4.2.5.2, Джон 207 P38): операция, необязательная unsupported, одна группа принтера
                    if (!(group == 0 && tag == 0x01 || group == 0x01 && (tag == 0x05 || tag == 0x04) || group == 0x05 && tag == 0x04)) return null;
                    last = ""; group = tag; continue;
                }
                if (group == 0 || ++attrs > 2000 || p + 2 > r.Length) return null;
                int nl = r[p] << 8 | r[p + 1]; p += 2; if (nl > 32767 || p + nl + 2 > r.Length) return null;
                string name = Encoding.ASCII.GetString(r, p, nl); p += nl;
                if (nl > 0 && !KeyName.IsMatch(name)) return null;      // имя атрибута - ключевое слово RFC 8011 5.1.4 (Джон 207: "printer-serial-number " с пробелом)
                int vl = r[p] << 8 | r[p + 1]; p += 2; if (vl > 32767 || p + vl > r.Length) return null;
                // форма по типу
                int need = tag == 0x21 || tag == 0x23 ? 4 : tag == 0x22 ? 1 : tag == 0x31 ? 11 : tag == 0x32 ? 9 : tag == 0x33 ? 8 : tag == 0x37 || tag < 0x20 ? 0 : -1;
                bool known = tag < 0x20 || tag >= 0x21 && tag <= 0x23 || tag >= 0x30 && tag <= 0x37 || tag >= 0x41 && tag <= 0x49 || tag == 0x4A;
                if (!known || need >= 0 && vl != need) return null;
                if (tag == 0x34 && vl != 0) return null;      // begCollection без значения
                if (tag == 0x37) { if (nl != 0 || member || --depth < 0) return null; has.RemoveAt(depth); continue; }      // endCollection
                if (tag == 0x4A)      // memberAttrName - дальше значение члена; пустое имя - ещё одно значение уже названного члена (RFC 8010 3.1.7)
                {
                    if (nl != 0 || depth == 0 || member || vl == 0 && !has[depth - 1]) return null;
                    if (vl > 0) has[depth - 1] = true; member = true; p += vl; continue;
                }
                if (member) { if (nl != 0) return null; member = false; }      // значение члена коллекции - без имени
                else if (depth > 0) { if (nl != 0 || !has[depth - 1]) return null; }      // ещё одно значение того же члена - только если член уже назван (Джон 207 P40)
                else if (nl == 0) { if (last == "") return null; name = last; }      // продолжение - только после атрибута своей группы
                else last = name;
                bool lang = tag == 0x35 || tag == 0x36, text = lang || tag == 0x41 || tag == 0x42;      // text, name (с языком и без)
                int o = p, l = vl, lo = p, ll = 0;
                if (lang) { if (vl < 4) return null; ll = r[o] << 8 | r[o + 1]; lo = o + 2; o += 2 + ll; if (o + 2 > p + vl) return null; int tl = r[o] << 8 | r[o + 1]; o += 2; if (o + tl != p + vl) return null; l = tl; }      // внутренние длины (Джон 194 P6, 196 P23)
                bool mine = name == "printer-make-and-model" || name == "printer-device-id" || name == "printer-serial-number" || NameAttrs.Contains(name);
                bool idField = name == "printer-device-id" || name == "printer-serial-number";
                if (tag == 0x34) { if (depth == 0 && group == 0x04 && mine) bad = true; if (depth == 0 && group == 0x04 && idField) lostId = true; depth++; has.Add(false); }      // нужное поле коллекцией - модель не принимаем (Джон 207 P39)
                if (depth == 0 && group == 0x04 && tag != 0x34)      // только группа принтера, верхний уровень (Джон 194 P7)
                {
                    if (text)
                    {
                        string v = null; bool langOk = true; for (int k = lo; lang && k < lo + ll; k++) if (r[k] <= 0x20 || r[k] >= 0x7F) langOk = false;      // язык - только печатный ASCII
                        if (langOk) try { v = Strict.GetString(r, o, l); } catch (DecoderFallbackException) { }      // испорченный текст - null (Джон 196 P24, 205 P28)
                        got.Add(new KeyValuePair<string, string>(name, v));
                    }
                    else if (mine && tag >= 0x20) { bad = true; if (idField) lostId = true; }      // нужное поле не текстом - сравнить не с чем (Джон 206 P34); "нет значения" (0x10-0x1F) не мешает
                }
                p += vl;
            }
            if (!end || p != r.Length || depth != 0 || member) return null;      // без конечного тега, с хвостом, незакрытая коллекция - ответ испорчен (Джон 194 P6, 206 P35)
            Func<string, IEnumerable<string>> all = n => got.Where(a => a.Key == n).Select(a => a.Value);
            var devids = all("printer-device-id").ToList(); var makes = all("printer-make-and-model").ToList();
            var names = NameAttrs.SelectMany(all).ToList();
            var serials = all("printer-serial-number").ToList();
            foreach (string id in devids.Where(x => x != null)) serials.AddRange(DeviceIdAll(id, "SN", "SERN", "SERIALNUMBER", "SERIAL", "SER", "SERIALNO", "S/N", "SERIAL-NUMBER"));      // все device-id, все ключи серийник (205 P27, 206 P37)
            if (ids != null) { ids.AddRange(serials.Where(x => x != null && x != "")); if (devids.Contains(null) || serials.Contains(null) || lostId) ids.Add(null); }      // номера - и когда модель не принята (Джон 215 п.2); нечитаемый номер - null: сравнить не с чем
            if (bad || devids.Contains(null) || names.Contains(null) || serials.Contains(null)) return null;      // испорчено то, с чем надо сравнить модель
            var s = new SelfSaid { Kind = "принтер" };
            string devid = devids.FirstOrDefault() ?? "", make = makes.FirstOrDefault(x => x != null) ?? "";
            string mfg = DeviceId(devid, "MFG", "MANUFACTURER"), mdl = DeviceId(devid, "MDL", "MODEL");
            s.Brand = Tidy(mfg); s.Model = Code(mdl, names, serials);
            if (s.Model == "") s.Model = Code(make, names, serials);
            if (s.Model == "" ) return null;
            s.Brand = Base.BrandOf(s.Brand != "" ? s.Brand : s.Model.Split(' ')[0]);      // неизвестная марка - пусто, как в A4
            return s;
        }
        static readonly System.Text.RegularExpressions.Regex KeyName = new System.Text.RegularExpressions.Regex(@"\A[a-z][a-z0-9._-]*\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        static readonly string[] NameAttrs = { "printer-name", "printer-info", "printer-dns-sd-name" };
        static IEnumerable<string> DeviceIdAll(string id, params string[] keys)
        {
            foreach (string part in (id ?? "").Split(';'))
            {
                int q = part.IndexOf(':'); if (q < 1) continue;
                if (keys.Contains(part.Substring(0, q).Trim().ToUpperInvariant())) yield return part.Substring(q + 1);
            }
        }
        /// <summary>IEEE 1284 device id: только MFG и MDL (в строке бывают SN и другие поля - их не трогаем).</summary>
        static string DeviceId(string id, string a, string b)
        {
            foreach (string part in (id ?? "").Split(';'))
            {
                int q = part.IndexOf(':'); if (q < 1) continue;
                string k = part.Substring(0, q).Trim().ToUpperInvariant();
                if (k == a || k == b) return part.Substring(q + 1);
            }
            return "";
        }

        // ---------- общий строгий разбор XML (Джон 194): без DTD; предел в байтах до разбора; любое превышение предела, незакрытый
        // или испорченный документ - отказ целиком; учитываются пространство имён и родитель поля; поле - только простой текст.
        internal sealed class Leaf { public string Ns = "", Name = "", ParentNs = "", Parent = "", Value = ""; public int ParentId, Level; public IDictionary<string, string> Scope; }
        const int MaxNodes = 4000, MaxDepth = 24, MaxLeaves = 256, MaxValue = 1024;
        internal static List<Leaf> Leaves(string xml) { Dictionary<string, int> c; return Leaves(xml, out c); }
        /// <summary>count - сколько раз встретился каждый элемент ("пространство имён" + " " + имя), и пустой тоже.</summary>
        internal static List<Leaf> Leaves(string xml, out Dictionary<string, int> count)
        {
            count = new Dictionary<string, int>();
            if (string.IsNullOrEmpty(xml) || Encoding.UTF8.GetByteCount(xml) > MaxReply) return null;
            var rs = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxReply, IgnoreComments = true, IgnoreProcessingInstructions = true };
            var found = new List<Leaf>();
            try
            {
                using (var x = XmlReader.Create(new StringReader(xml), rs))
                {
                    var stack = new List<KeyValuePair<string, string>>(); var ids = new List<int>(); int nodes = 0, id = 0;
                    Leaf cur = null; var text = new StringBuilder(); bool simple = false;
                    while (x.Read())
                    {
                        if (++nodes > MaxNodes || x.Depth > MaxDepth) return null;
                        if (x.NodeType == XmlNodeType.Element)
                        {
                            var parent = stack.Count == 0 ? new KeyValuePair<string, string>("", "") : stack[stack.Count - 1];
                            int pid = ids.Count == 0 ? 0 : ids[ids.Count - 1];
                            { string k = x.NamespaceURI + " " + x.LocalName; int was; count.TryGetValue(k, out was); count[k] = was + 1; }
                            if (x.IsEmptyElement) { cur = null; continue; }      // у родителя вложенный элемент - родитель не поле
                            stack.Add(new KeyValuePair<string, string>(x.NamespaceURI, x.LocalName)); ids.Add(++id);
                            cur = new Leaf { Ns = x.NamespaceURI, Name = x.LocalName, ParentNs = parent.Key, Parent = parent.Value, ParentId = pid, Level = stack.Count - 1,
                                Scope = x.LocalName == "Types" ? ((IXmlNamespaceResolver)x).GetNamespacesInScope(XmlNamespaceScope.All) : null };      /* Level 1 - родитель поля корневой; Scope - для значений с префиксами (Джон 195 P13) */ text.Clear(); simple = true;      // прежний кандидат с вложенным элементом - не поле
                            continue;
                        }
                        if (x.NodeType == XmlNodeType.Text || x.NodeType == XmlNodeType.CDATA || x.NodeType == XmlNodeType.Whitespace || x.NodeType == XmlNodeType.SignificantWhitespace) { if (cur != null) { text.Append(x.Value); if (text.Length > MaxValue) return null; } continue; }
                        if (x.NodeType == XmlNodeType.EndElement)
                        {
                            if (cur != null && simple && stack.Count > 0 && stack[stack.Count - 1].Value == cur.Name) { cur.Value = text.ToString(); found.Add(cur); if (found.Count > MaxLeaves) return null; }
                            cur = null; if (stack.Count > 0) { stack.RemoveAt(stack.Count - 1); ids.RemoveAt(ids.Count - 1); }
                        }
                    }
                }
            }
            catch (XmlException) { return null; }
            catch (ArgumentException) { return null; }
            return found;
        }
        static string One(List<Leaf> l, string ns, string name, string parentNs, string parent)
        {
            return l == null ? "" : l.Where(x => x.Ns == ns && x.Name == name && (parent == null || x.ParentNs == parentNs && x.Parent == parent)).Select(x => x.Value).FirstOrDefault() ?? "";
        }

        // Значение модели (общее с таблицей A4): буквы и цифры вместе; не MAC, не IP, не номер, не серийный номер, не имя устройства
        /// <summary>Явная пометка серийного номера в строке модели любой техники (Джон 208 E47); без "8 цифр подряд" - это только для формы кода принтера.</summary>
        internal static readonly Regex SerialWord = new Regex(@"S\s*[/.]\s*N\b|SERIAL\s*(NO\b|NUMBER|NUM\b|#|:)|(^|[^\p{L}])SER\.?\s*NO|(^|[^\p{L}\d])SN([^\p{L}\d]|$)|СЕРИЙН|ЗАВОДСК\w*\s+НОМЕР", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);      // "Serial" как слово товара (NPort 5110 Serial Device Server) - не пометка (Джон 209)
        internal static readonly Regex SerialMark = new Regex(@"S/N|SERIAL|(^|[^\p{L}])SER\.?\s*NO|(^|[^\p{L}\d])SN([^\p{L}\d]|$)|\d{8,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),      // S/N и SERIAL - в любом месте; SN - отдельным словом, цифра - часть слова (Джон 196 P20, 205 P31, P32)      // слово серийного номера или 8 цифр подряд (Джон 195 P11, P19, E10)
            IpLike = new Regex(@"(^|\D)\d{1,3}(\.\d{1,3}){3}(\D|$)", RegexOptions.CultureInvariant);
        static readonly Regex CodeShape = new Regex(@"^(?=.*\p{L})(?=.*\d)[\p{L}\d][\p{L}\d +._/,()-]{1,39}\z", RegexOptions.CultureInvariant), HexRun = new Regex(@"[0-9A-Fa-f]{12}", RegexOptions.CultureInvariant);
        /// <summary>Одно правило для значения модели (таблица A4 и ответы принтеров B1): буквы и цифры, до 40 знаков; не MAC, не IP, не серийный номер.</summary>
        internal static bool CodeValue(string v)
        {
            v = (v ?? "").Trim();
            return CodeShape.IsMatch(v) && !HexRun.IsMatch(Regex.Replace(v, @"[^\p{L}\d]+", "")) && !SerialMark.IsMatch(v) && !IpLike.IsMatch(v);
        }
        /// <summary>Значение совпадает с именем устройства (без учёта регистра, пробелов, точек и дефисов): это имя, а не модель (Джон 195 E8, E9, P12).</summary>
        internal static bool SameName(string v, IEnumerable<string> names)
        {
            Func<string, string> n = x => Regex.Replace(x ?? "", @"[^\p{L}\d+]", "").ToUpperInvariant();
            string a = n(v); return a != "" && names.Any(x => n(x) == a);
        }
        internal static string Code(string v, IEnumerable<string> names) { return Code(v, names, null); }
        /// <summary>Значение - имя или серийник из того же ответа (чистка у источника, Джон 205): равно имени или содержит серийник.</summary>
        internal static bool Mine(string v, IEnumerable<string> names, IEnumerable<string> serials)
        {
            if (SameName(v, names)) return true;
            Func<string, string> n = x => Regex.Replace(x ?? "", @"[^\p{L}\d]", "").ToUpperInvariant();
            string a = n(v);
            // заглушка вместо номера ("0", "123456", "N/A") модель не снимает (координатор 23.12)
            return serials.Select(n).Where(x => x != "" && !Placeholder.IsMatch(x)).Any(x => x.Length >= 4 && a.Contains(x) || a == x);      // короткий номер - только полное равенство (Джон 208)
        }
        internal static bool IsPlaceholder(string bare) { return Placeholder.IsMatch(bare); }
        static readonly Regex Placeholder = new Regex(@"^(0+|1+|9+|X+|0?1234(5(6(7(8(90?)?)?)?)?)?|NA|NONE|NULL|UNKNOWN|DEFAULT|SERIAL|SERIALNUMBER|SN|NOTAVAILABLE|TBD|EMPTY)$", RegexOptions.CultureInvariant);
        /// <summary>Общий фильтр модели (B1 и таблица A4): значение - код; не совпадает ни с одним именем из того же ответа;
        /// не совпадает с серийным номером из того же ответа и не содержит его. Имена и серийники только сравниваются, наружу не идут.</summary>
        internal static string Code(string v, IEnumerable<string> names, IEnumerable<string> serials)
        {
            if (Mine(v ?? "", names ?? new string[0], serials ?? new string[0])) return "";      // сравнение по полному значению, до обрезки показа (Джон 206 E34)
            v = Tidy(v); if (v == "" || !CodeValue(v)) return "";
            return v;
        }
        internal static string Code(string v, string name = "")
        {
            v = Tidy(v); if (v == "") return "";
            if (!CodeValue(v)) return "";
            if (SameName(v, new[] { name })) return "";
            return v;
        }

        // ---------- eSCL (сканер МФУ): GET /eSCL/ScannerCapabilities, только pwg:MakeAndModel прямо в корне ScannerCapabilities
        const string Pwg = "http://www.pwg.org/schemas/2010/12/sm", Escl = "http://schemas.hp.com/imaging/escl/2011/05/03";
        static readonly Encoding Strict = new UTF8Encoding(false, true);
        /// <summary>Байты в текст: испорченный UTF-8 - null, без замены символов (Джон 195 P18).</summary>
        internal static string Text(byte[] body) { if (body == null || body.Length > MaxReply) return null; try { return Strict.GetString(body); } catch (DecoderFallbackException) { return null; } }
        public static SelfSaid EsclParse(byte[] body) { return EsclParse(body, null); }
        public static SelfSaid EsclParse(byte[] body, List<string> ids) { string t = Text(body); return t == null ? null : EsclParse(t, ids); }
        public static SelfSaid EsclParse(string xml) { return EsclParse(xml, null); }
        public static SelfSaid EsclParse(string xml, List<string> ids)
        {
            var l = Leaves(xml); if (l == null) return null;
            if (ids != null) ids.AddRange(l.Where(x => x.Name == "SerialNumber" && x.Value != "").Select(x => x.Value));
            if (l.Any(x => x.Parent == "ScannerCapabilities" && x.Level != 1)) return null;      // ScannerCapabilities - только корень документа (Джон 195 P14)
            string mm = Code(One(l, Pwg, "MakeAndModel", Escl, "ScannerCapabilities"), null, l.Where(x => x.Name == "SerialNumber").Select(x => x.Value));      // серийник из того же ответа (Джон 196 P22)
            if (mm == "") return null;
            string brand = Base.BrandOf(One(l, Pwg, "Manufacturer", Escl, "ScannerCapabilities")); if (brand == "") brand = Base.BrandOf(mm.Split(' ')[0]);
            return new SelfSaid { Kind = "МФУ", Brand = brand, Model = mm };
        }

        // ---------- Опрос по сети (1.39 B1): только адрес самого устройства, без переадресаций, без входа; ответ больше MaxReply - отказ
        static byte[] Http(string url, string ip, byte[] post, string type, Func<bool> stop, int ms)
        {
            Uri u; var sw = System.Diagnostics.Stopwatch.StartNew();      // один срок на весь вызов (Джон 215 п.3): истечение и остановка - отказ, не "конец ответа"
            Func<int> left = () => ms - (int)sw.ElapsedMilliseconds;
            if (ms < 200 || !Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != "http" || u.Host != ip || u.UserInfo != "" || (stop != null && stop())) return null;
            System.Net.HttpWebRequest q = null; bool cut = false;
            using (var guard = new System.Threading.Timer(_ => { if (left() <= 0 || (stop != null && stop())) { cut = true; var w = q; if (w != null) w.Abort(); } }, null, 20, 20))      // срок и остановка обрывают и ожидание заголовков, и чтение (Джон 216 п.3)
            try
            {
                q = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(u);
                q.Timeout = q.ReadWriteTimeout = ms; q.AllowAutoRedirect = false; q.Proxy = null; q.KeepAlive = false; q.Credentials = null; q.PreAuthenticate = false;
                if (post != null) { q.Method = "POST"; q.ContentType = type; q.ContentLength = post.Length; using (Stream w = q.GetRequestStream()) w.Write(post, 0, post.Length); }
                Pulse.Beat();
                using (var a = (System.Net.HttpWebResponse)q.GetResponse())
                using (Stream st = a.GetResponseStream())
                {
                    if ((int)a.StatusCode != 200) return null;
                    long known = a.ContentLength; if (known > MaxReply) return null;      // объявленная длина больше предела - сразу
                    var b = new byte[MaxReply + 1]; int n = 0, c;
                    while (true)
                    {
                        if (left() <= 0 || (stop != null && stop())) return null;
                        try { if (st.CanTimeout) st.ReadTimeout = Math.Max(1, left()); } catch (InvalidOperationException) { }
                        c = st.Read(b, n, b.Length - n); if (c <= 0) break;      // только настоящий конец потока
                        n += c; if (n > MaxReply) return null;
                    }
                    if (cut || left() <= 0 || (stop != null && stop()) || known >= 0 && n != known) return null;      // длина не совпала - ответ не целый; остановка - и перед возвратом
                    var r = new byte[n]; Array.Copy(b, r, n); return r;
                }
            }
            catch (System.Net.WebException) { return null; }      // и 401/403: ничего не пробуем
            catch (IOException) { return null; }
            catch (System.Net.ProtocolViolationException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (ObjectDisposedException) { return null; }
        }
        static SelfSaid Keep(SelfSaid s, List<string> ids)
        {
            bool lost = ids.Contains(null); var d = ids.Where(x => x != null).Distinct().ToList();
            if (s == null) s = d.Count == 0 && !lost ? null : new SelfSaid();
            if (s == null) return null;
            s.IdsFull = d.Count > 50 || lost; s.Ids = d.Take(50).ToList(); return s;      // нечитаемый номер - как переполнение: ни одна модель адреса не принимается
        }
        /// <summary>Путь службы из TXT: 1-64 знака, сегменты [A-Za-z0-9_-] с точками внутри, без пустых, "." и ".."; один ведущий "/" допустим. Иначе null.</summary>
        public static string SafePath(string v)
        {
            if (v == null) return null; if (v.StartsWith("/")) v = v.Substring(1);
            if (v.Length < 1 || v.Length > 64) return null;
            foreach (string g in v.Split('/')) if (!Regex.IsMatch(g, @"\A[A-Za-z0-9_-][A-Za-z0-9._-]*\z")) return null;
            return v;
        }
        /// <summary>IPP Get-Printer-Attributes по http://адрес:631/путь (путь - из rp службы _ipp._tcp или стандартный ipp/print).</summary>
        public static SelfSaid IppAsk(string ip, string path, Func<bool> stop, int ms = 2500)
        {
            path = SafePath(path) ?? "ipp/print";
            var ids = new List<string>();
            byte[] r = Http("http://" + ip + ":631/" + path, ip, IppRequest("ipp://" + ip + ":631/" + path), "application/ipp", stop, ms);
            return Keep(r == null ? null : IppParse(r, ids), ids);
        }
        /// <summary>eSCL: GET /путь/ScannerCapabilities (путь - из rs службы _uscan._tcp или стандартный eSCL).</summary>
        public static SelfSaid EsclAsk(string ip, int port, string rs, Func<bool> stop, int ms = 2500)
        {
            rs = SafePath(rs) ?? "eSCL";
            var ids = new List<string>();
            byte[] r = Http("http://" + ip + ":" + port + "/" + rs + "/ScannerCapabilities", ip, null, null, stop, ms);
            return Keep(r == null ? null : EsclParse(r, ids), ids);
        }

        /// <summary>1.39 WSD в опросе: одноадресный Probe на UDP 3702 этого адреса, ответ только с этого адреса; затем метаданные (Get) по первому
        /// адресу http на этот же IP (Http: без переадресаций и прокси, один срок). Модель - только у принтера и сканера; номера - в Ids через Keep.</summary>
        public static SelfSaid WsdAsk(string ip, Func<bool> stop, int ms = 2500, int udp = 3702, string known = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); Func<int> left = () => ms - (int)sw.ElapsedMilliseconds;
            string reply = known; WsdHit hit = known != null ? WsdMatch(known, ip) : WsdFind(ip, stop, ms, udp, out reply);      // ответ на общий Probe уже есть - одноадресно не спрашиваем
            if (hit == null || !hit.Printer && !hit.Scanner || (stop != null && stop())) return null;
            return WsdGet(ip, hit, reply, stop, left());
        }
        /// <summary>1.39: тип "компьютер" - только pub:Computer без принтера и сканера; метаданные не спрашиваются.</summary>
        public static bool WsdIsComputer(string reply, string ip) { WsdHit hit = reply == null ? null : WsdMatch(reply, ip); return hit != null && hit.Computer && !hit.Printer && !hit.Scanner; }
        /// <summary>1.39: один общий Probe WS-Discovery (239.255.255.250:3702) с каждого своего адреса, два раза с паузой 0,5 с; ответы собираются ms.
        /// Windows отвечает только на общий Probe (проверено 23.12: на одноадресный молчит), с задержкой до 2,5 с. От каждого адреса берётся первый ответ,
        /// где XAddrs указывает на этот же адрес (WsdMatch); не больше 1024 адресов; ответ больше MaxReply не берётся.</summary>
        public static Dictionary<uint, string> WsdMulticast(IEnumerable<uint> locals, Func<bool> stop, int ms = 3000, int udp = 3702, string group = "239.255.255.250")
        {
            var all = new Dictionary<uint, string>();
            var threads = new List<System.Threading.Thread>();
            foreach (uint local in locals)
            {
                uint l = local;
                var th = new System.Threading.Thread(() =>
                {
                    try
                    {
                        using (var u = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(Net.ToAddress(l), 0)))
                        {
                            u.Client.SetSocketOption(System.Net.Sockets.SocketOptionLevel.IP, System.Net.Sockets.SocketOptionName.MulticastTimeToLive, 1);
                            var to = new System.Net.IPEndPoint(System.Net.IPAddress.Parse(group), udp);
                            var sw = System.Diagnostics.Stopwatch.StartNew(); int sent = 0;
                            while (sw.ElapsedMilliseconds < ms && (stop == null || !stop()))
                            {
                                if (sent < 2 && sw.ElapsedMilliseconds >= sent * 500) { byte[] p = Encoding.UTF8.GetBytes(WsdProbe(Guid.NewGuid())); u.Send(p, p.Length, to); sent++; }
                                if (u.Available == 0) { System.Threading.Thread.Sleep(20); continue; }
                                var from = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0); byte[] d;
                                try { d = u.Receive(ref from); } catch (System.Net.Sockets.SocketException) { continue; }
                                if (d.Length > MaxReply || from.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                                uint ip = Net.ToUint(from.Address); string ipT = from.Address.ToString(), x = Encoding.UTF8.GetString(d);
                                lock (all) { if (all.ContainsKey(ip) || all.Count >= 1024) continue; }
                                if (WsdMatch(x, ipT) == null) continue;
                                lock (all) if (!all.ContainsKey(ip) && all.Count < 1024) all[ip] = x;
                            }
                        }
                    }
                    catch (System.Net.Sockets.SocketException) { }
                    catch (ObjectDisposedException) { }
                }) { IsBackground = true, Name = "wsd" };
                th.Start(); threads.Add(th);
            }
            foreach (var th in threads) th.Join(ms + 1000);
            lock (all) return new Dictionary<uint, string>(all);
        }
        static WsdHit WsdFind(string ip, Func<bool> stop, int ms, int udp, out string reply)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); Func<int> left = () => ms - (int)sw.ElapsedMilliseconds;
            reply = null; WsdHit hit = null;
            System.Net.IPAddress a; if (ms < 200 || !System.Net.IPAddress.TryParse(ip, out a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return null;
            if (stop != null && stop()) return null;      // остановка до отправки - ни одного пакета (Джон 221 Р2)
            try
            {
                using (var u = new System.Net.Sockets.UdpClient(0))
                {
                    byte[] probe = Encoding.UTF8.GetBytes(WsdProbe(Guid.NewGuid())); u.Send(probe, probe.Length, new System.Net.IPEndPoint(a, udp));
                    u.Client.ReceiveTimeout = 50;
                    while (left() > 0 && (stop == null || !stop()))
                    {
                        if (u.Available == 0) { System.Threading.Thread.Sleep(20); continue; }
                        var from = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0); byte[] d;
                        try { d = u.Receive(ref from); } catch (System.Net.Sockets.SocketException) { continue; }
                        if (!from.Address.Equals(a) || d.Length > MaxReply) continue;      // чужой адрес - не наш ответ
                        reply = Encoding.UTF8.GetString(d); hit = WsdMatch(reply, ip); if (hit != null) break;
                    }
                }
            }
            catch (System.Net.Sockets.SocketException) { return null; }
            catch (ObjectDisposedException) { return null; }
            return hit;
        }
        static SelfSaid WsdGet(string ip, WsdHit hit, string reply, Func<bool> stop, int ms)
        {
            string to = hit.XAddrs.FirstOrDefault(x => x.StartsWith("http://", StringComparison.Ordinal)); if (to == null) return null;
            string dest = Epr(reply, to) ?? to;      // адрес устройства из того же ProbeMatch (Джон 221 Р3); нет - адрес запроса
            string get = "<?xml version=\"1.0\" encoding=\"utf-8\"?><soap:Envelope xmlns:soap=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:wsa=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\">"
                + "<soap:Header><wsa:To>" + System.Security.SecurityElement.Escape(dest) + "</wsa:To><wsa:Action>http://schemas.xmlsoap.org/ws/2004/09/transfer/Get</wsa:Action><wsa:MessageID>urn:uuid:" + Guid.NewGuid() + "</wsa:MessageID>"
                + "<wsa:ReplyTo><wsa:Address>http://schemas.xmlsoap.org/ws/2004/08/addressing/role/anonymous</wsa:Address></wsa:ReplyTo></soap:Header><soap:Body/></soap:Envelope>";
            var ids = new List<string>();
            byte[] r = Http(to, ip, Encoding.UTF8.GetBytes(get), "application/soap+xml; charset=utf-8", stop, ms);
            if (r == null) return null;
            SelfSaid s; try { s = WsdModel(Encoding.UTF8.GetString(r), hit, ids); } catch (ArgumentException) { s = null; }
            return Keep(s, ids);
        }

        /// <summary>EndpointReference/Address того ProbeMatch, чей XAddrs дал адрес запроса; только вида uuid:... или urn:uuid:..., в исходной форме.</summary>
        internal static string Epr(string reply, string xaddr)
        {
            try
            {
                var rs = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxReply * 2 };
                System.Xml.Linq.XDocument d; using (var sr = new StringReader(reply)) using (var xr = System.Xml.XmlReader.Create(sr, rs)) d = System.Xml.Linq.XDocument.Load(xr);
                var found = new List<string>();
                foreach (var pmx in d.Descendants().Where(e => e.Name.LocalName == "ProbeMatch" && (e.Name.NamespaceName == Disco || e.Name.NamespaceName == Disco11)))
                {
                    var xa = pmx.Elements().Where(e => e.Name.LocalName == "XAddrs" && e.Name.Namespace == pmx.Name.Namespace).SelectMany(e => e.Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
                    if (!xa.Any(a => { Uri u; return Uri.TryCreate(a, UriKind.Absolute, out u) && u.AbsoluteUri == xaddr; })) continue;
                    foreach (var ep in pmx.Elements().Where(e => e.Name.LocalName == "EndpointReference"))
                        foreach (var ad in ep.Elements().Where(e => e.Name.LocalName == "Address" && !e.HasElements)) found.Add(ad.Value.Trim());
                }
                return found.Count == 1 && Regex.IsMatch(found[0], @"\A(urn:)?uuid:[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\z", RegexOptions.IgnoreCase) ? found[0] : null;
            }
            catch (System.Xml.XmlException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        // ---------- WS-Discovery (UDP 3702) и WSD (метаданные по HTTP)
        const string Disco = "http://schemas.xmlsoap.org/ws/2005/04/discovery", Disco11 = "http://docs.oasis-open.org/ws-dd/ns/discovery/2009/01", DevProf = "http://schemas.xmlsoap.org/ws/2006/02/devprof";
        /// <summary>Пробный запрос WS-Discovery на одно устройство (одноадресно): тип не ограничиваем.</summary>
        public static string WsdProbe(Guid id)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?><soap:Envelope xmlns:soap=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:wsa=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\" xmlns:wsd=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\">"
                + "<soap:Header><wsa:To>urn:schemas-xmlsoap-org:ws:2005:04:discovery</wsa:To><wsa:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</wsa:Action><wsa:MessageID>urn:uuid:" + id + "</wsa:MessageID></soap:Header>"
                + "<soap:Body><wsd:Probe/></soap:Body></soap:Envelope>";
        }
        const string PubNs = "http://schemas.microsoft.com/windows/pub/2005/07", PrintNs = "http://schemas.microsoft.com/windows/2006/08/wdp/print", ScanNs = "http://schemas.microsoft.com/windows/2006/08/wdp/scan";
        public sealed class WsdHit { public bool Computer, Printer, Scanner; public List<string> XAddrs = new List<string>(); }
        /// <summary>ProbeMatches: тип и адреса берутся из одного ProbeMatch, у которого адрес - сам этот хост (Джон 194 P3).
        /// Адрес - только http(s) на этот IP, без имени пользователя, запроса и фрагмента, не длиннее 256 знаков.</summary>
        public static WsdHit WsdMatch(string xml, string ip)
        {
            var l = Leaves(xml); if (l == null) return null;
            WsdHit best = null;
            foreach (var g in l.Where(x => (x.Ns == Disco || x.Ns == Disco11) && (x.ParentNs == Disco || x.ParentNs == Disco11) && x.Parent == "ProbeMatch").GroupBy(x => x.ParentId))
            {
                var m = new WsdHit();
                foreach (string a in g.Where(x => x.Name == "XAddrs").SelectMany(x => x.Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)))
                {
                    Uri u; if (m.XAddrs.Count < 4 && a.Length <= 256 && Uri.TryCreate(a, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") && u.Host == ip
                        && u.UserInfo == "" && u.Query == "" && u.Fragment == "" && u.Port > 0 && u.Port < 65536 && u.AbsoluteUri.Length <= 256) m.XAddrs.Add(u.AbsoluteUri);      // и после кодирования не длиннее 256 (Джон 195 P17)
                }
                if (m.XAddrs.Count == 0) continue;      // ProbeMatch другого хоста - его типы не наши
                foreach (Leaf types in g.Where(x => x.Name == "Types"))
                    foreach (string t in types.Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        // тип - полное имя: префикс разрешается в пространство имён этого элемента (Джон 195 P13)
                        if (!QName(t)) continue;      // только правильная форма QName, по правилам XML (Джон 205 P30, 206 P36)
                        int c = t.IndexOf(':'); string prefix = c > 0 ? t.Substring(0, c) : "", local = t.Substring(c + 1), ns;
                        if (types.Scope == null || !types.Scope.TryGetValue(prefix, out ns)) continue;
                        if (local == "Computer" && ns == PubNs) m.Computer = true; else if (local == "PrintDeviceType" && ns == PrintNs) m.Printer = true; else if (local == "ScanDeviceType" && ns == ScanNs) m.Scanner = true;
                    }
                if (best != null) return null;      // два ProbeMatch одного хоста - не гадаем
                best = m;
            }
            return best;
        }
        /// <summary>Метаданные WSD (Get): только wsdp:ThisModel - Manufacturer, ModelName, ModelNumber. FriendlyName из ThisDevice читается только для сравнения:
        /// модель, совпавшая с именем устройства, не берётся. Серийный номер и версия не читаются.</summary>
        static bool QName(string t)
        {
            string[] parts = t.Split(':'); if (parts.Length > 2) return false;
            try { foreach (string x in parts) XmlConvert.VerifyNCName(x); return true; } catch (XmlException) { return false; } catch (ArgumentNullException) { return false; }
        }
        public static SelfSaid WsdModel(string xml, WsdHit m) { return WsdModel(xml, m, null); }
        public static SelfSaid WsdModel(string xml, WsdHit m, List<string> ids)
        {
            if (m == null) return null;
            Dictionary<string, int> count; var l = Leaves(xml, out count); if (l == null) return null;
            if (ids != null) ids.AddRange(l.Where(x => x.Name == "SerialNumber" && x.Value != "").Select(x => x.Value));
            int blocks; if (count.TryGetValue(DevProf + " ThisModel", out blocks) && blocks > 1) return null;      // и пустой блок ThisModel считается (Джон 196 P26)
            var serials = l.Where(x => x.Ns == DevProf && x.Name == "SerialNumber").Select(x => x.Value).ToList();
            var friendly = l.Where(x => x.Ns == DevProf && x.Name == "FriendlyName").Select(x => x.Value).ToList();      // все языковые варианты (Джон 195 P12)
            if (l.Where(x => x.ParentNs == DevProf && x.Parent == "ThisModel").Select(x => x.ParentId).Distinct().Count() > 1) return null;      // два блока ThisModel - не смешиваем (Джон 195 P15)
            string maker = One(l, DevProf, "Manufacturer", DevProf, "ThisModel");
            string model = Code(One(l, DevProf, "ModelName", DevProf, "ThisModel"), friendly, serials); if (model == "") model = Code(One(l, DevProf, "ModelNumber", DevProf, "ThisModel"), friendly, serials);
            string kind = m.Printer && m.Scanner ? "МФУ" : m.Printer ? "принтер" : m.Scanner ? "сканер" : m.Computer ? "компьютер" : "";
            if (!m.Printer && !m.Scanner) model = "";      // модель - только у принтера и сканера; у ПК и неизвестного типа ModelName - плата или имя (Джон 196 P25)
            if (kind == "" && model == "") return null;
            string brand = Base.BrandOf(maker); if (brand == "" && model != "") brand = Base.BrandOf(model.Split(' ')[0]);
            return new SelfSaid { Kind = kind, Brand = model == "" ? "" : brand, Model = model };
        }
    }
}
