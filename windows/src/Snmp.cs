// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Порты управляемого свича по SNMP v2c. Только чтение: в этом файле нет ни одного запроса, который что-то меняет.
// Адрес и слово доступа (community) вводит человек. Слова не подбираются, и без них ни один запрос SNMP не отправляется.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace KdgNetScanner
{
    /// <summary>Порт свича.</summary>
    public class Port
    {
        public int If; public string Name = "", Label = "", Neighbor = ""; public bool Up, Group; public long Speed, Errors, Packets; public int Duplex;      // Мбит/с; дуплекс: 2 - полу, 3 - полный
        internal string NeighborName = "", NeighborDescription = "";
        public List<string> Macs = new List<string>();
        public string Rate { get { return !Up ? "не подключён" : Speed <= 0 ? "" : Advice.Rate(Speed) + (Duplex == 2 ? ", полудуплекс" : ""); } }
    }

    /// <summary>Что рассказал свич.</summary>
    public class Switch
    {
        public uint Ip; public string Mac = "", Name = "", Model = ""; public DateTime When; public List<Port> Ports = new List<Port>();
        internal int DefaultSnmpPort;
        internal void RecordCommunity(string community, int port)
        {
            DefaultSnmpPort = community == "public" || community == "private" ? port : 0;
        }
        public Port Of(string mac) { return mac == "" ? null : Ports.FirstOrDefault(p => p.Macs.Contains(mac)); }
        /// <summary>Порт, за которым только это устройство: тогда скорость порта - скорость самого устройства.</summary>
        public Port Own(string mac) { Port p = Of(mac); return p != null && p.Macs.Count == 1 ? p : null; }
    }

    public class SnmpException : Exception { public SnmpException(string s) : base(s) { } }

    public class Snmp : IDisposable
    {
        // ---------- запись и разбор BER ----------
        public class Val
        {
            public byte Tag; public byte[] Raw = new byte[0];
            public bool Missing { get { return Tag == 5 || Tag >= 0x80 && Tag <= 0x82; } }
            public long Long { get { long v = Tag == 2 && Raw.Length > 0 && Raw[0] > 127 ? -1 : 0; foreach (byte b in Raw) v = v << 8 | b; return v; } }
            /// <summary>Текст от устройства: без управляющих знаков и не длиннее 120.</summary>
            public string Text { get { string s = new string(Encoding.UTF8.GetString(Raw).Where(c => !char.IsControl(c)).ToArray()).Trim(); return s.Length > 120 ? s.Substring(0, 120) : s; } }
            public string Mac { get { return Raw.Length == 6 ? string.Join("-", Raw.Select(b => b.ToString("X2")).ToArray()) : ""; } }
        }

        static byte[] Tlv(byte tag, params byte[][] parts)
        {
            int n = parts.Sum(p => p.Length); var o = new List<byte> { tag };
            if (n < 128) o.Add((byte)n); else if (n < 256) { o.Add(0x81); o.Add((byte)n); } else { o.Add(0x82); o.Add((byte)(n >> 8)); o.Add((byte)n); }
            foreach (byte[] p in parts) o.AddRange(p); return o.ToArray();
        }
        static byte[] Int(int v)
        {
            var b = new List<byte> { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
            while (b.Count > 1 && (b[0] == 0 && b[1] < 128 || b[0] == 255 && b[1] > 127)) b.RemoveAt(0);
            return Tlv(2, b.ToArray());
        }
        static byte[] Oid(uint[] o)
        {
            var b = new List<byte> { (byte)(o[0] * 40 + o[1]) };
            foreach (uint x in o.Skip(2)) for (int s = 28; s >= 0; s -= 7) if (s == 0 || x >> s != 0) b.Add((byte)(x >> s & 127 | (s == 0 ? 0u : 128u)));
            return Tlv(6, b.ToArray());
        }
        public static uint[] Oid(string s) { return s.Split('.').Select(x => uint.Parse(x, CultureInfo.InvariantCulture)).ToArray(); }

        class Reader
        {
            readonly byte[] b; int at; readonly int end;
            public Reader(byte[] data, int from, int to) { b = data; at = from; end = to; }
            public bool More { get { return at < end; } }
            public Reader In(byte want) { int from, n; byte t = Head(out from, out n); if (t != want) throw new FormatException(); return new Reader(b, from, from + n); }
            public Val Next() { int from, n; byte t = Head(out from, out n); var v = new Val { Tag = t, Raw = new byte[n] }; Array.Copy(b, from, v.Raw, 0, n); return v; }
            byte Head(out int from, out int n)
            {
                if (at + 2 > end) throw new FormatException();
                byte t = b[at++]; n = b[at++];
                if (n > 127) { int c = n & 127; if (c == 0 || c > 3 || at + c > end) throw new FormatException(); n = 0; while (c-- > 0) n = n << 8 | b[at++]; }
                if (n > end - at) throw new FormatException();
                from = at; at += n; return t;
            }
        }
        static uint[] ToOid(byte[] r)
        {
            if (r.Length == 0 || r.Length > 600) throw new FormatException();
            var o = new List<uint>(); uint v = 0; bool first = true;
            foreach (byte x in r)
            {
                if (v > uint.MaxValue >> 7) throw new FormatException();
                v = v << 7 | (uint)(x & 127); if (x > 127) continue;
                if (first) { uint a = Math.Min(2, v / 40); o.Add(a); o.Add(v - a * 40); first = false; } else o.Add(v);
                v = 0;
            }
            return o.ToArray();
        }

        // ---------- запросы ----------
        readonly UdpClient u = new UdpClient(AddressFamily.InterNetwork); readonly byte[] word; readonly Func<bool> stop; int id; bool met;
        public int Tries = 3, Wait = 1500;

        public Snmp(uint ip, string community, Func<bool> cancel, int port = 161) { if (!SwitchKey.Near(ip) && ip >> 24 != 127) throw new SnmpException("Адрес не из местной сети: слово доступа туда не отправляется."); word = Encoding.UTF8.GetBytes(community); stop = cancel; Through(ip); u.Connect(Net.ToAddress(ip), port); var r = new byte[4]; using (var g = RandomNumberGenerator.Create()) g.GetBytes(r); id = BitConverter.ToInt32(r, 0) & 0x3FFFFFFF; }
        // MAC свича сверен через выбранную сеть. Если такие же адреса есть и в другой, система могла бы отправить слово туда: привязываемся к той же карте
        void Through(uint ip)
        {
            List<Adapter> l = Net.Mine().Where(a => a.Contains(ip)).ToList(); if (l.Count < 2) return;
            try
            {
#if LINUX
                u.Client.SetRawSocketOption(1, 25, Encoding.ASCII.GetBytes(l[0].Name + "\0"));      // SO_BINDTODEVICE
#else
                if (l.Skip(1).Any(a => a.Ip == l[0].Ip)) throw new SocketException(10048);      // различить карты нечем
#endif
                u.Client.Bind(new IPEndPoint(Net.ToAddress(l[0].Ip), 0));
            }
            catch (SocketException) { u.Close(); throw new SnmpException("Компьютер подключён сразу к двум сетям с одинаковыми адресами. Слово доступа не отправлено, чтобы оно не попало не в ту сеть. Отключите одну из них и повторите."); }
        }
        public void Dispose() { u.Close(); }

        /// <summary>A0 - GET, A5 - GETBULK. Других запросов программа не умеет.</summary>
        List<KeyValuePair<uint[], Val>> Ask(bool bulk, int rows, params uint[][] what)
        {
            id++; byte[] q = Tlv(0x30, Int(1), Tlv(4, word), Tlv(bulk ? (byte)0xA5 : (byte)0xA0, Int(id), Int(0), Int(bulk ? rows : 0), Tlv(0x30, what.Select(o => Tlv(0x30, Oid(o), Tlv(5))).ToArray())));
            for (int i = 0; i < Tries; i++)
            {
                if (stop()) throw new OperationCanceledException();
                try { u.Send(q, q.Length); } catch (SocketException) { throw new SnmpException("Запрос не отправлен: нет связи с этим адресом, или его не пропускает файрвол (исходящие UDP, порт 161)."); }
                DateTime till = DateTime.UtcNow.AddMilliseconds(Wait);
                for (int left; (left = (int)(till - DateTime.UtcNow).TotalMilliseconds) > 0; )
                {
                    byte[] a;
                    try { u.Client.ReceiveTimeout = left; IPEndPoint from = null; a = u.Receive(ref from); }
                    catch (SocketException ex) { if (ex.SocketErrorCode == SocketError.ConnectionReset) throw new SnmpException("На этом устройстве SNMP выключен: оно ответило, что порт 161 закрыт."); break; }
                    try { var l = Parse(a); if (l != null) { met = true; return l; } } catch (FormatException) { }      // чужой или испорченный пакет: ждём свой
                }
            }
            if (!met && Alive()) throw new SnmpException("SNMP на свиче работает, но на этот запрос он не ответил. Проверьте слово доступа и чтобы в настройках SNMP был разрешён адрес этого компьютера.");
            throw new SnmpException(met ? "Свич перестал отвечать на середине чтения. Попробуйте ещё раз." : "Свич не ответил. Так бывает, когда SNMP на нём выключен, слово доступа другое или свич отвечает только определённым адресам. Бывает и файрвол на этом компьютере (исходящие UDP, порт 161).");
        }

        /// <summary>Отвечает ли SNMP вообще. Первый шаг версии 3 (RFC 3414, раздел 4): пустой GET без имени и слова. Работающий SNMP обычно сообщает в ответ свой номер, выключенный молчит.</summary>
        bool Alive()
        {
            byte[] none = Tlv(4), usm = Tlv(0x30, none, Int(0), Int(0), none, none, none), q = Tlv(0x30, Int(3), Tlv(0x30, Int(++id), Int(1400), Tlv(4, new byte[] { 4 }), Int(3)), Tlv(4, usm), Tlv(0x30, none, none, Tlv(0xA0, Int(id), Int(0), Int(0), Tlv(0x30))));
            for (int i = 0; i < 2; i++)
            {
                if (stop()) throw new OperationCanceledException();
                try { u.Send(q, q.Length); } catch (SocketException) { return false; }
                DateTime till = DateTime.UtcNow.AddMilliseconds(Wait);
                for (int left; (left = (int)(till - DateTime.UtcNow).TotalMilliseconds) > 0; )
                {
                    try { u.Client.ReceiveTimeout = left; IPEndPoint from = null; byte[] a = u.Receive(ref from); Reader m = new Reader(a, 0, a.Length).In(0x30); if (m.Next().Long == 3 && m.In(0x30).Next().Long == id) return true; }
                    catch (SocketException) { break; } catch (FormatException) { }
                }
            }
            return false;
        }

        List<KeyValuePair<uint[], Val>> Parse(byte[] a)
        {
            Reader m = new Reader(a, 0, a.Length).In(0x30); if (m.Next().Long != 1) return null; if (!m.Next().Raw.SequenceEqual(word)) return null;
            Reader p = m.In(0xA2); if (p.Next().Long != id) return null; long error = p.Next().Long; p.Next();
            var l = new List<KeyValuePair<uint[], Val>>(); if (error != 0) return l;
            for (Reader v = p.In(0x30); v.More; ) { Reader one = v.In(0x30); Val o = one.Next(); if (o.Tag != 6) throw new FormatException(); l.Add(new KeyValuePair<uint[], Val>(ToOid(o.Raw), one.Next())); }
            return l;
        }

        public Val Get(string oid) { var l = Ask(false, 0, Oid(oid)); return l.Count == 0 || l[0].Value.Missing ? new Val { Tag = 5 } : l[0].Value; }

        const int Most = 20000;
        /// <summary>Столбец таблицы: ключ - то, что в адресе строки после номера столбца.</summary>
        public List<KeyValuePair<uint[], Val>> Walk(string oid)
        {
            uint[] root = Oid(oid), at = root; var all = new List<KeyValuePair<uint[], Val>>();
            while (all.Count < Most)
            {
                var l = Ask(true, 25, at); if (l.Count == 0) return all;
                foreach (var x in l)
                {
                    if (x.Value.Missing || x.Key.Length <= root.Length || !x.Key.Take(root.Length).SequenceEqual(root) || !After(x.Key, at)) return all;      // столбец кончился или устройство ходит по кругу
                    at = x.Key; all.Add(new KeyValuePair<uint[], Val>(x.Key.Skip(root.Length).ToArray(), x.Value));
                }
            }
            return all;
        }
        static bool After(uint[] a, uint[] b) { for (int i = 0; i < a.Length && i < b.Length; i++) if (a[i] != b[i]) return a[i] > b[i]; return a.Length > b.Length; }
        Dictionary<int, Val> Column(string oid) { var d = new Dictionary<int, Val>(); foreach (var x in Walk(oid)) if (x.Key.Length == 1) d[(int)x.Key[0]] = x.Value; return d; }

        // ---------- свич целиком ----------
        // Номера - из RFC 2863 (порты), RFC 3635 (дуплекс, повреждённые кадры), RFC 4188 и RFC 4363 (какой MAC за каким портом), IEEE 802.1AB (соседи LLDP)
        const string IfEntry = "1.3.6.1.2.1.2.2.1.", IfX = "1.3.6.1.2.1.31.1.1.1.", Ether = "1.3.6.1.2.1.10.7.2.1.", Lldp = "1.0.8802.1.1.2.1.";

        /// <summary>Отвечает ли устройство на SNMP. Слово доступа не нужно и не отправляется.</summary>
        public static bool Speaks(uint ip, Func<bool> stop) { using (var s = new Snmp(ip, "", stop) { Wait = 800 }) return s.Alive(); }

        public static Switch Read(uint ip, string community, Func<bool> stop, int port = 161)
        {
            using (var s = new Snmp(ip, community, stop, port))
            {
                var w = new Switch { Ip = ip, When = DateTime.Now, Model = s.Get("1.3.6.1.2.1.1.1.0").Text, Name = s.Get("1.3.6.1.2.1.1.5.0").Text };
                Dictionary<int, Val> type = s.Column(IfEntry + "3"), descr = s.Column(IfEntry + "2"), state = s.Column(IfEntry + "8"), slow = s.Column(IfEntry + "5"), bad = s.Column(IfEntry + "14"),
                    name = s.Column(IfX + "1"), fast = s.Column(IfX + "15"), label = s.Column(IfX + "18"), count = s.Column(IfX + "7"), crc = s.Column(Ether + "3"), duplex = s.Column(Ether + "19");
                foreach (var t in type)
                {
                    long k = t.Value.Long; if (k != 6 && k != 62 && k != 69 && k != 117 && k != 161) continue;      // порты Ethernet и 161 - несколько портов, объединённых в один
                    var p = new Port { If = t.Key, Group = k == 161, Up = Number(state, t.Key) == 1, Duplex = (int)Number(duplex, t.Key), Label = Word(label, t.Key), Packets = Number(count, t.Key) };
                    p.Name = Word(name, t.Key); if (p.Name == "") p.Name = Word(descr, t.Key); if (p.Name == "") p.Name = t.Key.ToString();
                    p.Speed = Number(fast, t.Key); if (p.Speed == 0) p.Speed = Number(slow, t.Key) / 1000000;
                    p.Errors = crc.ContainsKey(t.Key) ? Number(crc, t.Key) : Number(bad, t.Key); w.Ports.Add(p);
                }
                if (w.Ports.Count == 0) throw new SnmpException("Устройство ответило, но о своих портах ничего не рассказало. Похоже, это не свич, или слову доступа закрыта таблица портов.");
                var at = s.Column("1.3.6.1.2.1.17.1.4.1.2").ToDictionary(x => x.Key, x => (int)x.Value.Long);      // номер порта в таблице MAC -> номер порта вообще
                List<KeyValuePair<uint[], Val>> fdb = s.Walk("1.3.6.1.2.1.17.7.1.2.2.1.2"), kind = fdb.Count > 0 ? s.Walk("1.3.6.1.2.1.17.7.1.2.2.1.3") : null;
                if (fdb.Count == 0) { fdb = s.Walk("1.3.6.1.2.1.17.4.3.1.2"); kind = s.Walk("1.3.6.1.2.1.17.4.3.1.3"); }
                var own = new HashSet<string>(kind.Where(x => x.Value.Long == 4).Select(x => MacOf(x.Key)));       // 4 - адреса самого свича
                foreach (var x in fdb)
                {
                    string mac = MacOf(x.Key); int n = (int)x.Value.Long, i; if (mac == "" || n <= 0 || own.Contains(mac)) continue;
                    if (!at.TryGetValue(n, out i)) i = n;
                    Port p = w.Ports.FirstOrDefault(q => q.If == i); if (p != null && !p.Macs.Contains(mac) && w.Of(mac) == null) p.Macs.Add(mac);
                }
                w.Mac = own.FirstOrDefault() ?? "";
                // Соседи называют себя сами: другие свичи, точки Wi-Fi, иногда телефоны и NAS
                Dictionary<int, Val> loc = s.Column(Lldp + "3.7.1.3"), about = s.Column(Lldp + "3.7.1.4"); List<KeyValuePair<uint[], Val>> who = s.Walk(Lldp + "4.1.1.9"), info = s.Walk(Lldp + "4.1.1.10");
                foreach (var x in who.Concat(info))
                {
                    if (x.Key.Length != 3 || x.Value.Text == "") continue;
                    int n = (int)x.Key[1]; string a = Word(loc, n), b = Word(about, n);
                    Port p = w.Ports.FirstOrDefault(q => a != "" && (q.Name == a || Word(descr, q.If) == a)) ?? w.Ports.FirstOrDefault(q => b != "" && (q.Name == b || Word(descr, q.If) == b)) ?? w.Ports.FirstOrDefault(q => q.If == (at.ContainsKey(n) ? at[n] : n));
                    if (p == null || p.Neighbor != "") continue;
                    p.Neighbor = x.Value.Text;
                    // sysName и sysDescr должны относиться к одной записи LLDP.
                    if (who.Contains(x))
                    {
                        var description = info.FirstOrDefault(y => y.Key.SequenceEqual(x.Key));
                        if (description.Value != null)
                        {
                            p.NeighborName = x.Value.Text;
                            p.NeighborDescription = description.Value.Text;
                        }
                    }
                }
                w.RecordCommunity(community, port);
                return w;
            }
        }
        static long Number(Dictionary<int, Val> d, int k) { Val v; return d.TryGetValue(k, out v) && v.Tag != 4 ? v.Long : 0; }
        static string Word(Dictionary<int, Val> d, int k) { Val v; return d.TryGetValue(k, out v) && v.Tag == 4 ? v.Text : ""; }
        static string MacOf(uint[] key) { return key.Length < 6 || key.Skip(key.Length - 6).Any(x => x > 255) ? "" : string.Join("-", key.Skip(key.Length - 6).Select(x => x.ToString("X2")).ToArray()); }
    }

    /// <summary>Запомненный свич: слово доступа зашифровано средствами Windows для этой учётной записи, на другом ПК и у другого человека оно не читается.</summary>
    public partial class SwitchKey
    {
        public uint Ip; public string Mac = "", Secret = "";
        static readonly byte[] Salt = Encoding.ASCII.GetBytes("KDG Gold Scanner SNMP");

#if !LINUX      // для Linux - в его проекте
        public static string Hide(string word) { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(word), Salt, DataProtectionScope.CurrentUser)); }
        /// <summary>Пусто, если прочитать нельзя.</summary>
        public string Word { get { try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Secret), Salt, DataProtectionScope.CurrentUser)); } catch (CryptographicException) { return ""; } catch (FormatException) { return ""; } } }
#endif

        public static List<SwitchKey> Parse(string s)
        {
            var l = new List<SwitchKey>();
            foreach (string x in (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = x.Split('|'); uint ip; if (p.Length == 3 && Net.TryParse(p[0], out ip)) l.Add(new SwitchKey { Ip = ip, Mac = p[1], Secret = p[2] });
            }
            return l;
        }
        public static string ToText(IEnumerable<SwitchKey> l) { return string.Join(";", l.Select(x => Net.ToText(x.Ip) + "|" + x.Mac + "|" + x.Secret).ToArray()); }

        /// <summary>Слово идёт по сети открытым текстом, поэтому только адреса домашних и офисных сетей.</summary>
        public static bool Near(uint ip) { return ip >> 24 == 10 || ip >> 20 == 0xAC1 || ip >> 16 == 0xC0A8; }
    }
}
