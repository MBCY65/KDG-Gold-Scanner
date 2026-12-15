// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Общие папки для Linux: системная библиотека libsmbclient, та же, которой пользуется файловый менеджер.
// Чужой код и чужие ответы живут в отдельном процессе: его можно остановить, и его сбой не уронит программу.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace KdgNetScanner
{
    /// <summary>Всегда гостем: ни имя пользователя, ни пароль этого компьютера никуда не уходят.</summary>
    public static class Smb
    {
        const string Lib = "libsmbclient.so.0"; const int Denied = 13, NoLibrary = 1000;
        delegate void Auth(IntPtr server, IntPtr share, IntPtr group, int groupMax, IntPtr user, int userMax, IntPtr pass, int passMax);
        [DllImport(Lib)] static extern IntPtr smbc_new_context();
        [DllImport(Lib)] static extern IntPtr smbc_init_context(IntPtr c);
        [DllImport(Lib)] static extern IntPtr smbc_set_context(IntPtr c);
        [DllImport(Lib)] static extern void smbc_setTimeout(IntPtr c, int ms);
        [DllImport(Lib)] static extern void smbc_setFunctionAuthData(IntPtr c, Auth f);
        [DllImport(Lib)] static extern void smbc_setOptionUseKerberos(IntPtr c, int on);
        [DllImport(Lib)] static extern void smbc_setOptionUseCCache(IntPtr c, int on);
        [DllImport(Lib, SetLastError = true)] static extern int smbc_opendir([MarshalAs(UnmanagedType.LPUTF8Str)] string url);
        [DllImport(Lib)] static extern IntPtr smbc_readdir(int h);
        [DllImport(Lib)] static extern int smbc_closedir(int h);

        [DllImport("libc")] static extern int getppid();
        static void Guest(IntPtr server, IntPtr share, IntPtr group, int groupMax, IntPtr user, int userMax, IntPtr pass, int passMax)
        {
            byte[] name = Encoding.ASCII.GetBytes("guest"); if (userMax > name.Length) { Marshal.Copy(name, 0, user, name.Length); Marshal.WriteByte(user, name.Length, 0); } if (passMax > 0) Marshal.WriteByte(pass, 0);
        }
        static readonly Auth keep = Guest;      // чтобы сборщик мусора не убрал его, пока библиотека работает

        /// <summary>Отдельный процесс: KDG_Gold_Scanner /shares адрес. Строка на папку: "+имя" - открыта, "-имя" - закрыта; "!код" - список не получен.</summary>
        public static int Child(string[] args)
        {
            uint ip; if (args.Length != 2 || !Net.TryParse(args[1], out ip) || !ShareResult.Near(ip)) return 1; Console.OutputEncoding = new UTF8Encoding(false); int boss = getppid();
            // Сканер закрыли или он перестал ждать: дальше к устройству не обращаемся
            new System.Threading.Thread(() => { for (int i = 0; i < 80 && getppid() == boss; i++) System.Threading.Thread.Sleep(200); Environment.Exit(1); }) { IsBackground = true, Name = "boss" }.Start();
            string at = "smb://" + Net.ToText(ip);
            try
            {
                IntPtr c = smbc_new_context(); if (c == IntPtr.Zero) { Console.WriteLine("!5"); return 0; }
                smbc_setTimeout(c, 5000); smbc_setFunctionAuthData(c, keep); smbc_setOptionUseKerberos(c, 0); smbc_setOptionUseCCache(c, 0);
                if (smbc_init_context(c) == IntPtr.Zero) { Console.WriteLine("!5"); return 0; } smbc_set_context(c);
                int h = smbc_opendir(at + "/"); if (h < 0) { Console.WriteLine("!" + Marshal.GetLastWin32Error()); return 0; }
                var l = new List<string>(); IntPtr e;
                while (l.Count < 500 && (e = smbc_readdir(h)) != IntPtr.Zero)
                {
                    // smbc_dirent: тип, длина, длина примечания, примечание, длина имени, имя. 3 - папка
                    if (Marshal.ReadInt32(e) != 3) continue; string s = Marshal.PtrToStringUTF8(e + 8 + 2 * IntPtr.Size + 4);
                    if (!string.IsNullOrEmpty(s) && !s.EndsWith("$") && !s.Any(char.IsControl)) l.Add(s);
                }
                smbc_closedir(h); l.Sort(StringComparer.CurrentCultureIgnoreCase); Console.WriteLine("="); int no = 0;
                foreach (string s in l)
                {
                    // Отказы считаем: после трёх остальные не пробуем, иначе NAS заблокирует этот компьютер за подбор пароля
                    int code = 0; if (no < 3) { int f = smbc_opendir(at + "/" + Uri.EscapeDataString(s)); if (f >= 0) smbc_closedir(f); else code = Marshal.GetLastWin32Error(); }
                    if (code == Denied || code == 1) no++; Console.WriteLine((code == Denied || code == 1 ? "-" : no < 3 && code == 0 ? "+" : "?") + s);
                }
                Console.WriteLine(".");
            }
            catch (DllNotFoundException) { Console.WriteLine("!" + NoLibrary); }
            return 0;
        }

        /// <summary>over - обращение к устройству закончилось.</summary>
        public static ShareResult Read(uint ip, Func<bool> need, Action over) { try { return Read(ip, need); } finally { over(); } }
        static ShareResult Read(uint ip, Func<bool> need)
        {
            var r = new ShareResult(); var l = new List<string>();
            using (var p = new Process { StartInfo = new ProcessStartInfo(Environment.ProcessPath) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 } })
            {
                p.StartInfo.ArgumentList.Add("/shares"); p.StartInfo.ArgumentList.Add(Net.ToText(ip));
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (l) l.Add(e.Data); }; p.ErrorDataReceived += (s, e) => { if (e.Data != null) Debug.WriteLine(e.Data); }; p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                // Остановили или сеть сменилась: дочерний процесс снимаем сразу, дальше к устройству он не обращается
                var w = Stopwatch.StartNew(); bool end; while (!(end = p.WaitForExit(200)) && w.ElapsedMilliseconds < 16000 && need()) { }
                if (end) p.WaitForExit(); else try { p.Kill(); } catch (InvalidOperationException) { }
            }
            lock (l)
            {
                foreach (string s in l) if (s.Length > 1 && "+-?".IndexOf(s[0]) >= 0) { r.Shares.Add(s.Substring(1)); if (s[0] == '-') r.Locked.Add(s.Substring(1)); else if (s[0] == '?') r.Unsure.Add(s.Substring(1)); }
                string bad = l.FirstOrDefault(s => s.StartsWith("!")); int code; int.TryParse(bad == null ? "" : bad.Substring(1), out code);
                r.Note = bad == null ? !l.Contains("=") || !l.Contains(".") ? "(не ответило)" : r.Shares.Count == 0 ? "(нет)" : "" : code == Denied || code == 1 ? "(нужен вход)" : code == NoLibrary ? "(нет библиотеки libsmbclient)" : code == 110 || code == 111 || code == 113 ? "(не ответило)" : "(ошибка " + code + ")";
            }
            return r;
        }
    }
}
