// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Расследование: дополнительные признаки (веб-страница, сертификат, SSH, особые порты, тип системы) и их сведение в один вывод.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace KdgNetScanner
{
    /// <summary>Что устройство показывает любому, кто зашёл на его страницу. Только чтение, ничего не вводим, входить не пробуем.</summary>
    public static class Web
    {
        class Answer { public string Head = "", Body = "", Cert = ""; }

        public static string Read(uint ip, ICollection<int> ports, Func<bool> stop)
        {
            return Read(ip, ports, stop, new ServiceCheck());
        }

        internal static string Read(uint ip, ICollection<int> ports, Func<bool> stop, ServiceCheck check)
        {
            var said = new List<string>();
            string host = Net.ToText(ip);
            int plain = new[] { 80, 8080, 5000 }.FirstOrDefault(ports.Contains);
            int tls = new[] { 443, 5001 }.FirstOrDefault(ports.Contains);
            var tried = new HashSet<int>();
            if (plain != 0) Page(host, plain, false, said, check, tried);
            if (tls != 0 && !stop() && !tried.Contains(tls) && !said.Any(x => x.StartsWith("сертификат"))) Page(host, tls, true, said, check, tried);
            foreach (int port in RemainingTls(ports, tried))
                if (!stop()) Fetch(host, port, true, null, check);
            if (ports.Contains(22) && !stop()) { string b = Banner(host); if (b != "") said.Add("SSH: " + b); }
            return string.Join("; ", said.Distinct().ToArray());
        }

        internal static IEnumerable<int> RemainingTls(ICollection<int> ports, HashSet<int> tried)
        {
            return new[] { 443, 5001, 8443 }.Where(p => ports.Contains(p) && !tried.Contains(p));
        }

        internal static bool Password(string head, string body)
        {
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            if (Regex.IsMatch(head, @"^HTTP/\S+\s+401\b", options) &&
                Regex.IsMatch(head, @"^WWW-Authenticate:[ \t]*(Basic|Digest)\b", options | RegexOptions.Multiline)) return true;
            if (!Regex.IsMatch(head, @"^HTTP/\S+\s+200\b", options)) return false;
            // Не принимаем за поле пароля комментарий, скрипт или текст другого атрибута.
            const string tags = @"<!--.*?-->|<script\b.*?</script\s*>|<input(?=\s)[^<>]{1,2048}>";
            const string attributes = @"""[^""]*""|'[^']*'|\stype\s*=\s*(?<pass>""password""|'password'|password(?=[\s/>]))";
            try
            {
                TimeSpan limit = TimeSpan.FromMilliseconds(100);
                foreach (Match tag in Regex.Matches(body, tags, options | RegexOptions.Singleline, limit))
                    if (tag.Value.StartsWith("<input", StringComparison.OrdinalIgnoreCase))
                        foreach (Match attr in Regex.Matches(tag.Value, attributes, options, limit))
                            if (attr.Groups["pass"].Success) return true;
            }
            catch (RegexMatchTimeoutException) { }
            return false;
        }

        static void Page(string host, int port, bool tls, List<string> said, ServiceCheck check, HashSet<int> tried)
        {
            string path = "/";
            for (int hop = 0; hop < 3; hop++)
            {
                if (tls) tried.Add(port);
                Answer a = Fetch(host, port, tls, path, check);
                if (a == null) return;
                if (!tls && Password(a.Head, a.Body)) check.Logins.Add(port);
                if (a.Cert != "") said.Add("сертификат: " + a.Cert);
                string server = Header(a.Head, "Server"), realm = Regex.Match(Header(a.Head, "WWW-Authenticate"), "realm=\"([^\"]{1,80})\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Groups[1].Value;
                if (server != "") said.Add("веб-сервер: " + Cut(server));
                if (realm.Trim() != "") said.Add("вход в: " + Cut(realm));
                Uri to;
                string loc = Header(a.Head, "Location");
                if (loc != "" && Uri.TryCreate(new Uri((tls ? "https" : "http") + "://" + host + ":" + port + path), loc, out to))
                {
                    if (to.Host != host || to.Scheme != "http" && to.Scheme != "https") return;      // отсылает к другому устройству: это уже не про него
                    tls = to.Scheme == "https"; port = to.Port; path = to.PathAndQuery;
                    continue;
                }
                string op = Regex.Match(a.Body, "var CfgMode = '([A-Za-z0-9_]{2,30})'", RegexOptions.CultureInvariant).Groups[1].Value;      // оптические терминалы Huawei: профиль оператора, который их выдал
                if (op != "") said.Add("профиль оператора: " + op);      // профиль сам по себе не доказывает, кто выдал роутер
                string t = Cut(WebUtility.HtmlDecode(Regex.Match(a.Body, "<title[^>]*>([^<]{1,300})</title>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Groups[1].Value));
                if (t != "" && !Regex.IsMatch(t, "^([1-5]\\d\\d\\b|moved|found|error|document|index|login|untitled|welcome to nginx)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) said.Add("страница: " + t);
                return;
            }
        }

        // Свой простой запрос, а не HttpWebRequest: сертификат у домашней техники почти всегда самодельный, и здесь мы его
        // не проверяем, а читаем. Общие настройки TLS программы при этом не ослабляются
        static Answer Fetch(string host, int port, bool tls, string path, ServiceCheck check)
        {
            try
            {
                using (var c = new TcpClient(AddressFamily.InterNetwork))
                using (new System.Threading.Timer(x => { try { c.Close(); } catch (Exception) { } }, null,
                    path == null ? 3000 : 9000, System.Threading.Timeout.Infinite))
                {
                    if (!Reached(c.BeginConnect(IPAddress.Parse(host), port, null, null)) || !c.Connected) return null;
                    c.ReceiveTimeout = c.SendTimeout = 2500;
                    var r = new Answer();
                    Stream s = c.GetStream();
                    if (tls)
                    {
                        var ssl = new SslStream(s, false, (o, cert, chain, e) => true);
#if LINUX
                        // чужой сертификат может содержать ссылку на издателя: в интернет за ней не ходим
                        ssl.AuthenticateAsClient(new SslClientAuthenticationOptions { TargetHost = host, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls11 | SslProtocols.Tls,
                            CertificateChainPolicy = new System.Security.Cryptography.X509Certificates.X509ChainPolicy { DisableCertificateDownloads = true, RevocationMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck } });
#else
                        ssl.AuthenticateAsClient(host, null, SslProtocols.Tls12 | SslProtocols.Tls11 | SslProtocols.Tls, false);
#endif
                        if (ssl.RemoteCertificate != null)
                        {
                            using (var cert = new X509Certificate2(ssl.RemoteCertificate))
                            {
                                check.Certificates[port] = new ServiceCheck.Certificate {
                                    UntilUtc = cert.NotAfter.ToUniversalTime(),
                                    SameIssuer = cert.SubjectName.RawData.SequenceEqual(cert.IssuerName.RawData)
                                };
                                if (path != null) r.Cert = CertName(cert.Subject);
                            }
                        }
                        if (path == null) return r;
                        s = ssl;
                    }
                    byte[] q = Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.0\r\nHost: " + host + "\r\nUser-Agent: KDG-NetScanner\r\nAccept: text/html\r\nConnection: close\r\n\r\n");
                    var b = new byte[65536]; int n = 0, got;
                    try
                    {
                        s.Write(q, 0, q.Length);
                        var sw = Stopwatch.StartNew();
                        while (n < b.Length && sw.ElapsedMilliseconds < 3500 && (got = s.Read(b, n, b.Length - n)) > 0) n += got;
                    }
                    catch (IOException) { }      // что успели прочитать, то и используем
                    string all = Encoding.UTF8.GetString(b, 0, n);
                    int e2 = all.IndexOf("\r\n\r\n");
                    r.Head = e2 < 0 ? all : all.Substring(0, e2); r.Body = e2 < 0 ? "" : all.Substring(e2);
                    return r;
                }
            }
            catch (SocketException) { return null; }
            catch (IOException) { return null; }
            catch (System.Security.Cryptography.CryptographicException) { return null; }
            catch (AuthenticationException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public static string CertName(string subject)
        {
            var parts = new List<string>();
            foreach (string key in new[] { "CN", "O" })
            {
                string v = Regex.Match(subject, "(?:^|, )" + key + "=(\"[^\"]*\"|[^,]*)").Groups[1].Value.Trim('"', ' ');
                v = Cut(Regex.Replace(v, "\\s*\\bSN-?\\w+", ""));                  // серийный номер не храним
                if (key == "O" && Regex.IsMatch(v, "^(default company( ltd)?|internet widgits pty ltd|my company|company|organization|organisation|none|unknown|unspecified|example|acme|test|n/?a|-+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) v = "";      // заглушка из образца самодельного сертификата: это не марка
                if (v != "" && v != "localhost" && !Regex.IsMatch(v, "^[\\d.]+$") && !parts.Contains(v)) parts.Add(v);
            }
            return string.Join(", ", parts.ToArray());
        }

        static bool Reached(IAsyncResult ar) { bool ok = ar.AsyncWaitHandle.WaitOne(2000); if (ok) ar.AsyncWaitHandle.Close(); return ok; }
        static string Banner(string host)
        {
            try
            {
                using (var c = new TcpClient(AddressFamily.InterNetwork))
                {
                    if (!Reached(c.BeginConnect(IPAddress.Parse(host), 22, null, null)) || !c.Connected) return "";
                    c.ReceiveTimeout = 2000;
                    var b = new byte[255];
                    int n = c.GetStream().Read(b, 0, b.Length);
                    Match m = Regex.Match(Encoding.ASCII.GetString(b, 0, n), "^SSH-[\\d.]+-([^\\r\\n]+)");
                    return m.Success ? Cut(m.Groups[1].Value) : "";
                }
            }
            catch (SocketException) { return ""; }
            catch (IOException) { return ""; }
            catch (InvalidOperationException) { return ""; }
        }

        static string Header(string head, string name)
        {
            return Regex.Match(head, "^" + name + ":[ \\t]*([^\\r\\n]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline).Groups[1].Value.Trim();
        }

        static string Cut(string s)
        {
            s = Regex.Replace(new string((s ?? "").Select(c => char.IsControl(c) || c == ';' ? ' ' : c).ToArray()), "\\s+", " ").Trim();
            return Names.Tidy(s, 80);
        }
    }

    public class Clue { public string From = "", Text = "", Means = ""; }

    /// <summary>
    /// Сводит признаки. Каждый источник рассматривается отдельно, как будто других нет, и смотрим, сходятся ли выводы.
    /// Процентов не даём: посчитать их честно не по чему.
    /// </summary>
    public class Case
    {
        public readonly List<Clue> Clues = new List<Clue>();
        public string Guess = "", Level = "";
        public List<Clue> For = new List<Clue>(), Against = new List<Clue>();

        public static readonly int[] OddPorts = { 21, 23, 135, 548, 1883, 2049, 5060, 5555, 5900, 6053, 6668, 7547, 8123, 8291, 9999, 32400, 34567, 37777, 54921, 55443 };
        static readonly Dictionary<int, string> OddNames = new Dictionary<int, string>
        {
            { 21, "FTP" }, { 23, "Telnet" }, { 135, "служба Windows" }, { 548, "папки Apple" }, { 1883, "умный дом MQTT" }, { 2049, "папки NFS" }, { 5060, "телефония SIP" }, { 5555, "отладка Android" },
            { 5900, "удалённый экран VNC" }, { 6053, "ESPHome" }, { 6668, "Tuya" }, { 7547, "управление провайдера" }, { 8123, "Home Assistant" }, { 8291, "MikroTik" }, { 9999, "розетки TP-Link Kasa" },
            { 32400, "Plex" }, { 34567, "видеонаблюдение XMeye" }, { 37777, "видеонаблюдение Dahua" }, { 54921, "сканер Brother" }, { 55443, "лампы Yeelight" },
            { 80, "веб" }, { 443, "веб" }, { 8080, "веб" }, { 22, "SSH" }, { 445, "папки Windows" }, { 3389, "удалённый рабочий стол" }, { 9100, "печать" }, { 515, "печать" }, { 554, "видео" }, { 62078, "iPhone, iPad" },
            { 5000, "веб" }, { 5001, "веб" }, { 1255, "Denon HEOS" }, { 1400, "Sonos" }, { 7000, "AirPlay" }, { 11000, "BluOS" }, { 59152, "Linkplay" }, { 1925, "Philips TV" }, { 3000, "LG TV" }, { 3001, "LG TV" },
            { 6466, "Android TV" }, { 8001, "Samsung TV" }, { 8002, "Samsung TV" }, { 8009, "Chromecast" }, { 8060, "Roku" }, { 36669, "Hisense VIDAA" }
        };
        /// <summary>Служба Bonjour и порт, который означает то же самое.</summary>
        public static readonly Dictionary<string, int> SamePort = new Dictionary<string, int> { { "_googlecast", 8009 }, { "_airplay", 7000 }, { "_raop", 7000 }, { "_androidtvremote2", 6466 }, { "_sonos", 1400 } };

        public static string ByOdd(ICollection<int> p)
        {
            if (p.Contains(37777) || p.Contains(34567)) return "камера или видеорегистратор";
            if (p.Contains(8291)) return "роутер или точка Wi-Fi";
            if (p.Contains(55443)) return "умный свет";
            if (p.Contains(6668) || p.Contains(6053) || p.Contains(9999)) return "устройство умного дома";
            if (p.Contains(54921)) return "принтер";
            if (p.Contains(8123)) return "сервер умного дома";
            if (p.Contains(32400)) return "домашний сервер";
            if (p.Contains(135)) return "компьютер с Windows";
            if (p.Contains(5060)) return "похоже на IP-телефон";
            if (p.Contains(5555)) return "похоже на ТВ-приставку";
            return "";
        }

        void Add(string from, string text, Device only)
        {
            if (text != "") Clues.Add(new Clue { From = from, Text = text, Means = only == null ? "" : Kind.Guess(only) });
        }

        public Case(Device d)
        {
            Guess = Kind.Guess(d); bool asked = Kind.Unproven(d, Kind.FromBase(d, Guess));      // модель общей базы под вопросом: вид может быть точным, а вся строка - нет
            string v = d.Vendor;
            if (Guess == "этот компьютер" || Guess == "роутер" && Kind.IsGateway(d))      // роутер не на адресе шлюза (Synology по модели) - по своим признакам (Джон 227 Р4)
            {
                Level = asked ? "вероятно" : "точно";
                Clues.Add(new Clue { From = "Место в сети", Text = Guess == "роутер" ? "через него этот компьютер выходит в интернет" : "адрес этого компьютера", Means = Guess });
                For.Add(Clues[0]);
            }
            bool exact = Level != "";
            Add("Имя в сети", d.HostName, new Device { HostName = d.HostName });
            Add("В файле hosts этого компьютера", Names.InHosts(d.Ip), null);
            Add("Само называет себя", d.SwitchDescription, new Device { SwitchDescription = d.SwitchDescription });
            Add("Само называет себя", d.Says, new Device { Says = d.Says });
            if (d.SaysModel != "") Add("Откуда модель", Evidence.Origin(d.SaysFrom), null);      // 1.39 A3
            if (d.SaysAlso != "" || d.MacDispute != "") Add("Устройство называет разные модели", d.SaysAlso != "" ? d.SaysAlso : d.MacDispute, null);
            if (d.SaysTable != "") Add("По таблице сообщества", d.SaysTable, null);      // 1.39 A4: только показ
            if (Kind.IsRandom(d.Mac)) Clues.Add(new Clue { From = "MAC-адрес", Text = "случайный: так прячутся от слежки телефоны, планшеты, иногда ноутбуки", Means = "похоже на смартфон/планшет" });
            else Add("Производитель по MAC", v, new Device { Mac = d.Mac });
            var mine = new HashSet<int>(d.Services.Where(SamePort.ContainsKey).Select(x => SamePort[x]));
            Add("Объявленные умения", Kind.Can(d), new Device { Services = d.Services, TvPorts = mine.ToList() });
            Add("Страница и службы", d.Web, new Device { Web = d.Web });
            List<int> tv = d.TvPorts.Where(x => !mine.Contains(x)).ToList();
            Add("Открытые порты", string.Join(", ", d.Ports.Concat(tv).Concat(d.Odd).Distinct().OrderBy(x => x).Select(x => OddNames.ContainsKey(x) ? x + " (" + OddNames[x] + ")" : x.ToString()).ToArray()),
                new Device { Ports = d.Ports, TvPorts = tv, Odd = d.Odd });
            Add("Запрос адреса (DHCP)", d.Dhcp, new Device { Dhcp = d.Dhcp });
            Hit lib = Library.Find(d); Clue people = null;
            // Общая база - только пояснение: в счёт уверенности не идёт (её совпадение опирается на те же службы и порты, что уже учтены выше)
            if (lib != null && lib.Source == People.Source) people = new Clue { From = "Общая база KDG", Text = lib.From == Near.From ? Near.From : "ответы людей из разных сетей", Means = lib.Text.Replace("возможно, ", "") };
            else if (lib != null) Clues.Add(new Clue { From = "Открытая база", Text = lib.Source + ", " + lib.From, Means = lib.Weak ? "похоже на: " + lib.Text.Replace("возможно, ", "") : lib.Text });
            if (d.BlueName != "") Clues.Add(new Clue { From = "Bluetooth", Text = d.BlueAt != DateTime.MinValue && (DateTime.Now - d.BlueAt).TotalHours > 1 ? "раньше рядом было слышно \"" + d.BlueName + "\" (" + Dates.Full(d.BlueAt) + "), вероятно, это же устройство" : "рядом слышно \"" + d.BlueName + "\", вероятно, это же устройство", Means = d.BlueGuess });
            if (d.Ttl > 0) Clues.Add(new Clue { From = "Тип системы", Text = d.Ttl <= 64 ? "Linux, Android или Apple: так отвечает и почти вся бытовая техника" : d.Ttl <= 128 ? "так отвечает Windows" : "так отвечает сетевое оборудование и простая умная техника", Means = d.Ttl > 64 && d.Ttl <= 128 ? "компьютер с Windows" : "" });
            string l = Kind.Link(d);
            if (l != "") Clues.Add(new Clue { From = "Подключение", Text = (l == "кабель" ? "кабелем" : "по Wi-Fi") + (d.Lag.Length < 8 || !d.Online ? "" : ", обычный отклик " + Lang.Num(d.Lag[d.Lag.Length / 4], "0.0") + " мс") });

            HashSet<string> me = Family(Guess);
            if (me.Count > 0)
                foreach (Clue c in Clues)
                {
                    HashSet<string> f = Family(c.Means);
                    if (f.Count == 0 || For.Contains(c)) continue;
                    if (f.Overlaps(me)) For.Add(c); else if (!c.Means.StartsWith("похоже") && !exact) Against.Add(c);
                }
            if (people != null) Clues.Add(people);
            if (exact) return;
            int firm = For.Count(c => !c.Means.StartsWith("похоже"));
            bool weak = Guess.StartsWith("похоже") || Guess.StartsWith("есть ");
            int sure; Known k = Base.Find(d, out sure); if (k != null && k.Text == "") { k = null; sure = 0; }      // "Другое" ничего не называет
            if (k != null) Clues.Add(new Clue { From = "Своя база", Text = k.Text + (sure == 2 ? ": так ответили на другом вашем ПК" : sure == 1 ? ": такая же модель уже подтверждена" : ": у неё такие же порты и производитель, но это может быть и другая модель") });
            Level = d.Told ? "подтверждено вами" : sure == 2 ? "подтверждено на другом вашем ПК" : sure == 1 ? "такая же модель уже подтверждена" : asked ? "вероятно" : Kind.Reported(d, Guess, lib) ? "точно" : Guess == "" ? "" : weak || me.Count > 0 && firm == 0 ? "предположительно" : firm >= 2 && Against.Count == 0 ? "почти наверняка" : "вероятно";
        }

        /// <summary>К какому роду техники относится догадка. Пусто - род не назван ("техника Samsung").</summary>
        static HashSet<string> Family(string g)
        {
            var f = new HashSet<string>();
            Action<string, string[]> put = (name, words) => { if (words.Any(w => g.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) f.Add(name); };
            put("тв", new[] { "телевизор", "ТВ-приставк", "Apple TV", "Roku" });
            put("звук", new[] { "колонк", "аудио", "радио", "ресивер", "звуковой", "музыкальн", "саундбар", "наушники" });
            put("телефон", new[] { "iPhone", "iPad", "смартфон" });
            put("игры", new[] { "PlayStation", "Xbox", "Nintendo", "Steam Deck" });
            put("пк", new[] { "компьютер", "Surface", "NAS-хранилище", "сервер", "виртуальная", "Raspberry" });
            put("сеть", new[] { "роутер", "точка Wi-Fi", "сетевое оборудование" });
            put("печать", new[] { "принтер" });
            put("камера", new[] { "камера", "видеорегистратор" });
            put("kvm", new[] { "KVM" });
            put("часы", new[] { "часы" });
            put("ip-тел", new[] { "IP-телефон" });
            put("дом", new[] { "бытов", "кухонная", "климатическая", "умное устройство", "умного дома", "умный свет", "кондиционер", "холодильник", "пылесос", "машина", "термостат", "садовая", "весы" });
            if (g.Contains("виртуальная машина")) f.Remove("дом");
            return f;
        }

        static string Low(string s) { return s.StartsWith("MAC") || s.StartsWith("Bluetooth") ? s : char.ToLowerInvariant(s[0]) + s.Substring(1); }

        public string Summary()
        {
            if (Level == "" || Level == "точно") return "";
            string s = "Уверенность: " + Level + ".";
            if (For.Count > 0) s += " Сходится: " + string.Join(", ", For.Select(c => Low(c.From)).ToArray()) + ".";
            foreach (Clue c in Against) s += "\nНо есть и другой признак: " + Low(c.From) + " говорит, что это " + c.Means + ".";
            return s;
        }
    }
}
