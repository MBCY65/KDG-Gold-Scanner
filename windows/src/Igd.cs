// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace KdgNetScanner
{
    sealed class Mapping
    {
        public int Outside, Inside;
        public uint Ip;
        public bool Enabled;
        public string Protocol, Description;

        public string Show(IEnumerable<Device> devices)
        {
            var matches = devices.Where(x => x.Ip == Ip).OrderByDescending(x => x.Online).Take(2).ToList();
            Device d = matches.Count == 0 || matches.Count == 2 && matches[0].Online == matches[1].Online ? null : matches[0];
            return Outside + "/" + Protocol + "  ->  " + Security.Target(Ip, Inside, d) + "    [" +
                Lang.T(Enabled ? "Включено" : "Выключено") + "]" + (Description == "" ? "" : "\n    \"" + Description + "\"");
        }
    }

    sealed class Igd
    {
        public const string Title = "Доступ из интернета (UPnP)";
        internal const string Search = "urn:schemas-upnp-org:device:InternetGatewayDevice:1";
        const string Service = "urn:schemas-upnp-org:service:";
        const string Action = "GetGenericPortMappingEntry";
        const string Soap = "http://schemas.xmlsoap.org/soap/envelope/";
        internal const int Limit = 128, MaxBytes = 131072;
        const int Budget = 12000;
        readonly Stopwatch clock = new Stopwatch();
        readonly List<Mapping> rules = new List<Mapping>();
        string router;
        bool incomplete, answered;

        internal sealed class Endpoint
        {
            public Uri Url;
            public string Type;
        }

        // Имя из сети не разрешаем через DNS. Обе ссылки должны вести к ответившему шлюзу.
        internal static Uri Local(string host, string path, Uri basis = null)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length > 2048 || path.Any(char.IsControl) || path.Contains("\\")) return null;
            Uri url;
            if (!(basis == null ? Uri.TryCreate(path, UriKind.Absolute, out url) : Uri.TryCreate(basis, path, out url))) return null;
            if (url.Scheme != "http" || url.HostNameType != UriHostNameType.IPv4 || url.Host != host ||
                url.UserInfo != "" || url.Fragment != "" || url.Port <= 0) return null;
            return url;
        }

        static XElement Document(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxBytes) return null;
            try
            {
                var settings = new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit,
                    MaxCharactersInDocument = MaxBytes, IgnoreComments = true, IgnoreProcessingInstructions = true };
                using (var reader = XmlReader.Create(new StringReader(text.TrimStart('\uFEFF')), settings))
                {
                    while (reader.Read()) if (reader.Depth > 40) return null;
                }
                using (var reader = XmlReader.Create(new StringReader(text.TrimStart('\uFEFF')), settings))
                    return XElement.Load(reader);
            }
            catch (XmlException) { return null; }
        }

        static XElement Child(XElement parent, string name)
        {
            if (parent == null) return null;
            var found = parent.Elements().Where(e => e.Name.LocalName == name).Take(2).ToList();
            return found.Count == 1 ? found[0] : null;
        }

        static string Value(XElement parent, string name)
        {
            XElement e = Child(parent, name);
            return e == null || e.HasElements ? "" : e.Value.Trim();
        }

        internal static IEnumerable<Endpoint> Services(string text, Uri location)
        {
            XElement root = Document(text);
            if (root == null || root.Name.LocalName != "root") yield break;
            string basis = Value(root, "URLBase");
            Uri home = basis == "" ? location : Local(location.Host, basis);
            if (home == null) yield break;
            foreach (var e in root.Descendants().Where(x => x.Name.LocalName == "service"))
            {
                string type = Value(e, "serviceType");
                if (type != Service + "WANIPConnection:1" && type != Service + "WANIPConnection:2" &&
                    type != Service + "WANPPPConnection:1") continue;
                Uri url = Local(location.Host, Value(e, "controlURL"), home);
                if (url != null) yield return new Endpoint { Url = url, Type = type };
            }
        }

        static bool Port(string value, out int port)
        {
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port > 0 && port <= 65535;
        }

        internal enum Reply { Invalid, End, Entry }
        internal static Reply Parse(string text, string type, out Mapping rule)
        {
            rule = null;
            XElement envelope = Document(text);
            if (envelope == null || envelope.Name != XName.Get("Envelope", Soap)) return Reply.Invalid;
            var body = Child(envelope, "Body");
            if (body == null || body.Name.NamespaceName != Soap || body.Elements().Count() != 1) return Reply.Invalid;
            XElement e = body.Elements().First();
            if (e.Name == XName.Get("Fault", Soap))
                return Value(Child(Child(e, "detail"), "UPnPError"), "errorCode") == "713" ? Reply.End : Reply.Invalid;
            if (e.Name != XName.Get(Action + "Response", type)) return Reply.Invalid;
            var r = new Mapping { Protocol = Value(e, "NewProtocol").ToUpperInvariant(),
                Description = Security.Plain(Value(e, "NewPortMappingDescription")) };
            string enabled = Value(e, "NewEnabled").ToLowerInvariant();
            if (enabled == "1" || enabled == "true" || enabled == "yes") r.Enabled = true;
            else if (enabled != "0" && enabled != "false" && enabled != "no") return Reply.Invalid;
            if (r.Protocol != "UDP" && r.Protocol != "TCP" ||
                !Port(Value(e, "NewExternalPort"), out r.Outside) || !Port(Value(e, "NewInternalPort"), out r.Inside) ||
                !Net.TryParse(Value(e, "NewInternalClient"), out r.Ip) || r.Ip == 0 || r.Ip >> 24 >= 224) return Reply.Invalid;
            rule = r;
            return Reply.Entry;
        }

        // SOAP Fault с кодом 713 обычно приходит с HTTP 500.
        static WebResponse Response(HttpWebRequest request)
        {
            try { return request.GetResponse(); }
            catch (WebException ex)
            {
                var error = ex.Response as HttpWebResponse;
                if (error != null && error.StatusCode == HttpStatusCode.InternalServerError) return error;
                if (ex.Response != null) ex.Response.Close();
                throw;
            }
        }

        string Read(Uri url, CancellationToken stop, string type, int index)
        {
            return Read(url, stop, type, Action, "<NewPortMappingIndex>" + index.ToString(CultureInfo.InvariantCulture) + "</NewPortMappingIndex>");
        }

        string Read(Uri url, CancellationToken stop, string type, string action, string arguments)
        {
            stop.ThrowIfCancellationRequested();
            int ms = (int)Math.Min(2200, Budget - clock.ElapsedMilliseconds);
            if (ms <= 0) return "";
            try
            {
                var q = (HttpWebRequest)WebRequest.Create(url);
                q.Proxy = null;
                q.AllowAutoRedirect = false;
                q.KeepAlive = false;
                q.Timeout = q.ReadWriteTimeout = ms;
                q.MaximumResponseHeadersLength = 16;
                using (stop.Register(q.Abort))
                using (new Timer(x => q.Abort(), null, ms, Timeout.Infinite))
                {
                    if (type != null)
                    {
                        q.Method = "POST";
                        q.ContentType = "text/xml; charset=\"utf-8\"";
                        q.Headers["SOAPAction"] = "\"" + type + "#" + action + "\"";
                        byte[] body = Encoding.UTF8.GetBytes("<s:Envelope xmlns:s=\"" + Soap +
                            "\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body><u:" + action +
                            " xmlns:u=\"" + type + "\">" + arguments + "</u:" + action + "></s:Body></s:Envelope>");
                        q.ContentLength = body.Length;
                        using (Stream s = q.GetRequestStream()) s.Write(body, 0, body.Length);
                    }
                    using (var response = (HttpWebResponse)Response(q))
                    {
                        if (response.StatusCode != HttpStatusCode.OK && (type == null || response.StatusCode != HttpStatusCode.InternalServerError)
                            || response.ContentLength > MaxBytes) return "";
                        using (Stream s = response.GetResponseStream())
                        {
                            byte[] bytes = new byte[MaxBytes + 1];
                            int total = 0, count;
                            while (total <= MaxBytes && (count = s.Read(bytes, total, bytes.Length - total)) > 0) total += count;
                            return total > MaxBytes ? "" : Encoding.UTF8.GetString(bytes, 0, total);
                        }
                    }
                }
            }
            catch (WebException) { return ""; }
            catch (ArgumentException) { return ""; }
            catch (IOException) { return ""; }
            catch (InvalidOperationException) { return ""; }
        }

        internal void Entries(string type, Func<int, string> read)
        {
            for (int i = 0; rules.Count < Limit && clock.ElapsedMilliseconds < Budget; i++)
            {
                Mapping rule;
                Reply reply = Parse(read(i), type, out rule);
                if (reply == Reply.Invalid) break;
                answered = true;
                if (reply == Reply.End) return;
                rules.Add(rule);
            }
            incomplete = true;
        }

        static bool Fits(Adapter card)
        {
            return !(card == null || card.Vpn || !card.HasGateway || card.Ip == 0 || card.Mask == 0 ||
                card.Gateway == 0 || card.Gateway >> 24 == 127 || card.Gateway >> 24 >= 224 ||
                !card.Contains(card.Gateway) || card.Service(card.Gateway) || card.Gateway == card.Ip);
        }

        public void Run(Adapter card, CancellationToken stop)
        {
            if (!Fits(card)) return;
            stop.ThrowIfCancellationRequested();
            clock.Start();
            var paths = Upnp.Discover(card.Gateway, card.Ip, Search, () => stop.IsCancellationRequested);
            Query(Net.ToText(card.Gateway), paths, (url, type, i) => Read(url, stop, type, i));
        }

        internal void Query(string host, IEnumerable<string> paths, Func<Uri, string, int, string> read)
        {
            router = host;
            foreach (string path in paths.Take(4))
            {
                if (clock.ElapsedMilliseconds >= Budget) break;
                Uri location = Local(router, path);
                if (location == null) continue;
                var endpoints = Services(read(location, null, 0), location).Take(5).ToList();
                if (endpoints.Count == 0) continue;
                if (endpoints.Count > 4) incomplete = true;
                foreach (var endpoint in endpoints.Take(4))
                    Entries(endpoint.Type, i => read(endpoint.Url, endpoint.Type, i));
                break;
            }
        }

        /// <summary>Есть ли у роутера связь с провайдером, по его словам: true, false или null - не сказал. Только чтение.</summary>
        internal static bool? Line(Adapter card, CancellationToken stop, out bool joining)
        {
            joining = false; if (!Fits(card)) return null;
            var igd = new Igd(); igd.clock.Start();
            var paths = Upnp.Discover(card.Gateway, card.Ip, Search, () => stop.IsCancellationRequested, 5);      // пятый - знак, что список неполный
            bool? up = igd.Line(Net.ToText(card.Gateway), paths, (url, type) => igd.Read(url, stop, type, State, "")); joining = igd.Joining;
            return up;
        }

        /// <summary>У роутера бывает несколько подключений, часть не настроена: хватит одного рабочего. Нет связи - только если все ответили и ни одно не работает.</summary>
        internal bool Joining;      // одно из подключений прямо сейчас устанавливается
        internal bool? Line(string host, IEnumerable<string> paths, Func<Uri, string, string> read)
        {
            bool down = false, whole = true; int left = 8; var asked = new HashSet<string>(StringComparer.Ordinal);      // в пути большие и малые буквы - разное
            var all = paths.ToList(); if (all.Count > 4) whole = false;
            foreach (string path in all.Take(4))
            {
                if (clock.ElapsedMilliseconds >= Budget) { whole = false; break; }
                Uri location = Local(host, path);
                if (location == null) continue;      // адрес не роутера: чужие подключения не в счёт
                string about = read(location, null); var known = Services(about, location).ToList(); if (known.Count != Declared(about)) whole = false;
                foreach (Endpoint e in known)
                {
                    if (!asked.Add(e.Url + " " + e.Type)) continue;
                    if (left-- <= 0 || clock.ElapsedMilliseconds >= Budget) { whole = false; break; }
                    Link said = Connected(read(e.Url, e.Type), e.Type);
                    if (said == Link.Up) { Joining = false; return true; }
                    if (said == Link.Joining) Joining = true;
                    if (said == Link.Down) down = true; else if (said != Link.Idle) whole = false;
                }
            }
            return down && whole ? false : (bool?)null;
        }

        /// <summary>Сколько подключений к провайдеру роутер назвал. -1 - описание не прочитано.</summary>
        static int Declared(string text)
        {
            XElement root = Document(text); if (root == null || root.Name.LocalName != "root") return -1;
            return root.Descendants().Where(x => x.Name.LocalName == "service").Select(x => Value(x, "serviceType"))
                .Count(t => t.StartsWith(Service + "WANIPConnection:", StringComparison.Ordinal) || t.StartsWith(Service + "WANPPPConnection:", StringComparison.Ordinal));
        }

        const string State = "GetStatusInfo";
        /// <summary>Idle - подключение не настроено и не используется. Joining - соединяется прямо сейчас.</summary>
        internal enum Link { Unknown, Up, Down, Idle, Joining }
        internal static Link Connected(string text, string type)
        {
            XElement envelope = Document(text);
            if (envelope == null || envelope.Name != XName.Get("Envelope", Soap)) return Link.Unknown;
            XElement body = Child(envelope, "Body");
            if (body == null || body.Name.NamespaceName != Soap || body.Elements().Count() != 1) return Link.Unknown;
            XElement e = body.Elements().First();
            if (e.Name != XName.Get(State + "Response", type)) return Link.Unknown;
            string s = Value(e, "NewConnectionStatus").ToLowerInvariant();
            return s == "connected" ? Link.Up : s == "disconnected" ? Link.Down : s == "unconfigured" ? Link.Idle : s == "connecting" || s == "authenticating" ? Link.Joining : Link.Unknown;
        }

        internal List<Mapping> ActiveRules()
        {
            return rules.Where(x => x.Enabled).ToList();
        }

        public string Report(IEnumerable<Device> devices)
        {
            if (router == null && !answered) return Lang.T("В выбранной сети нет доступного локального шлюза.");
            string head = Lang.T("Роутер") + "  " + router + "\n";
            if (!answered) return head + Lang.T("UPnP выключен или роутер не ответил на запрос правил.");
            if (!incomplete && rules.Count == 0) return head + Lang.T("Роутер не сообщил ни одного правила UPnP.");
            head += Lang.T("Внешний порт -> устройство. Доступ извне не проверялся.");
            if (incomplete) head += "\n" + Lang.T("[!] Список неполный. Чтение прервано или достигнут предел.");
            return head + "\n\n" + string.Join("\n\n", rules.Select(r => r.Show(devices)));
        }
    }
}
