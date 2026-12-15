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
        public class Entry { public string Mac = "", State = ""; }
        static readonly object gate = new object();
        static Dictionary<uint, Entry> last = new Dictionary<uint, Entry>(); static DateTime read;

        /// <summary>Таблица ядра, не чаще пяти раз в секунду: её одновременно спрашивают десятки потоков.</summary>
        public static Entry Of(uint ip)
        {
            lock (gate)
            {
                if (DateTime.UtcNow - read > TimeSpan.FromMilliseconds(200)) { last = Read(); read = DateTime.UtcNow; }
                Entry e; return last.TryGetValue(ip, out e) ? e : null;
            }
        }

        static Dictionary<uint, Entry> Read()
        {
            var r = new Dictionary<uint, Entry>();
            foreach (string line in Tool.Run("ip", "-4 neigh show", 3000).Split('\n'))
            {
                // 192.168.1.1 dev eth0 lladdr 00:11:22:33:44:55 REACHABLE
                string[] p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries); uint ip; if (p.Length < 4 || !Net.TryParse(p[0], out ip)) continue;
                int m = Array.IndexOf(p, "lladdr"); byte[] mac = m > 0 && m + 1 < p.Length ? Net.ParseMac(p[m + 1]) : null;
                r[ip] = new Entry { State = p[p.Length - 1], Mac = mac == null || mac.All(b => b == 0) ? "" : BitConverter.ToString(mac) };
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
        public static string Run(string name, string args, int ms)
        {
            try
            {
                var i = new ProcessStartInfo(Find(name), args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false }; i.Environment["LC_ALL"] = "C";
                using (Process p = Process.Start(i))
                {
                    var o = p.StandardOutput.ReadToEndAsync(); p.ErrorDataReceived += delegate { }; p.BeginErrorReadLine();
                    if (!p.WaitForExit(ms)) { try { p.Kill(true); } catch (InvalidOperationException) { } return ""; }
                    return o.Wait(1000) ? o.Result : "";
                }
            }
            catch (System.ComponentModel.Win32Exception) { return ""; }
        }
    }

    public partial class Scanner
    {
        static string Arp(uint ip, uint local)
        {
            if (ip == local) return Own(local);
            try { using (var u = new UdpClient(new IPEndPoint(Net.ToAddress(local), 0))) u.Send(new byte[1], 1, new IPEndPoint(Net.ToAddress(ip), 9)); }
            catch (SocketException) { return null; }      // нет пути до этого адреса
            bool asked = false;
            for (var w = Stopwatch.StartNew(); w.ElapsedMilliseconds < 9000; Thread.Sleep(100))
            {
                Neighbors.Entry e = Neighbors.Of(ip); if (e == null) { if (w.ElapsedMilliseconds > 3500) return null; continue; }
                if (e.State == "FAILED" && w.ElapsedMilliseconds > 400) return null;
                if (e.Mac == "") continue;
                if (e.State == "REACHABLE" || e.State == "PERMANENT" || e.State == "NOARP") return e.Mac;
                // Запись старая: ядро перепроверяет её несколько секунд. Ответ на ping решает сразу
                if (!asked) { asked = true; if (PingOnce(ip, 700) >= 0) return e.Mac; }
            }
            return null;
        }

        static string Own(uint ip)
        {
            foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                if (n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork && Net.ToUint(a.Address) == ip)) { byte[] b = n.GetPhysicalAddress().GetAddressBytes(); return b.Length == 6 ? BitConverter.ToString(b) : ""; }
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
            if (File.Exists(f)) { byte[] k = File.ReadAllBytes(f); if (k.Length == 32) return k; }
            Directory.CreateDirectory(dir); byte[] n = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            using (var w = new FileStream(f, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = OperatingSystem.IsWindows() ? null : UnixFileMode.UserRead | UnixFileMode.UserWrite })) w.Write(n, 0, n.Length);
            return n;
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
                var n = new Nic { Name = ni.Name, Model = Model(d), Wired = !Directory.Exists(d + "wireless"), Speed = Num(d + "speed"), Packets = Num(d + "statistics/rx_packets"), Errors = Num(d + "statistics/rx_errors") };
                if (n.Wired) { n.Half = n.Speed > 0 && File1(d + "duplex") == "half"; Limits(n, Tool.Run("ethtool", ni.Name, 3000)); }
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
            var m = System.Text.RegularExpressions.Regex.Match(text, @"Supported link modes:(.*?)Supported pause", System.Text.RegularExpressions.RegexOptions.Singleline);
            foreach (System.Text.RegularExpressions.Match x in System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, @"(\d+)base")) n.Can = Math.Max(n.Can, long.Parse(x.Groups[1].Value));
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
