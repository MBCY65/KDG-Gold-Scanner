// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Что прочитанные свичи знают об устройствах: порт, скорость. Окна - в SwitchForm.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace KdgNetScanner
{
    /// <summary>Сетевая карта этого компьютера, только настоящая и подключённая.</summary>
    public class Nic
    {
        public string Name = "", Model = "", Mac = "";
        public bool Wired, Half, Full, Forced, MayBe100;
        // Мбит/с, 0 - неизвестно
        public long Speed, Can, PeerCan;
        public uint Ip, Mask, Gateway; public long Packets, Errors;
    }

    /// <summary>Прочитанные свичи: что им известно об устройствах.</summary>
    public static class SwitchPorts
    {
        public static string MacOf(uint ip) { return Scanner.MacAt(ip); }

        /// <summary>Свич забывает устройство через несколько минут тишины. Обычный ping: ответ проходит через свич, и тот снова знает порт. Не дольше полутора секунд.</summary>
        public static void Wake(uint[] ips)
        {
            var l = new List<System.Threading.Tasks.Task>();
            foreach (uint ip in ips.Take(254)) { uint to = ip; l.Add(System.Threading.Tasks.Task.Factory.StartNew(() => { try { using (var p = new System.Net.NetworkInformation.Ping()) p.SendPingAsync(Net.ToAddress(to), 700).Wait(1000); } catch (Exception ex) { Debug.WriteLine(ex.Message); } }, System.Threading.Tasks.TaskCreationOptions.LongRunning)); }
            System.Threading.Tasks.Task.WaitAll(l.ToArray(), 1500);
        }

        /// <summary>Порт, за которым только это устройство, и его свич.</summary>
        public static Port Own(IEnumerable<Switch> l, string mac, out Switch of) { of = null; foreach (Switch s in l) { Port p = s.Own(mac); if (p != null) { of = s; return p; } } return null; }

        /// <summary>Столбец "Скорость": этот ПК - по системе, затем порт SNMP, иначе только оценка ответа.</summary>
        public static void Fill(IEnumerable<Device> devices, List<Switch> l, List<Nic> cards)
        {
            foreach (Device d in devices)
            {
                Switch self = d.Remote ? null : l.FirstOrDefault(x => x.Ip == d.Ip && (x.Mac == "" || x.Mac == d.Mac));
                d.SwitchDescription = self == null ? "" : self.Model;
                d.LocalCard = null;
                d.SpeedPort = null;
                d.SpeedSwitch = null;
                if (d.Remote) { d.Speed = d.SocketRate = d.Socket = ""; continue; }
                Nic me = cards.FirstOrDefault(c => c.Ip == d.Ip && c.Ip != 0); Switch s; Port p = Own(l, me != null && me.Mac != "" ? me.Mac : d.Mac, out s);
                // Одного номера порта мало, за ним может быть другая сеть.
                if (self == null && p != null && p.Up && p.NeighborName != "" &&
                    string.Equals(p.NeighborName, d.HostName, StringComparison.OrdinalIgnoreCase))
                    d.SwitchDescription = p.NeighborDescription;
                d.LocalCard = me;
                if (d.Online && (me == null || me.Wired) && p != null && p.Up && !p.Group && p.Speed > 0)
                {
                    d.SpeedPort = p;
                    d.SpeedSwitch = s;
                }
                d.Speed = SpeedWhy.Cell(d);
                d.SocketRate = p != null && p.Up ? p.Rate : "";
                d.Socket = p == null ? "" : p.Name + (l.Count > 1 ? ", " + Title(s) : "");
            }
        }
        /// <summary>Кто из сетевого оборудования вообще умеет рассказывать о портах. Слово доступа не нужно. Не из потока окна.</summary>
        public static HashSet<uint> Speak(List<Device> l, Func<bool> stop)
        {
            var yes = new HashSet<uint>(); if (l.Count == 0) return yes;
            System.Threading.Tasks.Task.WaitAll(l.Select(d => System.Threading.Tasks.Task.Factory.StartNew(() => { try { if (Snmp.Speaks(d.Ip, stop)) lock (yes) yes.Add(d.Ip); } catch (Exception ex) { Debug.WriteLine(ex.Message); } }, System.Threading.Tasks.TaskCreationOptions.LongRunning)).ToArray());
            return yes;
        }
        public static string Report(List<Device> l, HashSet<uint> yes)
        {
            Func<bool, string> names = y => string.Join(", ", l.Where(d => yes.Contains(d.Ip) == y).Take(6).Select(d => d.IpText + (Kind.IsProvider(d) ? " (роутер провайдера)" : d.CustomName != "" ? " (" + d.CustomName + ")" : "")).ToArray()) + (l.Count(d => yes.Contains(d.Ip) == y) > 6 ? " и другие" : "");
            return (yes.Count == 0 ? "Ни одно устройство на запрос не ответило: " + names(false) : "SNMP включён: " + names(true) + (yes.Count == l.Count ? "" : "\nНе ответили: " + names(false)))
                + (yes.Count == l.Count ? "" : ". Скорее всего, SNMP в них выключен или не поддерживается. В домашних роутерах и роутерах провайдера его обычно нет.");
        }

        /// <summary>За точками не видно раскладки: слово, набранное по-русски, свичу не подойдёт.</summary>
        public static string Odd(string w) { return w.Any(c => c > 126) ? "В слове есть русские или другие не латинские буквы. Если в свиче оно набрано латиницей, переключите раскладку." : w != w.Trim() ? "В начале или в конце слова стоит пробел." : ""; }

        public static string Title(Switch s) { return s.Name != "" ? s.Name : Net.ToText(s.Ip); }
    }
}
