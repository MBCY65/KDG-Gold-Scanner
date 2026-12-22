// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Эфир Wi-Fi для Linux: спрашиваем само ядро (nl80211), поэтому ничего доустанавливать не нужно. Только слушаем, никуда не подключаемся.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace KdgNetScanner
{
    /// <summary>Разговор с ядром по netlink. Прав администратора не требует: прослушивание запускает NetworkManager, здесь только чтение.</summary>
    class Kernel : IDisposable
    {
        [DllImport("libc", SetLastError = true)] static extern int socket(int family, int type, int proto);
        [DllImport("libc", SetLastError = true)] static extern nint send(int s, byte[] b, nint n, int flags);
        [DllImport("libc", SetLastError = true)] static extern nint recv(int s, byte[] b, nint n, int flags);
        [DllImport("libc", SetLastError = true)] static extern int setsockopt(int s, int level, int name, long[] value, int size);
        [DllImport("libc")] static extern int close(int s);
        readonly int s; int seq; readonly ushort family;

        public Kernel()
        {
            s = socket(16, 3 | 0x80000, 16); if (s < 0) throw new IOException("netlink " + Marshal.GetLastWin32Error()); setsockopt(s, 1, 20, new long[] { 3, 0 }, 16);      // ждать ответа не дольше 3 с
            var name = new List<byte>(); Put(name, 2, Encoding.ASCII.GetBytes("nl80211\0")); foreach (var m in Ask(16, 3, 4, name)) { byte[] id; if (m.TryGetValue(1, out id) && id.Length >= 2) family = BitConverter.ToUInt16(id, 0); }
        }
        /// <summary>false - в ядре нет поддержки Wi-Fi: модуля нет или для него нет драйвера.</summary>
        public bool Ready { get { return family != 0; } }
        static void Put(List<byte> to, int type, byte[] v) { to.AddRange(BitConverter.GetBytes((ushort)(v.Length + 4))); to.AddRange(BitConverter.GetBytes((ushort)type)); to.AddRange(v); while (to.Count % 4 != 0) to.Add(0); }
        public static Dictionary<int, byte[]> Parse(byte[] b, int at, int end)
        {
            var d = new Dictionary<int, byte[]>();
            while (at + 4 <= end) { int n = BitConverter.ToUInt16(b, at), t = BitConverter.ToUInt16(b, at + 2) & 0x3FFF; if (n < 4 || at + n > end) break; d[t] = b.Skip(at + 4).Take(n - 4).ToArray(); at += (n + 3) & ~3; }
            return d;
        }
        /// <summary>Перечень от nl80211; card - номер сетевой карты или 0.</summary>
        public List<Dictionary<int, byte[]>> List(byte what, int card) { var a = new List<byte>(); if (card != 0) Put(a, 3, BitConverter.GetBytes(card)); return Ask(family, what, 0x300, a); }

        List<Dictionary<int, byte[]>> Ask(ushort to, byte cmd, ushort flags, List<byte> attrs)
        {
            var r = new List<Dictionary<int, byte[]>>(); var q = new List<byte>(); int my = ++seq;
            q.AddRange(BitConverter.GetBytes(20 + attrs.Count)); q.AddRange(BitConverter.GetBytes(to)); q.AddRange(BitConverter.GetBytes((ushort)(flags | 1))); q.AddRange(BitConverter.GetBytes(my)); q.AddRange(new byte[4]); q.AddRange(new byte[] { cmd, 1, 0, 0 }); q.AddRange(attrs);
            if (send(s, q.ToArray(), q.Count, 0) < 0) return r; var b = new byte[262144];
            while (true)
            {
                int n = (int)recv(s, b, b.Length, 0); if (n <= 0) return r;
                for (int at = 0; at + 16 <= n;)
                {
                    int len = BitConverter.ToInt32(b, at), type = BitConverter.ToUInt16(b, at + 4); if (len < 16 || at + len > n) return r;
                    if (BitConverter.ToInt32(b, at + 8) == my) { if (type == 2 || type == 3) return r; if (len >= 20) r.Add(Parse(b, at + 20, at + len)); }
                    at += (len + 3) & ~3;
                }
            }
        }
        public void Dispose() { close(s); }
    }

    public static partial class Air
    {
        public const string NoModule = "Модуль Wi-Fi не обнаружен. Совет по каналам может дать только компьютер, который сам слышит Wi-Fi, например ноутбук. Если Wi-Fi здесь есть, возможно, для него не установлен драйвер.";

        static Dictionary<int, string> Cards(Kernel k)
        {
            var r = new Dictionary<int, string>(); if (!k.Ready) return r;
            foreach (var m in k.List(5, 0)) { byte[] i, n, t; if (m.TryGetValue(3, out i) && m.TryGetValue(4, out n) && m.TryGetValue(5, out t) && t.Length >= 4 && i.Length >= 4 && BitConverter.ToInt32(t, 0) == 2) r[BitConverter.ToInt32(i, 0)] = Encoding.UTF8.GetString(n).TrimEnd('\0'); }
            return r;
        }
        static int Int(byte[] v) { return v.Length < 4 ? 0 : BitConverter.ToInt32(v, 0); }
        static ulong Mac(byte[] b) { ulong m = 0; for (int i = 0; i < 6 && i < b.Length; i++) m = m << 8 | b[i]; return m; }
        static bool Off()
        {
            try { if (!Directory.Exists("/sys/class/rfkill")) return false; string[] l = Directory.GetDirectories("/sys/class/rfkill").Where(d => File.ReadAllText(d + "/type").Trim() == "wlan").ToArray(); return l.Length > 0 && l.All(d => (File.ReadAllText(d + "/soft").Trim() == "1" || File.ReadAllText(d + "/hard").Trim() == "1")); } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        static List<Bss> Heard(Kernel k, int card, out Bss on)
        {
            var l = new List<Bss>(); on = null; long now = DateTime.UtcNow.ToFileTimeUtc();
            foreach (var m in k.List(32, card))
            {
                byte[] nest, v; if (!m.TryGetValue(47, out nest)) continue; Dictionary<int, byte[]> d = Kernel.Parse(nest, 0, nest.Length); if (!d.TryGetValue(1, out v) || v.Length < 6 || !d.TryGetValue(2, out v) || v.Length < 4) continue;
                var b = new Bss { Mac = Mac(d[1]), Mhz = Int(d[2]), Rssi = -90, NoDbm = true, Cap = -1, Heard = now - (d.TryGetValue(10, out v) ? (long)(uint)Int(v) : 0) * 10000L };
                if (d.TryGetValue(7, out v) && v.Length >= 4) { b.Rssi = BitConverter.ToInt32(v, 0) / 100; b.NoDbm = false; } else if (d.TryGetValue(8, out v) && v.Length > 0) { b.Quality = Math.Min(100, (int)v[0]); b.Rssi = b.Quality / 2 - 100; }      // условное качество - не дБм: для совета годится, на экране это проценты
                if (d.TryGetValue(5, out v) && v.Length > 1) b.Cap = BitConverter.ToUInt16(v, 0); byte[] ie = d.TryGetValue(6, out v) || d.TryGetValue(11, out v) ? v : new byte[0]; b.Read(ie);
                for (int at = 0; at + 2 <= ie.Length && at + 2 + ie[at + 1] <= ie.Length; at += 2 + ie[at + 1]) if (ie[at] == 0) { if (ie[at + 1] <= 32) b.Ssid = new string(Encoding.UTF8.GetString(ie, at + 2, ie[at + 1]).Where(c => !char.IsControl(c)).ToArray()); break; }
                l.Add(b); if (d.TryGetValue(9, out v) && Int(v) == 1) on = b;
            }
            return l;
        }
        static bool Lost(Bss b, long start) { return b.Rssi > -75 && b.Heard < start; }

        /// <summary>К какой точке подключён этот компьютер и насколько хорошо её слышит; null - не по Wi-Fi.</summary>
        public static WifiLink Linked(string card = "", bool frequency = false)
        {
            try
            {
                using (var k = new Kernel())
                    foreach (int c in Cards(k).Where(x => card == "" || x.Value == card).Select(x => x.Key))
                    {
                        Bss on; Heard(k, c, out on); if (on == null) continue; var w = new WifiLink { Ssid = on.Ssid, Mac = on.Mac, Mhz = frequency ? on.Mhz : 0, NoDbm = on.NoDbm, Rssi = on.Rssi, Quality = on.NoDbm ? on.Quality : Percent(on.Rssi) };
                        foreach (var m in k.List(17, c))
                        {
                            byte[] a, nest, v; if (!m.TryGetValue(6, out a) || Mac(a) != on.Mac || !m.TryGetValue(21, out nest)) continue; Dictionary<int, byte[]> d = Kernel.Parse(nest, 0, nest.Length);
                            if (d.TryGetValue(7, out v) && v.Length > 0) { w.Rssi = (sbyte)v[0]; w.Quality = Percent(w.Rssi); w.NoDbm = false; } w.Up = Rate(d, 8); w.Down = Rate(d, 14);
                        }
                        return w;
                    }
            }
            catch (IOException ex) { Debug.WriteLine(ex.Message); }
            return null;
        }
        static int Percent(int dbm) { return Math.Max(0, Math.Min(100, 2 * (dbm + 100))); }       // как считает Windows
        static int Rate(Dictionary<int, byte[]> d, int what) { byte[] nest, v; if (!d.TryGetValue(what, out nest)) return 0; Dictionary<int, byte[]> r = Kernel.Parse(nest, 0, nest.Length); return r.TryGetValue(5, out v) && v.Length >= 4 ? (int)((uint)Int(v) / 10) : r.TryGetValue(1, out v) && v.Length >= 2 ? BitConverter.ToUInt16(v, 0) / 10 : 0; }

        /// <summary>Попросить NetworkManager послушать эфир заново. Не вышло - не страшно: он и сам делает это время от времени.</summary>
        static bool Rescan(string card)
        {
            try { var i = new ProcessStartInfo(Tool.Find("nmcli")) { UseShellExecute = false }; foreach (string a in new[] { "device", "wifi", "rescan", "ifname", card }) i.ArgumentList.Add(a); using (Process p = Process.Start(i)) { if (p.WaitForExit(5000)) return p.ExitCode == 0; try { p.Kill(true); } catch (InvalidOperationException) { } return false; } }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        /// <summary>От 10 до 20 секунд, вызывать не из потока окна. Пустая ошибка - всё получилось.</summary>
        public static List<Bss> Listen(out string connected, out string err)
        {
            connected = ""; err = ""; string on1 = ""; var all = new Dictionary<string, Bss>();
            try
            {
                using (var k = new Kernel())
                {
                    Dictionary<int, string> cards = Cards(k); if (cards.Count == 0) { err = NoModule; return null; }
                    if (Off()) { err = "Wi-Fi на этом компьютере выключен. Включите его в настройках и нажмите \"Проверить ещё раз\"."; return null; }
                    long start = DateTime.UtcNow.ToFileTimeUtc(); bool asked = false; Func<bool> real = () => asked && all.Values.Any(b => b.Heard >= start && b.Ssid != on1);      // слушали по-настоящему: отозвался и кто-то кроме своей точки
                   
                    for (int pass = 0; pass < 2 || pass < 4 && (real() ? all.Values.Any(b => Lost(b, start)) : asked); pass++)
                    {
                        foreach (string c in cards.Values) asked |= Rescan(c); Thread.Sleep(5000);
                        foreach (int c in cards.Keys)
                        {
                            Bss on; List<Bss> l = Heard(k, c, out on); if (on != null) { on1 = on.Ssid; if (connected == "") connected = on1; }
                            foreach (Bss b in l) { string key = b.Mac.ToString("X") + "/" + b.Mhz; Bss old; if (all.TryGetValue(key, out old)) { b.Heard = Math.Max(b.Heard, old.Heard); if (old.Rssi >= b.Rssi) { old.Heard = b.Heard; continue; } } all[key] = b; }
                        }
                    }
                    if (all.Count == 0) err = "Сетей Wi-Fi не слышно.";
                    // Громкую сеть, которая ни разу не отозвалась, и старый канал той же точки убираем. Если послушать заново не дали, верим тому, что помнит ядро
                    bool sure = real(); return all.Values.Where(b => !(sure && Lost(b, start)) && !all.Values.Any(x => x.Mac == b.Mac && x.Mhz != b.Mhz && x.Is24 == b.Is24 && x.Heard > b.Heard)).ToList();
                }
            }
            catch (IOException ex) { err = "Узнать о Wi-Fi не получилось: " + ex.Message; return null; }
        }
    }
}
