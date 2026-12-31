// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Общая база по запросу (1.42, решение Тима 29.12.2026). Сканер спрашивает сервер об устройствах, модель которых не нашёл в своих встроенных списках,
// и только если человек подключил общую базу. В вопросе первые 6 знаков MAC, открытые порты и службы из нашего списка - больше ничего.
// Сервер сам сравнивает признаки и отвечает видом, маркой и моделью. Каждую карточку заранее подписал наш ПК (дерево хешей под одной подписью): сервер не может её выдумать.
// Ответы хранятся рядом с настройками и работают без интернета. Повторный вопрос - только когда база на сервере сменилась.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    public static class Answers
    {
        internal class Card
        {
            public string What = "", Brand = "", Model = "", Role = "", Part = "", Salt = "", Proof = ""; public Root Root;
            public string[] Row(string oui) { return new[] { What, Brand, Model, oui, "", "" }; }      // портов и служб записи сканер не знает
        }
        internal class Root { public long Serial; public string Date = "", Count = "", Hash = "", Sig = ""; }
        /// <summary>Ответ на один вопрос. Key - сам вопрос: начало MAC, порты, службы. Paid - квитанция сервера: повтор того же вопроса не тратит запас.</summary>
        internal class Note
        {
            public string Oui = "", Ports = "", Can = "", Paid = "", PaidMore = ""; public DateTime At; public long Base; public bool Weak, Many; public Card Main; public HashSet<string> Of = new HashSet<string>(); public List<Card> More;      // More: null - вариантов ещё не спрашивали. Of - MAC устройств, о которых этот вопрос: только в памяти, не уходит и не сохраняется
            public string Key { get { return Oui + "|" + Ports + "|" + Can; } }
            public bool Sure { get { return Main != null && !Weak && Main.Role == "device"; } }
        }
        /// <summary>Что и когда уходит. Здесь должно быть написано ровно то, что отправляют Answers.cs и Share.cs, и то, что хранит сервер (ask.php, share.php).</summary>
        internal const string AskText = "Подключить общую базу KDG?\n\nСканер узнаёт устройства по своим встроенным спискам. В общей базе есть и модели, которые назвали KDG и пользователи сканера. Участники пользуются обновлённой базой каждый день."
            + "\n\nВопросы. Об устройствах, модель которых не нашлась во встроенных списках, сканер спросит сервер KDG. Для этого он отправит первые 6 знаков MAC-адреса каждого такого устройства, порты (открытые, объявленные самим устройством или известные по его службам) и службы и получит в ответ модель. С повтором того же вопроса уходит квитанция сервера, по ней он не считает вопрос новым. Если сервер попросит подтвердить участие, сканер отправит талон, полученный за ваш ответ."
            + "\n\nОтветы. Ваши \"да\" и \"нет\" о моделях уходят сразу: вид, производитель и модель устройства, первые 6 знаков его MAC-адреса, версия программы. О новой модели уходит то же самое, порты, службы и способ, которым устройство назвало модель, но сначала мы всё это покажем. KDG использует ответы только для KDG Gold Scanner: в открытые файлы новые ответы не попадают, другим программам и базам мы их не передаём."
            + "\n\nНе отправляются: полный MAC-адрес, адреса и имена устройств, ваши названия и заметки."
            + "\n\nСервер, как любой сайт, видит ваш адрес в интернете, и хостинг ведёт технический журнал запросов. Сами вопросы сервер не сохраняет. Чтобы ограничить их число, он хранит отпечаток вашего адреса (хеш с ключом) и счётчики, не дольше 30 дней после последнего вопроса. Ответ хранится у KDG один год: с датой, версией программы и отметкой, что из этой сети о модели уже отвечали. Модель, попавшая в базу, может остаться в ней и дольше.";
        internal const string WasText = "Вы уже участвуете ответами. Если выбрать \"Не сейчас\", всё останется как было: ответы уходят, вопросов нет.";
        internal const string RestText = "На сегодня вопросы к общей базе KDG закончились. Об остальных устройствах сканер спросит в следующие дни.", MembersText = "Общая база KDG отвечает участникам. Ответьте \"Да\" или \"Нет\" о модели или назовите модель устройства, и она ответит вам.";
        public enum Got { Ok, Nothing, Later, Members, Failed }
        const int MaxAsk = 50, MaxBytes = 1024 * 1024, MaxNotes = 3000, KeepDays = 180, MaxRoots = 400, MaxPorts = 30, MaxCan = 20;      // MaxPorts и MaxCan - как в ask.php: о большем сервер не отвечает
        static readonly object gate = new object();
        static Dictionary<string, Note> notes; static long top;      // top - наибольший номер базы, по которому сервер уже отвечал: старее не берём
        static DateTime until = DateTime.MinValue, tried = DateTime.MinValue;      // until - запас вопросов на сегодня кончился; tried - последняя неудача
        /// <summary>Сколько устройств сервер оставил на следующие дни.</summary>
        public static int Rest { get { lock (gate) { Load(); return DateTime.UtcNow < until ? Math.Max(1, rest) : 0; } } }
        static int rest; static readonly HashSet<string> spent = new HashSet<string>();      // spent - квитанции, которые сервер не признал: из файла и от другой копии их не берём
        /// <summary>Сервер отвечает только участникам, а мы пока не ответили ни разу.</summary>
        public static bool MembersOnly { get; private set; }
#if KDG_TESTS
        internal static Func<Device, Note> ForTests;      // только в сборке тестов: ответ о таком устройстве
        internal static Func<string, string, KeyValuePair<int, byte[]>> SendForTests;      // только в сборке тестов: "сервер" - вопрос и талон, код и тело
        internal static void ResetForTests() { lock (gate) { notes = null; top = 0; until = tried = DateTime.MinValue; rest = 0; spent.Clear(); MembersOnly = false; } Library.Forget(); }
        internal static void AgeForTests(TimeSpan by) { lock (gate) { Load(); foreach (Note n in notes.Values) n.At -= by; if (until != DateTime.MinValue) until -= by; tried -= tried == DateTime.MinValue ? TimeSpan.Zero : by; } }
#endif

        // ---------- вопрос ----------
        /// <summary>Вопрос об устройстве. null - спрашивать не о чем: чужая сеть, случайный MAC или признаков так мало, что по ним модель не узнать.</summary>
        internal static Note About(Device d)
        {
            byte[] mac = d == null || !d.CanShare ? null : Net.ParseMac(d.Mac); if (mac == null || Kind.IsRandom(d.Mac) || Kind.IsVirtual(d.Mac)) return null;
            int[] ports = d.Ports.Concat(d.TvPorts).Where(p => p > 0 && p < 65536).Distinct().OrderBy(p => p).ToArray();
            string[] can = d.Services.Where(People.Word).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();      // служба не из нашего списка могла быть чьим-то именем: её не называем
            if (can.Length == 0 && ports.Length < 2 || ports.Length > MaxPorts || can.Length > MaxCan) return null;
            return new Note { Oui = BitConverter.ToString(mac, 0, 3).Replace("-", ""), Ports = string.Join(",", ports.Select(p => p.ToString(CultureInfo.InvariantCulture)).ToArray()), Can = string.Join(",", can) };
        }
        /// <summary>Что сервер ответил о таком устройстве; null - ещё не спрашивали. Ответ годится только точно на тот же вопрос: с другими признаками он мог быть иным.</summary>
        internal static Note Get(Device d)
        {
#if KDG_TESTS
            if (ForTests != null) return ForTests(d);
#endif
            Note q = About(d), n; if (q == null) return null; lock (gate) { Load(); return notes.TryGetValue(q.Key, out n) ? n : null; }
        }
        internal static List<Card> Cards() { lock (gate) { Load(); return notes.Values.SelectMany(n => new[] { n.Main }.Concat(n.More ?? new List<Card>())).Where(c => c != null).ToList(); } }

        static bool Within(DateTime t, double hours) { TimeSpan a = DateTime.UtcNow - t; return a >= TimeSpan.Zero && a < TimeSpan.FromHours(hours); }
        /// <summary>Последняя попытка спросить не удалась.</summary>
        public static bool Trouble { get { lock (gate) return !MembersOnly && Within(tried, 1); } }
        /// <summary>Модель не определена никак: не назвали ни человек, ни само устройство, или она под вопросом. "Другое" без марки и модели - не ответ. 31.12.2026 (Тим): "11 неопознанных из 16", хотя названы были все.</summary>
        internal static bool Unknown(Device d)
        {
            if (d.Told || Kind.IsSelf(d)) return false; int sure; Known k = Base.Find(d, out sure); if (sure > 0 && k != null && k.Model != "") return false;      // человек уже ответил о таком же
            return Kind.SelfModel(d) == null || Kind.Soft(d) || Kind.Strange(d) || d.Doubt;
        }
        /// <summary>Есть смысл спросить: модель не определена, признаков достаточно, и встроенные списки её уверенно не назвали. Одно условие на строку с предложением, запрос и ответ о нём.</summary>
        internal static bool Worth(Device d) { if (About(d) == null || !Unknown(d)) return false; Hit h = Library.Find(d); return h == null || h.Source == People.Source || h.Weak || h.Model == ""; }
        /// <summary>О каких устройствах пора спросить. Одинаковые - один вопрос. force - человек попросил сам: недавняя неудача не мешает. Звать из потока окна.</summary>
        internal static List<Note> Due(IEnumerable<Device> all, bool force = false)
        {
            var l = new List<Note>(); long now = People.Now; if (People.Off || now == 0) return l;
            var seen = new HashSet<string>(); bool wait; lock (gate) { Load(); if (!force && Within(tried, 1)) return l; wait = DateTime.UtcNow < until && until < DateTime.UtcNow.AddDays(2); }
            foreach (Device d in all.Where(x => x.Online))
            {
                Note q = About(d), n; if (q == null || !Worth(d)) continue;      // модель известна
                if (seen.Contains(q.Key)) { n = l.FirstOrDefault(x => x.Key == q.Key); if (n != null) n.Of.Add(d.Mac); continue; }
                q.Of.Add(d.Mac); seen.Add(q.Key); lock (gate) notes.TryGetValue(q.Key, out n);
                if (n != null) { if (n.Base == now || Within(n.At, n.Sure ? 7 * 24 : 20)) continue; q.Paid = n.Paid; }      // база не менялась - ответ был бы тот же
                if (wait && q.Paid == "") continue;      // запас на сегодня кончился; повторы его не тратят
                l.Add(q);
            }
            return l.OrderBy(q => q.Paid == "" ? 0 : 1).ThenByDescending(q => q.Can == "" ? 0 : 1).Take(MaxAsk).ToList();
        }
        /// <summary>Человек открыл "Нет, это другое", а вариантов ещё не спрашивали. null - спрашивать нечего.</summary>
        internal static Note Wants(Device d)
        {
            Note n = People.Off || People.Now == 0 ? null : Get(d); if (n == null || n.More != null || n.Main == null && !n.Many) return null;
            lock (gate) if (Within(tried, 0.05) || n.PaidMore == "" && DateTime.UtcNow < until && until < DateTime.UtcNow.AddDays(2)) return null; return n;
        }
        internal static string Body(List<Note> ask, bool more)
        {
            return new XElement("ask", new XAttribute("version", 2), ask.Select(q => { var e = new XElement("d", new XAttribute("oui", q.Oui), new XAttribute("ports", q.Ports), new XAttribute("can", q.Can));
                string paid = more ? q.PaidMore : q.Paid; if (more) e.SetAttributeValue("more", "1"); if (paid != "") e.SetAttributeValue("paid", paid); return e; })).ToString(SaveOptions.DisableFormatting);
        }

        // ---------- сервер ----------
        /// <summary>Спросить сервер и запомнить ответы. more - варианты к одному устройству. Звать не из потока окна.</summary>
        internal static Got Ask(List<Note> ask, bool more)
        {
            if (ask.Count == 0) return Got.Nothing; string at = People.At, url = new Uri(new Uri(at), "ask.php").AbsoluteUri, pass = "", body = Body(ask, more); long now = People.Now;
            for (int turn = 0; ; turn++)
            {
                int code; string mark; byte[] b = Send(at, url, body, pass, out code, out mark);
                if (code == 403 && mark == "members")
                {
                    if (turn == 0 && People.HasPass) { pass = People.Pass; continue; }      // талон участника показываем, только когда сервер его просит
                    lock (gate) { MembersOnly = true; tried = DateTime.UtcNow; } return Got.Members;
                }
                if (code == 429)
                {
                    lock (gate)
                    {
                        until = DateTime.UtcNow.Date.AddDays(1); rest = ask.Count;
                        foreach (Note q in ask) { string paid = more ? q.PaidMore : q.Paid; if (paid != "") spent.Add(paid); Note n; if (notes != null && notes.TryGetValue(q.Key, out n) && (more ? n.PaidMore : n.Paid) != "") notes[q.Key] = Copy(n, n.More, more ? "" : n.PaidMore, more ? n.Paid : ""); }      // квитанцию сервер не признал: до завтра этот вопрос - как новый
                    }
                    Save(); return Got.Later;
                }
                if (code == 0 && b == null) return Got.Nothing;      // согласие отозвали
                bool left = false; if (code != 200 || mark != "answers" || b == null || !Take(b, ask, more, now, out left)) { lock (gate) tried = DateTime.UtcNow; return Got.Failed; }
                lock (gate) { MembersOnly = false; tried = DateTime.MinValue; } Library.Forget(); return left ? Got.Later : Got.Ok;
            }
        }
        /// <summary>Сколько устройств за вопросами: у одного MAC с двумя адресами порты бывают разные, и вопросов тогда два.</summary>
        internal static int Devices(List<Note> ask) { return ask.SelectMany(q => q.Of).Distinct().Count(); }
        /// <summary>Строка внизу после ответа сервера. found - модель назвали хотя бы одному из спрошенных. Своя догадка о виде ("компьютер") модель под вопросом в столбец не пускает
        /// (Library.Better), поэтому считаем сами ответы, а не то, что видно в столбце: 30.12.2026 на 1.42.0 строка говорила "ничего нового", хотя модель пришла.</summary>
        internal static string Said(IEnumerable<Device> all, List<Note> ask, Got got, out bool found)
        {
            var of = new HashSet<string>(ask.SelectMany(q => q.Of)); int seen = 0, hint = 0; var done = new HashSet<string>();
            foreach (Device d in all.Where(x => x.Online && !x.Told && of.Contains(x.Mac)))
            {
                Note q = About(d); if (q == null || !ask.Any(a => a.Key == q.Key)) continue; Hit h = Library.Find(d);
                if (h == null || h.Row == null || h.From == Near.From || !done.Add(d.Mac)) continue; string shown = Kind.What(d); if (h.Text == shown || shown.EndsWith(" " + Base.Text("", h.Brand, h.Model))) seen++; else hint++;
            }
            found = seen + hint > 0;
            return hint > 0 ? Lang.F("Общая база KDG подсказала модели: {0}. Те, что под вопросом, видны, если навести мышь на строку устройства.", seen + hint)
                : seen > 0 ? Lang.F("Общая база KDG подсказала {0} {0|модель|модели|моделей}.", seen)
                : got == Got.Members ? Lang.T(MembersText) : got == Got.Failed ? Lang.T("Общая база KDG не ответила, сканер попробует ещё раз.") : got == Got.Later ? Lang.T(RestText) : Lang.T("Общая база KDG ничего нового об этих устройствах не подсказала.");
        }
        /// <summary>code 0 и null - не отправляли: согласия нет. -1 - связи нет.</summary>
        static byte[] Send(string at, string url, string body, string pass, out int code, out string mark)
        {
            code = -1; mark = "";
#if KDG_TESTS
            if (SendForTests != null) { var r = SendForTests(body, pass); code = r.Key; mark = code == 200 ? "answers" : code == 403 ? "members" : ""; return r.Value; }
#endif
            if (!Share.Allowed(url)) return null;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var q = (HttpWebRequest)WebRequest.Create(url); q.Proxy = WebRequest.GetSystemWebProxy();
                q.Method = "POST"; q.ContentType = "application/xml; charset=utf-8"; q.UserAgent = "KDG"; q.Timeout = q.ReadWriteTimeout = 20000; q.AllowAutoRedirect = false; if (pass != "") q.Headers["X-KDG-Pass"] = pass;
                byte[] b = Encoding.UTF8.GetBytes(body); q.ContentLength = b.Length;
                if (People.Off || at != People.At || !Settings.Asks(at)) { code = 0; q.Abort(); return null; }      // согласие - по файлу, в последний момент и именно для этого получателя: отказаться или сменить его могли в другом окне программы
                using (Stream s = q.GetRequestStream()) s.Write(b, 0, b.Length);
                using (var a = (HttpWebResponse)q.GetResponse())
                using (Stream s = a.GetResponseStream())
                using (var m = new MemoryStream())
                {
                    code = (int)a.StatusCode; mark = a.Headers["X-KDG"] ?? ""; var buf = new byte[16384]; int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > MaxBytes) return null; }
                    return m.ToArray();
                }
            }
            catch (WebException ex)
            {
                var a = ex.Response as HttpWebResponse; if (a == null) return null; using (a) { code = (int)a.StatusCode; mark = a.Headers["X-KDG"] ?? ""; } return null;
            }
            catch (IOException) { code = -1; return null; }
        }

        static string A(XElement e, string n, int max) { string v = (string)e.Attribute(n) ?? ""; return v.Length > max || v.Any(char.IsControl) ? null : v; }
        static XElement Parse(byte[] b)
        {
            try { using (var r = XmlReader.Create(new MemoryStream(b), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8 * MaxBytes })) return XElement.Load(r); }
            catch (XmlException) { return null; }
        }
        static bool Hex(string s, int n) { return s != null && s.Length == n && s.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f'); }
        static byte[] Bytes(string hex) { var b = new byte[hex.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16); return b; }
        /// <summary>Подписанный корень базы; null - подпись не наша.</summary>
        static Root RootOf(XElement x)
        {
            var r = new Root { Date = A(x, "date", 10), Count = A(x, "count", 9), Hash = A(x, "root", 64), Sig = A(x, "sig", 600) };
            if (r.Date == null || r.Count == null || r.Sig == null || !Hex(r.Hash, 64) || !long.TryParse(A(x, "serial", 18) ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out r.Serial)) return null;
            return People.Signed(Encoding.ASCII.GetBytes("kdg-ask|1|" + r.Serial.ToString(CultureInfo.InvariantCulture) + "|" + r.Date + "|" + r.Count + "|" + r.Hash), r.Sig) ? r : null;
        }
        /// <summary>Карточка модели; null - не наша, испорчена или не для этого начала MAC.</summary>
        static Card CardOf(XElement e, string oui, Root root)
        {
            var c = new Card { What = A(e, "what", 40), Brand = A(e, "brand", 40), Model = A(e, "model", 60), Role = A(e, "role", 6), Salt = A(e, "salt", 32), Proof = A(e, "proof", 40 * 66), Part = A(e, "part", 3) ?? "", Root = root }; int p;
            if (c.What == null || !Base.Kinds.Contains(c.What) || string.IsNullOrEmpty(c.Brand) || string.IsNullOrEmpty(c.Model) || c.Role != "device" && c.Role != "ask" && c.Role != "alt" || !Hex(c.Salt, 32) || c.Proof == null) return null;
            if (c.Part != "<" && c.Part != ">" && !(int.TryParse(c.Part, NumberStyles.None, CultureInfo.InvariantCulture, out p) && p >= 10 && p <= 100)) c.Part = "";
            using (var h = SHA256.Create())
            {
                Func<byte, byte[], byte[], byte[]> sum = (z, a, b) => h.ComputeHash(new[] { z }.Concat(a).Concat(b).ToArray());
                byte[] x = sum(0, Bytes(c.Salt), Encoding.UTF8.GetBytes(string.Join("\n", new[] { oui, c.What, c.Brand, c.Model, c.Role })));
                foreach (string s in c.Proof.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (s.Length != 65 || s[0] != 'L' && s[0] != 'R' || !Hex(s.Substring(1), 64)) return null;
                    byte[] y = Bytes(s.Substring(1)); x = s[0] == 'L' ? sum(1, y, x) : sum(1, x, y);
                }
                return x.SequenceEqual(Bytes(root.Hash)) ? c : null;
            }
        }
        /// <summary>Разобрать ответ и запомнить. false - ответ не наш, испорчен или по базе старее той, что уже отвечала: тогда не берём ничего.</summary>
        static bool Take(byte[] b, List<Note> ask, bool more, long now, out bool left)
        {
            left = false;
            XElement x = Parse(b); if (x == null || x.Name != "answers") return false; Root root = RootOf(x); if (root == null) return false;
            lock (gate) { Load(); if (root.Serial < top) return false; }
            var got = new Dictionary<int, Note>(); int later; if (!int.TryParse((string)x.Attribute("rest") ?? "0", NumberStyles.None, CultureInfo.InvariantCulture, out later)) later = 0;
            foreach (XElement e in x.Elements("a"))
            {
                int i; if (!int.TryParse((string)e.Attribute("n") ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out i) || i >= ask.Count || got.ContainsKey(i)) return false;
                Note q = ask[i]; List<Card> l = e.Elements("c").Take(4).Select(c => CardOf(c, q.Oui, root)).ToList(); if (l.Contains(null) || l.Count > (more ? 3 : 1)) return false;
                string paid = A(e, "paid", 32); if (!Hex(paid, 32)) paid = "";
                got[i] = more ? new Note { More = l, PaidMore = paid } : new Note { Oui = q.Oui, Ports = q.Ports, Can = q.Can, Paid = paid, At = DateTime.UtcNow, Base = Math.Min(now, root.Serial), Weak = (string)e.Attribute("weak") == "1", Many = (string)e.Attribute("many") == "1", Main = l.FirstOrDefault() };
            }
            lock (gate)
            {
                foreach (var z in got)
                {
                    Note n; bool had = notes.TryGetValue(ask[z.Key].Key, out n);
                    if (!more) notes[z.Value.Key] = had ? Copy(z.Value, null, n.PaidMore, z.Value.Paid) : z.Value;      // квитанция за варианты годится и после смены базы
                    else if (had) notes[n.Key] = Copy(n, z.Value.More, z.Value.PaidMore, n.Paid);
                }
                if (root.Serial > top) top = root.Serial; if (later > 0) { left = true; rest = Math.Min(later, ask.Count); until = DateTime.UtcNow.Date.AddDays(1); } else if (!more && DateTime.UtcNow >= until) until = DateTime.MinValue;
            }
            Save(); return true;
        }
        static Note Copy(Note n, List<Card> more, string paidMore, string paid) { return new Note { Oui = n.Oui, Ports = n.Ports, Can = n.Can, Paid = paid, At = n.At, Base = n.Base, Weak = n.Weak, Many = n.Many, Main = n.Main, More = more, PaidMore = paidMore }; }

        // ---------- свой файл ----------
        static string FileName { get { return Path.Combine(Place.Dir, "answers.xml"); } }
        static Dictionary<string, Note> Read(out long serial, out DateTime later)
        {
            var l = new Dictionary<string, Note>(); serial = 0; later = DateTime.MinValue;
            try
            {
                var f = new FileInfo(FileName); if (!f.Exists || f.Length > 8 * MaxBytes) return l; XElement x = Parse(File.ReadAllBytes(FileName)); if (x == null || x.Name != "answers") return l;
                long t; if (long.TryParse((string)x.Attribute("until") ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out t) && t < DateTime.UtcNow.AddDays(2).Ticks) later = new DateTime(t, DateTimeKind.Utc);
                var roots = x.Elements("root").Take(MaxRoots).Select(RootOf).ToList(); foreach (Root r in roots) if (r != null && r.Serial > serial) serial = r.Serial;
                foreach (XElement e in x.Elements("q").Take(MaxNotes))
                {
                    var n = new Note { Oui = A(e, "oui", 6) ?? "", Ports = A(e, "ports", 4000) ?? "", Can = A(e, "can", 4000) ?? "", Paid = A(e, "paid", 32) ?? "", PaidMore = A(e, "paidmore", 32) ?? "", Weak = (string)e.Attribute("weak") == "1", Many = (string)e.Attribute("many") == "1" };
                    if (!long.TryParse((string)e.Attribute("at") ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out t) || t > DateTime.UtcNow.AddDays(1).Ticks || t < DateTime.UtcNow.AddDays(-KeepDays).Ticks || !long.TryParse((string)e.Attribute("base") ?? "", out n.Base)) continue;
                    n.At = new DateTime(t, DateTimeKind.Utc); if ((string)e.Attribute("more") == "1") n.More = new List<Card>(); bool ok = true;
                    foreach (XElement c in e.Elements("c").Take(4))
                    {
                        int r; Root root = int.TryParse((string)c.Attribute("r") ?? "", out r) && r >= 0 && r < roots.Count ? roots[r] : null; Card k = root == null ? null : CardOf(c, n.Oui, root); if (k == null) { ok = false; break; }      // файл правили - этому ответу не верим
                        if ((string)c.Attribute("main") == "1") n.Main = k; else if (n.More != null) n.More.Add(k);
                    }
                    if (ok) l[n.Key] = n;
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return l;
        }
        static void Load() { if (notes == null) { notes = Read(out top, out until); if (DateTime.UtcNow >= until) until = DateTime.MinValue; } }      // звать под gate
        /// <summary>Записать ответы вместе с ответами другой копии программы. Звать НЕ под gate: файла можем ждать до трёх секунд, окно в это время ждать не должно.</summary>
        static void Save()
        {
            string tmp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (FileStream only = People.Hold())
                try
                {
                    if (only == null) return;      // папка закрыта: помним до закрытия программы
                    long s; DateTime u, till; List<Note> l; var disk = Read(out s, out u);
                    lock (gate)
                    {
                        if (notes == null) return;
                        foreach (Note n in disk.Values)
                        {
                            Note m; if (!notes.TryGetValue(n.Key, out m)) { notes[n.Key] = n; continue; }
                            Note a = m.At < n.At ? n : m, b = m.At < n.At ? m : n;      // a новее; варианты и квитанцию за них берём у того, у кого они есть
                            notes[n.Key] = Copy(a, a.More ?? (a.Base == b.Base ? b.More : null), a.PaidMore != "" ? a.PaidMore : spent.Contains(b.PaidMore) ? "" : b.PaidMore, spent.Contains(a.Paid) ? "" : a.Paid);
                        }
                        if (s > top) top = s; if (u > until) until = u; till = until; l = notes.Values.OrderByDescending(n => n.At).Take(MaxNotes).ToList();
                    }
                    string text; while ((text = Text(l, till)) == null) l = l.Take(l.Count * 3 / 4).ToList();      // не больше, чем сами потом прочитаем: лишними считаем самые старые
                    File.WriteAllText(tmp, text, new UTF8Encoding(false)); Place.Swap(tmp, FileName);
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        /// <summary>Файл ответов; null - вышел больше, чем примет Read.</summary>
        static string Text(List<Note> l, DateTime till)
        {
            var roots = new List<Root>(); var x = new XElement("answers", new XAttribute("until", till.Ticks)); var body = new List<XElement>();
            Func<Card, bool, XElement> card = (c, main) =>
            {
                int r = roots.FindIndex(z => z.Hash == c.Root.Hash && z.Sig == c.Root.Sig); if (r < 0) { r = roots.Count; roots.Add(c.Root); }
                var e = new XElement("c", new XAttribute("what", c.What), new XAttribute("brand", c.Brand), new XAttribute("model", c.Model), new XAttribute("role", c.Role), new XAttribute("part", c.Part), new XAttribute("salt", c.Salt), new XAttribute("proof", c.Proof), new XAttribute("r", r)); if (main) e.SetAttributeValue("main", "1"); return e;
            };
            foreach (Note n in l)
            {
                var e = new XElement("q", new XAttribute("oui", n.Oui), new XAttribute("ports", n.Ports), new XAttribute("can", n.Can), new XAttribute("at", n.At.Ticks), new XAttribute("base", n.Base), new XAttribute("paid", n.Paid), new XAttribute("paidmore", n.PaidMore));
                if (n.Weak) e.SetAttributeValue("weak", "1"); if (n.Many) e.SetAttributeValue("many", "1"); if (n.More != null) e.SetAttributeValue("more", "1");
                if (n.Main != null) e.Add(card(n.Main, true)); if (n.More != null) foreach (Card c in n.More) e.Add(card(c, false)); body.Add(e);
            }
            if (roots.Count > MaxRoots) return null;
            foreach (Root r in roots) x.Add(new XElement("root", new XAttribute("serial", r.Serial), new XAttribute("date", r.Date), new XAttribute("count", r.Count), new XAttribute("root", r.Hash), new XAttribute("sig", r.Sig)));
            x.Add(body); string text = x.ToString(SaveOptions.DisableFormatting); return Encoding.UTF8.GetByteCount(text) > 7 * MaxBytes ? null : text;
        }
    }
}
