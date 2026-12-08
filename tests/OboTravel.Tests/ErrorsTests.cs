using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using static OneBookingOnline.OboTravel.Tests.TestSupport;

namespace OneBookingOnline.OboTravel.Tests;

public sealed class ErrorsTests : IDisposable
{
    private readonly MockMcpServer _mock = new();

    public void Dispose() => _mock.Dispose();

    private static Task CatalogueCall(OboTravelClient client) =>
        client.GetHotelDetailsAsync(new() { HotelId = "h_example_001" });

    public static TheoryData<string, bool> ToolCodes => new()
    {
        { ErrorCodes.InvalidInput, false },
        { ErrorCodes.InvalidDates, false },
        { ErrorCodes.InvalidOccupancy, false },
        { ErrorCodes.DestinationNotFound, false },
        { ErrorCodes.DestinationAmbiguous, false },
        { ErrorCodes.HotelNotFound, false },
        { ErrorCodes.UnsupportedCurrency, false },
        { ErrorCodes.NoAvailability, true },
        { ErrorCodes.UpstreamTimeout, true },
        { ErrorCodes.UpstreamError, true },
        { ErrorCodes.RateLimited, true },
        { ErrorCodes.OfferExpired, true },
        { ErrorCodes.PriceChanged, true },
        { ErrorCodes.ToolBudgetExceeded, true },
        { ErrorCodes.Internal, true },
        { ErrorCodes.OfferNotAvailable, true },
        { "A_CODE_FROM_A_NEWER_SERVER", false },
    };

    [Theory]
    [MemberData(nameof(ToolCodes))]
    public async Task EveryToolErrorCodeMaps(string code, bool retryable)
    {
        using var client = NewClient(_mock.Url);
        _mock.CurrentMode = MockMcpServer.Mode.ToolError;
        _mock.ErrorCode = code;
        _mock.ErrorDetails = new JsonObject { ["field"] = "check_in" };
        var e = await Fails<ToolException>(() => CatalogueCall(client));
        Assert.Equal(code, e.Code);
        Assert.Equal(retryable, e.IsRetryable);
        Assert.Equal(retryable, ErrorCodes.IsRetryable(code));
        Assert.Equal("corr_mock_error", e.CorrelationId);
        Assert.Equal("Mock suggested action.", e.SuggestedAction);
        Assert.Equal("check_in", e.Details.GetProperty("field").GetString());
        Assert.Equal($"tool error {code}: Mock tool error {code}.", e.Message);
        Assert.Null(e.Status);
        Assert.Null(e.RpcCode);
        Assert.Null(e.RetryAfter);
        Assert.Null(e.InnerException);
        Assert.IsAssignableFrom<OboTravelException>(e);
        _mock.OnlyRequest();
    }

    [Fact]
    public async Task ToolErrorWithoutFlagOrCode()
    {
        const string noFlag = """{"jsonrpc":"2.0","id":1,"result":{"content":[],"structuredContent":{"error":{"code":"UPSTREAM_TIMEOUT","message":"slow"}},"isError":true}}""";
        using (var server = new CannedServer(200, noFlag))
        using (var client = NewClient(server.Url))
        {
            var e = await Fails<ToolException>(() => CatalogueCall(client));
            Assert.True(e.IsRetryable);
            Assert.Empty(e.Details.EnumerateObject());
        }

        using (var server = new CannedServer(200, """{"jsonrpc":"2.0","id":1,"result":{"isError":true}}"""))
        using (var client = NewClient(server.Url))
        {
            var e = await Fails<ToolException>(() => CatalogueCall(client));
            Assert.Equal(ErrorCodes.UnknownError, e.Code);
            Assert.Equal("tool error UNKNOWN_ERROR: the tool returned an error", e.Message);
            Assert.False(e.IsRetryable);
        }

        // A flag from the server wins over the code's default.
        const string flagged = """{"jsonrpc":"2.0","id":1,"result":{"structuredContent":{"error":{"code":"INVALID_INPUT","retryable":true}},"isError":true}}""";
        using (var server = new CannedServer(200, flagged))
        using (var client = NewClient(server.Url))
        {
            Assert.True((await Fails<ToolException>(() => CatalogueCall(client))).IsRetryable);
        }
    }

    [Fact]
    public async Task RateLimitedTool()
    {
        using var client = NewClient(_mock.Url);
        _mock.CurrentMode = MockMcpServer.Mode.RateLimited;
        var e = await Fails<ToolException>(() => CatalogueCall(client));
        Assert.Equal(ErrorCodes.RateLimited, e.Code);
        Assert.True(e.IsRetryable);
        Assert.Equal(TimeSpan.FromSeconds(30), e.RetryAfter);
        _mock.OnlyRequest();

        // Without details the Retry-After header is used.
        const string body = """{"jsonrpc":"2.0","id":1,"result":{"structuredContent":{"error":{"code":"RATE_LIMITED"}},"isError":true}}""";
        using var server = new CannedServer(200, body, [("Retry-After", "17")]);
        using var other = NewClient(server.Url);
        Assert.Equal(TimeSpan.FromSeconds(17), (await Fails<ToolException>(() => CatalogueCall(other))).RetryAfter);
    }

    [Fact]
    public async Task RateLimitedRpcAndFreePing()
    {
        using var client = NewClient(_mock.Url);
        _mock.CurrentMode = MockMcpServer.Mode.RateLimited;
        var e = await Fails<TransportException>(() => client.ListToolsAsync());
        Assert.Equal(ErrorCodes.RateLimited, e.Code);
        Assert.Equal(-32000, e.RpcCode);
        Assert.True(e.IsRetryable);
        Assert.Equal(TimeSpan.FromSeconds(42), e.RetryAfter);
        Assert.Equal(42, e.Details.GetProperty("retry_after_seconds").GetInt32());
        _mock.OnlyRequest();

        _mock.Reset();
        _mock.CurrentMode = MockMcpServer.Mode.RateLimited;
        await client.PingAsync();
    }

    public static TheoryData<MockMcpServer.Mode, string, int?, int?, bool, int?> TransportModes => new()
    {
        { MockMcpServer.Mode.Http503, ErrorCodes.Unavailable, 503, null, true, 90 },
        { MockMcpServer.Mode.Http401, ErrorCodes.InvalidApiKey, 401, null, false, null },
        { MockMcpServer.Mode.Malformed, ErrorCodes.InvalidResponse, 200, null, false, null },
        { MockMcpServer.Mode.Http400, ErrorCodes.RpcError, 400, -32700, false, null },
        { MockMcpServer.Mode.Redirect, ErrorCodes.Redirect, 302, null, false, null },
        { MockMcpServer.Mode.Oversized, ErrorCodes.ResponseTooLarge, 200, null, false, null },
        { MockMcpServer.Mode.Accepted, ErrorCodes.InvalidResponse, 202, null, false, null },
    };

    [Theory]
    [MemberData(nameof(TransportModes))]
    public async Task TransportErrorModes(MockMcpServer.Mode mode, string code, int? status, int? rpcCode, bool retryable, int? retryAfter)
    {
        using var client = NewClient(_mock.Url);
        _mock.CurrentMode = mode;
        var e = await Fails<TransportException>(() => CatalogueCall(client));
        Assert.Equal(code, e.Code);
        Assert.Equal(status, e.Status);
        Assert.Equal(rpcCode, e.RpcCode);
        Assert.Equal(retryable, e.IsRetryable);
        Assert.Equal(retryAfter is { } s ? TimeSpan.FromSeconds(s) : null, e.RetryAfter);
        Assert.Null(e.InnerException);
        Assert.Null(e.SuggestedAction);
        Assert.Null(e.CorrelationId);
        Assert.Equal("/mcp", _mock.OnlyRequest().Path);
    }

    [Fact]
    public async Task ARedirectIsNotFollowedAndTheKeyGoesNowhereElse()
    {
        using var client = NewClient(_mock.Url, apiKey: Key);
        _mock.CurrentMode = MockMcpServer.Mode.Redirect;
        var e = await Fails<TransportException>(() => CatalogueCall(client));
        Assert.Equal(ErrorCodes.Redirect, e.Code);
        Assert.Equal("REDIRECT: the server answered with a redirect (HTTP 302); redirects are not followed", e.Message);
        Assert.Equal("/mcp", _mock.OnlyRequest().Path);
    }

    [Fact]
    public async Task TheSizeCapHolds()
    {
        // Chunked, no Content-Length: read up to the cap plus one byte.
        using (var small = NewClient(_mock.Url, maxResponseBytes: 1000))
        {
            var e = await Fails<TransportException>(() => CatalogueCall(small));
            Assert.Equal(ErrorCodes.ResponseTooLarge, e.Code);
            Assert.Equal("RESPONSE_TOO_LARGE: the server answer is larger than 1000 bytes", e.Message);
            _mock.OnlyRequest();
        }

        // A declared Content-Length over the cap fails before the body is read.
        using (var server = new CannedServer(200, new string(' ', 2000), declaredLength: 2000))
        using (var client = NewClient(server.Url, maxResponseBytes: 1000))
        {
            Assert.Equal(ErrorCodes.ResponseTooLarge, (await Fails<TransportException>(() => CatalogueCall(client))).Code);
            Assert.Equal(1, server.Count);
        }

        // Exactly at the cap is fine.
        var body = ToolAnswer("""{"hotel":{"name":"X"}}""");
        using (var server = new CannedServer(200, body))
        using (var client = NewClient(server.Url, maxResponseBytes: body.Length))
        {
            Assert.Equal("X", (await CatalogueCall2(client)).Hotel!.Name);
        }

        // One byte over is not.
        using (var server = new CannedServer(200, body))
        using (var client = NewClient(server.Url, maxResponseBytes: body.Length - 1))
        {
            Assert.Equal(ErrorCodes.ResponseTooLarge, (await Fails<TransportException>(() => CatalogueCall(client))).Code);
        }
    }

    private static Task<HotelDetails> CatalogueCall2(OboTravelClient client) =>
        client.GetHotelDetailsAsync(new() { HotelId = "h1" });

    [Fact]
    public async Task PlainBodiesAndOtherStatuses()
    {
        using (var server = new CannedServer(503, "Service unavailable", [("Retry-After", "120")]))
        using (var client = NewClient(server.Url))
        {
            var e = await Fails<TransportException>(() => CatalogueCall(client));
            Assert.Equal(ErrorCodes.Unavailable, e.Code);
            Assert.Equal(TimeSpan.FromSeconds(120), e.RetryAfter);
            Assert.True(e.IsRetryable);
            Assert.Equal("UNAVAILABLE: the server is unavailable (HTTP 503)", e.Message);
        }

        using (var server = new CannedServer(500, """{"oops":true}"""))
        using (var client = NewClient(server.Url))
        {
            var e = await Fails<TransportException>(() => CatalogueCall(client));
            Assert.Equal(ErrorCodes.HttpError, e.Code);
            Assert.Equal(500, e.Status);
            Assert.True(e.IsRetryable);
        }

        using (var server = new CannedServer(404, "not here"))
        using (var client = NewClient(server.Url))
        {
            var e = await Fails<TransportException>(() => CatalogueCall(client));
            Assert.Equal(ErrorCodes.HttpError, e.Code);
            Assert.False(e.IsRetryable);
        }

        using (var server = new CannedServer(429, "slow down", [("Retry-After", "5")]))
        using (var client = NewClient(server.Url))
        {
            var e = await Fails<TransportException>(() => CatalogueCall(client));
            Assert.Equal(ErrorCodes.RateLimited, e.Code);
            Assert.Equal(TimeSpan.FromSeconds(5), e.RetryAfter);
            Assert.True(e.IsRetryable);
        }

        // A plain JSON error body without "jsonrpc" or an integer code is not JSON-RPC.
        using (var server = new CannedServer(503, """{"error":{"code":"UNAVAILABLE","message":"x"}}"""))
        using (var client = NewClient(server.Url))
        {
            Assert.Equal(ErrorCodes.Unavailable, (await Fails<TransportException>(() => CatalogueCall(client))).Code);
        }

        using (var server = new CannedServer(400, """{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"Invalid Request"}}"""))
        using (var client = NewClient(server.Url))
        {
            var e = await Fails<TransportException>(() => CatalogueCall(client));
            Assert.Equal(ErrorCodes.RpcError, e.Code);
            Assert.Equal(-32600, e.RpcCode);
            Assert.Equal(400, e.Status);
            Assert.False(e.IsRetryable);
        }

        using (var server = new CannedServer(200, """{"jsonrpc":"2.0","id":1,"result":[1,2]}"""))
        using (var client = NewClient(server.Url))
        {
            Assert.Equal(ErrorCodes.InvalidResponse, (await Fails<TransportException>(() => CatalogueCall(client))).Code);
        }

        using (var server = new CannedServer(200, "   "))
        using (var client = NewClient(server.Url))
        {
            Assert.Equal(ErrorCodes.InvalidResponse, (await Fails<TransportException>(() => CatalogueCall(client))).Code);
        }

        using (var server = new CannedServer(200, """{"jsonrpc":"2.0","id":1,"error":{"code":-32601,"message":"Method not found"}}"""))
        using (var client = NewClient(server.Url))
        {
            var e = await Fails<TransportException>(() => CatalogueCall(client));
            Assert.Equal(ErrorCodes.RpcError, e.Code);
            Assert.Equal(-32601, e.RpcCode);
            Assert.Equal("RPC_ERROR: Method not found", e.Message);
            Assert.Equal(1, server.Count);
        }
    }

    [Fact]
    public async Task ANetworkFailureIsAFixedRetryableText()
    {
        using var client = NewClient($"http://127.0.0.1:{FreePort()}/mcp", apiKey: Key);
        var e = await Fails<TransportException>(() => CatalogueCall(client));
        Assert.Equal(ErrorCodes.NetworkError, e.Code);
        Assert.Equal("NETWORK_ERROR: could not reach the server (HttpRequestException)", e.Message);
        Assert.True(e.IsRetryable);
        Assert.Null(e.InnerException);
    }

    // -------------------------------------------------------------------------
    // The timeout bounds the whole call; a caller's cancellation ends it too.
    // -------------------------------------------------------------------------

    private static async Task<(T Error, long Millis)> Timed<T>(Func<Task> call)
        where T : Exception
    {
        var watch = Stopwatch.StartNew();
        var e = await Assert.ThrowsAnyAsync<T>(call);
        return (e, watch.ElapsedMilliseconds);
    }

    [Fact]
    public async Task AStalledBodyEndsAtTheTimeout()
    {
        using var server = new CannedServer(200, ToolAnswer("""{"hotel":{"name":"X"}}"""), stallAfterBytes: 10);
        using var client = NewClient(server.Url, timeout: TimeSpan.FromMilliseconds(700));
        var (e, millis) = await Timed<TransportException>(() => CatalogueCall(client));
        Assert.Equal(ErrorCodes.Timeout, e.Code);
        Assert.Equal("TIMEOUT: the request timed out", e.Message);
        Assert.True(e.IsRetryable);
        Assert.True(millis < 3000, $"ended after {millis} ms");
        Assert.Equal(1, server.Count);
    }

    [Fact]
    public async Task ADripFeedEndsAtTheTimeout()
    {
        using var server = new CannedServer(200, ToolAnswer("""{"hotel":{"name":"X"}}"""), dripEveryMs: 200);
        using var client = NewClient(server.Url, timeout: TimeSpan.FromSeconds(1));
        var (e, millis) = await Timed<TransportException>(() => CatalogueCall(client));
        Assert.Equal(ErrorCodes.Timeout, e.Code);
        Assert.True(e.IsRetryable);
        Assert.True(millis is >= 900 and < 2500, $"ended after {millis} ms");
        Assert.Equal(1, server.Count);
    }

    [Fact]
    public async Task ADripFeedEndsOnCancellation()
    {
        using var server = new CannedServer(200, ToolAnswer("""{"hotel":{"name":"X"}}"""), dripEveryMs: 200);
        using var client = NewClient(server.Url);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var (e, millis) = await Timed<OperationCanceledException>(
            () => client.GetHotelDetailsAsync(new() { HotelId = "h1" }, cancel.Token));
        Assert.Equal(cancel.Token, e.CancellationToken);
        Assert.Null(e.InnerException);
        Assert.True(millis < 2000, $"ended after {millis} ms");
    }

    [Fact]
    public async Task AStalledBodyEndsOnCancellation()
    {
        using var server = new CannedServer(200, ToolAnswer("""{"hotel":{"name":"X"}}"""), stallAfterBytes: 10);
        using var client = NewClient(server.Url);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var (_, millis) = await Timed<OperationCanceledException>(() => client.PingAsync(cancel.Token));
        Assert.True(millis < 2000, $"ended after {millis} ms");
    }

    [Fact]
    public async Task AnAlreadyCancelledTokenSendsNothing()
    {
        using var client = NewClient(_mock.Url);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.PingAsync(new CancellationToken(true)));
        Assert.Empty(_mock.Requests);
    }

    [Fact]
    public async Task AHandlerThatNeverAnswersEndsAtTheTimeout()
    {
        using var handler = new HangingHandler();
        using var client = new OboTravelClient(
            new OboTravelOptions { BaseUrl = "https://example.invalid/mcp", Timeout = TimeSpan.FromMilliseconds(100) }, handler);
        var e = await Fails<TransportException>(() => client.PingAsync());
        Assert.Equal(ErrorCodes.Timeout, e.Code);
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }
}
