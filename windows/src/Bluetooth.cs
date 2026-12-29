// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Bluetooth: что слышно рядом с этим компьютером. Только слушаем и спрашиваем имя, ни к чему не подключаемся (кроме кнопки "Спросить модель", см. AppleModel.cs).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
#if !LINUX
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;
#endif

namespace KdgNetScanner
{
    public class BtItem
    {
        public ulong Address;
        public string Name = "", Maker = "", Guess = "";
        public int Signal;              // дБм; 0 = неизвестно
        public bool Paired, Connected, Le;
        public string Version = "";     // версия Bluetooth или её нижняя граница; пусто - узнать нельзя
        public DateTime Seen = DateTime.Now;      // когда нашли: сопоставлять с сетью могут и позже
        public int Battery = -1;        // заряд в процентах, если система его знает
        public DateTime Used = DateTime.MinValue;      // когда этот компьютер подключался к нему
        public string Twin = "";        // то же устройство в таблице сети
        public BtItem Copy() { return (BtItem)MemberwiseClone(); }
        public string AddressText { get { byte[] b = BitConverter.GetBytes(Address); return string.Join("-", Enumerable.Range(0, 6).Select(i => b[5 - i].ToString("X2")).ToArray()); } }
        public string SignalText { get { return Signal == 0 ? "" : (Signal > -60 ? "рядом" : Signal > -80 ? "недалеко" : "далеко") + " (" + Signal + " дБм)"; } }
        public string StateText { get { return Connected ? "подключено к этому ПК" : Paired ? "известно этому ПК" : ""; } }
    }

    public static partial class Bt
    {
        public const string Since4 = "4.0 или новее", Since5 = "5.0 или новее";
        static readonly string[] Cores = { "", "1.1", "1.2", "2.0", "2.1", "3.0", "4.0", "4.1", "4.2", "5.0", "5.1", "5.2", "5.3", "5.4", "6.0", "6.1", "6.2", "6.3", "7.0" };
        /// <summary>Номер протокола из таблицы Bluetooth SIG - версия словами. 0 и незнакомый номер - неизвестно.</summary>
        public static string Core(long lmp) { return lmp > 0 && lmp < Cores.Length ? Cores[lmp] : ""; }

#if !LINUX      // на Linux то же самое узнаём у службы BlueZ
        [StructLayout(LayoutKind.Sequential)]
        struct SysTime { public ushort Y, M, W, D, H, N, S, Ms; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DevInfo
        {
            public int Size; public ulong Address; public uint Class;
            public int Connected, Remembered, Authenticated;
            public SysTime Seen, Used;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SearchParams { public int Size, Authenticated, Remembered, Unknown, Connected, Inquiry; public byte Timeout; public IntPtr Radio; }
        [StructLayout(LayoutKind.Sequential)]
        struct RadioParams { public int Size; }

        [DllImport("bthprops.cpl", SetLastError = true)] static extern IntPtr BluetoothFindFirstRadio(ref RadioParams p, out IntPtr radio);
        [DllImport("bthprops.cpl")] static extern bool BluetoothFindRadioClose(IntPtr find);
        [DllImport("bthprops.cpl", SetLastError = true)] static extern IntPtr BluetoothFindFirstDevice(ref SearchParams p, ref DevInfo d);
        [DllImport("bthprops.cpl", SetLastError = true)] static extern bool BluetoothFindNextDevice(IntPtr find, ref DevInfo d);
        [DllImport("bthprops.cpl")] static extern bool BluetoothFindDeviceClose(IntPtr find);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        /// <summary>Есть ли на компьютере включённый Bluetooth.</summary>
        public static bool Available()
        {
            try
            {
                var p = new RadioParams { Size = Marshal.SizeOf(typeof(RadioParams)) };
                IntPtr radio, f = BluetoothFindFirstRadio(ref p, out radio);
                if (f == IntPtr.Zero) return false;
                BluetoothFindRadioClose(f); CloseHandle(radio);
                return true;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid cls, string e, IntPtr w, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInfo(IntPtr s, int i, byte[] info);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInstanceId(IntPtr s, byte[] info, System.Text.StringBuilder id, int size, IntPtr need);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);

        /// <summary>Есть ли в компьютере сам модуль, пусть и выключенный. Служебные записи Windows (BTH, SWD) не считаются.</summary>
        public static bool HasModule(IEnumerable<string> ids) { return ids.Any(id => new[] { "USB\\", "PCI\\", "ACPI\\", "UART", "SD\\", "SDIO" }.Any(id.StartsWith)); }
        public static List<string> Modules() { return Modules("e0cbf06c-cd8b-4647-bb8a-263b43f0f974"); }
        public static List<string> Modules(string deviceClass)
        {
            var l = new List<string>(); var cls = new Guid(deviceClass);
            IntPtr s = SetupDiGetClassDevs(ref cls, null, IntPtr.Zero, 2);       // 2 - только то, что сейчас в компьютере
            if (s == new IntPtr(-1)) return l;
            int size = IntPtr.Size == 8 ? 32 : 28; var info = new byte[size]; info[0] = (byte)size;
            for (int i = 0; SetupDiEnumDeviceInfo(s, i, info); i++)
            {
                var id = new System.Text.StringBuilder(512);
                if (SetupDiGetDeviceInstanceId(s, info, id, 512, IntPtr.Zero)) l.Add(id.ToString().ToUpperInvariant());
            }
            SetupDiDestroyDeviceInfoList(s);
            return l;
        }

        [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Set; public int Id; }
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDevicePropertyW(IntPtr s, byte[] info, ref PropKey key, out int type, byte[] buf, int size, IntPtr need, int flags);

        /// <summary>Версия Bluetooth модуля этого компьютера, как её записал драйвер; пусто - неизвестна.</summary>
        public static string Own()
        {
            var cls = new Guid("e0cbf06c-cd8b-4647-bb8a-263b43f0f974"); IntPtr s = SetupDiGetClassDevs(ref cls, null, IntPtr.Zero, 2); if (s == new IntPtr(-1)) return "";
            try
            {
                int size = IntPtr.Size == 8 ? 32 : 28, type; var info = new byte[size]; info[0] = (byte)size; var b = new byte[8];
                var key = new PropKey { Set = new Guid("a92f26ca-eda7-4b1d-9db2-27b68aa5a2eb"), Id = 4 };      // DEVPKEY_Bluetooth_RadioLmpVersion
                for (int i = 0; SetupDiEnumDeviceInfo(s, i, info); i++)
                    if (SetupDiGetDevicePropertyW(s, info, ref key, out type, b, b.Length, IntPtr.Zero, 0) && Core(b[0]) != "") return Core(b[0]);
                return "";
            }
            finally { SetupDiDestroyDeviceInfoList(s); }
        }

        /// <summary>Точную версию устройство называет при подключении, и Windows её запоминает. Кто к этому компьютеру не подключался, о том известна только нижняя граница.</summary>
        public static void Tell(BtItem x)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices\" + x.Address.ToString("x12")))
                { object v = k == null ? null : k.GetValue("LmpVersion"); string s = v is int ? Core((int)v) : ""; if (s != "") x.Version = s; }
            }
            catch (Exception ex) { if (!(ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)) throw; }
        }

        /// <summary>Около 12 секунд. Вызывать не из потока окна.</summary>
        public static List<BtItem> Scan()
        {
            var all = new Dictionary<ulong, BtItem>();
            var low = new Thread(() => { try { LowEnergy(all); } catch (Exception) { } }) { IsBackground = true };   // на старой Windows этой части нет
            low.Start();
            Classic(all);
            low.Join(15000);
            try { Charge(all); } catch (Exception) { }
            // Запоздалое объявление может прийти и после поиска: отдаём копии, чтобы оно не меняло уже показанное
            lock (all) return all.Values.Select(x => { x = x.Copy(); Tell(x); return x; }).OrderByDescending(x => x.Connected).ThenByDescending(x => x.Signal == 0 ? -200 : x.Signal).ToList();
        }

        /// <summary>Заряд подключённых мышей, клавиатур, наушников: Windows уже спросила его сама, читаем готовое число.</summary>
        static void Charge(Dictionary<ulong, BtItem> all)
        {
            foreach (string bus in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE", "BTHHFENUM" })
                foreach (var p in Levels(bus))
                    lock (all) { BtItem x; if (all.TryGetValue(p.Key, out x) && x.Connected) x.Battery = p.Value; }
        }
        /// <summary>Адрес Bluetooth в имени устройства Windows: DEV_AABBCCDDEEFF или ...&AABBCCDDEEFF_...</summary>
        public static ulong AddressIn(string id) { var m = System.Text.RegularExpressions.Regex.Match(id, "(?:DEV_|[&_])([0-9A-F]{12})(?![0-9A-F])", System.Text.RegularExpressions.RegexOptions.IgnoreCase); return m.Success ? Convert.ToUInt64(m.Groups[1].Value, 16) : 0; }
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW")] static extern IntPtr SetupDiGetBus(IntPtr cls, string e, IntPtr w, int flags);
        static List<KeyValuePair<ulong, int>> Levels(string bus)
        {
            var l = new List<KeyValuePair<ulong, int>>(); IntPtr s = SetupDiGetBus(IntPtr.Zero, bus, IntPtr.Zero, 6); if (s == new IntPtr(-1)) return l;
            try
            {
                int size = IntPtr.Size == 8 ? 32 : 28, type; var info = new byte[size]; info[0] = (byte)size; var b = new byte[16];
                var key = new PropKey { Set = new Guid("104ea319-6ee2-4701-bd47-8ddbf425bbe5"), Id = 2 };
                for (int i = 0; SetupDiEnumDeviceInfo(s, i, info); i++)
                {
                    var id = new System.Text.StringBuilder(512); if (!SetupDiGetDeviceInstanceId(s, info, id, 512, IntPtr.Zero)) continue;
                    ulong a = AddressIn(id.ToString()); if (a == 0 || !SetupDiGetDevicePropertyW(s, info, ref key, out type, b, b.Length, IntPtr.Zero, 0) || type != 3 || b[0] > 100) continue;
                    l.Add(new KeyValuePair<ulong, int>(a, b[0]));
                }
            }
            finally { SetupDiDestroyDeviceInfoList(s); }
            return l;
        }

        static void Classic(Dictionary<ulong, BtItem> all)
        {
            var p = new SearchParams { Size = Marshal.SizeOf(typeof(SearchParams)), Authenticated = 1, Remembered = 1, Unknown = 1, Connected = 1, Inquiry = 1, Timeout = 8 };
            var d = new DevInfo { Size = Marshal.SizeOf(typeof(DevInfo)) };
            IntPtr f = BluetoothFindFirstDevice(ref p, ref d);
            if (f == IntPtr.Zero) return;
            do
            {
                lock (all)
                {
                    BtItem x = Get(all, d.Address);
                    string own = Names.Tidy(d.Name); if (own != "") x.Name = own;
                    x.Paired = d.Authenticated != 0 || d.Remembered != 0; x.Connected = d.Connected != 0;
                    if (x.Paired && d.Used.Y > 2000) try { x.Used = new DateTime(d.Used.Y, d.Used.M, d.Used.D, d.Used.H, d.Used.N, d.Used.S, DateTimeKind.Utc).ToLocalTime(); } catch (ArgumentException) { }
                    string g = ByClass(d.Class);
                    if (g != "") x.Guess = g;
                    Finish(x);
                }
                d = new DevInfo { Size = Marshal.SizeOf(typeof(DevInfo)) };
            } while (BluetoothFindNextDevice(f, ref d));
            BluetoothFindDeviceClose(f);
        }

#endif
        static BtItem Get(Dictionary<ulong, BtItem> all, ulong a)
        {
            BtItem x;
            if (!all.TryGetValue(a, out x)) all[a] = x = new BtItem { Address = a };
            return x;
        }

        static void Finish(BtItem x)
        {
            string m = Kind.ByBlueName(x.Name);
            if (m == "" && (x.Guess == "" || x.Guess == "умное устройство" || x.Guess == "бытовая техника" || x.Guess == "пылесос или очиститель воздуха"))
            {
                string byName = Library.Blue(x.Name);
                if (Weight(byName) >= Weight(x.Guess)) m = byName;
            }
            if (m != "" && !(m.StartsWith("наушники") && x.Guess.StartsWith("наушники"))) x.Guess = m;      // "AirPods Pro 2" точнее, чем просто наушники
            if (x.Maker != "" || x.Le) return;      // у Bluetooth LE адрес обычно случайный, производителя по нему не узнать
            string v = Oui.Find(x.AddressText);
            if (!v.StartsWith("(")) x.Maker = v;
        }

        // Вид из класса устройства, который сообщает обычный Bluetooth
        public static string ByClass(uint c)
        {
            uint major = c >> 8 & 31, minor = c >> 2 & 63;
            switch (major)
            {
                case 1: return "компьютер";
                case 2: return "телефон";
                case 4:
                    if (minor == 1 || minor == 2 || minor == 6) return "наушники или гарнитура";
                    if (minor == 4) return "микрофон";
                    if (minor == 8) return "автомобиль";
                    if (minor == 9 || minor == 14 || minor == 15) return "телевизор или приставка";
                    return "колонка или аудиосистема";
                case 5: return (minor & 48) == 16 ? "клавиатура" : (minor & 48) == 32 ? "мышь" : (minor & 15) == 1 || (minor & 15) == 2 ? "игровой джойстик" : "клавиатура, мышь или пульт";
                case 6: return (minor & 32) != 0 ? "принтер" : (minor & 8) != 0 ? "камера" : "принтер, сканер или камера";
                case 7: return "часы или другое носимое";
                case 8: return "игрушка";
                case 9: return "медицинский прибор";
            }
            return "";
        }

        static readonly Dictionary<ushort, string> Makers = new Dictionary<ushort, string>
        {
            { 0x004C, "Apple" }, { 0x0006, "Microsoft" }, { 0x0075, "Samsung" }, { 0x00E0, "Google" }, { 0x009E, "Bose" }, { 0x0057, "Harman" },
            { 0x0087, "Garmin" }, { 0x012D, "Sony" }, { 0x038F, "Xiaomi" }, { 0x0157, "Huami (Amazfit)" }, { 0x05A7, "Sonos" }, { 0x01DA, "Logitech" },
            // Короткие подписи для записей C из library.txt (Bluetooth SIG).
            { 0x0014, "Mitsubishi Electric" }, { 0x003A, "Panasonic" }, { 0x00C4, "LG" }, { 0x01CF, "BSH" }, { 0x01DD, "Philips" },
            { 0x0225, "Nespresso" }, { 0x02E5, "Espressif" }, { 0x0600, "iRobot" }, { 0x06A8, "Midea" }, { 0x0705, "Electrolux" },
            { 0x07D0, "Tuya" }, { 0x086E, "Vorwerk" }, { 0x0929, "Haier" }, { 0x0A12, "Dyson" }, { 0x0BC1, "Miele" },
            { 0x0C25, "JURA" }, { 0x0C4F, "SharkNinja" }, { 0x0D23, "Gree" }, { 0x0DB2, "Whirlpool" }, { 0x0E65, "Daikin" }, { 0x10D9, "Liebherr" }
        };

        // Номера моделей наушников Apple и Beats (таблица открытой программы CAPod, 13.12.2026)
        static readonly Dictionary<int, string> Pods = new Dictionary<int, string>
        {
            { 0x0220, "AirPods 1" }, { 0x0F20, "AirPods 2" }, { 0x1320, "AirPods 3" }, { 0x1920, "AirPods 4" }, { 0x1B20, "AirPods 4 с шумоподавлением" }, { 0x3620, "AirPods 5" }, { 0x3020, "AirPods 5 (беспроводная зарядка)" },
            { 0x0E20, "AirPods Pro" }, { 0x1420, "AirPods Pro 2 (Lightning)" }, { 0x2420, "AirPods Pro 2 (USB-C)" }, { 0x2720, "AirPods Pro 3" },
            { 0x0A20, "AirPods Max (Lightning)" }, { 0x1F20, "AirPods Max (USB-C)" }, { 0x2D20, "AirPods Max 2" },
            { 0x0320, "Powerbeats 3" }, { 0x0520, "BeatsX" }, { 0x0620, "Beats Solo 3" }, { 0x0920, "Beats Studio 3" }, { 0x0B20, "Powerbeats Pro" }, { 0x0C20, "Beats Solo Pro" }, { 0x0D20, "Powerbeats 4" }, { 0x1020, "Beats Flex" },
            { 0x1120, "Beats Studio Buds" }, { 0x1220, "Beats Fit Pro" }, { 0x1620, "Beats Studio Buds+" }, { 0x1720, "Beats Studio Pro" }, { 0x1D20, "Powerbeats Pro 2" }, { 0x2520, "Beats Solo 4" }, { 0x2620, "Beats Solo Buds" }
        };

        // Apple кладёт в одно объявление несколько сообщений подряд: вид, длина, данные. Смотрим все, берём самое определённое
        static string ByApple(byte[] d)
        {
            string find = ""; bool beacon = false;
            for (int i = 0; i + 2 <= d.Length; i += 2 + d[i + 1])
            {
                int n = d[i + 1], at = i + 2;
                if (at + n > d.Length) break;
                if (d[i] == 0x07)
                {
                    string m;
                    if (n >= 3 && d[at] == 1 && Pods.TryGetValue(d[at + 1] << 8 | d[at + 2], out m)) return n == 25 ? "наушники " + m : "наушники, похоже на копию " + m;
                    return "наушники AirPods или Beats, модель не передают";
                }
                if (d[i] == 0x12 && n > 0)
                    switch (d[at] >> 4 & 3)
                    {
                        case 1: find = "метка AirTag"; break;
                        case 2: find = "метка или аксессуар с поиском Apple"; break;
                        case 3: find = "наушники AirPods"; break;
                        default: find = "техника Apple в режиме поиска"; break;
                    }
                if (d[i] == 0x02) beacon = true;
            }
            return find != "" ? find : beacon ? "радиомаячок iBeacon" : "техника Apple (iPhone, iPad, Mac, часы)";
        }

        // Одно устройство шлёт разные объявления. Точнее то, где названа модель, потом вид, потом общее слово
        static int Weight(string g)
        {
            if (g == "умное устройство") return 1;
            if (g == "бытовая техника" || g == "пылесос или очиститель воздуха") return 2;
            return g == "" ? 0 : g.EndsWith("не передают") || g == "наушники AirPods" ? 4 : g.StartsWith("наушники") ? 5 : g.StartsWith("метка или") ? 2 : g.StartsWith("техника Apple") ? 1 : 3;
        }

        // Вид из объявления Bluetooth LE: марка, данные Apple, объявленные службы (короткие номера)
        public static string ByAdvert(ushort company, byte[] data, IEnumerable<ushort> services)
        {
            foreach (ushort s in services)
                switch (s)
                {
                    case 0x180D: return "пульсометр или фитнес-браслет";
                    case 0x1812: return "клавиатура, мышь или пульт";
                    case 0x181D: case 0x181B: return "умные весы";
                    case 0x1810: return "тонометр";
                    case 0x1816: case 0x1818: case 0x1826: return "велодатчик или тренажёр";
                    case 0xFEED: return "метка для поиска вещей Tile";
                    case 0xFD5A: return "метка для поиска вещей Samsung SmartTag";
                }
            if (company == 0x004C && data.Length > 0)
                return ByApple(data);
            // Служба важнее изготовителя. Samsung, LG, Philips и Xiaomi выпускают и другие устройства.
            switch (company)
            {
                case 0x0006: return "компьютер с Windows";
                case 0x01CF: case 0x0705: case 0x086E: case 0x0929: case 0x0BC1:
                case 0x0C4F: case 0x0DB2: case 0x10D9: return "бытовая техника";
                case 0x0225: case 0x0C25: return "кухонная техника";
                case 0x0600: return "робот-пылесос";
                case 0x06A8: case 0x0D23: case 0x0E65: return "кондиционер";
                case 0x0A12: return "пылесос или очиститель воздуха";
                case 0x02E5: case 0x07D0: return "умное устройство";
            }
            return "";
        }

        /// <summary>Короткие номера служб из полных.</summary>
        static List<ushort> Short(IEnumerable<string> l) { return l.Where(t => t.StartsWith("0000") && t.EndsWith("-0000-1000-8000-00805f9b34fb")).Select(t => Convert.ToUInt16(t.Substring(4, 4), 16)).ToList(); }

        /// <summary>Услышали объявление Bluetooth LE.</summary>
        internal static void Hear(BtItem x, int signal, string name, ushort company, byte[] data, List<ushort> ids)
        {
            x.Le = true; if (signal > -127 && signal < 20) x.Signal = signal; name = Names.Tidy(name); if (name != "") x.Name = name; string mk;
            if (company != 0 || data.Length > 0) { if (Makers.TryGetValue(company, out mk)) x.Maker = mk; else if (x.Maker == "") x.Maker = Library.Firm(company); }
            string q = ByAdvert(company, data, ids); if (Weight(q) > Weight(x.Guess)) x.Guess = q; Finish(x);
        }

        // Одно и то же устройство в сети и в Bluetooth: совпало имя или соседние MAC-адреса. Имя, которое есть у двоих, не годится
        // Ответ - изменилось ли что-нибудь: тогда список надо записать заново
        public static bool Twins(List<BtItem> lastBlue, List<Device> devices)
        {
            devices = devices.Where(d => !d.Remote).ToList();
            string was = string.Join("|", devices.Select(d => d.BlueName + "/" + d.BlueGuess).ToArray());
            foreach (Device d in devices) if (d.Online) d.BlueName = d.BlueGuess = "";      // прежние догадки: сейчас этого Bluetooth рядом может уже не быть
            foreach (BtItem b in lastBlue)
            {
                b.Twin = ""; string called = b.Name == "" ? b.AddressText : b.Name;
                string n = Plain(b.Name);
                List<Device> same = n.Length < 4 ? new List<Device>() : devices.Where(d => d.Online && Plain(d.HostName) == n).ToList();
                if (same.Count == 0 && !b.Le)
                    same = devices.Where(d => { byte[] m = d.Online ? Net.ParseMac(d.Mac) : null; return m != null && !Kind.IsRandom(d.Mac) && Math.Abs((long)(m.Aggregate(0UL, (a, x) => a << 8 | x)) - (long)b.Address) <= 2; }).ToList();
                if (same.Count != 1 || lastBlue.Count(x => Plain(x.Name) == n && n != "") > 1) same.Clear();
                if (same.Count == 0) continue;
                b.Twin = same[0].IpText; same[0].BlueName = called; same[0].BlueGuess = b.Guess; same[0].BlueAt = b.Seen;
            }
            return was != string.Join("|", devices.Select(d => d.BlueName + "/" + d.BlueGuess).ToArray());
        }
        static string Plain(string s) { s = (s ?? "").Trim().ToLowerInvariant(); return s.EndsWith(".local") ? s.Substring(0, s.Length - 6) : s; }

#if !LINUX
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void LowEnergy(Dictionary<ulong, BtItem> all)
        {
            var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
            try { Far(w); } catch (Exception) { }       // Windows до 2004 длинных объявлений не знает
            w.Received += (s, e) =>
            {
                try
                {
                    ushort company = 0; byte[] data = new byte[0];
                    foreach (BluetoothLEManufacturerData m in e.Advertisement.ManufacturerData) { company = m.CompanyId; data = new byte[m.Data.Length]; DataReader dr = DataReader.FromBuffer(m.Data); for (int i = 0; i < data.Length; i++) data[i] = dr.ReadByte(); break; }
                    bool far = false; try { far = IsFar(e); } catch (Exception) { }
                    lock (all) { BtItem it = Get(all, e.BluetoothAddress); if (far) it.Version = Since5; else if (it.Version == "") it.Version = Since4; }      // такие объявления появились в 4.0, длинные - в 5.0
                    lock (all) Hear(Get(all, e.BluetoothAddress), e.RawSignalStrengthInDBm, e.Advertisement.LocalName, company, data, Short(e.Advertisement.ServiceUuids.Select(g => g.ToString())));
                }
                catch (Exception) { }      // одно непонятное объявление не должно прерывать поиск
            };
            w.Start();
            Thread.Sleep(11000);
            w.Stop();
        }
        [MethodImpl(MethodImplOptions.NoInlining)] static void Far(BluetoothLEAdvertisementWatcher w) { w.AllowExtendedAdvertisements = true; }
        [MethodImpl(MethodImplOptions.NoInlining)] static bool IsFar(BluetoothLEAdvertisementReceivedEventArgs e) { return e.AdvertisementType == BluetoothLEAdvertisementType.Extended; }
#endif
    }
}
