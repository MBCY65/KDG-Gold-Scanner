// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace KdgNetScanner
{
    // Только текущий запуск. Не разбираем сохранённое имя страницы как ответ службы.
    sealed class ServiceCheck
    {
        internal sealed class Certificate
        {
            public DateTime UntilUtc;
            public bool SameIssuer;
        }

        public uint Ip;
        public DateTime When;
        public int[] Ports;
        public int[] Asked;      // какие порты опрашивали в этом проходе, null - полного опроса служб не было
        public bool Paged;       // страницы входа и сертификаты прочитаны
        public DateTime Added;   // когда проверку дополнили для описи
        public readonly HashSet<int> Logins = new HashSet<int>();
        public readonly Dictionary<int, Certificate> Certificates = new Dictionary<int, Certificate>();

        public void Apply(Device d, HostResult r)
        {
            Ip = r.Ip;
            When = d.Probed;
            Ports = r.Ports.Concat(r.Odd ?? Enumerable.Empty<int>()).Distinct().OrderBy(p => p).ToArray();
            d.Check = this;
        }
    }

    sealed class Finding
    {
        public Device Device;
        public int Port;
        public DateTime When;
        public bool Important;
        public string Problem, Risk, Advice, Category;

        public override string ToString()
        {
            return (Important ? "[!] " : "[i] ") + Security.DeviceTarget(Device, Port) + "    " + When.ToString("G")
                + "\n" + Problem + "\n" + Risk + "\n" + Lang.T(Why.Do) + " - " + Advice;
        }
    }

    sealed class SecurityView
    {
        public readonly string Title;
        readonly Func<CancellationToken, Task<string>> read;

        public SecurityView(IEnumerable<Device> devices, Func<List<Switch>> recent)
        {
            Title = Security.Title;
            read = token => Task.FromResult(Security.Report(devices, recent()));
        }

        public SecurityView(IEnumerable<Device> devices, Func<Adapter> selected, Action<List<Mapping>> received = null)
        {
            Title = Igd.Title;
            read = async token =>
            {
                var igd = new Igd();
                Adapter card = selected();
                await Task.Run(() => igd.Run(card, token), token);
                token.ThrowIfCancellationRequested();
                if (received != null && card != null && NetworkData.Id(card) == NetworkData.Id(selected()))
                    received(igd.ActiveRules());
                return igd.Report(devices);
            };
        }

        public Task<string> Read(CancellationToken token) { return read(token); }
    }

    static class Security
    {
        public const string Title = "Опасные службы и сертификаты";

        internal static string Plain(string text)
        {
            var b = new StringBuilder();
            foreach (char c in text ?? "")
            {
                if (b.Length >= 100) break;
                if (char.IsSurrogate(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format) continue;
                if (char.IsControl(c) || char.IsWhiteSpace(c))
                {
                    if (b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' ');
                }
                else b.Append(c);
            }
            return b.ToString().Trim();
        }

        internal static string DeviceTarget(Device d, int port)
        {
            string address = Net.ToText(d.Ip) + ":" + port;
            string name = Plain(LocalUI.Value(d, Local.Field.CustomName, d.CustomName));
            if (name == "")
            {
                string what = Kind.What(d);
                if (!d.Told && d.SaysModel != "" && what == Kind.Guess(d)) name = Plain(d.SaysModel);
                if (name == "" && what != "") name = Plain(Lang.T(Kind.Up(what))) + (d.Doubt ? "?" : "");
                if (name == "") name = Plain(d.Says != "" ? d.Says : d.HostName);
            }
            return name == "" ? address : name + " (" + address + ")";
        }

        internal static string Target(uint ip, int port, Device d)
        {
            string name = d == null ? "" : Plain(d.CustomName != "" ? d.CustomName : d.HostName != "" ? d.HostName : d.Says);
            return Net.ToText(ip) + ":" + port + (name == "" ? "" : "  (" + name + ")");
        }

        static Finding Item(Device d, int port, DateTime when, bool important, string what, string risk, string action, string category = "service")
        {
            return new Finding { Device = d, Port = port, When = when, Important = important, Category = category,
                Problem = what, Risk = Lang.T(risk), Advice = Lang.T(action) };
        }

        internal static bool Current(Device d)
        {
            return d.Check != null && d.Check.Ip == d.Ip && d.Check.When == d.Probed;
        }

        public static IEnumerable<Finding> ForDevice(Device d, IEnumerable<Switch> recent = null)
        {
            if (Current(d))
            {
                ServiceCheck check = d.Check;
                DateTime at = check.When;
                foreach (int p in check.Ports)
                {
                    const string intercept = "Без шифрования можно перехватить пароль и данные.";
                    if (p == 23)
                        yield return Item(d, p, at, true, Lang.T("Открыт порт Telnet."), intercept, "Отключите Telnet и используйте SSH.");
                    if (p == 21)
                        yield return Item(d, p, at, false, Lang.F("Открыт порт {0}. Шифрование не проверено.", "FTP"), intercept,
                            "Используйте SFTP или требуйте TLS для FTP.");
                    if (p == 3389 || p >= 5900 && p <= 5999)
                        yield return Item(d, p, at, false, Lang.F("Открыт порт {0}. Шифрование не проверено.", p == 3389 ? "RDP" : "VNC"),
                            "Без шифрования посторонние могут видеть экран.", "Отключите удалённый доступ или разрешите его только через VPN.");
                }
                foreach (int p in check.Logins)
                    yield return Item(d, p, at, true, Lang.T("Вход с паролем по HTTP."), "Страницу входа можно подменить.",
                        "Используйте HTTPS и отключите вход по HTTP.", "login");
                foreach (var pair in check.Certificates)
                {
                    var cert = pair.Value;
                    TimeSpan left = cert.UntilUtc - at.ToUniversalTime();
                    if (left <= TimeSpan.FromDays(30))
                        yield return Item(d, pair.Key, at, true, Lang.F(left <= TimeSpan.Zero ?
                            "Сертификат HTTPS истёк {0}." : "Сертификат HTTPS истекает {0}.", cert.UntilUtc.ToLocalTime().ToString("G")),
                            "Браузер может заблокировать вход.", "Обновите сертификат.", "certificate");
                    if (cert.SameIssuer)
                        yield return Item(d, pair.Key, at, false, Lang.T("Вероятно, сертификат самоподписанный."),
                            "Браузер может не доверять устройству.", "Сверьте отпечаток сертификата на устройстве.");
                }
            }

            if (recent == null || d.Remote) yield break;
            foreach (Switch s in recent.Where(x => x.Ip == d.Ip && (x.Mac == "" || d.Mac == x.Mac) && x.DefaultSnmpPort > 0))
                yield return SnmpFinding(d, s);
        }

        static Finding SnmpFinding(Device d, Switch s)
        {
            return Item(d, s.DefaultSnmpPort, s.When, true, Lang.T("SNMP ответил со стандартным словом доступа."),
                "Посторонние могут читать данные сети.", "Смените слово доступа и ограничьте доступ по IP.", "snmp");
        }

        public static IEnumerable<Finding> All(IEnumerable<Device> devices, IEnumerable<Switch> recent)
        {
            var live = devices.Where(d => d.Online).OrderBy(d => d.Ip).ToList();
            foreach (Device d in live)
                foreach (Finding f in ForDevice(d)) yield return f;
            foreach (Switch s in recent.Where(x => x.DefaultSnmpPort > 0))
            {
                Device d = live.FirstOrDefault(x => !x.Remote && x.Ip == s.Ip && (s.Mac == "" || s.Mac == x.Mac));
                yield return SnmpFinding(d ?? new Device { Ip = s.Ip, HostName = s.Name }, s);
            }
        }

        public static bool HasImportant(IEnumerable<Device> devices, IEnumerable<Switch> recent)
        {
            return All(devices, recent).Any(f => f.Important);
        }

        public static string Report(IEnumerable<Device> devices, IEnumerable<Switch> recent)
        {
            var items = All(devices, recent).OrderByDescending(f => f.Important).ToList();
            if (items.Count == 0) return Lang.T(devices.Any(d => d.Online && Current(d)) ?
                "По имеющимся данным замечаний нет." : "Сначала выполните сканирование или нажмите F3.");
            return Lang.T("[!] Требует внимания    [i] Для сведения") + "\n\n" + string.Join("\n\n", items);
        }
    }
}
