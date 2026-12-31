// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Языки программы. Ключ перевода - сам русский текст: программа написана по-русски, и в данных (devices.xml, снимки, общая база)
// остаётся русский текст, переводится только то, что видит человек, в том месте, где он это видит. Нет перевода - показываем русский,
// программа не ломается. Переводы лежат внутри программы: lang.en.txt и т.п. (сжатые), формат описан в Parse.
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
    public static class Lang
    {
        /// <summary>Языки программы: код и название на самом языке. Порядок - как в меню.</summary>
        public static readonly string[][] All =
        {
            new[] { "en", "English" }, new[] { "ru", "Русский" }, new[] { "el", "Ελληνικά" }, new[] { "es", "Español" }, new[] { "de", "Deutsch" },
            new[] { "fr", "Français" }, new[] { "it", "Italiano" }, new[] { "pt", "Português" }, new[] { "pl", "Polski" }, new[] { "tr", "Türkçe" },
            new[] { "hy", "Հայերեն" }, new[] { "he", "עברית" }, new[] { "zh", "简体中文" }, new[] { "tw", "繁體中文" },
        };

        /// <summary>Нынешний язык, двухбуквенный код.</summary>
        public static string Code = "ru";

        /// <summary>Язык пишут справа налево (иврит): окна зеркальные, таблицы и адреса остаются слева направо.</summary>
        /// <summary>Запятая между частями, которые сложены уже после перевода.</summary>
        public static string Comma { get { return Han ? "\uFF0C" : ", "; } }
        static bool Han { get { return Code == "zh" || Code == "tw"; } }
        /// <summary>Шрифт Windows для языка: иероглифам нужен свой, иначе их рисует случайный (японский) шрифт.</summary>
        public static string Face { get { return Code == "zh" ? "Microsoft YaHei UI" : Code == "tw" ? "Microsoft JhengHei UI" : "Segoe UI"; } }
        // В китайском знаки препинания полной ширины и без пробелов: запятые, двоеточия и точки, которыми программа соединяет части фразы
        const string hz = @"[\u3001-\u303F\u4E00-\u9FFF\uFF01-\uFF60]";
        static readonly Regex hanMark = new Regex("(?:(?<=" + hz + @")([,:])(?: +|$)|, +(?=" + hz + "))", RegexOptions.CultureInvariant), hanDot = new Regex(@"(?<=[\u4E00-\u9FFF\uFF09\u300D])\.(?=\s|$)", RegexOptions.CultureInvariant), hanGap = new Regex(@"(?<=[\u3002\uFF0C\uFF1A\uFF1B\uFF1F\uFF01]) +(?=\S)", RegexOptions.CultureInvariant);
        static string Tidy(string s)
        {
            if (!Han || string.IsNullOrEmpty(s) || s.IndexOf('|') >= 0) return s;
            return hanGap.Replace(hanDot.Replace(hanMark.Replace(s, m => m.Value[0] == ':' ? "\uFF1A" : "\uFF0C"), "\u3002"), "");
        }
        // Скорости в программе записаны с запятой: "2,5 Гбит/с". В этих языках дробь пишут через точку
        static readonly Regex comma = new Regex(@"(?<=\d),(?=\d+ (?:[GM]bit/s|ms|毫秒))", RegexOptions.CultureInvariant);
        static string Point(string s, string ru) { return s != null && s != ru && (Code == "en" || Code == "he" || Han) ? comma.Replace(s, ".") : s; }
        /// <summary>Дробное число по языку программы, а не Windows: в en, he, zh и tw точка, в остальных запятая.</summary>
        public static string Num(double v, string format) { string s = v.ToString(format, CultureInfo.InvariantCulture); return Code == "en" || Code == "he" || Han ? s : s.Replace('.', ','); }
        public static bool Rtl { get { return Code == "he"; } }
        /// <summary>Текст из нескольких строк для поля ввода: ему нужны переносы \r\n.</summary>
        public static string Lines(string s) { return T((s ?? "").Replace("\r\n", "\n")).Replace("\n", "\r\n"); }

        static bool Hebrew(char c) { return c >= '\u0590' && c <= '\u05FF'; }
        /// <summary>Строка в основном на иврите: рисуем её справа налево. Список латинских имён с одним словом на иврите остаётся слева направо.</summary>
        public static bool Right(string s)
        {
            if (!Rtl || s == null) return false; int he = 0, la = 0;
            foreach (char c in s) if (Hebrew(c)) he++; else if (char.IsLetter(c)) la++;
            return he > 0 && he * 2 >= la;
        }
        // Адреса, даты, пути и названия внутри фразы на иврите: невидимые метки направления, иначе 30-FD-02 показывается как FD-02-30, а скобки уезжают
        static readonly Regex run = new Regex(@"(?<![A-Za-z0-9_\u200E{])(?:(?<![\u0590-\u05FF])-(?=\d))?[A-Za-z0-9~#][A-Za-z0-9_\-:./\\@~+#]*(?: ?\([A-Za-z0-9]+\)| -?[A-Za-z0-9&][A-Za-z0-9_\-:./\\@~+#]*|, [A-Za-z][A-Za-z0-9_\-:./\\@~+#]*)*(?<![.:])", RegexOptions.CultureInvariant), shut = new Regex(@"(?<=\u200E\))(?!\u200F)", RegexOptions.CultureInvariant);
        static string Marks(string s)
        {
            if (!Rtl || string.IsNullOrEmpty(s) || s.IndexOf('|') >= 0 || !s.Any(Hebrew)) return s;      // | - список видов файлов или формы слова
            if (Regex.IsMatch(s, @"\.(csv|html|xml|pdf|png)$")) return s;      // имя файла
            return shut.Replace(run.Replace(s, m => m.Value.All(c => char.IsDigit(c) || c == '.') ? m.Value : "\u200E" + m.Value + "\u200E"), "\u200F");
        }

        /// <summary>Переводы одного языка: точные фразы и шаблоны с местами для подстановки.</summary>
        public class Book
        {
            public Dictionary<string, string> Exact = new Dictionary<string, string>();
            public List<Pattern> Patterns = new List<Pattern>();
            public int Count { get { return Exact.Count; } }
        }
        static Book book = new Book();
        static readonly Dictionary<string, string> seen = new Dictionary<string, string>();        // уже найденные переводы составных фраз

        /// <summary>Есть ли перевод на этот язык внутри программы.</summary>
        public static bool Have(string code) { return code == "ru" || Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("lang." + code + ".gz"); }

        /// <summary>Выбрать язык. Пусто - по языку Windows; русский - только если Windows русская, иначе английский. Вызывать первым в Main.</summary>
        public static void Use(string chosen)
        {
            string c = (chosen ?? "").Trim().ToLowerInvariant();
            if (c == "" || !Have(c))
            {
                string full = CultureInfo.CurrentUICulture.Name, w = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
                if (w == "zh" && Regex.IsMatch(full, "Hant|TW|HK|MO|CHT", RegexOptions.IgnoreCase)) w = "tw";      // китайский: Тайвань, Гонконг и Макао пишут традиционными иероглифами
                c = w == "ru" || w == "uk" || w == "be" ? "ru" : Have(w) ? w : Have("en") ? "en" : "ru";
            }
            Use(c, c == "ru" ? new Book() : Load(c));
        }
        /// <summary>Заглавная буква по правилам языка программы, а не Windows: в турецком i даёт İ, в остальных I.</summary>
        static char Small(char c) { return Code == "tr" && c == '\u0130' ? 'i' : Code == "tr" && c == 'I' ? '\u0131' : char.ToLowerInvariant(c); }
        public static char Big(char c) { return c == 'i' && Code == "tr" ? '\u0130' : char.ToUpperInvariant(c); }

        /// <summary>Взять готовый набор переводов (для проверок).</summary>
        public static void Use(string code, Book b) { lock (seen) { Code = code; book = b ?? new Book(); seen.Clear(); } }

        public static Book Load(string code)
        {
            var b = new Book();
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("lang." + code + ".gz"))
                {
                    if (s == null) return b;
                    using (var z = new GZipStream(s, CompressionMode.Decompress)) using (var r = new StreamReader(z, Encoding.UTF8)) Parse(r.ReadToEnd(), b);
                }
            }
            catch (Exception) { }
            return b;
        }

        /// <summary>
        /// Файл перевода: пары строк "русский текст" и "перевод", между парами пустая строка. Перенос строки внутри текста - \n.
        /// Строки, начинающиеся с #, - пояснения переводчику.
        /// Шаблон: в русском тексте {0}, {1}... - изменяемые части фразы (числа, названия), они переводятся отдельно;
        /// {#0} - часть, которую не переводить (имя, которое дал человек). {сеть|сети|сетей} в русском тексте - любое из этих слов.
        /// В переводе {0} - та же часть, {0|network|networks} - слово в форме для числа из части 0.
        /// </summary>
        public static void Parse(string text, Book b)
        {
            var pair = new List<string>();
            foreach (string raw in (text.Replace("\r\n", "\n") + "\n\n").Split('\n'))
            {
                if (raw.StartsWith("#")) continue;
                if (raw.Trim() == "")
                {
                    if (pair.Count == 2)
                    {
                        string k = Unescape(pair[0]), v = Unescape(pair[1]);
                        b.Exact[k] = v;
                        if (Pattern.Is(k)) try { b.Patterns.Add(new Pattern(k, v)); } catch (ArgumentException) { }      // испорченный шаблон пропускаем
                    }
                    pair.Clear(); continue;
                }
                pair.Add(raw);
            }
            b.Patterns.Sort((x, y) => y.Weight.CompareTo(x.Weight));        // сначала шаблоны с самым длинным постоянным текстом
        }
        static string Unescape(string s) { return s.Replace("\\n", "\n").Replace("\\t", "\t"); }

        /// <summary>Шаблон фразы, собранной из частей: "Кабель работает на {0}, хотя карта умеет {1}".</summary>
        public class Pattern
        {
            static readonly Regex part = new Regex(@"\{([#%]?)(\d)\}|\{([^{}|]*(?:\|[^{}|]*)+)\}");      // {0} часть, {#0} без перевода, {%0} только число
            public readonly Regex R; public readonly string To; public readonly int Weight; readonly bool[] raw = new bool[10];
            readonly string first = "", last = "";
            public static bool Is(string ru) { return Regex.IsMatch(ru, @"\{[#%]?\d\}"); }
            public Pattern(string ru, string to)
            {
                To = to; var sb = new StringBuilder("^"); int at = 0; var used = new HashSet<int>();
                var counted = new HashSet<int>(Regex.Matches(to, @"\{(\d)\|").Cast<Match>().Select(x => x.Groups[1].Value[0] - '0'));      // по этой части выбирается форма слова: в ней должно быть число
                var all = part.Matches(ru);
                foreach (Match m in all)
                {
                    string lit = ru.Substring(at, m.Index - at); sb.Append(Regex.Escape(lit)); Weight += lit.Length;
                    if (at == 0) first = lit;
                    if (m.Groups[2].Success)
                    {
                        int i = m.Groups[2].Value[0] - '0';
                        bool edge = m.Index == 0 || m.Index + m.Length == ru.Length;      // пустой может быть только часть с краю фразы
                        string body = m.Groups[1].Value == "%" || counted.Contains(i) ? @"-?\d[\d\s.,]*" : edge ? ".*?" : ".+?";
                        sb.Append(used.Add(i) ? "(?<p" + i + ">" + body + ")" : "\\k<p" + i + ">"); raw[i] = m.Groups[1].Value != "";
                    }
                    else { sb.Append("(?:" + string.Join("|", m.Groups[3].Value.Split('|').Select(x => Regex.Escape(x))) + ")"); Weight += 2; }
                    at = m.Index + m.Length;
                    tail = m.Groups[2].Success && at == ru.Length ? m.Groups[2].Value[0] - '0' : -1;
                }
                if (at == 0) first = ru;
                last = ru.Substring(at); sb.Append(Regex.Escape(last)).Append("$"); Weight += last.Length;
                R = new Regex(sb.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));      // строка из сети не должна задержать окно
            }
            static readonly Regex counts = new Regex(@"^-?\d[\d\s.,]*(?<!\.)\.$");
            static readonly Regex stop = new Regex(@"[.!?]\s+\p{Lu}");
            /// <summary>Часть в середине фразы не может захватить следующее предложение.</summary>
            public bool Fits(Match m) { for (int i = 0; i < 10; i++) if (i != tail && m.Groups["p" + i].Success && stop.IsMatch(m.Groups["p" + i].Value) || m.Groups["p" + i].Success && Torn(m.Groups["p" + i].Value)) return false; return true; }
            // "443 (веб), 5000 (веб)" - не "число (часть)": скобка закрылась раньше
            static bool Torn(string s) { int n = 0; foreach (char c in s) { if (c == '(') n++; else if (c == ')' && --n < 0) return true; } return false; }
            int tail = -1;      // часть в самом конце фразы: только она может вместить несколько предложений
            public bool Quick(string s) { return s.StartsWith(first, StringComparison.Ordinal) && s.EndsWith(last, StringComparison.Ordinal); }
            internal string Apply(Match m, int depth)
            {
                // "Сети Wi-Fi вокруг: 4." - точка кончает предложение, а не число: в переводе после числа бывают ещё слова
                bool dot = tail >= 0 && counts.IsMatch(m.Groups["p" + tail].Value);
                return Fill(To, i => { var g = m.Groups["p" + i]; string v = dot && i == tail ? g.Value.TrimEnd('.') : g.Value; return !g.Success ? "" : raw[i] ? v : Tr(v, depth + 1); },
                               i => Number(m.Groups["p" + i].Value)) + (dot ? "." : "");
            }
        }

        /// <summary>Подставить части в перевод: {0} и {0|форма|формы}.</summary>
        static string Fill(string to, Func<int, string> value, Func<int, long> number, string lang = null)
        {
            return Regex.Replace(to, @"\{(\d)(?:\|([^{}]*))?\}", x =>
            {
                int i = x.Groups[1].Value[0] - '0';
                if (!x.Groups[2].Success) return value(i);
                string[] f = x.Groups[2].Value.Split('|');
                return f[Math.Min(f.Length - 1, Form(lang ?? Code, Math.Abs(number(i)), f.Length))];
            });
        }
        static readonly Regex[] cuts = { new Regex(@"((?<=[.!?])\s+(?=[\p{Lu}""(]))"), new Regex(@"(:\s+)"), new Regex(@"(,\s+)"), new Regex(@"( - )") };      // разделители остаются в частях
        static readonly Regex named = new Regex(@"^([\p{IsCyrillic}][\p{IsCyrillic} \-]*[\p{IsCyrillic}])( [A-Z0-9][^\p{IsCyrillic}]*)$");
        static long Number(string s) { var m = Regex.Match(s ?? "", @"\d+"); long n; return m.Success && long.TryParse(m.Value, out n) ? n : 0; }
        static bool Cyrillic(string s) { foreach (char c in s) if (c >= 'Ѐ' && c <= 'ӿ') return true; return false; }

        static readonly Regex dots = new Regex(@"(?<=\. ?[\u03BCm])\.\.(?!\.)");      // время "9:25 π.μ." в конце предложения: точка одна
        /// <summary>Перевод русского текста там, где его видит человек. Неизвестный текст остаётся как есть. Никогда не бросает.</summary>
        public static string T(string ru)
        {
            try { string t = Marks(Point(dots.Replace(Tr(ru, 0), "."), ru)); if (MissFile != null && t == ru && Cyrillic(ru ?? "")) Miss(ru); return t == ru ? t : Tidy(t); }
            catch (Exception) { return ru; }
        }
        /// <summary>Для проверок: файл, куда записываются фразы, для которых не нашлось перевода. Обычно пусто.</summary>
        public static string MissFile;
        static void Miss(string s) { lock (seen) try { File.AppendAllText(MissFile, s.Replace("\n", "\\n") + "\n", Encoding.UTF8); } catch (Exception) { } }
        /// <summary>На экране просто "NAS": "хранилище" в этом слове уже есть (Тим 28.12.2026). В записях и в общей базе вид прежний: его ждут старые версии и приёмник.</summary>
        internal static string Short(string s) { return s != null && s.IndexOf("NAS", StringComparison.Ordinal) >= 0 ? s.Replace("NAS-хранилище", "NAS").Replace("Хранилища (NAS)", "NAS") : s; }
        static string Tr(string ru, int depth)
        {
            Book b = book;
            if (string.IsNullOrEmpty(ru) || b.Count == 0) return Short(ru);
            string t; if (b.Exact.TryGetValue(ru, out t)) return t;
            string brief = Short(ru); if (brief != ru) { if (Known(ru, b, out t)) return t; ru = brief; }
            if (!Cyrillic(ru)) return ru;
            lock (seen) if (seen.TryGetValue(ru, out t)) return t;
            t = Find(ru, depth, b);
            lock (seen) if (seen.Count < 50000) seen[ru] = t;
            return t;
        }
        /// <summary>Фраза есть в словаре целиком, с той же или другой первой буквой.</summary>
        static bool Known(string s, Book b, out string t)
        {
            if (b.Exact.TryGetValue(s, out t)) return true; if (!Cyrillic(s)) { t = s; return true; } if (s == "" || !char.IsUpper(s[0]) || !b.Exact.TryGetValue(char.ToLowerInvariant(s[0]) + s.Substring(1), out t) || t == "") return false;
            t = Big(t[0]) + t.Substring(1); return true;
        }
        /// <summary>1.42.1: вид устройства и модель латиницей, "KVM-консоль NanoKVM Pro", "похоже на компьютер: Dell Vostro". Вид переводим целиком, модель не трогаем.</summary>
        static bool Named(string s, Book b, out string t)
        {
            t = null; int last = s.Length - 1; while (last >= 0 && !Cyrillic(s[last].ToString())) last--; if (last < 0) return false;
            for (int i = s.LastIndexOf(' '); i > last; i = s.LastIndexOf(' ', i - 1))
            {
                string kind = s.Substring(0, i).TrimEnd(':'), x; if (Base.KindOf(kind) == "" && !Kind.Loosely(kind) && !string.Equals(kind, "устройство умного дома", StringComparison.OrdinalIgnoreCase) || !Known(kind, b, out x)) continue;
                t = x + s.Substring(kind.Length); return true;
            }
            return false;
        }
        static string Find(string ru, int depth, Book b)
        {
            string t;
            string trim = ru.Trim(' ', '\n', '\t', '\r');
            if (trim.Length > 0 && trim.Length < ru.Length) { int a = ru.IndexOf(trim, StringComparison.Ordinal); return ru.Substring(0, a) + Tr(trim, depth) + ru.Substring(a + trim.Length); }
            // Хвостовые знаки переводим отдельно: "Сеть:" и "Сеть" - одна запись
            string core = ru.TrimEnd(':', '.', '…'); if (core.Length > 0 && core.Length < ru.Length && b.Exact.TryGetValue(core, out t)) { string end = ru.Substring(core.Length); return t + (Code == "hy" && end == "." ? "\u0589" : Code == "zh" || Code == "tw" ? (end == "." ? "\u3002" : end == ":" ? "\uFF1A" : end) : end); }      // в армянском предложение кончается знаком "верчакет"
            // И наоборот: "открытые порты" внутри фразы - запись "Открытые порты". В немецком существительные остаются с большой
            if (char.IsLower(ru[0]) && b.Exact.TryGetValue(char.ToUpperInvariant(ru[0]) + ru.Substring(1), out t) && t.Length > 1) return Code == "de" || !char.IsLower(t[1]) ? t : Small(t[0]) + t.Substring(1);
            // "Этот компьютер" в начале строки - запись "этот компьютер"; до шаблонов, иначе переведётся только второе слово
            if (char.IsUpper(ru[0]) && b.Exact.TryGetValue(char.ToLowerInvariant(ru[0]) + ru.Substring(1), out t) && t.Length > 0) return Big(t[0]) + t.Substring(1);
            // "Компьютер с Windows, кабель", "Принтер - вероятно": обе части известны целиком, шаблон "Компьютер {0}" их не разрывает
            foreach (string mark in new[] { ", ", " - " })
            {
                int i = ru.LastIndexOf(mark, StringComparison.Ordinal); string x, y; if (i > 0 && (Known(ru.Substring(0, i), b, out x) || Named(ru.Substring(0, i), b, out x)) && Known(ru.Substring(i + mark.Length), b, out y)) return x + mark + y;
            }
            if (Named(ru, b, out t)) return t;
            if (depth > 5) return ru;
            foreach (Pattern p in b.Patterns) if (p.Quick(ru)) { Match m = p.R.Match(ru); if (m.Success && p.Fits(m)) return p.Apply(m, depth); }
            if (ru.IndexOf('\n') >= 0) return string.Join("\n", ru.Split('\n').Select(x => Tr(x, depth + 1)));
            // Фраза из нескольких предложений или перечень через запятую: переводим по частям
            foreach (Regex cut in cuts)
            {
                string[] parts = cut.Split(ru);
                if (parts.Length < 2) continue;
                string[] done = new string[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i % 2 == 1) { done[i] = parts[i]; continue; }      // нечётные - сами разделители
                    int j = parts.Length - 1 - (parts.Length - 1) % 2; t = null;      // несколько предложений подряд бывают одной записью
                    for (; j > i; j -= 2) { string many = string.Join("", parts, i, j - i + 1); if (b.Exact.TryGetValue(many, out t)) break; }
                    if (j > i) { done[i] = t; for (int x = i + 1; x <= j; x++) done[x] = ""; i = j; }
                    else done[i] = Tr(parts[i], depth + 1);
                }
                if (!done.SequenceEqual(parts)) return string.Concat(done);
            }
            // "роутер MikroTik", "колонка или саундбар Sonos": вид устройства переводится, марка остаётся
            Match brand = named.Match(ru);
            if (brand.Success) { string kind = brand.Groups[1].Value; t = Tr(kind, depth + 1); if (t != kind) return t + brand.Groups[2].Value; }
            // "Принтер" в начале строки и "принтер" в середине фразы - одна запись
            if (char.IsUpper(ru[0])) { string low = char.ToLowerInvariant(ru[0]) + ru.Substring(1); t = Tr(low, depth + 1); if (t != low && t.Length > 0) return Big(t[0]) + t.Substring(1); }
            return ru;
        }

        /// <summary>Шаблон с {0}, {1}...: порядок слов в языках разный, поэтому фразы не склеиваются из кусков. {0|форма|формы} - слово для числа.</summary>
        public static string F(string ru, params object[] a)
        {
            Func<int, string> val = i => i < a.Length ? Convert.ToString(a[i], CultureInfo.CurrentCulture) : "";
            Func<int, long> num = i => { try { return i < a.Length && a[i] != null ? Convert.ToInt64(a[i], CultureInfo.InvariantCulture) : 0; } catch (Exception) { return Number(val(i)); } };
            string t; try { t = Tr(ru, 0); if (MissFile != null && t == ru && Cyrillic(ru ?? "")) Miss(ru); } catch (Exception) { t = ru; }      // метки направления - после подстановки
            try { string r = Point(dots.Replace(Fill(t, val, num, t == ru ? "ru" : null), "."), t == ru ? null : ""); return Han && t != ru ? Tidy(r) : Marks(r); }
            catch (Exception) { try { return Fill(ru, val, num, "ru"); } catch (Exception) { return ru; } }
        }

        /// <summary>Число со словом: Num(5, "сеть|сети|сетей") - "5 сетей", "5 networks".</summary>
        public static string Num(long n, string forms) { return n + " " + Word(n, forms); }
        /// <summary>Только слово в нужной форме. Нет перевода - русские формы по русскому правилу.</summary>
        public static string Word(long n, string forms)
        {
            string t = T(forms); string[] f = t.Split('|'); if (f.Length == 1) return f[0];
            return f[Math.Min(f.Length - 1, Form(t == forms ? "ru" : Code, Math.Abs(n), f.Length))];
        }
        /// <summary>Какую форму брать. Русский и польский - три формы, турецкий - одна, остальные - две (одно и много).</summary>
        static int Form(string lang, long n, int count)
        {
            long t = n % 10, h = n % 100;
            switch (lang)
            {
                case "ru": return t == 1 && h != 11 ? 0 : t >= 2 && t <= 4 && (h < 12 || h > 14) ? 1 : 2;
                case "pl": return n == 1 ? 0 : t >= 2 && t <= 4 && (h < 12 || h > 14) ? 1 : 2;
                case "fr": return n <= 1 ? 0 : 1;      // во французском 0 и 1 - единственное; португальский у нас европейский, там 0 - множественное
                case "tr": case "hy": case "zh": case "tw": return 0;      // после числа слово в единственном
                default: return n == 1 ? 0 : 1;
            }
        }
    }
}
