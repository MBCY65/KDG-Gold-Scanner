// SPDX-License-Identifier: Apache-2.0
using System;

namespace KdgNetScanner
{
    internal enum DeviceShape { Computer, Laptop, Mobile, Printer, Camera, Nas, Network, Media, Home, Other }

    internal static class DeviceArt
    {
        static bool Contains(string text, params string[] words)
        {
            foreach (string word in words)
                if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static DeviceShape Shape(Device d)
        {
            string s = d.Told && d.What != "Другое" ? d.What : Kind.What(d);
            if (Contains(s, "ноутбук", "macbook", "laptop") || !d.Told && s == "компьютер Mac" && Contains(d.Says, "macbook")) return DeviceShape.Laptop;
            if (Contains(s, "смартфон", "планшет", "iphone", "ipad", "телефон")) return DeviceShape.Mobile;
            if (Contains(s, "принтер", "МФУ")) return DeviceShape.Printer;
            if (Contains(s, "камера", "видеорегистратор")) return DeviceShape.Camera;
            if (Contains(s, "NAS-хранилище", "diskstation", "readynas")) return DeviceShape.Nas;
            if (Contains(s, "роутер", "коммутатор", "свитч", "точка Wi-Fi", "точка доступа", "сетевое оборудование", "маршрутизатор")) return DeviceShape.Network;
            if (Contains(s, "телевизор", "ТВ-пристав", "Apple TV", "меди", "аудио", "колонк", "саундбар", "ресивер", "радио", "музык", "приставка", "Roku", "Chromecast", "Steam Deck", "Nintendo")) return DeviceShape.Media;
            if (Contains(s, "умн", "датчик", "термостат", "бытов", "пылесос", "холодильник", "стиральная", "сушильная", "кондиционер", "кухонная", "климатическая", "садовая", "освещение", "ворота", "IoT")) return DeviceShape.Home;
            if (Contains(s, "компьютер", "сервер", "виртуальная машина", "Raspberry")) return DeviceShape.Computer;
            return DeviceShape.Other;
        }

        // Общая сетка 16 x 16. Краска 0 - контур, 1 - корпус, 2 - блик, 3 - тень.
        public static void Draw(DeviceShape shape, Action<int, int, int, int, int> box)
        {
            switch (shape)
            {
                case DeviceShape.Computer:
                    box(0, 0, 1, 16, 11); box(1, 1, 2, 14, 8); box(2, 1, 2, 14, 2);
                    box(0, 6, 12, 4, 2); box(0, 3, 14, 10, 1);
                    break;
                case DeviceShape.Laptop:
                    box(0, 2, 2, 12, 10); box(1, 3, 3, 10, 8); box(2, 3, 3, 10, 2);
                    box(0, 0, 12, 16, 2); box(3, 1, 14, 14, 1); box(3, 6, 12, 4, 1);
                    break;
                case DeviceShape.Mobile:
                    box(0, 4, 0, 8, 16); box(0, 3, 1, 10, 14); box(1, 4, 2, 8, 11);
                    box(2, 4, 2, 8, 2); box(3, 7, 14, 2, 1);
                    break;
                case DeviceShape.Printer:
                    box(0, 3, 0, 10, 6); box(2, 4, 1, 8, 4);
                    box(0, 0, 5, 16, 7); box(1, 1, 6, 14, 4); box(3, 12, 7, 2, 1);
                    box(0, 3, 9, 10, 7); box(2, 4, 10, 8, 5); box(3, 5, 11, 6, 1); box(3, 5, 13, 5, 1);
                    break;
                case DeviceShape.Camera:
                    box(0, 2, 0, 12, 2); box(0, 1, 1, 14, 10); box(0, 3, 11, 10, 1);
                    box(1, 2, 2, 12, 8); box(3, 5, 2, 6, 8); box(3, 4, 3, 8, 6);
                    box(1, 6, 4, 4, 4); box(2, 6, 4, 2, 2);
                    box(0, 7, 12, 2, 2); box(0, 4, 14, 8, 2);
                    break;
                case DeviceShape.Nas:
                    box(0, 1, 1, 14, 14); box(3, 2, 2, 12, 11);
                    for (int x = 3; x <= 11; x += 4)
                    {
                        box(1, x, 3, 2, 9); box(2, x, 4, 2, 1); box(3, x, 10, 2, 1);
                    }
                    break;
                case DeviceShape.Network:
                    box(0, 1, 1, 2, 8); box(0, 13, 1, 2, 8);
                    box(0, 0, 8, 16, 7); box(1, 1, 9, 14, 4); box(2, 1, 9, 14, 1);
                    for (int x = 2; x <= 11; x += 3) box(3, x, 11, 2, 2);
                    break;
                case DeviceShape.Media:
                    box(0, 0, 1, 16, 12); box(1, 1, 2, 14, 10);
                    box(3, 6, 4, 2, 6); box(3, 8, 5, 2, 4); box(3, 10, 6, 2, 2);
                    box(0, 2, 13, 2, 2); box(0, 12, 13, 2, 2);
                    break;
                case DeviceShape.Home:
                    for (int i = 0; i < 4; i++) box(0, 6 - 2*i, 1 + 2*i, 4 + 4*i, 2);
                    box(0, 2, 9, 12, 6); box(1, 4, 8, 8, 6); box(1, 6, 6, 4, 2);
                    box(3, 6, 10, 4, 5); box(2, 7, 10, 2, 2);
                    break;
                default:
                    box(0, 2, 2, 12, 12); box(1, 3, 3, 10, 10); box(2, 3, 3, 10, 2);
                    for (int x = 5; x <= 11; x += 3) box(3, x - 1, 8, 2, 2);
                    break;
            }
        }
    }
}
