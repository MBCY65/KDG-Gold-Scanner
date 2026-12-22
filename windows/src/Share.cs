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
            byte[] mac = Net.ParseMac(d.Mac);
            string start = mac == null || Kind.IsRandom(d.Mac) || Kind.IsVirtual(d.Mac) ? "" : BitConverter.ToString(mac, 0, 3).Replace("-", "");
            return new List<string[]>
            {
                new[] { "what", "Что это", d.What },
                new[] { "brand", "Марка", d.Brand },
                new[] { "model", "Модель", d.Model },
                new[] { "oui", "Начало MAC (только производитель)", start },
                new[] { "ports", "Открытые порты", string.Join(",", d.Ports.Concat(d.TvPorts).Distinct().OrderBy(x => x).Select(x => x.ToString()).ToArray()) },
                new[] { "can", "Службы (что умеет)", string.Join(",", d.Services.Where(Known).OrderBy(x => x, StringComparer.Ordinal).ToArray()) },
                new[] { "app", "Версия программы", App.Version }
            };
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
        public static string Send(string url, string body) { bool t; return Send(url, body, "", out t); }
        public static string Send(string url, string body, string tag) { bool t; return Send(url, body, tag, out t); }
        /// <summary>tagged - метка роутера действительно ушла с ответом.</summary>
        public static string Send(string url, string body, string tag, out bool tagged)
        {
            tagged = false;
            if (!Allowed(url)) return "Адрес общей базы в настройках неверный.";
            if (People.Off || !Settings.MayFetch()) return "Ответ записан на этом компьютере.";
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var q = (HttpWebRequest)WebRequest.Create(url); q.Proxy = WebRequest.GetSystemWebProxy();
                q.Method = "POST"; q.ContentType = "application/xml; charset=utf-8"; q.UserAgent = "KDG"; q.Timeout = q.ReadWriteTimeout = 15000; q.AllowAutoRedirect = false;
                string sent = Tagged(body, tag, url); byte[] b = Encoding.UTF8.GetBytes(sent); q.ContentLength = b.Length;
                using (Stream s = q.GetRequestStream()) s.Write(b, 0, b.Length);
                using (var a = (HttpWebResponse)q.GetResponse()) if (a.StatusCode == HttpStatusCode.OK && a.Headers["X-KDG"] == "saved") { People.GotPass(a.Headers["X-KDG-Pass"]); tagged = sent != body; return ""; } else return "Сервер ответил: " + (int)a.StatusCode;      // 200 без отметки - не наш приёмник
            }
            catch (WebException ex)
            {
                var a = ex.Response as HttpWebResponse;
                if (a == null) return "Нет связи с общей базой.";
                using (a) return (int)a.StatusCode == 429 ? "Сегодня уже принято много ответов из этой сети. Попробуйте завтра." : (int)a.StatusCode == 400 ? "База не приняла запись: проверьте марку и модель." : "Сервер ответил: " + (int)a.StatusCode;
            }
            catch (IOException) { return "Связь с общей базой прервалась."; }
        }
    }
}
