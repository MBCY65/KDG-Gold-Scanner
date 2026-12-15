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
        public DateTime Seen = DateTime.Now;      // когда нашли: сопоставлять с сетью могут и позже
        public string Twin = "";        // то же устройство в таблице сети
        public string AddressText { get { byte[] b = BitConverter.GetBytes(Address); return string.Join("-", Enumerable.Range(0, 6).Select(i => b[5 - i].ToString("X2")).ToArray()); } }
        public string SignalText { get { return Signal == 0 ? "" : (Signal > -60 ? "рядом" : Signal > -80 ? "недалеко" : "далеко") + " (" + Signal + " дБм)"; } }
        public string StateText { get { return Connected ? "подключено к этому ПК" : Paired ? "известно этому ПК" : ""; } }
    }

    public static partial class Bt
    {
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

        /// <summary>Около 12 секунд. Вызывать не из потока окна.</summary>
        public static List<BtItem> Scan()
        {
            var all = new Dictionary<ulong, BtItem>();
            var low = new Thread(() => { try { LowEnergy(all); } catch (Exception) { } }) { IsBackground = true };   // на старой Windows этой части нет
            low.Start();
            Classic(all);
            low.Join(15000);
            lock (all) return all.Values.OrderByDescending(x => x.Connected).ThenByDescending(x => x.Signal == 0 ? -200 : x.Signal).ToList();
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
                    if (!string.IsNullOrEmpty(d.Name)) x.Name = d.Name;
                    x.Paired = d.Authenticated != 0 || d.Remembered != 0; x.Connected = d.Connected != 0;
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
            if (m == "" && x.Guess == "") m = Library.Blue(x.Name);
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
            { 0x0087, "Garmin" }, { 0x012D, "Sony" }, { 0x038F, "Xiaomi" }, { 0x0157, "Huami (Amazfit)" }, { 0x05A7, "Sonos" }, { 0x01DA, "Logitech" }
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
        static int Weight(string g) { return g == "" ? 0 : g.EndsWith("не передают") || g == "наушники AirPods" ? 4 : g.StartsWith("наушники") ? 5 : g.StartsWith("метка или") ? 2 : g.StartsWith("техника Apple") ? 1 : 3; }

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
            if (company == 0x0006) return "компьютер с Windows";
            return "";
        }

        /// <summary>Короткие номера служб из полных.</summary>
        static List<ushort> Short(IEnumerable<string> l) { return l.Where(t => t.StartsWith("0000") && t.EndsWith("-0000-1000-8000-00805f9b34fb")).Select(t => Convert.ToUInt16(t.Substring(4, 4), 16)).ToList(); }

        /// <summary>Услышали объявление Bluetooth LE.</summary>
        static void Hear(BtItem x, int signal, string name, ushort company, byte[] data, List<ushort> ids)
        {
            x.Le = true; if (signal > -127 && signal < 20) x.Signal = signal; if (!string.IsNullOrEmpty(name)) x.Name = name; string mk;
            if (data.Length > 0) { if (Makers.TryGetValue(company, out mk)) x.Maker = mk; else if (x.Maker == "") x.Maker = Library.Firm(company); }
            string q = ByAdvert(company, data, ids); if (Weight(q) > Weight(x.Guess)) x.Guess = q; Finish(x);
        }

        // Одно и то же устройство в сети и в Bluetooth: совпало имя или соседние MAC-адреса. Имя, которое есть у двоих, не годится
        // Ответ - изменилось ли что-нибудь: тогда список надо записать заново
        public static bool Twins(List<BtItem> lastBlue, List<Device> devices)
        {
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
            w.Received += (s, e) =>
            {
                try
                {
                    ushort company = 0; byte[] data = new byte[0];
                    foreach (BluetoothLEManufacturerData m in e.Advertisement.ManufacturerData) { company = m.CompanyId; data = new byte[m.Data.Length]; DataReader dr = DataReader.FromBuffer(m.Data); for (int i = 0; i < data.Length; i++) data[i] = dr.ReadByte(); break; }
                    lock (all) Hear(Get(all, e.BluetoothAddress), e.RawSignalStrengthInDBm, e.Advertisement.LocalName, company, data, Short(e.Advertisement.ServiceUuids.Select(g => g.ToString())));
                }
                catch (Exception) { }      // одно непонятное объявление не должно прерывать поиск
            };
            w.Start();
            Thread.Sleep(11000);
            w.Stop();
        }
#endif
    }
}
