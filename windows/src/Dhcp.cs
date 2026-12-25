// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Прослушивание запросов адреса (DHCP): подключаясь к сети, устройство называет своё имя и выдаёт тип системы.
// Только слушаем: ничего не отвечаем и адресов не раздаём. Доступ в брандмауэре открыт, пока сканер слушает.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;

namespace KdgNetScanner
{
    public class DhcpTip
    {
        public string Mac = "", Name = "", System = "", List = "";
        public string Text { get { return string.Join("; ", new[] { Name == "" ? "" : "имя: " + Name, System == "" ? "" : "система: " + System, List == "" ? "" : "список: " + List }.Where(x => x != "").ToArray()); } }
    }

    public static class Dhcp
    {
        /// <summary>null - это не запрос адреса или пакет испорчен.</summary>
        public static DhcpTip Parse(byte[] r, int n)
        {
            if (n < 241 || n > r.Length || r[0] != 1 || r[1] != 1 || r[2] != 6 || r[236] != 99 || r[237] != 130 || r[238] != 83 || r[239] != 99) return null;
            var t = new DhcpTip { Mac = BitConverter.ToString(r, 28, 6) };
            if (t.Mac == "00-00-00-00-00-00" || t.Mac == BitConverter.ToString(Me)) return null;
            int type = 0;
            for (int o = 240; o < n && r[o] != 255; )
            {
                if (r[o] == 0) { o++; continue; }
                if (o + 1 >= n || o + 2 + r[o + 1] > n) break;
                int code = r[o], len = r[o + 1]; o += 2;
                if (code == 53 && len == 1) type = r[o];
                else if (code == 12) t.Name = Clean(r, o, len);
                else if (code == 60) t.System = Clean(r, o, len);
                else if (code == 55) t.List = string.Join(",", r.Skip(o).Take(len).Select(x => x.ToString()).ToArray());
                else if (code == 81 && len > 3 && t.Name == "" && (r[o] & 4) == 0) t.Name = Clean(r, o + 3, len - 3);
                o += len;
            }
            return type == 1 || type == 3 || type == 8 ? t : null;       // ищу адрес, прошу адрес, спрашиваю настройки
        }

        // Постоянный выдуманный MAC (KDG) для вопроса "кто раздаёт адреса?": другие наши сканеры его узнают и не примут за новое устройство
        static readonly byte[] Me = { 2, 0x4B, 0x44, 0x47, 0x53, 0x43 };

        /// <summary>Вопрос "кто раздаёт адреса?". Предложенный адрес мы не берём: предложение само отменится через минуту.</summary>
        public static byte[] Question(byte[] id)
        {
            var p = new byte[300];
            p[0] = 1; p[1] = 1; p[2] = 6; Array.Copy(id, 0, p, 4, 4); p[10] = 0x80;      // ответ просим разослать всем: своего адреса у выдуманного устройства нет
            Array.Copy(Me, 0, p, 28, 6); p[236] = 99; p[237] = 130; p[238] = 83; p[239] = 99;
            new byte[] { 53, 1, 1, 55, 3, 1, 3, 6, 255 }.CopyTo(p, 240);
            return p;
        }

        /// <summary>Адрес раздатчика из ответа на наш вопрос или "".</summary>
        public static string Offer(byte[] r, int n, byte[] id)
        {
            if (n < 244 || n > r.Length || r[0] != 2 || id == null || !r.Skip(4).Take(4).SequenceEqual(id) || r[236] != 99 || r[237] != 130) return "";
            for (int o = 240; o + 1 < n && r[o] != 255; )
            {
                if (r[o] == 0) { o++; continue; }
                int len = r[o + 1]; if (o + 2 + len > n) return "";
                if (r[o] == 54 && len == 4) return r[o + 2] + "." + r[o + 3] + "." + r[o + 4] + "." + r[o + 5];
                o += 2 + len;
            }
            return "";
        }

        static string Clean(byte[] r, int o, int len)
        {
            string s = new string(Encoding.UTF8.GetString(r, o, len).Select(c => char.IsControl(c) || c == ';' ? ' ' : c).ToArray()).Trim();
            return s.Length > 60 ? s.Substring(0, 60) : s;
        }

        /// <summary>Вид по системе и по списку запрошенных настроек: у каждой системы он свой.</summary>
        public static string Guess(string text)
        {
            string sys = Part(text, "система: ").ToLowerInvariant(), list = Part(text, "список: ");
            Func<string[], bool> has = w => w.Any(x => sys.Contains(x));
            if (has(new[] { "xbox" })) return "приставка Xbox";
            if (sys.StartsWith("ps4") || sys.StartsWith("ps5") || has(new[] { "playstation" })) return "приставка PlayStation";
            if (has(new[] { "jetdirect", "hewlett-packard", "laserjet" })) return "принтер";
            if (has(new[] { "yealink", "grandstream", "polycom", "snom" })) return "IP-телефон";
            if (has(new[] { "ruckus", "arubaap", "ubnt" })) return "точка Wi-Fi";
            if (has(new[] { "roku" })) return "телевизор или Roku";
            // Под Windows подделываются и простые приборы: радио DABMAN точка Ruckus приняла за Windows XP. Верим, только если совпало и имя системы, и список
            bool winList = list.StartsWith("1,3,6,15,31,33,43,44,46,47");
            if (sys.StartsWith("msft") && winList) return "компьютер с Windows";
            if (sys.StartsWith("msft") || winList) return "похоже на компьютер с Windows";
            if (list.StartsWith("1,121,3,6,15"))
            {
                string[] p = list.Split(',');
                return p.Contains("95") && p.Contains("44") ? "компьютер Mac" : "iPhone или iPad";
            }
            if (sys.StartsWith("android-dhcp")) return "похоже на технику с Android";
            return "";
        }

        static string Part(string text, string key)
        {
            foreach (string x in text.Split(new[] { "; " }, StringSplitOptions.None)) if (x.StartsWith(key)) return x.Substring(key.Length);
            return "";
        }
    }

    /// <summary>Слушатель. Порт открываем, только когда доступ в брандмауэре уже есть, иначе Windows покажет человеку своё окно с вопросом.</summary>
    public class Ears
    {
        volatile bool stop;
        Mutex sign;
        UdpClient u;
        int asking; Action<uint, List<string>> next;      // next - спросили ещё раз, пока шёл прежний опрос: сеть могла смениться

        /// <summary>Кто раздаёт адреса (null - сеть общественная, не спрашивали). Спрашиваем каждую сеть отдельно: у проводной и Wi-Fi раздатчики могут быть разные, это не ошибка. found приходит не из потока окна.</summary>
        public void AskServers(Action<uint, List<string>> found)
        {
            if (u == null || stop) return;
            if (Interlocked.Exchange(ref asking, 1) == 1) { Volatile.Write(ref next, found); if (Volatile.Read(ref asking) == 0) Again(); return; }
            new Thread(() =>
            {
                try
                {
                    // карту с неизвестным профилем не спрашиваем; профиль читается перед каждой картой: опрос прежней идёт до 4 с (Джон 238-240)
                    foreach (Adapter a in Net.Adapters().Where(x => !x.Vpn && x.HasGateway && x.Mask < 0xFFFFFFFE)) { if (stop) return; List<string> l = Wall.MayAsk()(a.Index) ? Ask(a) : null; if (!stop) found(a.Ip, l); }
                }
                finally { Interlocked.Exchange(ref asking, 0); Again(); }
            }) { IsBackground = true, Name = "dhcp servers" }.Start();
        }
        void Again() { Action<uint, List<string>> f = Interlocked.Exchange(ref next, null); if (f != null) AskServers(f); }

        List<string> Ask(Adapter a)
        {
            var l = new List<string>(); var id = new byte[4]; new Random().NextBytes(id); byte[] q = Dhcp.Question(id);
            try
            {
                using (var s = new UdpClient(AddressFamily.InterNetwork))
                {
                    s.EnableBroadcast = true;
                    s.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);      // порт 68 держит и сама Windows, она свои ответы получит тоже
                    s.Client.Bind(new IPEndPoint(Net.ToAddress(a.Ip), 68));
                    var to = new IPEndPoint(IPAddress.Broadcast, 67); var sw = Stopwatch.StartNew(); bool again = false;
                    s.Send(q, q.Length, to);
                    while (sw.ElapsedMilliseconds < 4000 && !stop)
                    {
                        if (!again && sw.ElapsedMilliseconds > 1500) { again = true; s.Send(q, q.Length, to); }
                        s.Client.ReceiveTimeout = 500;
                        IPEndPoint from = null; byte[] r;
                        try { r = s.Receive(ref from); } catch (SocketException) { continue; }
                        string ip = Dhcp.Offer(r, r.Length, id);
                        if (ip != "" && !l.Contains(ip)) l.Add(ip);
                    }
                }
            }
            catch (SocketException) { }      // порт 68 не дали: просто не знаем
            return l;
        }

        /// <summary>tell - сообщение о готовности или причине отказа. События приходят не из потока окна.</summary>
        public void Start(Action<DhcpTip> heard, Action<bool, string> tell)
        {
            try { sign = new Mutex(false, Access.Sign); } catch (UnauthorizedAccessException) { }      // уже слушает сканер другого пользователя: доступ и так открыт
            new Thread(() =>
            {
                string err = Access.Open(() => stop);
                if (stop) return;
                if (err != "") { Stop(); tell(false, err); return; }
                try
                {
                    using (var c = new UdpClient(AddressFamily.InterNetwork))
                    {
                    c.Client.Bind(new IPEndPoint(IPAddress.Any, 67));
                    u = c;
                    if (stop) { c.Close(); return; }
                    tell(true, "");
                    while (!stop)
                    {
                        IPEndPoint from = null;
                        byte[] r;
                        try { r = c.Receive(ref from); }
                        catch (SocketException) { if (stop) return; Thread.Sleep(200); continue; }
                        DhcpTip t = Dhcp.Parse(r, r.Length);
                        if (t != null) heard(t);
                    }
                    }
                }
                catch (ObjectDisposedException) { }
                catch (NullReferenceException) { }       // сокет закрыли во время ожидания
                catch (SocketException) { if (!stop) { Stop(); tell(false, "порт 67 занят другой программой или вторым сканером"); } }
            }) { IsBackground = true, Name = "dhcp" }.Start();
        }

        public void Stop()
        {
            stop = true;
            if (u != null) u.Close();
            if (sign != null) { sign.Dispose(); sign = null; }      // доступ закроется сам за пару секунд
        }
    }

    /// <summary>Что в Windows может закрывать сканеру ответы. Только смотрим, ничего не меняем.</summary>
    public static class Wall
    {
        public const string NoSetup = "сканер запущен без установки", Public = "Windows считает эту сеть общественной", Silent = "никто не ответил";

        /// <summary>Подключения, которые Windows считает общественными, и те, про которые не узнали: наши правила там могут не действовать. null - не узнали ни про одно.</summary>
        public static HashSet<int> Publics(List<Adapter> ads)
        {
            bool off; Dictionary<int, bool> d = Profiles(out off);
            if (off) return new HashSet<int>();      // брандмауэр Windows выключен, охранять некому
            if (d == null || d.Count == 0) return null;
            var l = new HashSet<int>(d.Where(x => x.Value).Select(x => x.Key));
            foreach (Adapter a in ads) if (!d.ContainsKey(a.Index)) l.Add(a.Index);      // профиль неизвестен - как общественная (Джон 238)
            return l;
        }
        /// <summary>Можно ли спрашивать раздатчик через эту карту: только если Windows прямо назвала её сеть частной (или брандмауэр выключен). Решается по номеру карты в момент опроса (Джон 239).</summary>
        public static Func<int, bool> MayAsk()
        {
            bool off; Dictionary<int, bool> d = Profiles(out off);
            if (off) return i => true;
            if (d == null) return i => false;
            return i => { bool pub; return d.TryGetValue(i, out pub) && !pub; };
        }
        /// <summary>Номер карты -> общественная ли сеть, только про те, что Windows назвала. off - брандмауэр для общественных сетей выключен. null - узнать не удалось.</summary>
        static Dictionary<int, bool> Profiles(out bool off)
        {
            off = false;
            try
            {
                dynamic fw = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                if (!(bool)fw.FirewallEnabled(4)) { off = true; return null; }
                var d = new Dictionary<int, bool>();
                try
                {
                    using (var s = new System.Management.ManagementObjectSearcher(@"root\StandardCimv2", "SELECT InterfaceIndex, NetworkCategory FROM MSFT_NetConnectionProfile"))
                        foreach (System.Management.ManagementBaseObject o in s.Get())
                        {
                            int i = Convert.ToInt32(o["InterfaceIndex"]); bool pub = Convert.ToInt32(o["NetworkCategory"]) == 0;
                            bool was; d[i] = d.TryGetValue(i, out was) ? was || pub : pub;
                        }
                }
                catch (System.Management.ManagementException)      // Windows 7: MSFT_NetConnectionProfile появился только в Windows 8 (Джон 237); список сетей Windows есть с Vista
                {
                    foreach (Adapter a in Net.Adapters())
                    {
                        if (a.Index == 0) continue;
                        bool? p = LocalProfile.IsPublic(a.Id); if (p != null) d[a.Index] = p.Value;
                    }
                }
                return d;
            }
            catch (Exception) { return null; }
        }
        /// <summary>Почему в этой сети слушать не стоит; пусто - можно.</summary>
        public static string Shut()
        {
            List<Adapter> ad = Net.Adapters().Where(a => a.HasGateway).ToList(); HashSet<int> pub = Publics(ad);      // один список карт на оба шага (Джон 240)
            if (pub == null) return "не удалось узнать у Windows, частная ли это сеть";
            return ad.Count > 0 && ad.All(a => pub.Contains(a.Index)) ? Public : "";
        }

        /// <summary>Работающие сторонние файрволы, как их называет Центр безопасности Windows.</summary>
        public static string Others()
        {
            var l = new List<string>();
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM FirewallProduct"))
                    foreach (System.Management.ManagementBaseObject o in s.Get())
                        if ((Convert.ToUInt32(o["productState"]) & 0x1000) != 0) l.Add(("" + o["displayName"]).Trim());
            }
            catch (Exception) { }      // на серверной Windows Центра безопасности нет
            return string.Join(", ", l.Where(x => x != "").Distinct().ToArray());
        }

        /// <summary>Спокойное объяснение для человека: чего не видно, почему и что можно сделать.</summary>
        public static string Explain(string why)
        {
            const string lost = "Сканер не видит двух вещей: кто подключается к сети прямо сейчас и нет ли в ней второго раздатчика адресов. Остальное работает как обычно.\n\n";
            if (why == NoSetup) return lost + "Причина: сканер запущен без установки. Чтобы видеть и это, откройте меню Справка, \"Установить на этот компьютер\". Windows один раз спросит подтверждение.";
            if (why == Public) return lost + "Причина: Windows отметила эту сеть как общественную, например как в кафе, и держит входы закрытыми.\n\nЕсли это ваша домашняя или рабочая сеть, отметьте её как частную: Параметры, Сеть и Интернет, Свойства подключения, \"Частные\" (Private). Потом закройте и снова откройте сканер. В чужой сети лучше оставить как есть.";
            string other = Others();
            return lost + "Причина: " + why + "." + (other == "" ? "" : "\n\nСетью на этом компьютере управляет ещё и " + other + ". Если в нём есть список разрешённых программ, добавьте туда " + App.Title + ": входящие UDP 67 и 68, только местная сеть.");
        }
    }

    /// <summary>
    /// Доступ в брандмауэре. Правило создаёт установщик, выключенным. Сканер работает без прав администратора и менять его не может:
    /// он просит задачу Windows, а та (от SYSTEM, этот же exe с ключом /access) включает правило, ждёт, пока сканер слушает,
    /// и выключает. Сканер закрыли, он завис и снят или ПК перезагрузили - правило всё равно выключится.
    /// </summary>
    public static class Access
    {
        public const string Sign = "Global\\KDG_NetScanner_listen";
        internal const string LocalSign = "Global\\KDG_NetScanner_local";
        internal const string LocalTcp = "KDG Сканер сети: местный обмен TCP";
        internal const string LocalUdp = "KDG Сканер сети: местный обмен UDP";
        internal const string Rule = "KDG Сканер сети: запросы адреса (DHCP)";
        internal const string Rule2 = "KDG Сканер сети: раздатчики адресов (DHCP)";      // ответы на вопрос "кто раздаёт адреса?", порт 68
        internal const string TaskName = "\\KDG\\NetScanner access";

        // Правило с таким именем мог завести и администратор. Включаем, выключаем и слушаем только под своим: то же имя, наш файл, наша группа, тот же порт
        static bool Own(dynamic r, string name)
        {
            return r.Name as string == name && r.Grouping as string == "KDG" && string.Equals(r.ApplicationName as string, Assembly.GetExecutingAssembly().Location, StringComparison.OrdinalIgnoreCase) &&
                (int)r.Direction == 1 && (int)r.Action == 1 && (int)r.Protocol == (name == LocalTcp ? 6 : 17) &&
                r.LocalPorts as string == (name == Rule ? "67" : name == Rule2 ? "68" : "48138") &&
                (int)r.Profiles == 3 && (name == Rule || name == Rule2 ||
                String.Equals(r.RemoteAddresses as string, "LocalSubnet", StringComparison.OrdinalIgnoreCase));
        }
        static dynamic Find(string name)
        {
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")), rules = policy.Rules, first = rules.Item(name); if (Own(first, name)) return first;
            foreach (dynamic r in rules) if (Own(r, name)) return r;      // первым попалось чужое с тем же именем
            throw new System.IO.FileNotFoundException(name);
        }
        static bool IsOpen(bool local)
        {
            return local ? (bool)Find(LocalTcp).Enabled && (bool)Find(LocalUdp).Enabled : (bool)Find(Rule).Enabled;
        }
        // Каждое правило отдельно: сбой с одним не мешает закрыть второе. Неудачу видно в журнале Windows "Приложение"
        static bool Set(bool on, bool local)
        {
            bool ok = true;
            foreach (string name in local ? new[] { LocalUdp, LocalTcp } : new[] { Rule2, Rule })
                for (int i = 1; ; i++)
                    try { Turn(name, on); break; }
                    catch (Exception ex)
                    {
                        if (i < 3) { Thread.Sleep(500); continue; }
                        ok = false; Note("Правило брандмауэра \"" + name + "\" не удалось " + (on ? "включить" : "ВЫКЛЮЧИТЬ, доступ мог остаться открытым") + ": " + (ex.InnerException ?? ex).Message);
                        break;
                    }
            return ok;
        }
        internal static void Note(string text)
        {
            try { EventLog.WriteEntry("Application", App.Title + ". " + text, EventLogEntryType.Error, 1); } catch (Exception) { }      // журнал недоступен: писать больше некуда
        }
        static void Turn(string name, bool on) { Find(name).Enabled = on; }

        /// <summary>Пустая строка - открыто.</summary>
        public static string Open(Func<bool> stop, bool local = false)
        {
            try
            {
                // Порт открываем, только когда правило наше и в этой сети действует: иначе Windows покажет человеку своё окно с вопросом
                try { IsOpen(local); }
                catch (Exception ex)
                {
                    if (!Setup.Here) return Wall.NoSetup;
                    return (ex.InnerException ?? ex) is System.IO.FileNotFoundException ? "доступ в брандмауэре Windows не настроен, установите сканер заново" : "служба брандмауэра Windows не отвечает";
                }
                if (!local)
                {
                    string shut = Wall.Shut();
                    if (shut != "") return shut;
                }
                for (int i = 0; i < 40 && !stop(); i++)
                {
                    // Прежняя задача могла как раз закрывать доступ, поэтому просим не один раз
                    if (i % 15 == 0)
                        using (Process p = Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"" + TaskName + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden }))
                            if (p.WaitForExit(10000) && p.ExitCode != 0) return "нет задачи Windows, переустановите сканер";
                    Thread.Sleep(400);
                    if (IsOpen(local)) { Thread.Sleep(1500); if (IsOpen(local)) return ""; }
                }
                return "доступ в брандмауэре не открылся";
            }
            catch (Exception) { return "доступ в брандмауэре не открылся"; }
        }

        static bool Listening(string signal)
        {
            try { Mutex m; if (!Mutex.TryOpenExisting(signal, out m)) return false; m.Dispose(); }
            catch (UnauthorizedAccessException) { }       // есть, но чужой
            int me = Process.GetCurrentProcess().Id;
            string path = Assembly.GetExecutingAssembly().Location;
            foreach (Process p in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(path)))
                using (p)
                    try { if (p.Id != me && string.Equals(p.MainModule.FileName, path, StringComparison.OrdinalIgnoreCase)) return true; }
                    catch (Exception) { }     // процесс успел закрыться
            return false;
        }

        /// <summary>Работа задачи. Запускается от SYSTEM, чужих данных не читает.</summary>
        public static int Guard()
        {
            try
            {
                bool ok = Set(false, false) & Set(false, true);
                bool dhcp = false, local = false;
                try
                {
                    for (;;)
                    {
                        bool wantDhcp = Listening(Sign), wantLocal = Listening(LocalSign);
                        if (wantDhcp != dhcp) dhcp = SwitchRules(wantDhcp, false);
                        if (wantLocal != local) local = SwitchRules(wantLocal, true);
                        if (!wantDhcp && !wantLocal) break;
                        Thread.Sleep(1000);
                    }
                }
                finally { ok = Set(false, false) & Set(false, true) & ok; }
                return ok ? 0 : 1;
            }
            catch (Exception ex) { Note("Доступ: " + ex.Message); return 1; }
        }

        static bool SwitchRules(bool on, bool local)
        {
            if (Set(on, local)) return on;
            // Если открылась лишь часть входов, сразу закрыть их.
            if (on && Set(false, local)) return false;
            throw new InvalidOperationException("Не удалось закрыть входы");
        }
    }
}
