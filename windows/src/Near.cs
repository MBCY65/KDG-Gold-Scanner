// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Названо на другом компьютере этой сети: сканер спрашивает наш сервер о своих неузнанных устройствах (начало MAC, порты, службы),
// сервер отвечает моделями, которые с этого же внешнего адреса уже назвали люди, помогающие базе. Только помощникам (по талону).
// За одним адресом бывают разные люди (провайдер, гостиница, офис), поэтому чужое название никогда не встаёт само: только вопрос "Да или нет".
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
    public static class Near
    {
        /// <summary>Адрес рядом с приёмником ответов: тот же сервер.</summary>
        public static string Url(string share) { Uri u; return Uri.TryCreate(share, UriKind.Absolute, out u) ? new Uri(u, "near.php").AbsoluteUri : ""; }
        public const string From = "названо на другом компьютере этой сети";
        /// <summary>Обмен через сервер (Тим 22.12: через интернет не нужен, будет местный обмен между сканерами). Выключен: ни вопроса о согласии, ни метки, ни обращений к near.php.</summary>
        public static bool Enabled = false;
        const int MaxAsk = 50, MaxBytes = 256 * 1024;
        static readonly object gate = new object();
        static Dictionary<string, List<string[]>> got = new Dictionary<string, List<string[]>>();      // начало MAC -> записи: вид, марка, модель, начало MAC, порты, службы
        static DateTime asked = DateTime.MinValue, received = DateTime.MinValue; static bool loaded; static int turn;      // asked - последняя попытка спросить, received - когда пришёл ответ в got      // turn меняется при смене сети и отказе: поздний ответ сервера тогда выбрасываем
        /// <summary>Обмен включён: человек помогает базе и знает о нём. Выключен - ничего не показываем.</summary>
        public static bool On;
        // Сеть для обмена - это роутер (его отпечаток Tag): свой файл и своя память на каждый роутер. Без роутера обмена нет: ничего не показываем и не спрашиваем
        static string FileName { get { return Path.Combine(Place.Dir, "near_" + Tag.Substring(0, 16) + ".xml"); } }
        /// <summary>Сменилась сеть, роутер ещё не известен: всё о прежней забыть. Начатая проверка роутера больше не наша.</summary>
        public static void Reset() { lock (gate) { check++; checking = 0; Publish(""); home = null; epoch++; confirmed = ""; pass++; startTag = ""; midTag = null; spoiled = closing = false; finalCheck = 0; } Library.Forget(); }      // начатый проход продолжается уже как проход новой сети: увиденное до сброса к ней не относится
        /// <summary>Роутер проверяется (идёт запрос ARP): пока не закончили, обмена нет - ни подсказок, ни вопросов, ни метки в ответах. Возвращает номер проверки.</summary>
        public static int Begin() { int n; lock (gate) { checking = n = ++check; checkPass = pass; finalCheck = closing && !open ? n : 0; } Library.Forget(); return n; }      // подсказки в памяти библиотеки - тоже прочь
        /// <summary>Проверка роутера закончена: mac - что ответил шлюз (null - не ответил), mine - MAC своих карт, net - сеть, в которой проверяли.
        /// Новая метка, сеть и снятие проверки - одним шагом под замком: между ними никто не увидит старую метку как действующую.
        /// Другой роутер - новая эпоха: строки прежней сети (та же адресация) выпадают из обмена, пока их не увидят снова.
        /// Шлюз не ответил - метки нет, но эпоха прежняя: вернулся тот же роутер - отметки устройств снова действуют.
        /// Итоговая проверка закрытого прохода (после Close) отмечает его устройства, если роутер весь проход был один (см. Open). true - отметила: можно спрашивать сервер.</summary>
        public static bool Done(int n, string mac, ICollection<string> mine, Adapter net, IEnumerable<Device> all)
        {
            byte[] m = Net.ParseMac(mac ?? "");
            bool ok = m != null && m.Length == 6 && (m[0] & 1) == 0 && m.Any(x => x != 0) && !mine.Contains(BitConverter.ToString(m)) && net != null;      // только обычный MAC чужого устройства: не общий, не групповой, не свой
            string t = ok ? TagOf(m) : ""; bool stamped = false;
            lock (gate)
            {
                if (n != check) return false;
                checking = 0; Publish(t); home = t == "" ? null : net;
                if (t != "" && t != confirmed) { confirmed = t; epoch++; }
                if (checkPass == pass)
                {
                    if (n == finalCheck)
                    {
                        closing = false; finalCheck = 0;
                        if (t != "" && !spoiled && (midTag == null || midTag == t))
                        {
                            if (all != null) foreach (Device d in all) if (d.SeenPass == pass && (startTag == t || d.SeenChecked)) d.NearEpoch = epoch;
                            stamped = true;
                        }
                    }
                    else if (open && t != "")
                    {
                        if (midTag != null && midTag != t) spoiled = true;      // роутер сменился посреди прохода: чьи ответы из какой сети, неизвестно; другой, чем в начале, - в обмен только ответившие после этой проверки
                        else if (midTag == null) { midTag = t; midAt = DateTime.UtcNow; }
                    }
                }
            }
            Library.Forget(); return stamped;
        }
        /// <summary>Начался проход (полное сканирование или обход наблюдения - с самого начала, до первых опросов). Принадлежность сети устройства
        /// получают только в конце прохода, после итоговой проверки роутера, начатой уже после последнего ответа (Close, затем Begin/Done):
        /// роутер в начале прохода (последний подтверждённый) и в конце должен быть один и тот же. Если роутер в начале неизвестен (первый проход
        /// после запуска или смены сети), в обмен идут только устройства, ответившие после проверки роутера внутри прохода.</summary>
        public static void Open() { lock (gate) { pass++; open = true; closing = spoiled = false; startTag = confirmed; midTag = null; finalCheck = 0; } }
        /// <summary>Проход кончился. stopped - остановлен: его устройства не отмечаются вовсе. true - нужна итоговая проверка роутера (Begin, Done).</summary>
        public static bool Close(bool stopped) { lock (gate) { if (!open) return false; open = false; closing = !stopped; return closing; } }
        /// <summary>Устройство ответило в открытом проходе. Вне прохода (F3, карточка) ничего не отмечает. Звать из потока окна.</summary>
        public static void Seen(Device d) { lock (gate) { if (!open) return; d.SeenPass = pass; d.SeenChecked = midTag != null && DateTime.UtcNow - midAt >= Settle; } }      // ответ ARP мог прийти раньше, а до окна дойти после ожидания ping: только с запасом
        /// <summary>У строки сменился MAC или адрес (слияние с другой копией программы): прежнее подтверждение сети ей больше не принадлежит.</summary>
        public static void Unsee(Device d) { lock (gate) { d.NearEpoch = d.SeenPass = -1; d.SeenChecked = false; } }
        static int pass, checkPass, finalCheck, epoch; static bool open, closing, spoiled; static string confirmed = "", startTag = "", midTag; static DateTime midAt;
        public static TimeSpan Settle = TimeSpan.FromSeconds(3);      // дольше ожидания ping после ARP (1 с) и очереди окна
        public static bool Checking { get { lock (gate) return checking != 0; } }
        static int check, checking;
        static Adapter home;      // сеть, в которой проверен роутер: только её устройства участвуют в обмене
        static bool Inside(Device d) { lock (gate) return home != null && Tag != "" && Tag == confirmed && d.NearEpoch == epoch && d.CanShare && home.Contains(d.Ip); }      // видели при этом роутере, в его сети
        static bool FreshLocked { get { return DateTime.UtcNow - received <= TimeSpan.FromDays(30) && received <= DateTime.UtcNow.AddMinutes(5); } }
        /// <summary>Для ключа памяти библиотеки: ответ сервера ещё не устарел (иначе запомненные подсказки пора забыть).</summary>
        public static bool Fresh { get { Load(); lock (gate) return FreshLocked; } }      // сначала прочитать файл ответа: иначе ключ памяти библиотеки получит прежнюю свежесть
        static bool swept;
        /// <summary>Раз за запуск: убрать сохранённые ответы всех сетей старше 30 дней (в сети, куда не вернулись, файл иначе остался бы).</summary>
        public static void Sweep()
        {
            if (swept) return; swept = true;
            try { if (Directory.Exists(Place.Dir)) foreach (string f in Directory.GetFiles(Place.Dir, "near_*.xml").Concat(Directory.GetFiles(Place.Dir, "near_*.tmp"))) if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromDays(f.EndsWith(".tmp") ? 1 : 30)) File.Delete(f); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        /// <summary>Метка сети для сервера: отпечаток MAC роутера (сам MAC не уходит). Соседи по общему внешнему адресу (гостиница, провайдер) за другим роутером - другая сеть.</summary>
        public static string Tag { get; private set; }
        static Near() { Tag = ""; }
        /// <summary>Метка, которую можно отправить сейчас: человек согласился на обмен (Share.Near) и роутер не проверяется. Талона для отправки не нужно. "" - нельзя.</summary>
        public static string Usable { get { lock (gate) return Share.Near && checking == 0 ? Tag : ""; } }
        /// <summary>Метка для ответа об этом устройстве: оно из сети, где проверен роутер, и его можно отправлять. "" - без метки.</summary>
        public static string TagFor(Device d) { string t = Usable; lock (gate) return t != "" && d != null && Inside(d) ? t + "@" + epoch : ""; }      // метка с эпохой: A - B - A за время ввода её погасит
        /// <summary>Метка из TagFor, если она ещё действует (та же сеть и та же эпоха, роутер не проверяется), иначе "". Для отправки.</summary>
        public static string Valid(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return ""; int i = tag.LastIndexOf('@'); int e; if (i <= 0 || !int.TryParse(tag.Substring(i + 1), out e)) return "";
            string t = tag.Substring(0, i), u = Usable; lock (gate) return t == u && e == epoch ? t : "";
        }
        static string TagOf(byte[] m) { using (var s = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(s.ComputeHash(Encoding.UTF8.GetBytes("kdg-near-router|" + BitConverter.ToString(m)))).Replace("-", "").Substring(0, 32).ToLowerInvariant(); }
        static bool Publish(string t)      // звать под замком gate
        {
            if (t == Tag) return false;
            Tag = t; got = new Dictionary<string, List<string[]>>(); asked = received = DateTime.MinValue; loaded = false; turn++; return true;      // другой роутер - другая сеть
        }
        /// <summary>Роутер известен сразу (испытания): метка по MAC, сеть - net.</summary>
        public static void Router(string mac, Adapter net = null, IEnumerable<Device> all = null)      // all - устройства, увиденные при этом роутере
        {
            Sweep(); byte[] m = Net.ParseMac(mac ?? ""); string t = m != null && m.Any(x => x != 0) ? TagOf(m) : ""; bool ch;
            lock (gate)
            {
                ch = Publish(t); if (ch || net != null) home = t == "" ? null : net;
                if (t != "" && t != confirmed) { confirmed = t; epoch++; }
                if (t != "" && all != null) foreach (Device d in all) d.NearEpoch = epoch;
                open = closing = false;
            }
            if (ch) Library.Forget();
        }
        /// <summary>Номер поколения: меняется со сменой роутера и отказом. Ответ на вопрос прежнего поколения выбрасывается.</summary>
        public static int Turn { get { lock (gate) return turn; } }

        /// <summary>Спрашивать не чаще раза в 30 минут (сервер даёт 48 вопросов в сутки с адреса): соседи называют устройства не каждую минуту.</summary>
        public static bool Due { get { Load(); lock (gate) { DateTime last = asked, t; if (tried.TryGetValue(Tag, out t) && t > last) last = t; return DateTime.UtcNow - last > TimeSpan.FromMinutes(30) || last > DateTime.UtcNow.AddHours(3); } } }      // время в будущем больше паузы - часы перевели
        static readonly Dictionary<string, DateTime> tried = new Dictionary<string, DateTime>();      // метка -> последняя попытка (после 429 - на 90 минут вперёд): не теряется при смене и возврате роутера

        static string Oui(Device d)
        {
            byte[] mac = Net.ParseMac(d.Mac);
            return mac == null || Kind.IsRandom(d.Mac) || Kind.IsVirtual(d.Mac) ? "" : BitConverter.ToString(mac, 0, 3).Replace("-", "");
        }
        static string Ports(Device d) { return string.Join(",", d.Ports.Concat(d.TvPorts).Distinct().OrderBy(x => x).Select(x => x.ToString()).ToArray()); }
        static string Can(Device d) { return string.Join(",", d.Services.Where(Share.Known).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray()); }

        /// <summary>Вопрос о неузнанных устройствах: только начала MAC, без портов и служб (их сверяет сам сканер). null - спрашивать не о чем. Звать в потоке окна.</summary>
        public static string Question(IEnumerable<Device> all)
        {
            string tag = Tag; if (tag == "" || !On || Checking) return null;
            var seen = new HashSet<string>(); var e = new XElement("ask", new XAttribute("version", 1), new XAttribute("app", App.Version), new XAttribute("near", tag));
            foreach (Device d in all)
            {
                if (d.Answered || !d.Online || !Inside(d)) continue; string oui = Oui(d); if (oui == "") continue;
                Hit h = Library.Find(d); if (h != null && !h.Weak && h.From != From) continue;      // уже узнано точно
                if (!seen.Add(oui)) continue;
                e.Add(new XElement("d", new XAttribute("oui", oui)));
                if (seen.Count >= MaxAsk) break;
            }
            return seen.Count == 0 ? null : e.ToString(SaveOptions.DisableFormatting);
        }

        /// <summary>Спросить сервер. true - ответ пришёл и записан. Звать не из потока окна.</summary>
        public static bool Ask(string url, string body, string pass, int was)      // was - Turn в момент составления вопроса
        {
            string tag; lock (gate) { if (was != turn || checking != 0) return false; asked = DateTime.UtcNow; tag = Tag; if (tag != "") tried[tag] = asked; }      // роутер снова проверяется - вопрос подождёт
            if (body == null || pass == "" || !On || !Share.Allowed(url)) return false;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var q = (HttpWebRequest)WebRequest.Create(url); q.Proxy = WebRequest.GetSystemWebProxy();
            q.Method = "POST"; q.ContentType = "application/xml; charset=utf-8"; q.UserAgent = "KDG"; q.Timeout = q.ReadWriteTimeout = 20000; q.AllowAutoRedirect = false; q.Headers["X-KDG-Pass"] = pass;
            byte[] b = Encoding.UTF8.GetBytes(body); q.ContentLength = b.Length;
            byte[] answer;
            try
            {
                using (Stream s = q.GetRequestStream()) s.Write(b, 0, b.Length);
                using (var a = (HttpWebResponse)q.GetResponse())
                using (Stream s = a.GetResponseStream())
                using (var m = new MemoryStream())
                {
                    if (a.StatusCode != HttpStatusCode.OK || a.Headers["X-KDG"] != "near") return false;      // 200 без отметки - не наш сервер
                    var buf = new byte[16384]; int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > MaxBytes) return false; }
                    answer = m.ToArray();
                }
            }
            catch (WebException ex)
            {
                var hr = ex.Response as HttpWebResponse;
                if (hr != null && (int)hr.StatusCode == 429 && tag != "") lock (gate) tried[tag] = DateTime.UtcNow.AddMinutes(90);      // сервер просит реже: следующая попытка через два часа
                if (ex.Response != null) ex.Response.Close(); return false;
            }
            catch (IOException) { return false; }
            Dictionary<string, List<string[]>> l = Read(answer); if (l == null) return false;
            lock (gate) { if (was != turn || !On) return false; got = l; received = DateTime.UtcNow; Save(answer); }      // пока ждали, сменилась сеть или человек отказался
            Library.Forget(); return true;
        }

        /// <summary>Разбор ответа сервера: только правильные записи. null - ответ испорчен.</summary>
        static Dictionary<string, List<string[]>> Read(byte[] data)
        {
            try
            {
                XElement x;
                using (var r = XmlReader.Create(new MemoryStream(data), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes })) x = XElement.Load(r);
                if (x.Name != "near" || (string)x.Attribute("version") != "1") return null;
                var l = new Dictionary<string, List<string[]>>();
                foreach (XElement m in x.Elements("m").Take(MaxAsk * 5))
                {
                    string[] row = { A(m, "what", 40), A(m, "brand", 40), A(m, "model", 60), A(m, "oui", 6), A(m, "ports", 600), A(m, "can", 1300) };
                    if (row.Take(4).Any(v => v == null || v == "") || row[4] == null || row[5] == null) continue;
                    if (!row[3].All(Uri.IsHexDigit) || row[3].Length != 6 || row[4] != "" && !row[4].Split(',').All(p => { int n; return int.TryParse(p, out n) && n > 0 && n < 65536; })) continue;
                    if (row[5] != "" && !row[5].Split(',').All(Share.Known)) continue;
                    row[3] = row[3].ToUpperInvariant(); List<string[]> o; if (!l.TryGetValue(row[3], out o)) l[row[3]] = o = new List<string[]>(); o.Add(row);
                }
                return l;
            }
            catch (XmlException) { return null; }
        }
        static string A(XElement m, string n, int max) { string v = ((string)m.Attribute(n) ?? "").Trim(); return v.Length > max || v.Any(char.IsControl) ? null : v; }

        static void Save(byte[] data)      // звать под замком gate
        {
            if (Tag == "") return;
            try
            {
                Directory.CreateDirectory(Place.Dir); string tmp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, data); if (File.Exists(FileName)) File.Replace(tmp, FileName, null); else File.Move(tmp, FileName);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        static void Load()
        {
            string name; int was;
            lock (gate) { if (loaded || Tag == "") return; loaded = true; name = FileName; was = turn; }      // имя и поколение - под замком: роутер может смениться, пока читаем
            try
            {
                var f = new FileInfo(name); if (!f.Exists || f.Length > MaxBytes) return;
                if (DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromDays(30)) { f.Delete(); return; }      // давний ответ: соседи могли смениться
                Dictionary<string, List<string[]>> l = Read(File.ReadAllBytes(name)); if (l != null) lock (gate) { if (was != turn) return; got = l; received = f.LastWriteTimeUtc < DateTime.UtcNow ? f.LastWriteTimeUtc : DateTime.UtcNow; asked = received; }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        /// <summary>Помощь выключена: забыть ответ сервера.</summary>
        public static void Forget()
        {
            lock (gate) { got = new Dictionary<string, List<string[]>>(); asked = received = DateTime.MinValue; turn++; }
            try { if (Directory.Exists(Place.Dir)) foreach (string f in Directory.GetFiles(Place.Dir, "near*.xml").Concat(Directory.GetFiles(Place.Dir, "near_*.tmp"))) File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }      // ответы всех сетей
            Library.Forget();
        }

        static IEnumerable<string[]> Of(Device d)
        {
            if (People.Off || !On || Tag == "" || Checking || !Inside(d)) return new string[0][]; Load(); string oui = Oui(d); List<string[]> l;      // устройство другой сети (за роутером, вторая карта) подсказок этой не получает
            lock (gate)
            {
                if (got.Count > 0 && !FreshLocked) got = new Dictionary<string, List<string[]>>();      // ответ старше 30 дней (по времени ответа, не попытки): соседи могли смениться      // программа работает давно, а ответ не обновлялся: соседи могли смениться
                if (oui == "" || !got.TryGetValue(oui, out l)) return new string[0][]; else l = l.ToList();
            }
            return l.Where(r => !People.Denied(d, r[1], r[2]));
        }
        static bool Exact(Device d, string[] r) { return r[4] == Ports(d) && r[5] == Can(d); }

        /// <summary>Догадка "названо на другом компьютере этой сети": то же начало MAC, те же порты и службы, и такая модель одна. Всегда со знаком вопроса.</summary>
        public static Hit Find(Device d)
        {
            List<string[]> fit = Of(d).Where(r => Exact(d, r)).ToList();
            if (fit.Count == 0 || fit.Select(r => People.Same(r[1], r[2])).Distinct().Count() > 1) return null;
            string[] x = fit[0]; string kind = x[0].Length > 1 && char.IsLower(x[0][1]) ? char.ToLowerInvariant(x[0][0]) + x[0].Substring(1) : x[0];
            return new Hit { Kind = kind, Brand = x[1], Model = x[2], From = From, Source = People.Source, Weak = true, Row = x };
        }
        /// <summary>Что назвали в этой сети у устройств с таким же началом MAC: подсказки для "Нет, это другое", точные совпадения первыми.</summary>
        public static List<string[]> Rows(Device d) { return Of(d).OrderByDescending(r => Exact(d, r)).ToList(); }
    }
}
