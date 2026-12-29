// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KdgNetScanner
{
    // Снимок целей. Таблица и адреса могут измениться, пока ПК загружается.
    internal sealed class WakeCheck
    {
        readonly Dictionary<string, uint[]> targets;
        readonly List<string> sent = new List<string>();
        internal WakeCheck(IEnumerable<Device> devices)
        {
            targets = devices.Where(d => !d.Remote && Net.ParseMac(d.Mac) != null)
                .GroupBy(d => BitConverter.ToString(Net.ParseMac(d.Mac)))
                .ToDictionary(g => g.Key, g => g.Select(d => d.Ip).Where(ip => ip != 0).Distinct().ToArray());
        }
        internal static WakeCheck ByMac(IEnumerable<Device> memory, byte[] mac)
        {
            string key = BitConverter.ToString(mac);
            return new WakeCheck(memory.Where(d => !d.Remote && d.Mac == key).DefaultIfEmpty(new Device { Mac = key }));
        }
        internal int Send(Func<byte[], bool> wake)
        {
            sent.Clear();
            foreach (string mac in targets.Keys)
                if (wake(Net.ParseMac(mac))) sent.Add(mac);
            return sent.Count;
        }
        internal string Result(Func<uint, string> macAt, CancellationToken stop)
        {
            if (sent.Count == 0) return Lang.T("Пакет WoL не отправлен: нет подключения к сети");
            int answered = 0;
            Parallel.ForEach(sent, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = stop }, mac =>
            {
                foreach (uint ip in targets[mac])
                {
                    stop.ThrowIfCancellationRequested();
                    if (macAt(ip) != mac) continue;
                    Interlocked.Increment(ref answered);
                    break;
                }
            });
            int unknown = sent.Count(mac => targets[mac].Length == 0);
            string result = Lang.F("WoL - ответили {0} из {1}", answered, sent.Count - unknown);
            if (unknown != 0)
            {
                string missing = Lang.F("Нет известного IP - {0}", unknown);
                result = unknown == sent.Count
                    ? Lang.F("Пакет WoL для {0} отправлен: {1}", string.Join(", ", sent.Select(Macs.Show)), missing)
                    : result + ". " + missing;
            }
            if (targets.Count > sent.Count) result += ". " + Lang.F("Не отправлено - {0}", targets.Count - sent.Count);
            return result;
        }

        internal async Task Run(Action<string> status, CancellationToken stop)
        {
            try
            {
                int count = await Task.Run(() => Send(mac =>
                {
                    stop.ThrowIfCancellationRequested();
                    return Net.Wake(mac).Count != 0;
                }), stop);
                stop.ThrowIfCancellationRequested();
                if (count > 0 && sent.Any(mac => targets[mac].Length > 0))
                {
                    status(Lang.F("WoL - отправлено {0}. Проверка через минуту.", count));
                    await Task.Delay(TimeSpan.FromSeconds(55), stop);
                }
                string result = await Task.Run(() => Result(Scanner.MacAt, stop), stop);
                if (!stop.IsCancellationRequested) status(result);
            }
            catch (OperationCanceledException) { }
            catch (Exception) { if (!stop.IsCancellationRequested) status(Lang.T("WoL - проверить ответ не удалось")); }
        }
    }
}
