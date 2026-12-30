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
        public static string Url { get { Uri u; return Override != "" && Uri.TryCreate(Override, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http") && u.UserInfo == "" && u.Query == "" && u.Fragment == "" && u.AbsolutePath.EndsWith("/app.xml", StringComparison.Ordinal) ? u.AbsoluteUri : new Uri(new Uri(App.ShareTo), "app.xml").AbsoluteUri; } }
        const int MaxBytes = 64 * 1024, MaxNews = 400;

        public class Info
        {
            public string Version = "", Page = ""; public bool Choco, Winget;
            public Dictionary<string, string> NewsBy = new Dictionary<string, string>();      // 1.39 (Джон 152): все языки - при смене языка новость тоже меняется
            public string News { get { string s; return NewsBy.TryGetValue(Lang.Code, out s) || NewsBy.TryGetValue("en", out s) || NewsBy.TryGetValue("ru", out s) ? s : ""; } }      // каталог уже раздаёт эту версию: только тогда подсказываем его команду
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
        static void Offer(Info i)
        {
            if (i == null) return;
            lock (gate)
            {
                if (latest != null && V(i.Version) == V(latest.Version)) { i.Choco |= latest.Choco; i.Winget |= latest.Winget; }      // 1.39 (Джон 152): то же извещение с появившимся флагом каталога не теряется, флаг не снимается
                if (latest == null || V(i.Version) >= V(latest.Version)) latest = i;
            }
        }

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
            if (Uri.TryCreate(Get(a, "page"), UriKind.Absolute, out u) && OurPage(u)) i.Page = u.AbsoluteUri;
            i.Choco = Get(a, "choco") == "1"; i.Winget = Get(a, "winget") == "1";
            foreach (XElement n in a.Elements("news").Take(40)) { string l = Get(n, "lang"); if (l.Length > 0 && l.Length <= 5 && !i.NewsBy.ContainsKey(l)) i.NewsBy[l] = One(n.Value); }
            foreach (string[] k in Kinds)
            {
                XElement g = a.Elements("grow").FirstOrDefault(x => Get(x, "what") == k[0]); int c;
                if (g != null && int.TryParse(Get(g, "n"), out c) && c > 0 && c < 100000000) i.Grow.Add(new KeyValuePair<string, int>(k[0], c));
            }
            return i;
        }

        /// <summary>1.39 (Джон 152): страница программы - только сам сайт (kdggold.com, www.kdggold.com) или её репозиторий на GitHub, https, обычный порт, без входа.</summary>
        public static bool OurPage(Uri u)
        {
            if (u == null || u.Scheme != "https" || !u.IsDefaultPort || u.UserInfo != "") return false;
            if (u.Host == "kdggold.com" || u.Host == "www.kdggold.com") return true;
            return u.Host == "github.com" && (u.AbsolutePath.Equals(Repo, StringComparison.OrdinalIgnoreCase) || u.AbsolutePath.StartsWith(Repo + "/", StringComparison.OrdinalIgnoreCase));
        }
        const string Repo = "/MBCY65/KDG-Gold-Scanner";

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
            string from = Package(me, Environment.GetEnvironmentVariable("ChocolateyInstall"));
            if (from == "choco") return i != null && i.Choco ? "choco upgrade kdg-gold-scanner" : "";
            if (from == "winget") return i != null && i.Winget ? "winget upgrade KDGGold.KDGGoldScanner" : "";
            return "";
        }
        /// <summary>1.39 (Джон 152): чей пакет - по целым частям пути, а не по подстроке. choco - папка lib\kdg-gold-scanner прямо в корне Chocolatey
        /// (ChocolateyInstall или папка chocolatey); winget - папка пакета KDGGold.KDGGoldScanner_... прямо в WinGet\Packages. Иначе пусто.</summary>
        internal static string Package(string exe, string chocoRoot)
        {
            string[] p = (exe ?? "").Replace('/', '\\').Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries); StringComparer c = StringComparer.OrdinalIgnoreCase;
            string root = (chocoRoot ?? "").Replace('/', '\\').TrimEnd('\\');
            for (int k = 1; k + 2 < p.Length; k++)
                if (c.Equals(p[k], "lib") && c.Equals(p[k + 1], "kdg-gold-scanner") && (c.Equals(p[k - 1], "chocolatey") || root != "" && c.Equals(string.Join("\\", p, 0, k), root))) return "choco";
            for (int k = 1; k + 2 < p.Length; k++)
                if (c.Equals(p[k - 1], "WinGet") && c.Equals(p[k], "Packages") && p[k + 1].StartsWith("KDGGold.KDGGoldScanner_", StringComparison.OrdinalIgnoreCase)) return "winget";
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
            Info got = x.Root.Name == "app" ? Parse(x.Root) : null;
            if (got == null) throw new InvalidDataException(Lang.T("не тот файл"));      // 1.39 (Джон 152): испорченная версия - ошибка, а не "у вас последняя версия"
            Offer(got);
            return Latest;
        }

        /// <summary>1.39: ошибка сети своими словами на языке программы (текст .NET без языкового пакета - английский).</summary>
        public static string Why(WebException ex)
        {
            var a = ex == null ? null : ex.Response as HttpWebResponse;
            if (a != null) return Lang.F("сервер ответил {0}", (int)a.StatusCode);
#if !LINUX
            // Windows 7 без обновлений: нет TLS 1.2 (SecureChannelFailure) или свежих корневых сертификатов, либо неверные дата и время (TrustFailure)
            if (ex != null && ex.Status == WebExceptionStatus.SecureChannelFailure) return Lang.T("нет защищённого соединения (TLS 1.2): установите обновления Windows");
            if (ex != null && ex.Status == WebExceptionStatus.TrustFailure) return Lang.T("сертификат сервера не прошёл проверку: проверьте дату и время и установите обновления Windows");
#endif
            return Lang.T(ex != null && ex.Status == WebExceptionStatus.Timeout ? "сервер не ответил вовремя" : "нет связи с сервером");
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
