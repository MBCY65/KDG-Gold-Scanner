// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// KDG Gold Scanner: модель, настройки, хранение списка, WoL, экспорт. C# 5 (собирается csc.exe из Windows).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    public static class App
    {
        public const string Title = "KDG Gold Scanner";
        public const string Site = "https://kdggold.com/";      // без языка: для списка программ Windows и извещения о версии
        /// <summary>Страница сайта на языке программы. Сайт есть на четырёх языках, остальным открываем английский. Считаем при нажатии, а не при запуске.</summary>
        static string Page(string path) { string l = Lang.Code; return "https://www.kdggold.com/" + (l == "ru" || l == "de" || l == "el" ? l : "en") + "/" + path; }
        public static string Home { get { return Page(""); } }
        public static string AboutUs { get { return Page("content/about-us/"); } }
        public const string Signer = "KDG GOLD & SILVER COIN PARTNERS LTD";      // имя в подписи Microsoft
        public static readonly string Feedback = "https://feedback.kdggold.eu/feedback.php";      // адрес приёмника сообщений на сайте; пусто = пункт меню скрыт
        public static readonly string ShareTo = "https://feedback.kdggold.eu/share.php";      // приёмник ответов общей базы; в settings.xml можно указать другой (ShareUrl)
        public const string Version = "1.42.1";
    }

    /// <summary>Даты для человека - так, как заданы в его Windows (Язык и регион). В служебных файлах программы формат свой и постоянный.</summary>
    public static class Dates
    {
        public static string Day(DateTime t) { return t.ToString("d"); }
        public static string Time(DateTime t) { return t.ToString("t"); }
        public static string Full(DateTime t) { return t.ToString("g"); }
        public static string Exact(DateTime t) { return t.ToString("G"); }
        /// <summary>То же для имени файла, с секундами: двоеточие и косую черту Windows в именах не разрешает, вместо них дефис.</summary>
        public static string File(DateTime t) { return File(t, CultureInfo.CurrentCulture); }
        public static string File(DateTime t, CultureInfo c)
        {
            string time = c.DateTimeFormat.LongTimePattern; if (time.IndexOf('s') < 0) time = "HH:mm:ss";      // секунды убраны в настройках, а имена повторяться не должны
            string s = t.ToString("d", c).Trim() + " " + t.ToString(time, c).Trim();
            foreach (char x in Path.GetInvalidFileNameChars()) s = s.Replace(x, '-');
            return new string(s.Where(x => char.GetUnicodeCategory(x) != UnicodeCategory.Format).Select(x => char.IsWhiteSpace(x) ? ' ' : x).ToArray()).TrimEnd(' ', '.');
        }
    }

    /// <summary>Одно устройство = одна строка таблицы. Меняется только в потоке окна.</summary>
    public class Device
    {
#if !LINUX
        internal DateTime PingAt;      // LastSeen обновляется и при тихом обходе без замера
#endif
        internal Device McpCopy() { return (Device)MemberwiseClone(); }
        internal DeviceMark Mark;
        internal string Asset = "", Serial = "", Purchased = "", Warranty = "", Supplier = "", Responsible = "", InventoryNote = "";
        internal string Purpose = ""; internal Permission Allowed;      // для описи сети. Наружу не уходят: ни в общую базу, ни соседям
        internal readonly Dictionary<int, DateTime> Opened = new Dictionary<int, DateTime>();
        public string Subnet = "", RemoteNet = "", Via = "";
        // Обмен названиями в одной сети: в каком проходе устройство видели и при каком роутере (эпоха Near). Только в памяти
        public int SeenPass = -1, NearEpoch = -1; public bool SeenChecked;      // проход, в котором ответило, эпоха роутера, ответило ли после проверки роутера в проходе (Near)
        public bool HasOui
        {
            get
            {
                byte[] m = Net.ParseMac(Mac);
                return m != null && (m[0] & 3) == 0 && m.Any(b => b != 0) && !Kind.IsVirtual(Mac);
            }
        }
        public bool CanShare { get { return !Remote && HasOui; } }
        public bool Remote { get { return RemoteNet != ""; } }
        public uint Ip;                 // 192.168.10.1 = 0xC0A80A01
        public string Mac = "";         // AA-BB-CC-DD-EE-FF или пусто
        public string HostName = "";
        internal Local.View Received;
        public string CustomName = "";  // имя, заданное в программе
        internal bool PathWifi;
        internal Nic LocalCard;
        internal Port SpeedPort;
        internal Switch SpeedSwitch;
        public string Speed = "", Socket = "", SocketRate = "";
        // Для выбора диапазона сохраняем число до округления для показа.
        internal double PathRate;
        public string Path
        {
            get { return Pace.Tell(PathRate, 0); }
            set { PathRate = string.IsNullOrEmpty(value) ? 0 : Pace.Number(value); }
        }
        public string Comment = "", Place = "";      // Place - где стоит: "2-й этаж", "бойлерная"
        public string What = "", Brand = "", Model = "";   // ответ человека "Да, это оно"
        public bool Answered { get { return What != ""; } }
        /// <summary>Модель, как её объявило само устройство в этом запуске. Имя устройства (в нём бывает имя хозяина) сюда не попадает. Не сохраняется</summary>
        string saysModel = "", says = "";
        /// <summary>Модель для всех выводов. 1.39 A3: при споре MAC пусто; при разных точных моделях строк одного MAC - самая свежая (Base.Settle).
        /// Своё наблюдение строки - OwnModel/OwnSays: на нём ранг, свежесть, слияние, сохранение.</summary>
        public string SaysModel { get { return MacDispute != "" ? "" : MacView != null ? MacView[1] : saysModel; } set { saysModel = value ?? ""; } }
        internal string OwnModel { get { return saysModel; } }
        internal string OwnSays { get { return says; } }
        internal string OwnFrom { get { return saysFrom; } }
        /// <summary>1.39 A3: вычисляется в Base.Settle, не сохраняется. MacDispute - варианты спора с другой строки того же MAC; MacView - says и модель самой свежей строки MAC.</summary>
        internal string MacDispute = ""; internal string[] MacView;
        public string SaysAlso = "";      // 1.39 A3: устройство называет разные модели (все через " / ", "..." - есть ещё). Не пусто - Says, SaysModel и SaysFrom пусты: спорное не подставляем и не отправляем
        public List<string[]> TableFrom = new List<string[]>();      // 1.39 (Джон 232 Р1): {id, модель} строк таблицы последнего опроса - только для кода способа в отправке, не сохраняется
        public string SaysTable = "";      // 1.39 A4: что устройство сказало по строкам таблицы сообщества ("... [id]; ..."), только показ
        string saysFrom = "";
        /// <summary>1.39: id способа, давшего SaysModel; едет вместе с моделью, "" - неизвестно (старые записи). Для показа - вместе с SaysModel (MacView, Джон 201 C45).</summary>
        public string SaysFrom { get { return MacDispute != "" ? "" : MacView != null ? MacView[2] : saysFrom; } set { saysFrom = value ?? ""; } }
        internal string SwitchDescription = "";
        /// <summary>Ответ что-то называет. "Другое" без марки и модели - нет: остаётся догадка</summary>
        public bool Told { get { return Answered && Base.Text(What, Brand, Model) != ""; } }
        public long Ping = -1;          // мс; -1 = на ping не отвечает
        public double[] Lag = new double[0];   // точные времена отклика, мс, по возрастанию; пусто = не мерили
        internal ServiceCheck Check;
        public List<int> Ports = new List<int>();
        public List<string> Shares = new List<string>();
        public string ShareNote = "";   // почему нет списка папок
        public int ShareRun;            // номер последнего запроса папок: ответ на более ранний запрос уже не нужен
        public HashSet<string> Unsure = new HashSet<string>();   // папки, про которые не успели узнать, открываются ли они
        public HashSet<string> Locked = new HashSet<string>();   // папки, которые с текущей учёткой не открываются
        public const string Unread = "(не прочитаны)", Reading = "(читаю...)";
        /// <summary>Папки есть, но их ещё не читали: у строки стоит плюсик.</summary>
        public bool CanRead { get { return Online && Ports.Contains(445) && Shares.Count == 0 && ShareNote == Unread; } }
        public bool NeedLogin { get { return ShareNote == "(нужен вход)"; } }
        /// <summary>Прочитанные папки больше не годятся, ответа на начатый запрос не ждём.</summary>
        public void DropShares() { Shares = new List<string>(); Locked = new HashSet<string>(); Unsure = new HashSet<string>(); ShareNote = Ports.Contains(445) ? Unread : ""; ShareRun++; }
        internal bool Important;
        internal string LastNetwork = "";
        public DateTime LastSeen = DateTime.MinValue, FirstSeen = DateTime.MinValue;
        public DateTime SaysAt = DateTime.MinValue;
        /// <summary>1.39 A3: единственное место, где меняются Says, SaysModel, SaysFrom, SaysAlso и SaysAt (Джон 191). Спор очищает три основных поля;
        /// у устройства с ответом изменение спора делает снимок своей базы устаревшим (Base.Stale).</summary>
        internal void SetSays(string says, string model, string from, string also, DateTime at)
        {
            also = also ?? ""; if (also != "") says = model = from = "";
            Says = says ?? ""; SaysModel = model ?? ""; SaysFrom = from ?? ""; SaysAlso = also; SaysAt = at;
        }
        internal void TakeSays(Device n) { SetSays(n.says, n.saysModel, n.saysFrom, n.SaysAlso, n.SaysAt); }
        /// <summary>Ранг сведений о модели: 3 - спор, 2 - точная модель, 1 - общая ("MediaRenderer"), 0 - ничего.</summary>
        internal int SaysRank { get { return SaysAlso != "" ? 3 : saysModel != "" ? (Evidence.Exact(saysModel) ? 2 : 1) : 0; } }
        /// <summary>Дата ответа о модели в UTC; у записи без модели и спора дата не считается (старый XML после сброса).</summary>
        internal DateTime SaysUtc { get { return SaysRank == 0 || SaysAt == DateTime.MinValue ? DateTime.MinValue : SaysAt.Kind == DateTimeKind.Utc ? SaysAt : SaysAt.ToUniversalTime(); } }
        /// <summary>1.39 A3, единое правило для всех путей (Apply, Renew, Join, Follow): сведения n лучше этих?
        /// Общая модель спор не снимает никогда. Обе даты есть и разные - свежее по UTC. Иначе - выше ранг (спор > точная > общая > пусто);
        /// запись без даты старше любой с датой; при равном ранге без дат решает tie (кто позже опрашивал), с равными датами - остаётся своё.</summary>
        /// A4 (координатор 23.12, Джон 211): если свежий опрос этой строки дал точную модель по таблице, её сведения целиком остаются, чужие не берутся.
        /// Признак только в памяти, в файл не пишется и при переезде не переносится.</summary>
        internal bool TakesSays(Device n, bool tie = false)
        {
            if (!OlderSays(n, tie)) return false;
            if (!TableExact) return true;
            if (ProbeOwn || ProbeCodes.Count == 0) return false;      // свой опрос дал модель или спор - он и остаётся (запомнено при Apply, а не текущая строка - Джон 212)
            // свой опрос назвал точные коды только по таблице: чужие сведения берутся, лишь когда называют ровно те же коды (не семейство, не один из спорящих)
            Func<string, string> bare = x => { var m = System.Text.RegularExpressions.Regex.Match(x.Trim(), @"^(.*\S)\s*\(([^()]*)\)$"); return m.Success && m.Groups[2].Value.Trim() != "" && string.Equals(Base.BrandOf(m.Groups[2].Value), m.Groups[2].Value.Trim(), StringComparison.OrdinalIgnoreCase) ? m.Groups[1].Value : x.Trim(); };      // только вся скобка - марка (Джон 212: "Sony V2" - код)
            var theirs = new[] { n.OwnModel }.Concat(n.SaysAlso.Split(new[] { " / " }, StringSplitOptions.None).Select(bare)).Where(x => x != "").ToList();
            return theirs.Count > 0 && theirs.All(m => ProbeCodes.Any(c => Evidence.Same(c, m))) && ProbeCodes.All(c => theirs.Any(m => Evidence.Same(c, m)));
        }
        public bool TableExact, ProbeOwn;      // только в памяти (Store.Xml их не пишет); ProbeOwn - свой опрос дал модель или спор
        public List<string> ProbeCodes = new List<string>();      // A4: все точные коды своего опроса (и за пределом показа), только в памяти
        internal bool OlderSays(Device n, bool tie = false)
        {
            int a = SaysRank, b = n.SaysRank; if (b == 0) return false;
            if (a == 3 && b == 1) return false; if (a == 1 && b == 3) return true;      // общая модель и спор: спор всегда важнее, в обе стороны
            DateTime x = SaysUtc, y = n.SaysUtc;
            if (x != y && (x == DateTime.MinValue || y == DateTime.MinValue)) return y != DateTime.MinValue;      // запись без даты старше любой с датой
            if (x != y) return y > x;
            if (a != b) return b > a;
            return x == DateTime.MinValue && y == DateTime.MinValue && tie && !(n.SaysAlso == SaysAlso && n.saysModel == saysModel && n.says == says);
        }
        public DateTime Probed = DateTime.MinValue;      // когда узнавали порты и имя: тихий обход видит только, что устройство в сети
        public string Shared = "";      // что уже отправлено в общую базу
        public string Not = "";         // модели из общей базы, про которые человек сказал "нет": МАРКА|МОДЕЛЬ через запятую
        public string Visits = "";      // когда было в сети
        public int Missed;              // сколько проверок подряд не ответило
        public bool Online;
        public bool Checked;            // с запуска программы уже проверялось; пока нет, состояние неизвестно
        public bool IsNew;
        public bool Fresh;              // в памяти программы его не было; новым назовём в конце сканирования
        public List<int> TvPorts = new List<int>();   // открытые служебные порты телевизоров, в столбце портов не показываются
        internal HashSet<string> ScanServices;
        public HashSet<string> Services = new HashSet<string>();   // что устройство умеет (Bonjour): _airplay, _googlecast...
        /// <summary>Марка и модель, которые устройство само сообщает в сети (UPnP); для выводов - как SaysModel.</summary>
        public string Says { get { return MacDispute != "" ? "" : MacView != null ? MacView[0] : says; } set { says = value ?? ""; } }
        public string Web = "";         // заголовок страницы, веб-сервер, сертификат, SSH
        public List<int> Odd = new List<int>();      // особые порты (Tuya, MikroTik, камеры...), проверяются у неопознанных и при расследовании
        public string Dhcp = "";        // как представилось, когда просило адрес: имя, система, список настроек
        public int Ttl;                 // 64 - Linux, Android, Apple; 128 - Windows; 255 - простая техника; 0 - не знаем
        public DateTime BlueAt;      // когда его так было слышно
        public string BlueName = "", BlueGuess = "";  // похоже, то же устройство слышно по Bluetooth
        public bool WsdPc;              // 1.39: WS-Discovery назвал тип pub:Computer (на время скана)
        public bool AppleHint;          // случайный MAC и открыт порт 49152: так бывает у iPhone и iPad
        public bool Expanded;

        public string IpText { get { return Net.ToText(Ip); } }
        public string Vendor { get { return Kind.VendorOf(Mac); } }      // 1.39: у виртуальной - программа, а не владелец блока MAC
        public string Guess { get { return Kind.Full(this); } }
        /// <summary>То же без модели, которая под вопросом. "" - неизвестно, что это: способ подключения вид не заменяет.</summary>
        public string Firm { get { return Kind.Firm(this, true); } }
        int levelEra = -1; string levelText = "";
        /// <summary>Насколько уверен вывод "что это" (как в окне "Расследовать"); считается один раз на перестройку таблицы</summary>
        public string Level { get { if (levelEra != Kind.Era) { levelText = new Case(this).Level; levelEra = Kind.Era; } return levelText; } }
        /// <summary>Догадка, а не факт: рядом в таблице знак вопроса и можно ответить Да или Нет (правило Тима 18.12: точное - как факт)</summary>
        public bool Doubt { get { if (Kind.What(this) == "") return false; return !Told && !Kind.IsFact(Level); } }
        public string PortsText { get { return string.Join(", ", Ports.Select(p => p.ToString()).ToArray()); } }
        public string SharesText { get { return Shares.Count > 0 ? string.Join(", ", Shares.Select(s => Locked.Contains(s) ? s + " (закрыта)" : Unsure.Contains(s) ? s + " (не проверена)" : s).ToArray()) : ShareNote; } }
        /// <summary>Имя папки - как есть, пометка - на языке программы.</summary>
        public string ShareName(string s) { return Locked.Contains(s) ? Lang.F("{0} (закрыта)", s) : Unsure.Contains(s) ? Lang.F("{0} (не проверена)", s) : s; }
        public bool PaceFailed;      // последний замер скорости ответа не получил
        /// <summary>Почему нет отклика или скорости, словами для человека: чаще всего телефон просто спит (Тим 20.12.2026). Пусто - объяснять нечего.</summary>
        public string Asleep { get { return !Online || !Checked ? "" : Ping < 0 ? "Устройство в сети, но на ping не отвечает. Возможно, оно спит: так телефоны и планшеты берегут батарею. Или ответы на ping в нём отключены. Это не поломка. Разбудите его и просканируйте ещё раз." : PaceFailed && Speed == "" ? "Измерить скорость не удалось. Возможно, устройство спит: так телефоны и планшеты берегут батарею. Или оно не отвечает на большие запросы. Это не поломка. Разбудите его и измерьте ещё раз." : ""; } }
        public string PingText
        {
            get { return !Online ? "" : Ping < 0 ? "нет пинга" : Ping == 0 ? "<1 мс" : Ping + " мс"; }
        }
        public string StateText { get { return Online ? (IsNew ? "новое" : "в сети") : Checked ? "не в сети" : "ещё не проверено"; } }
        public string FirstText { get { return FirstSeen == DateTime.MinValue ? "" : Dates.Full(FirstSeen); } }
        public string SeenText { get { return LastSeen == DateTime.MinValue ? "" : Dates.Full(LastSeen); } }
    }

    public class Adapter
    {
        public string Name;
        public int Index;               // номер подключения в Windows
        public uint Ip, Mask, Gateway;
        public uint Dhcp;               // кто выдал адрес этому компьютеру, по данным Windows; 0 - неизвестно
        public bool HasGateway, Vpn;
        public bool Wired;              // этот ПК сам подключён кабелем
        public uint First { get { uint n = Ip & Mask; return Mask >= 0xFFFFFFFE ? n : n + 1; } }
        public uint Last { get { uint b = Broadcast; return Mask >= 0xFFFFFFFE ? b : b - 1; } }
        /// <summary>Вся сеть, как её показывают другие сканеры: с адресом самой сети (.0) и общим адресом (.255). У устройств таких адресов не бывает, поэтому при сканировании они пропускаются.</summary>
        public uint From { get { return Mask >= 0xFFFFFFFE ? First : Ip & Mask; } }
        public uint To { get { return Mask >= 0xFFFFFFFE ? Last : Broadcast; } }
        public bool Service(uint ip) { return Mask < 0xFFFFFFFE && Contains(ip) && (ip == From || ip == To); }
        public uint Broadcast { get { return (Ip & Mask) | ~Mask; } }
        public bool Contains(uint ip) { return (ip & Mask) == (Ip & Mask); }
        public override string ToString() { return Name + "  (" + Net.ToText(Ip) + "/" + Net.Bits(Mask) + ")"; }
        /// <summary>Чем эта сеть отличается от другой с такими же адресами.</summary>
        public string Id = "", Wifi = "";        // номер карты и имя сети Wi-Fi: дома и в гостях адреса бывают одинаковые
        public string NetKey { get { return First + "|" + Last + "|" + Gateway + "|" + Wifi; } }
        public string Sign { get { return Index + "|" + Wifi + "|" + ToString() + "|" + Net.ToText(Gateway) + "|" + Net.ToText(Dhcp); } }
    }

    public static class Net
    {
        public static uint ToUint(IPAddress a)
        {
            byte[] b = a.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }
        public static IPAddress ToAddress(uint v)
        {
            return new IPAddress(new byte[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });
        }
        public static string ToText(uint v) { return ToAddress(v).ToString(); }
        public static int Bits(uint mask) { int n = 0; while (mask != 0) { n += (int)(mask & 1); mask >>= 1; } return n; }

        /// <summary>Строго четыре числа: IPAddress.Parse принимает "10" и "1.2", здесь это ошибка ввода.</summary>
        public static bool TryParse(string s, out uint v)
        {
            v = 0;
            string[] p = (s ?? "").Trim().Split('.');
            if (p.Length != 4) return false;
            foreach (string x in p)
            {
                byte b;
                if (!byte.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out b)) return false;
                v = (v << 8) | b;
            }
            return true;
        }

        /// <summary>Сетевые карты с IPv4; первой идёт та, через которую есть выход (шлюз).</summary>
        static readonly Dictionary<string, KeyValuePair<int, string>> lastWifi = new Dictionary<string, KeyValuePair<int, string>>();
        internal static List<Adapter> Addresses(IEnumerable<NetworkInterface> interfaces)
        {
            var list = new List<Adapter>();
            foreach (NetworkInterface ni in interfaces)
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceProperties pr = ni.GetIPProperties();
                GatewayIPAddressInformation ga = pr.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                uint gw = ga == null ? 0 : ToUint(ga.Address); IPv4InterfaceProperties v4 = pr.GetIPv4Properties();
#if LINUX
                IPAddress giver = null;      // на Linux .NET этого не сообщает
#else
                IPAddress giver = v4 == null || !v4.IsDhcpEnabled ? null : pr.DhcpServerAddresses.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork && !x.Equals(IPAddress.Broadcast) && !x.Equals(IPAddress.Any));
#endif
                foreach (UnicastIPAddressInformation u in pr.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask == null) continue;
                    uint mask = ToUint(u.IPv4Mask);
                    if (mask == 0) continue;
                    list.Add(new Adapter { Id = ni.Id, Vpn = Routes.IsVpn(ni), Name = ni.Name, Index = v4 == null ? 0 : v4.Index, Dhcp = giver == null ? 0 : ToUint(giver), Ip = ToUint(u.Address), Mask = mask, Gateway = gw, HasGateway = gw != 0, Wired = (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet) && !OnAir(ni) });
                }
            }
            return list;
        }

        public static List<Adapter> Adapters()
        {
            var list = Addresses(NetworkInterface.GetAllNetworkInterfaces());
            foreach (Adapter a in list.Where(x => !x.Wired))
            {
                // Не ответили - считаем, что сеть прежняя: случайная заминка не должна выглядеть как переход в другую сеть
                KeyValuePair<int, string> was; int now = Environment.TickCount; lock (lastWifi) if (lastWifi.TryGetValue(a.Id, out was) && (uint)(now - was.Key) < 1500) { a.Wifi = was.Value; continue; }
                WifiLink w = null; try { w = Air.Linked(a.Id); } catch (Exception) { }
                lock (lastWifi) { if (w != null && w.Ssid != "") a.Wifi = w.Ssid; else if (lastWifi.TryGetValue(a.Id, out was)) a.Wifi = was.Value; lastWifi[a.Id] = new KeyValuePair<int, string>(now, a.Wifi); }
            }
            return list.OrderByDescending(a => a.HasGateway).ToList();
        }

        /// <summary>Карта Wi-Fi? На Linux .NET называет её обычной проводной, поэтому спрашиваем саму систему.</summary>
        public static bool OnAir(NetworkInterface ni)
        {
#if LINUX
            return Directory.Exists("/sys/class/net/" + ni.Name + "/wireless") || Directory.Exists("/sys/class/net/" + ni.Name + "/phy80211");
#else
            return ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
#endif
        }
        /// <summary>К каким Wi-Fi подключён компьютер. Изменилось - услышанное раньше и советы по нему уже не годятся, даже если работаем по кабелю.</summary>
        public static string AirSign(IEnumerable<Adapter> l) { return string.Join("\n", l.Where(a => !a.Wired).Select(a => a.Id + " " + a.Wifi).OrderBy(x => x, StringComparer.Ordinal).ToArray()); }

        /// <summary>Сеть, которую человек выбрал в окне (Adapter.Sign).</summary>
        public static volatile string Chosen = "";
        /// <summary>Те же карты, но выбранная человеком первая: у двух карт бывают одинаковые адреса, и спрашивать надо через неё.</summary>
        public static List<Adapter> Mine() { string c = Chosen; return Adapters().OrderByDescending(a => a.Sign == c).ToList(); }

        public static byte[] ParseMac(string s)
        {
            string h = new string((s ?? "").Where(Uri.IsHexDigit).ToArray());
            if (h.Length != 12) return null;
            var b = new byte[6];
            for (int i = 0; i < 6; i++) b[i] = Convert.ToByte(h.Substring(i * 2, 2), 16);
            return b;
        }

        public static byte[] MagicPacket(byte[] mac)
        {
            var p = new byte[102];
            for (int i = 0; i < 6; i++) p[i] = 0xFF;
            for (int i = 1; i <= 16; i++) Buffer.BlockCopy(mac, 0, p, i * 6, 6);
            return p;
        }

        /// <summary>
        /// Пакет пробуждения уходит с каждой карты в её собственную сеть (привязка к локальному адресу),
        /// иначе при двух картах Windows может отправить его не туда. Возвращает, куда отправлено.
        /// </summary>
        public static List<string> Wake(byte[] mac)
        {
            byte[] packet = MagicPacket(mac);
            var sent = new List<string>();
            foreach (Adapter a in Adapters())
            {
                if (a.Vpn || a.Mask >= 0xFFFFFFFE) continue;
                try
                {
                    using (var u = new UdpClient(new IPEndPoint(ToAddress(a.Ip), 0)))
                    {
                        u.EnableBroadcast = true;
                        for (int i = 0; i < 3; i++)
                        {
                            u.Send(packet, packet.Length, new IPEndPoint(ToAddress(a.Broadcast), 9));
                            u.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 9));
                        }
                    }
                    sent.Add(ToText(a.Broadcast));
                }
                catch (SocketException) { /* карта без рассылки: пробуем остальные */ }
            }
            return sent;
        }
    }

    /// <summary>Производитель по началу MAC. База IEEE вшита в exe, свежую можно скачать кнопкой в меню.</summary>
    public static class Oui
    {
        // Реестры IEEE: обычные блоки (6 знаков), средние (7) и малые (9) - у небольших производителей; IAB - старые малые блоки (0050C2 и 40D855), новых IEEE в нём не выдаёт
        static readonly string[] Urls = { "https://standards-oui.ieee.org/oui/oui.csv", "https://standards-oui.ieee.org/oui28/mam.csv", "https://standards-oui.ieee.org/oui36/oui36.csv", "https://standards-oui.ieee.org/iab/iab.csv" };
        static readonly int[] Least = { 30000, 3000, 3000, 3000 };       // меньше записей - файл скачался не целиком

        class Base { public DateTime Date; public Dictionary<string, string> Map = new Dictionary<string, string>(); }
        static readonly object gate = new object();
        static volatile Base current;
        internal static bool Loaded { get { return current != null; } }

        static string FileName { get { return Path.Combine(Place.Dir, "oui.txt"); } }
        static Base Current { get { if (current == null) lock (gate) if (current == null) current = Load(); return current; } }
        public static DateTime Date { get { return Current.Date; } }
        public static int Count { get { return Current.Map.Count; } }
        public static bool IsOld { get { return (DateTime.Today - Date).TotalDays > 90; } }

        // Установщик проверяет ресурс без обращения к профилю.
        static Base Embedded()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("oui.gz"))
            using (var z = new GZipStream(s, CompressionMode.Decompress))
            using (var r = new StreamReader(z, Encoding.UTF8)) return Read(r);
        }
        internal static int EmbeddedCount { get { return Embedded().Map.Count; } }
        // Скачанная база из профиля берётся, только если она цела и новее вшитой.
        static Base Load()
        {
            Base own = Embedded();
            try
            {
                if (File.Exists(FileName))
                    using (var r = new StreamReader(FileName, Encoding.UTF8))
                    {
                        Base b = Read(r);
                        if (b.Date > own.Date && b.Map.Count >= own.Map.Count * 9 / 10) return b;
                    }
            }
            catch (Exception) { }
            return own;
        }

        static Base Read(TextReader r)
        {
            var b = new Base();
            DateTime d;
            string l = r.ReadLine() ?? "";
            if (l.StartsWith("#") && DateTime.TryParseExact(l.Substring(1), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && d <= DateTime.Today.AddDays(1)) b.Date = d;
            while ((l = r.ReadLine()) != null) { int t = l.IndexOf('\t'); if (t >= 6 && t < l.Length - 1) b.Map[l.Substring(0, t)] = l.Substring(t + 1); }
            return b;
        }

        /// <summary>Скачивает базу с сайта IEEE. Прежняя остаётся, пока новая не проверена целиком. Вызывать не из потока окна.</summary>
        public static void Update(Action<string> step)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var b = new Base { Date = DateTime.Today };
            for (int i = 0; i < Urls.Length; i++)
            {
                step("Скачиваю базу производителей с сайта IEEE: файл " + (i + 1) + " из " + Urls.Length);
                var q = (HttpWebRequest)WebRequest.Create(Urls[i]); q.Proxy = WebRequest.GetSystemWebProxy();
                q.Timeout = q.ReadWriteTimeout = 60000; q.UserAgent = "NetScanner-OUI-Update/1.0"; q.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                int n = 0;
                try
                {
                using (WebResponse a = q.GetResponse())
                using (var r = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
                {
                    List<string> f = Csv(r);
                    if (f == null || f.Count < 3 || f[1] != "Assignment") throw new InvalidDataException("сайт прислал не базу, а что-то другое");
                    while ((f = Csv(r)) != null)
                    {
                        if (f.Count < 3) continue;
                        string p = f[1].Trim().ToUpperInvariant(), v = string.Join(" ", f[2].Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
                        if ((p.Length != 6 && p.Length != 7 && p.Length != 9) || !p.All(Uri.IsHexDigit) || v == "") continue;
                        b.Map[p] = v; n++;
                    }
                }
                if (n < Least[i]) throw new InvalidDataException("файл скачался не целиком");
                }
                // закрытый реестр могут убрать с сайта: остальное обновляем, а его записи оставляем прежние
                catch (Exception ex) { if (i != 3 || !(ex is WebException || ex is IOException || ex is InvalidDataException)) throw; }
                if (i == 3) foreach (var x in Current.Map) if (x.Key.Length == 9 && (x.Key.StartsWith("0050C2") || x.Key.StartsWith("40D855")) && !b.Map.ContainsKey(x.Key)) b.Map[x.Key] = x.Value;
            }
            if (b.Map.Count < Count * 9 / 10) throw new InvalidDataException("новая база меньше прежней");
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            string tmp = FileName + ".tmp";
            using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
            {
                w.WriteLine("#" + b.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                foreach (KeyValuePair<string, string> x in b.Map.OrderBy(x => x.Key, StringComparer.Ordinal)) w.WriteLine(x.Key + "\t" + x.Value);
            }
            Place.Swap(tmp, FileName);
            current = b;
        }

        // Одна запись CSV; в кавычках бывают запятые и переводы строк. null - конец файла
        static List<string> Csv(TextReader r)
        {
            if (r.Peek() < 0) return null;
            var f = new List<string>();
            var s = new StringBuilder();
            bool q = false;
            int c;
            while ((c = r.Read()) >= 0)
            {
                if (q) { if (c != '"') s.Append((char)c); else if (r.Peek() == '"') { r.Read(); s.Append('"'); } else q = false; }
                else if (c == '"') q = true;
                else if (c == ',') { f.Add(s.ToString()); s.Clear(); }
                else if (c == '\n') break;
                else if (c != '\r') s.Append((char)c);
            }
            f.Add(s.ToString());
            return f;
        }

        /// <summary>Блок, который IEEE раздаёт мелкими частями: по 6 знакам фирму не узнать.</summary>
        public static bool IsShared(string six) { string v; return Current.Map.TryGetValue(six.ToUpperInvariant(), out v) && v == "IEEE Registration Authority"; }

        /// <summary>Начало адреса, отведённое производителю: 30:FD:02. Остальное - номер самого устройства, в интернет его не отправляем.</summary>
        public static string Prefix(string mac)
        {
            string h = string.Concat(Net.ParseMac(mac).Select(x => x.ToString("X2")).ToArray());
            int n = Current.Map.ContainsKey(h.Substring(0, 9)) ? 9 : Current.Map.ContainsKey(h.Substring(0, 7)) ? 7 : 6;
            h = h.Substring(0, n);
            return string.Join(":", Enumerable.Range(0, (n + 1) / 2).Select(i => h.Substring(i * 2, Math.Min(2, n - i * 2))).ToArray());
        }

        public static string Find(string mac)
        {
            byte[] b = Net.ParseMac(mac);
            if (b == null) return "";
            string h = string.Concat(b.Select(x => x.ToString("X2")).ToArray()), v;
            Dictionary<string, string> m = Current.Map;
            if (m.TryGetValue(h.Substring(0, 9), out v) || m.TryGetValue(h.Substring(0, 7), out v) || m.TryGetValue(h.Substring(0, 6), out v))
                return v == "IEEE Registration Authority" ? "(небольшой производитель)" : v == "Private" ? "(производитель скрыт)" : v;
            return (b[0] & 2) == 0 ? "" : Kind.IsVirtual(mac) ? "(виртуальный MAC)" : "(случайный MAC)";
        }
    }

    /// <summary>Подсказка человеку, что это может быть. Догадка по MAC, портам, производителю и имени, а не установленный факт.</summary>
    /// <summary>1.39 этап C: устройства, которые не назвали себя (план, раздел 3). Одно определение для Windows, Linux и тестов.</summary>
    public static class Quiet
    {
        /// <summary>Угадывание ничего не назвало: пусто, "похоже на ..." или "есть веб-страница ...".</summary>
        public static bool Unnamed(string g) { return g == "" || g.StartsWith("похоже") || g.StartsWith("есть "); }
        /// <summary>В сети, человек не отвечал, точной модели нет (и прежней тоже), вывод - только догадка.</summary>
        public static bool Is(Device d) { return d.Online && !d.Remote && !d.Answered && d.SaysModel == "" && (Unnamed(Kind.What(d)) || Phone(d)); }      // за роутером подробный повтор невозможен (Джон 226 Р6)      // телефон без модели тоже: спящий iPhone - пример Тима 22.12
        public static List<Device> Of(IEnumerable<Device> all) { return all.Where(Is).OrderBy(d => d.Ip).ToList(); }
        /// <summary>Подпись набора: то же окно для тех же устройств второй раз не показываем.</summary>
        public static string Sign(IEnumerable<Device> l) { return string.Join(",", l.Select(d => d.Mac != "" ? d.Mac : d.IpText).OrderBy(x => x, StringComparer.Ordinal)); }
        /// <summary>Мобильное - по выводу (смартфон, iPhone, iPad, "телефон или планшет"); случайный MAC и признак Apple - только если вывода нет (Джон 226 Р4).</summary>
        internal static bool Phone(Device d) { string g = Kind.What(d); return g.StartsWith("смартфон") || g.Contains("телефон или планшет") || g.StartsWith("iPhone") || g.StartsWith("iPad") || Unnamed(g) && (Kind.IsRandom(d.Mac) || d.AppleHint); }
        /// <summary>Текст окна после скана: что сделать по виду устройства. Строка про телефон одобрена Тимом 22.12; остальные - черновик до его "да".</summary>
        public static string Text(List<Device> l)
        {
            var t = new List<string> { Lang.F("{0} {0|устройство не назвало|устройства не назвали|устройств не назвали} себя: возможно, в режиме сна.", l.Count), "" };
            if (l.Any(Phone)) t.Add(Lang.T("Телефон, планшет: разблокируйте и не давайте экрану погаснуть, пока идёт проверка."));
            int rest = l.Count(d => !Phone(d)); if (rest > 0) t.Add(rest < l.Count ? Lang.T("Остальные устройства: включите и выведите из сна или режима ожидания.") : rest == 1 ? Lang.T("Включите это устройство и выведите его из сна или режима ожидания.") : Lang.T("Включите эти устройства и выведите их из сна или режима ожидания."));      // Тим 24.12
            t.Add(""); t.Add(Lang.T("Затем нажмите \"Проверить ещё раз\": программа ещё раз подробно опросит эти устройства."));
            return string.Join("\n", t);
        }
        public static string Still(int n) { return n == 1 ? Lang.T("Это устройство не сообщает о себе. Подскажите, что это.") : Lang.F("{0} {0|устройство не сообщает|устройства не сообщают|устройств не сообщают} о себе. Подскажите, что это: щёлкните строку правой кнопкой.", n); }
    }

    public static class Kind
    {
        static List<Adapter> local = new List<Adapter>();
        public static void Refresh() { local = Net.Adapters(); }

        static readonly string[] Virtual = { "02-11-32", "00-15-5D", "52-54-00", "00-0C-29", "00-50-56", "00-05-69", "08-00-27", "02-42-", "00-16-3E", "BC-24-11" };
        public static bool IsVirtual(string mac) { return Virtual.Any(v => mac.StartsWith(v)); }
        /// <summary>1.39: в какой программе работает виртуальная машина - по началу MAC (если его не меняли вручную).</summary>
        public static string VmSystem(string mac)
        {
            string[][] t = { new[] { "08-00-27", "VirtualBox" }, new[] { "00-15-5D", "Hyper-V" }, new[] { "00-0C-29", "VMware" }, new[] { "00-50-56", "VMware" }, new[] { "00-05-69", "VMware" },
                new[] { "52-54-00", "QEMU/KVM" }, new[] { "BC-24-11", "Proxmox" }, new[] { "00-16-3E", "Xen" }, new[] { "02-42-", "Docker" }, new[] { "02-11-32", "Synology VMM" } };
            string[] f = t.FirstOrDefault(x => (mac ?? "").StartsWith(x[0], StringComparison.OrdinalIgnoreCase)); return f == null ? "" : f[1];
        }
        /// <summary>1.39: название машины у программы виртуализации этого ПК (Windows: VmHere), null - не наша или не узнали.</summary>
        public static Func<string, string> VmNameOf = m => null;
        /// <summary>MAC принадлежит микросхеме USB-адаптера (Realtek, ASIX), а не самому устройству: телевизор LG через адаптер виден как Realtek.</summary>
        public static bool IsAdapter(string mac) { string v = Oui.Find(mac ?? "").ToUpperInvariant(); return v.StartsWith("REALTEK") || v.StartsWith("ASIX "); }
        /// <summary>Производитель для показа: у виртуальной машины - программа, а не владелец блока MAC.</summary>
        public static string VendorOf(string mac) { string vm = IsVirtual(mac ?? "") ? VmSystem(mac) : ""; return vm != "" ? vm : Oui.Find(mac); }
        /// <summary>MAC придуман самим устройством: так прячутся от слежки телефоны, планшеты, иногда ноутбуки.</summary>
        public static bool IsRandom(string mac)
        {
            byte[] b = Net.ParseMac(mac);
            return b != null && (b[0] & 2) != 0 && !IsVirtual(mac);
        }

        static bool Has(string s, params string[] any) { return any.Any(x => s.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0); }

        // Кого узнаём только по производителю из базы MAC-адресов. Стоит после портов и имён: те точнее
        static readonly string[][] Brands =
        {
            // Платёжные терминалы (идея Тима 20.12): незнакомое устройство в офисе пугает, а это терминал для карт. По MAC это догадка, поэтому "похоже"
            new[] { "похоже на платёжный терминал", "verifone", "ingenico", "pax computer tech", "pax technology", "bbpos", "dspread", "fujian landi", "newland payment", "xinguodu", "spectra technologies", "clover network", "toast, inc", "hypercom", "castles tech", "miura systems" },
            new[] { "похоже на кассу или платёжный терминал", "shanghai sunmi", "urovo", "ncr corp", "diebold" },      // делают и другое: осторожнее
            new[] { "смартфон (Android)", "oppo", "oneplus", "vivo mobile", "honor device", "motorola mobility", "huawei device", "realme", "nothing tech", "fairphone", "htc corp", "tcl comm", "lenovo mobile", "hmd global" },
            new[] { "компьютер или принтер HP", "hewlett packard", "hp inc" },
            new[] { "принтер", "canon inc", "canon korea", "seiko epson", "brother ind", "kyocera", "lexmark", "ricoh", "konica", "xerox", "zebra tech", "oki electric" },
            new[] { "Raspberry Pi", "raspberry pi" },
            new[] { "компьютер", "intel corporate", "dell inc", "asustek", "micro-star", "giga-byte", "lcfc", "compal info", "quanta comp", "wistron", "asrock", "clevo", "pegatron", "elitegroup" },
            new[] { "термостат или отопление", "tado", "ecobee", "vaillant", "viessmann", "resideo", "honeywell" },
            new[] { "камера видеонаблюдения", "blink by", "wyze", "arlo tech" },
            new[] { "весы или медприбор", "withings" },
            new[] { "садовая техника", "husqvarna", "gardena" },
            new[] { "умный свет", "signify", "philips lighting", "yeelight", "wiz iot", "wiz connected", "nanoleaf", "ledvance", "osram", "ikea of", "lifi labs", "lifx" },
            new[] { "умное устройство", "espressif", "tuya" },
            new[] { "техника Xiaomi", "xiaomi" },
            new[] { "техника Panasonic", "panasonic" },
            new[] { "техника Philips", "philips" },
            new[] { "техника Mitsubishi Electric", "mitsubishi electric" },
            new[] { "устройство умного дома", "shelly", "allterco", "lumi united", "ring llc", "nest labs", "netatmo", "chengdu meross", "hangzhou broadlink", "somfy", "legrand", "robert bosch smart" },
            new[] { "IP-телефон", "yealink", "grandstream", "snom", "gigaset" },
            new[] { "шлюз телефонии (IP-телефон)", "mediatrix", "audiocodes", "patton elec" },
            new[] { "камера или умный дом (IMILAB, Xiaomi)", "shanghai imilab" },
            new[] { "часы или браслет", "garmin", "fitbit" },
            new[] { "роутер или точка Wi-Fi", "tp-link", "tenda", "keenetic", "avm ", "zte corp", "sercomm", "huawei tech", "mercusys", "linksys", "arcadyan" }
        };

        // Профильные регистрации IEEE. По этой же таблице ограничиваем опрос.
        // Не путать BSH с Bosch Security, Arcelik с BEKO Technologies, Haier с Haier Telecom.
        static readonly string[][] ApplianceBrands =
        {
            new[] { "робот-пылесос", "irobot corporation", "roborock technology", "narwal" },
            new[] { "пылесос", "dreame technology", "dreame innovation" },
            new[] { "пылесос или очиститель воздуха", "dyson limited" },
            new[] { "кондиционер", "gree electric appliances", "daikin", "gd midea air-conditioning", "fujitsu general", "carrier corp", "trane" },
            new[] { "климатическая техника", "gd midea heating" },
            new[] { "кухонная техника", "smeg s.p.a." },
            new[] { "бытовая техника", "bsh haus", "bsh electr", "miele & cie", "electrolux", "whirlpool corporation", "ge appliances", "sub-zero", "hisense home appliances", "arcelik a.s",
                "haier group", "haiertechnology", "haier technology", "haier intelligent home appliance", "midea group", "groupe seb", "sharkninja", "versuni" }
        };

        static string ApplianceVendor(string vendor)
        {
            if (vendor == "") return "";
            if (HasWord(vendor, "liebherr - elektronik")) return "похоже на бытовую технику";
            if (vendor.Equals("Haier", StringComparison.OrdinalIgnoreCase)) return "бытовая техника";
            foreach (string[] b in ApplianceBrands) if (b.Skip(1).Any(x => HasWord(vendor, x))) return b[0];
            return "";
        }

        // Общие для Bluetooth, DNS, mDNS и DHCP имена. Вид важнее марки и экосистемы.
        static readonly string[][] ApplianceNames =
        {
            new[] { "холодильник", "fridge", "refrigerator", "freezer", "холодильник" },
            new[] { "кухонная техника", "dishwasher", "dish washer", "dishwashing", "oven", "microwave", "cooktop", "hob", "hood",
                "coffee machine", "coffeemachine", "coffee system", "coffee maker", "coffeemaker", "philips coffee", "espressomachine", "espresso", "airfryer", "air fryer", "kettle",
                "thermomix", "monsieur cuisine", "delonghi", "de longhi", "nespresso", "jura", "tefal", "smeg", "gaggenau", "neff", "кофемашина", "духовка", "посудомойка" },
            new[] { "стиральная машина", "washer", "washing", "washingmachine", "washmachine", "washerdryer", "стиральная" },
            new[] { "сушильная машина", "dryer", "сушильная" },
            new[] { "робот-пылесос", "roomba", "irobot", "roborock", "deebot", "robot vacuum", "robotvacuum", "mijia vacuum", "mi robot", "rockrobo", "робот пылесос" },
            new[] { "пылесос", "vacuum", "vacuumcleaner", "пылесос" },
            new[] { "кондиционер", "daikin", "gree", "net ac", "airco", "aircon", "airconditioner", "air conditioner", "lg ac", "samsung ac", "panasonic ac", "midea ac", "mitsubishi ac", "mitsubishi electric ac", "melcloud", "кондиционер" },
            new[] { "климатическая техника", "air purifier", "airpurifier", "purifier", "humidifier", "dehumidifier", "heat pump", "очиститель воздуха" },
            new[] { "пылесос или очиститель воздуха", "dyson" },
            new[] { "бытовая техника", "home connect", "homeconnect", "bsh", "miele", "mieleathome", "electrolux", "zanussi", "whirlpool", "hotpoint", "indesit",
                "haier", "candy simply fi", "hoover", "midea", "beko", "arcelik", "arçelik", "versuni", "liebherr", "vorwerk", "sharkninja", "groupe seb", "ecovacs", "dreame" }
        };

        internal static string ApplianceName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            string n = name.Replace('-', ' ').Replace('_', ' ').Replace('\'', ' ');
            if (HasWhole(n, "camera") || HasWhole(n, "ipcam") || HasWhole(n, "tv") || HasWhole(n, "webos")) return "";
            if (HasWhole(n, "galaxy") || HasWhole(n, "redmi") || HasWhole(n, "poco") || HasWhole(n, "phone")) return "";
            if (Has(n, "hair dryer", "hairdryer", "dyson supersonic", "dyson airwrap")) return "бытовая техника";
            foreach (string[] b in ApplianceNames) if (b.Skip(1).Any(x => HasWhole(n, x))) return b[0];
            // Платформы управляют и светом, датчиками, телевизорами.
            if (HasWhole(n, "thinq") || HasWhole(n, "smartthinq") || HasWhole(n, "smartthings") || HasWhole(n, "mijia") || HasWhole(n, "tuya") || HasWord(n, "esp32")) return "умное устройство";
            return "";
        }

        internal static string ApplianceService(ICollection<string> services)
        {
            if (services.Contains("_dkapi")) return "кондиционер";
            if (services.Contains("_aicu-http")) return "робот-пылесос";
            if (services.Contains("_homeconnect") || services.Contains("_mieleathome")) return "бытовая техника";
            return "";
        }

        internal static bool Gentle(string mac, string name, ICollection<string> services)
        {
            string g = ApplianceName(name);
            return (g != "" && g != "умное устройство") || ApplianceService(services) != "" || ApplianceVendor(Oui.Find(mac ?? "")) != "";
        }

        static readonly string[][] HomeNames =
        {
            new[] { "камера видеонаблюдения", "ipcam", "camera" },
            new[] { "устройство умного дома", "shelly", "tasmota", "esp_", "esp-", "sonoff", "tuya", "wled", "switchbot" }
        };

        // Изготовители модулей Wi-Fi, которые ставят в бытовую технику, радио и розетки; марку самой вещи по ним не узнать
        static readonly string[] Modules = { "hui zhou gaoshengda", "china dragon", "shenzhen bilian", "sichuan ai-link", "fn-link", "hunan fn-link", "shanghai mxchip", "beken corp", "bouffalo", "hong kong bouffalo", "beijing winner micro", "telink", "zhongshan scinan" };

        // Бытовая техника всех видов: для неё подсказка объясняет, почему она в сети
        static bool IsHome(string g)
        {
            return g == "похоже на бытовую технику" || g == "кухонная машина" || g == "умный свет" || g == "садовая техника" || g == "весы или медприбор" || g == "термостат или отопление" || g.StartsWith("устройство умного")
                || HomeNames.Any(b => b[0] == g && !g.StartsWith("камера")) || ApplianceNames.Any(b => b[0] == g) || Has(g, "бытовая техника", "умное устройство");
        }

        // "Wi-Fi", "кабель" или "", если не ясно. Кабель отвечает быстро и ровно, Wi-Fi медленнее и с разбросом
        public static string Link(Device d)
        {
            if (d.Remote) return "";
            Adapter me = local.FirstOrDefault(a => a.Ip == d.Ip);
            if (me != null) return me.Wired ? "кабель" : "";
            string g = Guess(d);
            if (g == "роутер" || g == "виртуальная машина") return "";
            if (Has(g, "iPhone", "iPad", "смартфон (", "часы")) return "Wi-Fi";
            // Свич отвечает медленно, но он всегда на кабеле. У D-Link, Netgear и похожих марок много техники с Wi-Fi, там решает замер
            if (d.What == "Коммутатор (свитч)" || g == "коммутатор" || g == "сетевое оборудование" && Has(d.Vendor, "cisco", "juniper", "hewlett packard enterprise")) return "кабель";
            string m = Measured(d);
            if (m != "") return m;
            return IsRandom(d.Mac) || Has(d.Vendor, "espressif", "tuya") ? "Wi-Fi" : "";
        }

        // Только по замерам отклика
        static string Measured(Device d)
        {
            double[] t = d.Lag;
            if (t.Length >= 8)
            {
                // Смотрим на быстрые ответы: медленные бывают и по кабелю, когда занят сам ПК
                double fast = t[t.Length / 4];
                if (fast >= 2.2) return "Wi-Fi";
                // Телевизор на кабеле отвечает с разбросом, но самые быстрые ответы у него кабельные; у Wi-Fi и быстрые медленнее
                if (t[0] < 1.3 && fast < 1.7) return "кабель";
            }
            return "";
        }

        // Ответ человека важнее догадки, потом ответ о таком же устройстве. Просто похожее - только когда сами ничего не поняли
        public const string Provider = "роутер провайдера";
        public static int Era;      // растёт при каждой перестройке таблицы: уверенность пересчитывается
        /// <summary>Факт: устройство само сказало, место в сети однозначно или подтвердил человек</summary>
        public static bool IsFact(string level) { return level == "точно" || level.StartsWith("подтверждено") || level == "такая же модель уже подтверждена"; }
        // Марка и профиль прошивки сами по себе не определяют модель шлюза.
        public static bool IsProvider(Device d)
        {
            if (d.Answered && Base.IsRouter(d.What)) return d.What == "Роутер провайдера";
            return local.Any(a => a.HasGateway && a.Gateway == d.Ip) &&
                System.Text.RegularExpressions.Regex.IsMatch(d.SaysModel + " " + d.Model + " " + d.Web,
                    @"\b(?:Livebox [4567]|Speedport (?:Smart [234]|W 724V)|BTHub[56])\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }

        public static string Giver(Device d, string ip = "")
        {
            if (d == null) return local.Any(a => a.HasGateway && Net.ToText(a.Gateway) == ip) ? "Роутер" : "";
            if (d.CustomName != "") return d.CustomName;
            return Base.KindOf(d.Guess) == "" ? "" : Up(d.Firm);
        }

        /// <summary>Вид без способа подключения: то, что подтверждают "Да" или "Нет"</summary>
        public static string What(Device d) { string g = Guess(d), known = FromBase(d, g); return known != "" ? known : g; }

        public static string FromBase(Device d, string guess)
        {
            if (d.Answered)
            {
                string[] own = d.Model == "" && d.What != "Другое" ? SelfModel(d) : null; string code = AppleCode.IsMatch(d.Model) ? Library.Apple(d.Model) : "", mine = Base.Text(d.What, d.Brand, code != "" ? code : d.Model);
                if (own == null || d.Brand != "" && own[0] != "" && !string.Equals(d.Brand, own[0], StringComparison.OrdinalIgnoreCase)) return mine;
                return Base.Text(d.What, d.Brand != "" ? d.Brand : own[0], own[1]);      // человек назвал только вид, а модель устройство называет само
            }
            int sure; Known k = Base.Find(d, out sure);
            if (guess == "роутер" && (k == null || sure == 0)) { if (IsProvider(d)) return Provider; string r = Named(d, guess); return r.StartsWith(guess) ? r : guess; }
            return k == null || sure == 0 && guess != "" && !guess.StartsWith("есть ") ? Named(d, guess) : sure > 0 ? k.Text : "похоже на: " + k.Text;
        }

        // ---------- 1.42.1 (Тим 31.12.2026): модель видна прямо в столбце "Что это" ----------
        static readonly System.Text.RegularExpressions.Regex Loose = new System.Text.RegularExpressions.Regex(@"\bили\b|/|^похоже|^возможно"), AppleCode = new System.Text.RegularExpressions.Regex(@"^[A-Za-z]+\d+,\d+$");
        static readonly string[] Computers = { "Компьютер", "Ноутбук", "Мини-компьютер", "Сервер" }, Waves = { "Роутер", "Роутер провайдера", "Точка Wi-Fi" };

        internal static bool Loosely(string kind) { return Loose.IsMatch(kind.ToLowerInvariant()); }
        // Проигрыватели, медиасерверы и приёмники экрана: по UPnP отвечает программа, её название - не модель устройства, где бы она ни работала
        static readonly System.Text.RegularExpressions.Regex Software = new System.Text.RegularExpressions.Regex(@"\b(kodi|xbmc|plex\w*|jellyfin|emby|serviio|universal media server|ps3 media server|(mini|ready)dlna|readymedia|twonky\w*|foobar\w*|windows media|vlc|mediamonkey|j\.? ?river|asset upnp|minimserver|logitech media server|lyrion|squeezelite|roon|bubbleupnp|gerbera|mediatomb|tversity|rygel|gmedia-?render\w*|gmrender[\w-]*|upmpdcli|mezzmo|airserver|airreceiver|reflector|5kplayer|itunes|allshare|cyberlink|powerdvd)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant),
            Legal = new System.Text.RegularExpressions.Regex(@"[,\s]+(inc|ltd|llc|corp|co|gmbh|ag|sa|bv|corporation|company|limited)\.?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant),
            Word = new System.Text.RegularExpressions.Regex(@"^[A-Za-z][A-Za-z0-9&.+-]{1,14}( [A-Za-z0-9&.+-]{1,12})?$"), NoMaker = new System.Text.RegularExpressions.Regex(@"^(unknown|none|null|generic|default|manufacturer|vendor|oem|n.a|upnp\b.*|linux|microsoft|test)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        internal static bool IsSoftware(Device d) { return Software.IsMatch(d.SaysModel) || Software.IsMatch(d.Says); }
        /// <summary>Производитель, которого устройство назвало само: известная марка, иначе короткое название как есть ("Acme"), длинное название фирмы - "".</summary>
        static string Maker(string who)
        {
            string b = Base.BrandOf(who); if (b != "") return b;
            for (string w = who.Trim(); ; w = b) { b = Legal.Replace(w, ""); if (b == w) break; }
            return Word.IsMatch(b) && !NoMaker.IsMatch(b) ? b : "";
        }
        // Серии: первое слово такой модели - не производитель
        static readonly System.Text.RegularExpressions.Regex Line = new System.Text.RegularExpressions.Regex(@"^(\w+jet|envy|ecotank|pixma|bravia|viera|aquos|galaxy|\w+station|\w+pad|\w+book|chromecast|fire|nest|echo|surface|xbox|smart|media|network|wireless|digital|home|color|web|mini|pro|serie?s?)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        /// <summary>Производитель, которого назвало само устройство: "X100 (EU) (Acme)" - "Acme". По UPnP его не дописываем, если он уже стоит в начале модели: "Acme X100".</summary>
        internal static string Who(Device d)
        {
            string m = d.SaysModel, s = d.Says; if (m == "") return "";
            if (s.StartsWith(m + " (", StringComparison.Ordinal) && s.EndsWith(")") && s.Length > m.Length + 3) return s.Substring(m.Length + 2, s.Length - m.Length - 3);
            int i = m.IndexOf(' '); return i > 1 && s == m && d.SaysFrom.StartsWith("upnp") && m.Take(i).All(x => char.IsLetter(x) || x == '-' || x == '&') && !Line.IsMatch(m) ? m.Substring(0, i) : "";
        }

        /// <summary>Марка и точная модель, которые устройство само назвало; null - не назвало, назвало разные, это программа или модель чужого принтера.</summary>
        internal static string[] SelfModel(Device d)
        {
            string m = d.SaysModel; if (m == "" || m.Length > 40 || Base.Argued(d) || !Evidence.Exact(m) || IsSoftware(d) || PrinterElse(d)) return null;
            string kind = d.Answered && d.What != "" ? d.What : Base.KindOf(Guess(d));      // человек назвал вид - ему и верим
            if (d.SaysFrom.StartsWith("upnp") && d.SaysFrom != "upnp-nas" && (d.Answered && Computers.Contains(kind) || kind == "NAS-хранилище" && !Upnp.NasModel.IsMatch(m))) return null;      // NAS называет себя кодом линейки
            if (AppleCode.IsMatch(m)) { m = Library.Apple(m); return m == "" ? null : new[] { "Apple", m }; }      // код "MacBookPro18,3" человеку ничего не говорит
            string who = Who(d), brand = who == "" ? Base.BrandOf(d.Vendor) : d.Says == m ? Base.BrandOf(who) : Maker(who);      // марку карты берём, только если устройство не назвало свою
            return Base.Check(m, brand, d).StartsWith("!") ? null : new[] { brand, m };      // "TV", "Samsung" - описание или марка, а не модель
        }
        /// <summary>На компьютере по UPnP может отвечать программа, которой нет в нашем списке: название показываем, но под вопросом и в общую базу не предлагаем.</summary>
        internal static bool Soft(Device d) { return !d.Answered && d.SaysFrom.StartsWith("upnp") && d.SaysFrom != "upnp-nas" && Computers.Contains(Base.KindOf(Guess(d))); }
        /// <summary>Устройство назвало другого производителя, чем марка его сетевой карты (LG с картой HP). Raspberry Pi - исключение: это сама плата.</summary>
        internal static bool OtherMaker(Device d)
        {
            string who = Who(d); if (who == "" || IsSoftware(d) || Has(d.Vendor, "raspberry", "electro-mechanics", "electro mechanics", "electromechanics", "innotek", "industrial devices")) return false;      // модуль Wi-Fi чужой фирмы - не расхождение; у Intel, Realtek, Foxconn, AzureWave и других марки в списке нет вовсе
            string card = Base.BrandOf(d.Vendor), own = Maker(who);
            return card != "" && own != "" && !string.Equals(card, own, StringComparison.OrdinalIgnoreCase);
        }
        /// <summary>Марки разошлись, а названная нам незнакома: на чужой карте так может назваться любая программа. Показываем под вопросом.</summary>
        internal static bool Strange(Device d) { return !d.Answered && OtherMaker(d) && NewMaker(d); }
        /// <summary>Производитель назван самим устройством, но в нашем списке марок его нет.</summary>
        internal static bool NewMaker(Device d) { string who = Who(d); return who != "" && Base.BrandOf(who) == ""; }

        /// <summary>Вид и модель одной строкой, без повторов: "телевизор" и "LG OLED55C1", "приставка Apple TV" и "Apple TV 4K".</summary>
        internal static string Join(string kind, string brand, string model)
        {
            if (model.StartsWith(brand + " ", StringComparison.OrdinalIgnoreCase) || brand != "" && !kind.StartsWith("техника ") && kind.IndexOf(brand, StringComparison.OrdinalIgnoreCase) >= 0) brand = "";
            string name = brand == "" ? model : brand + " " + model;
            if (kind == "" || kind.StartsWith("есть ") || kind.StartsWith("техника ")) return name;
            if (kind.Split(new[] { " или " }, StringSplitOptions.None).Any(x => x[0] < 128 && model.StartsWith(x, StringComparison.OrdinalIgnoreCase))) return model;      // "iPhone или iPad" и "iPhone 15 Pro"
            if (Loose.IsMatch(kind)) return kind + ": " + name;
            if (kind == "компьютер Mac") kind = "компьютер";
            string[] w = kind.Split(' ');
            for (int i = 0; i < w.Length; i++)
            {
                string tail = string.Join(" ", w.Skip(i).ToArray()); if (tail == "" || tail[0] > 127 || !(name + " ").StartsWith(tail + " ", StringComparison.OrdinalIgnoreCase) && !(model + " ").StartsWith(tail + " ", StringComparison.OrdinalIgnoreCase)) continue;
                kind = string.Join(" ", w.Take(i).ToArray()); break;
            }
            return kind == "" ? name : kind + " " + name;
        }

        /// <summary>Уточнение догадки: модель, которую назвало само устройство, иначе открытые базы, иначе модель общей базы под вопросом. "" - уточнить нечем.</summary>
        static string Named(Device d, string guess) { bool sure; return Named(d, guess, out sure); }
        static string Named(Device d, string guess, out bool sure)
        {
            sure = false; string better = Library.Better(d, guess); string[] self = guess == "этот компьютер" ? null : SelfModel(d);
            if (self == null) return better != "" ? better : Asked(d, guess);
            Hit h = Library.Find(d); bool open = better != "" && !h.Weak, kin = open && string.Equals(h.Brand, self[0], StringComparison.OrdinalIgnoreCase);
            if (open && h.Model != "" && (People.Same(h.Brand, h.Model) == People.Same(self[0], self[1]) || h.Row == null && (h.From.StartsWith("модель, которую") || kin && !h.Model.Any(char.IsDigit)))) return better;      // та же модель или её понятное название; с другой моделью важнее слово самого устройства
            string kind = open && h.Row == null && (kin || h.Model == "") ? h.Kind : guess, name = self[1];
            string card = Base.BrandOf(d.Vendor); if (kind == guess && card != "" && self[0] != "" && Who(d) != "" && !string.Equals(card, self[0], StringComparison.OrdinalIgnoreCase) && kind.IndexOf(card, StringComparison.OrdinalIgnoreCase) >= 0) { sure = true; kind = ""; }      // вид угадан по марке карты, а устройство назвало другую: две марки в строке не смешиваем
            if (Soft(d)) { sure = false; return (kind == "" ? Base.KindOf(guess).ToLowerInvariant() : guess) + ": " + Join("", self[0], name); }
            if (Strange(d)) { sure = false; string bare = Join("", self[0], name); return kind == "" || kind.StartsWith("есть ") || kind.StartsWith("техника ") ? bare : kind + ": " + bare; }
            string all = Join(kind, self[0], name); sure |= !Loose.IsMatch(kind) || all == name; return all;
        }

        /// <summary>Своя догадка о виде и модель из общей базы, которой уверенно устройство не узнать: "компьютер: Dell Vostro", всегда со знаком вопроса. "" - модели нет или вид другой.</summary>
        internal static string Asked(Device d, string guess)
        {
            string a = Base.KindOf(guess); bool loose = guess.IndexOf(" или ", StringComparison.Ordinal) >= 0; if (d.Answered || a == "" && !loose || guess == "этот компьютер") return "";
            Hit h = Library.Find(d); if (h == null || h.Row == null || h.Model == "") return "";
            string b = Base.Kinds.FirstOrDefault(x => string.Equals(x, h.Kind, StringComparison.OrdinalIgnoreCase)) ?? "";
            bool same = b != "" && (a == b || Computers.Contains(a) && Computers.Contains(b) || Waves.Contains(a) && Waves.Contains(b) || loose && guess.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0);
            return same ? guess + ": " + Base.Text("", h.Brand, h.Model) : "";
        }
        /// <summary>В столбце модель общей базы под вопросом.</summary>
        internal static bool IsAsked(Device d, string shown) { string a = d.Told || shown.IndexOf(": ", StringComparison.Ordinal) < 0 ? "" : Asked(d, Guess(d)); return a != "" && a == shown; }
        /// <summary>Что подтверждает "Да" в меню: для модели под вопросом - она сама, без вида.</summary>
        internal static string Agree(Device d, string shown) { int i = d.Told || shown.StartsWith("похоже на: ") ? -1 : shown.IndexOf(": ", StringComparison.Ordinal); if (i < 0) return Up(shown);
            Hit h = IsAsked(d, shown) ? Library.Find(d) : null; return h != null && !string.Equals(h.Kind, Base.KindOf(Guess(d)), StringComparison.OrdinalIgnoreCase) && Base.KindOf(Guess(d)) != "" ? Up(h.Text.StartsWith("возможно, ") ? h.Text.Substring(10) : h.Text) : shown.Substring(i + 2);      // база называет другой вид ("ноутбук", а в строке "компьютер"): человек должен видеть, что подтверждает
        }
        /// <summary>Модель в строке не доказана: из общей базы под вопросом, от неизвестной программы на компьютере или незнакомая марка на чужой карте.</summary>
        internal static bool Unproven(Device d, string shown) { int sure; if (d.Told) return false; Base.Find(d, out sure); if (sure > 0) return false;      // человек уже ответил о такой же модели: ответ переносится везде одинаково
            return IsAsked(d, shown) || (Soft(d) || Strange(d)) && d.SaysModel != "" && shown.EndsWith(d.SaysModel, StringComparison.OrdinalIgnoreCase); }
        /// <summary>Для снимка, описи, карты и списков без знака вопроса: сомнительную модель не пишем.</summary>
        internal static string Firm(Device d, bool link)
        {
            string g = Guess(d), shown = FromBase(d, g), l = link ? How(d, g) : ""; if (shown == "" || Unproven(d, shown)) shown = g;
            return shown == "" || l == "" ? shown : shown + ", " + l;
        }
        /// <summary>Что писать, когда вид неизвестен: в столбце, описи и сравнении снимков.</summary>
        public const string Unknown = "Неизвестное устройство";

        /// <summary>Для показа: с большой буквы. Марки вроде iPhone и iPad пишутся по-своему, их не трогаем.</summary>
        public static string Up(string s)
        {
            if (Lang.Code == "ru") s = Lang.Short(s);
            return string.IsNullOrEmpty(s) || s.Length > 1 && char.IsUpper(s[1]) ? s ?? "" : Lang.Big(s[0]) + s.Substring(1);
        }

        public static string Full(Device d)
        {
            string g = Guess(d), l = How(d, g), known = FromBase(d, g); if (known != "") g = known;
            return l == "" ? g : (g == "" ? Unknown : g) + ", " + l;
        }
        static string How(Device d, string g)
        {
            string l = g == "точка Wi-Fi" ? "" : Link(d);
            return l == "" && IsVirtual(d.Mac) && VmNameOf(d.Mac) != null ? "на этом ПК" : l;      // 1.39: ВМ, которую знает программа виртуализации этого ПК (не способ подключения, поэтому не в Link)
        }

        /// <summary>Знак вопроса сразу после догадки, до способа подключения: "iPhone?, Wi-Fi". s - уже переведённый текст ячейки</summary>
        public static string Mark(Device d)
        {
            string l = Guess(d) == "точка Wi-Fi" ? "" : Link(d);
            return Lang.T(Up(What(d))) + "?" + (l == "" ? "" : ", " + Lang.T(l));      // части переводятся отдельно: в иврите вокруг латиницы появляются знаки направления
        }

        // Музыкальная техника: как называет себя сама (имя в сети, марка и модель из её описания)
        static readonly string[][] MusicNames =
        {
            new[] { "интернет-радио", "airmusic", "dabman", "internet radio", "noxon", "frontier silicon" },
            new[] { "звуковой процессор", "minidsp", "minidsp-shd" },
            new[] { "сетевой аудиоплеер", "wiim", "linkplay", "arylic", "volumio", "moode", "bluesound", "auralic", "aurender", "eversolo", "zidoo", "fiio", "cambridge audio", "squeezebox", "squeezelite", "ropieee", "hifiberry" },
            new[] { "колонка или саундбар", "sonos", "sonoszp", "symfonisk", "soundtouch", "bose", "homepod", "jbl", "harman kardon", "bang & olufsen", "beosound", "beoplay", "libratone", "devialet", "audio pro", "kef", "klipsch", "raumfeld", "teufel", "dynaudio", "sonoro", "prime wireless", "svsound", "svs", "play-fi", "playfi", "soundbar" },
            new[] { "ресивер или усилитель", "denon", "marantz", "heos", "onkyo", "pioneer", "yamaha", "musiccast", "arcam", "rotel", "naim", "receiver" }
        };

        // То же по производителю из базы MAC-адресов
        static readonly string[][] MusicBrands =
        {
            new[] { "интернет-радио или колонка", "frontier silicon" },
            new[] { "звуковой процессор", "minidsp", "dsp4you", "trinnov" },
            new[] { "сетевой аудиоплеер", "linkplay", "lenbrook", "auralic", "aurender", "shenzhen zidoo", "guangzhou fiio", "linn products", "simaudio", "simple audio", "data conversion systems", "wattson audio", "taiko audio", "t+a elektro", "resolution audio", "audio partnership", "mighty audio" },
            new[] { "колонка или саундбар", "sonos inc", "sonos, inc", "bose corp", "harman consumer", "harman multimedia", "jbl gmbh", "bang & olufsen", "libratone", "devialet", "klipsch", "raumfeld", "dynaudio", "focal-jmlab", "elac americas", "sonoro audio", "kii audio", "audioengine", "streamunlimited", "bayan audio", "genelec" },
            new[] { "ресивер или усилитель", "yamaha corp", "d&m holdings", "sound united", "onkyo", "pioneer corp", "pioneercorp", "rotel", "cyrus audio", "meridian audio", "ps audio", "signal path", "stewart audio", "audiocontrol" },
            new[] { "музыкальная система для дома", "russound", "nuvo tech", "niles audio", "savant systems", "sonance", "juke audio" },
            new[] { "студийная или концертная аудиотехника", "focusrite", "universal audio", "m-audio", "crown audio", "ashly audio", "crest audio", "jbl professional", "harman music", "studer", "d&b audio", "adam audio", "transom post" }
        };

        public static string ByName(string name) { foreach (string[] b in MusicNames) if (b.Skip(1).Any(x => HasWhole(name, x))) return b[0]; return ""; }

        static bool IsMusic(string g) { return Has(g, "аудиоплеер", "музыкальную технику", "колонка", "колонку Sonos", "ресивер", "радио", "звуковой процессор", "музыкальная система", "аудиотехника"); }

        // Целое слово: "bose" не должно находиться в имени "boselli-pc"; цифры после слова допустимы
        static bool HasWhole(string s, string x)
        {
            for (int i = -1; (i = s.IndexOf(x, i + 1, StringComparison.OrdinalIgnoreCase)) >= 0; )
                if ((i == 0 || !char.IsLetterOrDigit(s[i - 1])) && (i + x.Length == s.Length || !char.IsLetter(s[i + x.Length]))) return true;
            return false;
        }

        // Признаки по убыванию надёжности: имя и модель, производитель, служебные порты
        static string Music(Device d, string say, string v)
        {
            foreach (string[] b in MusicNames) if (b.Skip(1).Any(x => HasWhole(say, x))) return b[0];
            foreach (string[] b in MusicBrands) if (b.Skip(1).Any(x => HasWord(v, x))) return b[0];
            List<int> t = d.TvPorts;
            if (d.Ports.Contains(22)) return "";
            if (t.Contains(59152) || HasWord(v, "linksprite") && (t.Contains(8009) || t.Contains(7000))) return "похоже на сетевой аудиоплеер";   // модули Linkplay: WiiM и многие другие
            if (t.Contains(11000)) return "похоже на сетевой аудиоплеер";      // BluOS: Bluesound, NAD
            if (t.Contains(1400)) return "похоже на колонку Sonos";
            if (t.Contains(1255)) return "похоже на ресивер или колонку Denon, Marantz";   // HEOS
            return "";
        }
        // С начала слова: "ring llc" не должно находиться в "Engineering LLC"
        static bool HasWord(string s, string x)
        {
            for (int i = -1; (i = s.IndexOf(x, i + 1, StringComparison.OrdinalIgnoreCase)) >= 0; )
                if (i == 0 || !char.IsLetterOrDigit(s[i - 1])) return true;
            return false;
        }

        /// <summary>Производитель платёжных терминалов (по началу MAC): такие устройства проверяем бережно, без лишних портов (терминал не любит чужих подключений).</summary>
        public static bool IsPayment(string mac) { string v = Oui.Find(mac ?? ""); return v != "" && Brands.Where(b => b[0].Contains("платёжный терминал")).Any(b => b.Skip(1).Any(x => HasWord(v, x))); }
        // Заводское имя содержит весь MAC. Произвольные имена вроде "NAS" не доказывают вид.
        static bool PrinterName(string name)
        {
            if (name.Length < 15) return false;
            if (name.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 6);
            return name.Length == 15 && (name.StartsWith("XRX", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("BRN", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("BRW", StringComparison.OrdinalIgnoreCase)) && name.Skip(3).All(Uri.IsHexDigit);
        }

        static string Declared(Device d)
        {
            string model = d.SaysModel == "" ? d.Says : d.SaysModel;
            string description = d.SwitchDescription;
            if (description != "")
            {
                if (HasWhole(description, "switch") || HasWhole(description, "коммутатор")) return "коммутатор";
                if (Has(description, "access point")) return "точка Wi-Fi";
                if (Has(description, "ip phone")) return "IP-телефон";
                if (HasWhole(description, "printer")) return "принтер";
                if (HasWhole(description, "NAS")) return "NAS-хранилище";
            }
            if (model == "" && d.HostName == "" && d.Dhcp == "" && d.Services.Count == 0) return "";
            if (HasWhole(d.SaysModel, "NAS") || Has(model, "diskstation", "rackstation", "readynas", "truenas")
                || d.Services.Contains("_adisk") && Has(d.Says, "synology", "qnap")) return "NAS-хранилище";
            if (PrinterName(d.HostName) || PrinterName(Library.Part(d.Dhcp, "имя: "))
                || Has(model, "laserjet", "officejet", "workcentre", "versalink") || HasWhole(model, "printer")
                || Has(d.Dhcp, "jetdirect", "laserjet") || d.Services.Contains("_ipp") || d.Services.Contains("_ipps")
                || d.Services.Contains("_printer") || d.Services.Contains("_pdl-datastream")) return "принтер";
            if (Has(model, "iphone")) return "iPhone";
            if (Has(model, "ipad")) return "iPad";
            if (Has(model, "ip camera", "network camera")) return "камера";
            return "";
        }

        // Проверяем источник именно показанного вывода. Чужой баннер или произвольная
        // служба рядом с догадкой по портам не делают эту догадку достоверной.
        internal static bool Reported(Device d, string guess, Hit hit)
        {
            string shown = FromBase(d, guess);
            if (shown != "" && shown != guess) { if (hit != null && hit.Identifies && hit.Text == shown) return true; bool self; return Named(d, guess, out self) == shown && self; }
            if (guess == "" || guess.StartsWith("похоже") || guess.StartsWith("есть ")) return false;
            if (guess == Declared(d)) return true;
            if (hit != null && hit.Identifies && hit.Kind == guess) return true;
            if (guess == "NAS-хранилище" && Has(d.Web, "diskstation", "rackstation", "readynas", "truenas")) return true;
            if (guess == "принтер" && Has(d.Web, "laserjet", "officejet", "deskjet", "ecotank")) return true;
            if (guess == "iPhone" || guess == "iPad") return HasWhole(d.HostName, guess);
            if (guess == "IP-телефон" && Has(d.Dhcp, "yealink", "snom", "polycom")) return true;
            if (guess == "приставка Xbox" && Has(d.Dhcp + " " + d.HostName, "xbox")) return true;
            if (guess == "приставка PlayStation" && Has(d.Dhcp + " " + d.HostName, "playstation", "ps5-", "ps4-")) return true;
            if (d.Says != "" && Guess(new Device { Says = d.Says }) == guess) return true;
            if (d.Services.Count > 0 && Guess(new Device { Services = d.Services }) == guess) return true;
            string name = Library.Part(d.Dhcp, "имя: ");
            return (name != "" && ApplianceName(name) == guess) || (d.HostName != "" && ApplianceName(d.HostName) == guess);
        }

        /// <summary>1.41: порты и службы печати есть, но это не принтер, а то, к чему он подключён: ПК с общим принтером, NAS, роутер, телевизор LG (у webOS открыт порт 515).
        /// Только по признакам, которых у принтера не бывает. Пусто - печатает само устройство или признаков мало.</summary>
        static string Sharer(Device d)
        {
            List<int> p = d.Ports, t = d.TvPorts; string v = d.Vendor, n = d.HostName;
            bool raw = p.Contains(9100) || p.Contains(515);
            if (!raw && !PrintsBy.Any(d.Services.Contains) && !FromPrinter(d)) return "";
            string web = ByWeb(d.Web);
            if (d.SwitchDescription != "" || web == "принтер" || PrinterName(n) || PrinterName(Library.Part(d.Dhcp, "имя: ")) || Has(d.Dhcp, "jetdirect", "laserjet")) return "";
            if (t.Contains(36669) || t.Contains(8001) && t.Contains(8002) || t.Contains(3000) && t.Contains(3001)) return p.Contains(22) ? "" : "телевизор";
            if (p.Contains(3389) || d.WsdPc || p.Contains(445) && (d.Odd.Contains(135) || p.Contains(135))) return "компьютер";
            if (PrintMakers.Any(x => HasWord(v, x)) || WebNames.First(b => b[0] == "принтер").Skip(1).Any(x => HasWhole(d.Web, x))) return "";      // карта изготовителя принтеров: страница и сертификат могут упоминать NAS или роутер (Джон 278)
            if (SynoRouter(d)) return "роутер";
            if (Has(v, "synology", "qnap", "terramaster", "asustor") && (p.Contains(445) || p.Contains(139) || p.Contains(5000) || p.Contains(5001)) || p.Contains(5000) && p.Contains(5001) && p.Contains(445) || web == "NAS-хранилище" && (p.Contains(139) || p.Contains(5000) || p.Contains(5001))) return "NAS-хранилище";
            if (web == "роутер или точка Wi-Fi" || web == "точка Wi-Fi") return web;
            if (Has(d.Says, "macbook", "imac", "macmini", "macpro", "mac1") || Has(v, "apple") && Has(n, "macbook", "imac", "mac-mini", "macmini", "mac-studio", "mac-pro")) return "компьютер Mac";
            // Linux с CUPS объявляет принтер, но сырых портов печати не открывает; у сетевых принтеров с SSH они открыты
            if (p.Contains(22) && !raw) return "похоже на компьютер";
            return "";
        }
        static readonly string[] PrintsBy = { "_ipp", "_ipps", "_printer", "_pdl-datastream", "_uscan" };
        static bool FromPrinter(Device d) { return d.SaysModel != "" && d.SaysFrom == "" && PrintsBy.Any(d.Services.Contains) /* список, записанный старой версией */ || System.Text.RegularExpressions.Regex.IsMatch(d.SaysFrom, "^(ipps?|escl|wsd)-"); }
        static readonly string[] PrintMakers = { "hp inc", "hewlett", "canon", "epson", "seiko", "brother", "kyocera", "lexmark", "xerox", "ricoh", "konica", "oki ", "zebra", "pantum", "sharp", "toshiba tec" };
        /// <summary>1.41: модель взята из службы печати, а устройство - не принтер: это модель чужого принтера, к устройству она не относится.</summary>
        public static bool PrinterElse(Device d) { return FromPrinter(d) && Sharer(d) != ""; }

        public static bool IsSelf(Device d) { return local.Any(a => a.Ip == d.Ip); }
        public static bool IsGateway(Device d) { return local.Any(a => a.HasGateway && a.Gateway == d.Ip); }
        public static string Guess(Device d)
        {
            if (local.Any(a => a.Ip == d.Ip)) return "этот компьютер";
            if (IsGateway(d)) return "роутер";
            string sharer = Sharer(d); if (sharer != "") return sharer;      // печать есть, но это не принтер (1.41)
            string declared = Declared(d);
            if (declared != "") return declared;
            string n = d.HostName, v = OtherMaker(d) ? "" : d.Vendor, say = n + " " + d.Says; List<int> p = d.Ports;      // марка карты чужая - вид по ней не определяем
            // Игровые приставки. Steam Deck: имя steamdeck у всех одинаковое, пока его не сменили; модуль Wi-Fi чужой, по MAC не узнать
            if (Has(n, "steamdeck", "steam-deck") || Has(v, "valve corporation")) return "Steam Deck";
            if (Has(v, "nintendo") || Has(n, "nintendo")) return "Nintendo Switch";
            if (Has(v, "sony interactive", "sony computer") || Has(n, "playstation", "ps5-", "ps4-")) return "приставка PlayStation";
            if (Has(n, "xbox")) return "приставка Xbox";
            if (Has(n, "iphone")) return "iPhone";
            if (Has(n, "ipad")) return "iPad";
            if (Has(d.Says, "appletv")) return "приставка Apple TV";
            if (Has(d.Says, "audioaccessory")) return "колонка HomePod";
            if (Has(d.Says, "macbook", "imac", "macmini", "macpro", "mac1")) return "компьютер Mac";
            if (p.Contains(62078) || d.AppleHint) return "iPhone или iPad";
            string tv = Tv(d, v, n);
            if (tv == "телевизор") return tv;
            if (IsVirtual(d.Mac)) return "виртуальная машина";
            if (SynoRouter(d)) return "роутер";      // роутер Synology (RT/MR/WRX, страница "Synology Router") - раньше марки NAS (Джон 225 Р1)
            if (Has(v, "synology", "qnap", "terramaster", "asustor") && (p.Contains(445) || p.Contains(139) || p.Contains(5000) || p.Contains(5001)) || p.Contains(5000) && p.Contains(5001) && p.Contains(445)) return "NAS-хранилище";
            bool nasMaker = Has(v, "synology", "qnap", "terramaster", "asustor");      // одна марка карты без портов NAS: у Synology бывают и роутеры (Джон 226 Р3) - вывод осторожный, ниже
            if (d.SaysModel != "" && (d.SaysFrom == "upnp-nas" || d.SaysFrom.StartsWith("upnp") && Upnp.NasModel.IsMatch(d.SaysModel) && !Upnp.IdLike(d.SaysModel)
                && System.Text.RegularExpressions.Regex.Split(d.Says, @"[\s()]+").Any(w => Upnp.NasBrand(w) != ""))) return "NAS-хранилище";      // принятая модель NAS (марка и код из UPnP) - раньше правил 445 и WSD (Джон 223 Р2, 224 Р2)
            if (p.Contains(9100) || p.Contains(515)) return "принтер";
            if (Has(n, "kvm-") || d.Mac.StartsWith("48-DA-35-6")) return "KVM-консоль";
            if (HasWhole(n, "volumio") || HasWhole(n, "moode") || HasWhole(n, "minidsp-shd")) return Music(d, say, v);      // у них бывает открыт и порт папок
            string web = ByWeb(d.Web);
            if (web == "NAS-хранилище" || web == "KVM-консоль" || web == "принтер") return web;
            if (nasMaker) return "похоже на NAS-хранилище";      // только марка карты: можно переспросить (этап C), окно ответа не подставляет NAS как факт
            if (p.Contains(3389) || p.Contains(445) || d.WsdPc) return "компьютер";      // WSD pub:Computer - после правил NAS, принтера и ТВ (координатор 23.12)
            string mus = Music(d, say, v);
            if (mus != "") return mus;
            if (Has(v, "ruckus", "ubiquiti", "aruba", "cambium")) return "точка Wi-Fi";
            if (Has(v, "tcl comm")) return "смартфон (Android)";
            if (tv != "") return tv;
            if (d.TvPorts.Contains(7000) && !p.Contains(22)) return "похоже на колонку или телевизор";       // AirPlay
            if (d.Services.Contains("_spotify-connect")) return "похоже на музыкальную технику";
            if (Has(v, "cisco", "netgear", "mikrotik", "routerboard", "zyxel", "d-link", "juniper", "hewlett packard enterprise")) return "сетевое оборудование";
            if (Has(v, "hikvision", "dahua", "axis comm", "reolink", "ezviz") || p.Contains(554)) return "камера";
            string dhcpName = Library.Part(d.Dhcp, "имя: ");
            string names = (say + " " + dhcpName).Trim();
            if (Has(n + " " + dhcpName, "android", "galaxy", "redmi", "pocophone", "xiaomi phone", "xiaomi-phone") || HasWhole(names, "poco")) return "смартфон (Android)";
            if (web != "" && web != "устройство умного дома") return web;
            string appliance = ApplianceName(names);
            if (appliance != "" && appliance != "умное устройство") return appliance;
            string service = ApplianceService(d.Services);
            if (service != "") return service;
            if (d.Services.Contains("_hap") || d.Services.Contains("_matter")) return "устройство умного дома";
            string odd = Case.ByOdd(d.Odd);
            if (appliance != "") return odd == "" ? appliance : odd;
            foreach (string[] b in HomeNames) if (b.Skip(1).Any(x => HasWord(n, x))) return b[0];
            if (web != "") return web;
#if LINUX
            string dh = "";      // запросы адреса на Linux пока не слушаем
#else
            string dh = KdgNetScanner.Dhcp.Guess(d.Dhcp);
#endif
            if (dh != "" && !dh.StartsWith("похоже")) return dh;
            foreach (string[] b in Brands)
                if (b.Skip(1).Any(x => HasWord(v, x)))
                    return odd != "" && (b[0].Contains("платёжный терминал") || b[0] == "умное устройство" || b[0].StartsWith("техника ")) ? odd : b[0];
            string home = ApplianceVendor(v);
            if (home != "") return home;
            if (Has(v, "apple")) return "техника Apple";
            if (Has(v, "microsoft")) return "Xbox или Surface";
            if (odd != "" && Has(v, "samsung", "lg electronics", "lg innotek")) return odd;
            if (Has(v, "samsung")) return "техника Samsung";
            if (Has(v, "lg electronics", "lg innotek")) return "техника LG";
            if (Has(v, "google")) return "техника Google";
            if (Has(v, "amazon")) return "Amazon (Fire TV, Echo)";
            if (odd != "") return odd;
            bool win = d.Ttl > 64 && d.Ttl <= 128;
            if (IsRandom(d.Mac)) return dh.EndsWith("Android") ? "смартфон (Android)" : win ? "компьютер с Windows" : "смартфон/планшет";      // телефоны отвечают с TTL 64
            if (Modules.Any(x => HasWord(v, x)) && !p.Contains(22)) return "умное устройство";
            if (dh != "") return dh;
            if (p.Contains(80) || p.Contains(443) || p.Contains(8080)) return "есть веб-страница";
            if (win) return "похоже на компьютер с Windows";
            return "";
        }

        /// <summary>Что говорит сам MAC-адрес. Можно ввести и только начало, от 6 знаков. full - адрес, дополненный нулями, или null.</summary>
        public static string AboutMac(string text, out string full)
        {
            full = null;
            string h = new string((text ?? "").Where(Uri.IsHexDigit).ToArray());
            if ((text ?? "").Any(c => !Uri.IsHexDigit(c) && " :-.".IndexOf(c) < 0) || h.Length < 6 || h.Length > 12) return "Введите MAC-адрес целиком или его начало, не меньше 6 знаков: 30-FD-02";
            byte[] b = Net.ParseMac(h.PadRight(12, '0'));
            string mac = BitConverter.ToString(b);
            if (IsVirtual(mac)) return "Виртуальный адрес: так подписываются виртуальные машины и контейнеры.";
            if ((b[0] & 1) != 0) return "Это групповой адрес, у отдельного устройства такого не бывает.";
            if (IsRandom(mac)) return "Случайный адрес: устройство придумало его само, производителя по нему не узнать.\nТак делают телефоны и планшеты, иногда ноутбуки.";
            if (h.Length < 9 && Oui.IsShared(h.Substring(0, 6))) return "Этот блок адресов поделён между многими небольшими фирмами.\nВведите адрес целиком или не меньше 9 знаков.";
            full = mac;
            string v = Oui.Find(mac);
            if (v == "") return "Производителя нет в базе от " + Dates.Day(Oui.Date) + ".\nОбновите базу (меню Справка) или поищите в интернете.";
            string g = Guess(new Device { Mac = mac });
            return "Производитель: " + v + (g == "" ? "\nПо одному производителю вид устройства не определить." : "\nВероятно, это " + g.Replace("похоже на бытовую технику", "бытовая техника") + ".");
        }

        /// <summary>Служебные порты телевизоров: LG webOS 3000 и 3001, Samsung 8001 и 8002, Hisense VIDAA 36669, Roku 8060, Android TV 6466, Chromecast 8009, Philips 1925. Музыкальная техника: HEOS 1255, Sonos 1400, AirPlay 7000, BluOS 11000, Linkplay 59152.</summary>
        public static readonly int[] TvPortList = { 1255, 1400, 7000, 11000, 59152, 1925, 3000, 3001, 6466, 8001, 8002, 8009, 8060, 36669 };

        // "телевизор" - признак прямой, "похоже на телевизор" - косвенный, "" - признаков нет
        static string Tv(Device d, string v, string n)
        {
            List<int> t = d.TvPorts;
            if (t.Contains(36669) || t.Contains(8001) && t.Contains(8002) || t.Contains(3001) && Has(v, "lg ") || t.Contains(1925) && Has(v, "tpv", "tp vision", "philips")
                || HasWhole(n, "tv") && Has(n, "lg", "samsung", "panasonic", "philips") || HasWhole(n, "webos") || Has(v, "hisense visual", "vizio", "tcl king") || Has(n + " " + d.Says, "bravia", "webostv", "smart-tv", "smarttv", "smart tv", "vidaa")) return "телевизор";
            if (t.Contains(8060) || Has(v, "roku")) return "телевизор или Roku";
            if (t.Contains(6466)) return "телевизор или ТВ-приставка";
            if (d.Ports.Contains(22)) return "";      // на сервере эти порты бывают заняты другим
            if (t.Contains(3000) && t.Contains(3001) || t.Contains(1925) || Has(n, "-tv", "tv-", "tv.")
                || Has(v, "samsung") && d.Ports.Contains(8080)
                || Has(v, "hisense electric", "tcl ", "skyworth", "vestel", "tpv", "tp vision", "konka", "changhong", "funai", "loewe", "grundig", "sharp corp", "sony visual", "sony home", "panasonic corporation avc"))
                return "похоже на телевизор";
            // 1.41 (Тим 27.12): слабые признаки телевизора и порт свича 100 Мбит - скорее телевизор. Одни 100 Мбит ничего не значат: так подключены и принтеры, камеры, приставки, колонки
            if (t.Contains(8009) && t.Contains(7000) && d.SpeedPort != null && d.SpeedPort.Speed == 100 && Music(d, n + " " + d.Says, v) == "") return "похоже на телевизор";
            if (t.Contains(8009)) return "похоже на телевизор или колонку";      // Chromecast встраивают и туда, и туда
            return "";
        }

        /// <summary>Как узнать владельца телефона: сам человек об этом не догадается.</summary>
        public static string Hint(Device d)
        {
            string g = Guess(d), l = Link(d);
            string how = l == "" ? "" : "Подключено, вероятно, " + (l == "кабель" ? "кабелем" : "по Wi-Fi") +
                (d.Lag.Length < 8 || !d.Online || local.Any(a => a.Ip == d.Ip) ? "." : ": обычный отклик " + Lang.Num(d.Lag[d.Lag.Length / 4], "0.0") + " мс.");
            string what = d.Told ? "Вы подтвердили: " + Base.Text(d.What, d.Brand, d.Model) + "." : What(d, g);
            string can = Can(d), sum = d.Told ? "" : new Case(d).Summary();
            if (can != "") what += (what == "" ? "" : "\n") + "Само сообщает, что умеет: " + can + ".";
            Hit lib = d.Told ? null : Library.Find(d); string year = Library.Since(d.Mac);
            if (lib != null) what += (what == "" ? "" : "\n") + (lib.Source == People.Source ? (lib.From == Near.From ? "Общая база KDG (названо на другом компьютере этой сети): " : "Общая база KDG (ответы людей из разных сетей): ") + lib.Text + "." : "Открытая база (" + lib.Source + "), " + lib.From + ": " + lib.Text + ".");
            if (year != "") what += (what == "" ? "" : "\n") + "Такие MAC-адреса выдаются с " + year + " года, значит, устройство не старше.";
            if (d.Says != "") what = "Само называет себя: " + (Library.Apple(d.Says.Split(' ')[0]) == "" ? d.Says : Library.Apple(d.Says.Split(' ')[0]) + ", код " + d.Says) + (what == "" ? "" : "\n" + what);
            if (sum != "") what += "\n" + sum;
            if (!d.Online && g != "" && (d.Says != "" || d.Web != "" || d.TvPorts.Count > 0)) what += "\nСейчас не отвечает: вывод по тому, что узнали раньше.";
            return what == "" || how == "" ? what + how : what + "\n" + how;
        }

        public static string Can(Device d) { return string.Join(", ", Abilities.Where(x => d.Services.Contains(x[0])).Select(x => x[1]).Distinct().ToArray()); }

        // Что написано на странице устройства, в его сертификате и приветствии SSH
        static readonly string[][] WebNames =
        {
            new[] { "KVM-консоль", "nanokvm", "pikvm", "jetkvm", "tinypilot" },
            new[] { "NAS-хранилище", "synology", "diskstation", "qnap", "truenas", "asustor", "terramaster" },
            new[] { "точка Wi-Fi", "ruckus", "unifi", "omada", "aruba" },
            new[] { "роутер или точка Wi-Fi", "openwrt", "keenetic", "fritz!box", "mikrotik", "routeros", "rosssh", "dd-wrt", "asuswrt", "echolife", "optixstar", "tp-link", "tenda" },
            new[] { "сетевое оборудование", "cisco", "netgear", "zyxel" },
            new[] { "принтер", "laserjet", "officejet", "deskjet", "hp http server", "epson", "ecotank", "canon", "kyocera", "lexmark", "brother" },
            new[] { "камера или видеорегистратор", "hikvision", "dahua", "reolink", "ip camera", "network camera", "ipcam", "app-webs", "netsurveillance", "nvr", "dvr" },
            new[] { "3D-принтер", "octoprint", "mainsail", "fluidd", "klipper" },
            new[] { "сервер умного дома", "home assistant", "domoticz", "openhab", "homebridge" },
            new[] { "устройство умного дома", "tasmota", "shelly", "wled", "esphome" },
            new[] { "домашний сервер", "proxmox", "esxi", "vmware", "plex", "jellyfin", "emby", "pi-hole", "adguard home", "portainer" },
            new[] { "интернет-радио", "iradio" },
            new[] { "компьютер с Windows", "openssh_for_windows", "microsoft-iis", "microsoft-httpapi" }
        };
        internal static readonly System.Text.RegularExpressions.Regex SynoRouterModel = new System.Text.RegularExpressions.Regex(@"^(RT\d{4}(ac|ax)|MR\d{4}ac|WRX\d{3})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static bool SynoRouter(Device d) { return SynoRouterModel.IsMatch(d.SaysModel ?? "") || HasWhole(d.Web ?? "", "synology router") || HasWhole(d.Web ?? "", "synology srm"); }
        static string ByWeb(string web) { foreach (string[] b in WebNames) if (b.Skip(1).Any(x => HasWhole(web, x))) return b[0]; return ""; }

        // Имя в Bluetooth точнее класса: телевизор объявляет себя там колонкой
        static readonly string[][] BlueNames =
        {
            new[] { "телевизор", "tv", "vidaa", "bravia", "webos" },
            new[] { "iPhone", "iphone" }, new[] { "iPad", "ipad" }, new[] { "компьютер Mac", "macbook", "imac" },
            new[] { "часы или браслет", "watch", "band", "amazfit", "garmin", "fitbit" },
            new[] { "наушники или гарнитура", "airpods", "buds", "earbuds", "headphones", "headset", "wh-", "wf-" },
        };
        public static string ByBlueName(string name) { if (HasWord(name, "PWG2BS") || HasWord(name, "SVS Pro Speaker")) return "колонки SVS Prime Wireless"; foreach (string[] b in BlueNames) if (b.Skip(1).Any(x => x.EndsWith("-") ? HasWord(name, x) : HasWhole(name, x))) return b[0]; return ByName(name); }

        static readonly string[][] Abilities =
        {
            new[] { "_airplay", "AirPlay" }, new[] { "_raop", "AirPlay" }, new[] { "_googlecast", "Chromecast" }, new[] { "_spotify-connect", "Spotify" }, new[] { "_sonos", "Sonos" },
            new[] { "_homeconnect", "Home Connect" }, new[] { "_mieleathome", "Miele@home" }, new[] { "_dkapi", "Daikin" }, new[] { "_aicu-http", "ROMY" },
            new[] { "_androidtvremote2", "пульт Android TV" }, new[] { "_ipp", "печать" }, new[] { "_ipps", "печать" }, new[] { "_printer", "печать" }, new[] { "_hap", "Apple HomeKit" }, new[] { "_matter", "умный дом Matter" },
            new[] { "_smb", "общие папки" }, new[] { "_ssh", "вход SSH" }
        };

        static string What(Device d, string g)
        {
            const string find = "\nКак проверить: вспомните, какую технику подключали к Wi-Fi, выключите её и просканируйте ещё раз. Строка станет \"не в сети\" - значит, это она. Затем F2, чтобы вписать имя.\nЕсли ничего подходящего нет, смените пароль Wi-Fi.";
            if (g == "") return d.CustomName != "" || d.Lag.Length == 0 && d.Ports.Count == 0 ? "" : "Что это, определить не удалось.\nЧаще всего так выглядят: умная розетка или лампа, бытовая техника, камера, телефон, ноутбук с закрытым файрволом." + find;
            if (g.StartsWith("есть ")) return "Что это, неясно: у устройства есть веб-страница, её можно открыть двойным щелчком.\nЧаще всего это роутер или точка Wi-Fi, камера, принтер, аудиоплеер или радио, умная техника.";
            if (g == "роутер" && IsGateway(d)) return "Через этот роутер компьютер выходит в интернет.\n" + (IsProvider(d) ? "Вероятно, его выдал провайдер: такие обычно выдают с договором. " : "Роутер бывает свой и от провайдера, по сети это не видно. ")
                + "Чтобы пометить точно: правый щелчок, \"Да, это оно...\", и выбрать \"Роутер\" (свой) или \"Роутер провайдера\".";
            string s = (g.StartsWith("похоже") ? "По косвенным признакам " : "Вероятно, это ") + g + ".";
            if (g == "техника Samsung" || g == "техника LG") s += "\nУ этой марки это может быть телевизор, телефон, холодильник, стиральная машина, саундбар или кондиционер.";
            if (g == "техника Apple") s += "\nУ этой марки это может быть Mac, iPhone, iPad, Apple TV или колонка HomePod.";
            if (g == "техника Google") s += "\nУ этой марки это может быть телефон Pixel, Chromecast, колонка Nest или датчик.";
            if (g == "похоже на телевизор или колонку") s += "\nУстройство принимает Chromecast. Это может быть телевизор, ТВ-приставка, колонка, саундбар или аудиоплеер.";
            if (g == "похоже на колонку или телевизор") s += "\nУстройство принимает AirPlay. Это может быть колонка, аудиоплеер, ресивер, Apple TV или телевизор.";
            if (IsMusic(g))
                s += "\nКолонки, аудиоплееры, ресиверы и радио подключаются к сети, чтобы играть музыку из интернета и с телефона. Само по себе это не признак взлома." +
                    (d.CustomName != "" ? "" : "\nКак проверить: выключите её из розетки и просканируйте ещё раз. Строка станет \"не в сети\" - значит, это она. Затем F2, чтобы вписать имя.");
            if (IsHome(g))
                s += "\nХолодильники, кондиционеры, стиральные и кухонные машины, пылесосы, розетки и лампы с Wi-Fi держат связь со своим приложением, поэтому и видны в сети. Само по себе это не признак взлома." +
                    (d.CustomName != "" ? "" : find);
            if (d.CustomName == "" && Has(g, "iPhone", "iPad", "смартфон"))
                s += "\nЧтобы узнать, чей: на телефоне откройте Настройки, Wi-Fi, свою сеть и сравните IP-адрес с " + d.IpText + ".\nЗатем F2 на этой строке, чтобы вписать имя.";
            return s;
        }
    }

    /// <summary>В каком виде человек видит и копирует MAC. Внутри программы и в её файлах он всегда через тире.</summary>
    public static class Macs
    {
        public static bool Colon;
        public static string Show(string mac) { return Colon ? mac.Replace('-', ':') : mac; }
        /// <summary>Все виды для меню копирования, первым - выбранный.</summary>
        public static string[] Forms(string mac) { string a = mac, b = mac.Replace('-', ':'); return new[] { Colon ? b : a, Colon ? a : b, mac.Replace("-", "") }; }
        /// <summary>Подходит ли MAC под набранное в фильтре: в любом виде, с любыми знаками между парами.</summary>
        public static bool Like(string mac, string find)
        {
            if (mac == "" || find == "") return false;
            if (mac.IndexOf(find.Replace(':', '-'), StringComparison.OrdinalIgnoreCase) >= 0) return true;
            byte[] b = find.All(c => Uri.IsHexDigit(c) || ":-. ".IndexOf(c) >= 0) ? Net.ParseMac(find) : null; return b != null && BitConverter.ToString(b) == mac;
        }
    }

    // Номера первых 15 полей совпадают с прежним settings.xml.
    internal static class ViewLayout
    {
        public const string OldHidden = "1,2,3,4,6,7,8,11,12,13";
        public const string FB1Hidden = "1,2,3,4,6,7,8,9,11";
        public const string CompactHidden = "1,2,4,6,7,8,9,11";
        public static readonly int[] Order = { 0, 3, 16, 1, 10, 13, 5, 12, 14, 2, 4, 6, 7, 8, 9, 11, 15 };
        public static readonly int[] FB1Order = { 0, 3, 14, 16, 1, 10, 12, 13, 5, 2, 4, 6, 7, 8, 9, 11, 15 };
        public static readonly int[] Previous = { 0, 3, 14, 16, 1, 10, 15, 12, 2, 4, 5, 13, 6, 7, 8, 9, 11 };
        public static readonly string[] Names = { "IP", "Моё название", "Имя в сети", "MAC", "Производитель", "Отклик", "Открытые порты", "Общие папки", "Комментарий", "Был в сети", "Что это", "Впервые замечено", "Место", "Скорость", "Подсеть", "Статус", "Название" };

        public static bool TryWidth(string value, int minimum, out int width)
        {
            return int.TryParse(value, out width) && width >= minimum && width <= 32767;
        }

        public static int[] CompactWidths(int room, bool subnet, bool place)
        {
            return Fit(CompactDefaults(subnet, place), room, new bool[Names.Length], 1);
        }

        public static int[] CompactDefaults(bool subnet, bool place)
        {
            int[] widths = new int[Names.Length];
            widths[0] = 160;
            widths[3] = 158;
            widths[13] = 124;
            widths[5] = 96;
            widths[15] = 174;
            if (subnet) widths[14] = 142;
            if (place) widths[12] = 96;
            widths[16] = 128;
            widths[10] = 160;
            return widths;
        }

        // Нулевые ширины скрыты. Ручные ширины сохраняются отдельно от добавки до края.
        public static int[] Fit(int[] sizes, int room, bool[] fixedWidth, double scale)
        {
            int[] result = (int[])sizes.Clone();
            int extra = room - result.Sum();
            int name = result[16] > 0 ? 16 : 1;
            if (extra > 0)
            {
                bool a = result[name] > 0 && !fixedWidth[name], b = result[10] > 0 && !fixedWidth[10];
                if (a && b)
                {
                    int left = name == 16 ? extra * 4 / 9 : extra * 2 / 5;
                    result[name] += left;
                    result[10] += extra - left;
                }
                else
                {
                    int fill = a ? name : b ? 10 : Order.LastOrDefault(i => result[i] > 0 && !fixedWidth[i]);
                    if (result[fill] > 0 && !fixedWidth[fill]) result[fill] += extra;
                }
            }
            else if (extra < 0)
            {
                // В компактном виде "Название" и "Что это" делят ширину в отношении 4 к 5.
                // С появлением места или подсети сначала убираем запас у остальных столбцов.
                bool compact = result[16] > 0;
                int[] minimum = compact
                    ? new[] { 146, 55, 45, 0, 50, 58, 45, 45, 45, 52, 130, 50, 84, 0, 70, 88, 104 }
                    : new[] { 152, 55, 45, 0, 50, 58, 45, 45, 45, 52, 65, 50, 45, 0, 50, 78, 55 };
                Shrink(result, room, fixedWidth, scale, minimum);
                if (compact && result.Sum() > room)
                    Shrink(result, room, fixedWidth, scale,
                        new[] { 108, 40, 35, 0, 38, 42, 35, 35, 35, 40, 80, 38, 68, 84, 46, 54, 64 });
                if (result.Sum() > room)
                {
                    var small = Enumerable.Repeat(16, result.Length).ToArray();
                    small[0] = 96;
                    small[3] = 0;
                    small[13] = 60;
                    if (compact) small[12] = 60;
                    Shrink(result, room, fixedWidth, scale, small);
                }
                // При нескольких ручных ширинах даже MAC может не поместиться целиком.
                if (compact && result.Sum() > room)
                    Shrink(result, room, fixedWidth, scale, Enumerable.Repeat(16, result.Length).ToArray());
            }
            return result;
        }

        static void Shrink(int[] sizes, int room, bool[] fixedWidth, double scale, int[] minimum)
        {
            var spare = new int[sizes.Length];
            for (int i = 0; i < sizes.Length; i++)
            {
                // Ноль в таблице минимумов сохраняет полную ширину на этом проходе.
                if (fixedWidth[i] || minimum[i] == 0) continue;
                spare[i] = Math.Max(0, sizes[i] - (int)Math.Ceiling(minimum[i] * scale));
            }
            int total = spare.Sum(), need = Math.Min(sizes.Sum() - room, total);
            for (int i = 0; need > 0; i++)
            {
                int take = (int)((long)need * spare[i] / total);
                sizes[i] -= take;
                need -= take;
                total -= spare[i];
            }
        }

        public static string Seen(Device d)
        {
            if (d.Online) return Lang.T("Сейчас");
            int days = (DateTime.Today - d.LastSeen.Date).Days;
            if (days == 0 || days == 1) return Lang.T(days == 0 ? "Сегодня" : "Вчера") + " " + d.LastSeen.ToShortTimeString();
            return d.SeenText;
        }

        public static string Validate(string start, string end, out uint x, out uint y)
        {
            y = 0;
            if (!Net.TryParse(start.Trim(), out x)) return "Начало диапазона: нужен адрес вида 192.168.1.0";
            if (!Net.TryParse(end.Trim(), out y)) return "Конец диапазона: нужен адрес вида 192.168.1.255";
            if (y < x) return "Конец диапазона меньше начала";
            return y - x > 4095 ? "Слишком большой диапазон: не больше 4096 адресов за раз" : "";
        }

        public static string[] Range(Adapter a)
        {
            if (a == null) return new[] { "", "" };
            uint f = a.From, l = a.To;
            if (l - f > 1023) { f = a.Ip & 0xFFFFFF00; l = f + 255; }
            return new[] { Net.ToText(f), Net.ToText(l) };
        }
    }

    // Размеры в логических пикселях. В first и second входят только постоянные элементы.
    internal sealed class ToolbarFit
    {
        public bool Folders, AutoTop, AutoBelow, Subnets, Compare, Map, Wrap, Narrow;
        public double Network, Filter;
        public ToolbarFit(bool compact, double room, double first, double second, double folders, double auto,
                          double subnets, double compare, double map, double pair)
        {
            Subnets = Folders = AutoTop = !compact;
            Compare = Map = true;
            Func<double> net = () => room - first - (AutoTop ? auto : 0) + (Wrap ? pair : 0);
            Func<double> filter = () => room - second - (Subnets ? subnets : 0) - (Folders ? folders : 0)
                - (AutoBelow ? auto : 0) - (Compare ? compare : 0) - (Map ? map : 0);
            Narrow = (!compact && room < 970) || net() < 230 || filter() < 180;
            Func<bool> tight = () => net() < 130 || filter() < 76;
            if (!compact && (room < 970 || tight()))
            {
                Folders = false;
                if (room < 970 || tight()) { AutoTop = false; AutoBelow = true; }
                if (tight()) Subnets = false;
                if (tight()) AutoBelow = false;
            }
            if (tight()) Compare = false;
            if (tight()) Map = false;
            Wrap = net() < 130;
            Network = Math.Max(90, Math.Min(230, net()));
            Filter = Math.Max(60, Math.Min(180, filter()));
        }
    }

    public class Settings
    {
        public string Ports = "22, 80, 443, 445, 515, 554, 3389, 5000, 5001, 8080, 9100, 62078";
        public int HostThreads = 64;
        public int VpnThreads = 4, VpnTimeout = 3000;
        public string Subnets = "";
        public int DetailThreads = 16;
        public bool Swift = true;      // с 1.37.2 потоков вдвое больше; прежние обычные 32 и 8 из старого файла меняем один раз
        public int PingTimeout = 2000;
        public int Tries = 2;
        public int PortTimeout = 2000;
        public bool ResolveNames = true;
        public bool OnlyOnline;
        public bool Bluetooth;
        public bool Listen = true;      // слушать, кто подключается (DHCP)
        /// <summary>Схема, пока человек не выбрал свою.</summary>
        public static bool UsualDark = true;
        public bool Dark = UsualDark;   // тёмная схема
        public string DarkColor = "#22272E";
        public bool WatchImportant, WatchReply = true, WatchPorts;
        public int WatchSeconds = 60, WatchMinutes = 3;
        public bool Watch;              // следить за сетью в фоне
        public bool Compact = true;
        public bool PreviousOrder, FB1Details;
        public bool LayoutFB2 = true;
        public bool AutoWidths = true;      // с этой версии ширина считается ручной, только если её тянул человек
        public int[] ViewOrder { get { return Compact ? ViewLayout.Order : PreviousOrder ? ViewLayout.Previous :
                FB1Details ? ViewLayout.FB1Order : ViewLayout.Order; } }
        public string CompactColumns = "";
        public string CompactHidden = ViewLayout.CompactHidden;
        public string ViewHidden
        {
            get { return Compact ? CompactHidden : Hidden; }
            set { if (Compact) CompactHidden = value; else Hidden = value; }
        }
        public string ViewColumns
        {
            get { return Compact ? CompactColumns : Columns; }
            set { if (Compact) CompactColumns = value; else Columns = value; }
        }
        public string Hidden = "11";    // скрытые столбцы
        public string SshUser = "admin";
        public string SavedShareUrl = "";
        public string ShareUrl = "";    // приёмник общей базы; пусто - наш (App.ShareTo)
        public string Vote = "";        // помогать общей базе: "yes адрес получателя", "no" или пусто - ещё не спрашивали
        public bool AskTold;            // от предложения спросить общую базу отказались крестиком или "Не сейчас": больше не предлагаем (с 1.42)
        public bool NearTold;           // помощнику рассказали об обмене названиями в одной сети (с 1.38)
        public int Shots = 20;          // сколько последних снимков хранить для каждой сети
        public string BaseDir = "";     // общая папка базы ответов для своих ПК
        public string LastFrom = "", LastTo = "";
        public string Window = "";      // x,y,w,h,развёрнуто
        public string Rows = "";      // сколько строк дало последнее сканирование каждой сети: "метка=число", новые впереди, не больше десяти
        /// <summary>Сколько строк ждать в этой сети; 0 - ещё не сканировали.</summary>
        public int RowsOf(string net) { int n; string was = Rows.Split(';').FirstOrDefault(x => x.StartsWith(Label(net) + "=")); return was != null && int.TryParse(was.Substring(was.IndexOf('=') + 1), out n) && n > 0 ? Math.Min(n, 1000) : 0; }
        public void KeepRows(string net, int n) { string l = Label(net) + "="; Rows = string.Join(";", new[] { l + n }.Concat(Rows.Split(';').Where(x => x != "" && !x.StartsWith(l))).Take(10).ToArray()); }
        static string Label(string net) { uint h = 2166136261; foreach (char c in net) h = unchecked((h ^ c) * 16777619); return h.ToString("x8"); }
        public string Columns = "";     // ширины
        public string TabColors = "";   // свои цвета ярлычков
        public bool PaceAfter = true;   // измерять скорость после каждого сканирования, а не только кнопкой (Тим 20.12.2026: сразу включено; прежнее имя было SpeedAfter и по умолчанию "нет")
        public bool MacColon;           // MAC показывать через двоеточие, а не через тире
        public bool Quiet;              // не показывать никакие подсказки
        public string Lang = "";        // язык программы; пусто - по языку Windows
        public int Glow;                // огоньки в верхней строке: 0 - по оформлению (в тёмном тусклее), 1 ярко, 2 тускло, 3 огоньков нет
        public bool FitRows = true;     // высота окна по числу устройств; потянули за край - снимается (Тим 20.12.2026)
        public bool Chime;              // звук, когда сканирование закончено
#if !LINUX
        public bool McpRead;
#endif
        public bool CrashAuto;          // отчёты о сбоях отправлять сами, без окна: человек согласился в окне сбоя или в меню Справка
        public bool AdminShares;        // запуск с правами администратора: про чтение папок больше не спрашивать
        public string UpdateSkip = "";
        public string OfferSkip = "";      // отпечатки моделей, которыми человек решил не делиться (Offer.cs)
        public string UpdateUrl = "";       // только для испытаний: свой адрес app.xml      // версия, о которой человек закрыл извещение
        public string Muted = "";       // отключённые по одной, через |
        public string Learned = "";     // о каких возможностях человеку уже рассказали
        public string Switches = "";    // запомненные свичи, слово доступа зашифровано (SwitchKey)

        static string PathName
        {
            get { return Path.Combine(Place.Dir, "settings.xml"); }
        }

        /// <summary>Сканирование идёт с теми настройками, с какими началось.</summary>
        public Settings Copy() { return (Settings)MemberwiseClone(); }
        public List<int> PortList() { List<int> l; return TryPorts(Ports, out l) ? l : new List<int>(); }

        public static bool TryPorts(string s, out List<int> ports)
        {
            ports = new List<int>();
            foreach (string x in (s ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int p;
                if (!int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out p) || p < 1 || p > 65535) return false;
                if (!ports.Contains(p)) ports.Add(p);
            }
            ports.Sort();
            return true;
        }

        // Чей это файл: папку программы можно передать другому человеку, но не вместе с согласиями прежнего хозяина
        internal static string Me
        {
            get
            {
                byte[] b = Encoding.UTF8.GetBytes("KDG Gold Scanner|" + Environment.MachineName + "|" + Environment.UserDomainName + "|" + Environment.UserName + "|" + Who);
                using (var h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b), 0, 8).Replace("-", "");
            }
        }
        // Имена компьютера и учётки бывают одинаковыми у разных людей, а этот номер у каждой установки свой
        static string Who
        {
            get
            {
#if LINUX
                foreach (string f in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" }) try { return File.ReadAllText(f).Trim(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return "";
#else
                using (var i = System.Security.Principal.WindowsIdentity.GetCurrent()) return i.User == null ? "" : i.User.Value;
#endif
            }
        }
        // Настройками могут пользоваться две копии программы сразу. Помним, какими их видели, и записываем только то, что поменяли сами
        Dictionary<string, string> seen;
        HashSet<string> bad = new HashSet<string>();      // значения, которые в файле не прочитались
        bool blind;      // настройки не прочитаны: здесь пока обычные, а не те, что выбрал человек
        static readonly string[] Auto = { "Window", "Columns", "CompactColumns", "LastFrom", "LastTo" };      // это программа записывает сама
        static FieldInfo[] Fields { get { return typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance); } }
        string Text(FieldInfo f) { return Store.Clean(Convert.ToString(f.GetValue(this), CultureInfo.InvariantCulture)); }
        Dictionary<string, string> All() { return Fields.ToDictionary(f => f.Name, f => Text(f)); }

        // Только отсутствие обоих файлов означает первый запуск. При потере настроек
        // сохраняем "off" и после обычной записи при выходе.
        static bool Missing(string path)
        {
            try { File.GetAttributes(path); return false; }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
        }
        static Settings Unreadable() { return new Settings { blind = true, ShareUrl = "off" }; }
        static Settings Fallback()
        {
            return From(Store.Spare(PathName, "settings")) ??
                (Missing(PathName) && Missing(PathName + ".bak") ? new Settings() : Unreadable());
        }
        public static Settings Load()
        {
            Settings s = null;
            try
            {
                s = From(Store.Parse(Store.Bytes(PathName), "settings"));
                if (s == null) s = Fallback();
                else if (s.bad.Count > 0)      // испорчены отдельные значения: берём их из запасного
                {
                    Settings old = null; try { old = From(Store.Spare(PathName, "settings")); } catch (IOException) { } catch (UnauthorizedAccessException) { }      // запасной занят: исправные настройки из основного остаются
                    if (old != null) foreach (FieldInfo f in Fields) if (s.bad.Contains(f.Name) && !old.bad.Contains(f.Name)) f.SetValue(s, f.GetValue(old));
                }
            }
            // Файл занят: работаем с обычными настройками, а при записи прочитаем его ещё раз и сохраним всё, чего здесь не меняли
            catch (IOException) { s = Unreadable(); }
            catch (UnauthorizedAccessException) { s = Unreadable(); }
            s.seen = s.All();
            Shot.Hold = s.blind; Shot.Keep = s.Shots; Macs.Colon = s.MacColon;
#if !LINUX
            TabColor.Text = s.TabColors;
#endif
            return s;
        }

        /// <summary>Сколько снимков велено хранить сейчас: предел могла изменить другая копия программы. Не узнали - не удаляем ничего; 0 - настроек ещё нет.</summary>
        public static int Kept()
        {
            try { Settings s = From(Store.Parse(Store.Bytes(PathName), "settings")); return s == null ? File.Exists(PathName) ? int.MaxValue : 0 : s.bad.Contains("Shots") ? int.MaxValue : s.Shots; }
            catch (IOException) { return int.MaxValue; } catch (UnauthorizedAccessException) { return int.MaxValue; }
        }

        internal void Participate(bool enabled)
        {
            if (enabled == BaseOn) return;
            if (enabled)
            {
                ShareUrl = Share.Allowed(SavedShareUrl) ? SavedShareUrl : "";
                SavedShareUrl = "";
            }
            else
            {
                SavedShareUrl = ShareUrl;
                ShareUrl = "off";
            }
            Refuse();
        }

        /// <summary>Перестал участвовать. Отказ человека сильнее согласия, которое тем временем записала другая копия программы.</summary>
        internal void Refuse() { Vote = "no"; Refused++; refused = true; }
        /// <summary>Сколько раз отказывались, во всех копиях программы. По нему видно отказ, после которого снова согласились.</summary>
        public int Refused;
        /// <summary>Перед вопросом об участии: прежние отказы уже не в счёт, важен только тот, что придёт, пока человек решает.</summary>
        /// <summary>"Не сейчас" в окне общей базы у прежнего участника: остаётся прежнее участие, даже если базу в это время подключили в другой копии. Полный отказ сильнее.</summary>
        internal void Stay(string to, int known) { Vote = "yes " + to; stay = true; asked = known; }
        /// <summary>Человек подключил базу. known - номер отказа, когда открылось окно: если с тех пор отказались в другой копии, отказ сильнее, даже когда настройки успели сохраниться посередине (Джон 312).</summary>
        internal void Agree(string to, int known) { Vote = "yes2 " + to; asked = known; }
        internal void Renew()
        {
            Settings s; try { s = From(Store.Parse(Store.Bytes(PathName), "settings")); } catch (IOException) { return; } catch (UnauthorizedAccessException) { return; }
            if (s == null || seen == null) return;
            Refused = s.Refused; Vote = s.Vote; seen["Refused"] = Refused.ToString(CultureInfo.InvariantCulture); seen["Vote"] = Vote;
        }
        internal static int Stamp(int known)
        {
            try { Settings s = From(Store.Parse(Store.Bytes(PathName), "settings")); return s == null ? known : s.Refused; }
            catch (IOException) { return known; } catch (UnauthorizedAccessException) { return known; }
        }
        /// <summary>Можно ли отправить ответ - по файлу, прямо перед отправкой. null - настройки сейчас не прочитать, это не отказ.</summary>
        internal static bool? Consent(string to, bool vote, int stamp)
        {
            try
            {
                Settings s = From(Store.Parse(Store.Bytes(PathName), "settings"));
                if (s == null) { if (!Missing(PathName) || !Missing(PathName + ".bak")) return null; s = new Settings(); }      // файл испорчен: согласия в запасном нет нарочно, но это не отказ
                return s.blind || s.bad.Contains("Refused") || s.bad.Contains("Vote") || s.bad.Contains("ShareUrl") ? (bool?)null : s.BaseOn && s.Goes(to) && s.Refused == stamp && (!vote || Yes(s.Vote, to));
            }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }
        bool refused, stay; int asked = -1;
        /// <summary>Отказ человека ещё не записан (файл был занят): сначала записать его, новое решение - потом (Джон 313).</summary>
        internal bool Owes { get { return refused; } }

        /// <summary>Общая база включена. Настройки не прочитаны - считаем, что нет: в них могло быть "off".</summary>
        public bool BaseOn { get { return !blind && (ShareUrl == "" || Share.Allowed(ShareUrl)); } }
        /// <summary>Общую базу не отключили (ShareUrl="off") - по файлу: занят или не читается, значит сейчас за базой не идём.</summary>
        public static bool MayFetch()
        {
            try { return (From(Store.Parse(Store.Bytes(PathName), "settings")) ?? Fallback()).BaseOn; }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>Согласие помогать общей базе - по файлу, а не по памяти: отозвать его могла другая копия программы. Не прочитали - считаем, что согласия нет.</summary>
        public static bool Helps(string to)
        {
            try { Settings s = From(Store.Parse(Store.Bytes(PathName), "settings")); return s != null && s.BaseOn && s.Goes(to) && Yes(s.Vote, to); }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>Получатель в настройках - именно этот: сменить его могла другая копия программы.</summary>
        bool Goes(string to) { Uri u; return Uri.TryCreate(ShareUrl != "" ? ShareUrl : App.ShareTo, UriKind.Absolute, out u) && u.AbsoluteUri == to; }
        /// <summary>Согласие отправлять "да" и "нет" этому получателю: общая база подключена ("yes2", с 1.42) или прежнее участие ("yes"). О вопросах серверу прежним участникам не говорили - на них оно не распространяется.</summary>
        internal static bool Yes(string vote, string to) { return vote == "yes " + to || vote == "yes2 " + to; }
        /// <summary>Общая база подключена: можно спрашивать сервер об устройствах. По файлу, прямо перед вопросом.</summary>
        public static bool Asks(string to)
        {
            try { Settings s = From(Store.Parse(Store.Bytes(PathName), "settings")); to = new Uri(to).AbsoluteUri; return s != null && s.BaseOn && s.Goes(to) && s.Vote == "yes2 " + to; }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        static Settings From(XDocument doc)
        {
            if (doc == null || doc.Root == null) return null;
            var s = new Settings(); XElement r = doc.Root; if (r.Attribute("For") == null && Fields.All(f => r.Attribute(f.Name) == null)) return null;      // ни одной настройки: это не наш файл или от него ничего не осталось
            foreach (FieldInfo f in Fields)
            {
                XAttribute a = r.Attribute(f.Name); if (a == null) { if (f.Name == "Shots") s.bad.Add(f.Name); continue; }      // предел снимков неизвестен: по обычному числу удалять нельзя
                try { f.SetValue(s, Convert.ChangeType(a.Value, f.FieldType, CultureInfo.InvariantCulture)); } catch (FormatException) { s.bad.Add(f.Name); } catch (OverflowException) { s.bad.Add(f.Name); }      // одно испорченное число не отменяет остальные настройки
            }
            if (r.Attribute("Compact") == null) s.Compact = false;
            // Пробная FB2 выставляла эти флаги сама даже при LayoutFB2=true. Пользователь выбирал только ширины и видимость.
            s.PreviousOrder = s.FB1Details = false;
            // Пробные сборки 1.38 записывали ширины компактного вида сами, как будто их задал человек: сбрасываем один раз.
            if (r.Attribute("AutoWidths") == null) s.CompactColumns = "";
            if (r.Attribute("LayoutFB2") == null)
            {
                bool configured = s.Columns != "" || s.Hidden != "11";
                // Прежний "Состояние" был узким значком, новый "Статус" - текст: старую ширину не переносим.
                string[] old = s.Columns.Split(',');
                if (configured && old.Length > 15) { int w; if (int.TryParse(old[15], out w) && w > 0 && w < 90) { old[15] = "0"; s.Columns = string.Join(",", old); } }
                var hidden = new HashSet<string>(s.CompactHidden.Split(','));
                if (hidden.SetEquals(ViewLayout.OldHidden.Split(',')) || r.Attribute("CompactHidden") == null && s.CompactColumns != "")
                {
                    s.CompactHidden = ViewLayout.CompactHidden;
                    s.CompactColumns = "";
                }
                else if (hidden.SetEquals(ViewLayout.FB1Hidden.Split(',')))
                {
                    s.CompactHidden = ViewLayout.CompactHidden;
                    // FB1 сохранял все ширины, даже у скрытого MAC. У него ещё не было ручной ширины.
                    string[] saved = s.CompactColumns.Split(',');
                    int mac;
                    if (saved.Length > 3 && int.TryParse(saved[3], out mac) && mac < 158)
                    {
                        saved[3] = "0";
                        s.CompactColumns = string.Join(",", saved);
                    }
                }
            }
            if (r.Attribute("Swift") == null && s.HostThreads == 32 && s.DetailThreads == 8) { s.HostThreads = 64; s.DetailThreads = 16; }
            s.WatchSeconds = Math.Max(10, Math.Min(3600, s.WatchSeconds));
            s.WatchMinutes = Math.Max(1, Math.Min(1440, s.WatchMinutes));
            if (!s.WatchReply && !s.WatchPorts) s.WatchReply = true;
            s.VpnThreads = Math.Max(1, Math.Min(8, s.VpnThreads));
            s.VpnTimeout = Math.Max(500, Math.Min(5000, s.VpnTimeout));
            s.HostThreads = Math.Max(1, Math.Min(64, s.HostThreads));
            s.DetailThreads = Math.Max(1, Math.Min(32, s.DetailThreads));
            s.Tries = Math.Max(1, Math.Min(5, s.Tries));
            s.PingTimeout = Math.Max(200, Math.Min(10000, s.PingTimeout));
            s.PortTimeout = Math.Max(200, Math.Min(10000, s.PortTimeout));
            if (s.bad.Contains("Shots")) s.Shots = 500;      // сколько хранить, неизвестно: берём самый большой предел, чтобы ничего не удалить
            s.Shots = Math.Max(2, Math.Min(500, s.Shots));
            string who = (string)r.Attribute("For") ?? "";
            if (who != Me)
            {
#if !LINUX
                s.McpRead = false;
#endif
                s.CrashAuto = s.AdminShares = s.AskTold = false; s.Vote = s.SavedShareUrl = s.OfferSkip = "";
                if (Place.Beside) { if (s.ShareUrl != "off") s.ShareUrl = ""; if (s.BaseDir.StartsWith("\\\\") || s.BaseDir.StartsWith("//")) s.BaseDir = ""; }      // к чужому серверу сами не обращаемся
            }
            return s;
        }

        public void Save()
        {
            Store.Change(PathName, "settings", doc =>
            {
                Settings his = From(doc); bool denied = !refused && his != null && !his.bad.Contains("Refused") && (asked >= 0 && his.Refused != asked || seen != null && his.Refused.ToString(CultureInfo.InvariantCulture) != seen["Refused"]); seen = seen ?? new Settings().All(); var now = new Dictionary<string, string>(); var r = new XElement("settings", new XAttribute("For", Me));
                foreach (FieldInfo f in Fields)
                {
                    string was = seen[f.Name], my = Text(f), other = his == null || his.bad.Contains(f.Name) ? was : his.Text(f), put = my;
                    if (denied && f.Name == "Vote") { my = put = other; Vote = his.Vote; }      // пока человек соглашался здесь, в другой копии отказались: отказ сильнее
                    else if (refused && f.Name == "Refused") { Refused = Math.Max(Refused, (his == null ? 0 : his.Refused) + 1); my = put = Text(f); }
                    else if (other != was)      // это поменяла другая копия программы
                    {
                        char by = f.Name == "Switches" ? ';' : f.Name == "Muted" ? '|' : f.Name == "Learned" || f.Name == "OfferSkip" ? ',' : '\0';
                        if (by != '\0') { my = put = Mix(was, my, other, by); f.SetValue(this, my); }
                        else if (my == was && (f.Name == "CrashAuto" || f.Name == "AdminShares" || f.Name == "Vote" && !refused && !stay || f.Name == "Refused" || f.Name == "Shots" || f.Name == "ShareUrl" || f.Name == "SavedShareUrl") || blind && Auto.Contains(f.Name)) { my = put = other; f.SetValue(this, f.GetValue(his)); }      // согласие отозвано, снимков хранить больше: действует сразу
                        else if (my == was && !((refused || stay) && f.Name == "Vote")) put = other;      // у себя оставляем как есть: окно уже нарисовано с прежним значением
                    }
                    now[f.Name] = my; r.SetAttributeValue(f.Name, put);
                }
                kept = now; return new XDocument(r);
            });
            seen = kept; refused = stay = blind = Shot.Hold = false; asked = -1; Shot.Keep = Shots;
        }
        Dictionary<string, string> kept;

        // Список через разделитель: из чужого убираем то, что удалили мы, и добавляем то, что добавили мы
        static string Mix(string was, string my, string other, char by)
        {
            Func<string, List<string>> cut = s => s.Split(new[] { by }, StringSplitOptions.RemoveEmptyEntries).ToList(); List<string> a = cut(was), b = cut(my), c = cut(other);
            IEnumerable<string> l = b.Except(a).Concat(c.Where(x => b.Contains(x) || !a.Contains(x))).Distinct();
            if (by == ';') l = l.GroupBy(x => x.Split('|')[0]).Select(g => g.First());      // один свич - одно слово доступа
            return string.Join(by.ToString(), l.ToArray());
        }
    }

    /// <summary>
    /// Где лежат настройки и список. Установленная программа хранит их в профиле (список - общий, см. Store), запущенная
    /// без установки - в папке рядом с собой, чтобы всё можно было унести на флешке. Если рядом писать нельзя
    /// (диск только для чтения, чужая папка, файл открыт прямо из архива) - в профиле.
    /// </summary>
    public static class Place
    {
        public static readonly string Own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KDG", "NetScanner");
        static string dir; static bool beside;
        public static string Dir { get { Find(); return dir; } }
        /// <summary>Данные лежат рядом с программой.</summary>
        public static bool Beside { get { Find(); return beside; } }

        static void Find()
        {
            lock (placeLock)
            {
                if (dir != null) return;
                string at = Path.GetDirectoryName(Setup.Me), near = Path.Combine(at, "KDG_Gold_Scanner_data");
                beside = !Setup.Here && !at.StartsWith(Path.GetTempPath().TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) && !Catalog(at) && CanWrite(Directory.Exists(near) ? near : at);
                if (Catalog(at)) Adopt(near, Own);
                dir = beside ? near : Own;
            }
        }
        static readonly object placeLock = new object();
        /// <summary>Поставить готовый файл на место прежнего. Прежний на миг может держать антивирус или резервное копирование: пробуем ещё,
        /// всего около 0,6 с. После неудачной подмены прежнего файла может уже не быть, поэтому наличие проверяем каждый раз.</summary>
        internal static void Swap(string ready, string path)
        {
            for (int wait = 20; ; wait *= 2)
                try { if (File.Exists(path)) File.Replace(ready, path, null); else File.Move(ready, path); return; }
                catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException) || wait > 320 || !File.Exists(ready)) throw; System.Threading.Thread.Sleep(wait); }
        }
        /// <summary>До 1.38 копия из Chocolatey или winget хранила данные рядом с собой. Переносим их в профиль один раз,
        /// пока каталог их не стёр: только если в профиле ещё нет своих настроек и списка, ничего не перезаписывая.</summary>
        internal static void Adopt(string near, string own)
        {
            try
            {
                if (!Directory.Exists(near) || Link(near)) return;
                string pending = Path.Combine(own, "adopt.pending"), done = Path.Combine(own, "adopt.done");
                if ((Directory.Exists(own) && Link(own)) || File.Exists(done)) return;
                // Даже одна уцелевшая копия профиля важнее списка и настроек из пакета.
                if (!File.Exists(pending))
                {
                    foreach (string name in new[] { "settings.xml", "devices.xml" })
                        foreach (string suffix in new[] { "", ".bak", ".save", ".bak.save" })
                            if (File.Exists(Path.Combine(own, name + suffix))) return;
                    Directory.CreateDirectory(own);
                    using (File.Open(pending, FileMode.CreateNew)) { }
                }
                // После прерывания допишем только недостающее. Завершённый перенос не возвращает удалённые снимки.
                if (AdoptFiles(near, own)) File.Move(pending, done);
            }
            catch (UnauthorizedAccessException) { } catch (IOException) { }
        }
        static bool Link(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        static bool AdoptFiles(string from, string to)
        {
            bool ok = true;
            foreach (string path in Directory.GetFileSystemEntries(from))
            {
                try
                {
                    string name = Path.GetFileName(path), dest = Path.Combine(to, name);
                    if (Link(path) || File.Exists(dest) || name.Equals("adopt.pending", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("adopt.done", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Directory.Exists(path))
                    {
                        Directory.CreateDirectory(dest);
                        if (!Link(dest)) ok &= AdoptFiles(path, dest);
                        continue;
                    }
                    // При обрыве копирования неполный файл не должен получить рабочее имя.
                    string temp = Path.Combine(to, Path.GetRandomFileName());
                    bool created = false;
                    try
                    {
                        using (var input = File.OpenRead(path))
                        using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            created = true;
                            input.CopyTo(output);
                            output.Flush(true);
                        }
                        File.Move(temp, dest);
                        created = false;
                    }
                    finally { if (created) File.Delete(temp); }
                }
                catch (UnauthorizedAccessException) { ok = false; }
                catch (IOException) { ok = false; }
            }
            return ok;
        }
        /// <summary>Папку поставил Chocolatey или winget: при обновлении он её заменяет, данные рядом пропали бы.</summary>
        public static bool Catalog(string at) { at = at.Replace('/', '\\') + "\\"; return at.IndexOf(@"\chocolatey\lib\", StringComparison.OrdinalIgnoreCase) >= 0 || at.IndexOf(@"\WinGet\Packages\", StringComparison.OrdinalIgnoreCase) >= 0; }
        static bool CanWrite(string folder)
        {
            try { using (new FileStream(Path.Combine(folder, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.Write, FileShare.None, 8, FileOptions.DeleteOnClose)) return true; }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
        }

        /// <summary>После установки: названия и настройки из папки рядом с программой переходят в установленную, если там ещё пусто.
        /// Делает это сама программа без прав администратора. false - настройки или снимки перенеслись не все.</summary>
        public static bool Carry()
        {
            if (!Beside) return true; string all = Path.Combine(Store.SharedDir, "devices.xml"), mine = Path.Combine(Own, "settings.xml");
            // Берём ту из двух версий, которая читается. Не записалось - скажем человеку: данные целы в папке рядом, их можно загрузить через меню Файл
            XDocument list = Store.Good(Path.Combine(dir, "devices.xml"), "devices"), set = Store.Good(Path.Combine(dir, "settings.xml"), "settings");
            Func<Action, bool> put = a => { try { a(); return true; } catch (UnauthorizedAccessException) { return false; } catch (IOException) { return false; } };      // одна неудача не мешает остальному
            bool ok = put(() => { if (set != null && !File.Exists(mine)) Store.Change(mine, "settings", x => x ?? set); });      // x - то, что уцелело в запасном файле: своё важнее перенесённого
            string scans = Path.Combine(Own, "Scans");
            foreach (string f in Shot.Files()) { string from = f, to = Path.Combine(scans, Path.GetFileName(f)); ok &= put(() => { Directory.CreateDirectory(scans); if (!File.Exists(to)) File.Copy(from, to); }); }
            if (list != null && File.Exists(all) && new FileInfo(all).Length == 0 && (!File.Exists(all + ".bak") || new FileInfo(all + ".bak").Length == 0)) Store.Change(all, "devices", x => x ?? list);      // пока проверяли, список могла записать другая учётка
            return ok;
        }
    }

    /// <summary>
    /// Список устройств и имён. Общий для всех учёток ПК: папку и файлы создаёт установщик, в самой папке пользователи
    /// ничего создать или удалить не могут, пишут только в готовые devices.xml и devices.xml.bak. Поэтому здесь запись
    /// на месте, без временных файлов. Нет общей папки - список в профиле пользователя.
    /// </summary>
    public static class Store
    {
        // Не ProgramData\KDG: там скрипты simplewall, которые запускает SYSTEM
        public static readonly string SharedDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KDG_NetScanner");
        static string file;
        public static string FileName
        {
            get
            {
                if (file != null) return file;
                if (Place.Beside) return file = Path.Combine(Place.Dir, "devices.xml");
                string shared = Path.Combine(SharedDir, "devices.xml");
                return file = Usable(shared) || Usable(shared + ".bak") ? shared      // одного из двух файлов может не быть: второй тогда единственный целый
                    : Path.Combine(Place.Dir, "devices.xml");
            }
        }

        /// <summary>Выбрать файл заново: доступ к общему списку мог измениться. Ответ - стал ли файл другим.</summary>
        internal static bool Again() { string was = FileName; file = null; return FileName != was; }

        static bool Usable(string f)
        {
            try
            {
                if (!File.Exists(f) || IsLink(SharedDir) || IsLink(f)) return false;
                using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) return true;
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException ex) { return Busy(ex); }      // файл как раз пишет другая копия программы: права есть, значит он наш
        }
        static bool Busy(IOException ex)
        {
#if LINUX
            return ex.GetType() == typeof(IOException);
#else
            int c = ex.HResult & 0xFFFF; return c == 32 || c == 33;      // открыт другой программой
#endif
        }
        /// <summary>Открыть файл только для себя. Занят другой копией программы - ждём до трёх секунд.</summary>
        static FileStream Hold(string path, FileMode mode, FileAccess access, FileShare share)
        {
            for (int i = 0; ; i++)
                try { return new FileStream(path, mode, access, share); }
                catch (IOException ex) { if (i >= 30 || !Busy(ex)) throw; Thread.Sleep(100); }
        }
        static byte[] All(FileStream f)
        {
            if (f.Length > 80000000) throw new IOException(f.Name);
            f.Position = 0; using (var m = new MemoryStream()) { f.CopyTo(m); return m.ToArray(); }
        }
        /// <summary>Файл целиком; null - файла нет.</summary>
        internal static byte[] Bytes(string path) { if (!File.Exists(path)) return null; using (FileStream f = Hold(path, FileMode.Open, FileAccess.Read, FileShare.Read)) return All(f); }
        /// <summary>null - пусто, испорчено или это файл о другом: root - как должен называться его главный элемент.</summary>
        internal static XDocument Parse(byte[] data, string root)
        {
            if (data == null || data.Length == 0) return null;
            try { using (XmlReader r = XmlReader.Create(new MemoryStream(data), Safe())) { XDocument d = XDocument.Load(r); return d.Root.Name == root ? d : null; } }
            catch (XmlException) { return null; }
        }
        /// <summary>Содержимое файла, а если он испорчен, то его запасной копии; null - читать нечего.</summary>
        internal static XDocument Good(string path, string root) { return Parse(Bytes(path), root) ?? Spare(path, root); }
        /// <summary>Запасная копия. Согласия человека из неё не берём: их могли отозвать позже, спросим заново.</summary>
        internal static XDocument Spare(string path, string root)
        {
            XDocument d = Parse(Bytes(path + ".bak"), root); if (d == null || root != "settings") return d;
            foreach (string n in new[] { "CrashAuto", "AdminShares", "McpRead" }) if (d.Root.Attribute(n) != null) d.Root.SetAttributeValue(n, "False");
            d.Root.SetAttributeValue("Vote", null);
            return d;
        }

        static bool IsLink(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }

        static byte[] Text(XDocument doc)      // сначала готовим целиком, потом пишем
        {
            using (var m = new MemoryStream()) { doc.Save(m); if (m.Length > Most) throw new IOException("Список слишком большой"); return m.ToArray(); }
        }
        /// <summary>Прочитать файл и записать новый, не отдавая его другой копии программы. В make приходит то, что в файле сейчас (или null).</summary>
        internal static void Change(string path, string root, Func<XDocument, XDocument> make)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (FileStream f = Hold(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                XDocument now = Parse(All(f), root);
                Put(f, path, now != null, Text(make(now ?? Spare(path, root))));
            }
        }
        // Основного файла в общей папке нет, а создать его обычный человек не может: работаем с запасным, он там один
        static FileStream HoldMain(string path, out bool alone)
        {
            alone = false;
            try { return Hold(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (UnauthorizedAccessException) { if (File.Exists(path) || !File.Exists(path + ".bak")) throw; }
            alone = true; return Hold(path + ".bak", FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }

        // В общей папке человек может менять два готовых файла, но не создавать новые, поэтому подменить файл целиком нельзя: пишем на месте.
        // Оба файла одинаковые. Пока пишется один, второй цел: первым переписывается запасной, а если основной испорчен - сначала он.
        // Погас свет посреди записи - читается тот, который цел. Удалённое и отозванное нигде не остаётся
        static void Put(FileStream f, string path, bool good, byte[] data, bool alone = false)
        {
            if (!good) Fill(f, data);
            bool two = !alone;
            if (two) try { using (FileStream b = Hold(path + ".bak", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) if (!All(b).SequenceEqual(data)) Fill(b, data); }
                catch (UnauthorizedAccessException) { two = false; }      // запасного файла нет, а создать его нельзя
            if (!good || All(f).SequenceEqual(data)) return;
            if (two) { Fill(f, data); return; }
            // Файл один. На время записи прежнее содержимое лежит у самого человека: погаснет свет - прочитаем оттуда (LoadMain)
            string aside = Saved(path); Directory.CreateDirectory(Place.Dir); using (var s = new FileStream(aside, FileMode.Create, FileAccess.Write, FileShare.None)) { byte[] old = All(f); s.Write(old, 0, old.Length); s.Flush(true); }
            Fill(f, data); try { File.Delete(aside); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        static string Saved(string path) { return Path.Combine(Place.Dir, Path.GetFileName(path) + ".save"); }
        static void Fill(FileStream f, byte[] data)
        {
            if (data.Length > f.Length) f.SetLength(data.Length);      // место на диске занимаем заранее: не хватит - прежнее содержимое цело
            f.Position = 0; f.Write(data, 0, data.Length); f.SetLength(data.Length); f.Flush(true);
        }

        const int Most = 20000000;
        static XmlReaderSettings Safe() { return new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = Most }; }
        /// <summary>Файл может быть чужим (его открывают через меню): без внешних ссылок и не бесконечный.</summary>
        public static XDocument Open(string path) { using (XmlReader r = XmlReader.Create(path, Safe())) return XDocument.Load(r); }

        // ---------- свой список ----------
        // Одним списком могут пользоваться две учётки этого ПК сразу. Перед записью перечитываем файл, и если его поменяла другая копия
        // программы, берём её правки; что поменяли мы сами, остаётся нашим
        static byte[] print = new byte[0];      // файл, каким мы его видели в последний раз
        /// <summary>Строка списка, какой она была в файле.</summary>
        class Row { public string Spot; public string[] Said; public DateTime Seen; }
        static Dictionary<string, Row> before = new Dictionary<string, Row>();      // строки файла по месту и по устройству
        static Dictionary<Device, Row> origin = new Dictionary<Device, Row>();      // из какой строки взялось устройство: адрес и даже MAC у него с тех пор могли измениться
        /// <summary>Список прочитан. Пока нет, записывать вместо него нечего.</summary>
        public static bool Ready { get; private set; }

        static string Key(Device d) { return d.Mac != "" ? d.Mac : d.IpText; }
        static string Spot(Device d) { return Key(d) + "|" + d.IpText; }      // у одного устройства бывает два адреса
        static string[] Said(Device d) { return new[] { Clean(d.CustomName), Clean(d.Comment), Clean(d.Place), Clean(d.Shared), d.What + "\n" + Clean(d.Brand) + "\n" + Clean(d.Model), Clean(d.Not), d.Mark.ToString(), d.Important.ToString() }.Concat(Inventory.Values(d).Select(Clean)).Concat(new[] { Clean(d.Purpose), d.Allowed.ToString() }).ToArray(); }
        static void Keep(byte[] data, IEnumerable<Device> l)
        {
            print = data ?? new byte[0]; before.Clear(); origin.Clear();
            foreach (Device d in l) { var r = new Row { Spot = Spot(d), Said = Said(d), Seen = d.LastSeen }; origin[d] = before[r.Spot] = before[Key(d)] = r; }
            Ready = true;
        }

        // Лучшее из двух: целый основной файл, иначе целый запасной, иначе то, где уцелело больше. fine - основной цел
        static List<Device> Best(byte[] main, string path, bool alone, out bool fine)
        {
            int lost, gone = 0; List<Device> l = From(Parse(main, "devices"), out lost); fine = l != null && lost == 0; if (fine) return l;
            List<Device> b = alone ? null : From(Parse(Bytes(path + ".bak"), "devices"), out gone);
            return b != null && (l == null || gone == 0 || b.Count > l.Count) ? b : l;
        }

        /// <summary>Список; если файл испорчен, берётся прошлая версия. note - что сказать человеку (или null).</summary>
        public static List<Device> LoadMain(out string note)
        {
            note = null; Ready = false;
            byte[] data = Bytes(FileName); bool blank = data == null || data.Length == 0, fine;
            List<Device> l = Best(data, FileName, false, out fine);
            if (!fine)
            {
                string kept = blank ? "" : Aside(data), own = Path.Combine(Place.Dir, "devices.xml"); bool ok = l != null;
                byte[] old = Bytes(FileName + ".bak");
                if (!ok) { l = From(Parse(Bytes(Saved(FileName)), "devices")); ok = l != null; }      // запись единственного файла оборвалась
                // Раньше работали без установки: список из профиля переходит в общий
                if (blank && !ok && FileName != own) l = From(Good(own, "devices"));
                if (!blank || ok || old != null && old.Length > 0 && l == null) note = "Список устройств повреждён. " + (ok ? "Загружена прошлая версия." : "Прошлой версии нет, список начат заново.") + (kept == "" ? "" : "\nПовреждённый файл сохранён:\n" + kept);
                l = l ?? new List<Device>();
            }
            Keep(data, l); return l;
        }
        static string Aside(byte[] data)
        {
            string kept = Path.Combine(Place.Dir, "devices-повреждён-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".xml");
            Directory.CreateDirectory(Place.Dir); File.WriteAllBytes(kept, data); return kept;
        }

        /// <summary>Записать свой список. Если другая копия программы что-то удалила, memory после этого короче.</summary>
        public static void SaveMain(List<Device> memory)
        {
            string path = FileName; Directory.CreateDirectory(Path.GetDirectoryName(path)); bool alone, fine;
            using (FileStream f = HoldMain(path, out alone))
            {
                byte[] now = All(f); List<Device> l = Best(now, path, alone, out fine);
                if (!fine && now.Length > 0) Aside(now);
                // Основной испорчен - сверяемся с запасным: правки другой копии программы могли остаться только в нём
                if (l != null && (!fine || !Ready || !now.SequenceEqual(print))) Join(memory, l);
                byte[] data = Text(Xml(memory));
                Put(f, path, fine, data, alone); Keep(data, memory);
                try { File.Delete(Saved(path)); } catch (IOException) { } catch (UnauthorizedAccessException) { }      // осталась от оборванной записи: список уже записан, она больше не нужна
            }
        }

        // Три версии: строки, какими мы их читали (before, origin), наши сейчас и те, что в файле сейчас. Сверяем строку со строкой,
        // а не устройство с устройством: у одной карты бывает два адреса, и удалить могли только один
        static void Join(List<Device> memory, List<Device> file)
        {
            JoinRows(memory, file);
        }
        static void JoinRows(List<Device> memory, List<Device> file)
        {
            string[] none = Said(new Device()); var used = new HashSet<Device>(); var at = new Dictionary<string, Device>(); foreach (Device y in file) at[Spot(y)] = y;
            ILookup<string, Device> byMac = file.Where(y => y.Mac != "").ToLookup(y => y.Mac); ILookup<uint, Device> byIp = file.ToLookup(y => y.Ip);
            var ours = new HashSet<string>(memory.Select(Spot)); var keys = new HashSet<string>(memory.Select(Key)); var gone = new HashSet<Device>();
            foreach (Device x in memory.ToList())
            {
                Row o, near; Device n; if (!origin.TryGetValue(x, out o)) before.TryGetValue(Spot(x), out o);
                if (!before.TryGetValue(Key(x), out near)) near = null; near = o ?? near;
                if (!at.TryGetValue(Spot(x), out n) && (o == null || ours.Contains(o.Spot) || !at.TryGetValue(o.Spot, out n)))
                    // Строки больше нет. Может быть, там узнали новый адрес этого устройства или его MAC
                    n = o == null ? null : (x.Mac != "" ? byMac[x.Mac] : byIp[x.Ip]).Where(y => !used.Contains(y) && !ours.Contains(Spot(y)) && !before.ContainsKey(Spot(y))).OrderByDescending(y => y.LastSeen).FirstOrDefault();
                Device kin = n ?? (x.Mac == "" ? null : byMac[x.Mac].OrderByDescending(y => y.LastSeen).FirstOrDefault()); string[] old = near == null ? none : near.Said, my = Said(x);
                if (n == null && near != null && old.SequenceEqual(my) && (o != null || kin == null))
                {
                    // Другая копия программы удалила эту строку. Мы нашли устройство уже после того, как читали список, - остаётся строка без названия
                    if (!x.Online || x.LastSeen <= near.Seen) { gone.Add(x); continue; }
                    if (kin == null) { x.CustomName = x.Comment = x.Place = x.Shared = x.Not = x.What = x.Brand = x.Model = ""; Inventory.Copy(x, new Device()); continue; }
                }
                if (kin == null) continue;
                if (my[0] == old[0]) x.CustomName = kin.CustomName;
                if (my[1] == old[1]) x.Comment = kin.Comment;
                if (my[2] == old[2]) x.Place = kin.Place;
                if (my[6] == old[6]) x.Mark = kin.Mark;
                if (my[7] == old[7]) x.Important = kin.Important;
                var values = Inventory.Values(x);
                var other = Inventory.Values(kin);
                for (int i = 0; i < values.Length; i++)
                    if (my[i + 8] == old[i + 8]) values[i] = other[i];
                Inventory.Set(x, values); int last = 8 + values.Length;
                if (my[last] == old[last]) x.Purpose = kin.Purpose;
                if (my[last + 1] == old[last + 1]) x.Allowed = kin.Allowed;
                if (my[3] == old[3]) x.Shared = kin.Shared;
                if (my[5] == old[5]) x.Not = kin.Not; else x.Not = string.Join(",", x.Not.Split(',').Concat(kin.Not.Split(',')).Where(z => z != "").Distinct().ToArray());      // отказы двух копий программы складываются
                if (my[4] == old[4]) { x.What = kin.What; x.Brand = kin.Brand; x.Model = kin.Model; }
                if (kin.FirstSeen != DateTime.MinValue && (x.FirstSeen == DateTime.MinValue || kin.FirstSeen < x.FirstSeen)) x.FirstSeen = kin.FirstSeen;
                if (n == null) { foreach (Device k in x.Mac == "" ? new[] { kin } : byMac[x.Mac]) if (x.TakesSays(k)) x.TakeSays(k); continue; }      // все строки файла с этим MAC, не одна      // 1.39 (Джон 192): строка переехала на другой адрес (Follow) - сведения о модели той же техники всё равно сверяем
                used.Add(n); if (x.Mac == "") { x.Mac = n.Mac; Near.Unsee(x); } Renew(x, n);      // строка стала другой: подтверждение сети снимаем
            }
            if (gone.Count > 0) memory.RemoveAll(gone.Contains);
            // Чего у нас нет: нашла другая копия - берём; было у нас и мы удалили - не возвращаем
            foreach (Device y in file) if (!used.Contains(y) && !ours.Contains(Spot(y)) && !before.ContainsKey(Spot(y)) && (keys.Contains(Key(y)) || !before.ContainsKey(Key(y)))) memory.Add(y);
        }
        // Другая копия видела устройство позже - берём адрес; позже спрашивала, кто оно, - берём ответы. Тихий обход ответов не обновляет
        static void Renew(Device x, Device n)
        {
            PortHistory.Merge(x, n);
            bool later = n.LastSeen > x.LastSeen;
            if (n.Probed > x.Probed ? x.OlderSays(n, true) : x.TakesSays(n, n.Probed == x.Probed && n.Probed == DateTime.MinValue && later)) x.TakeSays(n);      /* A4: другая копия опросила позже - её сведения; иначе свой свежий опрос по таблице не перекрывается */      // 1.39: одно правило свежести; одно имя модель не обновляет
            if (n.Probed > x.Probed || n.Probed == x.Probed && n.Probed == DateTime.MinValue && later)
            {
                x.Probed = n.Probed; x.HostName = n.HostName; x.SaysTable = n.SaysTable; x.TableFrom = n.TableFrom; x.TableExact = x.ProbeOwn = false; x.ProbeCodes = new List<string>();      /* другая копия опросила позже: наш показ таблицы устарел */      /* 1.39: одно имя не вытесняет модель и при слиянии */ x.Web = n.Web; x.Dhcp = n.Dhcp; x.BlueName = n.BlueName; x.BlueGuess = n.BlueGuess; x.BlueAt = n.BlueAt;
                x.Services = n.Services; x.Ports = n.Ports; x.TvPorts = n.TvPorts; x.Odd = n.Odd; x.Ttl = n.Ttl; if (!x.Ports.Contains(445)) x.DropShares();
            }
            x.Visits = Visits.Both(x.Visits, n.Visits);
            if (!later) return;
            if (x.Ip != n.Ip) { x.Ip = n.Ip; x.Ping = -1; x.Lag = new double[0]; x.DropShares(); Near.Unsee(x); }      // измерено и прочитано было по прежнему адресу
            x.LastSeen = n.LastSeen; x.LastNetwork = n.LastNetwork;
        }
        /// <summary>Устройство перешло на новый адрес: запись о новом получает то, что знали о старом.</summary>
        public static void Follow(Device to, Device old)
        {
            PortHistory.Merge(to, old);
            Row ro; if (!origin.ContainsKey(to) && origin.TryGetValue(old, out ro)) origin[to] = ro;      // новая строка помнит исходную: правка другой копии на старом адресе не теряется при записи (Джон 211)
            if (to.Not == "") to.Not = old.Not; if (to.Shared == "") to.Shared = old.Shared; to.Visits = Visits.Add(old.Visits, to.LastSeen); to.IsNew = old.IsNew; if (old.FirstSeen != DateTime.MinValue) to.FirstSeen = old.FirstSeen;
            if (to.HostName == "") to.HostName = Names.Own(old); if (to.TakesSays(old)) to.TakeSays(old);      /* A4 (координатор 23.12): спор - только при опросе; чужая модель поверх свежего опроса с другой моделью таблицы не берётся - пусто */ else if (to.SaysRank == 0 && to.OwnSays == "" && old.SaysRank == 0 && old.OwnSays != "") to.SetSays(old.OwnSays, "", "", "", old.SaysAt);      /* имя без модели переезжает на пустой адрес, как в 1.38.0 (Джон 201 C43b) */ if (to.SaysTable == "" && to.Probed == DateTime.MinValue) to.SaysTable = old.SaysTable;      /* 1.39: одно имя не вытесняет прежнюю модель */ if (to.Web == "") to.Web = old.Web; if (to.Dhcp == "") to.Dhcp = old.Dhcp; if (to.Services.Count == 0) to.Services = old.Services;
        }

        // Имена приходят из сети: символы, запрещённые в XML, убираем, иначе файл не сохранится
        public static string Clean(string s)
        {
            s = s ?? ""; if (s.All(c => XmlConvert.IsXmlChar(c))) return s; var b = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
                if (i + 1 < s.Length && char.IsSurrogatePair(s[i], s[i + 1])) { b.Append(s[i]).Append(s[i + 1]); i++; }      // эмодзи и редкие иероглифы занимают два знака
                else if (XmlConvert.IsXmlChar(s[i])) b.Append(s[i]);
            return b.ToString();
        }
        static string Attr(XElement e, string n) { XAttribute a = e.Attribute(n); return a == null ? "" : a.Value; }

        static string Join(List<int> p) { return string.Join(", ", p.Select(x => x.ToString()).ToArray()); }

        /// <summary>Записать список в файл, который выбрал человек. Свой список пишет SaveMain.</summary>
        public static void Save(string path, IEnumerable<Device> devices)
        {
            byte[] data = Text(Xml(devices)); string part = path + "." + Guid.NewGuid().ToString("N") + ".tmp", old = part + ".old";      // прежний файл заменяем, только когда новый записан целиком
            try
            {
                using (var f = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { f.Write(data, 0, data.Length); f.Flush(true); }
                if (!File.Exists(path)) { File.Move(part, path); return; }
                try { Place.Swap(part, path); return; } catch (IOException) { }
                // Не на каждом диске можно подменить файл. Тогда только переименования: содержимое не трогаем, и один из двух файлов всегда цел
                if (File.Exists(path)) File.Move(path, old);
                try { File.Move(part, path); } catch (Exception) { if (File.Exists(old) && !File.Exists(path)) File.Move(old, path); throw; }
                File.Delete(old);
            }
            finally { if (File.Exists(part) && File.Exists(path)) File.Delete(part); }      // прежнего файла нет на месте - новый не стираем
        }
        static XDocument Xml(IEnumerable<Device> devices)
        {
            var root = new XElement("devices", new XAttribute("version", devices.Any(d => d.Purpose != "" || d.Allowed != Permission.Undecided) ? 2 : 1));      // 2 - есть решения для описи: программа до 1.40 их не знает и стёрла бы, а такой файл она не трогает
            foreach (Device d in devices.OrderBy(x => x.Ip))
                root.Add(new XElement("device",
                    Inventory.Attributes(d), new XAttribute("ip", d.IpText), new XAttribute("mac", d.Mac),
                    new XAttribute("remote", d.RemoteNet), new XAttribute("subnet", Clean(d.Subnet)), new XAttribute("via", Clean(d.Via)),
                    new XAttribute("name", Clean(d.CustomName)), new XAttribute("comment", Clean(d.Comment)), new XAttribute("place", Clean(d.Place)), new XAttribute("what", d.What), new XAttribute("brand", Clean(d.Brand)), new XAttribute("model", Clean(d.Model)),
                    new XAttribute("host", Clean(d.HostName)), new XAttribute("ports", d.PortsText),
                    new XAttribute("says", Clean(d.OwnSays)), new XAttribute("saysmodel", Clean(d.OwnModel)), new XAttribute("saysfrom", Clean(d.OwnFrom)), new XAttribute("saysalso", d.SaysAlso != "" && Clean(d.SaysAlso).Trim() == "" ? "..." : Clean(d.SaysAlso)),      /* спор не теряется и при очистке знаков */ /* A4: строки таблицы не храним (координатор 23.12) */ new XAttribute("web", Clean(d.Web)), new XAttribute("can", Clean(string.Join(",", d.Services.OrderBy(x => x).ToArray()))),
                    new XAttribute("tv", Join(d.TvPorts)), new XAttribute("odd", Join(d.Odd)), new XAttribute("ttl", d.Ttl), new XAttribute("dhcp", Clean(d.Dhcp)), new XAttribute("blue", Clean(d.BlueName)), new XAttribute("blueis", Clean(d.BlueGuess)), new XAttribute("blueat", d.BlueName == "" || d.BlueAt == DateTime.MinValue ? "" : d.BlueAt.ToString("s", CultureInfo.InvariantCulture)),
                    new XAttribute("first", d.FirstSeen == DateTime.MinValue ? "" : d.FirstSeen.ToString("s", CultureInfo.InvariantCulture)), new XAttribute("visits", d.Visits), new XAttribute("shared", Clean(d.Shared)), new XAttribute("not", Clean(d.Not)),
                    new XAttribute("network", d.LastNetwork), new XAttribute("seen", d.LastSeen == DateTime.MinValue ? "" : d.LastSeen.ToString("s", CultureInfo.InvariantCulture)), new XAttribute("probed", d.Probed == DateTime.MinValue ? "" : d.Probed.ToString("s", CultureInfo.InvariantCulture)), new XAttribute("saysat", d.SaysAt == DateTime.MinValue ? "" : d.SaysAt.ToString("o", CultureInfo.InvariantCulture)), PortHistory.Save(d)));
            return new XDocument(root);
        }

        /// <summary>Чужой список - в свой: новые устройства добавляются, названия и ответы берутся из файла, если они там есть.</summary>
        public static void Merge(List<Device> memory, List<Device> l, out int added, out int named)
        {
            added = named = 0;
            foreach (Device n in l)
            {
                List<Device> same = memory.Where(x => n.Mac != "" ? x.Mac == n.Mac : x.Mac == "" && x.Ip == n.Ip).ToList();
                if (n.Mac != "" && same.Count > 0)
                {
                    // У одного MAC в файле несколько адресов: каждая строка идёт на свой адрес, ответы разных адресов не смешиваются (Джон 214)
                    List<Device> exact = same.Where(x => x.Ip == n.Ip).ToList();
                    if (exact.Count > 0) same = exact; else if (l.Count(y => y.Mac == n.Mac) > 1) same.Clear();
                }
                if (same.Count == 0) { memory.Add(n); added++; continue; }
                var incoming = Inventory.Values(n);
                if (n.CustomName == "" && n.Comment == "" && n.Place == "" && !n.Answered && !n.Important && n.Mark == DeviceMark.Unchecked && n.Purpose == "" && n.Allowed == Permission.Undecided && incoming.All(v => v == "")) continue;
                foreach (Device x in same)
                {
                    if (n.Important) x.Important = true;
                    if (n.Mark != DeviceMark.Unchecked) x.Mark = n.Mark;
                    bool sure = same.Count == 1;      // адресов несколько, и какой из них в файле, неизвестно: своё решение каждого не трогаем
                    if (n.Purpose != "" && (sure || x.Purpose == "")) x.Purpose = n.Purpose; if (n.Allowed != Permission.Undecided && (sure || x.Allowed == Permission.Undecided)) x.Allowed = n.Allowed;
                    Inventory.Set(x, Inventory.Values(x).Select((v, i) => incoming[i] == "" ? v : incoming[i]).ToArray());
                }
                if (n.Answered) foreach (Device x in same) { x.What = n.What; x.Brand = n.Brand; x.Model = n.Model; if (x.TakesSays(n)) x.TakeSays(n); }      // 1.39: с ответом - и сведения о модели тем же правилом
                foreach (Device x in same) { if (n.CustomName != "") x.CustomName = n.CustomName; if (n.Comment != "") x.Comment = n.Comment; if (n.Place != "") x.Place = n.Place; }
                named++;
            }
        }

        public static List<Device> Load(string path) { if (!File.Exists(path)) return new List<Device>(); List<Device> l = From(Open(path)); if (l == null) throw new InvalidDataException(Path.GetFileName(path)); return l; }
        static List<Device> From(XDocument doc) { int lost; return From(doc, out lost); }
        /// <summary>lost - сколько записей в файле испорчено.</summary>
        static List<Device> From(XDocument doc, out int lost)
        {
            lost = 0; if (doc == null || doc.Root == null || doc.Root.Name != "devices") return null;
            int v; if (int.TryParse(Attr(doc.Root, "version"), NumberStyles.None, CultureInfo.InvariantCulture, out v)) { if (v > 2) throw new InvalidDataException("devices.xml: version " + v); }      // список новой программы: не читаем и, главное, не переписываем
            // При удалении всех устройств Xml оставляет version="1". Пустой корень без версии подозрителен.
            else if (Attr(doc.Root, "version") != "" || !doc.Root.HasElements) lost++;
            var list = new List<Device>();
            foreach (XElement e in doc.Root.Elements())
            {
                uint ip;
                if (e.Name != "device" || !Net.TryParse(Attr(e, "ip"), out ip)) { lost++; continue; }      // не наша строка: файл испорчен, в запасном может быть больше
                byte[] mac = Net.ParseMac(Attr(e, "mac")); bool bad = mac == null && Attr(e, "mac") != "";
                var d = new Device
                {
                    Ip = ip,
                    Mac = mac == null ? "" : BitConverter.ToString(mac),
                    LastNetwork = Attr(e, "network"), RemoteNet = Attr(e, "remote"), Subnet = Attr(e, "subnet"), Via = Attr(e, "via"),
                    CustomName = Attr(e, "name"),
                    Comment = Attr(e, "comment"), Place = Attr(e, "place"), What = Attr(e, "what"), Brand = Attr(e, "brand"), Model = Attr(e, "model"),
                    HostName = Attr(e, "host"), Says = Attr(e, "says"), SaysModel = Attr(e, "saysmodel"), SaysFrom = Attr(e, "saysmodel") == "" ? "" : Attr(e, "saysfrom"), SaysAlso = Attr(e, "saysalso"), Web = Attr(e, "web"), Dhcp = Attr(e, "dhcp"), BlueName = Attr(e, "blue"), BlueGuess = Attr(e, "blueis"),
                    Services = new HashSet<string>(Attr(e, "can").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                };
                if (d.SaysAlso != "" && d.SaysModel != "") { d.SaysAlso = Evidence.Same(d.SaysAlso.Split(new[] { " / " }, StringSplitOptions.None)[0], d.SaysModel) ? d.SaysAlso : d.SaysModel + " / " + d.SaysAlso; }      // формат 188: выбранная модель рядом со спором - переносим в варианты
                if (d.SaysAlso != "") d.Says = d.SaysModel = d.SaysFrom = "";      // спорное не подставляем (Джон 189)
                List<int> ports;
                if (Settings.TryPorts(Attr(e, "ports"), out ports)) d.Ports = ports; else bad = true;
                if (Settings.TryPorts(Attr(e, "tv"), out ports)) d.TvPorts = ports; else bad = true;
                if (Settings.TryPorts(Attr(e, "odd"), out ports)) d.Odd = ports; else bad = true;
                int.TryParse(Attr(e, "ttl"), NumberStyles.None, CultureInfo.InvariantCulture, out d.Ttl);
                DateTime t;
                if (DateTime.TryParse(Attr(e, "seen"), CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) d.LastSeen = t; else if (Attr(e, "seen") != "") bad = true;
                if (DateTime.TryParse(Attr(e, "first"), CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) d.FirstSeen = t; else if (Attr(e, "first") != "") bad = true;
                if (DateTime.TryParse(Attr(e, "saysat"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t)) d.SaysAt = t;
                if (DateTime.TryParse(Attr(e, "probed"), CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) d.Probed = t; else if (Attr(e, "probed") != "") bad = true;
                d.BlueAt = DateTime.TryParse(Attr(e, "blueat"), CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ? t : d.BlueName == "" ? DateTime.MinValue : d.LastSeen;      // до 1.32.2 время не записывалось
                if (!Inventory.Read(d, e)) bad = true;
                if (!PortHistory.Read(d, e)) bad = true;
                d.Visits = Attr(e, "visits"); d.Shared = Attr(e, "shared"); if (d.Shared.StartsWith("no|")) d.Shared = ""; d.Not = Attr(e, "not");
                list.Add(d); if (bad) lost++;
            }
            Base.Settle(list); return list;      // отметки спора MAC - сразу после загрузки, до первого вывода
        }
    }

    public static class Export
    {
        static readonly string[] Head = new[] { "Состояние", "IP", "Моё имя", "Что это", "Уверенность", "Имя в сети", "MAC", "Производитель", "Отклик", "Открытые порты", "Общие папки", "Комментарий", "Последний раз в сети", "Впервые замечено", "Место", "Скорость", "Порт свича", "Подсеть", "Метка" }.Concat(Inventory.Labels).ToArray();
        static string[] Cells(Device d)
        {
            // Названия, место и комментарий человека - как есть, остальное на языке программы
            string shares = d.Shares.Count > 0 ? string.Join(", ", d.Shares.Select(d.ShareName).ToArray()) : Lang.T(d.SharesText);
            return new[] { Lang.T(d.StateText), d.IpText, d.CustomName, Lang.T(Kind.Up(d.Guess)), Lang.T(new Case(d).Level), d.HostName, Macs.Show(d.Mac), Lang.T(d.Vendor), Lang.T(d.PingText), d.PortsText, shares, d.Comment, Lang.T(d.SeenText), Lang.T(d.FirstText), d.Place, Lang.T(d.Speed), Lang.T(d.Socket), d.Subnet, Inventory.Mark(d) }.Concat(Inventory.Values(d)).Select(Plain).ToArray();
        }
        // Метки направления нужны только окнам программы
        static string Plain(string s) { return (s ?? "").Replace("\u200E", "").Replace("\u200F", ""); }
        // Excel выполняет ячейку, которая начинается с = + - @ (имя устройства приходит из сети): гасим апострофом
        static string Csv(string s)
        {
            s = s ?? "";
            if (s.Length > 0 && "=+-@\t\r".IndexOf(s[0]) >= 0) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        public static void Write(string path, IEnumerable<Device> devices)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            var sb = new StringBuilder();
            if (ext == ".html" || ext == ".htm")
            {
                sb.Append("<!DOCTYPE html>\r\n<html lang=\"" + Lang.Code + "\"" + (Lang.Rtl ? " dir=\"rtl\"" : "") + "><head><meta charset=\"utf-8\"><title>" + WebUtility.HtmlEncode(Plain(Lang.T("Устройства сети"))) + "</title><style>" +
                    "body{font:13px Tahoma,sans-serif;margin:16px}table{border-collapse:collapse}th,td{border:1px solid #bbb;padding:3px 7px;text-align:start}" +
                    "th{background:#eee}.off{color:#888}</style></head><body>\r\n");
                sb.Append("<h3>" + WebUtility.HtmlEncode(Plain(Lang.T("Устройства сети"))) + ", " + Dates.Full(DateTime.Now) + "</h3>\r\n<table><tr>");
                foreach (string h in Head) sb.Append("<th>" + WebUtility.HtmlEncode(Plain(Lang.T(h))) + "</th>");
                sb.Append("</tr>\r\n");
                foreach (Device d in devices)
                {
                    sb.Append(d.Online ? "<tr>" : "<tr class=\"off\">");
                    foreach (string c in Cells(d)) sb.Append("<td>" + WebUtility.HtmlEncode(c) + "</td>");
                    sb.Append("</tr>\r\n");
                }
                sb.Append("</table></body></html>\r\n");
            }
            else
            {
                sb.Append(string.Join(";", Head.Select(h => Csv(Plain(Lang.T(h)))).ToArray()) + "\r\n");
                foreach (Device d in devices) sb.Append(string.Join(";", Cells(d).Select(Csv).ToArray()) + "\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }
    }
}
