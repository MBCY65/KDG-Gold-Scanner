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
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    public static class App
    {
        public const string Title = "KDG Gold Scanner";
        public const string Site = "https://kdggold.com/";      // страницы программы на сайте ещё нет; когда появится, вписать её адрес
        public const string Signer = "KDG GOLD & SILVER COIN PARTNERS LTD";      // имя в подписи Microsoft
        public static readonly string Feedback = "https://feedback.kdggold.eu/feedback.php";      // адрес приёмника сообщений на сайте; пусто = пункт меню скрыт
        public const string Version = "1.31.0";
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
        public uint Ip;                 // 192.168.10.1 = 0xC0A80A01
        public string Mac = "";         // AA-BB-CC-DD-EE-FF или пусто
        public string HostName = "";
        public string CustomName = "";  // имя, заданное в программе
        public string Speed = "", Path = "", Socket = "", SocketRate = "";      // скорость для столбца, измеренная отсюда до устройства, порт свича и его скорость; не сохраняются, каждый раз узнаются заново
        public string Comment = "", Place = "";      // Place - где стоит: "2-й этаж", "бойлерная"
        public string What = "", Brand = "", Model = "";   // ответ человека "Да, это оно"
        public bool Answered { get { return What != ""; } }
        public long Ping = -1;          // мс; -1 = на ping не отвечает
        public double[] Lag = new double[0];   // точные времена отклика, мс, по возрастанию; пусто = не мерили
        public List<int> Ports = new List<int>();
        public List<string> Shares = new List<string>();
        public string ShareNote = "";   // почему нет списка папок
        public HashSet<string> Locked = new HashSet<string>();   // папки, которые с текущей учёткой не открываются
        public const string Unread = "(не прочитаны)", Reading = "(читаю...)";
        /// <summary>Папки есть, но их ещё не читали: у строки стоит плюсик.</summary>
        public bool CanRead { get { return Online && Ports.Contains(445) && Shares.Count == 0 && ShareNote == Unread; } }
        public bool NeedLogin { get { return ShareNote == "(нужен вход)"; } }
        public DateTime LastSeen = DateTime.MinValue, FirstSeen = DateTime.MinValue;
        public string Shared = "";      // что уже отправлено в общую базу
        public string Visits = "";      // когда было в сети
        public int Missed;              // сколько проверок подряд не ответило
        public bool Online;
        public bool Checked;            // с запуска программы уже проверялось; пока нет, состояние неизвестно
        public bool IsNew;
        public bool Fresh;              // в памяти программы его не было; новым назовём в конце сканирования
        public List<int> TvPorts = new List<int>();   // открытые служебные порты телевизоров, в столбце портов не показываются
        public HashSet<string> Services = new HashSet<string>();   // что устройство умеет (Bonjour): _airplay, _googlecast...
        public string Says = "";        // марка и модель, которые устройство само сообщает в сети (UPnP)
        public string Web = "";         // заголовок страницы, веб-сервер, сертификат, SSH
        public List<int> Odd = new List<int>();      // особые порты (Tuya, MikroTik, камеры...), проверяются у неопознанных и при расследовании
        public string Dhcp = "";        // как представилось, когда просило адрес: имя, система, список настроек
        public int Ttl;                 // 64 - Linux, Android, Apple; 128 - Windows; 255 - простая техника; 0 - не знаем
        public string BlueName = "", BlueGuess = "";  // похоже, то же устройство слышно по Bluetooth
        public bool AppleHint;          // случайный MAC и открыт порт 49152: так бывает у iPhone и iPad
        public bool Expanded;

        public string IpText { get { return Net.ToText(Ip); } }
        public string Vendor { get { return Oui.Find(Mac); } }
        public string Guess { get { return Kind.Full(this); } }
        public string PortsText { get { return string.Join(", ", Ports.Select(p => p.ToString()).ToArray()); } }
        public string SharesText { get { return Shares.Count > 0 ? string.Join(", ", Shares.Select(s => Locked.Contains(s) ? s + " (закрыта)" : s).ToArray()) : ShareNote; } }
        public string PingText
        {
            get { return !Online ? "" : Ping < 0 ? "нет ping" : Ping == 0 ? "<1 мс" : Ping + " мс"; }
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
        public bool HasGateway;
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
        public static List<Adapter> Adapters()
        {
            var list = new List<Adapter>();
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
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
                    list.Add(new Adapter { Name = ni.Name, Index = v4 == null ? 0 : v4.Index, Dhcp = giver == null ? 0 : ToUint(giver), Ip = ToUint(u.Address), Mask = mask, Gateway = gw, HasGateway = gw != 0, Wired = ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet });
                }
            }
            return list.OrderByDescending(a => a.HasGateway).ToList();
        }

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
                if (a.Mask >= 0xFFFFFFFE) continue;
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
        // Три реестра IEEE: обычные блоки (6 знаков), средние (7) и малые (9) - у небольших производителей
        static readonly string[] Urls = { "https://standards-oui.ieee.org/oui/oui.csv", "https://standards-oui.ieee.org/oui28/mam.csv", "https://standards-oui.ieee.org/oui36/oui36.csv" };
        static readonly int[] Least = { 30000, 3000, 3000 };       // меньше записей - файл скачался не целиком

        class Base { public DateTime Date; public Dictionary<string, string> Map = new Dictionary<string, string>(); }
        static readonly object gate = new object();
        static volatile Base current;

        static string FileName { get { return Path.Combine(Place.Dir, "oui.txt"); } }
        static Base Current { get { if (current == null) lock (gate) if (current == null) current = Load(); return current; } }
        public static DateTime Date { get { return Current.Date; } }
        public static int Count { get { return Current.Map.Count; } }
        public static bool IsOld { get { return (DateTime.Today - Date).TotalDays > 90; } }

        // Скачанная база лежит в папке пользователя; берётся, только если она цела и новее вшитой
        static Base Load()
        {
            Base own;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("oui.gz"))
            using (var z = new GZipStream(s, CompressionMode.Decompress))
            using (var r = new StreamReader(z, Encoding.UTF8)) own = Read(r);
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
            if (b.Map.Count < Count * 9 / 10) throw new InvalidDataException("новая база меньше прежней");
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            string tmp = FileName + ".tmp";
            using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
            {
                w.WriteLine("#" + b.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                foreach (KeyValuePair<string, string> x in b.Map.OrderBy(x => x.Key, StringComparer.Ordinal)) w.WriteLine(x.Key + "\t" + x.Value);
            }
            if (File.Exists(FileName)) File.Replace(tmp, FileName, null); else File.Move(tmp, FileName);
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
    public static class Kind
    {
        static List<Adapter> local = new List<Adapter>();
        public static void Refresh() { local = Net.Adapters(); }

        static readonly string[] Virtual = { "02-11-32", "00-15-5D", "52-54-00", "00-0C-29", "00-50-56", "00-05-69", "08-00-27", "02-42-", "00-16-3E", "BC-24-11" };
        public static bool IsVirtual(string mac) { return Virtual.Any(v => mac.StartsWith(v)); }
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
            new[] { "смартфон (Android)", "xiaomi comm", "beijing xiaomi mobile", "oppo", "oneplus", "vivo mobile", "honor device", "motorola mobility", "huawei device", "realme", "nothing tech", "fairphone", "htc corp", "tcl comm", "lenovo mobile", "hmd global" },
            new[] { "компьютер или принтер HP", "hewlett packard", "hp inc" },
            new[] { "принтер", "canon inc", "canon korea", "seiko epson", "brother ind", "kyocera", "lexmark", "ricoh", "konica", "xerox", "zebra tech", "oki electric" },
            new[] { "Raspberry Pi", "raspberry pi" },
            new[] { "компьютер", "intel corporate", "dell inc", "asustek", "micro-star", "giga-byte", "lcfc", "compal info", "quanta comp", "wistron", "asrock", "clevo", "pegatron", "elitegroup" },
            new[] { "робот-пылесос", "irobot", "roborock", "dreame", "ecovacs", "narwal" },
            new[] { "пылесос или очиститель воздуха", "dyson" },
            new[] { "кондиционер или бытовая техника", "gd midea", "midea group" },
            new[] { "кондиционер", "gree electric", "daikin", "mitsubishi electric corp", "fujitsu general", "carrier corp", "trane" },
            new[] { "термостат или отопление", "tado", "ecobee", "vaillant", "viessmann", "resideo", "honeywell" },
            new[] { "камера видеонаблюдения", "blink by", "wyze", "arlo tech" },
            new[] { "весы или медприбор", "withings" },
            new[] { "садовая техника", "husqvarna", "gardena" },
            new[] { "умный свет", "signify", "philips lighting", "yeelight", "wiz iot", "wiz connected", "nanoleaf", "ledvance", "osram", "ikea of", "lifi labs", "lifx" },
            new[] { "крупная бытовая техника", "bsh haus", "bsh electro", "miele", "electrolux", "whirlpool", "haier", "qingdao haier", "qing dao haier", "ge appliances", "sub-zero", "candy hoover", "arcelik", "liebherr", "panasonic appl", "qingdao hisense" },
            new[] { "мелкая бытовая техника", "groupe seb", "sharkninja", "versuni", "delonghi", "de longhi" },
            new[] { "устройство умного дома", "espressif", "tuya", "shelly", "allterco", "lumi united", "ring llc", "nest labs", "netatmo", "chengdu meross", "hangzhou broadlink", "somfy", "legrand", "robert bosch smart", "xiaomi", "beijing xiaomi" },
            new[] { "IP-телефон", "yealink", "grandstream", "snom", "gigaset" },
            new[] { "шлюз телефонии (IP-телефон)", "mediatrix", "audiocodes", "patton elec" },
            new[] { "камера или умный дом (IMILAB, Xiaomi)", "shanghai imilab" },
            new[] { "часы или браслет", "garmin", "fitbit" },
            new[] { "роутер или точка Wi-Fi", "tp-link", "tenda", "keenetic", "avm ", "zte corp", "sercomm", "huawei tech", "mercusys", "linksys", "arcadyan" }
        };

        // Как техника сама называет себя в сети
        static readonly string[][] HomeNames =
        {
            new[] { "кондиционер", "midea", "net_ac", "airco", "daikin" },
            new[] { "холодильник", "fridge", "refrigerator" },
            new[] { "стиральная или посудомоечная машина", "washer", "dryer", "washing" },
            new[] { "робот-пылесос", "roborock", "dreame", "vacuum", "roomba", "deebot" },
            new[] { "крупная бытовая техника", "bosch-", "siemens-", "neff-", "miele" },
            new[] { "камера видеонаблюдения", "ipcam", "camera" },
            new[] { "устройство умного дома", "shelly", "tasmota", "esp_", "esp-", "sonoff", "tuya", "wled", "switchbot" }
        };

        // Изготовители модулей Wi-Fi, которые ставят в бытовую технику, радио и розетки; марку самой вещи по ним не узнать
        static readonly string[] Modules = { "hui zhou gaoshengda", "china dragon", "shenzhen bilian", "sichuan ai-link", "fn-link", "hunan fn-link", "shanghai mxchip", "beken corp", "bouffalo", "hong kong bouffalo", "beijing winner micro", "telink", "zhongshan scinan" };

        // Бытовая техника всех видов: для неё подсказка объясняет, почему она в сети
        static bool IsHome(string g)
        {
            return g == "похоже на бытовую технику" || g == "кухонная машина" || g == "умный свет" || g == "садовая техника" || g == "весы или медприбор" || g == "термостат или отопление" || g.StartsWith("устройство умного")
                || HomeNames.Any(b => b[0] == g && !g.StartsWith("камера")) || Has(g, "кондиционер", "бытовая техника", "пылесос");
        }

        // "Wi-Fi", "кабель" или "", если не ясно. Кабель отвечает быстро и ровно, Wi-Fi медленнее и с разбросом
        public static string Link(Device d)
        {
            Adapter me = local.FirstOrDefault(a => a.Ip == d.Ip);
            if (me != null) return me.Wired ? "кабель" : "";
            string g = Guess(d);
            if (g == "роутер" || g == "виртуальная машина") return "";
            if (Has(g, "iPhone", "iPad", "смартфон (", "часы")) return "Wi-Fi";
            // Свич отвечает медленно, но он всегда на кабеле. У D-Link, Netgear и похожих марок много техники с Wi-Fi, там решает замер
            if (d.What == "Коммутатор (свитч)" || g == "сетевое оборудование" && Has(d.Vendor, "cisco", "juniper", "hewlett packard enterprise")) return "кабель";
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
        public const string Provider = "роутер провайдера (вероятно)";
        /// <summary>Роутер, через который идёт интернет, сделан фирмой, чью технику обычно выдают провайдеры. Это не доказательство: такой можно и купить, поэтому в тексте "вероятно".</summary>
        public static bool IsProvider(Device d)
        {
            return local.Any(a => a.HasGateway && a.Gateway == d.Ip) && (Has(d.Web + " " + d.Says, "echolife", "optixstar", "livebox", "speedport", "fritz!box cable", "gpon")
                || Has(d.Vendor, "huawei tech", "zte corp", "sercomm", "arcadyan", "sagemcom", "technicolor", "vantiva", "askey", "arris", "commscope", "hitron", "compal broadband", "fiberhome", "kaon", "nokia", "alcatel"));
        }

        public static string FromBase(Device d, string guess)
        {
            if (d.Answered) return Base.Text(d.What, d.Brand, d.Model) == "" ? "" : Base.Text(d.What, d.Brand, d.Model);
            int sure; Known k = Base.Find(d, out sure);
            if ((k == null || sure == 0) && guess == "роутер" && IsProvider(d)) return Provider;
            return k == null || sure == 0 && guess != "" && !guess.StartsWith("есть ") ? Library.Better(d, guess) : sure > 0 ? k.Text : "похоже на: " + k.Text;
        }

        /// <summary>Для показа: с большой буквы. Марки вроде iPhone и iPad пишутся по-своему, их не трогаем.</summary>
        public static string Up(string s)
        {
            return string.IsNullOrEmpty(s) || s.Length > 1 && char.IsUpper(s[1]) ? s ?? "" : Lang.Big(s[0]) + s.Substring(1);
        }

        public static string Full(Device d)
        {
            string g = Guess(d), l = g == "точка Wi-Fi" ? "" : Link(d);
            string known = FromBase(d, g); if (known != "") g = known;
            return g == "" || l == "" ? g + l : g + ", " + l;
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

        public static string Guess(Device d)
        {
            if (local.Any(a => a.Ip == d.Ip)) return "этот компьютер";
            if (local.Any(a => a.HasGateway && a.Gateway == d.Ip)) return "роутер";
            string n = d.HostName, v = d.Vendor, say = n + " " + d.Says; List<int> p = d.Ports;
            // Игровые приставки. Steam Deck: имя steamdeck у всех одинаковое, пока его не сменили; модуль Wi-Fi чужой, по MAC не узнать
            if (Has(n, "steamdeck", "steam-deck") || Has(v, "valve corporation")) return "Steam Deck";
            if (Has(v, "nintendo") || Has(n, "nintendo")) return "Nintendo Switch";
            if (Has(v, "sony interactive", "sony computer") || Has(n, "playstation", "ps5-", "ps4-")) return "приставка PlayStation";
            if (Has(n, "xbox")) return "приставка Xbox";
            if (Has(n, "monsieur", "thermomix") || Has(v, "vorwerk")) return "кухонная машина";
            if (Has(n, "iphone")) return "iPhone";
            if (Has(n, "ipad")) return "iPad";
            if (Has(d.Says, "appletv")) return "приставка Apple TV";
            if (Has(d.Says, "audioaccessory")) return "колонка HomePod";
            if (Has(d.Says, "macbook", "imac", "macmini", "macpro", "mac1")) return "компьютер Mac";
            if (p.Contains(62078) || d.AppleHint) return "iPhone или iPad";
            string tv = Tv(d, v, n);
            if (tv == "телевизор") return tv;
            if (IsVirtual(d.Mac)) return "виртуальная машина";
            if (Has(v, "synology", "qnap", "terramaster", "asustor") || p.Contains(5000) && p.Contains(5001) && p.Contains(445)) return "NAS-хранилище";
            if (p.Contains(9100) || p.Contains(515)) return "принтер";
            if (Has(n, "kvm-") || d.Mac.StartsWith("48-DA-35-6")) return "KVM-консоль";
            if (HasWhole(n, "volumio") || HasWhole(n, "moode") || HasWhole(n, "minidsp-shd")) return Music(d, say, v);      // у них бывает открыт и порт папок
            string web = ByWeb(d.Web);
            if (web == "NAS-хранилище" || web == "KVM-консоль" || web == "принтер") return web;
            if (p.Contains(3389) || p.Contains(445)) return "компьютер";
            string mus = Music(d, say, v);
            if (mus != "") return mus;
            if (Has(v, "ruckus", "ubiquiti", "aruba", "cambium")) return "точка Wi-Fi";
            if (Has(v, "tcl comm")) return "смартфон (Android)";
            if (tv != "") return tv;
            if (d.TvPorts.Contains(7000) && !p.Contains(22)) return "похоже на колонку или телевизор";       // AirPlay
            if (d.Services.Contains("_ipp") || d.Services.Contains("_ipps") || d.Services.Contains("_printer") || d.Services.Contains("_pdl-datastream")) return "принтер";
            if (d.Services.Contains("_spotify-connect")) return "похоже на музыкальную технику";
            if (d.Services.Contains("_hap") || d.Services.Contains("_matter")) return "устройство умного дома";
            if (Has(v, "cisco", "netgear", "mikrotik", "routerboard", "zyxel", "d-link", "juniper", "hewlett packard enterprise")) return "сетевое оборудование";
            if (Has(v, "hikvision", "dahua", "axis comm", "reolink", "ezviz") || p.Contains(554)) return "камера";
            if (Has(n, "android", "galaxy")) return "смартфон (Android)";
            foreach (string[] b in HomeNames) if (b.Skip(1).Any(x => HasWord(n, x))) return b[0];
            if (web != "") return web;
#if LINUX
            string dh = "";      // запросы адреса на Linux пока не слушаем
#else
            string dh = KdgNetScanner.Dhcp.Guess(d.Dhcp);
#endif
            if (dh != "" && !dh.StartsWith("похоже")) return dh;
            foreach (string[] b in Brands) if (b.Skip(1).Any(x => HasWord(v, x))) return b[0];
            if (Has(v, "apple")) return "техника Apple";
            if (Has(v, "microsoft")) return "Xbox или Surface";
            if (Has(v, "samsung")) return "техника Samsung";
            if (Has(v, "lg electronics", "lg innotek")) return "техника LG";
            if (Has(v, "google")) return "техника Google";
            if (Has(v, "amazon")) return "Amazon (Fire TV, Echo)";
            string odd = Case.ByOdd(d.Odd);
            if (odd != "") return odd;
            bool win = d.Ttl > 64 && d.Ttl <= 128;
            if (IsRandom(d.Mac)) return dh.EndsWith("Android") ? "смартфон (Android)" : win ? "компьютер с Windows" : "смартфон/планшет";      // телефоны отвечают с TTL 64
            if (Modules.Any(x => HasWord(v, x)) && !p.Contains(22)) return "похоже на бытовую технику";
            if (dh != "") return dh;
            if (p.Contains(80) || p.Contains(443) || p.Contains(8080)) return "есть веб-страница";
            if (win) return "похоже на компьютер с Windows";
            // Молчащее устройство по Wi-Fi: ни портов, ни имени. Так ведёт себя умная техника, она общается только со своим облаком
            if (d.Mac != "" && p.Count == 0 && d.TvPorts.Count == 0 && n == "" && Measured(d) == "Wi-Fi") return "похоже на бытовую технику";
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
                || Has(v, "hisense visual", "vizio", "tcl king") || Has(n + " " + d.Says, "bravia", "webostv", "smart-tv", "smarttv", "smart tv", "vidaa")) return "телевизор";
            if (t.Contains(8060) || Has(v, "roku")) return "телевизор или Roku";
            if (t.Contains(6466)) return "телевизор или ТВ-приставка";
            if (d.Ports.Contains(22)) return "";      // на сервере эти порты бывают заняты другим
            if (t.Contains(3000) && t.Contains(3001) || t.Contains(1925) || Has(n, "-tv", "tv-", "tv.")
                || Has(v, "samsung") && d.Ports.Contains(8080)
                || Has(v, "hisense electric", "tcl ", "skyworth", "vestel", "tpv", "tp vision", "konka", "changhong", "funai", "loewe", "grundig", "sharp corp", "sony visual", "sony home", "panasonic corporation avc"))
                return "похоже на телевизор";
            if (t.Contains(8009)) return "похоже на телевизор или колонку";      // Chromecast встраивают и туда, и туда
            return "";
        }

        /// <summary>Как узнать владельца телефона: сам человек об этом не догадается.</summary>
        public static string Hint(Device d)
        {
            string g = Guess(d), l = Link(d);
            string how = l == "" ? "" : "Подключено, вероятно, " + (l == "кабель" ? "кабелем" : "по Wi-Fi") +
                (d.Lag.Length < 8 || local.Any(a => a.Ip == d.Ip) ? "." : ": обычный отклик " + d.Lag[d.Lag.Length / 4].ToString("0.0") + " мс.");
            string what = d.Answered ? "Вы подтвердили: " + Base.Text(d.What, d.Brand, d.Model) + "." : What(d, g);
            string can = Can(d), sum = d.Answered ? "" : new Case(d).Summary();
            if (can != "") what += (what == "" ? "" : "\n") + "Само сообщает, что умеет: " + can + ".";
            Hit lib = d.Answered ? null : Library.Find(d); string year = Library.Since(d.Mac);
            if (lib != null) what += (what == "" ? "" : "\n") + "Открытая база (" + lib.Source + "), " + lib.From + ": " + lib.Text + ".";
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
            new[] { "_androidtvremote2", "пульт Android TV" }, new[] { "_ipp", "печать" }, new[] { "_ipps", "печать" }, new[] { "_printer", "печать" }, new[] { "_hap", "Apple HomeKit" }, new[] { "_matter", "умный дом Matter" },
            new[] { "_smb", "общие папки" }, new[] { "_ssh", "вход SSH" }
        };

        static string What(Device d, string g)
        {
            const string find = "\nКак проверить: вспомните, какую технику подключали к Wi-Fi, выключите её и просканируйте ещё раз. Строка станет \"не в сети\" - значит, это она. Затем F2, чтобы вписать имя.\nЕсли ничего подходящего нет, смените пароль Wi-Fi.";
            if (g == "") return d.CustomName != "" || d.Lag.Length == 0 && d.Ports.Count == 0 ? "" : "Что это, определить не удалось.\nЧаще всего так выглядят: умная розетка или лампа, бытовая техника, камера, телефон, ноутбук с закрытым файрволом." + find;
            if (g.StartsWith("есть ")) return "Что это, неясно: у устройства есть веб-страница, её можно открыть двойным щелчком.\nЧаще всего это роутер или точка Wi-Fi, камера, принтер, аудиоплеер или радио, умная техника.";
            if (g == "роутер") return "Через этот роутер компьютер выходит в интернет.\n" + (IsProvider(d) ? "Вероятно, его выдал провайдер: такие обычно выдают с договором. " : "Роутер бывает свой и от провайдера, по сети это не видно. ")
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

    public class Settings
    {
        public string Ports = "22, 80, 443, 445, 515, 554, 3389, 5000, 5001, 8080, 9100, 62078";
        public int HostThreads = 32;
        public int DetailThreads = 8;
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
        public bool Watch;              // следить за сетью в фоне
        public string Hidden = "11";    // скрытые столбцы
        public string SshUser = "admin";
        public string ShareUrl = "";    // приёмник общей базы; пусто - не предлагать
        public int Shots = 20;          // сколько последних снимков хранить для каждой сети
        public string BaseDir = "";     // общая папка базы ответов для своих ПК
        public string LastFrom = "", LastTo = "";
        public string Window = "";      // x,y,w,h,развёрнуто
        public string Columns = "";     // ширины
        public string TabColors = "";   // свои цвета ярлычков
        public bool SpeedAfter;         // измерять скорость после каждого сканирования, а не только кнопкой
        public bool MacColon;           // MAC показывать через двоеточие, а не через тире
        public bool Quiet;              // не показывать никакие подсказки
        public string Lang = "";        // язык программы; пусто - по языку Windows
        public bool CrashAuto;          // отчёты о сбоях отправлять сами, без окна: человек согласился в окне сбоя или в меню Справка
        public bool AdminShares;        // запуск с правами администратора: про чтение папок больше не спрашивать
        public string Muted = "";       // отключённые по одной, через |
        public string Learned = "";     // о каких возможностях человеку уже рассказали
        public string Switches = "";    // запомненные свичи, слово доступа зашифровано (SwitchKey)

        static string PathName
        {
            get { return Path.Combine(Place.Dir, "settings.xml"); }
        }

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

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(PathName)) return s;
                XElement r = XDocument.Load(PathName).Root;
                foreach (FieldInfo f in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    XAttribute a = r.Attribute(f.Name);
                    if (a != null) f.SetValue(s, Convert.ChangeType(a.Value, f.FieldType, CultureInfo.InvariantCulture));
                }
                s.HostThreads = Math.Max(1, Math.Min(64, s.HostThreads));
                s.DetailThreads = Math.Max(1, Math.Min(32, s.DetailThreads));
                s.Tries = Math.Max(1, Math.Min(5, s.Tries));
                s.PingTimeout = Math.Max(200, Math.Min(10000, s.PingTimeout));
                s.PortTimeout = Math.Max(200, Math.Min(10000, s.PortTimeout));
                Shot.Keep = s.Shots = Math.Max(2, Math.Min(500, s.Shots));
                Macs.Colon = s.MacColon;
#if !LINUX
                TabColor.Text = s.TabColors;
#endif
            }
            catch (Exception) { return new Settings(); }  // испорченный файл настроек не должен мешать запуску
            return s;
        }

        public void Save()
        {
            var r = new XElement("settings");
            foreach (FieldInfo f in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                r.SetAttributeValue(f.Name, Convert.ToString(f.GetValue(this), CultureInfo.InvariantCulture));
            Store.WriteXml(PathName, new XDocument(r));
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
            if (dir != null) return;
            string at = Path.GetDirectoryName(Setup.Me), near = Path.Combine(at, "KDG_Gold_Scanner_data");
            beside = !Setup.Here && !at.StartsWith(Path.GetTempPath().TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) && CanWrite(Directory.Exists(near) ? near : at);
            dir = beside ? near : Own;
        }
        static bool CanWrite(string folder)
        {
            try { using (new FileStream(Path.Combine(folder, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.Write, FileShare.None, 8, FileOptions.DeleteOnClose)) return true; }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
        }

        /// <summary>После установки: названия и настройки из папки рядом с программой переходят в установленную, если там ещё пусто.
        /// Делает это сама программа без прав администратора.</summary>
        public static void Carry()
        {
            if (!Beside) return;
            try
            {
                string list = Path.Combine(dir, "devices.xml"), all = Path.Combine(Store.SharedDir, "devices.xml"), set = Path.Combine(dir, "settings.xml"), mine = Path.Combine(Own, "settings.xml");
                if (File.Exists(list) && File.Exists(all) && new FileInfo(all).Length == 0 && (!File.Exists(all + ".bak") || new FileInfo(all + ".bak").Length == 0)) File.WriteAllBytes(all, File.ReadAllBytes(list));
                if (File.Exists(set) && !File.Exists(mine)) { Directory.CreateDirectory(Own); File.Copy(set, mine); }
                string scans = Path.Combine(Own, "Scans");
                foreach (string f in Shot.Files()) { string to = Path.Combine(scans, Path.GetFileName(f)); Directory.CreateDirectory(scans); if (!File.Exists(to)) File.Copy(f, to); }
            }
            catch (UnauthorizedAccessException) { }      // не вышло: данные целы в папке рядом, их можно загрузить через меню Файл
            catch (IOException) { }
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
                return file = Usable(shared) && Usable(shared + ".bak") ? shared
                    : Path.Combine(Place.Dir, "devices.xml");
            }
        }

        static bool Usable(string f)
        {
            try
            {
                if (!File.Exists(f) || IsLink(SharedDir) || IsLink(f)) return false;
                using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) return true;
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
        }

        static bool IsLink(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }

        public static void WriteXml(string path, XDocument doc)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] data;
            using (var m = new MemoryStream()) { doc.Save(m); data = m.ToArray(); }   // сначала готовим целиком, потом пишем
            // В .bak уходит только читаемая прошлая версия: оборванная запись не должна затереть последнюю хорошую копию
            if (IsXml(path)) Overwrite(path + ".bak", File.ReadAllBytes(path));
            Overwrite(path, data);
        }

        static void Overwrite(string path, byte[] data)
        {
            using (var f = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
            {
                f.SetLength(0); f.Write(data, 0, data.Length); f.Flush(true);
            }
        }

        /// <summary>Файл может быть чужим (его открывают через меню): без внешних ссылок и не бесконечный.</summary>
        public static XDocument Open(string path)
        {
            using (XmlReader r = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20000000 })) return XDocument.Load(r);
        }

        static bool IsXml(string path)
        {
            try { return File.Exists(path) && new FileInfo(path).Length > 0 && Open(path).Root != null; }
            catch (XmlException) { return false; }
        }

        /// <summary>Список; если файл испорчен, берётся прошлая версия. note - что сказать человеку (или null).</summary>
        public static List<Device> LoadMain(out string note)
        {
            note = null;
            // Раньше работали без установки: список из профиля переходит в общий
            string own = Path.Combine(Place.Dir, "devices.xml");
            if (FileName != own && File.Exists(FileName) && new FileInfo(FileName).Length == 0 && !IsXml(FileName + ".bak") && File.Exists(own) && IsXml(own)) return Load(own);
            if (!File.Exists(FileName) || new FileInfo(FileName).Length == 0 && !IsXml(FileName + ".bak")) return new List<Device>();
            if (IsXml(FileName)) return Load(FileName);
            string kept = Path.Combine(Place.Dir, "devices-повреждён-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".xml");
            Directory.CreateDirectory(Path.GetDirectoryName(kept));
            File.Copy(FileName, kept);
            bool ok = IsXml(FileName + ".bak");
            note = "Список устройств повреждён. " + (ok ? "Загружена прошлая версия." : "Прошлой версии нет, список начат заново.") + "\nПовреждённый файл сохранён:\n" + kept;
            return ok ? Load(FileName + ".bak") : new List<Device>();
        }

        // Имена приходят из сети: символы, запрещённые в XML, убираем, иначе файл не сохранится
        public static string Clean(string s) { return new string((s ?? "").Where(XmlConvert.IsXmlChar).ToArray()); }
        static string Attr(XElement e, string n) { XAttribute a = e.Attribute(n); return a == null ? "" : a.Value; }

        static string Join(List<int> p) { return string.Join(", ", p.Select(x => x.ToString()).ToArray()); }

        public static void Save(string path, IEnumerable<Device> devices)
        {
            var root = new XElement("devices", new XAttribute("version", 1));
            foreach (Device d in devices.OrderBy(x => x.Ip))
                root.Add(new XElement("device",
                    new XAttribute("ip", d.IpText), new XAttribute("mac", d.Mac),
                    new XAttribute("name", Clean(d.CustomName)), new XAttribute("comment", Clean(d.Comment)), new XAttribute("place", Clean(d.Place)), new XAttribute("what", d.What), new XAttribute("brand", Clean(d.Brand)), new XAttribute("model", Clean(d.Model)),
                    new XAttribute("host", Clean(d.HostName)), new XAttribute("ports", d.PortsText),
                    new XAttribute("says", Clean(d.Says)), new XAttribute("web", Clean(d.Web)), new XAttribute("can", Clean(string.Join(",", d.Services.OrderBy(x => x).ToArray()))),
                    new XAttribute("tv", Join(d.TvPorts)), new XAttribute("odd", Join(d.Odd)), new XAttribute("ttl", d.Ttl), new XAttribute("dhcp", Clean(d.Dhcp)), new XAttribute("blue", Clean(d.BlueName)), new XAttribute("blueis", Clean(d.BlueGuess)),
                    new XAttribute("first", d.FirstSeen == DateTime.MinValue ? "" : d.FirstSeen.ToString("s", CultureInfo.InvariantCulture)), new XAttribute("visits", d.Visits), new XAttribute("shared", Clean(d.Shared)),
                    new XAttribute("seen", d.LastSeen == DateTime.MinValue ? "" : d.LastSeen.ToString("s", CultureInfo.InvariantCulture))));
            WriteXml(path, new XDocument(root));
        }

        /// <summary>Чужой список - в свой: новые устройства добавляются, названия и ответы берутся из файла, если они там есть.</summary>
        public static void Merge(List<Device> memory, List<Device> l, out int added, out int named)
        {
            added = named = 0;
            foreach (Device n in l)
            {
                List<Device> same = memory.Where(x => n.Mac != "" ? x.Mac == n.Mac : x.Mac == "" && x.Ip == n.Ip).ToList();
                if (same.Count == 0) { memory.Add(n); added++; continue; }
                if (n.CustomName == "" && n.Comment == "" && n.Place == "" && !n.Answered) continue;
                if (n.Answered) foreach (Device x in same) { x.What = n.What; x.Brand = n.Brand; x.Model = n.Model; }
                foreach (Device x in same) { if (n.CustomName != "") x.CustomName = n.CustomName; if (n.Comment != "") x.Comment = n.Comment; if (n.Place != "") x.Place = n.Place; }
                named++;
            }
        }

        public static List<Device> Load(string path)
        {
            var list = new List<Device>();
            if (!File.Exists(path)) return list;
            foreach (XElement e in Open(path).Root.Elements("device"))
            {
                uint ip;
                if (!Net.TryParse(Attr(e, "ip"), out ip)) continue;
                byte[] mac = Net.ParseMac(Attr(e, "mac"));
                var d = new Device
                {
                    Ip = ip,
                    Mac = mac == null ? "" : BitConverter.ToString(mac),
                    CustomName = Attr(e, "name"),
                    Comment = Attr(e, "comment"), Place = Attr(e, "place"), What = Attr(e, "what"), Brand = Attr(e, "brand"), Model = Attr(e, "model"),
                    HostName = Attr(e, "host"), Says = Attr(e, "says"), Web = Attr(e, "web"), Dhcp = Attr(e, "dhcp"), BlueName = Attr(e, "blue"), BlueGuess = Attr(e, "blueis"),
                    Services = new HashSet<string>(Attr(e, "can").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                };
                List<int> ports;
                if (Settings.TryPorts(Attr(e, "ports"), out ports)) d.Ports = ports;
                if (Settings.TryPorts(Attr(e, "tv"), out ports)) d.TvPorts = ports;
                if (Settings.TryPorts(Attr(e, "odd"), out ports)) d.Odd = ports;
                int.TryParse(Attr(e, "ttl"), NumberStyles.None, CultureInfo.InvariantCulture, out d.Ttl);
                DateTime t;
                if (DateTime.TryParse(Attr(e, "seen"), CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) d.LastSeen = t;
                if (DateTime.TryParse(Attr(e, "first"), CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) d.FirstSeen = t;
                d.Visits = Attr(e, "visits"); d.Shared = Attr(e, "shared");
                list.Add(d);
            }
            return list;
        }
    }

    public static class Export
    {
        static readonly string[] Head = { "Состояние", "IP", "Моё имя", "Вероятно, это", "Уверенность", "Имя в сети", "MAC", "Производитель", "Отклик", "Порты", "Общие папки", "Комментарий", "Последний раз в сети", "Впервые замечено", "Место", "Скорость", "Порт свича" };
        static string[] Cells(Device d)
        {
            return new[] { d.StateText, d.IpText, d.CustomName, Kind.Up(d.Guess), new Case(d).Level, d.HostName, Macs.Show(d.Mac), d.Vendor, d.PingText, d.PortsText, d.SharesText, d.Comment, d.SeenText, d.FirstText, d.Place, d.Speed, d.Socket };
        }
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
                sb.Append("<!DOCTYPE html>\r\n<html lang=\"ru\"><head><meta charset=\"utf-8\"><title>Устройства сети</title><style>" +
                    "body{font:13px Tahoma,sans-serif;margin:16px}table{border-collapse:collapse}th,td{border:1px solid #bbb;padding:3px 7px;text-align:left}" +
                    "th{background:#eee}.off{color:#888}</style></head><body>\r\n");
                sb.Append("<h3>Устройства сети, " + Dates.Full(DateTime.Now) + "</h3>\r\n<table><tr>");
                foreach (string h in Head) sb.Append("<th>" + WebUtility.HtmlEncode(h) + "</th>");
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
                sb.Append(string.Join(";", Head.Select(Csv).ToArray()) + "\r\n");
                foreach (Device d in devices) sb.Append(string.Join(";", Cells(d).Select(Csv).ToArray()) + "\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }
    }
}
