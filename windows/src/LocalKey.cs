// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace KdgNetScanner
{
    internal sealed class LocalKey : IDisposable
    {
        internal readonly X509Certificate2 Certificate;
        internal readonly string Public, Id;
        internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static string DirectoryName
        {
            get
            {
#if LINUX
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (String.IsNullOrEmpty(home)) throw new IOException("Нет профиля");
                return Path.Combine(home, ".config", "kdg-gold-scanner");
#else
                string home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (String.IsNullOrEmpty(home)) throw new IOException("Нет профиля");
                return Path.Combine(home, "KDG", "NetScanner");
#endif
            }
        }

        internal static X509Certificate2 Create()
        {
#if LINUX
            using (RSA rsa = RSA.Create(2048))
#else
            using (RSA rsa = new RSACng(2048))
#endif
            {
                var request = new CertificateRequest("CN=KDG Local", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var now = DateTimeOffset.UtcNow;
                return request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(10));
            }
        }

        internal static FileStream Lock(string dir)
        {
#if LINUX
            if (OperatingSystem.IsLinux())
                Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
#else
            Directory.CreateDirectory(dir);
#endif
            return new FileStream(Path.Combine(dir, "local.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        internal static void Reset(string dir, string name)
        {
            using (Lock(dir))
            using (var fresh = Open(dir, true))
            {
                File.Delete(Path.Combine(dir, "signed.xml"));
                File.Delete(Path.Combine(dir, "local-ui.xml"));
                new LocalBook(fresh, name, dir).Save();
            }
        }

        internal static LocalKey Open(string dir, bool replace = false)
        {
            string path = Path.Combine(dir, "local.key");
#if LINUX
            if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
            const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Directory.CreateDirectory(dir, mode | UnixFileMode.UserExecute);
#else
            Directory.CreateDirectory(dir);
#endif
            if (replace || !File.Exists(path))
            {
                if (!replace && File.Exists(Path.Combine(dir, "signed.xml"))) throw new IOException("Потерян ключ ПК");
                string temp = path + "." + Guid.NewGuid().ToString("N");
                using (var cert = Create())
                {
                    byte[] pfx = cert.Export(X509ContentType.Pfx, "");
                    try
                    {
#if LINUX
                        using (var file = new FileStream(temp, new FileStreamOptions {
                            Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = mode }))
                        {
                            file.Write(pfx, 0, pfx.Length);
                            file.Flush(true);
                        }
#else
                        byte[] data = ProtectedData.Protect(pfx, null, DataProtectionScope.CurrentUser);
                        using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            file.Write(data, 0, data.Length);
                            file.Flush(true);
                        }
#endif
                        if (replace && File.Exists(path)) File.Replace(temp, path, null);
                        else File.Move(temp, path);
                    }
                    finally
                    {
                        Array.Clear(pfx, 0, pfx.Length);
                        if (File.Exists(temp)) File.Delete(temp);
                    }
                }
            }
#if LINUX
            if (File.GetUnixFileMode(path) != mode || new FileInfo(path).LinkTarget != null)
                throw new IOException("Нужен файл ключа с режимом 0600");
            return new LocalKey(X509CertificateLoader.LoadPkcs12FromFile(path, ""));
#else
            byte[] raw = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            try { return new LocalKey(new X509Certificate2(raw, "", X509KeyStorageFlags.UserKeySet)); }
            finally { Array.Clear(raw, 0, raw.Length); }
#endif
        }

        internal LocalKey(X509Certificate2 cert)
        {
            Certificate = cert;
            if (!cert.HasPrivateKey) throw new CryptographicException();
            Public = Modulus(cert);
            Id = Pin(Public);
        }

        internal static string Modulus(X509Certificate2 cert)
        {
            using (RSA rsa = cert.GetRSAPublicKey())
            {
                if (rsa == null || rsa.KeySize != 2048) throw new CryptographicException();
                var p = rsa.ExportParameters(false);
                if (!p.Exponent.SequenceEqual(new byte[] { 1, 0, 1 })) throw new CryptographicException();
                return Convert.ToBase64String(p.Modulus);
            }
        }

        internal static byte[] Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return sha.ComputeHash(bytes);
        }

        // Для всех участников показатель RSA фиксирован (65537).
        internal static string Pin(string key)
        {
            byte[] modulus = Convert.FromBase64String(key);
            if (modulus.Length != 256 || modulus[0] < 128 || (modulus[255] & 1) == 0 ||
                Convert.ToBase64String(modulus) != key) throw new InvalidDataException("Ключ RSA");
            return BitConverter.ToString(Hash(modulus)).Replace("-", "");
        }

        internal string Sign(byte[] bytes)
        {
            using (RSA rsa = Certificate.GetRSAPrivateKey())
                return Convert.ToBase64String(rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }

        internal static bool Verify(string key, byte[] bytes, string signature)
        {
            if (signature == null || signature.Length != 344) return false;
            try
            {
                byte[] sig = Convert.FromBase64String(signature);
                if (sig.Length != 256) return false;
#if LINUX
                using (RSA rsa = RSA.Create())
#else
                using (RSA rsa = new RSACng())
#endif
                {
                    rsa.ImportParameters(new RSAParameters { Modulus = Convert.FromBase64String(key),
                        Exponent = new byte[] { 1, 0, 1 } });
                    return rsa.VerifyData(bytes, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            }
            catch (FormatException) { return false; }
            catch (CryptographicException) { return false; }
        }

        public void Dispose() { Certificate.Dispose(); }
    }
}
