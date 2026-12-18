// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Общая база устройств: модели, которые назвали люди из разных сетей и которые мы проверили.
// Скачивается только по команде человека (меню Справка). Файл подписан ключом KDG: чужой или испорченный не принимается.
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
        public static readonly string Url = "https://feedback.kdggold.eu/people.xml";      // рядом people.sig
        public const string Source = "KDG";      // так помечены подсказки из общей базы
        // Открытая половина ключа подписи базы. Закрытая - только на ПК, где собирается база
        const string Key = "<RSAKeyValue><Modulus>w0xEUVACnSq/RTVCn9vvcdtzxSzgkJqa1JmWrl3tpA1gNyUbtJHzXT1uMAL46VVNpq0NMTTwfUowo4cV3YGwLqLgmZdOs7NgCdXUKi9n72suJBDM211FERrA5ImFTaiksJha9AF5D5MtYeY4G4311mUER9LRV4PIC2uyqzmnSxNFgSxAHgpzkDFKmf7OjEe1E4TYR9E3LUckTM5FFNGnsNOGnZG6Q3xBQXD7Im83BZ29Hak1o+dFB2AGuMdJLZdcT2a9Sssj68MwsHeLNnKgKcr9HXBW+SuR8LanlXCOYf40VD1vfW8qJdiAF4Qio9Ql0PNHvJ9c2HL5ElCxLy0RkCYdr1AqQDb09VStlS0vucjpEC6MSrcgfNu56XoB4ZDtxI9d9VXYwqAYM11luB+bzCQEHj1DIa0NM/ePYOCyqxKsrB46EFJioBslARlwm1DZlSziGn7lgliKsAgLTNqPYE8Um7UV7ZsL8RMrv7+C5dD0O0cBN042UQei3LaPXY+d</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        const int MaxBytes = 8 * 1024 * 1024, MaxDevices = 200000;

        class Entry { public string What, Brand, Model, Oui; public int[] Ports; public string[] Can; public int Votes; }
        class Data { public DateTime Date; public long Serial; public Dictionary<string, List<Entry>> ByOui = new Dictionary<string, List<Entry>>(); public int Count; }
        static readonly object gate = new object();
        static Data data;
        static bool loaded;

        // Подпись и база в одном файле: первая строка - подпись, дальше XML. Заменяется одним действием, пара не может разойтись
        static string FileName { get { return Path.Combine(Place.Dir, "people.dat"); } }
        public static DateTime Date { get { return All.Date; } }
        public static int Count { get { return All.Count; } }
        static Data All
        {
            get
            {
                lock (gate)
                {
                    if (!loaded)
                    {
                        loaded = true;
                        try { var f = new FileInfo(FileName); if (f.Exists && f.Length <= MaxBytes + 4096) { byte[] all = File.ReadAllBytes(FileName); int n = Array.IndexOf(all, (byte)'\n'); if (n > 0 && n < 4096) data = Read(all.Skip(n + 1).ToArray(), Encoding.ASCII.GetString(all, 0, n)); } }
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
            foreach (XElement e in x.Root.Elements("device").Take(MaxDevices))
            {
                var d = new Entry { What = Get(e, "what"), Brand = Get(e, "brand"), Model = Get(e, "model"), Oui = Get(e, "oui").ToUpperInvariant() };
                if (!Base.Kinds.Contains(d.What) || d.Brand == "" || d.Model == "" || d.Oui.Length != 6 || !d.Oui.All(Uri.IsHexDigit)) continue;      // без начала MAC не с чем сравнивать
                int v; int.TryParse(Get(e, "votes"), out v); d.Votes = v;
                d.Ports = Get(e, "ports").Split(',').Select(p => { int n; return int.TryParse(p, out n) ? n : -1; }).Where(n => n > 0 && n < 65536).ToArray();
                d.Can = Get(e, "can").Split(',').Where(c => c.StartsWith("_")).ToArray();
                List<Entry> l; if (!b.ByOui.TryGetValue(d.Oui, out l)) b.ByOui[d.Oui] = l = new List<Entry>();
                l.Add(d); b.Count++;
            }
            return b;
        }
        static string Get(XElement e, string n)
        {
            XAttribute a = e.Attribute(n); string s = a == null ? "" : new string(a.Value.Where(c => !char.IsControl(c)).ToArray()).Trim();
            return s.Length > 4000 ? "" : s;      // длиннее, чем принимает сервер: не обрезаем посередине, а не берём
        }

        /// <summary>Скачать свежую базу. Сохраняется, только если подпись верна и сборка не старее той, что уже есть.</summary>
        public static void Update()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string sig = Encoding.ASCII.GetString(Fetch(Url.Substring(0, Url.Length - 4) + ".sig", 4096)).Trim(); byte[] body = Fetch(Url, MaxBytes);
            Data b = Read(body, sig), had = All;
            if (b.Serial <= 0 || b.Serial < had.Serial) throw new InvalidDataException("на сайте база старее, чем уже есть у вас");
            Directory.CreateDirectory(Place.Dir);
            string tmp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write)) { byte[] s = Encoding.ASCII.GetBytes(sig + "\n"); f.Write(s, 0, s.Length); f.Write(body, 0, body.Length); }
                if (File.Exists(FileName)) File.Replace(tmp, FileName, null); else File.Move(tmp, FileName);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            lock (gate) { data = b; loaded = true; }
            Library.Forget();
        }

        static byte[] Fetch(string url, int max)
        {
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

        /// <summary>Модель из общей базы: то же начало MAC и совпали службы (и порты, если они есть в записи) или только порты, не меньше двух.
        /// Если так же подходят разные модели, не называем никакую: популярность не доказывает совпадения. null - ничего похожего.</summary>
        public static Hit Find(Device d)
        {
            byte[] mac = Net.ParseMac(d.Mac);
            if (mac == null || Kind.IsRandom(d.Mac) || Kind.IsVirtual(d.Mac)) return null;
            List<Entry> l; if (!All.ByOui.TryGetValue(BitConverter.ToString(mac, 0, 3).Replace("-", ""), out l)) return null;
            var open = new HashSet<int>(d.Ports.Concat(d.TvPorts));
            var fit = new List<Entry>(); int top = 0;
            foreach (Entry e in l)
            {
                bool ports = e.Ports.All(open.Contains), can = e.Can.Length > 0 && e.Can.All(d.Services.Contains) && ports;
                int score = can ? 2 : ports && e.Ports.Length >= 2 && e.Can.Length == 0 ? 1 : 0;
                if (score > 0) { fit.Add(e); top = Math.Max(top, score); }
            }
            // подходят разные модели (хоть уверенно, хоть слабо) - не называем никакую
            if (fit.Count == 0 || fit.Select(e => e.Brand.ToUpperInvariant() + "|" + e.Model.ToUpperInvariant()).Distinct().Count() > 1) return null;
            Entry x = fit[0];
            string kind = x.What.Length > 1 && char.IsLower(x.What[1]) ? char.ToLowerInvariant(x.What[0]) + x.What.Substring(1) : x.What;
            return new Hit { Kind = kind, Brand = x.Brand, Model = x.Model, From = "общая база", Source = Source, Weak = top < 2 };
        }
    }
}
