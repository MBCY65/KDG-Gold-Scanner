// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Советы по сети: явные ошибки и узкие места. Каждый совет - что видно, вероятная причина и что сделать.
// Только чтение: Windows рассказывает о картах этого компьютера, роутеру уходит обычный ping, эфир Wi-Fi слушается. Ничего не меняется и никуда не отправляется.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace KdgNetScanner
{
    // Данные полосы также доступны в "Советах". Закрытие полосы не удаляет их.
    internal sealed class Warnings
    {
        public const string Offline = "view.offline", Base = "view.base", Ports = "view.upnp", Risk = "view.security.";
        public List<Mapping> Rules = new List<Mapping>();
        string dismissed = "";
        static string Signature(List<Tip> items)
        {
            return string.Join("\n", items.Select(t => t.Key + ":" + t.Title));
        }
        public void Dismiss(Dictionary<string, Tip> alarms, Hints hints)
        {
            dismissed = Signature(Visible(alarms, hints));
        }
        public List<Tip> Banner(Dictionary<string, Tip> alarms, Hints hints)
        {
            var active = Visible(alarms, hints);
            if (Signature(active) == dismissed) active.Clear();
            else dismissed = "";
            return active;
        }
        public static bool Special(string key) { return key.StartsWith("view.", StringComparison.Ordinal); }

        public void Update(Dictionary<string, Tip> alarms, Adapter net, Shot completed, List<Device> devices, List<Switch> recent)
        {
            foreach (string key in alarms.Keys.Where(Special).ToArray()) alarms.Remove(key);
            if (net == null)
            {
                Rules.Clear();
                alarms[Offline] = new Tip { Key = Offline, Title = "Подключение к сети не найдено.", See = Why.Title };
                return;
            }
            string text = "", place = Baseline.Title; var who = new List<Seen>();
            try { text = Baseline.Warning(net, completed, who); if (text != "" && Baseline.Load(net).Register != "") place = RegisterDesk.Name; }
            catch (System.IO.InvalidDataException) { }
            catch (System.IO.IOException) { }
            catch (UnauthorizedAccessException) { }
            // Кто именно и где это в меню
            if (text != "") alarms[Base] = new Tip { Key = Base, Title = text, See = string.Join("; ", who.Take(3).Select(x => (x.Name != "" ? x.Name : x.Host != "" ? x.Host : Lang.T(x.Kind)) + ", " + x.IpText).ToArray()) + (who.Count > 3 ? "..." : ""),
                Do = Lang.T("Инструменты") + " - " + Lang.T(place) };
            foreach (Mapping rule in Rules)
            {
                string key = Ports + "." + rule.Protocol + "." + rule.Outside;
                alarms[key] = new Tip { Key = key, Title = Lang.T(Igd.Title) + " - " + rule.Show(devices).Split('\n')[0],
                    See = "Внешний порт -> устройство. Доступ извне не проверялся.", Do = Igd.Title };
            }
            foreach (Finding f in Security.All(devices, recent).Where(x => x.Important))
            {
                string key = Risk + f.Device.IpText + "." + f.Port + "." + f.Category;
                alarms[key] = new Tip { Key = key, Title = Security.DeviceTarget(f.Device, f.Port) + " - " + f.Problem,
                    See = f.Risk, Do = f.Advice, When = f.When };
            }
        }

        public static List<Tip> Visible(Dictionary<string, Tip> alarms, Hints hints)
        {
            return alarms.Values.Where(t => !hints.Off(t.Key) && (!alarms.ContainsKey(Offline) || t.Key == Offline))
                .OrderBy(t => t.Key == Offline ? 0 : t.Key.StartsWith(Risk) ? 1 : t.Key.StartsWith(Ports) ? 2 : t.Key == Base ? 4 : 3)
                .ThenByDescending(t => t.When).ToList();
        }

        public static string More(int count)
        {
            return Lang.F("Ещё {0} {0|замечание|замечания|замечаний}", count);
        }
    }

    public enum Weight { Bad, Better, Note, New }

    public class Tip
    {
        public string Key = "", Title = "", See = "", Why = "", Do = "", Learn = "", Who = ""; public Weight Weight; public DateTime When;
        public static readonly string[] Words = { "Ошибка", "Можно улучшить", "К сведению", "Вы могли не знать" };
        public string Text { get { return Title + "\n\nЧто видно: " + See + (Why == "" ? "" : "\nВероятная причина: " + Why) + (Do == "" ? "" : "\nЧто сделать: " + Do); } }
    }

    /// <summary>Подключение этого компьютера к Wi-Fi.</summary>
    public class WifiLink
    {
        public string Ssid = "";
        public ulong Mac;
        // Качество в процентах, скорость в Мбит/с, Rssi в дБм при NoDbm = false.
        public int Quality, Down, Up, Rssi, Mhz;
        public bool NoDbm;
    }

    /// <summary>Всё, что известно о сети; советы считаются только отсюда, поэтому их можно проверить на придуманных данных.</summary>
    public class Facts
    {
        public Func<bool> Same = () => true;      // мы всё ещё в той сети, о которой эти сведения
        public List<Device> Gear = new List<Device>(), Talk = new List<Device>();      // оборудование, похожее на свичи, пока ни один не подключён; Talk - ответившие на SNMP
        /// <summary>Вызывать не из потока окна, до двух секунд. Слово доступа не нужно.</summary>
        public void AskGear(Func<bool> stop)
        {
            List<Device> l = Gear.Where(d => SwitchKey.Near(d.Ip)).Take(32).ToList(); HashSet<uint> yes = SwitchPorts.Speak(l, stop);
            Talk = l.Where(d => yes.Contains(d.Ip)).ToList();
        }
        public List<Nic> Cards = new List<Nic>(); public WifiLink Wifi; public List<Bss> Air; public string Own = "", AirWhy = "";
        public uint Router; public double[] Ping; public int Sent;      // Ping - ответы роутера по возрастанию, null - не спрашивали
        public List<Device> Devices = new List<Device>(); public uint From, To; public List<Tip> Alarms = new List<Tip>(); public List<Switch> Switches = new List<Switch>(); public Func<Func<bool>, List<Switch>> Reread;
    }

    public static partial class Advice
    {
        public static string Rate(long mbit) { return mbit >= 1000 ? (mbit / 1000.0).ToString("0.#", CultureInfo.GetCultureInfo("ru-RU")) + " Гбит/с" : mbit + " Мбит/с"; }

        // ---------- правила ----------
        public static List<Tip> Of(Facts f)
        {
            var l = new List<Tip>(f.Alarms);
            Action<Weight, string, string, string, string, string> add = (w, key, title, see, why, todo) => l.Add(new Tip { Weight = w, Key = key, Title = title, See = see, Why = why, Do = todo });
            foreach (Nic c in f.Cards)
            {
                string card = "карта \"" + c.Name + "\"";
                if (c.Ip >> 16 == 0xA9FE && !f.Cards.Any(x => x.Gateway != 0))
                    add(Weight.Bad, "noip" + c.Name, "Компьютер не получил адрес от роутера", card + " подключена, но адрес у неё временный: " + Net.ToText(c.Ip) + ". Такой компьютер назначает себе сам, когда раздатчик адресов молчит.",
                        "роутер выключен или завис, кабель включён не в тот порт, или в роутере отключена раздача адресов (DHCP).", "Проверьте, включён ли роутер, и перезапустите его. Если не помогло, переставьте кабель в другой порт роутера.");
                long speed;
                var diagnosis = SpeedWhy.Card(c, f.Switches, out speed);
                if (diagnosis != null)
                    add(diagnosis.Weight, (c.Half ? "half" : "slow") + c.Name, Lang.T("Скорость") + " - " + c.Name +
                        (speed > 0 ? (c.Speed > 0 ? " - " : " - SNMP ") + Lang.T(Rate(speed)) : ""),
                        diagnosis.Reason, "", diagnosis.Step);
                if (!c.Wired) continue;
                if (c.Speed >= 1000 && c.Can > c.Speed)
                    add(Weight.Note, "more" + c.Name, "Карта умеет " + Rate(c.Can) + ", сейчас работает на " + Rate(c.Speed), "это нормальная скорость, ничего чинить не нужно.", "порт роутера или свича на том конце рассчитан на " + Rate(c.Speed) + ".",
                        "Быстрее станет, только если и свич, и второе устройство, например NAS, тоже умеют " + Rate(c.Can) + ".");
                if (c.Errors > 100 && c.Packets > 0 && c.Errors > c.Packets / 10000)
                    add(Weight.Better, "err" + c.Name, "По кабелю приходят повреждённые данные", card + ": с включения компьютера повреждённых пакетов " + c.Errors + " из " + (c.Packets + c.Errors) + ". На исправном кабеле их почти не бывает.",
                        "повреждённый кабель или плохой контакт в разъёме.", "Вставьте кабель до щелчка с обеих сторон. Не помогло - замените кабель, потом попробуйте другой порт.");
            }
            if (f.Cards.Count > 0 && f.Cards.All(c => c.Gateway == 0) && !l.Any(t => t.Key.StartsWith("noip")))
                add(Weight.Bad, "noway", "В этой сети не указан роутер", "компьютер подключён, но не знает, через какой адрес выходить в интернет (шлюз не задан).", "адрес компьютера введён вручную без шлюза, или это отдельная сеть без интернета.", "Если интернета нет, поставьте в свойствах подключения автоматическое получение адреса.");
            Nic wire = f.Cards.FirstOrDefault(c => c.Wired && c.Ip != 0), air = f.Cards.FirstOrDefault(c => !c.Wired && c.Ip != 0);
            if (wire != null && air != null && (wire.Ip & wire.Mask) == (air.Ip & air.Mask))
                add(Weight.Note, "both", "Компьютер подключён к одной сети и кабелем, и по Wi-Fi", "у кабеля адрес " + Net.ToText(wire.Ip) + ", у Wi-Fi " + Net.ToText(air.Ip) + ".", "", "Это не ошибка, но кабель быстрее и надёжнее. Если он подключён всегда, Wi-Fi на этом компьютере можно выключить.");
            Ping1(f, add, wire != null && (f.Router & wire.Mask) == (wire.Ip & wire.Mask));
            Wireless(f, add); foreach (Switch s in f.Switches) Sockets(f, s, add);
            foreach (Device d in f.Devices.Where(SpeedWhy.FromPing))
            {
                var diagnosis = SpeedWhy.PingAdvice(d.PathRate, d);
                if (diagnosis != null)
                    add(diagnosis.Weight, "slowping" + d.Ip, d.IpText + " - " + Lang.T(SpeedWhy.PingCell(d.PathRate)) +
                        " (" + Lang.T(SpeedWhy.EstimateTitle) + ")", diagnosis.Reason, "", diagnosis.Step);
            }
            List<MapItem> nas = NetMap.Build(f.Devices, MapView.Wifi, false, false, null).Items.Where(i => NetMap.Class(i.D) == "Хранилища (NAS)").ToList();
            if (nas.Count > 0)
                add(Weight.Better, "nas", "Хранилище (NAS), похоже, подключено по Wi-Fi", string.Join(", ", nas.Select(i => i.Name + " " + i.D.IpText).ToArray()) + ". Так показывает скорость ответа, изредка она ошибается.", "", "Подключите хранилище кабелем к роутеру или свичу: копирование станет быстрее и надёжнее для всех.");
            long room = (long)f.To - f.From + 1; int busy = f.Devices.Count(d => d.Online && d.Ip >= f.From && d.Ip <= f.To);
            if (room >= 200 && busy * 10 >= room * 9)
                add(Weight.Better, "full", "Свободных адресов в сети почти не осталось", "занято " + busy + " из " + room + ". Когда адреса закончатся, новые устройства не смогут подключиться.", "", "Расширьте в роутере диапазон адресов или разделите сеть на две.");
            Chances(f, l);
            return l.OrderBy(t => t.Weight).ToList();
        }

        /// <summary>Возможности, о которых человек мог не знать. Только когда в его сети есть чем воспользоваться.</summary>
        static void Chances(Facts f, List<Tip> l)
        {
            bool read = f.Switches.Count > 0, talk = f.Talk.Count > 0; if (!read && !talk && f.Gear.Count == 0) return;
            List<Device> g = talk ? f.Talk : f.Gear; Func<Device, string> name = d => (d.CustomName != "" ? d.CustomName + ", " : "") + d.IpText;
            string who = string.Join("; ", g.Take(3).Select(name).ToArray());
            if (!read)
                l.Add(new Tip { Weight = Weight.New, Key = "learnports", Learn = "ports", Who = Learn.NameOf(g[0]), Title = "Можно увидеть, что включено в каждый порт свича",
                    See = talk ? "устройство " + who + " готово рассказать о своих портах, но сканер к нему ещё не подключён." : "в сети есть сетевое оборудование: " + who + ". Если это управляемый свич, он может рассказать о своих портах.",
                    Do = (talk ? "подключите его к сканеру один раз, понадобится слово доступа: вы придумываете его сами и задаёте в настройках свича." : "один раз включите эту возможность в настройках свича и подключите его к сканеру.") + " На карте появится, какое устройство в каком порту, с какой скоростью и нет ли ошибок." });
            Device s = read ? f.Devices.FirstOrDefault(d => d.Ip == f.Switches[0].Ip) : g[0];
            l.Add(new Tip { Weight = Weight.New, Key = "learncable", Learn = "cable", Who = Learn.NameOf(s), Title = "Кабель можно проверить, не доставая его из стены",
                See = (read ? "в сети есть управляемый свич " + SwitchPorts.Title(f.Switches[0]) : "в сети есть сетевое оборудование: " + who) + ". Многие управляемые свичи умеют сами найти обрыв и показать, на каком он расстоянии.",
                Do = "если связь пропадает или скорость упала, запустите проверку кабеля на странице настроек свича." });
        }

        /// <summary>Порты управляемого свича: полудуплекс, повреждённые данные, 100 Мбит там, где это мешает.</summary>
        static void Sockets(Facts f, Switch s, Action<Weight, string, string, string, string, string> add)
        {
            foreach (Port p in s.Ports.Where(x => x.Up && !x.Group && x.Macs.Count > 0))
            {
                List<MapItem> l = NetMap.Named(f.Devices.Where(d => d.Online && p.Macs.Contains(d.Mac))); if (l.Any(x => x.Kind != NetMap.Virtual)) l.RemoveAll(x => x.Kind == NetMap.Virtual);
                int total = l.Count + p.Macs.Count(x => f.Devices.All(d => !d.Online || d.Mac != x)); string who = total == 0 ? "" : l.Count == 0 ? "устройства, которые сканеру не ответили" : total == 1 ? l[0].Name : "несколько устройств", port = "порт " + p.Name + " свича " + SwitchPorts.Title(s);
                string see = port + (who == "" ? "" : ", за ним " + who) + (p.Speed > 0 ? ", " + Rate(p.Speed) : ""), key = s.Ip + p.Name;
                var endpoint = total == 1 && l.Count == 1 ? l[0].D : null;
                if (l.Count > 0 && !f.Cards.Any(n => n.Mac != "" && p.Macs.Contains(n.Mac)))
                {
                    var diagnosis = SpeedWhy.Socket(endpoint, s, p);
                    if (diagnosis != null)
                        add(diagnosis.Weight, (p.Duplex == 2 ? "porthalf" : "portslow") + key, see,
                            diagnosis.Reason, "", diagnosis.Step);
                }
                if (p.Errors > 100 && p.Packets > 0 && p.Errors > p.Packets / 10000)
                    add(Weight.Better, "porterr" + key, "Повреждённые данные: " + port + (who == "" ? "" : " (" + who + ")"), see + ". Повреждённых пакетов " + p.Errors + " с тех пор, как включён свич или обнулены счётчики. На исправном кабеле их почти не бывает.", "повреждённый кабель или плохой контакт в разъёме.", "Вставьте кабель до щелчка с обеих сторон. Не помогло - замените кабель и проверьте, растёт ли число дальше.");
            }
        }

        static void Ping1(Facts f, Action<Weight, string, string, string, string, string> add, bool wired)
        {
            // Молчащий роутер - не потери: на многих ping просто выключен
            if (f.Ping == null || f.Ping.Length < 5 || f.Sent < 20) return;
            int lost = f.Sent - f.Ping.Length; double mid = f.Ping[f.Ping.Length / 2], late = f.Ping[f.Ping.Length * 9 / 10];
            string see = "из " + f.Sent + " запросов к роутеру без ответа " + (lost == 0 ? "не осталось ни одного" : "осталось " + lost) + ", обычный отклик " + Ms(mid) + ", медленные ответы " + Ms(late) + ".";
            if (lost * 20 >= f.Sent && lost >= 2)
                add(Weight.Better, "loss", wired ? "Роутер отвечает не на все запросы" : "Связь с роутером по Wi-Fi прерывается", see,
                    wired ? "Задержки или потери уже до роутера. Возможна нагрузка на роутер." : "слабый сигнал, помехи от соседних сетей или далёкая точка Wi-Fi.",
                    wired ? "Проверьте ещё раз, когда никто ничего не качает." : "Подойдите ближе к роутеру и проверьте снова. Если стало хорошо, поможет точка Wi-Fi ближе к этому месту.");
            else if (wired ? mid >= 10 : mid >= 40)
                add(Weight.Better, "lag", "Роутер отвечает медленно", see, wired ? "Задержки или потери уже до роутера. Возможна нагрузка на роутер." : "загруженный эфир или слабый сигнал.",
                    "Проверьте ещё раз, когда никто ничего не качает." + (wired ? "" : " Если не изменилось, подойдите ближе к роутеру или перейдите на 5 ГГц."));
        }
        static string Ms(double v) { return v < 1 ? "меньше 1 мс" : v.ToString("0") + " мс"; }

        static void Wireless(Facts f, Action<Weight, string, string, string, string, string> add)
        {
            WifiLink w = f.Wifi; int weak = -100;
            Bss me = w == null || f.Air == null ? null : f.Air.Where(b => b.Mac == w.Mac && !b.NoDbm).OrderByDescending(b => b.Rssi).FirstOrDefault();
            if (w != null && (me != null || !w.NoDbm))      // сила сигнала не измерена: советов о ней не даём
            {
                int now = w.NoDbm ? me.Rssi : w.Rssi; weak = now;
                Bss near = f.Air == null ? null : f.Air.Where(b => !b.NoDbm && b.Ssid == w.Ssid && b.Mac != w.Mac && b.Rssi >= -67 && b.Rssi >= now + 12 && (me == null || b.Is5 || me.Is24) && (me == null || !b.SameRadio(me))).OrderByDescending(b => b.Rssi).FirstOrDefault();
                Bss five = me == null || !me.Is24 ? null : f.Air.Where(b => !b.NoDbm && b.Ssid == w.Ssid && b.Is5 && b.Rssi >= -67).OrderByDescending(b => b.Rssi).FirstOrDefault();
                string see = "сеть \"" + w.Ssid + "\", сигнал " + now + " дБм (" + w.Quality + "%), скорость " + Rate(w.Down) + ".";
                if (near != null && now < -67)
                    add(Weight.Better, "roam", "Компьютер держится за дальнюю точку Wi-Fi", see + " Рядом слышна другая точка этой же сети, сильнее: " + near.Rssi + " дБм, канал " + near.Channel + ".", "устройство подключилось к дальней точке и само не переходит на ближнюю.", "Выключите и включите Wi-Fi на компьютере: он выберет ближнюю точку.");
                else if (now < -72)
                    add(Weight.Better, "weak", "Слабый сигнал Wi-Fi", see, "роутер далеко, или по пути толстые стены и металл.", "Поставьте роутер выше и ближе к середине жилья. Для дальних комнат нужна ещё одна точка Wi-Fi, лучше всего подключённая кабелем. Если компьютер стоит на месте, проще провести кабель к нему.");
                else if (five != null)
                    add(Weight.Better, "five", "Компьютер на 2,4 ГГц, хотя рядом есть 5 ГГц", see + " Эта же сеть на 5 ГГц слышна хорошо: " + five.Rssi + " дБм.", "", "Переключитесь на 5 ГГц: там обычно намного быстрее и меньше помех. Выключите и включите Wi-Fi, а если не поможет, в свойствах карты Wi-Fi в Диспетчере устройств выберите предпочитаемый диапазон 5 ГГц.");
            }
            if (f.Air == null || f.Own == "") return;
            string s = Air.Advise(f.Air.Select(b => b.Copy()).ToList(), f.Own);
            if (s.Contains("переключите") || s.Contains("Ширину канала"))
                add(Weight.Better, "chan", "Wi-Fi можно перевести на более свободный канал", "эфир вокруг сети \"" + f.Own + "\", каким его слышит этот компьютер.", "соседние сети работают на тех же каналах.", "В настройках роутера или точки доступа:\n" + s.Replace("\r\n", "\n"));
        }

        /// <summary>Что проверено и что проверить не удалось.</summary>
        public static string Scope(Facts f)
        {
            var t = new List<string>();
            foreach (Nic c in f.Cards) t.Add((c.Wired ? "Кабель, " : "Wi-Fi, ") + "карта \"" + c.Name + "\"" + (c.Speed > 0 ? ": " + Rate(c.Speed) : "") + (c.Wired ? ", повреждённых пакетов " + c.Errors : "") + ".");
            t.Add(f.Router == 0 ? "Роутер не найден, связь с ним не проверялась." : f.Ping == null || f.Ping.Length < 5 ? "Роутер " + Net.ToText(f.Router) + " на ping не отвечает, у многих роутеров это обычная настройка. Качество связи с ним не измерено."
                : "Роутер " + Net.ToText(f.Router) + ": ответил " + f.Ping.Length + " раз из " + f.Sent + ".");
            t.Add(f.Air == null ? ("Эфир Wi-Fi не проверен. " + f.AirWhy.Replace("Проверить каналы", "Проверить снова")).Trim() : f.Own == "" ? "Эфир Wi-Fi: какая сеть ваша, понять не удалось. Выберите её на вкладке \"Wi-Fi\", кнопка \"Проверить каналы\"." : "Эфир Wi-Fi: каналы сети \"" + f.Own + "\".");
            t.Add(f.Devices.Any(d => d.Online) ? "Список устройств: два устройства на одном адресе, второй раздатчик адресов, хранилища на Wi-Fi, свободные адреса." : "Список устройств пуст: сначала просканируйте сеть, тогда советов может быть больше.");
            foreach (Switch s in f.Switches) t.Add("Свич " + SwitchPorts.Title(s) + ": портов " + s.Ports.Count(p => !p.Group) + ", подключено " + s.Ports.Count(p => p.Up && !p.Group) + ", прочитаны в " + Dates.Time(s.When) + ".");
            if (f.Devices.Any(d => SpeedWhy.FromPing(d) && !SpeedWhy.ReplyOnly(d)))
                t.Add(Lang.T(SpeedWhy.PathInfo) + " " + Lang.T(SpeedWhy.PortHelp));
            if (f.Devices.Any(SpeedWhy.ReplyOnly))
                t.Add(Lang.T(SpeedWhy.ReplyTitle) + " - " + Lang.T(SpeedWhy.ReplyInfo) + " " + Lang.T(SpeedWhy.PortHelp));
            else if (f.Switches.Count == 0 && !f.Devices.Any(SpeedWhy.FromPing)) t.Add("Скорость порта других устройств отсюда не видна: её знает только управляемый свич. Если он у вас есть: Карта сети, вкладка \"По портам свича\". За обычным свичом её узнать нельзя.");
            return string.Join("\n", t.ToArray()) + "\n";
        }

        /// <summary>Оборудование, похожее на свичи. Роутеры и точки Wi-Fi не в счёт.</summary>
        public static List<Device> Gear(IEnumerable<Device> devices, uint router)
        {
            return devices.Where(d => d.Online && d.Ip != 0 && d.Ip != router && NetMap.Class(d) == "Сетевое оборудование" && !Kind.IsProvider(d) && !Base.IsRouter(d.What) && d.What != "Точка Wi-Fi" && Kind.Guess(d).IndexOf("точка", StringComparison.CurrentCultureIgnoreCase) < 0 && Kind.Guess(d).IndexOf("роутер", StringComparison.CurrentCultureIgnoreCase) < 0).OrderBy(d => d.Ip).ToList();
        }

#if !LINUX
        // ---------- что знает Windows ----------
        /// <summary>Наибольшая скорость карты из её настройки "Скорость и дуплекс"; слова там на языке Windows, числа одинаковые.</summary>
        public static long Fastest(IEnumerable<KeyValuePair<string, string>> choices)
        {
            long top = 0;
            foreach (KeyValuePair<string, string> c in choices)
            {
                Match m = Regex.Match(c.Value, @"(\d+(?:[.,]\d+)?)\s*([GMГМ])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); double v = 0; int code;
                if (m.Success) v = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * ("GГgг".Contains(m.Groups[2].Value) ? 1000 : 1);
                else if (int.TryParse(c.Key, out code)) v = code == 1 || code == 2 ? 10 : code == 3 || code == 4 ? 100 : code == 5 || code == 6 ? 1000 : code == 7 ? 10000 : code >= 2500 ? code : 0;
                if (v <= 400000) top = Math.Max(top, (long)v);
            }
            return top;
        }

        static void Settings(Nic n, string id)
        {
            try
            {
                using (var all = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}"))
                    foreach (string x in all == null ? new string[0] : all.GetSubKeyNames().Where(x => x.All(char.IsDigit)).ToArray())
                        using (var key = all.OpenSubKey(x))
                        {
                            if (key == null || !string.Equals(key.GetValue("NetCfgInstanceId") as string, id, StringComparison.OrdinalIgnoreCase)) continue;
                            string set = Convert.ToString(key.GetValue("*SpeedDuplex", "0")); n.Forced = set != "" && set != "0";
                            using (var list = key.OpenSubKey(@"Ndi\Params\*SpeedDuplex\enum")) if (list != null) n.Can = Fastest(list.GetValueNames().Select(v => new KeyValuePair<string, string>(v, Convert.ToString(list.GetValue(v)))));
                            return;
                        }
            }
            catch (System.Security.SecurityException) { } catch (UnauthorizedAccessException) { } catch (System.IO.IOException) { }      // нет доступа - предел карты неизвестен, совета о нём не будет
        }

        /// <summary>Настоящие подключённые карты. Виртуальные (VPN, виртуальные машины) не считаются. Занимает до секунды, вызывать не из потока окна.</summary>
        public static List<Nic> Cards()
        {
            var speeds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var real = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); bool known = false;      // карта и её дуплекс: 1 - полу, 2 - полный
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher(@"root\StandardCimv2", "SELECT InterfaceGuid, HardwareInterface, Virtual, MediaDuplexState, ReceiveLinkSpeed FROM MSFT_NetAdapter"))
                    foreach (System.Management.ManagementBaseObject o in s.Get())
                    {
                        long bits;
                        if (long.TryParse(Convert.ToString(o["ReceiveLinkSpeed"]), out bits) && bits > 0 && bits <= 1000000000000)
                            speeds[Convert.ToString(o["InterfaceGuid"])] = bits / 1000000;
                        known = true;
                        if (o["HardwareInterface"] is bool && (bool)o["HardwareInterface"] && !(o["Virtual"] is bool && (bool)o["Virtual"])) real[Convert.ToString(o["InterfaceGuid"])] = o["MediaDuplexState"] == null ? 0 : Convert.ToInt32(o["MediaDuplexState"]);
                    }
            }
            catch (System.Management.ManagementException) { } catch (System.Runtime.InteropServices.COMException) { } catch (UnauthorizedAccessException) { }
            if (speeds.Count == 0)
            {
                try
                {
                    using (var s = new System.Management.ManagementObjectSearcher(
                        "SELECT GUID, Speed FROM Win32_NetworkAdapter WHERE NetConnectionStatus = 2"))
                        foreach (System.Management.ManagementBaseObject o in s.Get())
                        {
                            long bits;
                            if (long.TryParse(Convert.ToString(o["Speed"]), out bits) && bits > 0 && bits <= 1000000000000)
                                speeds[Convert.ToString(o["GUID"])] = bits / 1000000;
                        }
                }
                catch (System.Management.ManagementException) { }
                catch (System.Runtime.InteropServices.COMException) { }
                catch (UnauthorizedAccessException) { }
            }
            var l = new List<Nic>();
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                bool air = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, wire = ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet; int duplex = 0;
                if (ni.OperationalStatus != OperationalStatus.Up || !air && !wire || known && !real.TryGetValue(ni.Id, out duplex)) continue;
                var n = new Nic { Name = ni.Name, Model = ni.Description, Wired = wire, Half = wire && duplex == 1, Full = wire && duplex == 2, Speed = 0 };
                long reported;
                if (speeds.TryGetValue(ni.Id, out reported) && reported > 0) n.Speed = reported;
                else
                {
                    try
                    {
                        long bits = ni.Speed;
                        if (bits > 0 && bits <= 1000000000000) n.Speed = bits / 1000000;
                    }
                    catch (NetworkInformationException) { }
                }
                n.Mac = BitConverter.ToString(ni.GetPhysicalAddress().GetAddressBytes());
                if (wire) Settings(n, ni.Id);
                // Список ручных режимов может заканчиваться на 100 даже у гигабитной карты.
                n.MayBe100 = n.Can == 100 && n.Speed == 100;
                if (n.Can < 1000 || n.Can < n.Speed) n.Can = 0;
                if (wire && n.Speed == 100 && n.Can == 0 &&
                    Regex.IsMatch(n.Model, @"\b(Fast Ethernet|FE Family Controller)\b", RegexOptions.IgnoreCase))
                    n.Can = 100;
                try
                {
                    IPInterfaceProperties p = ni.GetIPProperties();
                    UnicastIPAddressInformation u = p.UnicastAddresses.FirstOrDefault(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && x.IPv4Mask != null);
                    if (u != null) { n.Ip = Net.ToUint(u.Address); n.Mask = Net.ToUint(u.IPv4Mask); }
                    GatewayIPAddressInformation g = p.GatewayAddresses.FirstOrDefault(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !x.Address.Equals(System.Net.IPAddress.Any)); if (g != null) n.Gateway = Net.ToUint(g.Address);
                    IPInterfaceStatistics t = ni.GetIPStatistics(); n.Packets = t.UnicastPacketsReceived + t.NonUnicastPacketsReceived; n.Errors = t.IncomingPacketsWithErrors;
                }
                catch (NetworkInformationException) { }
                l.Add(n);
            }
            return l.OrderByDescending(n => n.Gateway != 0).ToList();
        }

#endif
        /// <summary>Около четырёх секунд. Возвращает время ответов по возрастанию.</summary>
        public static double[] Ask(uint router, int times, Func<bool> stop, out int sent)
        {
            var t = new List<double>(); sent = 0;
            using (var p = new Ping())
                for (int i = 0; i < times && !stop(); i++)
                {
                    var w = Stopwatch.StartNew(); sent++;
                    try { PingReply r = p.Send(Net.ToAddress(router), 1000); if (r.Status == IPStatus.Success) t.Add(Math.Min(w.Elapsed.TotalMilliseconds, r.RoundtripTime + 1)); else if (i >= 4 && t.Count == 0) break; }
                    catch (PingException) { if (i >= 4 && t.Count == 0) break; }
                    Thread.Sleep(Math.Max(0, 100 - (int)w.ElapsedMilliseconds));
                }
            t.Sort(); return t.ToArray();
        }
    }
}
