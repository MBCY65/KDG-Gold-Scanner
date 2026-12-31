// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
using System;

namespace KdgNetScanner
{
    /// <summary>Отвечает ли устройство сейчас. Ядро Linux 15-45 секунд помнит, что оно отвечало, и всё это время само его не спрашивает, поэтому выключенное
    /// выглядело включённым (30.12.2026). Памяти верим, только если ответ пришёл после нашего запроса. Windows спрашивает сеть при каждом вызове SendARP, ей это не нужно.</summary>
    static class Alive
    {
        /// <summary>Самое долгое: 45 с ядро верит памяти, 5 с ждёт, 3 с спрашивает.</summary>
        public const int Most = 60000;

        /// <summary>MAC или null. look - запись ядра (true - прочитать заново), knock - послать устройству пакет, answers - ответило ли на ping или соединение,
        /// sure - дождаться точного ответа (сканирование); иначе свежую память ядра принимаем, как раньше: ждать минуту там нельзя.</summary>
        public static string Ask(Func<bool, Neighbors.Entry> look, Action knock, Func<bool> answers, Func<long> now, Action pause, Func<bool> stop, bool sure)
        {
            bool asked = false, doubted = false; long next = 1000; string kept = null;
            for (; now() < (sure ? Most : 9000); pause())
            {
                if (stop()) return null;
                Neighbors.Entry e = look(false); if (e == null) { if (now() > 3500) return null; continue; }
                if (e.State == "FAILED" && now() > 400) return null;
                if (e.Mac == "") { doubted = true; continue; }      // ядро только ищет: ответ будет новым
                if (e.State == "PERMANENT" || e.State == "NOARP") return e.Mac;
                if (e.State != "REACHABLE") doubted = true;      // ядро само усомнилось: следующее "отвечает" будет уже новым
                else if (doubted || e.Age >= 0 && e.Age <= now() / 1000) return e.Mac;
                kept = e.State == "REACHABLE" ? e.Mac : null; if (!asked)
                {
                    asked = true; if (answers()) { Neighbors.Entry f = look(true); return f != null && f.Mac != "" ? f.Mac : null; }      // после ответа читаем запись заново: она могла смениться
                    if (stop()) return null; if (!sure && e.State == "REACHABLE") return e.Mac; continue;
                }
                if (now() >= next) { knock(); next = now() + 1000; }      // без пакетов к устройству ядро его не перепроверяет
            }
            return sure ? kept : null;      // за минуту ядро так и не усомнилось (так настроено): верим ему, живое устройство не теряем
        }
    }
}
