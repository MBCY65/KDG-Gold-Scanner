// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace KdgNetScanner
{
    /// <summary>Имя и пароль администратора чужого компьютера для команды "Выключить или перезагрузить" (Тим 31.12.2026).
    /// Спрашивает своим окном сама Windows. Пароль живёт только в памяти на время одной команды: не сохраняется, в журналы и в командную строку не попадает.</summary>
    sealed class PowerLogin : IDisposable
    {
        internal string User = ""; internal string Domain;      // Domain null - имя вида user@domain
        // Закреплён в памяти с рождения: иначе сборщик мусора переносит массив и оставляет копию пароля на прежнем месте
        internal char[] secret = new char[0]; GCHandle hold;
        public void Dispose() { Array.Clear(secret, 0, secret.Length); secret = new char[0]; if (hold.IsAllocated) hold.Free(); }

        /// <summary>Компьютер не признал вход или прав мало: имеет смысл спросить другую учётную запись. 1909 (заблокирована) сюда не входит: новые попытки только продлят запрет.</summary>
        internal static bool Refused(int code) { return code == 5 || code == 86 || code == 1326 || code == 1327 || code == 1331 || code == 1385; }

        /// <summary>Что написать в окне входа. tried - имя и пароль уже вводили.</summary>
        internal static string Why(int code, bool tried, string name)
        {
            return !tried ? Lang.F("Компьютер {0} не принял вашу учётную запись или у неё нет там прав администратора. Введите имя и пароль администратора компьютера {0}, а не того, за которым вы сейчас работаете. Сканер их не сохраняет.", name)
                : code == 5 ? Lang.F("Компьютер {0} отказал в доступе. У этой учётной записи может не быть там прав администратора, или Windows на том компьютере не даёт их по сети местным учётным записям. Можно ввести другую учётную запись администратора компьютера {0}.", name)
                : code != 86 && code != 1326 ? Lang.F("Компьютер {0} не пустил эту учётную запись: {1}\n\nМожно ввести другую учётную запись администратора компьютера {0}.", name, new Win32Exception(code).Message)      // вход ограничен (1327, 1385) или запись отключена (1331)
                : Lang.F("Имя или пароль не подошли. Введите имя и пароль администратора компьютера {0}, а не того, за которым вы сейчас работаете.", name);
        }

        /// <summary>"admin" - учётная запись того компьютера, "ПК\admin" и "admin@домен" - как ввели.</summary>
        internal static string[] Split(string typed, string host)
        {
            typed = typed.Trim(); int i = typed.IndexOf('\\'); if (i >= 0) { string d = typed.Substring(0, i); return new[] { typed.Substring(i + 1), d == "" || d == "." ? host : d }; }
            return typed.Contains("@") ? new[] { typed, null } : new[] { typed, host };
        }

        /// <summary>Окно входа Windows. null - человек передумал.</summary>
        internal static PowerLogin Ask(IntPtr owner, string title, string text, string host, int error)
        {
            var info = new CREDUI_INFO { hwndParent = owner, pszCaptionText = title, pszMessageText = text }; info.cbSize = Marshal.SizeOf(typeof(CREDUI_INFO));
            IntPtr buf; uint size, pack = 0; bool save = false;
            int r = CredUIPromptForWindowsCredentialsW(ref info, error, ref pack, IntPtr.Zero, 0, out buf, out size, ref save, 1 /* CREDUIWIN_GENERIC: обычные имя и пароль */);
            if (r == 1223) return null; if (r != 0) throw new Win32Exception(r);
            return Take(buf, size, host);
        }
        /// <summary>Достать имя и пароль из ответа окна и сразу стереть его.</summary>
        internal static PowerLogin Take(IntPtr buf, uint size, string host)
        {
            char[] user = new char[514], domain = new char[338], pass = new char[257]; GCHandle pin = GCHandle.Alloc(pass, GCHandleType.Pinned); int u = user.Length, d = domain.Length, p = pass.Length;
            try
            {
                if (!CredUnPackAuthenticationBufferW(1, buf, size, user, ref u, domain, ref d, pass, ref p)) throw new Win32Exception();
                string name = Text(user), at = Text(domain); string[] who = Split(at == "" ? name : at + "\\" + name, host);
                int n = Array.IndexOf(pass, '\0'); var l = new PowerLogin { User = who[0], Domain = who[1], secret = new char[(n < 0 ? pass.Length : n) + 1] }; l.hold = GCHandle.Alloc(l.secret, GCHandleType.Pinned); Array.Copy(pass, l.secret, l.secret.Length - 1); return l;
            }
            finally { Array.Clear(pass, 0, pass.Length); pin.Free(); for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0); Marshal.FreeCoTaskMem(buf); }
        }
        static string Text(char[] c) { int n = Array.IndexOf(c, '\0'); return new string(c, 0, n < 0 ? c.Length : n); }

        /// <summary>Запустить программу так, чтобы по сети она называла эту учётную запись (как runas /netonly): на своём компьютере права не меняются. Ответ - код завершения, -1 - не ответила за минуту.
        /// Не запустилась - исключение: это отказ этого компьютера, а не того. Папка указана явно: унаследованная могла быть сетевой, и вход ушёл бы туда.</summary>
        internal int Run(string exe, string args)
        {
            var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(typeof(STARTUPINFO)); PROCESS_INFORMATION pi;
            if (!CreateProcessWithLogonW(User, Domain, hold.AddrOfPinnedObject(), 2 /* LOGON_NETCREDENTIALS_ONLY */, exe, new StringBuilder("\"" + exe + "\" " + args), 0x08000000 /* без окна */, IntPtr.Zero, Environment.SystemDirectory, ref si, out pi)) throw new Win32Exception();
            try
            {
                int w = WaitForSingleObject(pi.hProcess, 60000), code; if (w == 258 /* WAIT_TIMEOUT */) { TerminateProcess(pi.hProcess, 1); return -1; }
                if (w != 0 || !GetExitCodeProcess(pi.hProcess, out code)) throw new Win32Exception(); return code;
            }
            finally { CloseHandle(pi.hThread); CloseHandle(pi.hProcess); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CREDUI_INFO { public int cbSize; public IntPtr hwndParent; public string pszMessageText, pszCaptionText; public IntPtr hbmBanner; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO { public int cb; public string lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
        [DllImport("credui.dll", CharSet = CharSet.Unicode)]
        static extern int CredUIPromptForWindowsCredentialsW(ref CREDUI_INFO info, int error, ref uint package, IntPtr inBuf, uint inSize, out IntPtr outBuf, out uint outSize, ref bool save, int flags);
        [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredUnPackAuthenticationBufferW(int flags, IntPtr buf, uint size, [Out] char[] user, ref int userLen, [Out] char[] domain, ref int domainLen, [Out] char[] pass, ref int passLen);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateProcessWithLogonW(string user, string domain, IntPtr password, int logon, string app, StringBuilder line, int flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll", SetLastError = true)] static extern int WaitForSingleObject(IntPtr h, int ms);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetExitCodeProcess(IntPtr h, out int code);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, int code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    }
}
