// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// 1.39 (Тим 23.12.2026): виртуальные машины, которые работают на этом же ПК. Название берём у самой программы
// (VirtualBox, Hyper-V, VMware Workstation) и сопоставляем по MAC. Только чтение и только работающие машины.
// Программа не ответила или нет прав - молча остаёмся при определении по MAC: ни окон, ни запросов прав.
// Название дал человек, поэтому в общую базу, ответы и местный обмен оно не уходит (только показ на этом ПК).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace KdgNetScanner
{
    public static class VmHere
    {
        static readonly object gate = new object();
        // У каждой программы свой список: зависшая не мешает другим показать своё
        static readonly Dictionary<string, Dictionary<string, string>> bySource = new Dictionary<string, Dictionary<string, string>>();
        static Dictionary<string, string> names = new Dictionary<string, string>();
        static readonly Dictionary<string, Thread> running = new Dictionary<string, Thread>();
        static readonly HashSet<Process> children = new HashSet<Process>();
        static readonly Dictionary<string, string> sourceOf = new Dictionary<string, string>();      // MAC - какой программой назван
        static readonly Dictionary<string, DateTime> asked = new Dictionary<string, DateTime>();      // когда начат последний опрос программы
        /// <summary>Последний опрос этой программы идёт дольше 3 минут: её прежние названия могли устареть (машину перенесли). Под gate.</summary>
        static bool Hung(string src) { Thread th; DateTime t; return running.TryGetValue(src, out th) && th.IsAlive && asked.TryGetValue(src, out t) && (DateTime.UtcNow - t).TotalMinutes > 3; }
        static readonly Dictionary<string, DateTime> fresh = new Dictionary<string, DateTime>();      // когда источник ответил: зависший - через 3 минуты его прежние названия не в счёт
        static DateTime at = DateTime.MinValue;
        const int MaxVms = 100, Wait = 5000, Budget = 15000;
        static volatile bool closing;

        /// <summary>Название работающей машины этого ПК с таким MAC, или null.</summary>
        public static string Name(string mac)
        {
            if (string.IsNullOrEmpty(mac)) return null;
            lock (gate)
            {
                string n, src; mac = mac.ToUpperInvariant();
                if (!names.TryGetValue(mac, out n)) return null;
                return sourceOf.TryGetValue(mac, out src) && !Hung(src) ? n : null;      // ответ не стареет сам: только если новый опрос программы завис      // программа давно не отвечала - не утверждаем
            }
        }

        /// <summary>Перечитать (не чаще раза в минуту). Вызывать не из потока окна. changed - вызывается, если названия изменились.</summary>
        public static void Refresh(Action changed)
        {
            lock (gate) { if (closing || (DateTime.UtcNow - at).TotalSeconds < 60) return; at = DateTime.UtcNow; }
            Start("vbox", VirtualBox, changed); Start("hyperv", HyperV, changed); Start("vmware", VMware, changed);
        }

        /// <summary>При закрытии программы: дочерние VBoxManage, которые ещё работают, завершаем.</summary>
        public static void Stop()
        {
            closing = true; Process[] p; lock (gate) p = children.ToArray();
            foreach (Process x in p) try { if (!x.HasExited) { x.Kill(); x.WaitForExit(1000); } } catch (Exception ex) { Debug.WriteLine(ex); }
            Thread[] t; lock (gate) t = running.Values.ToArray(); foreach (Thread th in t) th.Join(300);      // поток мог как раз запускать процесс: даём ему увидеть closing
            lock (gate) p = children.ToArray();
            foreach (Process x in p) try { if (!x.HasExited) x.Kill(); } catch (Exception ex) { Debug.WriteLine(ex); }
        }

        static void Start(string source, Action<Dictionary<string, string>> read, Action changed)
        {
            lock (gate) { Thread t; if (running.TryGetValue(source, out t) && t.IsAlive) return; }      // прежний опрос этой программы ещё висит - не копим потоки
            var th = new Thread(() =>
            {
                var found = new Dictionary<string, string>();
                try { read(found); } catch (Exception ex) { Debug.WriteLine(ex); }
                bool diff;
                lock (gate)
                {
                    bySource[source] = found; fresh[source] = DateTime.UtcNow;
                    var all = new Dictionary<string, string>(); var twice = new HashSet<string>(); sourceOf.Clear();
                    foreach (var src in bySource) { if (Hung(src.Key)) continue;
                        foreach (var kv in src.Value) { string n; if (kv.Value == "\0" || all.TryGetValue(kv.Key, out n) && n != kv.Value) twice.Add(kv.Key); else { string was; if (!all.ContainsKey(kv.Key) || !sourceOf.TryGetValue(kv.Key, out was) || fresh[src.Key] > fresh[was]) sourceOf[kv.Key] = src.Key; all[kv.Key] = kv.Value; } } }      // два источника с одним именем: срок по свежему
                    foreach (string m in twice) all.Remove(m);      // один MAC у двух разных машин - не угадываем
                    diff = all.Count != names.Count || all.Any(kv => { string n; return !names.TryGetValue(kv.Key, out n) || n != kv.Value; });
                    names = all;
                }
                if (diff && changed != null && !closing) try { changed(); } catch (Exception ex) { Debug.WriteLine(ex); }
            }) { IsBackground = true, Name = "vm-" + source };
            lock (gate) { running[source] = th; asked[source] = DateTime.UtcNow; }
            th.Start();
        }

        static void Add(Dictionary<string, string> to, string mac, string name)
        {
            mac = Regex.Replace(mac ?? "", "[^0-9A-Fa-f]", "").ToUpperInvariant(); name = Clean(name);
            if (mac.Length != 12 || name == "" || to.Count >= MaxVms * 4) return;
            string key = string.Join("-", Enumerable.Range(0, 6).Select(i => mac.Substring(i * 2, 2)).ToArray());
            if (!Kind.IsVirtual(key)) return;      // только виртуальные MAC: чужой настоящий адрес не переименуем
            string had; if (to.TryGetValue(key, out had) && had != name) to[key] = "\0"; else if (had == null) to[key] = name;
        }

        /// <summary>Название чужое: без служебных знаков, без начала формулы для Excel, не длиннее 80.</summary>
        static string Clean(string s)
        {
            s = new string((s ?? "").Where(c => !char.IsControl(c) && c != '\uFEFF').ToArray()).Trim();
            while (s != "" && "=+-@ \t".IndexOf(s[0]) >= 0) s = s.Substring(1);      // "- =1+1" тоже
            return s.Length > 80 ? s.Substring(0, 80) : s;
        }

        // --- VirtualBox: только работающие (list runningvms), затем showvminfo --machinereadable (name=, macaddressN=)
        static void VirtualBox(Dictionary<string, string> to)
        {
            string dir = null;
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Oracle\VirtualBox")) if (k != null) dir = k.GetValue("InstallDir") as string;
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Oracle\VirtualBox");
            string exe = Path.Combine(dir, "VBoxManage.exe"); if (!Local(exe) || !File.Exists(exe)) return;
            var sw = Stopwatch.StartNew(); bool late;
            var ids = Regex.Matches(Run(exe, "list runningvms", out late), @"\{([0-9a-fA-F-]{36})\}").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().Take(MaxVms).ToList();
            int misses = 0;
            foreach (string id in ids)
            {
                if (closing || sw.ElapsedMilliseconds > Budget || misses >= 2) break;      // общий срок и два зависания подряд - дальше не ждём
                string info = Run(exe, "showvminfo " + id + " --machinereadable", out late), name = ""; if (late) { misses++; continue; } misses = 0;
                Match n = Regex.Match(info, "^name=\"(.*)\"\\r?$", RegexOptions.Multiline); if (n.Success) name = n.Groups[1].Value;
                foreach (Match m in Regex.Matches(info, "^macaddress\\d+=\"([0-9A-Fa-f]{12})\"", RegexOptions.Multiline)) Add(to, m.Groups[1].Value, name);
            }
        }

        static string Run(string exe, string args, out bool late)
        {
            late = false;
            var p = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
            if (closing) { late = true; return ""; }
            using (Process x = Process.Start(p))
            {
                lock (gate) children.Add(x);
                if (closing) { try { x.Kill(); } catch (Exception) { } late = true; lock (gate) children.Remove(x); return ""; }      // Stop прошёл между запуском и регистрацией
                try
                {
                    var output = x.StandardOutput.ReadToEndAsync(); x.StandardError.ReadToEndAsync();
                    if (!x.WaitForExit(Wait)) { late = true; try { x.Kill(); x.WaitForExit(1000); } catch (Exception ex) { Debug.WriteLine(ex); } return ""; }
                    return output.Wait(1000) ? output.Result : "";
                }
                finally { lock (gate) children.Remove(x); }
            }
        }

        // --- Hyper-V: WMI root\virtualization\v2, только включённые (EnabledState 2). Без прав администратора Hyper-V - отказ, молча пропускаем.
        // Запрос полусинхронный: срок ограничивает каждую порцию, а зависший целиком опрос держит только свой поток (см. Start).
        static void HyperV(Dictionary<string, string> to)
        {
            var scope = new ManagementScope(@"\\.\root\virtualization\v2", new ConnectionOptions { Timeout = TimeSpan.FromSeconds(5) });
            scope.Connect();
            var vms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var opt = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(5), ReturnImmediately = true, Rewindable = false };
            using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Name, ElementName FROM Msvm_ComputerSystem WHERE Caption = 'Virtual Machine' AND EnabledState = 2"), opt))
                foreach (ManagementObject o in s.Get().Cast<ManagementObject>().Take(MaxVms)) vms[(string)o["Name"] ?? ""] = (string)o["ElementName"] ?? "";
            if (vms.Count == 0) return;
            foreach (string cls in new[] { "Msvm_SyntheticEthernetPortSettingData", "Msvm_EmulatedEthernetPortSettingData" })
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT InstanceID, Address FROM " + cls), opt))
                    foreach (ManagementObject o in s.Get().Cast<ManagementObject>().Take(MaxVms * 4))
                    {
                        Match m = Regex.Match((string)o["InstanceID"] ?? "", @"^Microsoft:([0-9A-Fa-f-]{36})", RegexOptions.IgnoreCase); string name;
                        if (m.Success && vms.TryGetValue(m.Groups[1].Value, out name)) Add(to, (string)o["Address"], name);
                    }
        }

        // --- VMware Workstation: список машин пользователя (inventory.vmls) и их .vmx; только местные диски и только работающие (рядом папка .lck)
        static void VMware(Dictionary<string, string> to)
        {
            string list = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"VMware\inventory.vmls");
            if (!Local(list) || !File.Exists(list) || new FileInfo(list).Length > 1 << 20) return;
            foreach (Match m in Regex.Matches(Read(list), "^vmlist\\d+\\.config\\s*=\\s*\"([^\"]+\\.vmx)\"", RegexOptions.Multiline | RegexOptions.IgnoreCase).Cast<Match>().Take(MaxVms))
            {
                if (closing) return;
                try
                {
                    string vmx = m.Groups[1].Value;
                    if (!Local(vmx) || !File.Exists(vmx) || new FileInfo(vmx).Length > 1 << 20) continue;
                    if (!Directory.Exists(vmx + ".lck")) continue;      // выключена: папку <имя>.vmx.lck VMware держит, пока машина работает
                    string text = Read(vmx), name = Path.GetFileNameWithoutExtension(vmx);
                    Match n = Regex.Match(text, "^displayName\\s*=\\s*\"([^\"]*)\"", RegexOptions.Multiline | RegexOptions.IgnoreCase); if (n.Success && n.Groups[1].Value.Trim() != "") name = n.Groups[1].Value;
                    foreach (Match a in Regex.Matches(text, "^ethernet(\\d+)\\.(generatedAddress|address)\\s*=\\s*\"([0-9A-Fa-f:]{17})\"", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                        if (!Regex.IsMatch(text, "^ethernet" + a.Groups[1].Value + "\\.present\\s*=\\s*\"FALSE\"", RegexOptions.Multiline | RegexOptions.IgnoreCase)) Add(to, a.Groups[3].Value, name);
                }
                catch (Exception ex) { Debug.WriteLine(ex); }      // одна недоступная машина не мешает остальным
            }
        }

        /// <summary>Только абсолютный путь на местном несъёмном диске: сетевой путь заставил бы Windows обращаться к чужому серверу.</summary>
        static bool Local(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || path.Contains("..") || path.Contains("~") || path.Length < 4 || !char.IsLetter(path[0]) || path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0) return false;      // только "C:\...", не "C:vm" и не UNC
                string root = Path.GetPathRoot(path); if (root == null || root.Length < 2 || root[1] != ':' || new DriveInfo(root).DriveType != DriveType.Fixed) return false;      // сначала диск: к сетевому не обращаемся
                var parts = new List<string>(); for (string p = path; !string.IsNullOrEmpty(p) && p.Length > 3; p = Path.GetDirectoryName(p)) parts.Add(p);
                parts.Reverse();      // от корня вниз: ссылку на сетевую папку видим раньше, чем заглянем за неё
                foreach (string p in parts) { FileAttributes a; try { a = File.GetAttributes(p); } catch (Exception) { return false; } if ((a & FileAttributes.ReparsePoint) != 0) return false; }      // не прочитали - не берём
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Файлы VMware: кодировка объявлена в самом файле (.encoding = "windows-1251"), по умолчанию UTF-8.</summary>
        static string Read(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            Match m = Regex.Match(Encoding.ASCII.GetString(b), "^\\.encoding\\s*=\\s*\"([A-Za-z0-9_-]{2,20})\"", RegexOptions.Multiline);
            Encoding e = Encoding.UTF8;
            if (m.Success) try { e = Encoding.GetEncoding(m.Groups[1].Value); } catch (ArgumentException) { }
            return e.GetString(b).TrimStart('\uFEFF');      // BOM в начале мешает первой строке
        }
    }
}
