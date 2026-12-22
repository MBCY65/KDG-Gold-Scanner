// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Извещение о новой версии. Сведения приходят внутри подписанной базы устройств (элемент <app>, программа её и так берёт)
// или по пункту "Проверить обновления" (app.xml и app.sig рядом с базой, только по нажатию). Подпись - тот же ключ KDG, что у базы.
// Программа сама ничего не скачивает и не ставит: показывает строку со ссылкой на страницу программы.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    public static class Updates
    {
        /// <summary>Другой адрес из settings.xml (UpdateUrl) - для проверки на испытательном сервере. Подпись KDG нужна всё равно.</summary>
        public static string Override = "";
        public static string Url { get { Uri u; return Override != "" && Uri.TryCreate(Override, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http") && u.UserInfo == "" && u.Query == "" && u.Fragment == "" && u.AbsolutePath.EndsWith("/app.xml", StringComparison.Ordinal) ? u.AbsoluteUri : People.Url.Replace("people.xml", "app.xml"); } }
        const int MaxBytes = 64 * 1024, MaxNews = 400;

        public class Info
        {
            public string Version = "", Page = "", News = ""; public bool Choco, Winget;      // каталог уже раздаёт эту версию: только тогда подсказываем его команду
            public List<KeyValuePair<string, int>> Grow = new List<KeyValuePair<string, int>>();
        }

        /// <summary>Что выросло в базах программы: код в файле и как назвать человеку. Порядок - как в строке.</summary>
        public static readonly string[][] Kinds =
        {
            new[] { "oui", "производители по MAC" }, new[] { "rules", "правила узнавания устройств" }, new[] { "usb", "USB-устройства" },
            new[] { "bt", "Bluetooth-устройства" }, new[] { "people", "модели от пользователей" },
        };

        static readonly object gate = new object();
        static Info latest;
        public static Info Latest { get { lock (gate) return latest; } }

        static Version V(string s) { Version v; return System.Version.TryParse(s ?? "", out v) ? v : new Version(0, 0); }
        public static bool Newer(Info i) { return i != null && V(i.Version) > V(App.Version); }

        /// <summary>Из базы устройств, уже проверенной по подписи.</summary>
        internal static void Take(XElement root) { XElement a = root.Element("app"); if (a != null) Offer(Parse(a)); }
        static void Offer(Info i) { if (i == null) return; lock (gate) if (latest == null || V(i.Version) > V(latest.Version)) latest = i; }

        static string Get(XElement e, string n)
        {
            XAttribute a = e.Attribute(n); return a == null ? "" : new string(a.Value.Where(c => !char.IsControl(c)).ToArray()).Trim();
        }
        static string One(string s) { s = string.Join(" ", (s ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries)); return s.Length > MaxNews ? s.Substring(0, MaxNews).TrimEnd() + "..." : s; }

        public static Info Parse(XElement a)
        {
            Version v; string ver = Get(a, "version");
            if (!System.Version.TryParse(ver, out v) || v.Major > 99 || v.Minor > 999 || ver.Length > 16) return null;
            var i = new Info { Version = ver, Page = App.Site };
            Uri u;      // ссылку берём только на свой сайт или GitHub: подпись подпиской, но лишняя осторожность ничего не стоит
            if (Uri.TryCreate(Get(a, "page"), UriKind.Absolute, out u) && u.Scheme == "https" && (u.Host == "kdggold.com" || u.Host.EndsWith(".kdggold.com", StringComparison.Ordinal) || u.Host == "github.com")) i.Page = u.AbsoluteUri;
            i.Choco = Get(a, "choco") == "1"; i.Winget = Get(a, "winget") == "1";
            var news = a.Elements("news").ToList();
            XElement n = news.FirstOrDefault(x => Get(x, "lang") == Lang.Code) ?? news.FirstOrDefault(x => Get(x, "lang") == "en") ?? news.FirstOrDefault(x => Get(x, "lang") == "ru");
            if (n != null) i.News = One(n.Value);
            foreach (string[] k in Kinds)
            {
                XElement g = a.Elements("grow").FirstOrDefault(x => Get(x, "what") == k[0]); int c;
                if (g != null && int.TryParse(Get(g, "n"), out c) && c > 0 && c < 100000000) i.Grow.Add(new KeyValuePair<string, int>(k[0], c));
            }
            return i;
        }

        /// <summary>Строка для человека: версия, коротко что нового, на сколько выросли базы (только то, что выросло).</summary>
        public static string Text(Info i)
        {
            string s = Lang.F("Вышла версия {0}.", i.Version);
            if (i.News != "") s += " " + i.News;
            var g = i.Grow.Select(p => Lang.T(Kinds.First(k => k[0] == p.Key)[1]) + " +" + p.Value.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)).ToArray();
            if (g.Length > 0) s += " " + Lang.T("База выросла:") + " " + string.Join(Lang.Comma, g) + ".";
            string how = How(i); if (how != "") s += " " + Lang.F("Обновить командой: {0}", how);
            return s;
        }

        /// <summary>Поставлено из Chocolatey или winget: их команда обновления. Иначе пусто.</summary>
        public static string How(Info i)
        {
            string me = "";
            try { me = (System.Reflection.Assembly.GetEntryAssembly() ?? typeof(Updates).Assembly).Location.Replace('/', '\\'); } catch (Exception) { }
            if (me.IndexOf(@"\chocolatey\lib\kdg-gold-scanner\", StringComparison.OrdinalIgnoreCase) >= 0) return i != null && i.Choco ? "choco upgrade kdg-gold-scanner" : "";
            if (me.IndexOf(@"\WinGet\Packages\KDGGold.KDGGoldScanner", StringComparison.OrdinalIgnoreCase) >= 0) return i != null && i.Winget ? "winget upgrade KDGGold.KDGGoldScanner" : "";
            return "";
        }

        /// <summary>Проверка по нажатию: берёт app.xml и подпись к нему. Вызывать не из потока окна. Возвращает последние сведения (или null).</summary>
        public static Info Check()
        {
            // Человек сам нажал "Проверить обновления": это согласие на один запрос, даже если загрузка общей базы выключена
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string sig = Encoding.ASCII.GetString(Fetch(Url.Substring(0, Url.Length - 3) + "sig")).Trim();
            byte[] body = Fetch(Url);
            if (!People.Signed(body, sig)) throw new InvalidDataException(Lang.T("подпись файла не сошлась"));
            XDocument x;
            using (var m = new MemoryStream(body))
            using (XmlReader r = XmlReader.Create(m, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                x = XDocument.Load(r);
            if (x.Root.Name != "app") throw new InvalidDataException(Lang.T("не тот файл"));
            Offer(Parse(x.Root));
            return Latest;
        }

        static byte[] Fetch(string url)
        {
            var q = (HttpWebRequest)WebRequest.Create(url + "?t=" + DateTime.UtcNow.Ticks); q.Proxy = WebRequest.GetSystemWebProxy();
            q.Timeout = q.ReadWriteTimeout = 30000; q.UserAgent = "KDG"; q.AllowAutoRedirect = false;
            using (var a = (HttpWebResponse)q.GetResponse())
            using (Stream s = a.GetResponseStream())
            using (var m = new MemoryStream())
            {
                if (a.StatusCode != HttpStatusCode.OK) throw new InvalidDataException(Lang.F("сервер ответил {0}", (int)a.StatusCode));
                var buf = new byte[16384]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > MaxBytes) throw new InvalidDataException(Lang.T("файл слишком большой")); }
                return m.ToArray();
            }
        }
    }
}
