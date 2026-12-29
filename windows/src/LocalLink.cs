// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace KdgNetScanner
{
    internal sealed class LocalLink
    {
        internal readonly IPAddress Address, Broadcast;
        readonly int bits;
        internal readonly int Port;

        internal static bool Private(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 16) return ip.IsIPv6LinkLocal || (b[0] & 254) == 252;
            return b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 ||
                b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
        }

        internal LocalLink(IPAddress address, int prefix, int port)
        {
            Address = address;
            Port = port;
            bits = prefix;
            if (address.AddressFamily == AddressFamily.InterNetwork && bits > 0 && bits <= 30)
            {
                byte[] b = address.GetAddressBytes();
                for (int i = bits; i < 32; i++) b[i / 8] |= (byte)(128 >> (i % 8));
                var target = new IPAddress(b);
                if (Private(target)) Broadcast = target;
            }
        }

        internal static IEnumerable<LocalLink> Interfaces(Adapter selected = null)
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (selected != null && selected.Id != adapter.Id) continue;
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var item in adapter.GetIPProperties().UnicastAddresses)
                {
                    if (selected != null && item.Address.AddressFamily == AddressFamily.InterNetwork &&
                        Net.ToUint(item.Address) != selected.Ip) continue;
                    if (!Private(item.Address) || item.PrefixLength <= 0) continue;
                    yield return new LocalLink(item.Address, item.PrefixLength, LocalNet.Port);
                }
            }
        }

        internal bool Matches(IPAddress ip)
        {
#if LOCAL_TEST
            if (IPAddress.IsLoopback(Address)) return Address.Equals(ip);
#endif
            if (!Private(ip) || Address.AddressFamily != ip.AddressFamily || Address.Equals(ip) ||
                ip.Equals(Broadcast) || ip.IsIPv6LinkLocal && ip.ScopeId != Address.ScopeId) return false;
            byte[] a = Address.GetAddressBytes(), b = ip.GetAddressBytes();
            for (int i = 0; i < bits; i++)
                if (((a[i / 8] ^ b[i / 8]) & (128 >> (i % 8))) != 0) return false;
            return bits > 0;
        }

        internal bool Current(IPAddress ip)
        {
#if LOCAL_TEST
            if (IPAddress.IsLoopback(Address)) return Matches(ip);
#endif
            return Matches(ip) && Interfaces().Any(x => Address.Equals(x.Address) && bits == x.bits);
        }
    }
}
