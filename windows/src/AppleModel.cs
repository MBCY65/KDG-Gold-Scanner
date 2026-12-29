// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Модель iPhone, iPad, Apple Watch: устройство само называет её по Bluetooth без пароля и сопряжения (служба 180A, строка 2A24).
// Это единственное место, где программа подключается по Bluetooth, и только когда человек сам нажал "Спросить модель".
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace KdgNetScanner
{
    public static class AppleModel
    {
        // Список adamawolf/3048717 (GitHub), 13.12.2026
        const string Ids = "iPhone8,1=iPhone 6s;iPhone8,2=iPhone 6s Plus;iPhone8,4=iPhone SE;iPhone9,1=iPhone 7;iPhone9,2=iPhone 7 Plus;iPhone9,3=iPhone 7;iPhone9,4=iPhone 7 Plus;iPhone10,1=iPhone 8;iPhone10,2=iPhone 8 Plus;iPhone10,3=iPhone X;iPhone10,4=iPhone 8;iPhone10,5=iPhone 8 Plus;iPhone10,6=iPhone X;iPhone11,2=iPhone XS;iPhone11,4=iPhone XS Max;iPhone11,6=iPhone XS Max;iPhone11,8=iPhone XR;iPhone12,1=iPhone 11;iPhone12,3=iPhone 11 Pro;iPhone12,5=iPhone 11 Pro Max;iPhone12,8=iPhone SE 2 поколения;iPhone13,1=iPhone 12 mini;iPhone13,2=iPhone 12;iPhone13,3=iPhone 12 Pro;iPhone13,4=iPhone 12 Pro Max;iPhone14,2=iPhone 13 Pro;iPhone14,3=iPhone 13 Pro Max;iPhone14,4=iPhone 13 mini;iPhone14,5=iPhone 13;iPhone14,6=iPhone SE 3 поколения;iPhone14,7=iPhone 14;iPhone14,8=iPhone 14 Plus;iPhone15,2=iPhone 14 Pro;iPhone15,3=iPhone 14 Pro Max;iPhone15,4=iPhone 15;iPhone15,5=iPhone 15 Plus;iPhone16,1=iPhone 15 Pro;iPhone16,2=iPhone 15 Pro Max;iPhone17,1=iPhone 16 Pro;iPhone17,2=iPhone 16 Pro Max;iPhone17,3=iPhone 16;iPhone17,4=iPhone 16 Plus;iPhone17,5=iPhone 16e;iPhone18,1=iPhone 17 Pro;iPhone18,2=iPhone 17 Pro Max;iPhone18,3=iPhone 17;iPhone18,4=iPhone Air;iPhone18,5=iPhone 17e;iPad6,3=iPad Pro (9.7 inch, WiFi);iPad6,4=iPad Pro (9.7 inch, WiFi+LTE);iPad6,7=iPad Pro (12.9 inch, WiFi);iPad6,8=iPad Pro (12.9 inch, WiFi+LTE);iPad6,11=iPad (2017);iPad6,12=iPad (2017);iPad7,1=iPad Pro 2 поколения;iPad7,2=iPad Pro 2 поколения;iPad7,3=iPad Pro 10.5-inch 2 поколения;iPad7,4=iPad Pro 10.5-inch 2 поколения;iPad7,5=iPad 6 поколения;iPad7,6=iPad 6 поколения;iPad7,11=iPad 7 поколения 10.2-inch;iPad7,12=iPad 7 поколения 10.2-inch;iPad8,1=iPad Pro 11 inch 3 поколения;iPad8,2=iPad Pro 11 inch 3 поколения (1TB, WiFi);iPad8,3=iPad Pro 11 inch 3 поколения;iPad8,4=iPad Pro 11 inch 3 поколения (1TB, WiFi+Cellular);iPad8,5=iPad Pro 12.9 inch 3 поколения;iPad8,6=iPad Pro 12.9 inch 3 поколения (1TB, WiFi);iPad8,7=iPad Pro 12.9 inch 3 поколения;iPad8,8=iPad Pro 12.9 inch 3 поколения (1TB, WiFi+Cellular);iPad8,9=iPad Pro 11 inch 4 поколения;iPad8,10=iPad Pro 11 inch 4 поколения;iPad8,11=iPad Pro 12.9 inch 4 поколения;iPad8,12=iPad Pro 12.9 inch 4 поколения;iPad11,1=iPad mini 5 поколения;iPad11,2=iPad mini 5 поколения;iPad11,3=iPad Air 3 поколения;iPad11,4=iPad Air 3 поколения;iPad11,6=iPad 8 поколения;iPad11,7=iPad 8 поколения;iPad12,1=iPad 9 поколения;iPad12,2=iPad 9 поколения;iPad14,1=iPad mini 6 поколения;iPad14,2=iPad mini 6 поколения;iPad13,1=iPad Air 4 поколения;iPad13,2=iPad Air 4 поколения;iPad13,4=iPad Pro 11 inch 5 поколения;iPad13,5=iPad Pro 11 inch 5 поколения;iPad13,6=iPad Pro 11 inch 5 поколения;iPad13,7=iPad Pro 11 inch 5 поколения;iPad13,8=iPad Pro 12.9 inch 5 поколения;iPad13,9=iPad Pro 12.9 inch 5 поколения;iPad13,10=iPad Pro 12.9 inch 5 поколения;iPad13,11=iPad Pro 12.9 inch 5 поколения;iPad13,16=iPad Air 5 поколения;iPad13,17=iPad Air 5 поколения;iPad13,18=iPad 10th Gen;iPad13,19=iPad 10th Gen;iPad14,3=iPad Pro 11 inch 4 поколения;iPad14,4=iPad Pro 11 inch 4 поколения;iPad14,5=iPad Pro 12.9 inch 6 поколения;iPad14,6=iPad Pro 12.9 inch 6 поколения;iPad14,8=iPad Air 11 inch 6 поколения;iPad14,9=iPad Air 11 inch 6 поколения;iPad14,10=iPad Air 13 inch 6 поколения;iPad14,11=iPad Air 13 inch 6 поколения;iPad15,3=iPad Air 11-inch 7 поколения;iPad15,4=iPad Air 11-inch 7 поколения;iPad15,5=iPad Air 13-inch 7 поколения;iPad15,6=iPad Air 13-inch 7 поколения;iPad15,7=iPad 11th Gen;iPad15,8=iPad 11th Gen;iPad16,1=iPad mini 7 поколения;iPad16,2=iPad mini 7 поколения;iPad16,3=iPad Pro 11 inch 5 поколения;iPad16,4=iPad Pro 11 inch 5 поколения;iPad16,5=iPad Pro 12.9 inch 7 поколения;iPad16,6=iPad Pro 12.9 inch 7 поколения;iPad16,8=iPad Air 11-inch 8 поколения;iPad16,9=iPad Air 11-inch 8 поколения;iPad16,10=iPad Air 13-inch 8 поколения;iPad16,11=iPad Air 13-inch 8 поколения;Watch3,1=Apple Watch Series 3 38 мм;Watch3,2=Apple Watch Series 3 42 мм;Watch3,3=Apple Watch Series 3 38 мм;Watch3,4=Apple Watch Series 3 42 мм;Watch4,1=Apple Watch Series 4 40 мм;Watch4,2=Apple Watch Series 4 44 мм;Watch4,3=Apple Watch Series 4 40 мм;Watch4,4=Apple Watch Series 4 44 мм;Watch5,1=Apple Watch Series 5 40 мм;Watch5,2=Apple Watch Series 5 44 мм;Watch5,3=Apple Watch Series 5 40 мм;Watch5,4=Apple Watch Series 5 44 мм;Watch5,9=Apple Watch SE 40 мм;Watch5,10=Apple Watch SE 44 мм;Watch5,11=Apple Watch SE 40 мм;Watch5,12=Apple Watch SE 44 мм;Watch6,1=Apple Watch Series 6 40 мм;Watch6,2=Apple Watch Series 6 44 мм;Watch6,3=Apple Watch Series 6 40 мм;Watch6,4=Apple Watch Series 6 44 мм;Watch6,6=Apple Watch Series 7 41 мм;Watch6,7=Apple Watch Series 7 45 мм;Watch6,8=Apple Watch Series 7 41 мм;Watch6,9=Apple Watch Series 7 45 мм;Watch6,10=Apple Watch SE 40 мм;Watch6,11=Apple Watch SE 44 мм;Watch6,12=Apple Watch SE 40 мм;Watch6,13=Apple Watch SE 44 мм;Watch6,14=Apple Watch Series 8 41 мм;Watch6,15=Apple Watch Series 8 45 мм;Watch6,16=Apple Watch Series 8 41 мм;Watch6,17=Apple Watch Series 8 45 мм;Watch6,18=Apple Watch Ultra;Watch7,1=Apple Watch Series 9 41 мм;Watch7,2=Apple Watch Series 9 45 мм;Watch7,3=Apple Watch Series 9 41 мм;Watch7,4=Apple Watch Series 9 45 мм;Watch7,5=Apple Watch Ultra 2;Watch7,8=Apple Watch Series 10 42 мм;Watch7,9=Apple Watch Series 10 46 мм;Watch7,10=Apple Watch Series 10 42 мм;Watch7,11=Apple Watch Series 10 46 мм;Watch7,12=Apple Watch Ultra 3 49 мм;Watch7,13=Apple Watch SE 3 40 мм;Watch7,14=Apple Watch SE 3 44 мм;Watch7,15=Apple Watch SE 3 40 мм;Watch7,16=Apple Watch SE 3 44 мм;Watch7,17=Apple Watch Series 11 42 мм;Watch7,18=Apple Watch Series 11 46 мм;Watch7,19=Apple Watch Series 11 42 мм;Watch7,20=Apple Watch Series 11 46 мм";
        static Dictionary<string, string> names;

        public static string Name(string id)
        {
            if (names == null) { var d = new Dictionary<string, string>(); foreach (string s in Ids.Split(';')) { int i = s.IndexOf('='); d[s.Substring(0, i)] = s.Substring(i + 1); } names = d; }
            string n; if (names.TryGetValue(id, out n)) return n; n = Library.Apple(id); return n == "" ? id : n;
        }

        static T Wait<T>(IAsyncOperation<T> o, int ms)
        {
            var e = new ManualResetEvent(false);
            o.Completed = (a, s) => e.Set();
            if (!e.WaitOne(ms)) { o.Cancel(); throw new TimeoutException(); }
            return o.GetResults();
        }

        /// <summary>Вызывать не из потока окна. Пусто - не ответило.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string Ask(ulong address)
        {
            using (BluetoothLEDevice d = Wait(BluetoothLEDevice.FromBluetoothAddressAsync(address, BluetoothAddressType.Random), 8000))
            {
                if (d == null) return "";
                GattDeviceServicesResult r = Wait(d.GetGattServicesForUuidAsync(GattServiceUuids.DeviceInformation, BluetoothCacheMode.Uncached), 20000);
                string model = "";
                foreach (GattDeviceService s in r.Services)
                    using (s)
                        foreach (GattCharacteristic c in Wait(s.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.ModelNumberString, BluetoothCacheMode.Uncached), 8000).Characteristics)
                        {
                            GattReadResult v = Wait(c.ReadValueAsync(BluetoothCacheMode.Uncached), 8000);
                            if (v.Status != GattCommunicationStatus.Success || v.Value == null || v.Value.Length > 64) continue;
                            byte[] b = new byte[v.Value.Length]; DataReader dr = DataReader.FromBuffer(v.Value);
                            for (int i = 0; i < b.Length; i++) b[i] = dr.ReadByte();
                            var t = new System.Text.StringBuilder();
                            foreach (byte x in b) if (x >= 32 && x < 127) t.Append((char)x);      // чужая строка: только обычные знаки
                            model = t.ToString().Trim();
                        }
                return model == "" ? "" : Name(model);
            }
        }
    }
}
