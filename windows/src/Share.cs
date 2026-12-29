// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// "Поделиться?": один ответ о модели устройства в общую базу. Только по нажатию и только то, что человек видит в таблице.
// Окно появляется только после ответа человека о новом устройстве, по умолчанию выбрано "Не отправлять".
// "Да" и "Нет" о записи самой общей базы уходят без окна, если человек один раз согласился: в них только эта запись и голос, о его сети ничего нет.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace KdgNetScanner
{
    public static class Share
    {
        /// <summary>Всё, что уйдёт, и ничего больше: отправка берёт данные только отсюда, и окно показывает это же. null - делиться нечем.
        /// Не берём: полный MAC, IP, имя в сети, "моё имя", комментарий, папки и то, что устройство говорит о себе (там бывает имя хозяина).</summary>
        public static List<string[]> Record(Device d)
        {
            if (!d.Answered || d.Model == "" || d.Brand == "" || Base.Check(d.Model, d.Brand, d).StartsWith("!")) return null;
            if (NameInside(d)) return null;      // "Ваши названия устройств никуда не передаются" (координатор 23.12): лучше потерять одну отправку
            byte[] mac = Net.ParseMac(d.Mac);
            string start = mac == null || Kind.IsRandom(d.Mac) || Kind.IsVirtual(d.Mac) || Kind.IsAdapter(d.Mac) ? "" : BitConverter.ToString(mac, 0, 3).Replace("-", "");
            var l = new List<string[]>
            {
                new[] { "what", "Что это", d.What },
                new[] { "brand", "Марка", d.Brand },
                new[] { "model", "Модель", d.Model },
                new[] { "oui", "Начало MAC (только производитель)", start },
                new[] { "ports", "Открытые порты", string.Join(",", d.Ports.Concat(d.TvPorts).Distinct().OrderBy(x => x).Select(x => x.ToString()).ToArray()) },
                new[] { "can", "Службы (что умеет)", string.Join(",", d.Services.Where(Known).OrderBy(x => x, StringComparer.Ordinal).ToArray()) },
                new[] { "app", "Версия программы", App.Version }
            };
            string m = Method(d); if (m != "") l.Insert(6, new[] { "method", "Как устройство назвало модель", m });      // 1.39 этап E: только код способа из известного списка, без ответа устройства
            return l;
        }

        /// <summary>1.39 этап E: код способа, которым устройство само назвало ту же модель, что подтвердил человек. Только известные коды (встроенные - Evidence.Origin, или строки таблицы принятой базы), иначе пусто.</summary>
        public static string Method(Device d)
        {
            string id = d.SaysFrom ?? "";
            if (d.SaysAlso != "" || d.MacDispute != "") return "";      // Джон 233: при любом споре (свой или по MAC) код не уходит
            if (d.SaysModel == "" && id == "")      // Джон 232 Р1: основного способа нет - строка таблицы, если она одна назвала эту модель
            {
                var ids = (d.TableFrom ?? new List<string[]>()).Where(x => x.Length == 2 && Base.Norm(x[1]) == Base.Norm(d.Model)).Select(x => x[0]).Distinct().ToList();
                if (ids.Count != 1 || !System.Text.RegularExpressions.Regex.IsMatch(ids[0], "^[a-z0-9][a-z0-9-]{1,31}$")) return "";
                IList<Method> tb; try { tb = Methods.TableOfScan(); } catch (Exception) { tb = null; }
                return tb != null && tb.Any(m => m.Id == ids[0]) ? ids[0] : "";
            }
            if (d.SaysModel == "" || !System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z0-9][a-z0-9-]{1,31}$")) return "";
            if (Evidence.Origin(id) == "") { IList<Method> t; try { t = Methods.TableOfScan(); } catch (Exception) { t = null; } if (t == null || !t.Any(m => m.Id == id)) return ""; }      // строка таблицы из принятой базы - тоже известный код
            return Base.Norm(d.SaysModel) == Base.Norm(d.Model) ? id : "";      // Джон 231 Р1: как ключ общей базы, знак "+" значим (DS218+ не DS218)
        }

        /// <summary>В строке модели есть имя этого устройства (имя в сети, "моё название", место, имя, которое устройство назвало вместо модели), не похожее
        /// на заводское: оно не совпадает с моделью, которую назвало само устройство. Сравнение без регистра и знаков, имена короче 4 знаков не считаются.</summary>
        internal static bool NameInside(Device d)
        {
            Func<string, string> n = x => System.Text.RegularExpressions.Regex.Replace(x ?? "", @"[^\p{L}\d]", "").ToUpperInvariant();      // и "+" - разделитель (Джон 1393)
            string own = n(d.OwnModel), model = n(d.Model);
            string said = d.OwnSays ?? "";
            var names = new List<string> { d.HostName, d.CustomName, d.Place, d.Comment };
            if (!string.IsNullOrEmpty(d.HostName)) names.Add(d.HostName.Split('.')[0]);
            if ((d.OwnModel ?? "") == "" && said != "") { names.Add(said); names.Add(said.Split(',')[0]); }      // модели нет - устройство назвало имя
            return names.Select(n).Any(x => x.Length >= 4 && x != own && Outside(model, x, own));
        }
        /// <summary>Есть вхождение имени x в модель, которое не лежит целиком внутри одного вхождения заводской модели own (от 4 знаков) (Джон 1393, 1394).</summary>
        static bool Outside(string model, string x, string own)
        {
            for (int i = model.IndexOf(x, StringComparison.Ordinal); i >= 0; i = model.IndexOf(x, i + 1, StringComparison.Ordinal))
            {
                bool inside = false;
                if (own.Length >= 4)
                    for (int j = model.IndexOf(own, StringComparison.Ordinal); j >= 0 && !inside; j = model.IndexOf(own, j + 1, StringComparison.Ordinal))
                        inside = j <= i && i + x.Length <= j + own.Length;
                if (!inside) return true;
            }
            return false;
        }

        /// <summary>Голос о записи общей базы: сама запись, как она пришла из базы, и "нет", если человек её отверг. Ничего с этого компьютера, кроме версии программы.</summary>
        /// <summary>Человек помогает базе и знает об обмене в своей сети (с 1.38): тогда сервер запомнит ответ и для соседних компьютеров этой сети.</summary>
        public static bool Near;      // метку сети даёт KdgNetScanner.Near.Tag
        public static string Vote(string[] row, bool yes)
        {
            string[] n = { "what", "brand", "model", "oui", "ports", "can" }; var e = new XElement("answer", new XAttribute("version", 1), n.Select((x, i) => new XAttribute(x, row[i])), new XAttribute("app", App.Version));
            e.SetAttributeValue("vote", yes ? "yes" : "no");      // "yes" - согласие с записью, а не новое наблюдение: порты и службы в нём из базы
            return e.ToString(SaveOptions.DisableFormatting);
        }

        /// <summary>"В моей сети всё известно": ни устройств, ни их числа, только версия программы.</summary>
        public static string AllKnown() { return new XElement("answer", new XAttribute("version", 1), new XAttribute("known", "all"), new XAttribute("app", App.Version)).ToString(SaveOptions.DisableFormatting); }

        // Название службы придумывает изготовитель. Берём только короткие обычные: в чужом могло оказаться что угодно
        public static bool Known(string s) { return s.Length > 1 && s.Length <= 20 && s[0] == '_' && s.Skip(1).All(c => c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-') && s.Count(char.IsDigit) < 4; }

        public static string Body(List<string[]> r) { var e = new XElement("answer", new XAttribute("version", 1), r.Select(x => new XAttribute(x[0], x[2]))); return e.ToString(SaveOptions.DisableFormatting); }

        public static bool Allowed(string url)
        {
            Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback);      // без шифрования - только проверка на этом же ПК
        }

        /// <summary>Пусто - принято. Вызывать не из потока окна.</summary>
        /// <summary>Метка роутера добавляется только в момент отправки (в списке устройств и в "уже отправлено" её нет), и только та, что была при согласии человека на эту отправку:
        /// сменилась сеть или идёт проверка роутера - уходит без метки. Без начала MAC обменяться нечем - тоже без метки.</summary>
        static string Tagged(string body, string tag, string url)
        {
            tag = KdgNetScanner.Near.Valid(tag); if (!Near || tag == "" || !Settings.Helps(new Uri(url).AbsoluteUri)) return body;      // согласие могла отозвать другая копия программы
            try { XElement e = XElement.Parse(body); if (e.Name != "answer" || e.Attribute("known") != null || ((string)e.Attribute("oui") ?? "") == "") return body; e.SetAttributeValue("near", tag); return e.ToString(SaveOptions.DisableFormatting); }
            catch (System.Xml.XmlException) { return body; }
        }
        /// <summary>Уйдёт ли с этим ответом метка роутера (для окна отправки и сообщения после неё).</summary>
        public static bool WithTag(List<string[]> r, string tag) { return Near && KdgNetScanner.Near.Valid(tag) != "" && r != null && r.Any(x => x[0] == "oui" && x[2] != ""); }
        /// <summary>Сервер принял ответ и сообщил, что вышла новая версия: только номер, для строки состояния.</summary>
        static volatile string news = "";
        public static string News { get { string v = news; return v == "" ? "" : " " + Lang.F("Вышла версия {0}.", v); } }
        static void Heard(string v) { news = v != null && System.Text.RegularExpressions.Regex.IsMatch(v, @"\A[0-9]{1,3}(\.[0-9]{1,4}){1,3}\z") && new Version(v) > new Version(App.Version) ? v : ""; }
        public static string Send(string url, string body) { bool t; return Send(url, body, "", out t); }
        public static string Send(string url, string body, string tag) { bool t; return Send(url, body, tag, out t); }
        /// <summary>tagged - метка роутера действительно ушла с ответом.</summary>
        public static string Send(string url, string body, string tag, out bool tagged)
        {
            Reply r = Send(url, body, tag, () => Settings.MayFetch()); tagged = r.Tagged; return r.Denied ? Local : r.Error;
        }
        const string Local = "Ответ записан на этом компьютере.";
        /// <summary>Согласие смотрим в файле настроек: отказаться могли и в другом окне программы.</summary>
        internal static Reply Send(Part p) { return Send(p.Url, p.Body, p.Tag, () => Settings.Consent(new Uri(p.Url).AbsoluteUri, p.Vote, p.Refused)); }
        /// <summary>may - можно ли отправлять, спрашивается перед каждым запросом. null - сейчас не узнать: это неудача, а не отказ.</summary>
        internal static Reply Send(string url, string body, string tag, Func<bool?> may)
        {
            var r = new Reply(); int code = 0; bool tagged;
            if (!Allowed(url)) { r.Error = "Адрес общей базы в настройках неверный."; return r; }
            Func<bool> go = () => { bool? yes = People.Off ? false : may(); r.Denied = yes == false; if (yes == null) r.Error = "Настройки сейчас заняты другой программой. Повторите через минуту."; return yes == true; };
            string error = Once(url, body, tag, go, out tagged, out code); if (r.Error == "") r.Error = error;
            r.Tagged = tagged; r.Reached = code > 0; return r;
        }
        /// <summary>go - согласие: его смотрим последним, когда всё уже готово и остаётся только отправить.</summary>
        static string Once(string url, string body, string tag, Func<bool> go, out bool tagged, out int code)
        {
            tagged = false; code = 0;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var q = (HttpWebRequest)WebRequest.Create(url); q.Proxy = WebRequest.GetSystemWebProxy();
                q.Method = "POST"; q.ContentType = "application/xml; charset=utf-8"; q.UserAgent = "KDG"; q.Timeout = q.ReadWriteTimeout = 15000; q.AllowAutoRedirect = false;
                string sent = Tagged(body, tag, url); byte[] b = Encoding.UTF8.GetBytes(sent); q.ContentLength = b.Length;
                if (!go()) return "";
                using (Stream s = q.GetRequestStream()) s.Write(b, 0, b.Length);
                using (var a = (HttpWebResponse)q.GetResponse()) if ((code = (int)a.StatusCode) > 0 && a.StatusCode == HttpStatusCode.OK && a.Headers["X-KDG"] == "saved") { People.GotPass(a.Headers["X-KDG-Pass"]); Heard(a.Headers["X-KDG-Update"]); tagged = sent != body; return ""; } else return "Сервер ответил: " + (int)a.StatusCode;      // 200 без отметки - не наш приёмник
            }
            catch (WebException ex)
            {
                var a = ex.Response as HttpWebResponse;
                if (a == null) return "Нет связи с общей базой.";
                code = (int)a.StatusCode;
                using (a) return (int)a.StatusCode == 429 ? "Сегодня уже принято много ответов из этой сети. Попробуйте завтра." : (int)a.StatusCode == 400 ? "База не приняла запись: проверьте марку и модель." : "Сервер ответил: " + (int)a.StatusCode;
            }
            catch (IOException) { return "Связь с общей базой прервалась."; }
        }
    }
}
