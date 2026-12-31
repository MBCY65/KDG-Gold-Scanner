// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Строка "Поделиться?" после сканирования (1.40, правило Тима 27.12.2026): предлагаем только то, чего общая база не знает уверенно:
// модель, которой в ней нет (её назвал человек или само устройство), модель, которая там пока вопросом, и исправление человека.
// Если база не подключена (1.42), сравнить можно только со встроенными списками: так и говорим.
// Делиться нечем - строки нет. Само ничего не уходит: человек открывает список, видит всё, что уйдёт, и решает.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    /// <summary>Одна модель, которой можно поделиться.</summary>
    internal sealed class Offer
    {
        public enum Why { New, Asked, Fixed, Unlisted }
        public Device D; public string[] Row; public Why Case; public List<string[]> Sends; public string Key = "";
        public string State { get { return Case == Why.Fixed ? "Ваше исправление" : Case == Why.Asked ? "Под вопросом" : Case == Why.Unlisted ? "Нет во встроенных списках" : "Ещё нет в базе"; } }

        const int Most = 20, Remember = 300;      // за один раз; сколько отказов помним

        static string KeyOf(string oui, string what, string brand, string model) { return oui + "|" + People.Same(brand, model) + "|" + what; }
        /// <summary>Отказ помним отпечатком: в настройках нет ни марок, ни начала MAC.</summary>
        static string Mark(string key) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(key)), 0, 6).Replace("-", "").ToLowerInvariant(); }
        /// <summary>О какой модели уже отправлено с этого компьютера (Device.Shared); порты и версия программы с тех пор могли смениться.</summary>
        internal static string Sent(string body)
        {
            if (string.IsNullOrEmpty(body)) return "";
            try { XElement e = XElement.Parse(body); Func<string, string> a = n => (string)e.Attribute(n) ?? ""; return a("vote") == "no" ? "" : KeyOf(a("oui"), a("what"), a("brand"), a("model")); }
            catch (XmlException) { return ""; }
        }
        internal static bool Again(Device d, string body) { string k = Sent(body); return k != "" && k == Sent(d.Shared); }

        /// <summary>Что предложить. now - найденное сейчас, all - весь список (в нём отметки об отправленном), skip - Settings.OfferSkip, asks - база подключена.</summary>
        public static List<Offer> Find(IEnumerable<Device> now, IEnumerable<Device> all, string skip, bool asks)
        {
            var l = new List<Offer>(); if (People.Off) return l;
            List<Device> known = all.ToList(); var past = new HashSet<string>(known.Select(d => Sent(d.Shared)).Where(k => k != "")); var no = new HashSet<string>((skip ?? "").Split(','));
            foreach (Device d in now)
            {
                if (l.Count >= Most) break;
                if (!d.Online || !d.CanShare || Kind.IsRandom(d.Mac) || Kind.IsVirtual(d.Mac)) continue;
                string[] row = Row_(d, known); if (row == null) continue;
                Device x = d; if (!d.Answered) { x = d.McpCopy(); x.What = row[0]; x.Brand = row[1]; x.Model = row[2]; }
                List<string[]> sends = Share.Record(x); if (sends == null) continue;
                string oui = sends.First(z => z[0] == "oui")[2], key = KeyOf(oui, row[0], row[1], row[2]);
                if (oui == "" || past.Contains(key) || no.Contains(Mark(key)) || l.Any(o => o.Key == key)) continue;
                int stand = People.Stand(d, row[1], row[2]); bool wrong = d.Answered && d.Not.Split(',').Any(n => n != "" && n != People.Same(row[1], row[2]));      // человек опроверг показанное и назвал другое: это нужно базе, даже если верную модель она знает
                if (!wrong && (stand == 2 || stand <= 0 && Built(d, row) || stand < 0 && asks && !Answers.MembersOnly && Answers.Worth(d))) continue;      // сервер ещё не ответил об этом устройстве: подождём, вдруг модель он знает
                l.Add(new Offer { D = d, Row = row, Sends = sends, Key = key, Case = wrong ? Why.Fixed : stand == 1 ? Why.Asked : stand < 0 ? Why.Unlisted : Why.New });
            }
            return l;
        }
        /// <summary>Вид, марка и модель: ответ человека или то, что устройство само сказало о себе. Догадки не предлагаем: null.</summary>
        static string[] Row_(Device d, List<Device> all)
        {
            if (d.Answered) return d.Brand == "" || d.Model == "" ? null : new[] { d.What, d.Brand, d.Model };
            if (d.SaysModel == "" || Base.Argued(d) || Kind.PrinterElse(d) || Kind.IsSoftware(d) || Kind.Soft(d) || Kind.NewMaker(d) || Kind.OtherMaker(d)) return null; int sure; Base.Find(d, out sure); if (sure == 1) return null;      // узнано по ответу человека о другом таком же устройстве: это не ответ об этом
                 // 1.42.1: программа или марка не из списка - не модель для общей базы
            string[] self = Kind.SelfModel(d); if (self == null) return null; string[] f = Base.Prefill(d, all); if (d.SaysRank == 2 && (f[2] == "" || f[2] == self[1])) f[2] = d.SaysModel;      // марка известна по MAC, а модель устройство назвало точно
            if (f[1] == "Synology") { string v = Oui.Find(d.Mac); if (v != "" && !v.StartsWith("Synology", StringComparison.OrdinalIgnoreCase)) return null; }      // DSM на чужом железе (ARC, Xpenology) называет себя моделью Synology
            if (People.Denied(d, f[1], f[2])) return null;      // человек уже сказал, что это не она
            return Base.Kinds.Contains(f[0]) && f[1] != "" && f[2] != "" && Base.Norm(f[2]) == Base.Norm(d.SaysModel) ? f : null;
        }
        /// <summary>Модель уверенно знает встроенная открытая база.</summary>
        static bool Built(Device d, string[] row) { Hit h = Library.Find(d); return h != null && !h.Weak && h.Row == null && h.Model != "" && People.Same(h.Brand, h.Model) == People.Same(row[1], row[2]); }

        /// <summary>Строка над списком.</summary>
        public static string Text(List<Offer> l)
        {
            int n = l.Count; if (n == 0) return "";
            return Lang.F(l.All(o => o.Case == Why.New) ? "{0|Найдена|Найдено|Найдено} {0} {0|модель|модели|моделей}, {0|которой|которых|которых} ещё нет в базе. Поделиться?"
                : l.All(o => o.Case == Why.Unlisted) ? "{0|Найдена|Найдено|Найдено} {0} {0|модель|модели|моделей}, {0|которой|которых|которых} нет во встроенных списках. Поделиться?"
                : l.All(o => o.Case == Why.Asked) ? "{0|Найдена|Найдено|Найдено} {0} {0|модель|модели|моделей}, {0|которая|которые|которые} в базе пока под вопросом. Поделиться?"
                : l.All(o => o.Case == Why.Fixed) ? "Вы исправили {0} {0|модель|модели|моделей}. Поделиться?"
                : "{0|Найдена|Найдено|Найдено} {0} {0|модель|модели|моделей} для общей базы. Поделиться?", n);
        }
        /// <summary>В окне ответа человек решил не делиться этой записью: строкой её не предлагаем.</summary>
        public static string Skip(string was, List<string[]> sends)
        {
            Func<string, string> a = n => sends.First(z => z[0] == n)[2];
            return Skip(was, new[] { new Offer { Key = KeyOf(a("oui"), a("what"), a("brand"), a("model")) } });
        }
        /// <summary>Не предлагать больше эти модели.</summary>
        public static string Skip(string was, IEnumerable<Offer> l)
        {
            List<string> a = (was ?? "").Split(',').Where(x => x != "").Concat(l.Select(o => Mark(o.Key))).Distinct().ToList();
            return string.Join(",", a.Skip(Math.Max(0, a.Count - Remember)).ToArray());
        }
        /// <summary>Согласие с моделью, которую назвало устройство: ответ записываем, как после "Да, это оно". false - за это время в списке уже другое.</summary>
        public bool Accept(IEnumerable<Device> rows)
        {
            string body = Share.Body(Sends); if (!rows.Contains(D) || rows.Any(x => Again(x, body))) return false;      // строку удалили, или об этой модели уже отправила другая копия программы
            if (D.Answered) return D.What == Row[0] && D.Brand == Row[1] && D.Model == Row[2];
            if (Base.Argued(D) || People.Denied(D, Row[1], Row[2]) || Base.Norm(D.SaysModel) != Base.Norm(Row[2])) return false;
            string[] had = Inventory.Had(D);
            foreach (Device x in rows.Union(new[] { D }).Where(x => x == D || D.Mac != "" && x.Mac == D.Mac).ToList()) if (Inventory.Takes(x, D, had)) { x.What = Row[0]; x.Brand = Row[1]; x.Model = Row[2]; }
            return true;
        }
    }
}
