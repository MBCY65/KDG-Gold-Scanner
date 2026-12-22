// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;

namespace KdgNetScanner
{
    internal sealed class LocalWire
    {
        readonly Stream stream;
        readonly bool client;
        internal readonly string Peer, Public;
        // Участник со старой логикой исключения не должен пересылать новые данные.
        const int Version = 3;

        internal static SslStream Authenticate(Stream transport, LocalKey key, bool client, Func<string, bool> allow)
        {
#if LOCAL_TEST
            if (ControlWithoutFilter)
            {
                using (var control = new SslStream(transport, false, delegate { return false; }, delegate { return key.Certificate; }))
                {
                    if (client)
                        control.AuthenticateAsClient("kdg-control-" + Guid.NewGuid().ToString("N"),
                            new X509CertificateCollection { key.Certificate }, SslProtocols.Tls12, false);
                    else control.AuthenticateAsServer(key.Certificate, true, SslProtocols.Tls12, false);
                    throw new AuthenticationException();
                }
            }
#endif
            var guard = new LocalTls(transport, allow);
            var tls = new SslStream(guard, false,
                (sender, remote, chain, errors) => remote != null && guard.Certificate != null &&
                    guard.Certificate.SequenceEqual(remote.GetRawCertData()), delegate { return key.Certificate; });
            try
            {
#if NET10_0_OR_GREATER
                var policy = new X509ChainPolicy { DisableCertificateDownloads = true, RevocationMode = X509RevocationMode.NoCheck };
                if (client)
                    tls.AuthenticateAsClient(new SslClientAuthenticationOptions {
                        TargetHost = "kdg-local", ClientCertificates = new X509CertificateCollection { key.Certificate },
                        EnabledSslProtocols = SslProtocols.Tls12, CertificateChainPolicy = policy,
                        AllowRenegotiation = false, AllowTlsResume = false });
                else
                    tls.AuthenticateAsServer(new SslServerAuthenticationOptions {
                        ServerCertificate = key.Certificate, ClientCertificateRequired = true,
                        EnabledSslProtocols = SslProtocols.Tls12, CertificateChainPolicy = policy,
                        AllowRenegotiation = false, AllowTlsResume = false });
#else
                if (client)
                    tls.AuthenticateAsClient("kdg-local-" + Guid.NewGuid().ToString("N"), new X509CertificateCollection { key.Certificate }, SslProtocols.Tls12, false);
                else tls.AuthenticateAsServer(key.Certificate, true, SslProtocols.Tls12, false);
#endif
                if (guard.Certificate == null || !tls.IsMutuallyAuthenticated || tls.SslProtocol != SslProtocols.Tls12 ||
                    !guard.Certificate.SequenceEqual(tls.RemoteCertificate.GetRawCertData())) throw new AuthenticationException();
                guard.Established = true;
                return tls;
            }
            catch { tls.Dispose(); throw; }
        }

        internal LocalWire(Stream transport, bool initiator, string modulus)
        {
            stream = transport;
            client = initiator;
            Public = modulus;
            Peer = LocalKey.Pin(modulus);
        }

        enum Message : byte { Hello = 1, Commit, Reveal, Checked, Confirm, Have, Batch, Done, Group, Ready }
#if LOCAL_TEST
        internal static bool ControlWithoutFilter;
        internal static Func<byte, byte[], byte[]> Alter;
#endif

        static byte[] Random()
        {
            byte[] data = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(data);
            return data;
        }

        byte[] Read(int count)
        {
            byte[] bytes = new byte[count];
            int i = 0;
            while (i < count)
            {
                int n = stream.Read(bytes, i, count - i);
                if (n == 0) throw new EndOfStreamException();
                i += n;
            }
            return bytes;
        }

        void Send(Message type, byte[] payload)
        {
#if LOCAL_TEST
            if (client && Alter != null) payload = Alter((byte)type, payload);
#endif
            int n = payload.Length;
            byte[] head = { (byte)type, (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n };
            stream.Write(head, 0, head.Length);
            stream.Write(payload, 0, n);
            stream.Flush();
        }

        byte[] Receive(Message type, int max)
        {
            byte[] h = Read(5);
            int n = h[1] << 24 | h[2] << 16 | h[3] << 8 | h[4];
            if (h[0] != (byte)type || n < 1 || n > max) throw new InvalidDataException("Порядок или размер сообщения");
            return Read(n);
        }

        byte[] Exchange(Message type, byte[] bytes, int max)
        {
            if (client) Send(type, bytes);
            byte[] other = Receive(type, max);
            if (!client) Send(type, bytes);
            return other;
        }

        internal XElement Group(XElement mine)
        {
            return LocalBook.Parse(Exchange(Message.Group, LocalBook.Encode(mine), LocalBook.Limit), "batch");
        }

        internal void Ready() { Both(Message.Ready, true); }

        internal XElement Versions(XElement mine)
        {
            return LocalBook.Parse(Exchange(Message.Have, LocalBook.Encode(mine), LocalBook.Limit), "have");
        }

        internal XElement Batch(XElement mine)
        {
            return LocalBook.Parse(Exchange(Message.Batch, LocalBook.Encode(mine), LocalBook.Limit), "batch");
        }

        void Both(Message type, bool ok)
        {
            // Короткие сообщения обе стороны отправляют независимо.
            Send(type, new byte[] { ok ? (byte)1 : (byte)0 });
            if (!ok || Receive(type, 1)[0] != 1) throw new InvalidDataException("Отказ");
        }

        internal void Done() { Both(Message.Done, true); }

        // Длины строк - число байт UTF-8 (7-битное кодирование BinaryWriter).
        static byte[] Pack(params object[] fields)
        {
            using (var output = new MemoryStream())
            using (var w = new BinaryWriter(output, LocalKey.Utf8))
            {
                foreach (var f in fields)
                {
                    if (f is string) w.Write((string)f);
                    else w.Write((byte[])f);
                }
                return output.ToArray();
            }
        }

        static byte[] Fingerprint(string id)
        {
            return Enumerable.Range(0, 32).Select(i => Convert.ToByte(id.Substring(i * 2, 2), 16)).ToArray();
        }

        internal static string Code(byte[] hash)
        {
            int value = 0;
            foreach (byte b in hash) value = (value * 256 + b) % 1000000;
            return value.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        }

        internal string Hello(string id, string name, bool pair, Func<string, string, bool> confirm)
        {
            byte[] mine = Fingerprint(id), theirs = Fingerprint(Peer);
            byte[] header = { Version, pair ? (byte)1 : (byte)0 };
            byte[] nonce = Random();
            var remote = Exchange(Message.Hello, Pack(header, mine, nonce, LocalKey.Utf8.GetBytes(name)), 322);
            if (!remote.Take(2).SequenceEqual(header) || !remote.Skip(2).Take(32).SequenceEqual(theirs) || remote.Length <= 66)
                throw new InvalidDataException("Знакомство");
            string peerName = LocalKey.Utf8.GetString(remote, 66, remote.Length - 66);
            LocalBook.CheckName(peerName);
            if (!pair) return peerName;

            byte[] otherNonce = remote.Skip(34).Take(32).ToArray();
            byte[] session = LocalKey.Hash(client ? Pack(nonce, otherNonce) : Pack(otherNonce, nonce));
            byte[] fa = client ? mine : theirs, fb = client ? theirs : mine;
            byte[] context = Pack("KDG Local 1", session, "A", "B", client ? id : Peer, client ? Peer : id, fa, fb);
            byte[] secret = Random();
            byte[] commitment = LocalKey.Hash(Pack("commit", context, client ? "A" : "B", mine, secret));
            byte[] other = Exchange(Message.Commit, commitment, 32);
            if (other.Length != 32) throw new InvalidDataException("Обязательство");
            byte[] revealed = Exchange(Message.Reveal, secret, 32);
            Both(Message.Checked, revealed.Length == 32 &&
                LocalKey.Hash(Pack("commit", context, client ? "B" : "A", theirs, revealed)).SequenceEqual(other));
            string code = Code(LocalKey.Hash(Pack("code", context, fa, fb,
                client ? secret : revealed, client ? revealed : secret)));
            Both(Message.Confirm, confirm(peerName, code));
            return peerName;
        }
    }
}
