// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace KdgNetScanner
{
    // Один вызов на соединение. Все экземпляры создаются до начала приёма и остаются
    // за окном до выключения. Закрытие последнего экземпляра не требуется между вызовами.
    internal sealed class McpPipe : IDisposable
    {
        internal const int Clients = 3, Patience = 2000;
        internal static int Timeout = 4000;      // меняют только тесты
        const int Overlapped = 0x40000000, FirstInstance = 0x80000, RejectRemote = 8;
        const int SecuritySqosPresent = 0x100000, Identification = 0x10000;
        const string Unavailable = "No connection to the scanner window. Open this same copy of the scanner, turn on AI access in the Scan menu and run both programs with the same rights.";
        const string Denied = "Could not verify the program or its rights. Run the scanner and the client from the same copy, as the same user, without elevation.";
        const string Busy = "All connections are busy. Try again later.";
        const string TooBig = "The response is too large. Use a smaller page or a narrower filter.";
        readonly List<NamedPipeServerStream> slots = new List<NamedPipeServerStream>();
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly Func<string, CancellationToken, McpSnapshot> snapshot;

        [StructLayout(LayoutKind.Sequential)]
        struct Attributes { public int Length; public IntPtr Descriptor; public int Inherit; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafePipeHandle CreateNamedPipe(string name, int access, int mode, int max, int output, int input, int wait, ref Attributes security);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafePipeHandle CreateFile(string name, int access, int share, IntPtr security, int disposition, int flags, IntPtr template);
        [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafePipeHandle pipe, IntPtr op);
        [DllImport("kernel32.dll")] static extern bool DisconnectNamedPipe(SafePipeHandle pipe);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int rights, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int length);
        [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, int rights, out IntPtr token);
        [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int type, out int value, int size, out int used);

        static SecurityIdentifier User { get { using (var id = WindowsIdentity.GetCurrent()) return id.User; } }

        internal static string Name(string folder)
        {
            string key = User.Value + "|" + Path.GetFullPath(folder).TrimEnd('\\').ToUpperInvariant();
            using (var hash = SHA256.Create())
                return @"\\.\pipe\KDG.Gold.MCP.1." + BitConverter.ToString(hash.ComputeHash(McpJson.Utf8.GetBytes(key))).Replace("-", "");
        }

        // Не вызываем Place.Find: он умеет переносить файлы и пробует запись.
        static IEnumerable<string> Names()
        {
            string exe = typeof(McpPipe).Assembly.Location;
            yield return Name(Path.Combine(Path.GetDirectoryName(exe), "KDG_Gold_Scanner_data"));
            yield return Name(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolderOption.DoNotVerify), "KDG", "NetScanner"));
        }

        static string Identity(IntPtr process)
        {
            int length = 32768, session, elevated, used;
            var path = new StringBuilder(length);
            IntPtr token;
            if (!QueryFullProcessImageName(process, 0, path, ref length) || !OpenProcessToken(process, 8, out token)) return null;
            try
            {
                if (!GetTokenInformation(token, 12, out session, 4, out used) || !GetTokenInformation(token, 20, out elevated, 4, out used)) return null;
                using (var id = new WindowsIdentity(token))
                    return id.User.Value + "|" + session + "|" + elevated + "|" + path;
            }
            finally { CloseHandle(token); }
        }

        // PID сообщает ядро, а не собеседник. Оба конца проверяют образ, SID,
        // сеанс и повышение прав до передачи запроса или данных.
        internal static bool Peer(SafePipeHandle pipe, bool server)
        {
            int pid;
            if (!(server ? GetNamedPipeClientProcessId(pipe, out pid) : GetNamedPipeServerProcessId(pipe, out pid))) return false;
            IntPtr process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (process == IntPtr.Zero) return false;
            try
            {
                string other = Identity(process);
                return other != null && string.Equals(other, Identity(GetCurrentProcess()), StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseHandle(process); }
        }

        static NamedPipeServerStream Listen(string name, bool first)
        {
            var acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new PipeAccessRule(User, PipeAccessRights.FullControl, AccessControlType.Allow));
            var pinned = GCHandle.Alloc(acl.GetSecurityDescriptorBinaryForm(), GCHandleType.Pinned);
            try
            {
                var security = new Attributes { Length = Marshal.SizeOf(typeof(Attributes)), Descriptor = pinned.AddrOfPinnedObject() };
                var handle = CreateNamedPipe(name, 3 | Overlapped | (first ? FirstInstance : 0), RejectRemote, Clients, 16384, 4096, 0, ref security);
                if (handle.IsInvalid) throw new IOException("Could not open the pipe. The name may already be in use.");
                try { return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle); }
                catch { handle.Dispose(); throw; }
            }
            finally { pinned.Free(); }
        }

        internal McpPipe(string name, Func<string, CancellationToken, McpSnapshot> read)
        {
            snapshot = read;
            try
            {
                for (int i = 0; i < Clients; i++) slots.Add(Listen(name, i == 0));
                foreach (var slot in slots)
                    new Thread(() => Serve(slot)) { IsBackground = true, Name = "MCP" }.Start();
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            if (stop.IsCancellationRequested) return;
            stop.Cancel();
            foreach (var slot in slots)
            {
                CancelIoEx(slot.SafePipeHandle, IntPtr.Zero);
                DisconnectNamedPipe(slot.SafePipeHandle);
                slot.Dispose();
            }
        }

        static void Wait(PipeStream pipe, Task io, CancellationToken token)
        {
            try { io.Wait(token); }
            catch (OperationCanceledException) { CancelIoEx(pipe.SafePipeHandle, IntPtr.Zero); throw; }
        }

        static byte[] Read(PipeStream pipe, int size, CancellationToken token)
        {
            var b = new byte[size];
            int pos = 0;
            while (pos < size)
            {
                token.ThrowIfCancellationRequested();
                Task<int> read = pipe.ReadAsync(b, pos, size - pos);
                Wait(pipe, read, token);
                if (read.Result == 0) throw new EndOfStreamException();
                pos += read.Result;
            }
            return b;
        }

        static McpObject Receive(PipeStream pipe, int limit, CancellationToken token)
        {
            int length = BitConverter.ToInt32(Read(pipe, 4, token), 0);
            if (length <= 0 || length > limit) throw new FormatException();
            var value = McpJson.Parse(McpJson.Utf8.GetString(Read(pipe, length, token)), limit) as McpObject;
            if (value == null) throw new FormatException();
            return value;
        }

        static void Send(PipeStream pipe, McpObject value, int limit, CancellationToken token)
        {
            byte[] data = McpJson.Utf8.GetBytes(McpJson.Write(value, limit));
            token.ThrowIfCancellationRequested();
            Wait(pipe, pipe.WriteAsync(BitConverter.GetBytes(data.Length), 0, 4), token);
            Wait(pipe, pipe.WriteAsync(data, 0, data.Length), token);
        }

        void Serve(NamedPipeServerStream pipe)
        {
            while (!stop.IsCancellationRequested)
            {
                bool served = false;
                try
                {
                    pipe.WaitForConnection();
                    using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                    {
                        deadline.CancelAfter(Timeout);
                        CancellationToken token = deadline.Token;
                        if (!Peer(pipe.SafePipeHandle, true)) continue;
                        McpObject request = Receive(pipe, McpJson.Request, token);
                        string name = request.Str("name");
                        McpObject args = request.Obj("arguments");
                        if (!McpTools.Valid(name, args)) continue;
                        var s = snapshot(name, token);
                        token.ThrowIfCancellationRequested();
                        var answer = McpTools.Run(s, name, args);
                        try { Send(pipe, answer, McpJson.Reply / 3, token); }
                        catch (FormatException) { Send(pipe, McpTools.Error(TooBig), McpJson.Reply, token); }
                        // Подтверждение вместо FlushFileBuffers, которое может ждать клиента вечно.
                        Read(pipe, 1, token);
                        served = true;
                    }
                }
                catch (Exception) { } // обрыв, таймаут, чужой или неверный запрос
                finally
                {
                    // Клиент пришёл и ушёл раньше ожидания: .NET считает канал несоединённым и Disconnect
                    // отказывает, а Windows не отдаёт место, пока его не освободить явно.
                    if (!stop.IsCancellationRequested) try { pipe.Disconnect(); }
                        catch (Exception) { try { DisconnectNamedPipe(pipe.SafePipeHandle); } catch (ObjectDisposedException) { } }
                }
                if (!served && !stop.IsCancellationRequested) Thread.Sleep(100);
            }
        }

        internal static NamedPipeClientStream Open(string name, out int error)
        {
            var handle = CreateFile(name, 0x100083, 0, IntPtr.Zero, 3, Overlapped | SecuritySqosPresent | Identification, IntPtr.Zero);
            error = handle.IsInvalid ? Marshal.GetLastWin32Error() : 0;
            if (handle.IsInvalid) { handle.Dispose(); return null; }
            try { return new NamedPipeClientStream(PipeDirection.InOut, true, true, handle); }
            catch { handle.Dispose(); throw; }
        }

        public static McpObject Call(McpObject request, CancellationToken cancel)
        {
            return Call(request, cancel, Names());
        }

        internal static McpObject Call(McpObject request, CancellationToken cancel, IEnumerable<string> names)
        {
            try
            {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    deadline.CancelAfter(Timeout + 500);
                    foreach (string name in names)
                    {
                        int error;
                        // ИИ шлёт запросы подряд и пачкой, а экземпляров три: ждём свободный, а не отказываем
                        NamedPipeClientStream free = Open(name, out error);
                        for (int i = 0; free == null && error == 231 && i < Patience / 20; i++)
                        {
                            if (deadline.Token.WaitHandle.WaitOne(20)) break;
                            free = Open(name, out error);
                        }
                        using (var pipe = free)
                        {
                            if (pipe == null)
                            {
                                if (error == 2) continue;
                                return McpTools.Error(error == 231 ? Busy : Denied);
                            }
                            if (!Peer(pipe.SafePipeHandle, false)) return McpTools.Error(Denied);
                            Send(pipe, request, McpJson.Request, deadline.Token);
                            var result = Receive(pipe, McpJson.Reply / 3, deadline.Token);
                            Wait(pipe, pipe.WriteAsync(new byte[] { 1 }, 0, 1), deadline.Token);
                            return result;
                        }
                    }
                }
                if (request.Str("name") == "scanner_status")
                    return new McpObject("version", App.Version, "windowOpen", null, "available", false, "reason", Lang.T(Unavailable));
            }
            catch (Exception) { return McpTools.Error("The request was interrupted or timed out. Check AI access and the rights of both programs."); }
            return McpTools.Error(Unavailable);
        }
    }
}
