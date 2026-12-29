// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Открытые базы признаков (Home Assistant, Recog, Nordic Semiconductor, AppleDB, usb.ids, mac-tracker), собраны в src/library.txt программой tools/make_library.py.
// Это подсказка, а не ответ человека: показывается, только когда сама программа не поняла или поняла слишком общо.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace KdgNetScanner
{
    public class Hit
    {
        public string Kind = "", Brand = "", Model = "", From = "", Source = ""; public bool Weak;
        /// <summary>Модель вырезана из текста, который прислало устройство: там может оказаться имя хозяина или серийный номер. Показываем, но в ответ сами не подставляем</summary>
        public bool Caught;
        internal char RuleCode;
        /// <summary>Та же находка как подсказка: вид и марка видны, но устройство не опознано (спорная модель MAC, Джон 198 C32).</summary>
        internal Hit Hint() { var h = (Hit)MemberwiseClone(); h.Weak = true; return h; }
        internal bool Identifies
        {
            get
            {
                if (Weak) return false;
                if (Source == People.Source || RuleCode == 'H' || RuleCode == 'S') return true;
                return Model != "";
            }
        }
        /// <summary>Запись общей базы, из которой это взято: вид, марка, модель, начало MAC, порты, службы. null - не из неё</summary>
        public string[] Row;
        public string Text { get { string s = string.Join(" ", new[] { Kind, Brand, Model }.Where(x => x != "").ToArray()); return Weak ? "возможно, " + s : s; } }
    }

    public static class Library
    {
        class Rule { public char Code; public string Pattern, Mac, Kind, Brand, Model, Source; public Regex Rx; }
        class Data
        {
            public DateTime Date;
            public Dictionary<char, List<Rule>> Rules = new Dictionary<char, List<Rule>>();
            public Dictionary<string, string> Firms = new Dictionary<string, string>(), Apple = new Dictionary<string, string>(), Years = new Dictionary<string, string>();
            public Dictionary<string, string[]> Usb = new Dictionary<string, string[]>();
            public Dictionary<string, string> Things = new Dictionary<string, string>(), Vendors = new Dictionary<string, string>();      // USB: остальные устройства и производители
            public int UsbCount, RuleCount;
        }
        static readonly object gate = new object();
        static volatile Data data;
        static readonly Dictionary<string, Hit> seen = new Dictionary<string, Hit>();
        static Data All { get { if (data == null) lock (gate) if (data == null) data = Load(); return data; } }
        public static DateTime Date { get { return All.Date; } }

        static Data Load()
        {
            var b = new Data();
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("library.gz"))
            using (var z = new GZipStream(s, CompressionMode.Decompress))
            using (var r = new StreamReader(z, Encoding.UTF8))
            {
                string l = r.ReadLine() ?? "";
                DateTime.TryParseExact(l.TrimStart('#'), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out b.Date);
                while ((l = r.ReadLine()) != null)
                {
                    string[] f = l.Split('\t');
                    if (f.Length < 3) continue;
                    char c = f[0][0];
                    if (c == 'C') b.Firms[f[1]] = f[2];
                    else if (c == 'A') b.Apple[f[1]] = f[2];
                    else if (c == 'U') b.Usb[f[1]] = new[] { f[2], f.Length > 3 ? f[3] : "" };
                    else if (c == 'P') b.Things[f[1]] = f[2];
                    else if (c == 'K') b.Vendors[f[1]] = f[2];
                    else if (c == 'Y') foreach (string p in f[2].Split(' ')) b.Years[p] = f[1];
                    else if (f.Length >= 7)
                    {
                        List<Rule> t; if (!b.Rules.TryGetValue(c, out t)) b.Rules[c] = t = new List<Rule>();
                        t.Add(new Rule { Code = c, Pattern = f[1], Mac = f[2], Kind = f[3], Brand = f[4], Model = f[5], Source = f[6] });
                    }
                }
            }
            b.UsbCount = b.Usb.Keys.Union(b.Things.Keys).Count(); b.RuleCount = b.Rules.Values.Sum(x => x.Count) + b.Apple.Count;
            return b;
        }
        /// <summary>Сколько чего сейчас в базах, для подсказки у огонька (Тим 29.12.2026). Считаем загруженное; пока базы не прочитаны - пусто, окно их чтения не ждёт.</summary>
        public static string Holds()
        {
            Data d = data; if (d == null || !Oui.Loaded) return "";
            var rows = new[] { new KeyValuePair<string, int>("USB-устройства", d.UsbCount), new KeyValuePair<string, int>("начала MAC-адресов производителей", Oui.Count), new KeyValuePair<string, int>("производители Bluetooth", d.Firms.Count), new KeyValuePair<string, int>("правила узнавания устройств", d.RuleCount), new KeyValuePair<string, int>("модели от пользователей", People.Count) }.Where(x => x.Value > 0).ToList();
            Func<int, string> n = x => x.ToString("N0", CultureInfo.CurrentCulture);
            return Lang.F("Сейчас в базе записей: {0}", n(rows.Sum(x => x.Value))) + "\n" + string.Join("\n", rows.Select(x => Kind.Up(Lang.T(x.Key)) + ": " + n(x.Value)).ToArray()) + "\n\n" + Lang.T("С вашей помощью устройств в базе может стать больше.");
        }
        /// <summary>Прочитать базы заранее, не в потоке окна.</summary>
        public static void Warm(Action done) { global::System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { int n = All.UsbCount + Oui.Count; done(); } catch (Exception ex) { global::System.Diagnostics.Debug.WriteLine(ex); } }); }

        // Текст приходит от чужих устройств, поэтому у каждого сравнения есть предел времени
        static Match Try(Rule r, string text)
        {
            try
            {
                if (r.Rx == null) r.Rx = new Regex(r.Pattern, RegexOptions.CultureInvariant | (r.Code == 'N' ? RegexOptions.IgnoreCase : 0), TimeSpan.FromMilliseconds(50));
                return r.Rx.Match(text);
            }
            catch (RegexMatchTimeoutException) { return Match.Empty; }
            catch (ArgumentException) { r.Rx = new Regex("(?!)"); return Match.Empty; }      // правило записано не по-нашему
        }

        static Hit Make(Rule r, Match m, string from, bool weak)
        {
            string model = Regex.Replace(r.Model, @"\$(\d)", x => m == null ? "" : m.Groups[int.Parse(x.Groups[1].Value)].Value).Trim();
            if (model.Length > 40 || r.Brand != "" && string.Equals(model, r.Brand, StringComparison.OrdinalIgnoreCase)) model = "";
            if (r.Brand != "" && model.StartsWith(r.Brand + " ", StringComparison.OrdinalIgnoreCase)) model = model.Substring(r.Brand.Length + 1);
            return new Hit { RuleCode = r.Code, Kind = r.Kind, Brand = r.Brand, Model = model, From = from, Source = r.Source, Weak = weak, Caught = model != "" && r.Model.Contains("$") };
        }

        static Hit ByRules(char code, string text, string from)
        {
            List<Rule> l;
            if (string.IsNullOrEmpty(text) || !All.Rules.TryGetValue(code, out l)) return null;
            foreach (Rule r in l) { Match m = Try(r, text); if (m.Success) return Make(r, m, from, false); }
            return null;
        }

        static string Hex(string mac) { return new string((mac ?? "").Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant(); }

        internal static string Part(string text, string key)
        {
            foreach (string x in (text ?? "").Split(new[] { "; " }, StringSplitOptions.None)) if (x.StartsWith(key)) return x.Substring(key.Length);
            return "";
        }

        /// <summary>Что говорят об устройстве открытые базы: самый надёжный признак или null.</summary>
        public static Hit Find(Device d)
        {
            // 1.39 A3 (Джон 193): устройство называет разные модели - модель из открытых баз (по имени, странице, порту) не показываем и "точно" не даём
            if (Base.Argued(d) || d.MacView != null) { Hit x = Found(d);      /* спор по всему MAC (Джон 197 C29): модели нет, "точно" нет (198 C32); у строки с моделью другой строки MAC (MacView) открытая база модели не даёт (201 C47) */ return x == null || x.Model != "" ? null : x.Hint(); }
            return Found(d);
        }
        static Hit Found(Device d)
        {
            string key = string.Join("\n", new[] { d.Ip.ToString(), d.NearEpoch.ToString(), Near.Fresh ? "1" : "0", d.RemoteNet, d.Not, d.Mac, d.HostName, d.Says, d.Web, d.Dhcp, string.Join(",", d.Services.OrderBy(x => x, StringComparer.Ordinal).ToArray()), string.Join(",", d.Ports.Concat(d.TvPorts).Select(x => x.ToString()).ToArray()) });
            Hit h; int was;
            lock (seen) { if (seen.TryGetValue(key, out h)) return h; was = era; }
            lock (gate) h = Look(d);
            lock (seen) { if (era != was) return h; if (seen.Count > 5000) seen.Clear(); seen[key] = h; }      // база успела обновиться: найденное по старой не запоминаем
            return h;
        }

        /// <summary>Забыть найденное: обновилась общая база.</summary>
        public static void Forget() { lock (seen) { seen.Clear(); era++; } }
        static int era;

        static Hit Look(Device d)
        {
            Data b = All; List<Rule> l; string mac = Hex(d.Mac), name = d.HostName;
            if (name.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 6);
            if (d.Services.Contains("_hap") && d.Says != "" && b.Rules.TryGetValue('H', out l))
                foreach (Rule r in l.OrderByDescending(x => x.Pattern.Length))
                    if (d.Says == r.Pattern || d.Says.StartsWith(r.Pattern + " ") || d.Says.StartsWith(r.Pattern + "-")) return Make(r, null, "модель, которую само называет", false);
            // Имя вместе с началом MAC надёжнее одного имени
            if (name != "" && b.Rules.TryGetValue('N', out l))
                foreach (bool both in new[] { true, false })
                    foreach (Rule r in l)
                        if (r.Mac != "" == both && (r.Mac == "" || mac.StartsWith(r.Mac, StringComparison.Ordinal))) { Match m = Try(r, name); if (m.Success) return Make(r, m, "имя в сети", false); }
            // Модель, которую назвали люди из разных сетей: начало MAC то же, совпали службы. После правил по имени, до общих правил по одной службе
            Hit p = People.Find(d); if (p != null && !p.Weak) return p;
            if (b.Rules.TryGetValue('S', out l))
                foreach (Rule r in l) if (d.Services.Contains(r.Pattern)) return Make(r, null, "служба " + r.Pattern, false);
            string realm = Part(d.Web, "вход в: ");
            Hit h = ByRules('T', Part(d.Web, "страница: "), "страница устройства") ?? ByRules('R', realm == "" ? "" : "Basic realm=\"" + realm + "\"", "окно входа")
                ?? ByRules('W', Part(d.Web, "веб-сервер: "), "веб-сервер") ?? ByRules('X', Part(d.Web, "SSH: "), "SSH") ?? ByRules('V', Part(d.Dhcp, "система: "), "запрос адреса (DHCP)");
            if (h != null) return h;
            if (p != null) return p;      // только порты: "возможно", но модель точнее, чем одна марка по MAC
            Hit near = d.Remote ? null : Near.Find(d); if (near != null) return near;      // названо на другом компьютере этой сети: только вопросом
            if (mac != "" && b.Rules.TryGetValue('M', out l))
                foreach (Rule r in l) if (mac.StartsWith(r.Mac, StringComparison.Ordinal)) return Make(r, null, "начало MAC", true);
            return null;
        }

        static readonly string[] Vague = { "бытовая техника", "пылесос или очиститель воздуха", "умное устройство", "похоже на платёжный терминал", "похоже на кассу или платёжный терминал", "устройство умного дома", "похоже на бытовую технику", "сетевое оборудование", "похоже на музыкальную технику", "крупная бытовая техника", "мелкая бытовая техника", "компьютер или принтер HP", "роутер или точка Wi-Fi", "Xbox или Surface", "Amazon (Fire TV, Echo)" };
        /// <summary>Своя догадка пустая или слишком общая, её можно уточнить.</summary>
        public static bool IsVague(string guess) { return string.IsNullOrEmpty(guess) || guess.StartsWith("есть ") || guess.StartsWith("техника ") || Vague.Contains(guess); }

        /// <summary>Уточнение общей догадки или "".</summary>
        public static string Better(Device d, string guess)
        {
            Hit h = Find(d);
            if (!IsVague(guess))
                return h != null && h.Identifies && h.Kind == guess && h.Model != "" ? h.Text : "";
            // Начало MAC говорит только о марке: свою общую догадку оно не отменяет
            return h == null || h.Weak && !string.IsNullOrEmpty(guess) && !guess.StartsWith("есть ") && !guess.StartsWith("техника ") ? "" : h.Text;
        }

        public static string Firm(ushort company) { string s; return All.Firms.TryGetValue(company.ToString("X4"), out s) ? s : ""; }
        public static string Apple(string id) { string s; return All.Apple.TryGetValue(id ?? "", out s) ? s : ""; }

        /// <summary>Устройство по имени в Bluetooth или "".</summary>
        public static string Blue(string name)
        {
            Hit h;
            lock (gate) h = ByRules('B', name, "имя в Bluetooth");
            if (h != null) return h.Text;
            return Kind.ApplianceName(name);
        }

        /// <summary>Название и производитель по коду USB вида 145F:0224 или null.</summary>
        /// <summary>Любое устройство USB по коду: название и производитель, чего база не знает - пусто.</summary>
        public static string[] UsbAny(string code)
        {
            string[] s = Usb(code); if (s != null) return s; code = (code ?? "").ToUpperInvariant(); string n, v;
            return new[] { All.Things.TryGetValue(code, out n) ? n : "", All.Vendors.TryGetValue(code.Split(':')[0], out v) ? v : "" };
        }
        public static string[] Usb(string code) { string[] s; return All.Usb.TryGetValue((code ?? "").ToUpperInvariant(), out s) ? s : null; }

        /// <summary>С какого года производителю выдано это начало адреса; "" - неизвестно или адрес случайный.</summary>
        public static string Since(string mac)
        {
            string h = Hex(mac), y;
            if (h.Length != 12 || (Convert.ToByte(h.Substring(0, 2), 16) & 2) != 0) return "";
            // Общий блок поделён между фирмами, его год о самой фирме не говорит
            return All.Years.TryGetValue(h.Substring(0, 9), out y) || All.Years.TryGetValue(h.Substring(0, 7), out y) || !Oui.IsShared(h.Substring(0, 6)) && All.Years.TryGetValue(h.Substring(0, 6), out y) ? y : "";
        }
    }
}
