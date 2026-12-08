using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace OneBookingOnline.OboTravel.Tests;

/// <summary>One request as a test server received it.</summary>
public sealed class Recorded(string path, IReadOnlyDictionary<string, string> headers, JsonObject? body)
{
    public string Path { get; } = path;

    public JsonObject? Body { get; } = body;

    public string? Header(string name) => headers.TryGetValue(name.ToLowerInvariant(), out var v) ? v : null;

    /// <summary>params.arguments of a tools/call request.</summary>
    public JsonObject Arguments => Body!["params"]!["arguments"]!.AsObject();

    public string? Method => Body?["method"]?.GetValue<string>();
}

/// <summary>
/// A minimal HTTP/1.1 server on a raw TcpListener at 127.0.0.1, port 0. One request
/// per connection, then the connection closes. It never contacts anything else.
/// </summary>
public sealed class TinyServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<Recorded, Stream, CancellationToken, Task> _handler;
    private readonly ConcurrentQueue<Recorded> _requests = new();

    public TinyServer(Func<Recorded, Stream, CancellationToken, Task> handler)
    {
        _handler = handler;
        _listener.Start();
        _ = AcceptLoopAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public string Url => $"http://127.0.0.1:{Port}/mcp";

    public IReadOnlyList<Recorded> Requests => _requests.ToArray();

    public int Count => _requests.Count;

    public void Clear() => _requests.Clear();

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var head = new StringBuilder();
                var one = new byte[1];
                while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                {
                    if (await stream.ReadAsync(one, _stop.Token) == 0)
                    {
                        return;
                    }

                    head.Append((char)one[0]);
                }

                var lines = head.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                var path = lines[0].Split(' ')[1];
                var headers = new Dictionary<string, string>();
                foreach (var line in lines.Skip(1))
                {
                    var colon = line.IndexOf(':');
                    headers[line[..colon].Trim().ToLowerInvariant()] = line[(colon + 1)..].Trim();
                }

                var length = headers.TryGetValue("content-length", out var l) ? int.Parse(l) : 0;
                var body = new byte[length];
                var read = 0;
                while (read < length)
                {
                    var n = await stream.ReadAsync(body.AsMemory(read), _stop.Token);
                    if (n == 0)
                    {
                        break;
                    }

                    read += n;
                }

                JsonObject? json = null;
                try
                {
                    json = JsonNode.Parse(body) as JsonObject;
                }
                catch (Exception)
                {
                }

                var recorded = new Recorded(path, headers, json);
                _requests.Enqueue(recorded);
                await _handler(recorded, stream, _stop.Token);
                await stream.FlushAsync();
            }
            catch (Exception)
            {
                // The client went away (a cap, a timeout, a cancellation): nothing to do.
            }
        }
    }

    /// <summary>Writes a whole answer with Content-Length.</summary>
    public static async Task WriteAsync(
        Stream stream, int status, string? body, IEnumerable<(string Name, string Value)>? headers = null, long? declaredLength = null)
    {
        var bytes = Encoding.UTF8.GetBytes(body ?? "");
        await WriteHeadAsync(stream, status, declaredLength ?? bytes.Length, headers);
        await stream.WriteAsync(bytes);
    }

    public static async Task WriteHeadAsync(Stream stream, int status, long? contentLength, IEnumerable<(string Name, string Value)>? headers = null)
    {
        var head = new StringBuilder($"HTTP/1.1 {status} {Reason(status)}\r\nConnection: close\r\nContent-Type: application/json\r\n");
        head.Append(contentLength is { } n ? $"Content-Length: {n}\r\n" : "Transfer-Encoding: chunked\r\n");
        foreach (var (name, value) in headers ?? [])
        {
            head.Append($"{name}: {value}\r\n");
        }

        head.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
        await stream.FlushAsync();
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        202 => "Accepted",
        302 => "Found",
        400 => "Bad Request",
        401 => "Unauthorized",
        429 => "Too Many Requests",
        500 => "Internal Server Error",
        503 => "Service Unavailable",
        _ => "Status",
    };
}

/// <summary>
/// An in-repo mock of the MCP server, answering from the invented fixtures in
/// fixtures/. Every request is recorded.
/// </summary>
public sealed class MockMcpServer : IDisposable
{
    public enum Mode
    {
        /// <summary>Answers from the fixtures.</summary>
        Ok,

        /// <summary>tools/call: a RATE_LIMITED tool error with Retry-After; other methods but ping: JSON-RPC -32000.</summary>
        RateLimited,

        /// <summary>tools/call: a tool error with <see cref="ErrorCode"/>.</summary>
        ToolError,

        /// <summary>HTTP 503 with a plain JSON body and Retry-After.</summary>
        Http503,

        /// <summary>HTTP 401, as for a key the server does not accept.</summary>
        Http401,

        /// <summary>HTTP 200 with a body that is not JSON.</summary>
        Malformed,

        /// <summary>HTTP 400 with JSON-RPC error -32700.</summary>
        Http400,

        /// <summary>HTTP 302 to /elsewhere on the same server.</summary>
        Redirect,

        /// <summary>HTTP 200, chunked, no Content-Length, over 8 MB.</summary>
        Oversized,

        /// <summary>HTTP 202 and no body, as for a notification.</summary>
        Accepted,
    }

    private readonly TinyServer _server;

    public MockMcpServer() => _server = new TinyServer(HandleAsync);

    public volatile Mode CurrentMode = Mode.Ok;

    public volatile string ErrorCode = "INVALID_INPUT";

    public JsonObject ErrorDetails { get; set; } = [];

    public string Url => _server.Url;

    public IReadOnlyList<Recorded> Requests => _server.Requests;

    public void Reset()
    {
        CurrentMode = Mode.Ok;
        ErrorCode = "INVALID_INPUT";
        ErrorDetails = [];
        _server.Clear();
    }

    public Recorded OnlyRequest()
    {
        var all = Requests;
        Assert.True(all.Count == 1, $"want exactly 1 request, got {all.Count}");
        return all[0];
    }

    public void Dispose() => _server.Dispose();

    public static JsonObject Fixture(string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".json")))!.AsObject();

    public static string RpcError(JsonNode? id, int code, string message, JsonObject? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null)
        {
            error["data"] = data;
        }

        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = error }.ToJsonString();
    }

    public static string RpcResult(JsonNode? id, JsonObject result) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = result }.ToJsonString();

    private async Task HandleAsync(Recorded request, Stream stream, CancellationToken token)
    {
        if (request.Path != "/mcp")
        {
            await TinyServer.WriteAsync(stream, 404, null);
            return;
        }

        switch (CurrentMode)
        {
            case Mode.Redirect:
                await TinyServer.WriteAsync(stream, 302, null, [("Location", "/elsewhere")]);
                return;
            case Mode.Http503:
                await TinyServer.WriteAsync(stream, 503, """{"error":{"code":"UNAVAILABLE","message":"Down for maintenance."}}""", [("Retry-After", "90")]);
                return;
            case Mode.Http401:
                await TinyServer.WriteAsync(stream, 401, """{"error":{"code":"INVALID_API_KEY","message":"Unknown key."}}""");
                return;
            case Mode.Http400:
                await TinyServer.WriteAsync(stream, 400, RpcError(null, -32700, "Parse error"));
                return;
            case Mode.Accepted:
                await TinyServer.WriteAsync(stream, 202, null);
                return;
        }

        var body = request.Body;
        if (body is null)
        {
            await TinyServer.WriteAsync(stream, 400, RpcError(null, -32700, "Parse error"));
            return;
        }

        var method = request.Method;
        if (method is null)
        {
            await TinyServer.WriteAsync(stream, 400, RpcError(null, -32600, "Invalid Request"));
            return;
        }

        if (!body.TryGetPropertyValue("id", out var id))
        {
            await TinyServer.WriteAsync(stream, 202, null);
            return;
        }

        switch (CurrentMode)
        {
            case Mode.Malformed:
                await TinyServer.WriteAsync(stream, 200, "{this is not json");
                return;
            case Mode.Oversized:
                await TinyServer.WriteHeadAsync(stream, 200, null);
                var chunk = new string(' ', 64 * 1024);
                var frame = Encoding.ASCII.GetBytes($"{chunk.Length:x}\r\n{chunk}\r\n");
                for (var i = 0; i <= 8 * 1024 * 1024 / chunk.Length; i++)
                {
                    await stream.WriteAsync(frame, token);
                }

                await stream.WriteAsync(Encoding.ASCII.GetBytes("0\r\n\r\n"), token);
                return;
        }

        var parameters = body["params"] as JsonObject ?? [];
        if (CurrentMode == Mode.RateLimited && method != "tools/call" && method != "ping")
        {
            await TinyServer.WriteAsync(
                stream, 200,
                RpcError(id, -32000, "Rate limit reached.", new JsonObject { ["code"] = "RATE_LIMITED", ["retry_after_seconds"] = 42 }));
            return;
        }

        switch (method)
        {
            case "initialize":
                var asked = parameters["protocolVersion"]?.GetValue<string>();
                var version = asked is not null && OboTravelDefaults.ProtocolVersions.Contains(asked) ? asked : "2025-06-18";
                await TinyServer.WriteAsync(stream, 200, RpcResult(id, new JsonObject
                {
                    ["protocolVersion"] = version,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "obo-travel-mock", ["version"] = "0.0.0" },
                    ["instructions"] = "Mock server for tests. Read only.",
                }));
                return;
            case "ping":
                await TinyServer.WriteAsync(stream, 200, RpcResult(id, []));
                return;
            case "tools/list":
                await TinyServer.WriteAsync(stream, 200, RpcResult(id, Fixture("tools_list")));
                return;
            case "tools/call":
                await ToolsCallAsync(stream, id, parameters);
                return;
            default:
                await TinyServer.WriteAsync(stream, 200, RpcError(id, -32601, "Method not found"));
                return;
        }
    }

    private async Task ToolsCallAsync(Stream stream, JsonNode? id, JsonObject parameters)
    {
        if (CurrentMode == Mode.RateLimited)
        {
            await ToolErrorAsync(stream, id, "RATE_LIMITED", new JsonObject { ["retry_after_seconds"] = 30 }, [("Retry-After", "30")]);
            return;
        }

        if (CurrentMode == Mode.ToolError)
        {
            await ToolErrorAsync(stream, id, ErrorCode, (JsonObject)ErrorDetails.DeepClone(), []);
            return;
        }

        var name = parameters["name"]?.GetValue<string>();
        if (name is null || !OboTravelDefaults.ToolNames.Contains(name))
        {
            await ToolErrorAsync(stream, id, "INVALID_INPUT", new JsonObject { ["tool"] = name }, []);
            return;
        }

        var data = Fixture(name);
        await TinyServer.WriteAsync(stream, 200, RpcResult(id, new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = data.ToJsonString() }),
            ["structuredContent"] = data,
            ["isError"] = false,
            ["_meta"] = new JsonObject { ["correlation_id"] = "corr_mock_0001" },
        }));
    }

    private static async Task ToolErrorAsync(Stream stream, JsonNode? id, string code, JsonObject details, (string, string)[] headers)
    {
        var structured = new JsonObject
        {
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = $"Mock tool error {code}.",
                ["retryable"] = ErrorCodes.IsRetryable(code),
                ["suggested_action"] = "Mock suggested action.",
                ["details"] = details,
            },
        };
        await TinyServer.WriteAsync(stream, 200, RpcResult(id, new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = structured.ToJsonString() }),
            ["structuredContent"] = structured,
            ["isError"] = true,
            ["_meta"] = new JsonObject { ["correlation_id"] = "corr_mock_error" },
        }), headers);
    }
}

/// <summary>A server that answers every request with one fixed answer, counting requests.</summary>
public sealed class CannedServer : IDisposable
{
    private readonly TinyServer _server;

    /// <param name="status">The HTTP status.</param>
    /// <param name="body">The body.</param>
    /// <param name="headers">Extra headers.</param>
    /// <param name="declaredLength">A Content-Length that differs from the body; null sends the real one.</param>
    /// <param name="stallAfterBytes">Send only this many bytes of the body, then nothing for ten seconds.</param>
    /// <param name="dripEveryMs">Send the body one byte at a time with this pause between bytes.</param>
    public CannedServer(
        int status,
        string body,
        (string, string)[]? headers = null,
        long? declaredLength = null,
        int? stallAfterBytes = null,
        int? dripEveryMs = null)
    {
        _server = new TinyServer(async (_, stream, token) =>
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            if (stallAfterBytes is { } stall)
            {
                await TinyServer.WriteHeadAsync(stream, status, bytes.Length, headers);
                await stream.WriteAsync(bytes.AsMemory(0, stall), token);
                await stream.FlushAsync(token);
                await Task.Delay(10_000, token);
                return;
            }

            if (dripEveryMs is { } pause)
            {
                await TinyServer.WriteHeadAsync(stream, status, bytes.Length, headers);
                foreach (var b in bytes)
                {
                    await stream.WriteAsync(new[] { b }, token);
                    await stream.FlushAsync(token);
                    await Task.Delay(pause, token);
                }

                return;
            }

            await TinyServer.WriteAsync(stream, status, body, headers, declaredLength);
        });
    }

    public string Url => _server.Url;

    public int Count => _server.Count;

    public IReadOnlyList<Recorded> Requests => _server.Requests;

    public void Dispose() => _server.Dispose();
}
