// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Общая база устройств: модели, которые назвали люди из разных сетей. Учится сама: "да" и "нет" людей добавляют и убирают записи.
// С 1.42 (решение Тима 29.12.2026) база целиком никому не раздаётся. Сканер берёт открытый подписанный start.xml (вышла ли новая версия, способы, номер базы и список
// известных служб; моделей в нём нет), а о своих устройствах спрашивает сервер: вопросы и ответы - в Answers.cs, только с согласия человека.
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
    public static partial class People
    {
        /// <summary>Приёмник ответов (настройка ShareUrl или наш): рядом с ним start.xml и ask.php.</summary>
        public static string At { get { return at; } set { string v = Share.Allowed(value) ? value : App.ShareTo; if (at == v) return; at = v; Library.Forget(); } }
        static volatile string at = App.ShareTo;
        internal static string Beside(string name) { return new Uri(new Uri(at), name).AbsoluteUri; }
        public const string Source = "KDG";      // так помечены подсказки из общей базы
        // Открытая половина ключа подписи базы. Закрытая - только на ПК, где собирается база
        const string Key = "<RSAKeyValue><Modulus>w0xEUVACnSq/RTVCn9vvcdtzxSzgkJqa1JmWrl3tpA1gNyUbtJHzXT1uMAL46VVNpq0NMTTwfUowo4cV3YGwLqLgmZdOs7NgCdXUKi9n72suJBDM211FERrA5ImFTaiksJha9AF5D5MtYeY4G4311mUER9LRV4PIC2uyqzmnSxNFgSxAHgpzkDFKmf7OjEe1E4TYR9E3LUckTM5FFNGnsNOGnZG6Q3xBQXD7Im83BZ29Hak1o+dFB2AGuMdJLZdcT2a9Sssj68MwsHeLNnKgKcr9HXBW+SuR8LanlXCOYf40VD1vfW8qJdiAF4Qio9Ql0PNHvJ9c2HL5ElCxLy0RkCYdr1AqQDb09VStlS0vucjpEC6MSrcgfNu56XoB4ZDtxI9d9VXYwqAYM11luB+bzCQEHj1DIa0NM/ePYOCyqxKsrB46EFJioBslARlwm1DZlSziGn7lgliKsAgLTNqPYE8Um7UV7ZsL8RMrv7+C5dD0O0cBN042UQei3LaPXY+d</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        const int MaxBytes = 1024 * 1024;
#if KDG_TESTS
        internal static string TestKey;      // только в сборке тестов (ключ /define:KDG_TESTS): своя пара ключей для испытательных баз
        internal static Func<string, byte[]> FetchForTests;      // только в сборке тестов: ответ "сервера"
        static string KeyNow { get { return TestKey ?? Key; } }
#else
        static string KeyNow { get { return Key; } }
#endif

        partial class Data { public DateTime Date; public long Serial, Base; public string Sig = "";      // Base - номер самой базы на сервере: сменился - есть смысл спросить снова
            public HashSet<string> Words = new HashSet<string>();      // службы, которые можно называть серверу
            public List<Method> Methods; public XElement Root; }      // 1.39: способы из этого файла (null - только встроенные); действуют, только пока он принят
        static readonly object gate = new object();
        static Data data;
        static bool loaded;

        // Подпись и база в одном файле: первая строка - подпись, дальше XML. Заменяется одним действием, пара не может разойтись
        static string FileName { get { return Path.Combine(Place.Dir, "start.dat"); } }
        /// <summary>Номер базы на сервере, 0 - ещё не знаем.</summary>
        public static long Now { get { return All.Base; } }
        internal static bool Word(string can) { return All.Words.Contains(can); }
        static Data Disk()
        {
            var f = new FileInfo(FileName); if (!f.Exists || f.Length > MaxBytes + 4096) return null;
            byte[] all = File.ReadAllBytes(FileName); int n = Array.IndexOf(all, (byte)'\n'); if (n <= 0 || n >= 4096) return null;
            string sig = Encoding.ASCII.GetString(all, 0, n).Trim(); Data d = Read(all.Skip(n + 1).ToArray(), sig); d.Sig = sig; return d;
        }
        /// <summary>Пока открыт, базу и памятку меняет только одна копия программы. null - не дождались или папка закрыта: тогда не пишем.</summary>
        internal static FileStream Hold()
        {
            for (int i = 0; i < 30; i++)
                try { Directory.CreateDirectory(Place.Dir); return new FileStream(Path.Combine(Place.Dir, "start.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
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
                        data = null;
                        try
                        {
                            using (FileStream only = Hold())
                                if (only != null) Settle(null, null);      // 1.39: файл старее принятой базы (start.max) - подменили или откатили: не берём
                                else { Data d = Whole(); if (d != null && NotOlder(d)) { data = d; if (d.Root != null) Updates.Take(d.Root); } }      // замок у другой копии: только сверка
                        }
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
            using (var rsa = new RSACryptoServiceProvider()) { rsa.PersistKeyInCsp = false; rsa.FromXmlString(KeyNow); using (var h = SHA256.Create()) return rsa.VerifyData(body, h, s); }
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
            if (!long.TryParse((string)x.Root.Attribute("base") ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out b.Base)) throw new InvalidDataException("не тот файл");      // людской выпуск для прежних версий сюда не подходит
            b.Root = x.Root;      // извещение о новой версии (Updates.Take) - только когда файл приняли (Take)
            XElement w = x.Root.Element("words"); if (w != null) foreach (string z in w.Value.Split(',').Select(v => v.Trim()).Where(Share.Known).Take(2000)) b.Words.Add(z);
            try { int skipped; b.Methods = KdgNetScanner.Methods.FromBase(x.Root, out skipped); } catch (Exception) { b.Methods = null; }      // ошибка способов не роняет базу
            return b;
        }
        /// <summary>1.39: способы принятой базы (null - нет). Вызывает Methods.Snapshot.</summary>
        internal static List<Method> MethodsOfBase() { return All.Methods; }

        // 1.39: наибольший принятый номер базы и подпись к нему (start.max). Отдельный файл: памятку start.chk читают и прежние версии.
        static string MaxName { get { return Path.Combine(Place.Dir, "start.max"); } }
        static string Hash(string sig) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.ASCII.GetBytes(sig ?? ""))).Replace("-", "").Substring(0, 32); }
        /// <summary>Наибольший принятый номер: ok=false - файл есть, но сейчас не читается (тогда новую базу не берём).</summary>
        static bool Max(out long serial, out string hash)
        {
            serial = 0; hash = "";
            try
            {
                if (!File.Exists(MaxName)) return true;
                string[] a = Small(MaxName).Trim().Split(' ');
                if (a.Length != 2 || !long.TryParse(a[0], NumberStyles.None, CultureInfo.InvariantCulture, out serial) || a[1].Length != 32) serial = 0;      // испорчен - как нет
                else hash = a[1];
                return true;
            }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }
        /// <summary>Какую базу считаем принятой: наибольший номер из start.max, памяти и годного файла на диске; при равных номерах подпись берётся из start.max, потом из памяти. ok=false - start.max не читается.</summary>
        static bool Reference(Data disk, out long serial, out string hash)
        {
            if (!Max(out serial, out hash)) return false;
            Data mem; lock (gate) mem = data;
            if (mem != null && mem.Serial > serial) { serial = mem.Serial; hash = Hash(mem.Sig); }
            if (disk != null && disk.Serial > serial) { serial = disk.Serial; hash = Hash(disk.Sig); }
            return true;
        }
        static bool Fits(Data d, long serial, string hash) { return d != null && d.Serial > 0 && (d.Serial > serial || d.Serial == serial && (serial == 0 || Hash(d.Sig) == hash)); }
        /// <summary>Без замка (запуск, пока другая копия держит start.lock): только сверка, ничего не пишем.</summary>
        static bool NotOlder(Data d) { long serial; string hash; return Reference(null, out serial, out hash) && Fits(d, serial, hash); }
        /// <summary>Запомнить номер принятой базы (только вверх). false - не записался.</summary>
        static bool Accepted(Data d)
        {
            string tmp = MaxName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                long max; string hash; if (!Max(out max, out hash)) return false;
                if (d.Serial < max || d.Serial == max && Hash(d.Sig) == hash) return true;      // уже запомнено
                Directory.CreateDirectory(Place.Dir);
                File.WriteAllText(tmp, d.Serial.ToString(CultureInfo.InvariantCulture) + " " + Hash(d.Sig));
                Place.Swap(tmp, MaxName);
                return true;
            }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        enum Got { Taken, Same, Refused, Busy }
        /// <summary>1.39: единственное место, где база принимается. Вызывать под start.lock. cand - присланная (body - её байты для start.dat) или null;
        /// годный файл на диске сравнивается всегда: другая копия программы могла взять новее. Номер пишется в start.max раньше, чем база попадает в память; не записался - память не меняем.</summary>
        static Got Settle(Data cand, byte[] body)
        {
            Data disk = Whole(); long serial; string hash;
            if (!Reference(disk, out serial, out hash)) return Got.Busy;
            Data mem0; lock (gate) mem0 = data; long ms; string mh;
            if (mem0 != null && (!Max(out ms, out mh) || mem0.Serial > ms && !Accepted(mem0))) return Got.Busy;      // start.max не прочитался во второй раз - тоже Busy (Джон 181)      // в памяти база, взятая без замка: сначала её номер (Джон 180), иначе подложенный файл её откатит
            if (cand != null && !Fits(cand, serial, hash)) cand = null;      // старее принятой или тот же номер с другим содержимым
            if (disk != null && !Fits(disk, serial, hash)) disk = null;
            Data take = cand; bool write = cand != null && body != null;
            if (disk != null && (take == null || disk.Serial >= take.Serial)) { take = disk; write = false; }
            if (take == null) return Got.Refused;
            Data mem; lock (gate) mem = data;
            if (write)
            {
                string tmp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    Directory.CreateDirectory(Place.Dir);
                    using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write)) { byte[] h = Encoding.ASCII.GetBytes(take.Sig + "\n"); f.Write(h, 0, h.Length); f.Write(body, 0, body.Length); }
                    Place.Swap(tmp, FileName);
                }
                catch (IOException) { return Got.Busy; } catch (UnauthorizedAccessException) { return Got.Busy; }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
            if (!Accepted(take)) return Got.Busy;
            if (mem != null && mem.Serial == take.Serial && mem.Sig == take.Sig) return Got.Same;
            lock (gate) { data = take; loaded = true; }
            if (take.Root != null) Updates.Take(take.Root);      // извещение о новой версии - только из принятой базы
            Library.Forget();
            return Got.Taken;
        }
        static Got SettleLocked(Data cand, byte[] body) { using (FileStream only = Hold()) return only == null ? Got.Busy : Settle(cand, body); }
        /// <summary>Скачать открытый файл. Сохраняется, только если подпись верна и номер не меньше того, что уже есть.</summary>
        public static void Update()
        {
            Write(n => n.Tried = DateTime.UtcNow); string sig;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            sig = Encoding.ASCII.GetString(Fetch(Beside("start.sig"), 4096)).Trim();
            if (All.Serial > 0 && sig == Mine() && Whole() != null)      // файл испорчен - скачиваем заново
            {
                if (SettleLocked(null, null) == Got.Busy) throw new IOException("папка программы занята или запись не удалась");      // сверяем всегда: при запуске без замка номер мог не записаться (Джон 179)
                Checked(); return;      // нового нет
            }
            byte[] body = Fetch(Beside("start.xml"), MaxBytes);
            Data b = Read(body, sig), had = All; b.Sig = sig;
            Got got = SettleLocked(b, body);      // 1.39: старее принятой или тот же номер с другим содержимым - не берём, но годную новее с диска (другая копия) берём
            if (got == Got.Busy) throw new IOException("папка программы занята или запись не удалась");      // не считаем, что сверились; ручная проверка покажет ошибку
            if (b.Serial <= 0 || b.Serial < had.Serial) throw new InvalidDataException("на сайте база старее, чем уже есть у вас");
            Checked();
        }

        static string Mine()      // 1.39 (Джон 152): первая строка - подпись, не длиннее 4096 знаков; дальше не читаем
        {
            try { using (var r = new StreamReader(FileName, Encoding.ASCII)) { var b = new char[4096]; int n = r.ReadBlock(b, 0, b.Length), e = Array.IndexOf(b, '\n', 0, n); return e < 0 && n == b.Length ? "" : new string(b, 0, e < 0 ? n : e).Trim(); } }
            catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; }
        }
        /// <summary>1.39 (Джон 152): свои служебные файлы (start.max, start.chk) - маленькие; больший файл читается как испорченный (пусто), целиком не загружается.</summary>
        static string Small(string path) { var f = new FileInfo(path); return f.Length > 1024 ? "" : File.ReadAllText(path); }
        public static DateTime Seen { get { return Memo.New.ToLocalTime(); } }      // когда последний раз была связь с сервером базы
        // Памятка рядом: когда сверялись, когда пробовали и талон участника (сервер даёт его за ответ; пока он нигде не нужен). Пропала - просто сверимся ещё раз
        class Note { public DateTime New, Tried; public string Pass = ""; }
        static Note note; static string NoteName { get { return Path.Combine(Place.Dir, "start.chk"); } }
        static Note Memo { get { lock (gate) { return note ?? (note = Parse() ?? new Note()); } } }
        static Note Parse()      // null - памятки нет, она испорчена или не читается
        {
            try
            {
                string[] a = Small(NoteName).Split(' '); if (a.Length != 3) return null;
                var t = a.Take(2).Select(x => new DateTime(long.Parse(x, CultureInfo.InvariantCulture), DateTimeKind.Utc)).ToArray();
                var n = new Note { New = t[0], Tried = t[1], Pass = IsPass(a[2]) ? a[2] : "" };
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
            return new Note { New = late(a.New, b.New), Tried = late(a.Tried, b.Tried), Pass = Newer(a.Pass, b.Pass) };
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
                    File.WriteAllText(tmp, string.Join(" ", new[] { n.New, n.Tried }.Select(x => x.Ticks.ToString(CultureInfo.InvariantCulture)).ToArray()) + " " + (n.Pass == "" ? "-" : n.Pass));
                    Place.Swap(tmp, to); stuck = false; mine = "";
                }
                catch (IOException) { stuck = true; } catch (UnauthorizedAccessException) { stuck = true; }      // не записалась: помним до закрытия программы
            }
        }
        /// <summary>С того времени прошло меньше стольких часов. Часы компьютера переводили назад - считаем, что давно.</summary>
        static bool Within(DateTime t, int hours) { TimeSpan d = DateTime.UtcNow - t; return d >= TimeSpan.Zero && d < TimeSpan.FromHours(hours); }
        static void Checked() { Write(n => n.New = DateTime.UtcNow); }
        /// <summary>База отключена в настройках (ShareUrl="off"): ни загрузки, ни подсказок из неё.</summary>
        public static bool Off { get { return off; } set { if (off == value) return; off = value; Library.Forget(); } }
        static volatile bool off;
        /// <summary>Пора сверить: раз в сутки.</summary>
        public static bool Due { get { return All.Serial <= 0 || !Within(Memo.New, 24); } }
        /// <summary>Сама программа ходит на сайт не чаще раза в час, и после перезапуска тоже.</summary>
        public static bool Resting { get { return Within(Memo.Tried, 1); } }
        /// <summary>Огонёк "База": 0 - подключена и связь есть, 1 - не подключена (работают встроенные списки), 2 - связи нет больше двух суток.</summary>
        public static int State(bool asks) { return All.Serial <= 0 || !Within(Memo.New, 48) ? 2 : asks ? 0 : 1; }

        static byte[] Fetch(string url, int max)
        {
#if KDG_TESTS
            if (FetchForTests != null) return FetchForTests(url);
#endif
            if (Off || !Settings.MayFetch()) throw new OperationCanceledException();
            var q = (HttpWebRequest)WebRequest.Create(url); q.Proxy = WebRequest.GetSystemWebProxy();
            q.Timeout = q.ReadWriteTimeout = 60000; q.UserAgent = "KDG"; q.AllowAutoRedirect = false;
            using (var a = (HttpWebResponse)q.GetResponse())
            using (Stream s = a.GetResponseStream())
            using (var m = new MemoryStream())
            {
                if (a.StatusCode != HttpStatusCode.OK) throw new InvalidDataException("сервер ответил " + (int)a.StatusCode);
                var buf = new byte[65536]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > max) throw new InvalidDataException("файл слишком большой"); }
                return m.ToArray();
            }
        }

        /// <summary>Модель из ответа сервера об этом устройстве. Подтверждённая людьми из разных сетей - без вопроса, остальные - "возможно". null - ответа нет или человек сказал "не она".</summary>
        public static Hit Find(Device d)
        {
            Answers.Note n = Off ? null : Answers.Get(d); Answers.Card x = n == null ? null : n.Main;
            if (x == null || Denied(d, x.Brand, x.Model)) return null;
            string kind = x.What.Length > 1 && char.IsLower(x.What[1]) ? char.ToLowerInvariant(x.What[0]) + x.What.Substring(1) : x.What;
            return new Hit { Kind = kind, Brand = x.Brand, Model = x.Model, From = "общая база", Source = Source, Weak = n.Weak || x.Role != "device", Row = x.Row(n.Oui) };
        }

        /// <summary>Что база ответила об этом устройстве и модели: 2 - узнаёт уверенно, 1 - под вопросом, 0 - не узнаёт, -1 - ответа ещё нет.</summary>
        internal static int Stand(Device d, string brand, string model)
        {
            Answers.Note n = Off ? null : Answers.Get(d); if (n == null) return -1; string z = Name(brand, model);
            if (n.Main != null && Name(n.Main.Brand, n.Main.Model) == z) return n.Sure ? 2 : 1;
            return n.Many || n.More != null && n.More.Any(c => Name(c.Brand, c.Model) == z) ? 1 : 0;
        }

        static string Name(string brand, string model) { return Base.Norm(brand) + "|" + Base.Norm(model); }
        public static string Same(string brand, string model) { return Name(brand, model); }
        /// <summary>Модели из полученных ответов (марка, модель): по ним исправляем похожие знаки, прочитанные с фото.</summary>
        internal static List<string[]> Models() { return Off ? new List<string[]>() : Answers.Cards().Select(c => new[] { c.Brand, c.Model }).ToList(); }
        public static string Pass { get { return Memo.Pass; } }
        /// <summary>Одна и та же модель, хоть и записана по-разному: "QE55" и "QE-55". Так же считает сборщик базы.</summary>
        public static bool Same(string[] row, string brand, string model) { return Name(row[1], row[2]) == Name(brand, model); }
        public static bool Denied(Device d, string brand, string model) { return d.Not != "" && d.Not.Split(',').Contains(Name(brand, model)); }
        /// <summary>Человек сказал "нет, это не она": у этого устройства больше не показываем.</summary>
        public static string Deny(string not, string brand, string model) { string n = Name(brand, model); return not.Split(',').Contains(n) ? not : not == "" ? n : not + "," + n; }

        /// <summary>Какую долю ответов об устройствах с этим началом MAC получила модель. Считает и округляет до 10% сервер, меньше пяти ответов - пусто: доля ничего не значит. Это доля ответов, а не вероятность.</summary>
        public static string Part(Device d, string[] row)
        {
            Answers.Note n = Off ? null : Answers.Get(d); if (n == null) return "";
            Answers.Card c = new[] { n.Main }.Concat(n.More ?? new List<Answers.Card>()).FirstOrDefault(x => x != null && Same(row, x.Brand, x.Model)); if (c == null || c.Part == "") return "";
            return c.Part == "<" ? Lang.T("меньше 10% ответов") : c.Part == ">" ? Lang.T("больше 90% ответов") : Lang.F("около {0}% ответов", c.Part);
        }
        /// <summary>Модель для меню: название и, если ответов достаточно, доля.</summary>
        public static string Shown(Device d, string[] row) { string p = Part(d, row); return Base.Shown(row) + (p == "" ? "" : "  (" + p + ")"); }

        /// <summary>Что ещё люди называли у таких же устройств: до трёх, сервер отдаёт их, только когда человек открыл "Нет, это другое" (Answers.Wants).</summary>
        public static List<string[]> Others(Device d, int max)
        {
            Answers.Note n = Off ? null : Answers.Get(d);
            return Near.Rows(d).Concat(n == null ? new List<string[]>() : new[] { n.Main }.Concat(n.More ?? new List<Answers.Card>()).Where(c => c != null && !Denied(d, c.Brand, c.Model)).Select(c => c.Row(n.Oui)))
                .GroupBy(r => Name(r[1], r[2])).Select(g => g.First()).Take(max).ToList();
        }
    }
}
