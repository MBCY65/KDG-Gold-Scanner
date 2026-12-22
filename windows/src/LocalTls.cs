// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace KdgNetScanner
{
    // В TLS 1.2 Certificate приходит открытым. Удерживаем целые записи, пока
    // не проверим все начатые в них сообщения, включая разрезанный заголовок.
    internal sealed class LocalTls : Stream
    {
        readonly Stream input;
        readonly Func<string, bool> allow;
        readonly MemoryStream records = new MemoryStream();
        readonly MemoryStream message = new MemoryStream();
        int remaining = 262144;
        bool encrypted;
        internal bool Established;
        internal byte[] Certificate { get; private set; }

        internal LocalTls(Stream stream, Func<string, bool> accept)
        {
            input = stream;
            allow = accept;
        }

        static int Size(byte[] b, int i)
        {
            return b[i] << 16 | b[i + 1] << 8 | b[i + 2];
        }

        static void Require(bool ok)
        {
            if (!ok) throw new AuthenticationException("Сертификат или запись TLS");
        }

        // Границы SEQUENCE и BIT STRING в DER. Подпись покрывает весь TLV TBSCertificate.
        static int End(byte[] der, ref int i, byte tag)
        {
            Require(i + 2 <= der.Length && der[i++] == tag);
            int length = der[i++];
            if (length >= 128)
            {
                int n = length - 128;
                Require(n >= 1 && n <= 2 && i + n <= der.Length && der[i] != 0);
                length = der[i++];
                if (n == 2) length = length * 256 + der[i++];
                Require(length >= 128);
            }
            Require(i + length <= der.Length);
            return i + length;
        }

        // LocalKey.Create не добавляет расширений. В том числе запрещены AIA и CDP.
        static readonly string[] AllowedExtensionOids = new string[0];

#if LOCAL_TEST
        internal static Action<byte[]> Inspect;
#endif
        internal static string CheckCertificate(byte[] der)
        {
#if LOCAL_TEST
            if (Inspect != null) Inspect(der);
#endif
            int p = 0;
            Require(End(der, ref p, 48) == der.Length);
            int start = p, end = End(der, ref p, 48);
            p = end;
            int alg = p;
            p = End(der, ref p, 48);
            byte[] sha256Rsa = { 48, 13, 6, 9, 42, 134, 72, 134, 247, 13, 1, 1, 11, 5, 0 };
            Require(der.Skip(alg).Take(p - alg).SequenceEqual(sha256Rsa));
            Require(End(der, ref p, 3) == der.Length && der.Length - p == 257 && der[p++] == 0);
#if NET10_0_OR_GREATER
            using (var cert = X509CertificateLoader.LoadCertificate(der))
#else
            using (var cert = new X509Certificate2(der))
#endif
            {
                Require(cert.RawData.SequenceEqual(der) && cert.IssuerName.RawData.SequenceEqual(cert.SubjectName.RawData));
                foreach (X509Extension ext in cert.Extensions)
                    Require(AllowedExtensionOids.Contains(ext.Oid.Value));
                string modulus = LocalKey.Modulus(cert);
                Require(LocalKey.Verify(modulus, der.Skip(start).Take(end - start).ToArray(),
                    Convert.ToBase64String(der, p, 256)));
                return LocalKey.Pin(modulus);
            }
        }

        void Handshake(byte[] b, int offset, int count)
        {
            while (count > 0)
            {
                byte[] data = message.GetBuffer();
                int have = (int)message.Length;
                int want = have < 4 ? 4 : 4 + Size(data, 1);
                Require(want <= (have > 0 && data[0] == 11 ? 8192 : 131072));
                int n = Math.Min(want - have, count);
                message.Write(b, offset, n);
                offset += n;
                count -= n;
                data = message.GetBuffer();
                int size = (int)message.Length;
                if (size < 4 || size != 4 + Size(data, 1)) continue;
                if (data[0] == 11)
                {
                    Require(Certificate == null && size > 10 && Size(data, 4) == size - 7 && Size(data, 7) == size - 10);
                    byte[] der = new byte[size - 10];
                    Buffer.BlockCopy(data, 10, der, 0, der.Length);
                    Require(allow(CheckCertificate(der)));
                    Certificate = der;
                }
                message.SetLength(0);
            }
        }

        void Append(int n)
        {
            int pos = (int)records.Length;
            records.SetLength(pos + n);
            while (n > 0)
            {
                int got = input.Read(records.GetBuffer(), pos, n);
                if (got == 0) throw new EndOfStreamException();
                pos += got;
                n -= got;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (count == 0) return 0;
            if (records.Position == records.Length)
            {
                records.SetLength(0);
                do
                {
                    int h = (int)records.Length;
                    Append(5);
                    byte[] b = records.GetBuffer();
                    int type = b[h], n = b[h + 3] * 256 + b[h + 4];
                    Require(b[h + 1] == 3 && b[h + 2] <= 3 && n > 0 && n <= (encrypted ? 18432 : 16384));
                    if (!Established) Require((remaining -= n + 5) >= 0);
                    Append(n);
                    b = records.GetBuffer();
                    if (encrypted)
                        Require(type == 23 || type == 21 || !Established && type == 22);
                    else if (type == 22) Handshake(b, h + 5, n);
                    else
                    {
                        Require(type == 20 && n == 1 && b[h + 5] == 1 && Certificate != null && message.Length == 0);
                        encrypted = true;
                    }
                } while (message.Length != 0);
                records.Position = 0;
            }
            return records.Read(buffer, offset, count);
        }

        public override void Write(byte[] buffer, int offset, int count) { input.Write(buffer, offset, count); }
        public override void Flush() { input.Flush(); }
        public override bool CanRead { get { return true; } }
        public override bool CanWrite { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position
        {
            get { throw new NotSupportedException(); }
            set { throw new NotSupportedException(); }
        }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { records.Dispose(); message.Dispose(); input.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
