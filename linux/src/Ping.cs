// KDG Gold Scanner. Copyright 2026 KDG GOLD & SILVER COIN PARTNERS LTD
// Author and project lead: Dmitry Kalinichenko
// SPDX-License-Identifier: Apache-2.0
// Свой ping для Linux. Штатный из .NET без прав администратора запускает отдельную программу на каждый запрос:
// это медленно, портит замер времени и не даёт отправить пакет нужного размера. Имена те же, поэтому общий код не меняется.
using System;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;

namespace KdgNetScanner
{
    class PingReply
    {
        public IPStatus Status = IPStatus.TimedOut; public long RoundtripTime; public byte[] Buffer = new byte[0]; internal IPAddress From;
        public class Extra { public int Ttl; }
        /// <summary>Такой сокет не сообщает TTL, его узнаёт системная команда ping, и только когда о нём спросили.</summary>
        Extra extra; bool known;
        public Extra Options { get { if (!known) { extra = Ask(); known = true; } return extra; } }
        Extra Ask() { Match m = Regex.Match(Tool.Run("ping", "-n -c 1 -W 1 " + From, 2500), @"ttl=(\d+)"); return m.Success ? new Extra { Ttl = int.Parse(m.Groups[1].Value) } : null; }
    }

    class Ping : IDisposable
    {
        static int number; static readonly byte[] Usual = new byte[32];
        public PingReply Send(IPAddress a, int timeout) { return Send(a, timeout, Usual); }

        public PingReply Send(IPAddress a, int timeout, byte[] data)
        {
            var r = new PingReply { From = a }; int n = Interlocked.Increment(ref number) & 0xFFFF;
            var p = new byte[8 + data.Length]; p[0] = 8; p[6] = (byte)(n >> 8); p[7] = (byte)n; Buffer.BlockCopy(data, 0, p, 8, data.Length); ushort s = Sum(p); p[2] = (byte)(s >> 8); p[3] = (byte)s;
            try
            {
                using (var k = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Icmp))
                {
                    k.Connect(new IPEndPoint(a, 0)); var b = new byte[p.Length + 64]; var w = Stopwatch.StartNew(); k.Send(p);
                    while (true)
                    {
                        int left = timeout - (int)w.ElapsedMilliseconds; if (left <= 0) return r;
                        k.ReceiveTimeout = left; int got = k.Receive(b); w.Stop();
                        if (got >= 8 && b[0] == 0 && b[6] == p[6] && b[7] == p[7]) { r.Status = IPStatus.Success; r.RoundtripTime = w.ElapsedMilliseconds; r.Buffer = b.AsSpan(8, got - 8).ToArray(); return r; }
                        w.Start();
                    }
                }
            }
            catch (SocketException e)
            {
                if (e.SocketErrorCode == SocketError.AccessDenied || e.SocketErrorCode == SocketError.ProtocolNotSupported) return Slow(a, timeout, data);      // система не даёт такой сокет
                if (e.SocketErrorCode != SocketError.TimedOut && e.SocketErrorCode != SocketError.WouldBlock) r.Status = IPStatus.DestinationHostUnreachable;
                return r;
            }
        }

        static PingReply Slow(IPAddress a, int timeout, byte[] data)
        {
            Match m = Regex.Match(Tool.Run("ping", "-n -c 1 -s " + data.Length + " -W " + Math.Max(1, timeout / 1000) + " " + a, timeout + 1500), @"time[=<]([\d.]+)"); var r = new PingReply { From = a };
            if (m.Success) { r.Status = IPStatus.Success; r.RoundtripTime = (long)double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture); r.Buffer = data; }
            return r;
        }

        static ushort Sum(byte[] p) { uint s = 0; for (int i = 0; i < p.Length; i += 2) s += (uint)(p[i] << 8 | (i + 1 < p.Length ? p[i + 1] : 0)); while (s >> 16 != 0) s = (s & 0xFFFF) + (s >> 16); return (ushort)~s; }
        public void Dispose() { }
    }
}
