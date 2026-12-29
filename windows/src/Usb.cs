// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Что вставлено в USB: версия, которую умеет устройство, и скорость, на которой оно работает. Только чтение, права администратора не нужны.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace KdgNetScanner
{
    /// <summary>Одно устройство USB, как его видит порт.</summary>
    public class UsbItem
    {
        public string Name = "", What = "", Maker = "", Code = "", Serial = "", Driver = "";
        public int Bcd;                 // версия из описания устройства: 0x0200, 0x0320
        public int Speed = -1;          // 0 - 1,5 Мбит/с, 1 - 12, 2 - 480, 3 - 5 Гбит/с и выше; -1 неизвестно
        public bool Super, SuperPlus;   // работает на 5 и на 10 Гбит/с
        public bool CanSuper, CanPlus;  // умеет 5 и 10 Гбит/с
        public bool Hub, Receiver;
        public string System = "";      // как устройство называет сама система
        public string Base = "";        // как этот код назван в открытой базе usb.ids
        /// <summary>Название из базы вместо пустого или ничего не говорящего, вроде "USB Storage Device".</summary>
        public void Known(string name)
        {
            Base = name; if (name != "" && global::System.Text.RegularExpressions.Regex.IsMatch(Name, @"^((usb|mass|storage|device|disk|composite|generic|product|[\d.])[\s_-]*)*$", global::System.Text.RegularExpressions.RegexOptions.IgnoreCase | global::System.Text.RegularExpressions.RegexOptions.CultureInvariant)) Name = name;
        }
        public List<string> Roles = new List<string>();
        public string WhatText { get { return What != "" ? Lang.T(What) : string.Join(Lang.Comma, Roles.Select(Lang.T).Select((t, i) => i == 0 || Lang.Code == "de" || t.Length < 2 || char.IsUpper(t[1]) ? t : char.ToLower(t[0]) + t.Substring(1)).ToArray()); } }
        public string NameText { get { return Name == "" ? Lang.T("(без названия)") : Name; } }
        /// <summary>Вставлено туда, где работает медленнее, чем умеет.</summary>
        public bool Slow { get { return Speed >= 0 && (CanPlus && !SuperPlus || CanSuper && !Super); } }
        /// <summary>Номер версии устройство сообщает само; в старом порту устройство USB 3 называет себя 2.1, поэтому там пишем только то, что известно.</summary>
        public string Version { get { return CanPlus && !Super ? "3.1 или новее" : CanSuper && !Super ? "3.0 или новее" : Bcd <= 0 ? "" : (Bcd >> 8) + "." + (Bcd >> 4 & 15); } }
        public string Rate { get { return SuperPlus ? "10 Гбит/с или больше" : Super ? "5 Гбит/с" : Speed == 2 ? "480 Мбит/с" : Speed == 1 ? "12 Мбит/с" : Speed == 0 ? "1,5 Мбит/с" : ""; } }
        public string RateText { get { return Rate + (Slow ? ", а умеет " + (CanPlus ? "10 Гбит/с" : "5 Гбит/с") : ""); } }
    }

#if !LINUX      // на Linux то же самое рассказывает ядро, см. Card.cs
    public static class UsbTree
    {
        static readonly Guid HubFace = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
        [StructLayout(LayoutKind.Sequential)] struct Face { public int Size; public Guid Cls; public int Flags; public IntPtr Res; }
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid cls, string e, IntPtr w, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid cls, int i, ref Face f);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref Face f, IntPtr data, int size, out int need, IntPtr d);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, int access, int share, IntPtr sec, int how, int flags, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, int code, byte[] i, int ni, byte[] o, int no, out int got, IntPtr ov);

        static List<string> Hubs()
        {
            var l = new List<string>(); Guid g = HubFace; IntPtr s = SetupDiGetClassDevs(ref g, null, IntPtr.Zero, 0x12); if (s == new IntPtr(-1)) return l;
            try
            {
                var f = new Face { Size = Marshal.SizeOf(typeof(Face)) };
                for (int i = 0; SetupDiEnumDeviceInterfaces(s, IntPtr.Zero, ref g, i, ref f); i++)
                {
                    int need; SetupDiGetDeviceInterfaceDetail(s, ref f, IntPtr.Zero, 0, out need, IntPtr.Zero); if (need < 8 || need > 65536) continue;
                    IntPtr p = Marshal.AllocHGlobal(need);
                    try { Marshal.WriteInt32(p, IntPtr.Size == 8 ? 8 : 6); if (SetupDiGetDeviceInterfaceDetail(s, ref f, p, need, out need, IntPtr.Zero)) l.Add(Marshal.PtrToStringUni(p + 4)); }
                    finally { Marshal.FreeHGlobal(p); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(s); }
            return l;
        }

        static int Int(byte[] b, int at) { return BitConverter.ToInt32(b, at); }

        /// <summary>Все занятые порты всех разветвителей. Ключ связи с остальными сведениями Windows - Driver.</summary>
        public static List<UsbItem> Ports()
        {
            var l = new List<UsbItem>();
            foreach (string path in Hubs())
                using (SafeFileHandle h = CreateFile(path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) continue; int got; var node = new byte[256];
                    if (!DeviceIoControl(h, 0x220408, node, node.Length, node, node.Length, out got, IntPtr.Zero) || got < 7) continue;
                    int n = node[6];      // после вида узла идёт описание разветвителя: длина, тип, число портов
                    for (int port = 1; port <= n; port++)
                    {
                        var b = new byte[35 + 30 * 12]; BitConverter.GetBytes(port).CopyTo(b, 0);
                        if (!DeviceIoControl(h, 0x220448, b, b.Length, b, b.Length, out got, IntPtr.Zero) || got < 35 || Int(b, 31) != 1) continue;      // 1 - устройство подключено и работает
                        var u = new UsbItem { Bcd = BitConverter.ToUInt16(b, 6), Code = BitConverter.ToUInt16(b, 12).ToString("X4") + ":" + BitConverter.ToUInt16(b, 14).ToString("X4"), Speed = b[23], Hub = b[24] != 0 };
                        var v = new byte[16]; BitConverter.GetBytes(port).CopyTo(v, 0); v[4] = 16; v[8] = 7;
                        if (DeviceIoControl(h, 0x22045C, v, 16, v, 16, out got, IntPtr.Zero) && got >= 16) { int f = Int(v, 12); u.Super = (f & 1) != 0; u.CanSuper = (f & 2) != 0 || u.Super; u.SuperPlus = (f & 4) != 0; u.CanPlus = (f & 8) != 0 || u.SuperPlus; }
                        else if (u.Speed >= 3) u.Super = u.CanSuper = true;      // Windows 7 второго вопроса не знает
                        var k = new byte[1024]; BitConverter.GetBytes(port).CopyTo(k, 0);
                        if (DeviceIoControl(h, 0x220420, k, k.Length, k, k.Length, out got, IntPtr.Zero) && got > 8) u.Driver = Encoding.Unicode.GetString(k, 8, Math.Min(got, k.Length) - 8).Split('\0')[0];
                        l.Add(u);
                    }
                }
            return l;
        }
    }
#endif
}
