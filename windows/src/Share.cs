// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// "Поделиться?": один ответ о модели устройства в общую базу. Только по нажатию и только то, что человек видит в таблице.
// Окно появляется только после ответа человека о новом устройстве, по умолчанию выбрано "Не отправлять".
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
                new[] { "ports", "Порты", string.Join(",", d.Ports.Concat(d.TvPorts).Distinct().OrderBy(x => x).Select(x => x.ToString()).ToArray()) },
                new[] { "can", "Службы (что умеет)", string.Join(",", d.Services.Where(Known).OrderBy(x => x, StringComparer.Ordinal).ToArray()) },
                new[] { "app", "Версия программы", App.Version }
            };
        }

        // Название службы придумывает изготовитель. Берём только короткие обычные: в чужом могло оказаться что угодно
        static bool Known(string s) { return s.Length > 1 && s.Length <= 20 && s[0] == '_' && s.Skip(1).All(c => c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-') && s.Count(char.IsDigit) < 4; }

        public static string Body(List<string[]> r) { return new XElement("answer", new XAttribute("version", 1), r.Select(x => new XAttribute(x[0], x[2]))).ToString(SaveOptions.DisableFormatting); }

        public static bool Allowed(string url)
        {
            Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback);      // без шифрования - только проверка на этом же ПК
        }

        /// <summary>Пусто - принято. Вызывать не из потока окна.</summary>
        public static string Send(string url, string body)
        {
            if (!Allowed(url)) return "Адрес общей базы в настройках неверный.";
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var q = (HttpWebRequest)WebRequest.Create(url); q.Proxy = WebRequest.GetSystemWebProxy();
                q.Method = "POST"; q.ContentType = "application/xml; charset=utf-8"; q.UserAgent = "KDG"; q.Timeout = q.ReadWriteTimeout = 15000; q.AllowAutoRedirect = false;
                byte[] b = Encoding.UTF8.GetBytes(body); q.ContentLength = b.Length;
                using (Stream s = q.GetRequestStream()) s.Write(b, 0, b.Length);
                using (var a = (HttpWebResponse)q.GetResponse()) return a.StatusCode == HttpStatusCode.OK && a.Headers["X-KDG"] == "saved" ? "" : "Сервер ответил: " + (int)a.StatusCode;      // 200 без отметки - не наш приёмник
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
