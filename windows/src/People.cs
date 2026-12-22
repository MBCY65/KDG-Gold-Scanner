// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Общая база устройств: модели, которые назвали люди из разных сетей. Учится сама: "да" и "нет" людей добавляют и убирают записи.
// Два выпуска: обычный - для всех, сканер берёт его сам, когда подошёл срок (он записан в самой базе); ежедневный - для тех, кто согласился помогать. Файл подписан ключом KDG: чужой или испорченный не принимается.
// Это подсказка, как и открытые базы в Library.cs: показывается, только когда своя догадка пустая или слишком общая.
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
    public static class People
    {
        public static readonly string Url = "https://feedback.kdggold.eu/people.xml";      // обычный выпуск, рядом people.sig
        static string Daily { get { return Url.Replace("people.xml", "daily.php?f="); } }      // каждый день, по талону
        public const string Source = "KDG";      // так помечены подсказки из общей базы
        // Открытая половина ключа подписи базы. Закрытая - только на ПК, где собирается база
        const string Key = "<RSAKeyValue><Modulus>w0xEUVACnSq/RTVCn9vvcdtzxSzgkJqa1JmWrl3tpA1gNyUbtJHzXT1uMAL46VVNpq0NMTTwfUowo4cV3YGwLqLgmZdOs7NgCdXUKi9n72suJBDM211FERrA5ImFTaiksJha9AF5D5MtYeY4G4311mUER9LRV4PIC2uyqzmnSxNFgSxAHgpzkDFKmf7OjEe1E4TYR9E3LUckTM5FFNGnsNOGnZG6Q3xBQXD7Im83BZ29Hak1o+dFB2AGuMdJLZdcT2a9Sssj68MwsHeLNnKgKcr9HXBW+SuR8LanlXCOYf40VD1vfW8qJdiAF4Qio9Ql0PNHvJ9c2HL5ElCxLy0RkCYdr1AqQDb09VStlS0vucjpEC6MSrcgfNu56XoB4ZDtxI9d9VXYwqAYM11luB+bzCQEHj1DIa0NM/ePYOCyqxKsrB46EFJioBslARlwm1DZlSziGn7lgliKsAgLTNqPYE8Um7UV7ZsL8RMrv7+C5dD0O0cBN042UQei3LaPXY+d</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        const int MaxBytes = 8 * 1024 * 1024, MaxDevices = 200000;

        class Entry { public string What, Brand, Model, Oui; public int[] Ports; public string[] Can; public int Votes; public bool Mute, Ask;      // Mute - люди её отвергли, но спор не кончен: сама ответом не бывает, только мешает назвать похожую
            public string[] Row { get { return new[] { What, Brand, Model, Oui, string.Join(",", Ports.Select(x => x.ToString()).ToArray()), string.Join(",", Can) }; } } }
        class Data { public DateTime Date, Next; public bool Ordinary; public long Serial; public string Sig = "";      // Next - когда ждать следующего обычного выпуска
            public Dictionary<string, List<Entry>> ByOui = new Dictionary<string, List<Entry>>(); public int Count;
            public Dictionary<string, List<Entry>> Alts = new Dictionary<string, List<Entry>>(); }      // что ещё называли люди: подсказки, когда ответ "нет"
        static readonly object gate = new object();
        static Data data;
        static bool loaded;

        // Подпись и база в одном файле: первая строка - подпись, дальше XML. Заменяется одним действием, пара не может разойтись
        static string FileName { get { return Path.Combine(Place.Dir, "people.dat"); } }
        public static DateTime Date { get { return All.Date; } }
        public static int Count { get { return All.Count; } }
        static Data Disk()
        {
            var f = new FileInfo(FileName); if (!f.Exists || f.Length > MaxBytes + 4096) return null;
            byte[] all = File.ReadAllBytes(FileName); int n = Array.IndexOf(all, (byte)'\n'); if (n <= 0 || n >= 4096) return null;
            string sig = Encoding.ASCII.GetString(all, 0, n).Trim(); Data d = Read(all.Skip(n + 1).ToArray(), sig); d.Sig = sig; return d;
        }
        /// <summary>Пока открыт, базу и памятку меняет только одна копия программы. null - не дождались или папка закрыта: тогда не пишем.</summary>
        static FileStream Hold()
        {
            for (int i = 0; i < 30; i++)
                try { Directory.CreateDirectory(Place.Dir); return new FileStream(Path.Combine(Place.Dir, "people.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { System.Threading.Thread.Sleep(100); } catch (UnauthorizedAccessException) { return null; }
            return null;
        }
        static Data Whole() { try { return Disk(); } catch (InvalidDataException) { return null; } catch (XmlException) { return null; } catch (FormatException) { return null; } }
        static Data All
        {
            get
            {
                lock (gate)
                {
                    if (!loaded)
                    {
                        loaded = true;
                        try { data = Disk(); }
                        catch (Exception) { data = null; }      // испорченная или чужая база - работаем без неё
                    }
                    return data ?? new Data();
                }
            }
        }

        /// <summary>Подпись верна. Иначе файл не наш или испорчен.</summary>
        public static bool Signed(byte[] body, string sig)
        {
            byte[] s; try { s = Convert.FromBase64String((sig ?? "").Trim()); } catch (FormatException) { return false; }
            if (s.Length != 384) return false;      // RSA-3072
            using (var rsa = new RSACryptoServiceProvider()) { rsa.PersistKeyInCsp = false; rsa.FromXmlString(Key); using (var h = SHA256.Create()) return rsa.VerifyData(body, h, s); }
        }

        static Data Read(byte[] body, string sig)
        {
            if (body.Length > MaxBytes || !Signed(body, sig)) throw new InvalidDataException("подпись базы не сошлась");
            var b = new Data(); XDocument x;
            using (var m = new MemoryStream(body))
            using (XmlReader r = XmlReader.Create(m, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                x = XDocument.Load(r);
            if (x.Root.Name != "people" || (string)x.Root.Attribute("version") != "1" || !long.TryParse((string)x.Root.Attribute("serial") ?? "", out b.Serial)
                || !DateTime.TryParseExact((string)x.Root.Attribute("date") ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out b.Date)) throw new InvalidDataException("не тот файл");
            DateTime day; b.Ordinary = DateTime.TryParseExact((string)x.Root.Attribute("issued") ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day); if (b.Ordinary) b.Date = day;
            Updates.Take(x.Root);      // извещение о новой версии едет вместе с базой
            if (!DateTime.TryParseExact((string)x.Root.Attribute("next") ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out b.Next) || b.Next <= b.Date) b.Next = b.Date.AddDays(14);
            foreach (XElement e in x.Root.Elements().Where(z => z.Name == "device" || z.Name == "alt" || z.Name == "mute" || z.Name == "ask").Take(MaxDevices))
            {
                var d = new Entry { What = Get(e, "what"), Brand = Get(e, "brand"), Model = Get(e, "model"), Oui = Get(e, "oui").ToUpperInvariant() };
                if (!Base.Kinds.Contains(d.What) || d.Brand == "" || d.Model == "" || d.Oui.Length != 6 || !d.Oui.All(Uri.IsHexDigit)) continue;      // без начала MAC не с чем сравнивать
                int v; int.TryParse(Get(e, "votes"), out v); d.Votes = v;
                d.Ports = Get(e, "ports").Split(',').Select(p => { int n; return int.TryParse(p, out n) ? n : -1; }).Where(n => n > 0 && n < 65536).ToArray();
                d.Can = Get(e, "can").Split(',').Where(c => c.StartsWith("_")).ToArray();
                bool alt = e.Name == "alt"; var to = alt ? b.Alts : b.ByOui;
                List<Entry> l; if (!to.TryGetValue(d.Oui, out l)) to[d.Oui] = l = new List<Entry>();
                l.Add(d); d.Mute = e.Name == "mute"; d.Ask = e.Name == "ask"; if (!alt && !d.Mute && !d.Ask) b.Count++;      // ask - вопрос: названо одной-четырьмя сетями, ещё не подтверждено
            }
            return b;
        }
        static string Get(XElement e, string n)
        {
            XAttribute a = e.Attribute(n); string s = a == null ? "" : new string(a.Value.Where(c => !char.IsControl(c)).ToArray()).Trim();
            return s.Length > 4000 ? "" : s;      // длиннее, чем принимает сервер: не обрезаем посередине, а не берём
        }

        /// <summary>Скачать базу: помощнику ежедневную, остальным обычный выпуск. Сохраняется, только если подпись верна и сборка не старее той, что уже есть.</summary>
        public static void Update(bool helper)
        {
            Write(n => n.Tried = DateTime.UtcNow); string from = helper ? Daily : Url.Substring(0, Url.Length - 3), pass = helper ? Memo.Pass : "", sig;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            byte[] body;
            try
            {
                sig = Encoding.ASCII.GetString(Fetch(from + "sig", 4096, pass)).Trim();
                if (All.Serial > 0 && sig == Mine())
                {
                    Data d = Whole();
                    if (d != null)      // файл испорчен - скачиваем заново
                    {
                        DateTime due = d.Next; if (d.Serial >= All.Serial && d.Sig != All.Sig) { lock (gate) data = d; Library.Forget(); }      // её уже скачала другая копия программы
                        Checked(helper, due); return;      // новой сборки нет
                    }
                }
                if (helper) pass = Memo.Pass;      // с подписью пришёл продлённый
                body = Fetch(from + "xml", MaxBytes, pass);
            }
            catch (WebException ex)
            {
                var a = ex.Response as HttpWebResponse; if (!helper || a == null || a.StatusCode != HttpStatusCode.Forbidden) throw;
                a.Close(); lock (gate) dead = pass; Write(n => { }); if (Due(false)) Update(false); return;      // талон кончился: дальше обычный выпуск, до нового ответа
            }
            Data b = Read(body, sig), had = All; DateTime next = b.Next; b.Sig = sig;
            if (!helper && b.Serial > 0 && b.Serial < had.Serial) { Checked(false, b.Next); return; }      // раньше помогал, и его база новее обычной: ждём следующего выпуска
            if (b.Serial <= 0 || b.Serial < had.Serial) throw new InvalidDataException("на сайте база старее, чем уже есть у вас");
            string tmp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (FileStream only = Hold())
            {
                if (only == null) throw new IOException("папка программы занята или закрыта для записи");
                Data now = Whole();      // испорченную заменяем
                if (now != null && now.Serial > b.Serial) b = now;      // другая копия программы успела взять новее
                else try
                {
                    Directory.CreateDirectory(Place.Dir);
                    using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write)) { byte[] s = Encoding.ASCII.GetBytes(sig + "\n"); f.Write(s, 0, s.Length); f.Write(body, 0, body.Length); }
                    if (File.Exists(FileName)) File.Replace(tmp, FileName, null); else File.Move(tmp, FileName);
                }
                finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
            lock (gate) { data = b; loaded = true; } Checked(helper, next);
            Library.Forget();
        }

        static string Mine() { try { using (var r = new StreamReader(FileName, Encoding.ASCII)) return (r.ReadLine() ?? "").Trim(); } catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; } }
        public static DateTime Seen { get { return Memo.New.ToLocalTime(); } }      // когда последний раз сверяли с ежедневной
        // Памятка рядом с базой: когда сверялись с ежедневной и с обычной, когда пробовали, когда ждать обычный выпуск и талон на ежедневную. Пропала - просто сверимся ещё раз
        class Note { public DateTime New, Old, Tried, Next; public string Pass = ""; }
        static Note note; static string NoteName { get { return Path.Combine(Place.Dir, "people.chk"); } }
        static Note Memo { get { lock (gate) { return note ?? (note = Parse() ?? new Note()); } } }
        static Note Parse()      // null - памятки нет, она испорчена или не читается
        {
            try
            {
                string[] a = File.ReadAllText(NoteName).Split(' '); if (a.Length != 5) return null;
                var t = a.Take(4).Select(x => new DateTime(long.Parse(x, CultureInfo.InvariantCulture), DateTimeKind.Utc)).ToArray();
                var n = new Note { New = t[0], Old = t[1], Tried = t[2], Next = t[3], Pass = IsPass(a[4]) ? a[4] : "" };
                if (n.Next > DateTime.UtcNow.AddDays(100)) n.Next = DateTime.MinValue;      // такого срока не бывает: памятка испорчена
                return n;
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (FormatException) { } catch (OverflowException) { } catch (ArgumentOutOfRangeException) { }
            return null;
        }
        static bool stuck;      // наше последнее в файл не попало: сложить его с тем, что там
        static string dead = "", mine = "";      // талон, который сервер отверг, и последний, который он дал нам
        static Note Join(Note a, Note b)
        {
            if (a == null) return b ?? Memo; if (b == null) return a;
            DateTime max = DateTime.UtcNow.AddDays(1); Func<DateTime, DateTime, DateTime> late = (x, y) => x > max ? y : y > max ? x : x > y ? x : y;
            return new Note { New = late(a.New, b.New), Tried = late(a.Tried, b.Tried), Old = late(a.Old, b.Old), Next = late(a.Old, b.Old) == a.Old ? a.Next : b.Next, Pass = Newer(a.Pass, b.Pass) };
        }
        static string Newer(string a, string b)      // a - из файла. Срок один - верим ему, если только наш сервер не дал нам последним, а в файл он не попал
        {
            if (a == "" || a == dead) return b; if (b == "" || b == dead) return a;
            int d = string.CompareOrdinal(a, 0, b, 0, 10); return d > 0 || d == 0 && b != mine ? a : b;
        }
        static bool IsPass(string s) { DateTime t; return s != null && s.Length == 75 && s[10] == '.' && s.Skip(11).All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f') && DateTime.TryParseExact(s.Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t); }
        /// <summary>Талон, который сервер выдал за принятый ответ: по нему отдаёт ежедневную базу и каждый раз продлевает его. В нём только последний день и подпись сервера.</summary>
        public static void GotPass(string s) { if (IsPass(s) && s != Memo.Pass) lock (gate) { mine = s; if (dead == s) dead = ""; Write(n => { if (n.Pass == "" || string.CompareOrdinal(s, 0, n.Pass, 0, 10) >= 0) n.Pass = s; }); } }
        public static bool HasPass { get { return Memo.Pass != ""; } }
        static void Write(Action<Note> change)
        {
            lock (gate)
            using (FileStream only = Hold())
            {
                Note n = Join(Parse(), stuck ? Memo : null); if (n.Pass != "" && n.Pass == dead) n.Pass = ""; change(n); note = n;      // памятку могла дополнить другая копия программы
                if (only == null) { stuck = true; return; }
                string to = NoteName, tmp = to + ".tmp";
                try
                {
                    File.WriteAllText(tmp, string.Join(" ", new[] { n.New, n.Old, n.Tried, n.Next }.Select(x => x.Ticks.ToString(CultureInfo.InvariantCulture)).ToArray()) + " " + (n.Pass == "" ? "-" : n.Pass));
                    if (File.Exists(to)) File.Replace(tmp, to, null); else File.Move(tmp, to); stuck = false; mine = "";
                }
                catch (IOException) { stuck = true; } catch (UnauthorizedAccessException) { stuck = true; }      // не записалась: помним до закрытия программы
            }
        }
        /// <summary>С того времени прошло меньше стольких часов. Часы компьютера переводили назад - считаем, что давно.</summary>
        static bool Within(DateTime t, int hours) { TimeSpan d = DateTime.UtcNow - t; return d >= TimeSpan.Zero && d < TimeSpan.FromHours(hours); }
        static void Checked(bool helper, DateTime next) { Write(n => { if (helper) n.New = DateTime.UtcNow; else { n.Old = DateTime.UtcNow; n.Next = DateTime.SpecifyKind(next, DateTimeKind.Utc); } }); }
        /// <summary>База отключена в настройках (ShareUrl="off"): ни загрузки, ни подсказок из неё.</summary>
        public static bool Off { get { return off; } set { if (off == value) return; off = value; Library.Forget(); } }
        static volatile bool off;
        /// <summary>Пора за базой: помощнику раз в сутки, остальным - когда вышел следующий обычный выпуск (его выкладывают утром).</summary>
        public static bool Due(bool helper) { Data d = All; return d.Serial <= 0 || (helper ? d.Ordinary || !Within(Memo.New, 24) : Late && !Within(Memo.Old, 6)); }
        static bool Late { get { return DateTime.UtcNow >= Memo.Next.AddHours(6); } }      // срок обычного выпуска прошёл или неизвестен: помощник о нём не знает
        /// <summary>Сама программа ходит на сайт не чаще раза в час, и после перезапуска тоже.</summary>
        public static bool Resting { get { return Within(Memo.Tried, 1); } }
        /// <summary>Огонёк "База": 0 - свежая, 1 - работает, свежую каждый день получают помощники, 2 - нет базы или новую не удалось получить.</summary>
        public static int State(bool helper)
        {
            Data d = All; if (d.Serial <= 0) return 2;
            if (helper) return Due(true) ? 2 : 0;
            return DateTime.UtcNow < d.Date.AddDays(3) ? 0 : !Late || Within(Memo.Old, 24) ? 1 : 2;
        }

        static byte[] Fetch(string url, int max, string pass)
        {
            if (Off || !Settings.MayFetch()) throw new OperationCanceledException();
            var q = (HttpWebRequest)WebRequest.Create(url); q.Proxy = WebRequest.GetSystemWebProxy();
            q.Timeout = q.ReadWriteTimeout = 60000; q.UserAgent = "KDG"; q.AllowAutoRedirect = false; if (pass != "") q.Headers["X-KDG-Pass"] = pass;
            using (var a = (HttpWebResponse)q.GetResponse())
            using (Stream s = a.GetResponseStream())
            using (var m = new MemoryStream())
            {
                if (a.StatusCode != HttpStatusCode.OK) throw new InvalidDataException("сервер ответил " + (int)a.StatusCode); if (pass != "") GotPass(a.Headers["X-KDG-Pass"]);
                var buf = new byte[65536]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > max) throw new InvalidDataException("файл слишком большой"); }
                return m.ToArray();
            }
        }

        /// <summary>Модель из общей базы: то же начало MAC и совпали службы (и порты, если они есть в записи) или только порты, не меньше двух.
        /// Если так же подходят разные модели, не называем никакую: популярность не доказывает совпадения. null - ничего похожего.</summary>
        public static Hit Find(Device d)
        {
            byte[] mac = Off ? null : Net.ParseMac(d.Mac);
            if (mac == null || Kind.IsRandom(d.Mac) || Kind.IsVirtual(d.Mac)) return null;
            List<Entry> l; if (!All.ByOui.TryGetValue(BitConverter.ToString(mac, 0, 3).Replace("-", ""), out l)) return null;
            var open = new HashSet<int>(d.Ports.Concat(d.TvPorts));
            var fit = new List<Entry>(); int top = 0;
            foreach (bool asks in new[] { false, true })      // вопрос - только когда не подошла ни одна подтверждённая запись: один ответ одной сети не глушит факт
            {
            if (fit.Count > 0) break;
            foreach (Entry e in l.Where(z => z.Ask == asks))
            {
                if (Denied(d, e.Brand, e.Model)) continue;
                bool ports = e.Ports.All(open.Contains), can = e.Can.Length > 0 && e.Can.All(d.Services.Contains) && ports;
                int score = can ? 2 : ports && e.Ports.Length >= 2 && e.Can.Length == 0 ? 1 : 0;
                if (score > 0) { fit.Add(e); top = Math.Max(top, score); }
            }
            }
            // подходят разные модели (хоть уверенно, хоть слабо) - не называем никакую
            if (fit.Count == 0 || fit.Any(e => e.Mute) || fit.Select(e => Name(e.Brand, e.Model)).Distinct().Count() > 1) return null;
            Entry x = fit[0];
            string kind = x.What.Length > 1 && char.IsLower(x.What[1]) ? char.ToLowerInvariant(x.What[0]) + x.What.Substring(1) : x.What;
            return new Hit { Kind = kind, Brand = x.Brand, Model = x.Model, From = "общая база", Source = Source, Weak = top < 2 || x.Ask, Row = x.Row };
        }

        static string Name(string brand, string model) { return Base.Norm(brand) + "|" + Base.Norm(model); }
        public static string Same(string brand, string model) { return Name(brand, model); }
        public static string Pass { get { return Memo.Pass; } }
        /// <summary>Одна и та же модель, хоть и записана по-разному: "QE55" и "QE-55". Так же считает сборщик базы.</summary>
        public static bool Same(string[] row, string brand, string model) { return Name(row[1], row[2]) == Name(brand, model); }
        public static bool Denied(Device d, string brand, string model) { return d.Not != "" && d.Not.Split(',').Contains(Name(brand, model)); }
        /// <summary>Человек сказал "нет, это не она": у этого устройства больше не показываем.</summary>
        public static string Deny(string not, string brand, string model) { string n = Name(brand, model); return not.Split(',').Contains(n) ? not : not == "" ? n : not + "," + n; }

        /// <summary>Что люди называли у устройств с таким же началом MAC: сначала похожие по признакам, потом по числу сетей.</summary>
        public static List<string[]> Others(Device d, int max)
        {
            byte[] mac = Off ? null : Net.ParseMac(d.Mac); if (mac == null || Kind.IsRandom(d.Mac) || Kind.IsVirtual(d.Mac)) return new List<string[]>();
            string oui = BitConverter.ToString(mac, 0, 3).Replace("-", ""); Data b = All; List<Entry> x, y; var open = new HashSet<int>(d.Ports.Concat(d.TvPorts));
            b.ByOui.TryGetValue(oui, out x); b.Alts.TryGetValue(oui, out y);
            return Near.Rows(d).Concat((x ?? new List<Entry>()).Concat(y ?? new List<Entry>()).Where(e => !e.Mute && !Denied(d, e.Brand, e.Model))      // сначала названное в этой же сети
                .OrderByDescending(e => e.Can.All(d.Services.Contains) && e.Ports.All(open.Contains)).ThenByDescending(e => e.Votes).Select(e => e.Row))
                .GroupBy(r => Name(r[1], r[2])).Select(g => g.First()).Take(max).ToList();
        }
    }
}
