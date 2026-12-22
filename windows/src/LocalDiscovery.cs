// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace KdgNetScanner
{
    public sealed partial class LocalNet
    {
        const string Query = "KDG1? ", Reply = "KDG1! ";
        long nextSearch;

        Socket Bind(LocalLink link, bool udp)
        {
            var ip = link.Address;
#if LINUX
            // Linux доставляет направленный broadcast сокету на адресе рассылки.
            if (udp && link.Broadcast != null) ip = link.Broadcast;
#endif
            var socket = new Socket(ip.AddressFamily, udp ? SocketType.Dgram : SocketType.Stream,
                udp ? ProtocolType.Udp : ProtocolType.Tcp);
            listeners.Add(socket);
            socket.Bind(new IPEndPoint(ip, link.Port));
            if (!udp) socket.Listen(6);
            return socket;
        }

        void Listen(LocalLink link)
        {
            Socket tcp = Bind(link, false);
            Background(delegate
            {
                Socket accepted = tcp.Accept();
                try
                {
                    var from = (IPEndPoint)accepted.RemoteEndPoint;
                    if (!link.Matches(from.Address)) { accepted.Dispose(); return; }
                    lock (gate)
                    {
                        if (closed || !Reserve(accepted, from.Address, false)) { accepted.Dispose(); return; }
                        queued++;
                    }
                    Task.Run(delegate
                    {
                        using (accepted)
                            try
                            {
                                if (link.Current(from.Address)) Session(accepted, link, null, false, null);
                            }
                            catch (Exception ex) { Report(ex); }
                            finally { lock (gate) { inbound.Remove(accepted); queued--; } }
                    });
                }
                catch { accepted.Dispose(); throw; }
            });
            if (link.Address.AddressFamily != AddressFamily.InterNetwork) return;
            Socket udp = Bind(link, true);
            byte[] buffer = new byte[513];
            Background(delegate
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                int n = udp.ReceiveFrom(buffer, ref from);
                if (n != Query.Length + 32) return;
                lock (gate) if (closed || !book.Active(Id) || !Rate(true)) return;
                string msg = LocalKey.Utf8.GetString(buffer, 0, n);
                if (!msg.StartsWith(Query, StringComparison.Ordinal) || !msg.Skip(Query.Length).All(Uri.IsHexDigit) ||
                    !link.Current(((IPEndPoint)from).Address)) return;
                byte[] answer = LocalKey.Utf8.GetBytes(Reply + msg.Substring(Query.Length) + " " + link.Port + " " + Name);
                udp.SendTo(answer, from);
            });
        }

        int queued;
        void Background(Action action)
        {
            new Thread(new ThreadStart(delegate
            {
                for (;;)
                {
                    lock (gate) if (closed) return;
                    try { action(); }
                    catch (Exception ex)
                    {
                        lock (gate) if (closed) return;
                        Report(ex);
                        Thread.Sleep(50);
                    }
                }
            })) { IsBackground = true }.Start();
        }

        public Dictionary<IPAddress, string> Discover() { return Search(null); }

        Dictionary<IPAddress, string> Search(IPEndPoint test)
        {
            var result = new Dictionary<IPAddress, string>();
            lock (gate)
            {
                Check();
                if (clock.ElapsedMilliseconds < nextSearch) return result;
                nextSearch = clock.ElapsedMilliseconds + 3000;
            }
            var probes = new Dictionary<Socket, LocalLink>();
            try
            {
                byte[] random = new byte[16];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(random);
                string id = BitConverter.ToString(random).Replace("-", "");
                byte[] query = LocalKey.Utf8.GetBytes(Query + id);
                string prefix = Reply + id + " " + (test == null ? Port : test.Port) + " ";
                foreach (var link in links)
                {
                    if (test == null && (link.Broadcast == null || !LocalLink.Interfaces().Any(x =>
                        x.Address.Equals(link.Address) && link.Broadcast.Equals(x.Broadcast)))) continue;
                    var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    probes.Add(udp, link);
                    lock (gate) { Check(); listeners.Add(udp); }
                    udp.EnableBroadcast = true;
                    udp.Bind(new IPEndPoint(link.Address, 0));
                    udp.SendTo(query, test ?? new IPEndPoint(link.Broadcast, Port));
                }
                var sw = Stopwatch.StartNew();
                byte[] buf = new byte[513];
                int replies = 0;
                while (probes.Count != 0 && sw.ElapsedMilliseconds < 1200 && replies < 64)
                {
                    var ready = probes.Keys.ToList();
                    Socket.Select(ready, null, null, 100000);
                    foreach (var udp in ready)
                    {
                        replies++;
                        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        try
                        {
                            int n = udp.ReceiveFrom(buf, ref from);
                            IPAddress ip = ((IPEndPoint)from).Address;
                            if (n > 512 || sw.ElapsedMilliseconds >= 1200 || !probes[udp].Current(ip)) continue;
                            string answer = LocalKey.Utf8.GetString(buf, 0, n);
                            if (!answer.StartsWith(prefix, StringComparison.Ordinal)) continue;
                            string name = answer.Substring(prefix.Length);
                            LocalBook.CheckName(name);
                            result[ip] = name;
                        }
                        catch (SocketException) { }
                        catch (ArgumentException) { }
                        catch (InvalidDataException) { }
                        catch (System.Xml.XmlException) { }
                    }
                }
                return result;
            }
            finally
            {
                lock (gate) foreach (var udp in probes.Keys) { listeners.Remove(udp); udp.Dispose(); }
            }
        }
    }
}
