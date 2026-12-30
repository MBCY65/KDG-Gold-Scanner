// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Марка и модель из текста, прочитанного с фотографии наклейки. Только разбор строк: само чтение в PhotoRead.cs, окна в PhotoForm.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace KdgNetScanner
{
    /// <summary>Что удалось взять с фотографии. Это подсказка: решает человек, глядя на снимок.</summary>
    public class PhotoFound
    {
        public string Brand = "", Model = "";
        /// <summary>Как было прочитано, если вместо этого подставлена известная модель.</summary>
        public string Read = "";
        public int Score;      // 3 - рядом слово Model или такая модель известна, 2 - известна с точностью до похожих знаков, 1 - просто похоже на модель, 0 - ничего
        internal bool Near;      // стоит прямо за словом Model: надёжнее всего
        public int Line = -1;      // из какой строки
    }

    public static class Photo
    {
        const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        // Подписи на наклейке. M - модель. Остальные только обрывают значение модели: A - MAC, X - серийный номер и коды сертификации, W - имя сети и пароль, N - питание и прочее
        static readonly Regex Fields = new Regex(
            @"(?<M>(?<![\w.\-])(?:mod[eèé][l1I](?:lo|en|o|e|l)?|модель)(?:\s*-?\s*(?:no|number|name|nr|num|code|№)(?!\p{L})\.?)?(?:(?![\p{L}\d])|(?=[A-Z]{1,5}-?\d))(?:\s*/\s*(?:mod[eèé][l1I]\p{L}*|type|модель)(?!\p{L}))*|(?<![\w.\-])M\s?/\s?N\b)" +
            @"|(?<A>\bMAC\b(?:\s*-?\s*(?:ID|address|addr|adresse|адрес)(?!\p{L}))?|\bMAC(?=[0-9A-F]{6}))" +
            @"|(?<X>\bS\s?[/.]?\s?N\b\.?(?:\s*(?:no|number)\b)?|\bS/?N(?=[A-Z0-9]*\d)(?=[A-Z0-9]{7})|\bserial\b(?:\s*-?\s*(?:no|number|nr|num)\b\.?)?|серийн\p{L}*(?:\s*номер)?|\bFCC[\s.\-]*I\.?\s?D\.?|\bIC\s?:|\bP\s?/\s?N(?!\p{L})|\bpart\s*-?\s*(?:no|number)\b\.?|\bIMEI|\bUUID\b|\bEAN\b|\bUPC\b|\bPIN\b|\bcode\b(?=\s*:))" +
            @"|(?<W>\bSSID\b|\bWPA\d?\b|\bpass(?:word|phrase)\b|\bpass\b(?=\s*[:=])|(?<=\bwi-?fi\s+)pass\b|\bkey\b|\bpwd\b|\bpsk\b|\bservice\s+tag\b|\bkennwort\b|\bpasswort\b|пароль|\bcontrase\p{L}+|\bsenha\b|\bmot\s+de\s+passe\b|\bwachtwoord\b|κωδικ\p{L}+)" +
            @"|(?<N>\bFCC\b|\binput\b|\boutput\b|\bpower\b|\brating\b|\bmade in\b|\bUL\s?\d|\bEN\s?\d{4}|\bLISTED\b|\bSCAN\b|\bcode\b|https?:)", Any);
        const char Mac = '\u0001';      // место, где стоял MAC целиком
        static readonly Regex Address = new Regex(@"(?<![0-9A-Z])(?:[0-9A-F][\s:.\-]{0,2}){11}[0-9A-F](?![0-9A-Z])", Any);      // MAC в любой записи, хоть с пробелом
        static readonly Regex Serial = new Regex(@"^(?:S/?N|P/N)[A-Z]{0,3}\d|^MAC[0-9A-F]{6}", Any);      // номер, слившийся с подписью
        static readonly Regex Code = new Regex(@"[A-Za-z0-9][A-Za-z0-9+/\-]*[A-Za-z0-9+]");
        static readonly Regex Unit = new Regex(@"^\d+([.,\-/]\d+)*-?(V|VA|VAC|VDC|A|MA|W|KW|HZ|KHZ|MHZ|GHZ|MM|CM|KG|G|DC|AC|K|P|PORTS?|MBPS|GBPS|MB|GB|TB|ST|ND|RD|TH)$", Any);
        static readonly Regex Extra = new Regex(@"^(Pro|Plus|Max|Mini|Lite|Ultra|SE|II|III|LR|HD|Air|XL|Gen\d)$", Any), Stop = new Regex(@"^(type|rev|ver|version|hw|fw|v|class|no|nr|date|country|product|size|dc|ac)[.:]?\d*(\.\d+)*$", Any);

        /// <summary>Значение после слова Model: одно или несколько слов ("Archer C6", "RT-AX86U Pro"). Марка перед моделью отделяется. Пусто - на модель не похоже.</summary>
        static string Value(string s, string seen, out string brand, out string rest)
        {
            brand = rest = ""; s = s.Split(Mac)[0].Trim(' ', ':', '.', '-', '#', '/', '='); Match all = Regex.Match(s, @"^\(([^()]*)\)?$"); s = all.Success ? all.Groups[1].Value : Regex.Replace(s, @"\([^)]*\)?", " ");      // (EU), (2.8mm); в скобках вся модель - берём её
            var got = new List<string>(); bool digit = false, made = false; string[] words; int at = 0;
            if (seen != "" && s.StartsWith(seen + " ", StringComparison.OrdinalIgnoreCase)) { s = s.Substring(seen.Length + 1); made = true; }
            words = s.Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (; at < words.Length; at++)
            {
                string w = words[at].Trim('.', ':', '-', '/', ')', '*', '\'', '"'); if (w == "") continue;
                if (got.Count == 0 && !made && !w.Any(char.IsDigit) && string.Equals(Base.BrandOf(w), w, StringComparison.OrdinalIgnoreCase)) { brand = Base.BrandOf(w); made = true; continue; }
                if (!Regex.IsMatch(w, @"^[A-Za-z0-9][A-Za-z0-9+/\-.!]*$") || Regex.IsMatch(w, "^(S/N|P/N|MAC[0-9A-F]{6})", Any) || Unit.IsMatch(w) || Stop.IsMatch(w) || digit && !Extra.IsMatch(w) && !(got.Last().All(char.IsDigit) && Regex.IsMatch(w, "^(Wi-?Fi|PoE|LTE)$", Any)) || !digit && got.Count >= (made ? 4 : 2) && !w.Any(char.IsDigit)) break;
                if (!digit && !w.Any(char.IsDigit) && Regex.IsMatch(words[at], "[:=]$")) break;      // дальше чужая подпись
                got.Add(w); digit |= w.Any(char.IsDigit);
            }
            rest = string.Join(" ", words.Skip(at).ToArray()); string v = string.Join(" ", got.ToArray()), n = Base.Norm(v); int d = n.Count(char.IsDigit);
            if (digit && n.Length >= (made ? 2 : 3) && n.Length <= 30 && d < 8 && !(d == n.Length && n.Length > 6) && Net.ParseMac(v) == null) return v;
            return "";      // дальше по строке не ищем: там может стоять пароль или номер
        }

        /// <summary>Годится ли слово в модели: и буквы, и цифры, не серийный номер, не MAC, не напряжение.</summary>
        internal static bool Fits(string s)
        {
            string n = Base.Norm(s); int digits = n.Count(char.IsDigit);
            if (n.Length < 3 || n.Length > 24 || digits == 0 || digits == n.Length) return false;
            if (digits >= 8 || n.Length >= 11 && digits * 2 > n.Length) return false;      // серийный номер
            if (n.Length == 12 && n.All(Uri.IsHexDigit) || Net.ParseMac(s) != null || Unit.IsMatch(s)) return false;
            return !Regex.IsMatch(s, @"^(IP\d\d|IPV[46]|802|RJ-?45|USB\d|WI-?FI\d|CAT\d|2\.4G|WEEE|ROHS|CE\d)", Any);
        }
        /// <summary>Одинаковые для глаза машины знаки приведены к одному: L8690 и LB690 совпадут.</summary>
        internal static string Fold(string s)
        {
            return new string(Base.Norm(s).Select(c => c == 'B' ? '8' : c == 'O' || c == 'Q' || c == 'D' ? '0' : c == 'I' || c == 'L' || c == '|' ? '1' : c == 'S' ? '5' : c == 'Z' ? '2' : c == 'G' ? '6' : c).ToArray());
        }

        /// <summary>known - известные модели (марка, модель): по ним исправляем похожие знаки. hint - марка, которую человек уже выбрал.</summary>
        public static PhotoFound Pick(IList<string> lines, string hint, IEnumerable<string[]> known)
        {
            var best = new PhotoFound(); string brand = ""; hint = hint ?? ""; lines = lines.Select(l => l == null ? "" : l.Length > 300 ? l.Substring(0, 300) : l).ToList();      // настоящая строка наклейки длинной не бывает
            foreach (string l in lines) { brand = Base.BrandOf(Regex.Replace(l, @"[^\p{L}\d &-]", " ")); if (brand != "") break; }
            if (brand == "") foreach (string l in lines) { Match w = Regex.Match(l, @"(?<![a-z\-])([a-z\-]{3,30}?)(cn)?\.(com|net|eu|de|cn)\b", Any); if (w.Success) { brand = Base.BrandOf(w.Groups[1].Value); if (brand != "") break; } }
            string seen = hint != "" ? hint : brand;
            // сначала точное совпадение, потом по похожим знакам; одинаковый Fold у двух разных моделей - не исправляем
            var list = known.Where(k => k[1] != "" && Fits(k[1].Split(' ').Last())).ToList();
            Func<string, string[]> exact = s => list.FirstOrDefault(k => (seen == "" || k[0] == "" || Base.Norm(k[0]) == Base.Norm(seen)) && Base.Norm(k[1]) == Base.Norm(s));
            Func<string, string[]> alike = s =>
            {
                if (Base.Norm(s).Length < 5) return null;
                var l = list.Where(k => (seen == "" || k[0] == "" || Base.Norm(k[0]) == Base.Norm(seen)) && Fold(k[1]) == Fold(s)).GroupBy(k => Base.Norm(k[1])).Select(g => g.First()).ToList();
                return l.Count == 1 ? l[0] : null;
            };
            // Модель берём только по положительному признаку, всё остальное - пустое поле, человек видит снимок и впишет сам (Джон 292-298):
            // 1) значение сразу за словом Model; 2) Model стоит в строке одна, а в следующей строке одно значение; 3) слово без подписи - если такая модель уже есть в базе или оно стоит сразу за маркой либо видом устройства ("Switch GS305") выше всех подписей.
            // Чужих подписей без конца, на разных языках и без двоеточий, поэтому по ним ничего не решаем.
            var text = lines.Select(l => Address.Replace(l, " " + Mac + " ")).Where(l => l.Any(char.IsLetterOrDigit) || l.Contains(Mac)).ToList();
            bool above = true;      // подписей ещё не было
            for (int i = 0; i < text.Count; i++)
            {
                string s = text[i], own, rest; MatchCollection marks = Fields.Matches(s); string free = marks.Count == 0 ? s : s.Substring(0, marks[0].Index);
                int colon = free.IndexOfAny(new[] { ':', '=' }); if (colon >= 0) free = free.Substring(0, colon);
                foreach (Match c in Code.Matches(free)) { string v = c.Value.Trim('-', '/'); if (Fits(v) && ((exact(v) ?? alike(v)) != null || above && colon < 0 && Beside(text, i, free.Substring(0, c.Index), seen) && Sure(v, seen))) Take(best, v, i, 1, false, seen, exact, alike); }
                if (colon >= 0 || marks.Cast<Match>().Any(x => !(x.Value.Equals("FCC", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(s.Substring(x.Index + 3), @"^\s*[:=]")))) above = false;      // знак FCC - не подпись
                for (int m = 0; m < marks.Count; m++)
                {
                    if (!marks[m].Groups["M"].Success) continue;
                    int end = marks[m].Index + marks[m].Length; string v = Regex.Replace(s.Substring(end, (m + 1 < marks.Count ? marks[m + 1].Index : s.Length) - end), @"^\s*\([^)]*\)(?=\s*([:=]|$))", "");      // "(EU):" - пояснение к подписи
                    string left = Regex.Replace(s.Substring(0, marks[m].Index), @"(?<!\p{L})(regulatory|router|product|machine|device|printer|camera)\s*$", "", Any).TrimEnd();
                    if (left.EndsWith(":") || left.EndsWith("=") || m > 0 && left.Length <= marks[m - 1].Index + marks[m - 1].Length) continue;      // слева подпись, которая сама ждёт значения: чьё что, неясно
                    if (v.Any(char.IsLetterOrDigit)) { if (Columns(text, i - 1, i + 1)) continue; v = Value(v, seen, out own, out rest); if (v != "") Take(best, v, i, 3, true, seen != "" ? seen : own, exact, alike); }
                    else if (marks.Count == 1 && left == "" && !v.Contains(Mac) && i + 1 < text.Count)
                    {
                        int at = i + 1; if (at + 1 < text.Count && Brand(text[at])) at++;      // между подписью и моделью - марка
                        if (Columns(text, i - 1, at + 1)) continue;
                        string low = text[at]; MatchCollection next = Fields.Matches(low); if (next.Count > 0) low = low.Substring(0, next[0].Index); if (low.Contains(Mac)) continue; Match other = Regex.Match(low, @"[^\s:=]+\s*[:=]"); if (other.Success) low = low.Substring(0, other.Index);
                        v = Value(low, seen, out own, out rest); if (v != "" && !Twice(low) && !rest.Split(' ', '\t').Any(w => w.Any(char.IsDigit) && !Unit.IsMatch(w))) Take(best, v, at, 3, false, seen != "" ? seen : own, exact, alike);
                    }
                }
            }
            if (best.Score == 0) best.Brand = seen;
            return best;
        }
        /// <summary>Похоже на столбцы: над подписью Model (up) стоит строка без значения, может быть чужая подпись, а под значением (down) - ещё одно значение без подписи.</summary>
        static bool Columns(List<string> text, int up, int down)
        {
            if (up < 0 || down >= text.Count || Brand(text[up])) return false;
            Match label = Fields.Match(text[down]), other = Regex.Match(text[down], @"[^\s:=]+\s*[:=]"); int at = Math.Min(label.Success ? label.Index : int.MaxValue, other.Success ? other.Index : int.MaxValue);
            if (at < int.MaxValue && !text[down].Substring(0, at).Any(c => char.IsDigit(c) || c == Mac)) return false;      // ниже начинается подпись, а не значение
            string t = Regex.Replace(text[up], @"\([^)]*\)?", " ").Trim(); return Regex.IsMatch(t, "[:=]$") || !t.Contains(Mac) && !t.Any(char.IsDigit);      // "(5 GHz)" - пояснение, а не значение
        }
        /// <summary>В скобках рядом со значением стоит ещё одно: "MT7QAB2H (GS305)". Страна, размер и версия - "(EU)", "(2.8mm)", "(V2.0)" - не в счёт, вся строка в скобках - тоже.</summary>
        static bool Twice(string s)
        {
            s = s.Trim(); if (Regex.IsMatch(s, @"^\([^()]*\)?$")) return false;
            return Regex.Matches(s, @"\(([^)]*)").Cast<Match>().Select(x => x.Groups[1].Value.Trim()).Any(x => x.Any(char.IsDigit) && !Unit.IsMatch(x) && !Regex.IsMatch(x, @"^V(er)?\.?\s?\d[\d.]*$", Any));
        }
        /// <summary>Здесь написана одна только марка: "NETGEAR", но не "NETGEAR-Login" и не "Brother Login ID:".</summary>
        static bool Brand(string s) { s = s.Trim(' ', '\'', '"', '.', ',', '\u00AE', '\u2122'); string b = Base.BrandOf(s); return b != "" && Base.Norm(b) == Base.Norm(s) && !s.Any(c => c == ':' || c == '=' || c == Mac); }
        /// <summary>Слово стоит сразу за маркой или видом устройства: "Switch GS305", "ASUS RT-AX86U", или строкой ниже одной марки.</summary>
        static bool Beside(List<string> text, int i, string left, string seen)
        {
            left = left.Trim(); if (left == "") { if (i == 0) return false; return seen != "" && Brand(text[i - 1]); }
            string w = Regex.Match(left, @"\S+$").Value; return Brand(w) || Regex.IsMatch(w, @"^(switch|router|camera|printer|hub|gateway|repeater|extender|modem|adapter|recorder|nvr|dvr|роутер|маршрутизатор|коммутатор|камера|принтер)$", Any);
        }
        /// <summary>Неизвестное слово без подписи "Model": берём, только если оно записано заглавными, а на снимке есть марка или само слово длинное.</summary>
        static bool Sure(string s, string brand) { return !s.Any(char.IsLower) && s.Count(char.IsUpper) >= 2 && !Serial.IsMatch(s) && (brand != "" || Base.Norm(s).Length >= 7); }
        static void Take(PhotoFound best, string v, int line, int score, bool near, string seen, Func<string, string[]> exact, Func<string, string[]> alike)
        {
            string[] k = exact(v); var f = new PhotoFound { Model = v, Line = line, Near = near, Score = k != null ? 3 : score, Brand = k != null && seen == "" ? k[0] : seen };
            if (k != null) f.Model = k[1]; else if ((k = alike(v)) != null) { f.Read = v; f.Model = k[1]; f.Score = Math.Max(f.Score, 2); if (seen == "") f.Brand = k[0]; }
            if (best.Score == 0 || f.Near && !best.Near || f.Near == best.Near && f.Score > best.Score) { best.Near = f.Near; best.Brand = f.Brand; best.Model = f.Model; best.Read = f.Read; best.Score = f.Score; best.Line = f.Line; }
        }
    }
}
