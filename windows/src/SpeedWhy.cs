// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace KdgNetScanner
{
    // Скорость канала и оценка пути по ping - разные наблюдения.
    internal sealed class SpeedWhy
    {
        internal readonly string Reason, Step;
        internal readonly Weight Weight;
        const string Check = "Сверьте характеристики обоих портов. Переставьте или замените кабель, попробуйте другой порт свича и проверьте снова.";
        const string Unknown = "Возможности одной или обеих сторон установить не удалось.";
        const string Wifi = "Скорость Wi-Fi зависит от сигнала, помех и нагрузки на сеть.";
        const string Closer = "Подойдите ближе к роутеру и проверьте снова. Если стало хорошо, поможет точка Wi-Fi ближе к этому месту.";
        const string Auto = "Проверьте кабель, порт и автосогласование на обоих концах.";

        SpeedWhy(string reason, string step, Weight weight = Weight.Better)
        {
            Reason = reason;
            Step = step;
            Weight = weight;
        }

        internal static SpeedWhy Explain(long speed, long device, long port, bool wifi,
            bool half = false, bool forced = false, bool likely100 = false)
        {
            if (wifi) return speed > 0 && speed < 1000 ? new SpeedWhy(Wifi, Closer, Weight.Note) : null;
            if (half) return new SpeedWhy("Кабель работает в полудуплексе", Auto, Weight.Bad);
            if (speed <= 0 || speed >= 1000) return null;
            if (forced) return new SpeedWhy("На этом ПК скорость задана вручную.", Auto);
            if (speed == 100 && (device == 100 || port == 100))
                return new SpeedWhy("Предел порта - 100 Мбит/с. Это нормально, кабель менять не нужно.", "", Weight.Note);
            if (speed == 100 && device >= 1000 && port >= 1000)
                return new SpeedWhy("Обе стороны поддерживают гигабит. Скорее всего, повреждён кабель или разъём. Для гигабита нужны 4 пары, для 100 Мбит/с хватает двух.", Check);
            if (speed == 100 && device == 0 && likely100)
                return new SpeedWhy("Возможно, устройство поддерживает только 100 Мбит/с. Если это так, кабель менять не нужно.", "Сверьте скорость порта с описанием модели.", Weight.Note);
            return new SpeedWhy(Unknown, "Сверьте характеристики обоих портов и настройки автосогласования.");
        }

        // ethtool перечисляет поддерживаемые и рекламируемые режимы отдельно.
        // Удалённая сторона может рекламировать лишь часть своих режимов.
        internal static long Supported(string text, out long peer)
        {
            long own = 0;
            peer = 0;
            foreach (Match m in Regex.Matches(text, @"(?im)^\s*(Supported|Link partner advertised) link modes:[ \t]*([^\r\n]*(?:\r?\n[ \t]+\d+base[^\r\n]*)*)"))
            {
                long max = 0, rate;
                foreach (Match x in Regex.Matches(m.Groups[2].Value, @"(\d+)base", RegexOptions.IgnoreCase))
                    if (long.TryParse(x.Groups[1].Value, out rate)) max = Math.Max(max, rate);
                if (m.Groups[1].Value.StartsWith("Supported", StringComparison.OrdinalIgnoreCase)) own = max;
                else if (max >= 1000) peer = max;
            }
            return own;
        }

        // Только модели с одинаковыми медными портами. Скорость соседнего порта ничего не доказывает.
        static long Limit(string model)
        {
            if (Regex.IsMatch(model, @"\b(SG350-10|GS10[58](?:E(?:v[1-4])?)?|TL-SG10(?:05|08)D?|DS220\+|DS223j)(?![\w-])", RegexOptions.IgnoreCase)) return 1000;
            if (Regex.IsMatch(model, @"\b(TL-SF100[58]D|HL-L2370DN|HL-L5100DN|SIP-T21P E2)\b", RegexOptions.IgnoreCase)) return 100;
            return 0;
        }

        internal static SpeedWhy Card(Nic n, IEnumerable<Switch> switches)
        {
            long speed;
            return Card(n, switches, out speed);
        }

        internal static SpeedWhy Card(Nic n, IEnumerable<Switch> switches, out long speed)
        {
            speed = 0;
            if (n == null) return null;
            Switch s;
            Port p = SwitchPorts.Own(switches, n.Mac, out s);
            speed = LinkRate(n, p);
            return Local(n, s, p);
        }

        internal static long LinkRate(Nic n, Port p)
        {
            if (n != null && n.Speed > 0) return n.Speed;
            return (n == null || n.Wired) && p != null && !p.Group && p.Up ? p.Speed : 0;
        }

        static SpeedWhy Local(Nic n, Switch s, Port p)
        {
            long speed = LinkRate(n, p);
            bool match = n.Wired && p != null && !p.Group && p.Up && speed > 0 && p.Speed == speed;
            long peer = n.PeerCan >= 1000 ? n.PeerCan : match ? Limit(s.Model) : 0;
            return Explain(speed, n.Can, peer, !n.Wired, n.Half || match && p.Duplex == 2, n.Forced, n.MayBe100);
        }

        static bool Simple(string type)
        {
            return Regex.IsMatch(type, @"принтер|телефон|телевизор|МФУ|камера|радио|KVM|\bТВ\b|\bTV\b", RegexOptions.IgnoreCase);
        }

        static long DeviceLimit(Device d)
        {
            if (d.Model != "") return Limit(d.Model);
            if (d.SaysModel != "") return Limit(d.SaysModel);
            if (d.SwitchDescription != "") return Limit(d.SwitchDescription);
            int sure;
            var known = Base.Find(d, out sure);
            return sure > 0 && known != null ? Limit(known.Model) : 0;
        }

        internal static SpeedWhy Socket(Device d, Switch s, Port p)
        {
            if (p == null || !p.Up || p.Group) return null;
            string type = d == null ? "" : Kind.What(d);
            long limit = d == null ? 0 : DeviceLimit(d);
            return Explain(p.Speed, limit, Limit(s.Model), false, p.Duplex == 2, false, Simple(type));
        }

        internal const string ReplyTitle = "Ответ на ping";
        internal const string ReplyInfo = "Это скорость ответа самого устройства (его процессора), а не скорость соединения.";
        internal const string PortHelp = "Чтобы узнать скорость порта, проверьте её по SNMP на управляемом свиче или посмотрите на индикатор порта.";

        internal const string EstimateTitle = "оценка по ping";
        internal const string PathInfo = "По ping можно оценить только весь путь.";

        internal static long Estimate(double rate)
        {
            return rate >= 60 && rate <= 130 ? 100 : rate > 250 ? 1000 : 0;
        }

        internal static string PingCell(double rate)
        {
            long estimate = Estimate(rate);
            return estimate > 0 ? "≈" + Advice.Rate(estimate) : Pace.Reply(Pace.Tell(rate, 0));
        }

        // Для пробы до шлюза в диагностике известен вид устройства - роутер.
        internal static SpeedWhy PingAdvice(double rate, Device d)
        {
            if (Estimate(rate) != 100) return null;
            long limit = d == null ? 0 : DeviceLimit(d);
            string type = d == null ? "" : Kind.What(d) + " " + d.Model + " " + d.SaysModel;
            if (limit == 100 || limit == 0 && Simple(type))
                return new SpeedWhy("Это обычно сама сетевая карта устройства, кабель менять не нужно.",
                    "Если устройство поддерживает гигабит, проверьте кабель.", Weight.Note);
            if (d == null || limit >= 1000 || Regex.IsMatch(type, @"компьютер|\bПК\b|ноутбук|сервер|NAS|хранилище|точка доступа|точка Wi-Fi|роутер|маршрутизатор|коммутатор|свитч|свич", RegexOptions.IgnoreCase))
                return new SpeedWhy("Скорее всего, путь до него работает на 100 Мбит/с: кабель, разъём, переходник или порт свича.", Check);
            return new SpeedWhy(Unknown, "Сверьте характеристики обоих портов и настройки автосогласования.", Weight.Note);
        }

        static bool HasCard(Device d) { return d.LocalCard != null && d.LocalCard.Speed > 0; }

        internal static bool ShowPort(Device d) { return !HasCard(d) && d.SpeedPort != null; }

        internal static bool FromPing(Device d)
        {
            return d.Online && !d.Remote && d.PathRate > 0 && !HasCard(d) && d.SpeedPort == null;
        }

        internal static bool ReplyOnly(Device d)
        {
            return FromPing(d) && Estimate(d.PathRate) == 0;
        }

        internal static string Cell(Device d)
        {
            if (HasCard(d)) return Advice.Rate(d.LocalCard.Speed) + (d.LocalCard.Half ? ", полудуплекс" : "");
            if (ShowPort(d)) return d.SpeedPort.Rate;
            return FromPing(d) ? PingCell(d.PathRate) : "";
        }

        internal static string ReplyNote(Device d)
        {
            string note = Lang.T(FromPing(d) && !ReplyOnly(d) ? PathInfo : ReplyInfo);
            if (d.PathWifi) note += " " + Lang.T(Wifi);
            if (FromPing(d)) note += " " + Lang.T(PortHelp);
            return note;
        }

        internal static bool Clickable(Device d)
        {
            if (!d.Online || d.Speed == "") return false;
            if (HasCard(d))
                return d.LocalCard.Speed < 1000 || d.LocalCard.Wired && (d.LocalCard.Half ||
                    d.SpeedPort != null && d.SpeedPort.Speed == d.LocalCard.Speed && d.SpeedPort.Duplex == 2);
            if (FromPing(d)) return Estimate(d.PathRate) == 100;
            return ShowPort(d) && (d.SpeedPort.Speed < 1000 || d.SpeedPort.Duplex == 2);
        }

        internal static SpeedWhy Row(Device d)
        {
            if (!Clickable(d)) return null;
            if (FromPing(d)) return PingAdvice(d.PathRate, d);
            if (HasCard(d) || d.LocalCard != null && d.LocalCard.Wired)
                return Local(d.LocalCard, d.SpeedSwitch, d.SpeedPort);
            return Socket(d, d.SpeedSwitch, d.SpeedPort);
        }

        internal string Text(Device d)
        {
            string fact = Lang.T("Скорость") + " - " + Lang.T(d.Speed);
            if (FromPing(d)) fact += " (" + Lang.T(EstimateTitle) + ")";
            if (d.LocalCard != null)
            {
                fact += "  " + d.LocalCard.Model;
                if (d.LocalCard.Wired) fact += "\n" + Lang.T("Карта поддерживает") + " " +
                    (d.LocalCard.Can == 0 ? "?" : Lang.T(Advice.Rate(d.LocalCard.Can)));
            }
            else fact += "  " + d.Vendor + " " + (d.Model != "" ? d.Model : d.SaysModel);
            if (d.SpeedPort != null)
                fact += "\nSNMP - " + d.SpeedSwitch.Model + " / " + d.Socket + " - " + Lang.T(d.SocketRate) +
                    (d.SpeedPort.Duplex == 3 ? ", " + Lang.T("полный дуплекс") : "");
            if (FromPing(d) && d.PathWifi) fact += "\n" + Lang.T(Wifi);
            return fact + "\n\n" + Lang.T(Reason) + (Step == "" ? "" : "\n\n" + Lang.T(Step));
        }
    }
}
