// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Установка и удаление. Сканер работает и без установки. Кто хочет большего, выбирает в меню "Установить на этот компьютер":
// этот же exe показывает короткое окно, а после согласия перезапускает себя с правами администратора (/install). Подтверждение Windows одно.
// Всё, что меняется на компьютере: папка в Program Files, список устройств в ProgramData, ярлыки, четыре правила брандмауэра
// (выключенные), задача Windows, которая включает их на время работы, и запись в "Программах и компонентах".
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace KdgNetScanner
{
    public static class Setup
    {
        internal const string Firewall = "При установке Windows запросит права администратора. Установка добавит четыре выключенных правила брандмауэра только для сканера в частных и доменных сетях. Служебная задача Windows включает их на время работы DHCP (UDP 67 и 68) или местного обмена (TCP и UDP 48138, только местная подсеть).";
        internal const string ExchangeBusy = "Обмен открыт. Закройте сканер, включая переносные копии у всех пользователей, и повторите удаление.";
        internal const string CleanupFailed = "Очистка не завершена. Закройте все копии сканера и повторите удаление. Остались файлы или папки:";
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"KDG\NetScanner");
        public static readonly string Exe = Path.Combine(Dir, "KDG_Gold_Scanner.exe");
        static readonly string Before = Path.Combine(Dir, "KDG_NetScanner.exe");      // так файл назывался до 1.25.0
        static IEnumerable<Process> Running() { return new[] { Exe, Before }.SelectMany(x => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(x))); }
        public static readonly string Me = Assembly.GetExecutingAssembly().Location;
        const string Link = "KDG Gold Scanner.lnk", OldLink = "KDG Сканер сети.lnk";      // второе имя было до 1.10.0
        const string Reg = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\KDG Gold Scanner";
        static readonly string[] Papers = { "LICENSE", "NOTICE", "THIRD-PARTY-NOTICES.txt" };
        static string Sys(string f) { return Path.Combine(Environment.SystemDirectory, f); }

        /// <summary>Запущена установленная программа, а не скачанный файл.</summary>
        public static bool Here { get { return string.Equals(Me, Exe, StringComparison.OrdinalIgnoreCase); } }
        public static bool Admin { get { using (WindowsIdentity i = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(i).IsInRole(WindowsBuiltInRole.Administrator); } }
        public static Version Installed
        {
            get
            {
                try { FileVersionInfo v = FileVersionInfo.GetVersionInfo(File.Exists(Exe) ? Exe : Before); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart); }
                catch (FileNotFoundException) { return null; }
            }
        }

        /// <summary>Windows 7: окна "Параметры" ещё нет.</summary>
        public static bool Seven { get { Version v = Environment.OSVersion.Version; return v.Major == 6 && v.Minor < 2; } }

        /// <summary>Что мешает поставить программу на этот компьютер; пусто - ничего.</summary>
        public static string Unfit()
        {
            if (Environment.OSVersion.Version < new Version(6, 1, 7601)) return "Сканеру нужна Windows 7 SP1 или новее.";      // Тим 25.12: установка и на Windows 7 SP1 (6.1.7601)
            return OldNet();
        }
        /// <summary>На Windows 7 .NET 4.7.2 может не стоять; тогда и переносная говорит, чего не хватает, а не падает.</summary>
        public static string OldNet()
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                if (k == null || !(k.GetValue("Release") is int) || (int)k.GetValue("Release") < 461808) return "Сканеру нужен .NET Framework 4.7.2 или новее. Он приходит с обычными обновлениями Windows.";
            return "";
        }

        /// <summary>Открытые окна установленной программы. В нулевом сеансе работает только наша же задача, она не в счёт.</summary>
        public static bool Open()
        {
            foreach (Process p in Running())
                using (p) if (p.Id != Process.GetCurrentProcess().Id && p.SessionId != 0 && IsExe(p)) return true;
            return false;
        }
        static bool Ours(string file) { return string.Equals(file, Exe, StringComparison.OrdinalIgnoreCase) || string.Equals(file, Before, StringComparison.OrdinalIgnoreCase); }
        static bool IsExe(Process p)
        {
            try { return Ours(p.MainModule.FileName); }
            catch (Win32Exception) { return false; }              // чужой процесс: проверим ещё раз с правами администратора
            catch (InvalidOperationException) { return false; }   // успел закрыться
        }

        /// <summary>Пустая папка с одной копией этой программы. В "Загрузках" рядом с ней может лежать чужой файл, который Windows
        /// сочла бы её частью (DLL или .config), поэтому права администратора получает копия, рядом с которой ничего нет.</summary>
        public static string Alone(out FileStream held)
        {
            string dir = Path.Combine(Path.GetTempPath(), "KDG_" + Guid.NewGuid().ToString("N")), to = Path.Combine(dir, Path.GetFileName(Me));
            Directory.CreateDirectory(dir);
            using (var a = new FileStream(Me, FileMode.Open, FileAccess.Read, FileShare.Read)) using (var b = new FileStream(to, FileMode.CreateNew)) a.CopyTo(b);
            // Пока держим файл открытым только для чтения, никто не подменит его перед запуском с правами администратора
            held = new FileStream(to, FileMode.Open, FileAccess.Read, FileShare.Read);
            using (var a = new FileStream(Me, FileMode.Open, FileAccess.Read, FileShare.Read)) using (var h = System.Security.Cryptography.SHA256.Create())
                if (!h.ComputeHash(a).SequenceEqual(h.ComputeHash(held))) { held.Dispose(); Forget(to); throw new IOException("Файл программы изменился. Повторите."); }
            return to;
        }
        public static void Forget(string alone)
        {
            try { File.Delete(alone); Directory.Delete(Path.GetDirectoryName(alone)); } catch (UnauthorizedAccessException) { } catch (IOException) { }
        }

        /// <summary>Перезапуск с правами администратора. null - человек отказался.</summary>
        /// <summary>Повышенная копия не читает настроек человека, поэтому язык окна ей передают.</summary>
        public const string Tongue = "/lang:"; public static string Speak { get { return Tongue + Lang.Code; } }
        public static Process Raise(string exe, string args)
        {
            try { return Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory }); }
            catch (Win32Exception ex) { if (ex.NativeErrorCode == 1223) return null; throw; }
        }

        /// <summary>Открыть установленную программу обычным пользователем, даже если само окно установки запущено от администратора.</summary>
        public static void Launch() { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + Exe + "\"") { UseShellExecute = false }); }

        // ---------- установка ----------
        public static int Install(bool quiet, bool close = false) { return Do(quiet, "Установить не удалось", delegate { Put(close); }); }

        /// <summary>Просим закрыться штатно и ждём 15 секунд. Кто не закрылся (окно свёрнуто к часам, окно другого пользователя,
        /// зависшая копия), того завершаем: список и настройки пишутся сразу при изменении и с копией .bak, а обновление
        /// не должно вставать из-за чужого открытого окна.</summary>
        static void Shut()
        {
            var left = new List<Process>();
            try
            {
                foreach (Process p in Running())
                    if (p.Id != Process.GetCurrentProcess().Id && p.SessionId != 0 && IsExe(p)) left.Add(p);
                    else p.Dispose();
                if (!Closed(left, 15000))
                    foreach (Process p in left) try { if (!p.HasExited) { p.Kill(); p.WaitForExit(5000); } } catch (InvalidOperationException) { } catch (Win32Exception) { }
                if (Open()) throw new InvalidOperationException("Сканер не закрылся. Закройте его и повторите.");
            }
            finally { foreach (Process p in left) p.Dispose(); }
        }

        internal static bool Closed(List<Process> left, int ms)
        {
            foreach (Process p in left) try { p.CloseMainWindow(); } catch (InvalidOperationException) { }
            var elapsed = Stopwatch.StartNew();
            return left.All(p => p.WaitForExit((int)Math.Max(0, ms - elapsed.ElapsedMilliseconds)));
        }

        /// <summary>Новый файл запускается и отвечает: ключ /check, без окна. Иначе остаётся прежняя версия.</summary>
        internal static bool Works(string exe, int timeout)
        {
            try
            {
                // До выхода /check держим именно тот файл, который сверили с установщиком.
                using (var held = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var from = new FileStream(Me, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var h = System.Security.Cryptography.SHA256.Create())
                {
                    if (!h.ComputeHash(from).SequenceEqual(h.ComputeHash(held))) return false;
                    using (Process p = Process.Start(new ProcessStartInfo(exe, "/check " + App.Version) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory }))
                    {
                        if (p.WaitForExit(timeout)) return p.ExitCode == 0;
                        try { p.Kill(); } catch (InvalidOperationException) { }
                        p.WaitForExit(5000);
                        return false;
                    }
                }
            }
            catch (Win32Exception) { return false; }
        }
        public static int Check(string version) { try { return version == App.Version && Oui.EmbeddedCount > 30000 && Lang.T("Сканировать") != "" ? 0 : 1; } catch (Exception) { return 1; } }

        static int Do(bool quiet, string what, Action work)
        {
            try
            {
                if (!Admin) throw new InvalidOperationException("Нужны права администратора.");
                Exclusive(@"Global\KDG_Gold_Scanner_Setup", work); return 0;
            }
            catch (Exception ex)
            {
                Access.Note(what + ": " + ex);
                if (!quiet) Theme.Say(null, what + ".\n\n" + ex.Message, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
        }

        internal static void Exclusive(string name, Action work)
        {
            bool first;
            using (var only = new Mutex(false, name, out first))
            {
                if (!first) throw new InvalidOperationException("Установка или удаление уже идёт.");
                work();
            }
        }

        static void Put(bool close)
        {
            string no = Unfit(); if (no != "") throw new InvalidOperationException(no);
            if (Here) throw new InvalidOperationException("Программа уже стоит на своём месте.");
            if (!close && Open()) throw new InvalidOperationException("Сканер сейчас открыт. Закройте его и повторите.");
            Directory.CreateDirectory(Dir); CheckDir(null);
            string fresh = Exe + ".new";
            File.Delete(fresh);      // не наследовать права и ссылки старого .new
            string old = Exe + "." + DateTime.Now.Ticks + ".old";
            bool restore = false;
            try
            {
                using (var from = new FileStream(Me, FileMode.Open, FileAccess.Read, FileShare.Read)) using (var to = new FileStream(fresh, FileMode.CreateNew)) from.CopyTo(to);
                CheckDir(fresh);
                if (!Works(fresh, 60000)) throw new InvalidOperationException("Новая версия не запустилась. Оставлена прежняя.");
                if (Open()) { if (close) Shut(); else throw new InvalidOperationException("Сканер сейчас открыт. Закройте его и повторите."); }
                PutData();
                File.Delete(Exe + ".bye");      // с этой минуты команда, оставшаяся от удаления, наш файл не тронет
                restore = File.Exists(Exe);
                RemoveAccess();      // задача держит файл программы открытым
                ReplaceExe(Exe, old, delegate { CheckDir(Exe); return true; });
            }
            catch
            {
                if (restore && File.Exists(Exe)) try { PutAccess(); } catch (Exception ex) { Access.Note("Доступ не восстановлен: " + ex); }
                throw;
            }
            finally { try { File.Delete(fresh); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            if (File.Exists(Before)) File.Move(Before, Before + "." + DateTime.Now.Ticks + ".old");      // прежнее имя: второй программы рядом не оставляем
            Sweep();
            foreach (string p in Papers)
                using (Stream from = Assembly.GetExecutingAssembly().GetManifestResourceStream(p)) using (var to = new FileStream(Path.Combine(Dir, p), FileMode.Create)) from.CopyTo(to);
            PutLinks();
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Reg))
            {
                k.SetValue("DisplayName", App.Title); k.SetValue("DisplayVersion", App.Version); k.SetValue("Publisher", "KDG Gold"); k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir); k.SetValue("URLInfoAbout", App.Site);
                k.SetValue("UninstallString", "\"" + Exe + "\" /uninstall"); k.SetValue("QuietUninstallString", "\"" + Exe + "\" /uninstall-run /quiet");
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord); k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            // Последним: служба брандмауэра может быть выключена. Сканер тогда всё равно работает и сам объясняет, чего не видит
            try { PutAccess(); }
            catch (Exception ex) { Access.Note("Доступ на время работы не настроен: " + ex); try { RemoveAccess(); } catch (Exception) { } }
        }

        // Оба имени в одной папке. Одна замена на том же томе, без промежутка, когда у ярлыков нет цели.
        static void Swap(string from, string to)
        {
            const int replace = 1, writeThrough = 8;
            if (!MoveFileEx(from, to, replace | writeThrough)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        internal static void ReplaceExe(string exe, string old, Func<bool> verify)
        {
            bool had = File.Exists(exe), moved = false;
            if (had) File.Copy(exe, old);
            try
            {
                if (had) Swap(exe + ".new", exe);
                else File.Move(exe + ".new", exe);
                moved = true;
                if (!verify()) throw new InvalidOperationException("Новая версия не запустилась.");
            }
            catch
            {
                if (had && moved) Swap(old, exe);
                else if (had) File.Delete(old);
                else if (moved) File.Move(exe, exe + ".new");
                throw;
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileEx(string from, string to, int how);
        // Только имена, которые даёт сама установка: .new, .bye, .old и .число.old
        static bool Left(string f)
        {
            string s = f.StartsWith(Exe + ".") ? f.Substring(Exe.Length + 1) : f.StartsWith(Before + ".") ? f.Substring(Before.Length + 1) : "";
            return s == "new" || s == "bye" || s == "old" || s.Length > 4 && s.EndsWith(".old") && s.Substring(0, s.Length - 4).All(char.IsDigit);
        }
        static void Sweep()
        {
            // Не маской "exe.*": Windows считает, что под неё подходит и сам exe
            foreach (string f in Directory.GetFiles(Dir).Where(Left))
                try { File.Delete(f); } catch (UnauthorizedAccessException) { MoveFileEx(f, null, 4); } catch (IOException) { MoveFileEx(f, null, 4); }      // 4 - удалить при перезагрузке
        }

        // Список устройств общий. Пользователи меняют только два готовых файла; создать, удалить или подменить ссылкой
        // ничего не могут. Папку с таким именем мог заранее создать обычный пользователь, чтобы установка от администратора
        // прочитала или стёрла через неё чужой файл. Поэтому чужую папку не читаем и не чистим: целиком переименовываем
        // и создаём свою. В своей готовые файлы не трогаем совсем.
        static readonly string[] names = { "devices.xml", "devices.xml.bak" };
        static void PutData()
        {
            string dir = Store.SharedDir;
            using (SafeFileHandle was = Hold(dir)) if (!was.IsInvalid && Ours(was)) { PutFiles(dir); return; }
            if (Directory.Exists(dir)) { string aside = dir + ".old-" + Guid.NewGuid().ToString("N"); Directory.Move(dir, aside); Access.Note("Папку " + dir + " создала не установка. Она переименована: " + aside); }
            var acl = new DirectorySecurity(); acl.SetOwner(Adm); acl.SetAccessRuleProtection(true, false);
            const InheritanceFlags down = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            acl.AddAccessRule(new FileSystemAccessRule(Sys18, FileSystemRights.FullControl, down, PropagationFlags.None, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(Adm, FileSystemRights.FullControl, down, PropagationFlags.None, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, down, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(dir, acl);
            using (SafeFileHandle now = Hold(dir))      // между шагами папку могли подставить
            {
                if (now.IsInvalid || !Ours(now)) throw new InvalidOperationException("Папку " + dir + " не удалось создать с нужными правами. Повторите установку.");
                PutFiles(dir);
            }
        }
        // Папка в это время удержана: её нельзя ни переименовать, ни удалить
        static void PutFiles(string dir)
        {
            foreach (string n in names)
            {
                string p = Path.Combine(dir, n); if (File.Exists(p)) continue;
                new FileStream(p, FileMode.CreateNew).Dispose();
                FileSecurity s = File.GetAccessControl(p);
                s.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.Read | FileSystemRights.Write, AccessControlType.Allow));
                File.SetAccessControl(p, s);
            }
        }

        // ---------- уборка за собой ----------
        // Папки в профиле принадлежат пользователю, а убираем мы с правами администратора. Чтобы вместо нашей папки нам не
        // подставили ссылку на чужую, удерживаем её, сверяем настоящий путь и стираем только свои файлы по именам
        static IEnumerable<string> Homes()
        {
            var l = new List<string>();
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
                foreach (string s in k.GetSubKeyNames()) using (RegistryKey p = k.OpenSubKey(s)) { string d = p.GetValue("ProfileImagePath") as string; if (!string.IsNullOrEmpty(d)) l.Add(d); }
            return l;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetFinalPathNameByHandle(SafeFileHandle h, System.Text.StringBuilder s, int n, int how);
        static void Sweep(string dir, params string[] files)
        {
            using (SafeFileHandle h = Hold(dir))
            {
                if (!Real(h, dir)) return;
                foreach (string m in files) foreach (string f in Directory.GetFiles(dir, m)) try { File.Delete(f); } catch (UnauthorizedAccessException) { } catch (IOException) { }
            }
        }
        internal static void RemoveNetworkData(string own, bool keep)
        {
            if (keep) return;
            // NetworkData.FileFor использует 64 цифры SHA-256. Чужие XML оставляем.
            foreach (string folder in new[] { "Baselines", "Plans" }) RemoveOurs(Path.Combine(own, folder), @"\A[0-9A-F]{64}\.xml(?:\.bak)?\z");
            string papers = Path.Combine(own, "Registers");
            using (SafeFileHandle h = Hold(papers))
            {
                if (!Real(h, papers)) return;
                foreach (string dir in Directory.GetDirectories(papers).Where(d => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(d), @"\A[0-9A-F]{64}\z")))
                    RemoveOurs(dir, @"\A\d{4}-\d\d-\d\d [0-9A-F]{4}-[0-9A-F]{4}\.xml(?:\.bak)?\z");
            }
            DropEmpty(papers);
        }
        static void RemoveOurs(string dir, string ours)
        {
            using (SafeFileHandle h = Hold(dir))
            {
                if (!Real(h, dir)) return;
                foreach (string file in Directory.GetFiles(dir)) if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), ours)) File.Delete(file);
            }
            DropEmpty(dir);
        }
        // Удаляем именно ту папку, чей настоящий путь сверили: по дескриптору, а не по имени, которое могли перенаправить.
        // Непустую Windows так не удалит, отсутствующую не откроет
        static void DropEmpty(string dir)
        {
            using (SafeFileHandle h = CreateFile(dir, 0x10080, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero))
                if (Real(h, dir)) { byte yes = 1; SetFileInformationByHandle(h, 4, ref yes, 1); }
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetFileInformationByHandle(SafeFileHandle h, int what, ref byte data, int size);
        /// <summary>Это настоящая папка, и лежит она именно там, без ссылок по дороге.</summary>
        static bool Real(SafeFileHandle h, string dir)
        {
            FileInfoNow i; if (h.IsInvalid || !GetFileInformationByHandle(h, out i) || (i.Attributes & 0x10) == 0 || (i.Attributes & 0x400) != 0) return false;
            var real = new System.Text.StringBuilder(1024); int n = GetFinalPathNameByHandle(h, real, real.Capacity, 0);
            return n > 0 && n < real.Capacity && string.Equals(real.ToString(), @"\\?\" + dir, StringComparison.OrdinalIgnoreCase);
        }

        // Имя папки Windows обрезает, точное имя программы записано внутри
        static bool OurCrash(string dir)
        {
            foreach (string l in File.ReadAllLines(Path.Combine(dir, "Report.wer")))
                if (l.StartsWith("AppPath=")) { string f = l.Substring(l.LastIndexOf('\\') + 1).Trim(); return new[] { "KDG_Gold_Scanner.exe", "KDG_NetScanner.exe", "KDG Gold Scanner.exe" }.Contains(f, StringComparer.OrdinalIgnoreCase); }
            return false;
        }
        // Если программа когда-то упала, Windows хранит отчёт об этом в папке с её именем
        static void ForgetCrashes()
        {
            var at = new List<string> { Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) }; at.AddRange(Homes().Select(h => Path.Combine(h, @"AppData\Local")));
            foreach (string a in at) foreach (string kind in new[] { "ReportArchive", "ReportQueue" }) foreach (string name in new[] { "KDG_Gold_Scanner", "KDG_NetScanner", "KDG Gold Scanner" })
                try { foreach (string d in Directory.GetDirectories(Path.Combine(a, @"Microsoft\Windows\WER", kind), "App*_" + name + "*")) { if (!OurCrash(d)) continue; Sweep(d, "Report.wer", "*.tmp", "*.tmp.*", "*.dmp", "*.hdmp", "*.mdmp"); DropEmpty(d); } }
                catch (UnauthorizedAccessException) { } catch (IOException) { }
        }

        // Windows сама запоминает в реестре, как зовут запускавшиеся программы. Стираем только строки о нашем файле
        static readonly string[] Notes = { @"_Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", @"\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store", @"\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers" };
        static bool OurName(string file) { return file.StartsWith("KDG_NetScanner", StringComparison.OrdinalIgnoreCase) || file.StartsWith("KDG Gold Scanner", StringComparison.OrdinalIgnoreCase) || file.StartsWith("KDG_Gold_Scanner", StringComparison.OrdinalIgnoreCase); }
        // Windows называет своё правило по описанию программы или по имени файла. Любое другое имя дал администратор, это его правило
        static readonly string[] RuleNames = { Access.Rule, Access.Rule2, Access.LocalTcp, Access.LocalUdp, "KDG Gold Scanner", "KDG_Gold_Scanner", "KDG_Gold_Scanner.exe", "KDG Gold Scanner.exe", "KDG NetScanner", "KDG_NetScanner", "KDG_NetScanner.exe", "KDG Сканер сети" };
        // Своё правило установка помечает группой KDG, а Windows в своём повторяет имя в описании. У правила, которое человек завёл сам, этого нет
        static bool Made(dynamic r) { string n = r.Name as string, d = r.Description as string, g = r.Grouping as string; return g == "KDG" || !string.IsNullOrEmpty(d) && string.Equals(d, n, StringComparison.OrdinalIgnoreCase); }
        static string Back13(string s) { return new string(s.Select(c => c >= 'a' && c <= 'z' ? (char)((c - 'a' + 13) % 26 + 'a') : c >= 'A' && c <= 'Z' ? (char)((c - 'A' + 13) % 26 + 'A') : c).ToArray()); }
        static void ForgetNames()
        {
            foreach (string sid in Registry.Users.GetSubKeyNames().Where(x => x.StartsWith("S-1-") && !x.EndsWith("_Classes")))
                foreach (string n in Notes)
                    try { using (RegistryKey k = Registry.Users.OpenSubKey(sid + n, true)) if (k != null) foreach (string v in k.GetValueNames()) if (OurName(v.Substring(v.LastIndexOf('\\') + 1))) k.DeleteValue(v, false); }
                    catch (UnauthorizedAccessException) { } catch (SecurityException) { } catch (IOException) { }
            // Список ярлыков меню "Пуск": строка на каждую установку, ярлык и файл, куда он ведёт
            foreach (string sid in Registry.Users.GetSubKeyNames().Where(x => x.StartsWith("S-1-5-21-") && !x.EndsWith("_Classes")))
                try { using (RegistryKey k = Registry.Users.OpenSubKey(sid + @"\Software\Microsoft\Windows\CurrentVersion\UFH\SHC", true)) if (k != null) foreach (string v in k.GetValueNames()) { var to = k.GetValue(v) as string[]; if (to != null && to.Any(Ours)) k.DeleteValue(v, false); } }
                catch (UnauthorizedAccessException) { } catch (SecurityException) { } catch (IOException) { }
            // Счётчик запусков для меню "Пуск". Имена Windows хранит сдвинутыми на 13 букв
            foreach (string sid in Registry.Users.GetSubKeyNames().Where(x => x.StartsWith("S-1-") && !x.EndsWith("_Classes")))
                try
                {
                    using (RegistryKey u = Registry.Users.OpenSubKey(sid + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist")) if (u != null)
                        foreach (string g in u.GetSubKeyNames()) using (RegistryKey k = u.OpenSubKey(g + @"\Count", true)) if (k != null)
                            foreach (string v in k.GetValueNames()) { string n = Back13(v); if (OurName(n.Substring(n.LastIndexOf('\\') + 1))) k.DeleteValue(v, false); }
                }
                catch (UnauthorizedAccessException) { } catch (SecurityException) { } catch (IOException) { }
            // Сюда Windows записывает каждую программу, которая ходила в интернет
            foreach (string n in new[] { @"SOFTWARE\Microsoft\Tracing", @"SOFTWARE\WOW6432Node\Microsoft\Tracing" })
                try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(n, true)) if (k != null) foreach (string v in k.GetSubKeyNames()) if (OurName(v)) k.DeleteSubKeyTree(v, false); }
                catch (UnauthorizedAccessException) { } catch (SecurityException) { } catch (IOException) { }
        }

        static readonly SecurityIdentifier Sys18 = new SecurityIdentifier("S-1-5-18"), Adm = new SecurityIdentifier("S-1-5-32-544"), Users = new SecurityIdentifier("S-1-5-32-545");
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr like);
        [StructLayout(LayoutKind.Sequential)] struct FileInfoNow { public uint Attributes, A, B, C, D, E, F, G, H, I, J, K, L; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetFileInformationByHandle(SafeFileHandle h, out FileInfoNow i);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetKernelObjectSecurity(SafeFileHandle h, int what, byte[] sd, int size, out int need);

        // Сама папка, а не то, куда она ведёт; пока держим, удалить или переименовать её нельзя
        static SafeFileHandle Hold(string dir) { return CreateFile(dir, 0x20081, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero); }
        /// <summary>Настоящая папка, её владелец - администраторы или система, остальным можно только читать.</summary>
        static bool Ours(SafeFileHandle h)
        {
            FileInfoNow i; if (!GetFileInformationByHandle(h, out i) || (i.Attributes & 0x10) == 0 || (i.Attributes & 0x400) != 0) return false;
            int need; GetKernelObjectSecurity(h, 5, null, 0, out need); var b = new byte[need];
            if (need == 0 || !GetKernelObjectSecurity(h, 5, b, need, out need)) return false;
            var sd = new RawSecurityDescriptor(b, 0);
            if (sd.Owner == null || sd.Owner != Adm && sd.Owner != Sys18 || sd.DiscretionaryAcl == null || (sd.ControlFlags & ControlFlags.DiscretionaryAclProtected) == 0) return false;
            foreach (GenericAce g in sd.DiscretionaryAcl)
            {
                var c = g as CommonAce; if (c == null) return false;
                if (c.AceQualifier == AceQualifier.AccessAllowed && c.SecurityIdentifier != Adm && c.SecurityIdentifier != Sys18 && (c.AccessMask & ~0x1200A9) != 0) return false;
            }
            return true;
        }

        static IEnumerable<string> LinkDirs() { yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory); yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms); }
        static void PutLinks()
        {
            dynamic ws = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            foreach (string d in LinkDirs())
            {
                File.Delete(Path.Combine(d, OldLink)); File.Delete(Path.Combine(d, Link));
                dynamic s = ws.CreateShortcut(Path.Combine(d, Link));
                s.TargetPath = Exe; s.WorkingDirectory = Dir; s.Description = App.Title; s.Save();
                SHChangeNotify(0x2000, 0x1005, Path.Combine(d, Link), null);      // SHCNE_UPDATEITEM: иначе Windows показывает на столе значок прошлой версии
            }
            SHChangeNotify(0x2000, 0x1005, Exe, null); SHChangeNotify(0x8000000, 0x1005, null, null);      // SHCNE_ASSOCCHANGED: перечитать значки
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern void SHChangeNotify(int what, uint how, string a, string b);

        // ---------- доступ на время работы ----------
        // Правила создаются ВЫКЛЮЧЕННЫМИ, включает и выключает их задача от SYSTEM (этот же exe с ключом /access).
        // Запускать задачу могут все, менять - только администраторы.
        static dynamic Rules() { dynamic p = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")); return p.Rules; }
        static readonly SecurityIdentifier Installer = new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");      // сама Windows
        /// <summary>Задача запускает наш файл от SYSTEM. Если файл или его папку может поменять не администратор, такой задачи не создаём.</summary>
        static void CheckDir(string file)      // null - до создания файла, затем проверяем и сам файл программы
        {
            string up = Path.GetDirectoryName(Dir), top = Path.GetDirectoryName(up); 
            foreach (string p in file != null ? new[] { top, up, Dir, file } : new[] { up, Dir })
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw Loose(p);
                const AccessControlSections what = AccessControlSections.Owner | AccessControlSections.Access;
                FileSystemSecurity s = p == file ? (FileSystemSecurity)File.GetAccessControl(p, what) : Directory.GetAccessControl(p, what); var who = (SecurityIdentifier)s.GetOwner(typeof(SecurityIdentifier));
                if (who != Adm && who != Sys18 && who != Installer && p != top)
                {
                    // Владелец (другой администратор, который ставил прежнюю версию) и без прав администратора может открыть себе доступ, поэтому владельцем делаем администраторов
                    s.SetOwner(Adm); if (p == file) File.SetAccessControl(p, (FileSecurity)s); else Directory.SetAccessControl(p, (DirectorySecurity)s); who = Adm;
                }
                if (who != Adm && who != Sys18 && who != Installer) throw Loose(p);
                foreach (FileSystemAccessRule r in s.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    var sid = (SecurityIdentifier)r.IdentityReference; if (r.AccessControlType != AccessControlType.Allow || (r.PropagationFlags & PropagationFlags.InheritOnly) != 0 || sid == Adm || sid == Sys18 || sid == Installer) continue;
                    if (((int)r.FileSystemRights & ~0x1200A9 & ~unchecked((int)0xA0000000)) != 0) throw Loose(p);      // читать и запускать можно всем
                }
            }
        }
        static Exception Loose(string p) { return new InvalidOperationException("Папку программы " + p + " может менять не только администратор, поэтому установка остановлена. Прежняя версия, если она стояла, не тронута."); }
        static void PutAccess()
        {
            CheckDir(Exe); string[] t = Access.TaskName.Split('\\');
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); svc.Connect();
            dynamic folder, alien = null;
            try { folder = svc.GetFolder("\\" + t[1]); } catch (Exception) { folder = svc.GetFolder("\\").CreateFolder(t[1]); }
            try { alien = folder.GetTask(t[2]); } catch (FileNotFoundException) { }
            if (alien != null) throw new InvalidOperationException("задача " + Access.TaskName + " уже занята");      // нашу только что убрали, эта чужая
            dynamic rules = Rules();
            // 0.0.0.0 - адреса у подключающегося устройства ещё нет
            AddRule(rules, Access.Rule, "67", "*", "LocalSubnet,0.0.0.0");
            // Лишний роутер может быть с адресом из другой сети, поэтому отправитель - любая частная сеть, но только с порта раздатчика 67
            AddRule(rules, Access.Rule2, "68", "67", "10.0.0.0/8,172.16.0.0/12,192.168.0.0/16,169.254.0.0/16");
            AddRule(rules, Access.LocalTcp, "48138", "*", "LocalSubnet", 6);
            AddRule(rules, Access.LocalUdp, "48138", "*", "LocalSubnet");
            string xml = "<Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Author>KDG Gold</Author><Description>" + SecurityElement.Escape("Открывает входы в брандмауэре, только пока работает " + App.Title) + "</Description></RegistrationInfo>" +
                "<Triggers><BootTrigger><Enabled>true</Enabled></BootTrigger></Triggers><Principals><Principal id=\"Author\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
                "<Settings><MultipleInstancesPolicy>Queue</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Enabled>true</Enabled></Settings>" +
                "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape("\"" + Exe + "\"") + "</Command><Arguments>/access</Arguments></Exec></Actions></Task>";
            const string who = "D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;BU)";
            dynamic task = folder.RegisterTask(t[2], xml, 2, null, null, 5, who);      // 2 - только создать, чужую не заменять, 5 - служебная учётка
            task.SetSecurityDescriptor(who, 0);
        }
        static void AddRule(dynamic rules, string name, string local, string remote, string from, int protocol = 17)
        {
            dynamic r = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
            r.Name = name; r.Description = "Открыто, только пока сканер слушает. Включает задача " + Access.TaskName; r.Grouping = "KDG"; r.ApplicationName = Exe;
            r.Protocol = protocol; r.LocalPorts = local; r.RemotePorts = remote; r.RemoteAddresses = from;
            r.Direction = 1; r.Action = 1; r.Profiles = 3; r.Enabled = false;      // вход, разрешить, частная и доменная сеть
            rules.Add(r);
        }
        // Удалить правило можно только по имени, а такое же имя мог дать своему правилу и администратор. Поэтому сначала даём нашему имя, какого больше ни у кого нет
        static void Drop(dynamic rules, dynamic r) { string n = "KDG " + Guid.NewGuid().ToString("N"); r.Name = n; rules.Remove(n); }
        // Задачу в этой же папке мог создать кто угодно. Наша запускает наш файл с ключом /access и ничего больше
        static bool OurTask(dynamic task)
        {
            dynamic a = task.Definition.Actions; if ((int)a.Count != 1 || (int)a.Item(1).Type != 0) return false;
            string file = a.Item(1).Path as string, with = a.Item(1).Arguments as string; return Ours((file ?? "").Trim('"')) && with == "/access";
        }
        static void RemoveAccess(bool last = false)
        {
            string[] t = Access.TaskName.Split('\\');
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); svc.Connect();
            dynamic folder = null, task = null;
            try { folder = svc.GetFolder("\\" + t[1]); task = folder.GetTask(t[2]); } catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
            if (task != null && !OurTask(task)) { Access.Note("Задача " + Access.TaskName + " создана не этой программой, она не тронута"); task = null; }
            if (task != null) { task.Stop(0); folder.DeleteTask(t[2], 0); }
            if (last && folder != null) try { folder = null; svc.GetFolder("\\").DeleteFolder(t[1], 0); } catch (Exception) { }      // в папке есть чужие задачи - остаётся
            foreach (Process p in Running())
                using (p) if (p.SessionId == 0 && p.Id != Process.GetCurrentProcess().Id && IsExe(p) && !p.WaitForExit(8000)) { p.Kill(); p.WaitForExit(5000); }
            try
            {
                dynamic rules = Rules();
                var ours = new List<object>();
                foreach (dynamic r in rules) { string n = r.Name as string; if ((n == Access.Rule || n == Access.Rule2 || n == Access.LocalTcp || n == Access.LocalUdp) && Ours(r.ApplicationName as string) && r.Grouping as string == "KDG" && (int)r.Direction == 1 && (int)r.Protocol == (n == Access.LocalTcp ? 6 : 17)) ours.Add(r); }
                foreach (object r in ours) Drop(rules, r);
            }
            catch (COMException ex) { Access.Note("Правила брандмауэра не убраны, его служба не отвечает: " + ex.Message); }
        }

        static string LocalDir(string home) { return Path.Combine(home, @"AppData\Local\KDG\NetScanner"); }

        internal static bool LocalBusy(string home)
        {
            string dir = LocalDir(home);
            using (var h = Hold(dir))
            {
                if (!Real(h, dir)) return false;
                string path = Path.Combine(dir, "local.lock");
                // Проверяем совместный доступ без создания файла в чужом профиле.
                using (var file = CreateFile(path, 0x80000000, 0, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero))
                    return file.IsInvalid && Marshal.GetLastWin32Error() == 32;
            }
        }

        internal static List<string> RemoveLocal(string home)
        {
            string dir = LocalDir(home);
            var left = new List<string>();
            try
            {
                using (var h = Hold(dir))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (!Real(h, dir))
                    {
                        if (!h.IsInvalid || error != 2 && error != 3) left.Add(dir);
                        return left;
                    }
                    foreach (string file in Directory.GetFiles(dir))
                    {
                        string name = Path.GetFileName(file);
                        Guid temp;
                        int dot = name.LastIndexOf('.');
                        if (dot > 0 && Guid.TryParseExact(name.Substring(dot + 1), "N", out temp))
                            name = name.Substring(0, dot);
                        if (!new[] { "local.key", "signed.xml", "local-ui.xml", "local.lock" }
                            .Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                        try { File.Delete(file); }
                        catch (UnauthorizedAccessException) { left.Add(file); }
                        catch (IOException) { left.Add(file); }
                    }
                }
                DropEmpty(dir);
                DropEmpty(Path.GetDirectoryName(dir));
            }
            catch (UnauthorizedAccessException) { left.Add(dir); }
            catch (IOException) { left.Add(dir); }
            return left;
        }

        // ---------- удаление ----------
        /// <summary>Из "Программ и компонентов": спросить и перезапуститься с правами администратора.</summary>
        public static int Uninstall()
        {
            while (Open()) if (Theme.Say(null, "Сканер сейчас открыт. Закройте его и нажмите OK.", App.Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return 0;
            using (var ask = new ByeForm()) if (ask.ShowDialog() != DialogResult.OK) return 0;
            using (Process p = Raise(Me, "/uninstall-run " + Speak)) return 0;      // не ждём: пока мы работаем, файл программы не удалить
        }
        /// <summary>Убирает всё, что добавила установка и что программа создала за время работы. keep - оставить общий список устройств.</summary>
        public static int Remove(bool quiet, bool keep)
        {
            return Do(quiet, "Удалить не удалось", delegate
            {
                for (int i = 0; i < 10 && Open(); i++) Thread.Sleep(300);      // окно, которое спросило согласие, ещё закрывается
                if (Open()) throw new InvalidOperationException("Сканер сейчас открыт. Закройте его и повторите.");
                var homes = Homes().ToList();
                if (homes.Any(LocalBusy))
                    throw new InvalidOperationException(ExchangeBusy);
                var left = homes.SelectMany(RemoveLocal).ToList();
                if (left.Count != 0)
                    throw new IOException(CleanupFailed + "\n" +
                        string.Join(Environment.NewLine, left));
                RemoveAccess(true);
                // Запреты, которые Windows записала сама, если человек когда-то закрыл её окно "Разрешить доступ"
                try
                {
                    dynamic rules = Rules(); var ours = new List<object>();
                    foreach (dynamic r in rules) { string n = r.Name as string; if (n != null && Ours(r.ApplicationName as string) && RuleNames.Contains(n, StringComparer.OrdinalIgnoreCase) && Made(r)) ours.Add(r); }      // правила, которые администратор добавил сам под другим именем, не наши
                    foreach (object r in ours) Drop(rules, r);
                }
                catch (Exception ex) { Access.Note("Правила брандмауэра не удалены: " + ex.Message); }      // служба выключена: ошибка бывает разная, удалению программы она не мешает
                foreach (string d in LinkDirs()) File.Delete(Path.Combine(d, Link));
                if (!keep) using (SafeFileHandle h = Hold(Store.SharedDir)) if (!h.IsInvalid && Ours(h)) foreach (string n in names) File.Delete(Path.Combine(Store.SharedDir, n));
                if (!keep) DropEmpty(Store.SharedDir);
                foreach (string home in homes)
                {
                    string own = Path.Combine(home, @"AppData\Roaming\KDG\NetScanner");
                    RemoveNetworkData(own, keep);
                    if (!keep) Sweep(own, "adopt.pending", "adopt.done", "settings.xml", "settings.xml.bak", "settings.xml.save", "oui.txt", "oui.txt.bak", "devices.xml", "devices.xml.bak", "devices.xml.save", "devices.xml.bak.save", "devices-повреждён-*.xml", "crash.txt", "people.dat", "people.dat.*.tmp", "people.chk", "people.chk.tmp", "people.lock", "people.max", "people.max.*.tmp", "start.dat", "start.dat.*.tmp", "start.chk", "start.chk.tmp", "start.lock", "start.max", "start.max.*.tmp", "answers.xml", "answers.xml.*.tmp", "near.xml", "near_*.xml", "near_*.tmp", "map_layout.xml", "map_layout.xml.*");
                    if (!keep) { string maps = Path.Combine(own, "maps"); Sweep(maps, "plan_*.*"); DropEmpty(maps); }      // картинки планов помещений
                    string scans = Path.Combine(own, "Scans"); if (!keep) Sweep(scans, Shot.Mask); DropEmpty(scans); DropEmpty(own); DropEmpty(Path.GetDirectoryName(own));
                    string logs = Path.Combine(home, @"AppData\Local\Microsoft\CLR_v4.0\UsageLogs");      // журнал .NET о запуске программы
                    Sweep(logs, "KDG*Scanner*.exe.log"); DropEmpty(logs); DropEmpty(Path.GetDirectoryName(logs));
                }
                ForgetCrashes(); ForgetNames();
                if (Directory.Exists(Dir))
                {
                    Sweep();
                    foreach (string p in Papers) File.Delete(Path.Combine(Dir, p));
                }
                Registry.LocalMachine.DeleteSubKeyTree(Reg, false);
                if (!Directory.Exists(Dir)) return;
                if (!quiet) Theme.Say(null, App.Title + " удалён. Спасибо, что попробовали.", App.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                // Работающая программа не может удалить свой файл: это делает командная строка, когда мы закроемся. Папки удалятся, только если пусты
                // Сначала даём ему другое имя: если программу тут же поставят снова, новый файл команда не тронет
                string up = Path.GetDirectoryName(Dir), last = Exe + "." + DateTime.Now.Ticks + ".old"; try { File.Move(Exe, last); } catch (IOException) { last = Exe; } catch (UnauthorizedAccessException) { last = Exe; }
                // Не переименовалось: файл удаляется под своим именем, но только пока рядом лежит метка. Установка убирает её первой
                string sign = Exe + ".bye", only = ""; if (last == Exe) { File.WriteAllText(sign, ""); only = "if exist \"" + sign + "\" "; }
                // В счётчик запусков Windows дописывает и само окно удаления, когда оно закрылось
                string count = "";
                foreach (string sid in Registry.Users.GetSubKeyNames().Where(x => x.StartsWith("S-1-5-21-") && !x.EndsWith("_Classes")))
                    foreach (string file in new[] { Exe, Before }) count += " & reg delete \"HKU\\" + sid + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count" + "\" /v \"" + Back13(@"{6D809377-6AF0-444B-8957-A3773F02200E}\KDG\NetScanner\" + Path.GetFileName(file)) + "\" /f >nul 2>nul";
                // Заметку для ускорения запуска (Prefetch) Windows пишет через несколько секунд после закрытия, поэтому её стираем дважды
                string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch"), clean = "del /q \"" + pf + "\\KDG_GOLD_SCANNER.EXE-*.pf\" \"" + pf + "\\KDG_NETSCANNER.EXE-*.pf\" \"" + pf + "\\KDG GOLD SCANNER.EXE-*.pf\" 2>nul";
                // Цикл в своих скобках: без них cmd повторяет в нём и всё, что написано дальше
                Process.Start(new ProcessStartInfo(Sys("cmd.exe"), "/d /c \"(for /l %i in (1,1,30) do @" + only + "if exist \"" + last + "\" (del /f /q \"" + last + "\" & ping -n 2 127.0.0.1 >nul)) & " + (only == "" ? "" : "del /f /q \"" + sign + "\" 2>nul & ") + "rd \"" + Dir + "\" & rd \"" + up + "\" & " + clean + " & ping -n 15 127.0.0.1 >nul & " + clean + count + "\"")
                    { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory });
            });
        }
    }

    /// <summary>Окно перед удалением.</summary>
    class ByeForm : Form
    {
        readonly CheckBox save = new CheckBox { AutoSize = true, UseMnemonic = false };
        // Нет папки - нет и копий. Любая другая ошибка, например отказ в доступе, уходит наверх: удалять тогда нельзя
        static string[] Torn()
        {
            // Общий список этому человеку могли закрыть: тогда программа работала с личным, а удаление сотрёт и общий
            foreach (string f in new[] { "devices.xml", "devices.xml.bak" })
                try { using (File.Open(Path.Combine(Store.SharedDir, f), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { } } catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
            try { return Directory.GetFiles(Place.Dir, "devices-повреждён-*.xml"); } catch (DirectoryNotFoundException) { return new string[0]; }
        }
        // Личный список в профиле, если программа сейчас работает с другим (общим). Он мог остаться с тех пор, как общий был закрыт
        // или программа работала без установки. Удаление сотрёт и его, поэтому сохраняем независимо от того, какой список выбран сейчас
        static string[] Spare(string own)
        {
            var list = new List<string>();
            if (Store.FileName != own) list.Add(own);
            string mine = Path.Combine(Place.Dir, "devices.xml");
            if (!Place.Beside && Store.FileName != mine && !list.Contains(mine)) list.Add(mine);
            return list.Where(f => File.Exists(f) || File.Exists(f + ".bak")).ToArray();      // каждый - вместе со своей копией .bak
        }
        public ByeForm()
        {
            Text = App.Title; Font = Theme.Base; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Icon = Mark.Icon;
            float k; using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;
            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding((int)(14 * k)) };
            t.Controls.Add(new PictureBox { Image = SystemIcons.Question.ToBitmap(), SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(0, 0, (int)(12 * k), 0) }, 0, 0);
            t.Controls.Add(new Label { Text = "Удалить " + App.Title + "?\n\nОн уберёт за собой всё: свои файлы, настройки, ярлыки, записи в реестре и разрешения в брандмауэре. Список устройств и настройки удалятся у всех пользователей этого компьютера.", AutoSize = true, MaximumSize = new Size((int)(430 * k), 0), UseMnemonic = false }, 1, 0);
            var hint = new Label { Text = "На другом компьютере исключите этот ПК из группы обмена.", AutoSize = true,
                MaximumSize = new Size((int)(430 * k), 0), UseMnemonic = false };
            t.Controls.Add(hint, 1, 3);
            // Список сохраняем тот, который прочитали: сам файл может быть испорчен, а прочитана прошлая версия
            List<Device> mine = new List<Device>(); string bad = "", note = null, own = Store.FileName; try { mine = Store.LoadMain(out note); } catch (Exception ex) { bad = ex.Message; }
            // Испорченные копии прежних списков: в них могли уцелеть имена, даже если сам список сейчас исправен и пуст
            bool more; try { more = Torn().Length > 0 || Spare(own).Length > 0; } catch (Exception ex) { more = true; if (bad == "") bad = ex.Message; }      // не узнать: предлагаем сохранить, а при сохранении ошибка остановит удаление
            int named = mine.Count(d => d.CustomName != "" || d.Place != "" || d.Comment != "" || d.Answered);
            save.Text = "Сохранить список устройств в \"Документы\" (" + mine.Count + ", подписано вами " + named + ")"; save.Checked = named > 0 || mine.Any(Inventory.HasRecord) || note != null || more; save.Margin = new Padding(0, (int)(12 * k), 0, 0);
            if (mine.Count > 0 || note != null || more) t.Controls.Add(save, 1, 1);
            if (bad != "") t.Controls.Add(new Label { Text = "Список устройств сейчас не прочитать, сохранить его нельзя:\n" + bad, AutoSize = true, MaximumSize = new Size((int)(430 * k), 0), UseMnemonic = false, Margin = new Padding(0, (int)(12 * k), 0, 0) }, 1, 2);
            var p = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, Margin = new Padding(0, (int)(14 * k), 0, 0) };
            var ok = new Button { Text = "Удалить", AutoSize = true }; var no = new Button { Text = "Отмена", AutoSize = true, DialogResult = DialogResult.Cancel };
            p.Controls.Add(no); p.Controls.Add(ok); t.Controls.Add(p, 0, 4); t.SetColumnSpan(p, 2); Controls.Add(t); CancelButton = no; AcceptButton = no;
            ok.Click += delegate
            {
                if (save.Checked) try
                    {
                        string[] torn = Torn(); Store.Again(); if (Store.FileName != own || note == null) { mine = Store.LoadMain(out note); bad = ""; torn = Torn(); }      // пока окно стояло, список мог измениться. Не читается - не удаляем
                        string to = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Lang.T(App.Title + ", мои устройства " + Dates.File(DateTime.Now) + ".xml"));
                        Store.Save(to, mine); if (Store.Load(to).Count != mine.Count) throw new IOException("Записанный файл не читается.");
                        // Файл был испорчен, сейчас или раньше, и прочиталась прошлая версия: исходные кладём рядом, в них могли уцелеть имена, которых в ней нет
                        foreach (string f in note == null ? torn : torn.Concat(new[] { Store.FileName, Store.FileName + ".bak" })) try { File.Copy(f, Path.ChangeExtension(to, null) + " - " + Path.GetFileName(f), true); } catch (FileNotFoundException) { }
                        // Второй список: тот, с которым работали при открытии окна, и личный в профиле, если сейчас выбран не он
                        int n = 2; foreach (string s in Spare(own)) { foreach (string f in new[] { s, s + ".bak" }) try { File.Copy(f, Path.ChangeExtension(to, null) + " - " + n + " - " + Path.GetFileName(f), true); } catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { } n++; }
                    }
                    catch (Exception ex) { Theme.Say(this, "Список не сохранён, поэтому ничего не удаляю:\n" + ex.Message, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                DialogResult = DialogResult.OK;
            };
            Theme.Apply(this);
            Load += delegate { CenterToScreen(); }; Shown += delegate { Activate(); };
        }
    }

    /// <summary>Окно перед установкой: что изменится и зачем.</summary>
    class SetupForm : Form
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        readonly Button yes = new Button { AutoSize = true, FlatStyle = FlatStyle.System, Padding = new Padding(6, 0, 6, 0) }, run = new Button { Text = "Открыть установленный", AutoSize = true }, no = new Button { Text = "Закрыть", AutoSize = true, DialogResult = DialogResult.Cancel };
        readonly Label note = new Label { AutoSize = true, UseMnemonic = false };
        readonly Bitmap flag;
        /// <summary>Установленная программа открыта, эта больше не нужна.</summary>
        public bool Done;

        public SetupForm()
        {
            Text = App.Title; Font = Theme.Base; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Icon = Mark.Icon;
            float k; using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;
            int wide = (int)(470 * k); Func<int, int> px = n => (int)(n * k);
            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(px(14)) };
            flag = Flag.Cyprus(px(32));
            t.Controls.Add(new PictureBox { Image = flag, SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(0, px(3), px(12), 0) }, 0, 0);
            t.Controls.Add(Words(App.Title + " " + App.Version + "\nСканер сети кипрской компании KDG Gold. Бесплатен и для дома, и для бизнеса: на любом числе компьютеров, без регистрации.\nОрганизатор: Дмитрий Калиниченко", wide, FontStyle.Regular, 0), 1, 0);
            Version was = Setup.Installed, mine = new Version(App.Version);
            t.Controls.Add(Words("Чем установленный сканер лучше", wide, FontStyle.Bold, px(14)), 1, 1);
            t.Controls.Add(Words("Портативный тоже находит все устройства. Но без прав администратора порты в брандмауэре Windows не открыть, поэтому он не видит двух вещей: кто подключается к сети прямо сейчас и нет ли в ней лишнего роутера. Установщик получает эти права один раз и даёт сканеру нужный доступ. Плюс ярлыки и один список устройств для всех пользователей компьютера.", wide, FontStyle.Regular, px(6)), 1, 2);
            t.Controls.Add(Words("Что изменится в Windows", wide, FontStyle.Bold, px(12)), 1, 3);
            t.Controls.Add(Words(Setup.Firewall, wide, FontStyle.Regular, px(6)), 1, 4);
            t.Controls.Add(Words("Как удалить", wide, FontStyle.Bold, px(12)), 1, 5);
            t.Controls.Add(Words("Как любую программу, в параметрах Windows (в Windows 7 - в панели управления). Сканер уберёт за собой файлы, настройки, ярлыки, записи в реестре и разрешения в брандмауэре.", wide, FontStyle.Regular, px(6)), 1, 6);
            note.MaximumSize = new Size(wide, 0); note.Margin = new Padding(0, px(10), 0, 0); t.Controls.Add(note, 1, 7);
            yes.Text = was == null ? "Установить" : was < mine ? "Обновить" : "Установить заново";
            run.Visible = was != null;
            if (was != null) note.Text = was == mine ? "Эта версия уже установлена." : "Сейчас установлена версия " + was + (was > mine ? ", она новее этой." : ".");
            var p = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, Margin = new Padding(0, px(14), 0, 0), WrapContents = false };
            p.Controls.Add(no); p.Controls.Add(run); p.Controls.Add(yes); t.Controls.Add(p, 0, 8); t.SetColumnSpan(p, 2);
            Controls.Add(t); CancelButton = no; AcceptButton = yes;
            yes.Click += delegate { Go(); };
            run.Click += delegate { Setup.Launch(); Done = true; Close(); };
            yes.HandleCreated += delegate { SendMessage(yes.Handle, 0x160C, IntPtr.Zero, (IntPtr)1); };      // щит: Windows спросит подтверждение
            string bad = Setup.Unfit(); if (bad != "") { note.Text = bad; yes.Enabled = false; }
            Theme.Apply(this);
            // Размер окна известен только сейчас: ставим посередине и больше не трогаем
            Load += delegate { if (Owner == null) CenterToScreen(); else CenterToParent(); };
            Shown += delegate { Activate(); yes.Focus(); };
        }

        static Label Words(string s, int wide, FontStyle st, int top) { return new Label { Text = s, AutoSize = true, MaximumSize = new Size(wide, 0), UseMnemonic = false, Font = new Font(Theme.Base, st), Margin = new Padding(0, top, 0, 0) }; }
        protected override void Dispose(bool all) { if (all) flag.Dispose(); base.Dispose(all); }

        void Go()
        {
            Version was = Setup.Installed, mine = new Version(App.Version);
            if (was != null && was > mine && Theme.Say(this, Lang.F("Установлена более новая версия {0}. Поставить вместо неё старую {1}?", was, mine), App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            bool close = Setup.Open();
            if (close && Theme.Say(this, Lang.T("Сканер сейчас открыт. Закрыть его и продолжить? Названия и настройки сохранятся."), App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Process p = null; string alone = null; FileStream held = null; Action drop = () => { if (held != null) held.Dispose(); if (alone != null) Setup.Forget(alone); };
            try { alone = Setup.Alone(out held); p = Setup.Raise(alone, "/install " + Setup.Speak + (close ? " /close" : "")); }
            catch (Win32Exception ex) { note.Text = Lang.T("Установить может только администратор этого компьютера. Сканер работает и без установки: просто откройте файл.") + " (" + ex.NativeErrorCode + ")"; drop(); return; }
            catch (Exception ex) { note.Text = "Установка не началась: " + ex.Message; drop(); return; }
            if (p == null) { drop(); note.Text = "Подтверждения не было, на компьютере ничего не изменилось."; return; }
            yes.Enabled = run.Enabled = no.Enabled = false; note.Text = "Устанавливаю...";
            new Thread(() =>
            {
                p.WaitForExit(); int code = p.ExitCode; p.Dispose(); drop();
                try { BeginInvoke(new Action(() =>
                {
                    yes.Enabled = run.Enabled = no.Enabled = true; if (code != 0) { note.Text = "Установка не закончена. Попробуйте ещё раз."; return; }
                    // Программа уже стоит. Если не удался перенос списка или запуск, это отдельная беда, а не сбой установки
                    try { if (!Place.Carry()) Theme.Say(this, "Настройки или снимки сканирований перенеслись не все. Они целы в папке, откуда вы открыли сканер:\n" + Place.Dir, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch (Exception ex) { Theme.Say(this, "Список устройств не сохранён:\n" + Path.Combine(Store.SharedDir, "devices.xml") + "\n\n" + ex.Message, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                    try { Setup.Launch(); Done = true; } catch (Exception ex) { Theme.Say(this, "Не открылось: " + Setup.Exe + "\n\n" + ex.Message, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                    Close();
                })); }
                catch (InvalidOperationException) { }      // окно уже закрыто
            }) { IsBackground = true, Name = "install" }.Start();
        }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (!no.Enabled && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; base.OnFormClosing(e); }
    }
}
