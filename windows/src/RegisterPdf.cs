// SPDX-License-Identifier: Apache-2.0
// Опись сети на бумаге: перечень, карточки устройств и лист с подписями. A4, рисует тот же код, что и отчёт PDF.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace KdgNetScanner
{
    internal sealed partial class ReportPdf
    {
        const string Ink = "0.07 0.13 0.19", Head = "0.07 0.19 0.29", Blue = "0.09 0.27 0.39", Grey = "0.29 0.38 0.44", Red = "0.64 0.13 0.13", Amber = "0.54 0.35 0", Green = "0.11 0.42 0.23",
            Pale = "0.93 0.96 0.98", Thin = "0.79 0.84 0.87", Frame = "0.62 0.71 0.76", White = "1 1 1";
        const int Edge = 45, Area = 595 - 2 * Edge, Top = 48, Bottom = 842 - 62;
        readonly List<string> sheets = new List<string>();
        int at;      // сколько уже занято на листе, от верхнего края

        internal static void Save(Register r, string path) { var pdf = new ReportPdf(); pdf.Layout(r); pdf.Write(path); }

        /// <summary>Строка целиком справа налево: слова идут справа, а числа, адреса и латинские имена внутри остаются слева направо.</summary>
        void Turned(List<Glyph> line)
        {
            while (line.Count > 0 && line[line.Count - 1].Text == " ") line.RemoveAt(line.Count - 1);
            Func<Glyph, bool> right = g => g.Text[0] >= 0x590 && g.Text[0] <= 0x5ff, left = g => !right(g) && char.IsLetterOrDigit(g.Text, 0);
            line.Reverse();
            for (int i = 0; i < line.Count; i++)
            {
                if (!left(line[i])) { int k = "()[]{}<>".IndexOf(line[i].Text, StringComparison.Ordinal); if (k >= 0) line[i] = Get("()[]{}<>"[k ^ 1].ToString()); continue; }
                int last = i; for (int j = i; j < line.Count && !right(line[j]); j++) if (left(line[j])) last = j;
                line.Reverse(i, last - i + 1); i = last;
            }
        }

        List<List<Glyph>> Fold(string text, int w, int size) { var l = Wrapped(text, w, size); if (Lang.Rtl) foreach (var line in l) while (line.Count > 1 && line[line.Count - 1].Text == " ") line.RemoveAt(line.Count - 1); return l; }      // пробел на месте переноса сдвигал строку от правого края
        List<List<Glyph>> Wrapped(string text, int w, int size) { return Wrap(text, w, size, Lang.Rtl && (text ?? "").Any(c => c >= 0x590 && c <= 0x5FF) ? Turned : (Action<List<Glyph>>)null); }      // строка без единой буквы иврита остаётся слева направо
        static int Wide(List<Glyph> line, int size) { return (int)Math.Ceiling(line.Sum(g => g.Width) * size / (double)Em); }
        static int Tall(int size) { return size * 4 / 3 + 1; }
        int High(string text, int w, int size) { return Fold(text, w, size).Count * Tall(size); }
        static string Cut(string s, int most) { return s.Length <= most ? s : s.Substring(0, most - (char.IsHighSurrogate(s[most - 1]) ? 1 : 0)) + "..."; }

        void Fill(int x, int y0, int w, int h, string color) { page.Append(color + " rg " + (Lang.Rtl ? width - x - w : x) + " " + (height - y0 - h) + " " + w + " " + h + " re f\n"); }
        void Rule(int x, int y0, int w, int h, string color) { page.Append(color + " RG 0.7 w " + (Lang.Rtl ? width - x - w : x) + " " + (height - y0 - h) + " " + w + " " + h + " re S\n"); }

        /// <summary>Текст с переносом. y0 - верх первой строки. Возвращает занятую высоту. На иврите весь лист зеркальный.</summary>
        int Put(int x, int y0, int w, int size, string text, string color, bool far = false, int lead = 0, string first = "")
        {
            var lines = Fold(text, w, size); bool end = far != Lang.Rtl; int from = Lang.Rtl ? width - x - w : x;
            page.Append(color + " rg\n");
            for (int i = 0; i < lines.Count; i++)
            {
                int x0 = end ? from + w - Wide(lines[i], size) : from, y1 = height - y0 - i * Tall(size) - size, n = lines[i].Count, mark = i > 0 ? 0 : Math.Min(lead, n);
                if (mark == 0) { Text(x0, y1, size, lines[i]); continue; }
                var a = lines[i].GetRange(0, Lang.Rtl ? n - mark : mark); var b = lines[i].GetRange(a.Count, n - a.Count);      // первые слова строки другим цветом
                page.Append((Lang.Rtl ? color : first) + " rg\n"); Text(x0, y1, size, a); page.Append((Lang.Rtl ? first : color) + " rg\n"); Text(x0 + Wide(a, size), y1, size, b); page.Append(color + " rg\n");
            }
            return lines.Count * Tall(size);
        }

        void Next() { sheets.Add(page.ToString()); page.Clear(); at = Top; }
        bool Need(int h) { if (at + h <= Bottom || at == Top) return false; Next(); return true; }

        /// <summary>Двоеточие так, как его ставят в этом языке. Знак вопроса из заголовка подсказок перед ним не нужен.</summary>
        static string Colon { get { string c = Lang.Code; return c == "fr" ? " : " : c == "hy" ? "\u055D " : c == "zh" || c == "tw" ? "\uFF1A" : ": "; } }
        internal static string Called(Register.Entry e) { return e.Seen.Name != "" ? e.Seen.Name : e.Seen.Plain != "" ? e.Seen.Plain : e.What != "" ? e.What : Lang.T("Без названия"); }
        static string Given(string s, string none = "Не указано") { return s == "" ? Lang.T(none) : Cut(s, 512); }      // столько же, сколько можно вписать в окне: бумага не короче введённого
        static string Said(Permission p) { return Lang.T(p == Permission.Yes ? "Да" : p == Permission.No ? "Нет" : "Не решено"); }

        static string Brief(Register.Entry e)
        {
            int bad = e.Notes.Count(n => n.Important), more = e.Notes.Count - bad; var l = new List<string>();
            if (bad > 0) l.Add(Lang.F("Требует внимания: {0}", bad)); if (more > 0) l.Add(Lang.F("Для сведения: {0}", more));
            if (e.Checked == Register.Probe.None) l.Add(Lang.T("Не проверено")); else if (e.Checked == Register.Probe.Partly) l.Add(Lang.T("Проверено частично")); else if (l.Count == 0) l.Add(Lang.T("Замечаний нет"));
            return string.Join("\n", l.ToArray());
        }

        /// <summary>Что писать о проверке под карточкой. "Замечаний нет" - только если службы действительно спрашивали.</summary>
        internal static string State(Register.Entry e)
        {
            if (!e.Online) return Lang.T("Не проверено: при сканировании устройство не ответило.") + (e.LastSeen == DateTime.MinValue ? "" : " " + Lang.F("Последний ответ - {0}.", Dates.Full(e.LastSeen)));
            if (e.Checked == Register.Probe.None) return Lang.T("Службы этого устройства не проверялись.");
            string when = Dates.Full(e.CheckedAt); bool full = e.Checked == Register.Probe.Full;
            if (e.Notes.Count == 0) return Lang.F(full ? "Проверено {0}. Замечаний нет." : "Проверено частично, {0}. В проверенном замечаний нет.", when);
            return full ? "" : Lang.F("Проверено частично, {0}.", when);
        }

        void Caption(string s, bool big) { int size = big ? 24 : 16; at += Put(Edge, at, Area, size, s, Head) + (big ? 0 : 8); }
        void Section(string s, int with) { if (!Need(with + 34)) at += 14; at += Put(Edge, at, Area, 12, s, Blue) + 4; }
        void Say(string s, int size = 10) { var lines = Fold(s, Area, size).Count; Need(Math.Min(lines, 40) * Tall(size)); at += Put(Edge, at, Area, size, s, Ink) + 4; }

        internal void Layout(Register r)
        {
            width = 595; height = 842; at = Top; string number = r.Number, when = Dates.Full(r.When);
            FirstSheet(r, number, when); Cards(r); Approval(r, number, when); Next();
            for (int i = 0; i < sheets.Count; i++)
            {
                page.Append(sheets[i]); int y0 = 842 - 48; Fill(Edge, y0, Area, 1, Thin);
                Put(Edge, y0 + 7, 340, 8, Lang.F("Опись сети № {0}", number), Grey); Put(Edge + 345, y0 + 7, Area - 345, 8, Lang.F("Лист {0} из {1}", i + 1, sheets.Count), Grey, true);
                Finish();
            }
        }

        void FirstSheet(Register r, string number, string when)
        {
            Caption(Lang.T("Опись сети"), true); at += Put(Edge, at + 2, Area, 10, Lang.F("№ {0}", number), Grey) + 16;
            string net = Cut(r.Card, 100) + ", " + Net.ToText(r.From) + " - " + Net.ToText(r.To) + (r.Scope == "" ? "" : " + " + Cut(r.Scope, 200));
            var facts = new List<string[]> { new[] { "Организация", Given(r.Company) }, new[] { "Сеть", net }, new[] { "Сканирование", when }, new[] { "Программа", App.Title + " " + r.Program } };
            for (int i = 0; i < facts.Count; i += 2)
            {
                int most = 0; for (int c = 0; c < 2; c++) { int x = Edge + c * 262, used = Put(x, at, 240, 8, Lang.T(facts[i + c][0]), Grey); most = Math.Max(most, used + Put(x, at + used, 240, 10, facts[i + c][1], Ink)); }
                at += most + 8;
            }
            at += 4;
            var sums = new[] { new[] { "Устройств", "" + r.Items.Count }, new[] { "Разрешено", "" + r.Count(Permission.Yes) }, new[] { "Не разрешено", "" + r.Count(Permission.No) }, new[] { "Не решено", "" + r.Count(Permission.Undecided) },
                new[] { "Не в сети", "" + r.Items.Count(x => !x.Online) }, new[] { "Требует внимания", "" + r.Items.Sum(x => x.Notes.Count(n => n.Important)) } };
            int cell = Area / sums.Length, tall = sums.Max(s => High(Lang.T(s[0]), cell - 14, 8)) + 44; Fill(Edge, at, Area, tall, Pale);
            for (int i = 0; i < sums.Length; i++) { int x = Edge + 9 + i * cell; Put(x, at + 9, cell - 14, 18, sums[i][1], Head); Put(x, at + 36, cell - 14, 8, Lang.T(sums[i][0]), Grey); }
            at += tall;
            Section(Lang.T("Перечень устройств"), 60);
            int[] wide = { 28, 128, 88, 96, 62, Area - 402 }; string[] heads = { Lang.T("№"), Lang.T("Название"), "IP", Lang.T("Ответственный"), Lang.T("Разрешено"), Lang.T("Замечания") };
            Line(wide, heads, Blue, White);
            for (int i = 0; i < r.Items.Count; i++)
            {
                Register.Entry e = r.Items[i]; string[] cells = { "" + (i + 1), Cut(Called(e), 120), e.Seen.IpText, Given(Cut(e.Responsible, 80), "Не указан"), Said(e.Allowed), Brief(e) };
                if (Need(Rows(wide, cells))) Line(wide, heads, Blue, White);
                Line(wide, cells, i % 2 == 1 ? Pale : White, Ink);
            }
            Section(Lang.T("Что проверялось"), 60);
            int[] ports = r.Items.SelectMany(x => x.Ports).Distinct().OrderBy(p => p).ToArray();
            if (ports.Length == 0) Say(Lang.T("Службы не проверялись.")); else
            {
                Say(Lang.F("Порты: {0}.", string.Join(", ", ports.Select(p => p.ToString()).ToArray())));
                Say(Lang.T("Страницы входа без шифрования и сроки сертификатов HTTPS. У опрошенных управляемых свичей - стандартное слово доступа SNMP."));
                Say(Lang.T("\"Замечаний нет\" значит, что по этому списку ничего не найдено. Остальное не проверялось."));
            }
        }

        int Rows(int[] wide, string[] cells) { return cells.Select((s, i) => Lines(s, wide[i] - 10).Sum(x => x.Count)).Max() * Tall(9) + 9; }
        IEnumerable<List<List<Glyph>>> Lines(string s, int w) { return s.Split('\n').Select(x => Fold(x, w, 9)); }
        void Line(int[] wide, string[] cells, string back, string ink)
        {
            int h = Rows(wide, cells), x = Edge; Fill(Edge, at, Area, h, back); if (back != Blue) Fill(Edge, at + h - 1, Area, 1, Thin);
            for (int i = 0; i < cells.Length; i++) { int y0 = at + 4; foreach (string s in cells[i].Split('\n')) y0 += Put(x + 5, y0, wide[i] - 10, 9, s, ink); x += wide[i]; }
            at += h;
        }

        sealed class Block { public int Tall; public Action<int> Draw; }

        void Cards(Register r)
        {
            Next(); string title = Lang.T("Карточки устройств"); Caption(title, false); int first = at;
            for (int i = 0; i < r.Items.Count; i++)
            {
                List<Block> l = Card(r.Items[i], i + 1); int all = l.Sum(b => b.Tall); bool top = at == first;
                if (!top && at + (all <= Bottom - first ? all : l[0].Tall) > Bottom) { Next(); Caption(title, false); }
                foreach (Block b in l)      // карточка длиннее листа продолжается на следующем
                {
                    if (at + b.Tall > Bottom && at > first) { Next(); Caption(title, false); }
                    b.Draw(at); Rule(Edge, at, Area, b.Tall, Frame); at += b.Tall;
                }
                at += 12;
            }
        }

        List<Block> Card(Register.Entry e, int n)
        {
            const int label = 88, second = 250; var l = new List<Block>(); string name = n + ". " + Cut(Called(e), 120);
            string allowed = Lang.T(e.Allowed == Permission.Undecided ? "Не решено" : e.Allowed == Permission.Yes ? "Разрешено: да" : "Разрешено: нет"); string color = e.Allowed == Permission.Yes ? Green : e.Allowed == Permission.No ? Red : Amber;
            var left = new List<string[]> { new[] { Lang.T("Что это"), e.What == "" ? Lang.T("Не определено") : Cut(e.What, 120) }, new[] { "IP", e.Seen.IpText }, new[] { "MAC", e.Seen.Mac == "" ? Lang.T("Не виден") : e.Seen.Mac } };
            var right = new List<string[]> { new[] { Lang.T("Назначение"), Given(e.Purpose) }, new[] { Lang.T("Ответственный"), Given(Cut(e.Responsible, 160), "Не указан") }, new[] { Lang.T("Место"), Given(Cut(e.Place, 160)) } };
            if (e.Asset != "") right.Add(new[] { Lang.T("Инвентарный номер"), Cut(e.Asset, 160) });
            int top = Math.Max(High(name, Area - 170, 12), High(allowed, 140, 10)) + 10, w1 = second - label - 18, w2 = Area - second - label - 18;
            string[] wide = null; if (High(right[0][1], w2, 10) > 100) { wide = right[0]; right.RemoveAt(0); }      // длинное назначение - своей строкой во всю ширину: в столбце карточка не помещалась на лист
            Func<string[], int, int> row = (p, w) => Math.Max(High(p[0], label - 4, 8), High(p[1], w, 10)) + 2; int body = Math.Max(left.Sum(p => row(p, w1)), right.Sum(p => row(p, w2))) + 8;
            l.Add(new Block { Tall = top + body, Draw = y0 =>
            {
                Fill(Edge, y0, Area, top, Pale); Put(Edge + 9, y0 + 4, Area - 170, 12, name, Head); Put(Edge + Area - 149, y0 + 5, 140, 10, allowed, color, true);
                for (int side = 0; side < 2; side++) { int x = Edge + 9 + side * second, y1 = y0 + top + 5; foreach (var p in side == 0 ? left : right) { int w = side == 0 ? w1 : w2; Put(x, y1 + 2, label - 4, 8, p[0], Grey); Put(x + label, y1, w, 10, p[1], Ink); y1 += row(p, w); } }
            } });
            if (wide != null) l.Add(new Block { Tall = High(wide[1], Area - label - 18, 10) + 9, Draw = y0 => { Put(Edge + 9, y0 + 6, label - 4, 8, wide[0], Grey); Put(Edge + 9 + label, y0 + 4, Area - label - 18, 10, wide[1], Ink); } });
            string state = State(e); if (state != "") l.Add(Remark("", state, ""));
            foreach (Register.Note note in e.Notes.OrderByDescending(x => x.Important))
                l.Add(Remark((Lang.T(note.Important ? "Требует внимания" : "Для сведения") + Colon).TrimEnd(), Cut(note.Problem, 600), Lang.T(Why.Do).Replace("\u055E", "").TrimEnd('?', ' ', '\u00A0') + Colon + Cut(note.Advice, 600), note.Important ? Red : Grey));
            return l;
        }

        Block Remark(string label, string first, string next, string color = Ink)
        {
            if (label != "") first = label + " " + first; int a = High(first, Area - 18, 9), b = next == "" ? 0 : High(next, Area - 18, 9);
            return new Block { Tall = a + b + 9, Draw = y0 => { Put(Edge + 9, y0 + 4, Area - 18, 9, first, Ink, false, new System.Globalization.StringInfo(label).LengthInTextElements, color); if (next != "") Put(Edge + 9, y0 + 4 + a, Area - 18, 9, next, Ink); } };
        }

        void Approval(Register r, string number, string when)
        {
            Next(); Caption(Lang.T("Утверждение описи"), true); at += Put(Edge, at + 2, Area, 10, Lang.F("Опись сети № {0}, сканирование {1}", number, when), Grey) + 14;
            Say(Lang.F("В описи {0} {0|устройство|устройства|устройств}: разрешено {1}, не разрешено {2}, не решено {3}.", r.Items.Count, r.Count(Permission.Yes), r.Count(Permission.No), r.Count(Permission.Undecided)));
            foreach (Permission p in new[] { Permission.No, Permission.Undecided })
            {
                if (r.Count(p) == 0) continue; Section(Lang.T(p == Permission.No ? "Не разрешены, должны быть отключены" : "Решение не принято"), 20);
                for (int i = 0; i < r.Items.Count; i++) { Register.Entry e = r.Items[i]; if (e.Allowed == p) Say(i + 1 + ". " + Cut(Called(e), 200) + ", " + e.Seen.IpText + (e.Seen.Mac == "" ? "" : ", " + e.Seen.Mac)); }
            }
            at += 12; Say(Lang.T("После утверждения эта опись становится эталоном сети. Программа будет показывать устройства, которых в ней нет, и те, что не разрешены."));
            if (r.Approved) Say(Lang.F("Отметка в программе: утвердил {0}, {1}.", r.By, Dates.Day(r.On)));
            const int half = (Area - 40) / 2; Need(200); at += 20;
            for (int side = 0; side < 2; side++)
            {
                int x = Edge + side * (half + 40), y0 = at + Put(x, at, half, 13, Lang.T(side == 0 ? "Составил" : "Утверждаю"), Head) + 36;
                // По-китайски в словаре подпись цифровая (для программ), на бумаге нужна обычная
                foreach (string s in new[] { "ФИО, должность", "Подпись", "Дата" }) { Fill(x, y0, half, 1, Ink); Put(x, y0 + 4, half, 8, s != "Подпись" ? Lang.T(s) : Lang.Code == "zh" ? "\u7B7E\u540D" : Lang.Code == "tw" ? "\u7C3D\u540D" : Lang.T(s), Grey); y0 += 50; }
            }
            at = Bottom;
        }
    }
}
