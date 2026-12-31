// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// То, что на Windows делает сама система, а на Linux приходится узнавать иначе.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

// Свои вызовы libc и libsmbclient: библиотеку брать из системы, а не из папки программы
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace KdgNetScanner
{
    /// <summary>Соседи по сети: ядро само спрашивает MAC (ARP), когда на адрес что-то отправляют. Права администратора не нужны.</summary>
    static class Neighbors
    {
        public class Entry { public string Mac = "", State = ""; public int Age = -1; }      // Age - сколько секунд назад устройство отвечало; -1 - неизвестно
        static readonly object gate = new object();
        static Dictionary<string, Entry> last = new Dictionary<string, Entry>(); static DateTime read;

        /// <summary>Таблица ядра, не чаще пяти раз в секунду: её одновременно спрашивают десятки потоков.</summary>
        public static Entry Of(uint ip, string card, bool fresh = false)      // fresh - перечитать таблицу ядра, а не взять из памяти
        {
            lock (gate)
            {
                if (fresh || DateTime.UtcNow - read > TimeSpan.FromMilliseconds(200)) { last = Read(); read = DateTime.UtcNow; }
                Entry e; return last.TryGetValue(ip + card, out e) ? e : null;
            }
        }

        // Один и тот же адрес бывает в двух сетях сразу (кабель и Wi-Fi, VPN), поэтому ключ - адрес вместе с картой
        static Dictionary<string, Entry> Read()
        {
            var r = new Dictionary<string, Entry>();
            foreach (string line in Tool.Run("ip", "-s -4 neigh show", 3000).Split('\n'))
            {
                // 192.168.1.1 dev eth0 lladdr 00:11:22:33:44:55 ref 1 used 12/7/3 probes 1 REACHABLE      (used: пользовались / отвечало / менялась, секунд назад)
                string[] p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries); uint ip; if (p.Length < 4 || !Net.TryParse(p[0], out ip)) continue;
                int m = Array.IndexOf(p, "lladdr"), c = Array.IndexOf(p, "dev"); if (c < 0 || c + 1 >= p.Length) continue; byte[] mac = m > 0 && m + 1 < p.Length ? Net.ParseMac(p[m + 1]) : null; int a = Array.IndexOf(p, "used"), age = -1; string[] t = a > 0 && a + 1 < p.Length ? p[a + 1].Split('/') : new string[0]; if (t.Length != 3 || !int.TryParse(t[1], out age)) age = -1;
                r[ip + p[c + 1]] = new Entry { State = p[p.Length - 1], Age = age, Mac = mac == null || mac.All(b => b == 0) ? "" : BitConverter.ToString(mac) };
            }
            return r;
        }
    }

    static class Tool
    {
        /// <summary>Полный путь системной программы. По одному имени .NET сначала ищет в папке сканера и в текущей, и вместо ping запустился бы подложенный туда файл.</summary>
        public static string Find(string name)
        {
            string own = Path.GetDirectoryName(Environment.ProcessPath);
            foreach (string d in ((Environment.GetEnvironmentVariable("PATH") ?? "") + ":/usr/bin:/bin:/usr/sbin:/sbin").Split(':'))
            {
                if (!d.StartsWith("/") || Path.GetFullPath(d).TrimEnd('/') == own) continue; string f = Path.Combine(d, name);
                try { if (File.Exists(f) && (OperatingSystem.IsWindows() || (File.GetUnixFileMode(f) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0)) return f; } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            throw new System.ComponentModel.Win32Exception(2, "Нет программы " + name);
        }
        /// <summary>Открыть страницу или папку так, как это настроено у человека. false - не открылось.</summary>
        public static System.Threading.Tasks.Task<bool> Open(string what)
        {
            return System.Threading.Tasks.Task.Run(() =>
            {
                try { var i = new ProcessStartInfo(Find("xdg-open")) { UseShellExecute = false }; i.ArgumentList.Add(what); using (Process p = Process.Start(i)) return !p.WaitForExit(8000) || p.ExitCode == 0; }
                catch (System.ComponentModel.Win32Exception) { return false; }
            });
        }

        /// <summary>Вывод системной команды; пусто, если её нет или она не успела.</summary>
        public static string Run(string name, string args, int ms) { bool late; return Run(name, args, ms, out late); }
        /// <summary>late - команда есть, но за отведённое время не ответила.</summary>
        public static string Run(string name, string args, int ms, out bool late)
        {
            late = false;
            try
            {
                var i = new ProcessStartInfo(Find(name), args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false }; i.Environment["LC_ALL"] = "C";
                using (Process p = Process.Start(i))
                {
                    var o = p.StandardOutput.ReadToEndAsync(); p.ErrorDataReceived += delegate { }; p.BeginErrorReadLine();
                    if (!p.WaitForExit(ms)) { late = true; try { p.Kill(true); } catch (InvalidOperationException) { } return ""; }
                    return o.Wait(1000) ? o.Result : "";
                }
            }
            catch (System.ComponentModel.Win32Exception) { return ""; }
        }
    }

    partial class WhyProbe
    {
        static bool? LinuxDhcp(string card)
        {
            // В аргументы nmcli передаём только проверенное имя интерфейса и UUID профиля.
            if (!System.Text.RegularExpressions.Regex.IsMatch(card, @"^[a-zA-Z0-9_.-]+$")) return null;
            Guid id;
            if (!Guid.TryParse(Tool.Run("nmcli", "-g GENERAL.CON-UUID device show " + card, 900).Trim(), out id)) return null;
            string mode = Tool.Run("nmcli", "-g ipv4.method connection show uuid " + id, 900).Trim();
            if (mode == "auto") return true;
            if (mode == "manual") return false;
            return null;
        }

        static bool? LinuxProxy()
        {
            foreach (string key in new[] { "http_proxy", "https_proxy", "all_proxy", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" })
                if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(key))) return true;
            bool late; string mode = Tool.Run("gsettings", "get org.gnome.system.proxy mode", 900, out late).Trim();
            if (mode == "'manual'" || mode == "'auto'") return true;
            string dir = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrEmpty(dir) || !Path.IsPathRooted(dir)) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            string kde = Path.Combine(dir, "kioslaverc");
            if (File.Exists(kde) && File.ReadLines(kde).Any(s => System.Text.RegularExpressions.Regex.IsMatch(s, @"^ProxyType\s*=\s*[1-4]\s*$"))) return true;
            return late ? (bool?)null : false;      // настройка есть, но прочитать её не успели: "прокси нет" сказать нельзя
        }
    }

    public partial class Scanner
    {
        internal static string Arp(uint ip, Adapter by, Func<bool> stop = null, bool sure = false)
        {
            ArpFailed = false; uint local = by.Ip; if (ip == local) return Own(local, by.Name);
            try { using (var u = new UdpClient(new IPEndPoint(Net.ToAddress(local), 0))) u.Send(new byte[1], 1, new IPEndPoint(Net.ToAddress(ip), 9)); }
            catch (SocketException) { ArpFailed = true; return null; }      // запрос не ушёл: нет пути до этого адреса или его не пустил этот компьютер
            string card = by.Name; var w = Stopwatch.StartNew();
            return Alive.Ask(fresh => Neighbors.Of(ip, card, fresh), () => Knock(ip, local), () => PingOnce(ip, 700) >= 0 || Answers(ip, local), () => w.ElapsedMilliseconds, () => Thread.Sleep(100), stop ?? (() => false), sure);
        }

        // Любой пакет: по нему ядро ищет устройство, а устаревшую запись о нём перепроверяет
        static void Knock(uint ip, uint local)
        {
            try { using (var u = new UdpClient(new IPEndPoint(Net.ToAddress(local), 0))) u.Send(new byte[1], 1, new IPEndPoint(Net.ToAddress(ip), 9)); } catch (SocketException) { }
        }
        /// <summary>На ping молчит, но жив ли? Отказ в соединении - тоже ответ устройства. Порты из обычного списка: лишнего устройству не посылаем.</summary>
        static bool Answers(uint ip, uint local)
        {
            using (var end = new CancellationTokenSource())
            {
                Func<int, System.Threading.Tasks.Task<bool>> knock = async port =>
                {
                    bool udp = port == 9;
                    using (var s = new Socket(AddressFamily.InterNetwork, udp ? SocketType.Dgram : SocketType.Stream, udp ? ProtocolType.Udp : ProtocolType.Tcp))
                        try
                        {
                            s.Bind(new IPEndPoint(Net.ToAddress(local), 0)); await s.ConnectAsync(new IPEndPoint(Net.ToAddress(ip), port), end.Token).ConfigureAwait(false); if (!udp) return true;
                            await s.SendAsync(new byte[1], SocketFlags.None, end.Token).ConfigureAwait(false); return await s.ReceiveAsync(new byte[16], SocketFlags.None, end.Token).ConfigureAwait(false) >= 0;
                        }
                        catch (SocketException e) { return e.SocketErrorCode == SocketError.ConnectionRefused; }
                        catch (OperationCanceledException) { return false; }
                };
                var all = new[] { 9, 80, 443, 445, 22 }.Select(p => System.Threading.Tasks.Task.Run(() => knock(p))).ToArray(); bool yes = false;
                for (var w = Stopwatch.StartNew(); !yes && w.ElapsedMilliseconds < 700 && !all.All(t => t.IsCompleted); Thread.Sleep(20)) yes = all.Any(t => t.IsCompletedSuccessfully && t.Result);
                yes |= all.Any(t => t.IsCompletedSuccessfully && t.Result); end.Cancel(); try { System.Threading.Tasks.Task.WaitAll(all, 1000); } catch (AggregateException) { }
                return yes;
            }
        }

        static string Own(uint ip, string card)
        {
            foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                if (n.Name == card && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork && Net.ToUint(a.Address) == ip)) { byte[] b = n.GetPhysicalAddress().GetAddressBytes(); return b.Length == 6 ? BitConverter.ToString(b) : ""; }
            return "";
        }
    }

    public partial class SwitchKey
    {
        // Общего хранилища секретов, как в Windows, на Linux нет у всех. Ключ лежит отдельным файлом, читать его может только сам человек
        static byte[] Key()
        {
            string c = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"); if (string.IsNullOrEmpty(c) || !Path.IsPathRooted(c)) c = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            string dir = Path.Combine(c, "KDG_Gold_Scanner"), f = Path.Combine(dir, "secret.key");      // не рядом с программой: её папку могут отдать другому вместе со словом доступа
            try { byte[] k = File.ReadAllBytes(f); if (k.Length == 32) return k; } catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }      // нет файла или его как раз чинит другая копия
            Directory.CreateDirectory(dir); using (Lock(f + ".lock")) return Make(f);
        }
        // Создаёт и чинит ключ одна копия программы за раз
        static FileStream Lock(string f)
        {
            for (int i = 0; ; i++) try { return new FileStream(f, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); } catch (IOException) { if (i >= 30) throw; Thread.Sleep(100); }
        }
        static byte[] Make(string f)
        {
            if (File.Exists(f))      // пока ждали, другая копия могла его уже починить
            {
                byte[] k = File.ReadAllBytes(f); if (k.Length == 32) return k;
                File.Move(f, f + ".old-" + Guid.NewGuid().ToString("N"));      // испорчен: откладываем, а не стираем
            }
            // Готовим в стороне и ставим на место целиком: вторая копия программы не увидит недописанный ключ. Успела раньше нас - берём её ключ
            byte[] n = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32); string part = f + ".new-" + Guid.NewGuid().ToString("N");
            using (var w = new FileStream(part, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = OperatingSystem.IsWindows() ? null : UnixFileMode.UserRead | UnixFileMode.UserWrite })) { w.Write(n, 0, n.Length); w.Flush(true); }
            try { File.Move(part, f, false); return n; }
            catch (IOException) { File.Delete(part); byte[] k = File.ReadAllBytes(f); if (k.Length != 32) throw; return k; }
        }
        public static string Hide(string word)
        {
            byte[] t = System.Text.Encoding.UTF8.GetBytes(word), nonce = System.Security.Cryptography.RandomNumberGenerator.GetBytes(12), tag = new byte[16], c = new byte[t.Length];
            using (var a = new System.Security.Cryptography.AesGcm(Key(), 16)) a.Encrypt(nonce, t, c, tag, Salt);
            return Convert.ToBase64String(nonce.Concat(tag).Concat(c).ToArray());
        }
        /// <summary>Пусто, если прочитать нельзя.</summary>
        public string Word
        {
            get
            {
                try
                {
                    byte[] b = Convert.FromBase64String(Secret); if (b.Length < 28) return ""; var t = new byte[b.Length - 28];
                    using (var a = new System.Security.Cryptography.AesGcm(Key(), 16)) a.Decrypt(b.AsSpan(0, 12), b.AsSpan(28), b.AsSpan(12, 16), t, Salt);
                    return System.Text.Encoding.UTF8.GetString(t);
                }
                catch (System.Security.Cryptography.CryptographicException) { return ""; } catch (FormatException) { return ""; } catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; }
            }
        }
    }

    public static partial class Advice
    {
        static string File1(string path) { try { return File.ReadAllText(path).Trim(); } catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; } }      // у выключенной карты скорость не читается
        static long Num(string path) { long n; return long.TryParse(File1(path), out n) && n > 0 ? n : 0; }

        /// <summary>Настоящие подключённые карты: у виртуальных (VPN, мосты, контейнеры) нет папки device. Вызывать не из потока окна.</summary>
        public static List<Nic> Cards()
        {
            var l = new List<Nic>();
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                string d = "/sys/class/net/" + ni.Name + "/"; if (!Directory.Exists(d + "device") || File1(d + "operstate") != "up") continue;
                var n = new Nic { Name = ni.Name, Mac = BitConverter.ToString(ni.GetPhysicalAddress().GetAddressBytes()), Model = Model(d), Wired = !Net.OnAir(ni), Speed = Num(d + "speed"), Packets = Num(d + "statistics/rx_packets"), Errors = Num(d + "statistics/rx_errors") };
                if (n.Wired)
                {
                    string duplex = File1(d + "duplex");
                    n.Half = duplex == "half";
                    n.Full = duplex == "full";
                    Limits(n, Tool.Run("ethtool", ni.Name, 3000));
                }
                else if (n.Speed <= 0)
                {
                    var wifi = Air.Linked(ni.Name);
                    if (wifi != null) n.Speed = wifi.Down > 0 ? wifi.Down : wifi.Up;
                }
                var p = ni.GetIPProperties(); var u = p.UnicastAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork); if (u != null) { n.Ip = Net.ToUint(u.Address); n.Mask = Net.ToUint(u.IPv4Mask); }
                var g = p.GatewayAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork && !x.Address.Equals(IPAddress.Any)); if (g != null) n.Gateway = Net.ToUint(g.Address);
                l.Add(n);
            }
            return l.OrderByDescending(n => n.Gateway != 0).ToList();
        }
        static string Model(string d)
        {
            string m = ""; foreach (string s in Tool.Run("udevadm", "info -q property -p " + d.TrimEnd('/'), 3000).Split('\n')) if (s.StartsWith("ID_MODEL_FROM_DATABASE=")) m = s.Substring(23); return m;
        }
        /// <summary>Предел карты и ручная скорость из вывода ethtool.</summary>
        static void Limits(Nic n, string text)
        {
            n.Can = SpeedWhy.Supported(text, out n.PeerCan);
            if (n.Can < n.Speed) n.Can = 0;
            n.Forced = System.Text.RegularExpressions.Regex.IsMatch(text, @"Auto-negotiation: off") && n.Can > 0;
        }
    }

    /// <summary>Установки в систему пока нет: программа работает из своей папки.</summary>
    static class Setup
    {
        public static string Me { get { return Environment.ProcessPath; } }
        public static bool Here { get { return false; } }
    }
}
