// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KdgNetScanner
{
    internal sealed class McpServer
    {
        internal const string Current = "2026-07-28", Prefix = "io.modelcontextprotocol/";
        static readonly string[] Versions = { Current, "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
        static readonly McpObject Info = new McpObject("name", "kdg-gold-scanner", "version", App.Version);
        static readonly McpObject Capabilities = new McpObject("tools", new McpObject());
        sealed class Pending { public CancellationTokenSource Cancel; public Action<McpObject> Respond; public Timer Limit; }
        readonly Dictionary<object, Pending> active = new Dictionary<object, Pending>();
        internal int Patience = 15000;      // сколько ждать начатые запросы в конце пакета и ввода
        readonly Action<string> write;
        readonly Func<McpObject, CancellationToken, McpObject> call;
        bool initialized, ready, batches;

        internal McpServer(Action<string> output, Func<McpObject, CancellationToken, McpObject> invoke)
        {
            write = output; call = invoke;
        }

        static McpObject Error(object id, int code, string message, McpObject data = null)
        {
            var error = new McpObject("code", code, "message", Lang.T(message));
            if (data != null) error.Add("data", data);
            return new McpObject("jsonrpc", "2.0", "id", id, "error", error);
        }

        static McpObject Result(object id, McpObject result, bool modern)
        {
            if (modern) result["resultType"] = "complete";
            return new McpObject("jsonrpc", "2.0", "id", id, "result", result);
        }

        static McpObject Content(object id, McpObject data, bool modern)
        {
            string error = data.Str("error");
            var block = new McpObject("type", "text", "text", error ?? McpJson.Write(data));
            return Result(id, new McpObject("content", new[] { block }, "isError", error != null), modern);
        }

        void Reply(McpObject response)
        {
            if (response == null) return;
            string line;
            try { line = McpJson.Write(response); }
            catch (FormatException) { line = McpJson.Write(Error(response.Get("id"), -32603, "The response is too large.")); }
            lock (active) write(line);
        }

        static bool Client(McpObject info)
        {
            return info != null && info.Str("name") != null && info.Str("version") != null;
        }

        McpObject Dispatch(McpObject request, Action<McpObject> respond)
        {
            if (request == null || request.Str("jsonrpc") != "2.0" || request.Str("method") == null ||
                request.ContainsKey("result") || request.ContainsKey("error"))
                return Error(null, -32600, "Invalid JSON-RPC request.");
            string method = request.Str("method");
            McpObject p = request.ContainsKey("params") ? request.Obj("params") : new McpObject();
            if (!request.ContainsKey("id"))
            {
                if (method == "notifications/initialized" && initialized) ready = true;
                if (method == "notifications/cancelled" && p != null && p.Get("requestId") != null)
                {
                    Pending cancel;
                    lock (active) if (active.TryGetValue(p["requestId"], out cancel)) cancel.Cancel.Cancel();
                }
                return null;
            }

            object id = request["id"];
            if (!(id is long) && !(id is string)) return Error(null, -32600, "Invalid request id.");
            if (p == null || p.ContainsKey("_meta") && p.Obj("_meta") == null) return Error(id, -32602, "Invalid params.");
            var meta = p.Obj("_meta") ?? new McpObject();
            bool modern = meta.ContainsKey(Prefix + "protocolVersion");
            if (modern)
            {
                string version = meta.Str(Prefix + "protocolVersion");
                if (version != Current) return Error(id, -32022, "Unsupported protocol version.",
                    new McpObject("supported", Versions, "requested", version));
                if (!Client(meta.Obj(Prefix + "clientInfo")) || meta.Obj(Prefix + "clientCapabilities") == null)
                    return Error(id, -32602, "Client info and capabilities are required.");
                if (method == "server/discover") return Result(id, new McpObject("supportedVersions", Versions,
                    "capabilities", Capabilities, "_meta", new McpObject(Prefix + "serverInfo", Info)), true);
            }
            else if (method == "initialize")
            {
                string version = p.Str("protocolVersion");
                if (initialized || version == null || !Client(p.Obj("clientInfo")) || p.Obj("capabilities") == null)
                    return Error(id, -32602, "Invalid initialization.");
                initialized = true;
                batches = version == "2025-03-26";
                return Result(id, new McpObject("protocolVersion", Versions.Skip(1).Contains(version) ? version : Versions[1],
                    "capabilities", Capabilities, "serverInfo", Info), false);
            }
            else if (!ready && method != "ping") return Error(id, -32602, "MCP metadata or initialization is required.");

            if (method == "ping") return Result(id, new McpObject(), modern);
            if (method == "tools/list")
            {
                if (p.ContainsKey("cursor")) return Error(id, -32602, "Invalid cursor.");
                return Result(id, new McpObject("tools", McpTools.All), modern);
            }
            if (method != "tools/call") return Error(id, -32601, "Method not found.");
            string name = p.Str("name");
            var args = p.ContainsKey("arguments") ? p.Obj("arguments") : new McpObject();
            if (args == null || !McpTools.All.Any(t => t.Str("name") == name)) return Error(id, -32602, "Check the tool name and arguments.");
            if (!McpTools.Valid(name, args)) return Content(id, McpTools.Error("Check the tool parameters against its schema."), modern);

            // Чтение stdin продолжается, пока окно отвечает. Отмена исключает вывод ответа.
            lock (active)
            {
                if (active.ContainsKey(id)) return Error(id, -32600, "The request id is already in use.");
                if (active.Count >= 16) return Content(id, McpTools.Error("Too many requests at the same time."), modern);
                var cancel = new CancellationTokenSource();
                var mine = new Pending { Cancel = cancel, Respond = respond };
                active.Add(id, mine);
                mine.Limit = new Timer(delegate { Expire(id, mine); }, null, Patience, Timeout.Infinite);
                Task.Run(delegate
                {
                    McpObject response;
                    try { response = Content(id, call(new McpObject("name", name, "arguments", args), cancel.Token), modern); }
                    catch (Exception) { response = Error(id, -32603, "Could not get a response."); }
                    lock (active)
                    {
                        Pending now;      // не дождались: за этот запрос уже ответили ошибкой, второй раз не пишем
                        try { if (active.TryGetValue(id, out now) && now == mine && !cancel.IsCancellationRequested) respond(response); }
                        catch (IOException) { }
                        finally { if (active.TryGetValue(id, out now) && now == mine) active.Remove(id); mine.Limit.Dispose(); cancel.Dispose(); Monitor.PulseAll(active); }
                    }
                });
            }
            return null;
        }

        internal void Input(string line)
        {
            object request;
            try { request = McpJson.Parse(line); }
            catch (FormatException) { Reply(Error(null, -32700, "JSON parse error or request limit exceeded.")); return; }
            if (batches && ready && request is List<object>) { Batch((List<object>)request); return; }
            Reply(Dispatch(request as McpObject, Reply));
        }

        // Только редакция 2025-03-26 требует приёма массивов JSON-RPC.
        void Batch(List<object> requests)
        {
            if (requests.Count == 0 || requests.Count > 16)
            {
                Reply(Error(null, -32600, "A batch must hold 1 to 16 requests.")); return;
            }
            var responses = new List<string>();
            lock (active)
            {
                Action<McpObject> collect = response =>
                {
                    if (response == null) return;
                    string line;
                    try { line = McpJson.Write(response, (McpJson.Reply - 32) / requests.Count); }
                    catch (FormatException) { line = McpJson.Write(Error(response.Get("id"), -32603, "The response is too large for a batch.")); }
                    responses.Add(line);
                };
                var before = new HashSet<Pending>(active.Values);
                foreach (object item in requests) collect(Dispatch(item as McpObject, collect));
                Drain(active.Values.Where(x => !before.Contains(x)).ToList());      // только свои: чужой запрос пакет не задерживает
                if (responses.Count > 0) write("[" + string.Join(",", responses) + "]");
            }
        }

        /// <summary>Срок у каждого запроса свой, открыт ввод или закрыт. Молча не бросаем: на просроченный - явная ошибка с его номером.</summary>
        void Expire(object id, Pending late)
        {
            lock (active)
            {
                Pending now; if (!active.TryGetValue(id, out now) || now != late) return;
                active.Remove(id);
                try { if (!late.Cancel.IsCancellationRequested) { late.Respond(Error(id, -32603, "The request timed out.")); late.Cancel.Cancel(); } }
                catch (IOException) { } catch (ObjectDisposedException) { }
                Monitor.PulseAll(active);
            }
        }

        void Drain(List<Pending> mine)
        {
            lock (active) while (active.Values.Any(mine.Contains)) Monitor.Wait(active);
        }

        internal void Run(Stream input)
        {
            var chunk = new byte[4096];
            var line = new byte[McpJson.Request];
            int count = 0, n;
            while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
                for (int i = 0; i < n; i++)
                {
                    if (chunk[i] != 10)
                    {
                        if (count < line.Length) line[count++] = chunk[i];
                        else count = line.Length + 1;
                        continue;
                    }
                    string text = null;
                    if (count <= line.Length)
                        try { text = McpJson.Utf8.GetString(line, 0, count); } catch (System.Text.DecoderFallbackException) { }
                    Input(text); count = 0;
                }
            List<Pending> rest; lock (active) rest = active.Values.ToList();
            Drain(rest);
        }

        internal static int MainLoop()
        {
            try
            {
                using (var output = new StreamWriter(Console.OpenStandardOutput(), McpJson.Utf8) { AutoFlush = true, NewLine = "\n" })
                    new McpServer(output.WriteLine, McpPipe.Call).Run(Console.OpenStandardInput());
                return 0;
            }
            catch (Exception)
            {
                try { Console.Error.WriteLine("MCP stdio error."); } catch (IOException) { }
                return 1;
            }
        }
    }
}
