// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace KdgNetScanner
{
    // Один экземпляр на время включённого обмена. Dispose закрывает слушатели и текущие сеансы.
    public sealed partial class LocalNet : IDisposable
    {
        public const int Port = 48138;
        public event Action<string, string, string> PairCode;
        public event Action<Exception> Error;
        public event Action Changed;
        internal event Action<string> Knock;
        internal event Action<string, bool> Exchanged;
        internal event Action PairFailed;
        internal int ReceivedNames { get { lock (gate) return book.State.ReceivedNames; } }
        long nextKnock;
        public string Id { get { return key.Id; } }
        public string Name { get; private set; }

        readonly object gate = new object();
        readonly LocalKey key;
        readonly FileStream writer;
        LocalBook book;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly List<LocalLink> links = new List<LocalLink>();
        readonly List<Socket> listeners = new List<Socket>(), active = new List<Socket>();
        readonly Dictionary<Socket, string> sessions = new Dictionary<Socket, string>();
        readonly Dictionary<string, IPEndPoint> addresses = new Dictionary<string, IPEndPoint>();
        readonly HashSet<string> dialing = new HashSet<string>();
        Timer periodic;
#if !LINUX
        Mutex sign;
#endif
        bool started, closed;
        Socket pairing;
        internal string PairAddress { get; private set; }
        readonly Dictionary<Socket, IPAddress> inbound = new Dictionary<Socket, IPAddress>();
        readonly Dictionary<Socket, IPAddress> outbound = new Dictionary<Socket, IPAddress>();
        long until, lastSecond = -1;
        int incoming, outgoing, datagrams;
        string ticket;
        bool? decision;
        int pairMs = 90000;

        public LocalNet(string name) : this(name, LocalKey.DirectoryName, null) { }

        internal LocalNet(string name, string dir, LocalKey identity)
        {
            Name = name;
            try
            {
                writer = LocalKey.Lock(dir);
                key = identity ?? LocalKey.Open(dir);
                book = new LocalBook(key, name, dir);
            }
            catch
            {
                if (writer != null) writer.Dispose();
                if (key != null) key.Dispose();
                else if (identity != null) identity.Dispose();
                throw;
            }
        }

        public Local.Member[] Members { get { lock (gate) return book.State.Members.ToArray(); } }

        public Dictionary<Device, Local.View> Apply(IEnumerable<Device> scanned, IEnumerable<Device> memory)
        {
            lock (gate) return book.State.Apply(scanned, memory);
        }

        public bool Choose(Local.View view, Local.Option option)
        {
            lock (gate)
            {
                var copy = new LocalBook(book);
                Device d = view.Device;
                string name = d.CustomName, place = d.Place, comment = d.Comment;
                string what = d.What, brand = d.Brand, model = d.Model;
                if (!copy.State.Choose(view, option)) return false;
                try { Save(copy); }
                catch
                {
                    d.CustomName = name; d.Place = place; d.Comment = comment;
                    d.What = what; d.Brand = brand; d.Model = model;
                    throw;
                }
                return true;
            }
        }

        public void Reject(Local.Option option, bool whole)
        {
            lock (gate)
            {
                var copy = new LocalBook(book);
                if (whole) copy.State.Reject(option.Note);
                else copy.State.Reject(option);
                Save(copy);
            }
        }

        void Save(LocalBook copy)
        {
            if (closed) throw new ObjectDisposedException("LocalNet");
            copy.Save();
            Install(copy);
        }

        void Install(LocalBook copy)
        {
            book = copy;
            foreach (var session in sessions)
                if (!book.Active(session.Value)) session.Key.Dispose();
        }

        public void Publish(IEnumerable<Device> memory, bool comments = false)
        {
            lock (gate)
            {
                var copy = new LocalBook(book);
                if (!copy.Publish(memory, comments)) return;
                Save(copy);
            }
            Schedule(false);
        }

        internal LocalBook.Invitation[] Invitations { get { lock (gate) return book.Invitations().ToArray(); } }

        internal void ReadGroup(out Local.Member[] members, out LocalBook.Invitation[] invitations, out string[] excluded)
        {
            lock (gate)
            {
                members = book.State.Members.Where(m => !m.Deleted && m.Id != Id).ToArray();
                invitations = book.Invitations().ToArray();
                excluded = book.ExcludedNames().ToArray();
            }
        }

        internal void Answer(LocalBook.Invitation question, bool yes)
        {
            lock (gate)
            {
                var copy = new LocalBook(book);
                copy.Answer(question, yes);
                Save(copy);
            }
            if (yes) Schedule(true);
        }

        internal bool Half(string id) { lock (gate) return book.Half(id); }
        internal string[] AddedBy(string id) { lock (gate) return book.AddedBy(id); }

        public void Remove(string id) { Remove(id, null, false); }

        internal void Remove(string id, IEnumerable<string> keep, bool half, IEnumerable<string> shown = null)
        {
            lock (gate)
            {
                var copy = new LocalBook(book);
                if (shown != null && !new HashSet<string>(shown).SetEquals(book.State.Members
                    .Where(m => !m.Deleted && m.Id != Id && m.Id != id).Select(m => m.Id)))
                    throw new InvalidOperationException("Состав группы изменился");
                if (half) copy.Forget(id);
                else copy.Remove(id, keep);
                Save(copy);
                addresses.Remove(id);
            }
            Schedule(false);
        }

        public static IPAddress[] Available() { return Available(null); }

        internal static IPAddress[] Available(Adapter selected)
        {
            return LocalLink.Interfaces(selected).Select(x => x.Address).Distinct().ToArray();
        }

        public void Enable(IEnumerable<IPAddress> selected)
        {
            lock (gate) if (closed || started) throw new InvalidOperationException();
            var wanted = new HashSet<IPAddress>(selected);
            var list = LocalLink.Interfaces().Where(x => wanted.Contains(x.Address)).ToList();
            if (list.Count == 0 || list.Count > 16 || wanted.Any(ip => !list.Any(x => ip.Equals(x.Address))))
                throw new ArgumentException("Выберите подключённые частные адреса");
            bool listen = true;
            try
            {
#if !LINUX
                listen = Setup.Here;
                if (listen)
                {
                    lock (gate)
                    {
                        if (closed) throw new ObjectDisposedException("LocalNet");
                        sign = new Mutex(false, Access.LocalSign);
                    }
                    string reason = Access.Open(delegate { lock (gate) return closed; }, true);
                    if (reason != "") throw new IOException(reason);
                }
#endif
                Start(list, listen, true);
            }
            catch { Dispose(); throw; }
        }

        void Start(IEnumerable<LocalLink> list, bool listen, bool automatic)
        {
            lock (gate)
            {
                if (started || closed || !book.Active(Id)) throw new InvalidOperationException();
                started = true;
                links.AddRange(list);
                if (listen) foreach (var link in links) Listen(link);
                if (automatic) periodic = new Timer(delegate { Schedule(true); }, null, 1000, 300000);
            }
        }

        void Check()
        {
            if (closed || !started || !book.Active(Id)) throw new InvalidOperationException("Обмен выключен");
        }

        public void OpenPairing()
        {
            lock (gate)
            {
                Check();
                if (pairing != null) throw new InvalidOperationException("Уже идёт сопряжение");
                until = clock.ElapsedMilliseconds + pairMs;
            }
        }

        internal bool PairOpen
        {
            get { lock (gate) return !closed && clock.ElapsedMilliseconds < until; }
        }

        internal void CancelPairing()
        {
            lock (gate)
            {
                until = 0;
                if (pairing != null)
                {
                    pairing.Dispose();
                    pairing = null;
                    ticket = null;
                    decision = null;
                }
                Monitor.PulseAll(gate);
            }
        }

        internal bool Pending(string token)
        {
            lock (gate) return PairOpen && ticket == token && !decision.HasValue;
        }

        public bool Confirm(string attempt, bool yes)
        {
            lock (gate)
            {
                if (closed || ticket == null || attempt != ticket || decision.HasValue || clock.ElapsedMilliseconds >= until) return false;
                decision = yes;
                Monitor.PulseAll(gate);
                return true;
            }
        }

        bool Ask(Socket socket, string peerName, string code)
        {
            string token = Guid.NewGuid().ToString("N");
            lock (gate)
            {
                Check();
                if (pairing != socket || clock.ElapsedMilliseconds >= until) return false;
                PairAddress = ((IPEndPoint)socket.RemoteEndPoint).Address.ToString();
                ticket = token;
                decision = null;
            }
            var show = PairCode;
            if (show == null) return false;
            show(token, peerName, code);
            lock (gate)
            {
                while (pairing == socket && !closed && !decision.HasValue && clock.ElapsedMilliseconds < until)
                    Monitor.Wait(gate, Math.Max(1, (int)(until - clock.ElapsedMilliseconds)));
                return pairing == socket && !closed && decision == true && clock.ElapsedMilliseconds < until;
            }
        }

        public void Pair(IPAddress ip) { Dial(new IPEndPoint(ip, Port), true, null); }
        public void Sync(IPAddress ip) { Dial(new IPEndPoint(ip, Port), false, null); }

        void Dial(IPEndPoint target, bool pair, string expected)
        {
            LocalLink link;
            string address = target.ToString();
            lock (gate)
            {
                Check();
                link = links.FirstOrDefault(x => x.Current(target.Address));
                if (link == null || !dialing.Add(address)) throw new InvalidOperationException("Адрес недоступен");
            }
            try
            {
                using (var socket = new Socket(link.Address.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
                {
                    socket.Bind(new IPEndPoint(link.Address, 0));
                    Session(socket, link, target, pair, expected);
                }
            }
            finally { lock (gate) dialing.Remove(address); }
        }

        bool Reserve(Socket socket, IPAddress ip, bool client)
        {
            var slots = client ? outbound : inbound;
            if (slots.Count >= 6 || slots.Values.Count(a => ip.Equals(a)) >= 2 || !Rate(false, client)) return false;
            slots.Add(socket, ip);
            return true;
        }

        bool Rate(bool udp, bool client = false)
        {
            long now = clock.ElapsedMilliseconds / 1000;
            if (lastSecond != now) { lastSecond = now; datagrams = incoming = outgoing = 0; }
            return udp ? ++datagrams <= 16 : client ? ++outgoing <= 12 : ++incoming <= 12;
        }

        void Session(Socket socket, LocalLink link, IPEndPoint target, bool requestPair, string expected)
        {
            bool client = target != null;
            bool reserved = false, completed = false;
            string knock = null;
            lock (gate)
            {
                Check();
                if (client && !Reserve(socket, target.Address, true)) throw new IOException("Ограничение соединений");
                active.Add(socket);
            }
            try
            {
                Func<string, bool> allow = delegate(string id)
                {
                    lock (gate)
                    {
                        if (closed || !book.Active(Id) || id == Id || expected != null && id != expected) return false;
                        if (book.Known(id)) return !requestPair && book.Active(id);
                        if (client && !requestPair || pairing != null) return false;
                        if (clock.ElapsedMilliseconds >= until)
                        {
                            if (!client && clock.ElapsedMilliseconds >= nextKnock)
                            {
                                nextKnock = clock.ElapsedMilliseconds + 30000;
                                knock = ((IPEndPoint)socket.RemoteEndPoint).Address.ToString();
                            }
                            return false;
                        }
                        pairing = socket;
                        reserved = true;
                        return true;
                    }
                };
                using (var timer = new Timer(delegate { socket.Dispose(); }, null, 10000, Timeout.Infinite))
                {
                    if (client) socket.Connect(target);
                    socket.NoDelay = true;
                    socket.ReceiveTimeout = socket.SendTimeout = 10000;
                    using (var stream = new NetworkStream(socket))
                    {
#if LOCAL_TEST
                        if (TestTransport != null)
                        {
                            string modulus = TestTransport(stream, key.Public);
                            if (!allow(LocalKey.Pin(modulus))) throw new AuthenticationException();
                            Run(new LocalWire(stream, client, modulus), reserved, socket, link, target, timer);
                            completed = true;
                            return;
                        }
#endif
                        using (SslStream tls = LocalWire.Authenticate(stream, key, client, allow))
                        using (var cert = new X509Certificate2(tls.RemoteCertificate))
                            Run(new LocalWire(tls, client, LocalKey.Modulus(cert)), reserved, socket, link, target, timer);
                        completed = true;
                    }
                }
            }
            catch (Exception)
            {
                var hint = Knock;
                if (knock == null || hint == null) throw;
                hint(knock);
            }
            finally
            {
                lock (gate)
                {
                    reserved = pairing == socket;
                    if (reserved) { pairing = null; ticket = null; decision = null; until = 0; }
                    sessions.Remove(socket);
                    active.Remove(socket);
                    outbound.Remove(socket);
                    inbound.Remove(socket);
                    if (closed && active.Count == 0) key.Dispose();
                }
                var failed = PairFailed;
                if (reserved && !completed && failed != null) failed();
            }
        }

        void Run(LocalWire wire, bool pair, Socket socket, LocalLink link, IPEndPoint target, Timer timer)
        {
            var from = (IPEndPoint)socket.RemoteEndPoint;
            if (!link.Current(from.Address)) throw new IOException("Сеть изменилась");
            if (pair)
            {
                int remaining = (int)(until - clock.ElapsedMilliseconds);
                if (remaining <= 0) throw new TimeoutException();
                timer.Change(remaining, Timeout.Infinite);
                socket.ReceiveTimeout = remaining;
            }
            string peer = wire.Peer;
            string name = wire.Hello(Id, Name, pair, (n, code) => Ask(socket, n, code));
            timer.Change(30000, Timeout.Infinite);
            socket.ReceiveTimeout = 10000;
            LocalBook snapshot;
            lock (gate)
            {
                Check();
                if (pair)
                {
                    if (pairing != socket || clock.ElapsedMilliseconds >= until) throw new TimeoutException();
                    var copy = new LocalBook(book);
                    copy.Pair(wire.Public, name);
                    Save(copy);
                }
                if (!book.Active(peer)) throw new AuthenticationException();
                sessions[socket] = peer;
                snapshot = book;
                addresses[peer] = target ?? new IPEndPoint(from.Address, Port);
            }
            // Сначала обе стороны применяют запреты. До двух Ready не выдаём
            // даже список версий, в том числе при потере пути к собеседнику.
            var group = wire.Group(snapshot.Group());
            if (group.Elements("note").Any()) throw new InvalidDataException("Состав группы");
            snapshot = Receive(peer, group, snapshot.Revision);
            if (Trusted(peer).Revision != snapshot.Revision) throw new IOException("Состав группы изменился");
            wire.Ready();
            var versions = wire.Versions(snapshot.Have());
            var offer = snapshot.Offer(versions, false);
            if (Trusted(peer).Revision != snapshot.Revision) throw new IOException("Состав группы изменился");
            var incoming = wire.Batch(offer);
            if (incoming.Elements().Any(e => e.Name != "note")) throw new InvalidDataException("Названия");
            Receive(peer, incoming);
            wire.Done();
            var exchanged = Exchanged;
            if (exchanged != null) exchanged(peer, pair);
            var notify = Changed;
            if (pair && notify != null) notify();
        }

        LocalBook Trusted(string peer)
        {
            lock (gate)
            {
                Check();
                if (!book.Active(peer)) throw new AuthenticationException();
                return book;
            }
        }

        LocalBook Receive(string peer, XElement incoming, object sentRevision = null)
        {
            var start = Stopwatch.StartNew();
            for (;;)
            {
                var snapshot = Trusted(peer);
                if (sentRevision != null && snapshot.Revision != sentRevision)
                    throw new IOException("Состав группы изменился");
                var copy = new LocalBook(snapshot);
                bool changed = copy.Merge(incoming, false, start);
                // Подпись состояния, запись и Flush идут без блокировки окна.
                // Под ней только сверяем снимок и заменяем файл вместе с книгой.
                bool committed = false;
                Action<Action> commit = replace =>
                {
                    lock (gate)
                    {
                        if (start.ElapsedMilliseconds >= LocalBook.MessageMs) throw new TimeoutException("Время приёма");
                        Check();
                        if (book != snapshot) return;
                        if (replace != null)
                        {
                            replace();
                            Install(copy);
                        }
                        committed = true;
                    }
                };
                if (changed) copy.Save(commit);
                else commit(null);
                if (!committed) continue;
                var notify = Changed;
                if (changed && notify != null) notify();
                return changed ? copy : snapshot;
            }
        }

        void Report(Exception ex)
        {
            var report = Error;
            if (report == null) return;
            try { report(ex); }
            catch (Exception callback) { Trace.WriteLine(callback); }
        }

        bool scheduled, again, search;
        void Schedule(bool discover)
        {
            lock (gate)
            {
                if (closed || periodic == null || !book.Active(Id) || !book.State.Members.Any(m => m.Id != Id && !m.Deleted)) return;
                search |= discover;
                if (scheduled) { again = true; return; }
                scheduled = true;
            }
            Task.Run(delegate
            {
                for (;;)
                {
                    bool scan;
                    Dictionary<string, IPEndPoint> peers;
                    lock (gate)
                    {
                        scan = search;
                        search = again = false;
                        peers = addresses.Where(x => book.Active(x.Key)).ToDictionary(x => x.Key, x => x.Value);
                    }
                    try
                    {
                        foreach (var p in peers)
                        {
                            lock (gate) if (closed) return;
                            try { Dial(p.Value, false, p.Key); } catch (Exception ex) { Report(ex); }
                        }
                        if (scan || peers.Count == 0)
                            foreach (var ip in Discover().Keys.Where(x => !peers.Values.Any(p => x.Equals(p.Address))))
                                try { Sync(ip); } catch (Exception ex) { Report(ex); }
                    }
                    catch (Exception ex) { Report(ex); }
                    lock (gate) if (!again || closed) { scheduled = false; return; }
                }
            });
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (closed) return;
                closed = true;
                Monitor.PulseAll(gate);
                writer.Dispose();
                if (periodic != null) periodic.Dispose();
                foreach (var socket in listeners.Concat(active).Concat(inbound.Keys)) socket.Dispose();
#if !LINUX
                if (sign != null) sign.Dispose();
#endif
                if (active.Count == 0) key.Dispose();
            }
        }
    }
}
